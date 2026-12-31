using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>Who decides, and how mods talk across machines. Read the properties when you need them; never cache them in Awake.</summary>
    public static class Net
    {
        /// <summary>True on the PC that decides: the host, or offline play, while a world session exists.</summary>
        /// <remarks>
        /// <para>
        /// Check it before changing things that everyone in the session should see. Read it at that moment; it is false in <c>Awake</c>.
        /// It is also true with split-screen players, who share this PC.
        /// </para>
        /// <para>
        /// False on an online client, on the main menu before any session, and when the game's network state can't be read.
        /// It can stay true for a moment on the main menu while the game leaves a session: accepting a Steam invite inside a world
        /// loads the menu and runs slot selection before the old session ends.
        /// </para>
        /// </remarks>
        /// <example><code>
        /// ModConsole.Add(this, "role", "Says whether this PC decides", call =&gt;
        ///     call.Reply(Net.IsAuthority ? "This PC decides." : "The host decides."));
        /// </code></example>
        public static bool IsAuthority => Safe(() => NetFeature.IsAuthority(), false);

        /// <summary>
        /// True on the host from the moment someone on another PC connects, before their character is there.
        /// False offline, for a guest, and with split-screen players only.
        /// </summary>
        public static bool HasGuests => Safe(() => NetFeature.HasGuests(), false);

        /// <summary>True in offline play (including split-screen).</summary>
        public static bool IsOffline => Safe(() => NetFeature.IsOffline(), false);

        /// <summary>True when connected to someone else's game.</summary>
        public static bool IsOnlineClient => Safe(() => NetFeature.IsOnlineClient(), false);

        /// <summary>True while a world session exists (offline, hosting or joined).</summary>
        public static bool InSession => Safe(() => NetFeature.InSession(), false);

        /// <summary>The players on this PC, player 1 first. One entry, or more with split screen.</summary>
        /// <remarks>
        /// <para>
        /// Read it on the main thread when you need it. Each read builds a new list, so don't keep it.
        /// It is the same call on the host and on a client, and lists only this PC's players.
        /// </para>
        /// <para>
        /// Empty, never null, outside a session (the main menu), before the game has spawned the players, and when they can't be read.
        /// </para>
        /// </remarks>
        /// <example><code>
        /// foreach (var player in Net.LocalPlayers)
        ///     Logger.LogInfo((player.LocalIndex + 1) + ": " + player.Name);
        /// </code></example>
        public static IReadOnlyList<ModPlayer> LocalPlayers => Safe(() => NetFeature.LocalPlayers(), NoPlayers);

        /// <summary>Every player this machine knows about: its own and, online, the remote ones the game has spawned here. On the authority that is everyone in the session.</summary>
        public static IReadOnlyList<ModPlayer> Players => Safe(() => NetFeature.Players(), NoPlayers);

        /// <summary>Remote machines with ModdingToolkit that answered the toolkit's hello. On a client: at most the host.</summary>
        public static IReadOnlyList<ModPeer> Peers => Safe(() => NetFeature.Peers(), NoPeers);

        /// <summary>On a client: whether the host has ModdingToolkit (Unknown until the hello or its timeout). On the authority: Present.</summary>
        public static PeerState HostToolkit => Safe(() => NetFeature.HostToolkit(), PeerState.Unknown);

        /// <summary>Gets your mod's channel for messages between PCs.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c> on every PC, and add the handlers with <see cref="ModChannel.On"/> there.
        /// Then send with <see cref="ModChannel.ToHost"/>, <see cref="ModChannel.ToClients"/> or <see cref="ModChannel.ToPlayer"/>.
        /// <see cref="ModChannel.SendToHost"/> and the other <c>Send</c> methods send bytes you built yourself, and are read with <see cref="ModChannel.Received"/>.
        /// </para>
        /// <para>The other PC needs ModdingToolkit and a mod that opened the same channel. Offline nothing is sent over a network.</para>
        /// </remarks>
        /// <param name="mod">Your plugin.</param>
        /// <param name="name">The channel's name. Null or empty uses your plugin's GUID. To open several, start each name with the GUID, so that no other mod uses it.</param>
        /// <returns>The channel. The same name gives the same channel.</returns>
        /// <exception cref="System.ArgumentNullException"><paramref name="mod"/> is null.</exception>
        /// <exception cref="System.InvalidOperationException">The name clashes with another channel's internal number; choose another.</exception>
        /// <example><code>
        /// private const byte Ping = 1;
        /// private ModChannel channel;
        ///
        /// private void Awake()
        /// {
        ///     channel = Net.Channel(this);
        ///     channel.On(Ping, message =&gt;
        ///     {
        ///         int number = message.Reader.ReadInt32();
        ///         Logger.LogInfo("Ping " + number + (message.IsFromThisMachine ? " from this PC" : " from " + message.From.Name));
        ///     });
        /// }
        /// </code></example>
        public static ModChannel Channel(PluginBase mod, string name = null) => NetFeature.Channel(mod, name);

        /// <summary>The <see cref="ModPlayer"/> of a game <c>PlayerController</c>.</summary>
        /// <remarks>
        /// Use it in patches that get a controller from the game. It works for this PC's players and for remote players the game has spawned here.
        /// Call it on the main thread.
        /// </remarks>
        /// <param name="controller">The game's <c>PlayerController</c>. It is typed <c>object</c> so that mods without the game DLLs can pass it on.</param>
        /// <returns>The player, or null for null, another kind of object, a destroyed controller, one not on the network yet, and on any failure.</returns>
        /// <example><code>
        /// static void Postfix(PlayerController __instance)
        /// {
        ///     var player = Net.PlayerFor(__instance);
        ///     if (player == null || !player.IsLocal) return;
        ///     UnityEngine.Debug.Log(player.Name);
        /// }
        /// </code></example>
        public static ModPlayer PlayerFor(object controller) => Safe(() => ModdingToolkit.Players.For(controller), null);

        /// <summary>The player with that <see cref="ModPlayer.NetworkId"/> (the same on every machine), or null.</summary>
        public static ModPlayer PlayerById(uint networkId) => Safe(() => ModdingToolkit.Players.ByNetworkId(networkId), null);

        /// <summary>
        /// Whether the machine that decides runs the ToolkitMod with that GUID: this machine on the host and offline, the host
        /// on an online client (false until its hello arrives, and when it has no ModdingToolkit). Only ToolkitMods count, on
        /// every machine, because peers report only those.
        /// </summary>
        public static bool HostHasMod(string guid) => Safe(() =>
        {
            if (string.IsNullOrEmpty(guid)) return false;
            if (NetFeature.IsAuthority()) return HereHas(guid);
            if (!NetFeature.IsOnlineClient()) return false;
            foreach (var p in NetFeature.Peers()) if (p.IsHost) return p.HasMod(guid);
            return false;
        }, false);

        /// <summary>Whether a ToolkitMod with that GUID is loaded on this machine, or it's ModdingToolkit's own: the same answer
        /// <see cref="ModPeer.HasMod"/> gives for a remote machine.</summary>
        internal static bool HereHas(string guid)
        {
            if (guid == MyPluginInfo.PLUGIN_GUID) return true;
            try { return guid != null && PluginTable.TryGet(guid, out var i) && i.Instance is ToolkitMod; }
            catch { return false; }
        }

        /// <summary>
        /// The ID a game connection carries (the game's HawkConnection, passed as object), for checks that run before the player has
        /// a character, such as a ban at authentication or an RPC's sender. This machine's own connection gives this machine's own
        /// account (as for its players). Unknown for null, a non-connection, a client asking about anyone but itself and the host, or
        /// off the main thread. Never throws.
        /// </summary>
        public static ModPlatformId PlatformIdOf(object connection) { try { return PlayerIdentity.OfConnection(connection); } catch { return default; } }

        /// <summary>
        /// <see cref="PlatformIdOf"/> that also says whether the answer can be trusted. True: the connection was read; id is its ID,
        /// or Unknown when that kind of connection has none. False, with Unknown: it couldn't be found out (the read failed, the
        /// account isn't signed in yet, not a connection, a client asking about anyone but itself and the host, or off the main
        /// thread). Never throws. (0.7.0)
        /// </summary>
        public static bool TryPlatformIdOf(object connection, out ModPlatformId id)
        {
            try { return PlayerIdentity.TryOfConnection(connection, out id); }
            catch { id = default; return false; }
        }

        // Only the host knows which connection owns a player: on a client every ConnectionId reads 0 (GameNet.cs), and the
        // host peer's id there is the client's own id for its host connection (0 on Steam, a counter on EOS).
        internal static ModPeer PeerOf(ModPlayer player)
        {
            if (player == null || player.IsLocal || !NetFeature.IsAuthority()) return null;
            foreach (var p in NetFeature.Peers()) if (p.ConnectionId == player.ConnectionId) return p;
            return null;
        }

        private static readonly ModPlayer[] NoPlayers = new ModPlayer[0];
        private static readonly ModPeer[] NoPeers = new ModPeer[0];
        private static bool warned;

        // NetFeature touches HawkNetworking; on a game build without the members it needs, the call fails when it's compiled.
        // Callers get the default, and one warning is logged.
        private static T Safe<T>(Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception e)
            {
                if (!warned) { warned = true; ModdingToolkitPlugin.LogSource?.LogWarning("Net facade unavailable on this game build: " + e.GetType().Name + ": " + e.Message); }
                return fallback;
            }
        }

        /// <summary>A remote machine with the toolkit is ready for channel traffic.</summary>
        public static event Action<ModPeer> PeerReady { add => NetFeature.PeerReady += value; remove => NetFeature.PeerReady -= value; }

        /// <summary>A remote machine left, or the session ended.</summary>
        public static event Action<ModPeer> PeerLeft { add => NetFeature.PeerLeft += value; remove => NetFeature.PeerLeft -= value; }

        /// <summary>A world session started (offline, hosting or joined) or ended.</summary>
        public static event Action SessionChanged { add => NetFeature.SessionChanged += value; remove => NetFeature.SessionChanged -= value; }

        /// <summary>
        /// On the host, main thread: a mod's <see cref="ModPlayer.Disconnect"/> answered Done. Raised once per such call, as it
        /// answers; the player leaves then, or about 4 s later when there's a message. For audits of kicks that other mods start.
        /// </summary>
        public static event Action<ModDisconnecting> Disconnecting { add => SessionExit.Started += value; remove => SessionExit.Started -= value; }
    }

    /// <summary>Whether a remote machine has something: not known yet, there, or not there (timed out).</summary>
    public enum PeerState { Unknown, Present, Absent }

    /// <summary>A remote machine running ModdingToolkit. No game types; compare by <see cref="Id"/>.</summary>
    public sealed class ModPeer
    {
        internal ModPeer(uint connectionId, string name, bool isHost) { ConnectionId = connectionId; Name = name ?? ""; IsHost = isHost; }
        internal readonly HashSet<string> Channels = new HashSet<string>();
        internal readonly Dictionary<string, string> Mods = new Dictionary<string, string>();
        // From the hello, on the main thread; read from any thread (WorldSync picks the wire version by it).
        internal volatile string ToolkitVersion = "";

        public uint ConnectionId { get; }
        public string Id => ConnectionId.ToString();
        public string Name { get; }
        /// <summary>True when this peer is the session's host.</summary>
        public bool IsHost { get; }
        /// <summary>Whether the peer opened a channel of that name.</summary>
        public bool HasChannel(string name) => Channels.Contains(name);
        /// <summary>The peer's ToolkitMods by GUID, with versions, from its hello.</summary>
        public IReadOnlyDictionary<string, string> ModVersions => Mods;
        /// <summary>Whether the peer runs the ToolkitMod with that GUID (from its hello). Every peer runs ModdingToolkit itself.</summary>
        public bool HasMod(string guid) => guid != null && (Mods.ContainsKey(guid) || guid == MyPluginInfo.PLUGIN_GUID);
        public override string ToString() => $"{Name} ({Id}{(IsHost ? ", host" : "")})";
    }

    /// <summary>
    /// A named message channel between machines, over one custom game message id. Payloads are byte arrays, at most
    /// <see cref="MaxPayload"/> bytes. Offline nothing goes on the wire: local players are on this machine, so handle them directly.
    /// Received fires on the main thread with a copy of the payload; handlers are guarded.
    /// </summary>
    public sealed partial class ModChannel
    {
        internal ModChannel(string name, PluginBase owner) { Name = name; Owner = owner; }
        internal PluginBase Owner { get; }
        /// <summary>The largest message this channel takes from the message layer (MaxMessageSize, 64 KB by default).</summary>
        internal volatile int ReceiveCap = 64 * 1024;

        public const int MaxPayload = 1000;
        public string Name { get; }

        /// <summary>On a client: whether the host opened this channel. On the authority: Present.</summary>
        public PeerState HostHasChannel => NetFeature.HostHasChannel(this);

        public void SendToHost(byte[] payload) => NetFeature.SendToHost(this, payload);
        public void SendToClients(byte[] payload) => NetFeature.SendToClients(this, payload);
        public void SendTo(ModPeer peer, byte[] payload) => NetFeature.SendTo(this, peer, payload);

        /// <summary>A message arrived: the sending peer and the payload.</summary>
        public event Action<ModPeer, byte[]> Received;
        /// <summary>A peer that has this channel became ready (send it your state here).</summary>
        public event Action<ModPeer> PeerJoined;

        internal void RaiseReceived(ModPeer from, byte[] data) => Callbacks.Guard(Owner, "channel " + Name, () => Received?.Invoke(from, data));
        internal void RaisePeerJoined(ModPeer peer) => Callbacks.Guard(Owner, "channel " + Name, () => PeerJoined?.Invoke(peer));
    }

    /// <summary>
    /// Who has to install the whole mod for an online game. A mod can be used online with any of these values. The toolkit logs it at
    /// session start and doesn't enforce it; the catalog mirrors it as x_cwan_network.
    /// </summary>
    public enum NetworkSide
    {
        /// <summary>Your friends don't have to install it, because it changes nothing in their game.</summary>
        Local,
        /// <summary>The host has to install it. Friends who join don't, but may have it for extras.</summary>
        Host,
        /// <summary>Every player has to install it.</summary>
        Everyone,
    }

    /// <summary>Declares a plugin's <see cref="NetworkSide"/>. Put it on the class with [BepInPlugin].</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ModNetworkAttribute : Attribute
    {
        public ModNetworkAttribute(NetworkSide side) { Side = side; }
        public NetworkSide Side { get; }
        /// <summary>Bump only when the mod's wire format changes.</summary>
        public int Protocol { get; set; } = 1;
    }
}
