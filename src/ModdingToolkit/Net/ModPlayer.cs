using System;
using System.Globalization;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// One player in the current session, as the toolkit's menus, commands and channel see them. Every machine lists
    /// the players it knows in <see cref="Net.Players"/> (its own and, in an online session, the remote ones) and its
    /// own in <see cref="Net.LocalPlayers"/>. Players are the same when their <see cref="NetworkId"/> is: to name a
    /// player to another machine, send <see cref="NetworkId"/> in your channel message and find the player there by
    /// it. Never holds a game type in public: mods that want the game's PlayerController use
    /// <see cref="GameController"/> and cast it themselves.
    /// </summary>
    public sealed class ModPlayer : IEquatable<ModPlayer>
    {
        internal ModPlayer(object controller, uint networkId, int localIndex, bool isLocal, uint connectionId, int localPlayerId, string name)
        {
            GameController = controller; NetworkId = networkId; LocalIndex = localIndex; IsLocal = isLocal;
            ConnectionId = connectionId; LocalPlayerId = localPlayerId; Name = name ?? "";
        }

        /// <summary>The game's PlayerController, typed object so toolkit-only mods don't need the game DLLs.</summary>
        public object GameController { get; }

        /// <summary>
        /// The network id the host gave this player's PlayerController. Every machine in the session sees the same
        /// value, and no two players in a session share it, so this is how mods name a player in channel messages.
        /// It holds for the session only: a later session can give the same number to someone else, so drop
        /// per-player state on <see cref="Net.SessionChanged"/>.
        /// </summary>
        public uint NetworkId { get; }

        /// <summary>0 for the first local player on this PC, 1 for the second split-screen player, and so on; -1 for remote players.</summary>
        public int LocalIndex { get; }

        /// <summary>True when this player plays on this PC.</summary>
        public bool IsLocal { get; }

        /// <summary>The first local player on this PC (the one who started the game).</summary>
        public bool IsPrimary => IsLocal && LocalIndex == 0;

        /// <summary>True for the primary player on the authority machine: the one person allowed to change host rules.</summary>
        public bool CanChangeHostRules => IsPrimary && Net.IsAuthority;

        /// <summary>Display name, as the game shows it.</summary>
        public string Name { get; }

        /// <summary>
        /// The game's connection id of this player's machine, as the authority sees it. Players on one PC share it.
        /// Meaningful on the authority only: the game doesn't tell clients who owns what, so on an online client it's
        /// 0 for every player. Use <see cref="NetworkId"/> to tell players apart.
        /// </summary>
        public uint ConnectionId { get; }

        /// <summary>
        /// The game's local player id on that machine. Meaningful for this PC's own players, and on the authority for
        /// everyone; on an online client remote players read 0, because the game sends the id only to the machine
        /// that owns the player.
        /// </summary>
        public int LocalPlayerId { get; }

        /// <summary><see cref="NetworkId"/> as text: the same on every machine in the session. Key per-player state on this (or on NetworkId), never on LocalIndex.</summary>
        public string Id => NetworkId.ToString(CultureInfo.InvariantCulture);

        /// <summary>False once the game has destroyed this player's controller (left, dropped out, scene change).</summary>
        public bool IsValid => GameController is UnityEngine.Object o && o != null;

        /// <summary>
        /// The machine this remote player plays on, when it runs ModdingToolkit. Known on the host only: null on an online
        /// client (a client can't tell which machine owns a player; use <see cref="Net.HostHasMod"/> for the host), for this
        /// machine's own players, and when that machine has no toolkit.
        /// </summary>
        public ModPeer Peer { get { try { return Net.PeerOf(this); } catch { return null; } } }

        /// <summary>
        /// Whether this player's machine runs the ToolkitMod with that GUID: for this machine's players, whether it's loaded
        /// here; for a remote player on the host, whether its peer reported it. False when unknown, which includes every remote
        /// player on an online client.
        /// </summary>
        public bool HasMod(string guid) => IsLocal ? Net.HereHas(guid) : Peer?.HasMod(guid) == true;

        /// <summary>
        /// Shakes this player's camera the way the game does for explosions and quakes: the camera jumps up to
        /// <paramref name="strength"/> metres (and tilts up to that many degrees) each frame, easing in over
        /// <paramref name="buildUp"/> seconds, holding for <paramref name="seconds"/>, then easing out over the same build-up
        /// time, so it lasts seconds + buildUp. Works for this PC's players everywhere, and on the host for remote players too
        /// (through the game's own message, so their machine needs no mod). A new shake replaces one in progress. Returns false
        /// when it can't: a remote player seen from a client, a player that's gone or has no camera yet, or a game version
        /// without it.
        /// </summary>
        public bool ShakeCamera(float seconds, float strength, float buildUp = 0f) => PlayerActions.Shake(this, seconds, strength, buildUp);

        // ---- money ----

        /// <summary>
        /// The player's money as this machine knows it: on the player's own PC their real balance (Space's balance in Space); on the host,
        /// for a remote player, the host's copy, which lags behind purchases made on that player's PC. Null on a client for another
        /// machine's player, outside a free-roam world, before the save has loaded, or off the main thread. In Space with another mod
        /// holding the balance shown (Cheats Menu's Infinite money), the value shown.
        /// </summary>
        public int? Money => PlayerMoney.Read(this);

        /// <summary>
        /// Adds amount (negative takes away) to the money of one of this PC's players; the balance stays within 0..2,147,483,647.
        /// An increase switches achievements off for good (D44): on the host or offline in the loaded world, on an online client in the
        /// player's own world (backed up first; if that world can't be marked, nothing changes and the result is Failed). Taking never
        /// does. Another machine's player: Unavailable in 0.4.9 (a later toolkit adds them). <paramref name="done"/> runs exactly once,
        /// before this returns. Never throws. Doesn't check <see cref="ModPermissions"/>: that is the caller's job.
        /// </summary>
        public void AddMoney(PluginBase mod, int amount, Action<ModMoneyResult> done = null) => PlayerMoney.Change(this, mod, false, amount, done);

        /// <summary>Sets the money (0..2,147,483,647) of one of this PC's players. Same rules as <see cref="AddMoney"/>; a negative amount is Failed.</summary>
        public void SetMoney(PluginBase mod, int amount, Action<ModMoneyResult> done = null) => PlayerMoney.Change(this, mod, true, amount, done);

        // ---- state reads: null means this machine can't know (read them on the main thread) ----

        /// <summary>
        /// Where this player's body is: the character, not the seat or vehicle it sits in (checked for this machine's
        /// players). Known on every machine; a remote player's is replicated, so slightly behind. Null when there's no character (not spawned yet,
        /// dead and waiting to respawn, an arcade game), the player has gone, or off the main thread.
        /// </summary>
        public UnityEngine.Vector3? Position => PlayerReads.Position(this);

        /// <summary>
        /// Dead, until the respawn. The game tells every machine, and the toolkit follows its death and spawn events for
        /// every player it has seen, so this stays true after the game removes the dead character (0 to 2 s later) and
        /// turns false at the respawn. Null when there's no character for another reason (not spawned yet, a respawn from
        /// the pause menu, an arcade game) or the death came before this machine first saw the player.
        /// </summary>
        public bool? IsDead => PlayerReads.Dead(this);

        /// <summary>
        /// Knocked out (by a hit or a fall; not letting go on purpose). Only the host knows: on a client it's null for
        /// every player, its own included.
        /// </summary>
        public bool? IsKnockedOut => PlayerReads.KnockedOut(this);

        /// <summary>
        /// Seated in anything the game seats a player in: a vehicle, but also a bed, a toilet, a swing, a cinema seat, the
        /// changing room or a ride such as the frog. Known on every machine. It can flicker for a frame when the game swaps
        /// a vehicle.
        /// </summary>
        public bool? IsSeated => PlayerReads.Seated(this);

        /// <summary>In water. Known on every machine.</summary>
        public bool? InWater => PlayerReads.InWater(this);

        /// <summary>
        /// In a cutscene that holds the player still. The host knows it for every player, a client for its own players
        /// only; null otherwise, and on game 0.9.6.5, which doesn't keep it.
        /// </summary>
        public bool? InCutscene => PlayerReads.InCutscene(this);

        /// <summary>True when both are the same player: the same <see cref="NetworkId"/>.</summary>
        public bool Equals(ModPlayer other) => other != null && other.NetworkId == NetworkId;
        public override bool Equals(object obj) => Equals(obj as ModPlayer);
        public override int GetHashCode() => NetworkId.GetHashCode();
        public override string ToString() => $"{Name} ({Id}{(IsLocal ? ", local " + LocalIndex : "")})";
    }
}
