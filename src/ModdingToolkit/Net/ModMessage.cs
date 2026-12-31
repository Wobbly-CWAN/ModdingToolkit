using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModdingToolkit
{
    /// <summary>
    /// What happened to a typed send. "Queued" means accepted for a machine that has the toolkit and the channel, not
    /// delivered. This enum may gain values.
    /// </summary>
    public enum ModSendResult
    {
        /// <summary>Something in the toolkit failed; it's in the log, and nothing was sent. Also what a variable holds before it's set.</summary>
        Failed = 0,
        /// <summary>Accepted for a machine with the toolkit and the channel.</summary>
        Queued,
        /// <summary>
        /// The message was for this machine (the authority, or a local player): its handler runs here, not over the network.
        /// At once when sent from the main thread outside a message handler; otherwise on the main thread by the next frame.
        /// </summary>
        RanHere,
        /// <summary>Not in a multiplayer session (or the network feature is off on this game version).</summary>
        NoSession,
        /// <summary>Only the authority can send this (ToClients, or ToPlayer for another machine's player).</summary>
        NotAuthority,
        /// <summary>The other machine doesn't have ModdingToolkit (it never answered the hello).</summary>
        NoToolkit,
        /// <summary>The other machine is there, but its hello hasn't arrived yet. Try again shortly.</summary>
        NotReadyYet,
        /// <summary>The other machine has the toolkit but not this channel (the mod isn't installed there).</summary>
        NoChannel,
        /// <summary>
        /// The message is over 1000 bytes and ordered delivery isn't on at both PCs. It is off by default, so this is what a larger
        /// message gets even when both PCs have the newest toolkit. Also returned when the other PC's toolkit is too old for a feature
        /// (<see cref="ModNotify"/> needs 0.4.5 there).
        /// </summary>
        PeerTooOld,
        /// <summary>Over this channel's <see cref="ModChannel.MaxMessageSize"/>, or over what the other machine takes.</summary>
        TooLarge,
        /// <summary>Too much is already waiting to go to that machine (2 MB). Send less, or later.</summary>
        QueueFull,
        /// <summary>No peer or player given, or it has left the session.</summary>
        NoPeer,
        /// <summary>Sent from another thread while the main thread was busy for 5 seconds (a world loading): nothing was sent.</summary>
        Busy,
    }

    /// <summary>
    /// A typed message as its handler gets it (<see cref="ModChannel.On"/>). The bytes are what the sender's write wrote,
    /// after the type byte. Read them with <see cref="Reader"/> inside the handler only.
    /// </summary>
    public sealed class ModMessage
    {
        private readonly ModChannel channel;
        private readonly uint? target;

        internal ModMessage(ModChannel channel, byte type, ModPeer from, uint? target, BinaryReader reader)
        {
            this.channel = channel; Type = type; From = from; this.target = target; Reader = reader;
        }

        /// <summary>The message type the sender gave.</summary>
        public byte Type { get; }
        /// <summary>The machine it came from; null when it ran here.</summary>
        public ModPeer From { get; }
        /// <summary>True when it was sent on this machine and ran here.</summary>
        public bool IsFromThisMachine => From == null;
        /// <summary>True when the session's host sent it (this machine, when it's the authority and the message ran here).</summary>
        public bool IsFromHost => From != null ? From.IsHost : Net.IsAuthority;
        /// <summary>The player a <see cref="ModChannel.ToPlayer"/> message is for; null for other sends, or when that player has gone.</summary>
        public ModPlayer Target => target.HasValue ? Net.PlayerById(target.Value) : null;
        /// <summary>The NetworkId a <see cref="ModChannel.ToPlayer"/> message is for, even when that player has gone; null for other sends.</summary>
        public uint? TargetId => target;
        /// <summary>The message's bytes after the type, UTF-8 strings. Valid inside the handler only.</summary>
        public BinaryReader Reader { get; }

        /// <summary>Reads a player the sender wrote as its NetworkId (a uint). Null when that player isn't in the session.</summary>
        public ModPlayer ReadPlayer() => Net.PlayerById(Reader.ReadUInt32());

        /// <summary>
        /// Reads a player and checks the sender owns it: a client can only act for its own players. On the authority only;
        /// on a client it returns null with one log line, because there the toolkit can't tell who owns a player.
        /// </summary>
        public ModPlayer ReadOwnPlayer()
        {
            var p = ReadPlayer();
            if (!Net.IsAuthority) { ModdingToolkitPlugin.LogSource?.LogOnce("net:readown", "[net] ModMessage.ReadOwnPlayer works on the authority only; it returns null on a client (logged once)"); return null; }
            if (p == null) return null;
            if (From == null) return p.IsLocal ? p : null;
            return !p.IsLocal && p.ConnectionId == From.ConnectionId ? p : null;
        }

        /// <summary>Answers the sender (or runs here, when the message did). Works until the sender leaves.</summary>
        public ModSendResult Reply(byte type, Action<BinaryWriter> write) => From == null ? channel.RunHere(type, write, null) : channel.To(From, type, write);
    }

    public sealed partial class ModChannel
    {
        private readonly Dictionary<byte, Action<ModMessage>> handlers = new Dictionary<byte, Action<ModMessage>>();

        /// <summary>The upper limit for a typed message on this channel, sent or received: 1000 bytes to 1 MB, 64 KB by default.</summary>
        /// <remarks>
        /// <para>
        /// Between PCs the real limit is 1000 bytes unless ordered delivery is on at both. It is off by default, and raising this value doesn't change that:
        /// a larger message is refused with <see cref="ModSendResult.PeerTooOld"/>. Split large data into messages of at most 1000 bytes.
        /// A message that a PC sends to itself has only the limit set here.
        /// </para>
        /// <para>
        /// Sending more than this value gives <see cref="ModSendResult.TooLarge"/>. A larger message from another PC is skipped, with one log line.
        /// Raise it only for channels that need it: it's what any client may send the host.
        /// </para>
        /// </remarks>
        public int MaxMessageSize
        {
            get => ReceiveCap;
            set
            {
                int v = Math.Max(MaxPayload, Math.Min(1024 * 1024, value));
                if (v == ReceiveCap) return;
                ReceiveCap = v;
                NetFeature.CapsChanged();
            }
        }

        /// <summary>Sets the code that handles one type of message on this channel.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c>, on every PC that can receive the type. It handles messages from other PCs and ones this PC sent to itself.
        /// Handlers run on the main thread; an exception from one is logged.
        /// </para>
        /// <para>
        /// On the host, a message can come from any client, so check what it asks before acting. <see cref="ModMessage.ReadOwnPlayer"/>
        /// reads a player only if the sender owns it.
        /// </para>
        /// <para>A message from the network also raises <see cref="Received"/>, which sees every message on the channel: use one style per channel.</para>
        /// </remarks>
        /// <param name="type">A number you choose for this kind of message.</param>
        /// <param name="handler">Gets the message; read its <see cref="ModMessage.Reader"/> inside the handler. It replaces an earlier handler of the type. Null removes it.</param>
        /// <example><code>
        /// var channel = Net.Channel(this);
        /// channel.On(1, message =&gt;
        /// {
        ///     var player = message.ReadOwnPlayer();
        ///     if (player == null) return;
        ///     Logger.LogInfo(player.Name + " asks for " + message.Reader.ReadString());
        /// });
        /// </code></example>
        public void On(byte type, Action<ModMessage> handler)
        {
            lock (handlers)
            {
                if (handler == null) { handlers.Remove(type); return; }
                if (handlers.ContainsKey(type)) ModdingToolkitPlugin.LogSource?.LogInfo($"[net] channel '{Name}': a new handler for message type {type} replaces the old one");
                handlers[type] = handler;
            }
        }

        /// <summary>Sends a message to the PC that decides. On the host and offline, your handler for it runs on this PC.</summary>
        /// <remarks>
        /// <para>
        /// Use it from a client to ask the host for something; the same line then works for the host and in offline play.
        /// <paramref name="write"/> runs at once, on the calling thread; an exception from it reaches you, and nothing is sent.
        /// Called from another thread, the method waits for the main thread.
        /// </para>
        /// <para>
        /// Keep a message, with its type byte, to 1000 bytes. By default a larger one from a client is refused with <see cref="ModSendResult.PeerTooOld"/>.
        /// On the host and offline it still works, up to <see cref="MaxMessageSize"/>, so test with a real client.
        /// </para>
        /// <para>
        /// Messages can arrive in another order than they were sent, as with <see cref="To"/>.
        /// </para>
        /// </remarks>
        /// <param name="type">The message type, as given to <see cref="On"/> on the host.</param>
        /// <param name="write">Writes the content. Null sends the type alone.</param>
        /// <returns>
        /// <see cref="ModSendResult.Queued"/> when it is on its way, which doesn't prove it arrived; <see cref="ModSendResult.RanHere"/> on the host and offline.
        /// Otherwise the reason nothing was sent, for example <see cref="ModSendResult.NoSession"/> on the main menu, <see cref="ModSendResult.NotReadyYet"/> just after joining,
        /// <see cref="ModSendResult.NoToolkit"/> or <see cref="ModSendResult.NoChannel"/> when the host lacks the toolkit or your mod.
        /// </returns>
        /// <example><code>
        /// var channel = Net.Channel(this);
        /// foreach (var player in Net.LocalPlayers)
        /// {
        ///     // The handler reads the same values in the same order: the example at On.
        ///     var result = channel.ToHost(1, writer =&gt; { writer.Write(player.NetworkId); writer.Write("a boat"); });
        ///     if (result != ModSendResult.Queued &amp;&amp; result != ModSendResult.RanHere) Logger.LogWarning("Not sent: " + result);
        /// }
        /// </code></example>
        public ModSendResult ToHost(byte type, Action<BinaryWriter> write) => NetFeature.TypedToHost(this, Build(type, write));

        /// <summary>To one machine. A null or departed peer is <see cref="ModSendResult.NoPeer"/>, never this machine.</summary>
        /// <remarks>
        /// Messages between PCs can arrive in another order than they were sent: Crossplay, Game Pass and direct-IP games don't keep
        /// the order. When it matters, send the whole state, or number your messages and drop the older ones.
        /// </remarks>
        public ModSendResult To(ModPeer peer, byte type, Action<BinaryWriter> write) => NetFeature.TypedTo(this, peer, Build(type, write));

        /// <summary>Sends a message from the host to every client that has this channel.</summary>
        /// <remarks>
        /// <para>
        /// It does not run your handler on the host, also not for the host's own players: apply the change there yourself.
        /// A client who joins later doesn't get it; send your current state to them from <see cref="PeerJoined"/>.
        /// </para>
        /// <para>
        /// Messages can arrive in another order than they were sent, as with <see cref="To"/>.
        /// </para>
        /// <para>
        /// <paramref name="write"/> runs at once, on the calling thread. Keep a message, with its type byte, to 1000 bytes:
        /// by default a larger one reaches no client, and the result is 0. See <see cref="MaxMessageSize"/>.
        /// </para>
        /// </remarks>
        /// <param name="type">The message type, as given to <see cref="On"/> on the clients.</param>
        /// <param name="write">Writes the content. Null sends the type alone.</param>
        /// <returns>
        /// The number of PCs it was queued for. 0 on a client, offline, on the main menu, when no client has the channel, or when the message is too large.
        /// </returns>
        /// <example><code>
        /// var channel = Net.Channel(this);
        /// if (Net.IsAuthority)
        /// {
        ///     int reached = channel.ToClients(2, writer =&gt; writer.Write(true));
        ///     Logger.LogInfo("Told " + reached + " PCs");
        /// }
        /// </code></example>
        public int ToClients(byte type, Action<BinaryWriter> write) => NetFeature.TypedToClients(this, Build(type, write));

        /// <summary>
        /// To the machine one player plays on, marked for that player (<see cref="ModMessage.Target"/>): one machine can
        /// have two split-screen players. A local player's runs here. Authority only for another machine's player.
        /// Messages can arrive in another order than they were sent, as with <see cref="To"/>.
        /// </summary>
        public ModSendResult ToPlayer(ModPlayer player, byte type, Action<BinaryWriter> write) => NetFeature.TypedToPlayer(this, player, Build(type, write));

        internal ModSendResult RunHere(byte type, Action<BinaryWriter> write, uint? target)
        {
            var data = Build(type, write);
            if (data.Length > MaxMessageSize) return ModSendResult.TooLarge;
            NetFeature.RunHere(this, data, target);
            return ModSendResult.RanHere;
        }

        internal bool HasHandler(byte type) { lock (handlers) return handlers.ContainsKey(type); }

        /// <summary>[type][what write wrote]: Cheats Menu's format, so it ports without a protocol change.</summary>
        private static byte[] Build(byte type, Action<BinaryWriter> write)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, new UTF8Encoding(false)))
            {
                w.Write(type);
                write?.Invoke(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>Runs the handler for a typed message, on the main thread. From is null when it ran here.</summary>
        internal void Dispatch(ModPeer from, uint? target, byte[] data)
        {
            if (data == null || data.Length < 1) return;
            Action<ModMessage> h;
            lock (handlers) handlers.TryGetValue(data[0], out h);
            if (h == null) return;
            using (var ms = new MemoryStream(data, 1, data.Length - 1, false))
            using (var r = new BinaryReader(ms, new UTF8Encoding(false)))
            {
                var m = new ModMessage(this, data[0], from, target, r);
                NetFeature.DispatchDepth++;
                try { Callbacks.Guard(Owner, "channel " + Name + " message type " + data[0], () => h(m)); }
                finally { NetFeature.DispatchDepth--; }
            }
        }
    }
}
