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
        /// The other machine's toolkit can't take this: over 1000 bytes needs ordered delivery on both, or a toolkit feature it
        /// predates (<see cref="ModNotify"/> needs 0.4.5 there).
        /// </summary>
        PeerTooOld,
        /// <summary>Over what the other machine takes, or over 1 MB.</summary>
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

        /// <summary>
        /// The largest message this channel takes from another machine, 1000 bytes to 1 MB (64 KB by default). Larger ones
        /// are skipped, with one log line. Raise it only for channels that need it: it's what any client may send the host.
        /// </summary>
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

        /// <summary>
        /// Handles messages of one type: from other machines and ones that ran here. One handler per type; another replaces
        /// it (with a log line), and null removes it. Handlers run on the main thread. A message that came over the network
        /// also reaches <see cref="Received"/>, which sees every message on the channel: use one style per channel.
        /// </summary>
        public void On(byte type, Action<ModMessage> handler)
        {
            lock (handlers)
            {
                if (handler == null) { handlers.Remove(type); return; }
                if (handlers.ContainsKey(type)) ModdingToolkitPlugin.LogSource?.LogInfo($"[net] channel '{Name}': a new handler for message type {type} replaces the old one");
                handlers[type] = handler;
            }
        }

        /// <summary>
        /// To the session's host; runs here on the authority. <paramref name="write"/> runs at once, on this thread; an
        /// exception from it reaches you, and nothing is sent. From another thread the call waits for the main thread.
        /// </summary>
        public ModSendResult ToHost(byte type, Action<BinaryWriter> write) => NetFeature.TypedToHost(this, Build(type, write));

        /// <summary>To one machine. A null or departed peer is <see cref="ModSendResult.NoPeer"/>, never this machine.</summary>
        public ModSendResult To(ModPeer peer, byte type, Action<BinaryWriter> write) => NetFeature.TypedTo(this, peer, Build(type, write));

        /// <summary>To every client that has this channel (authority only). Returns how many machines it was queued to.</summary>
        public int ToClients(byte type, Action<BinaryWriter> write) => NetFeature.TypedToClients(this, Build(type, write));

        /// <summary>
        /// To the machine one player plays on, marked for that player (<see cref="ModMessage.Target"/>): one machine can
        /// have two split-screen players. A local player's runs here. Authority only for another machine's player.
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
