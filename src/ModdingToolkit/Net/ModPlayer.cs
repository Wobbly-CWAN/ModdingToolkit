using System;
using System.Globalization;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>One player in the current session, on this PC or on another.</summary>
    /// <remarks>
    /// <para>
    /// Get one from <see cref="Net.LocalPlayers"/>, <see cref="Net.Players"/>, <see cref="Net.PlayerFor"/> or <see cref="ConsoleCall.Player"/>.
    /// Every PC lists the players it knows: its own and, in an online session, the remote ones.
    /// </para>
    /// <para>
    /// Two objects are the same player when <see cref="Equals(ModPlayer)"/> says so, which compares <see cref="NetworkId"/>.
    /// Don't compare with <c>==</c>: the toolkit can make a new object for the same player, for example when the name changes.
    /// <see cref="Name"/> and the other identifying values don't change on an object you keep, so read the player again when you need fresh ones.
    /// </para>
    /// <para>
    /// To name a player to another PC, send <see cref="NetworkId"/> in your message and read it there with <see cref="ModMessage.ReadPlayer"/>.
    /// </para>
    /// </remarks>
    /// <example><code>
    /// foreach (var player in Net.Players)
    ///     Logger.LogInfo(player.Name + " (" + player.Id + ")" + (player.IsLocal ? " is on this PC" : ""));
    /// </code></example>
    public sealed class ModPlayer : IEquatable<ModPlayer>
    {
        internal ModPlayer(object controller, uint networkId, int localIndex, bool isLocal, uint connectionId, int localPlayerId, string name,
            bool hasConnection)
        {
            GameController = controller; NetworkId = networkId; LocalIndex = localIndex; IsLocal = isLocal;
            ConnectionId = connectionId; LocalPlayerId = localPlayerId; Name = name ?? "";
            HasConnection = hasConnection;
        }

        /// <summary>The game's <c>PlayerController</c>, typed <c>object</c> so that mods without the game DLLs can still use <see cref="ModPlayer"/>.</summary>
        /// <remarks>
        /// Turn it into the game type with <see cref="ModInterop.As{T}"/>, which works on Steam and on Game Pass.
        /// It is the controller, not the character body. After the player leaves or the world changes, the controller is destroyed
        /// and <see cref="IsValid"/> is false.
        /// </remarks>
        /// <example><code>
        /// foreach (var player in Net.LocalPlayers)
        /// {
        ///     var controller = ModInterop.As&lt;PlayerController&gt;(player.GameController);
        ///     if (controller) Logger.LogInfo(controller.GetPlayerName());
        /// }
        /// </code></example>
        public object GameController { get; }

        /// <summary>A number for this player that is the same on every PC in the session.</summary>
        /// <remarks>
        /// The host gives it out, and no two players in a session share it, so use it to name a player in channel messages.
        /// It holds for the session only: a later session can give the same number to someone else, so drop
        /// per-player state on <see cref="Net.SessionChanged"/>. 0 is a valid number.
        /// <see cref="Net.PlayerById"/> finds the player again.
        /// </remarks>
        public uint NetworkId { get; }

        /// <summary>0 for the first local player on this PC, 1 for the second split-screen player, and so on; -1 for remote players.</summary>
        public int LocalIndex { get; }

        /// <summary>True when this player plays on this PC, including a split-screen player.</summary>
        /// <remarks>Check it before doing something that belongs on the player's own screen. It is not the same as being the host: a client's own players are local too.</remarks>
        public bool IsLocal { get; }

        /// <summary>The first local player on this PC (the one who started the game).</summary>
        public bool IsPrimary => IsLocal && LocalIndex == 0;

        /// <summary>True for the primary player on the authority machine: the one person allowed to change host rules.</summary>
        public bool CanChangeHostRules => IsPrimary && Net.IsAuthority;

        /// <summary>The player's display name, as the game shows it.</summary>
        /// <remarks>
        /// Never null; empty when the game gives none. Two players can have the same name, so don't use it as a key: see <see cref="Id"/>.
        /// It is read when the object is made and doesn't change on it.
        /// </remarks>
        public string Name { get; }

        /// <summary>
        /// The game's connection id of this player's machine, as the authority sees it. Players on one PC share it.
        /// Meaningful on the authority only: the game doesn't tell clients who owns what, so on an online client it's
        /// 0 for every player. Use <see cref="NetworkId"/> to tell players apart.
        /// </summary>
        public uint ConnectionId { get; }

        /// <summary>False when the owner wasn't read: <see cref="ConnectionId"/> is then 0 without meaning the first client.</summary>
        internal bool HasConnection { get; }

        /// <summary>
        /// The game's local player id on that machine. Meaningful for this PC's own players, and on the authority for
        /// everyone; on an online client remote players read 0, because the game sends the id only to the machine
        /// that owns the player.
        /// </summary>
        public int LocalPlayerId { get; }

        /// <summary><see cref="NetworkId"/> as text, the same on every PC in the session.</summary>
        /// <remarks>
        /// Use it (or <see cref="NetworkId"/>) as the key for per-player state, never <see cref="LocalIndex"/>.
        /// It is for one session only and is not an account ID; see <see cref="PlatformId"/> for that.
        /// </remarks>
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
        /// An increase switches achievements off for good, so added money can't earn them: on the host or offline in the loaded world, on an online client in the
        /// player's own world (backed up first; if that world can't be marked, nothing changes and the result is Failed). Taking never
        /// does. Another machine's player: Unavailable (ExchangeMoney handles them). <paramref name="done"/> runs exactly once,
        /// before this returns. Never throws. Doesn't check <see cref="ModPermissions"/>: that is the caller's job.
        /// Taking more than there is empties the balance; <see cref="TakeMoney"/> takes all or nothing.
        /// </summary>
        public void AddMoney(PluginBase mod, int amount, Action<ModMoneyResult> done = null) => PlayerMoney.Change(this, mod, false, amount, done);

        /// <summary>Sets the money (0..2,147,483,647) of one of this PC's players. Same rules as <see cref="AddMoney"/>; a negative amount is Failed.</summary>
        public void SetMoney(PluginBase mod, int amount, Action<ModMoneyResult> done = null) => PlayerMoney.Change(this, mod, true, amount, done);

        /// <summary>
        /// Adds amount (set: false) or sets the balance (set: true) for any player, from the host or offline (a client: this PC's
        /// players only). done runs exactly once on the main thread: before this returns for this PC's players, for players
        /// without the toolkit and for refusals the host can tell at once; for another PC's player with toolkit 0.4.10 or later,
        /// when her PC answers. A raise for her asks her first ("Accept" / "No thanks", 60 s) unless her save is marked already;
        /// on accept her save is backed up and marked (achievements stay off in it), then the money added. Taking never asks and never marks. A player
        /// without the toolkit can't be asked, so a raise for her is refused (NoToolkit); a take uses the game's own path, from
        /// the host's copy (Estimated). Inside a console command the receiver sees the name of the player who ran it, else the
        /// mod's name. Never throws. Doesn't check ModPermissions. The money doesn't come from anyone: the actor's balance and the
        /// host's don't change. It adds, takes or sets this player's balance as the host allows. No money leaves anyone: it's a
        /// change the host grants, not a transfer. After she says "No thanks" or a gift times out, her PC refuses new gifts for
        /// 30 s (<see cref="ModMoneyOutcome.RecentlyRefused"/>).
        /// Taking more than there is empties the balance; <see cref="TakeMoney"/> takes all or nothing.
        /// A minus amount is a host's correction, not a payment: it takes without asking and can take less than was asked, so a shop
        /// uses <see cref="TakeMoney"/>.
        /// </summary>
        public void ExchangeMoney(PluginBase mod, bool set, int amount, Action<ModMoneyResult> done) => PlayerMoney.ExchangeMoney(this, mod, set, amount, done);

        /// <summary>
        /// Takes exactly <paramref name="amount"/> from this player's money, or nothing. The player's own PC checks the balance, so two
        /// takes at the same moment can't both succeed on money for one. Status Done: all of it was taken. NotEnough: nothing was.
        /// Only Done means paid. When the balance doesn't fall by exactly the amount (another mod may hold it), what moved is put back:
        /// Unchanged when the balance is as before, else Failed, with Before and After as they are.
        /// From the host for anyone, on a guest's PC for its own players. A player on another PC needs ModdingToolkit 0.8.0 or later there;
        /// without it, so also with the plain game, nothing is taken and the outcome is NoToolkit: ask <see cref="CanTakeMoney"/> before
        /// you offer something for money. The player isn't asked, but sees a line saying who took what.
        /// <paramref name="done"/> runs exactly once: before this returns for this PC's players, otherwise when the other PC answers.
        /// With outcome TimedOut (no answer in 10 s) or TargetLeft, and with status NotInWorld for another PC's player, it isn't known
        /// whether the money went.
        /// Throws when mod or done is null or amount is below 1. Doesn't check <see cref="ModPermissions"/> or whether cheats are on. (0.8.0)
        /// </summary>
        public void TakeMoney(PluginBase mod, int amount, Action<ModMoneyResult> done) => PlayerMoney.TakeMoney(this, mod, amount, done);

        /// <summary>
        /// Whether <see cref="TakeMoney"/> can reach the PC that keeps this player's money: true for this PC's players, and on the host
        /// for a player whose PC has ModdingToolkit 0.8.0 or later. False for another PC's player when this PC isn't the host, for a
        /// player who has gone, and off the main thread. Right after someone joins it can be false until the two PCs have greeted each
        /// other. It says nothing about their balance, about cheats or about permission, so a true can still end in NotEnough,
        /// NotInWorld or NoSave. (0.8.0)
        /// </summary>
        public bool CanTakeMoney => PlayerMoney.CanTake(this);

        /// <summary>
        /// Host only: sends this player's PC (everyone on it) out of the session, or only this split-screen guest when asked
        /// (asking for a PC's first player alone still sends the whole PC: the game can't drop that player and keep the guests). A message shows first as the game's banner on
        /// that PC (cut to 200 characters), and the disconnect follows 4 s later; no message: at once. The guest drop works on
        /// Mono hosts only (the Steam and Crossplay exes); a Game Pass host answers Unavailable.
        /// </summary>
        public ModDisconnectResult Disconnect(PluginBase mod, string message = null, bool onlyThisPlayer = false) => SessionExit.Disconnect(this, mod, message, onlyThisPlayer);

        // ---- identity: who this player's machine is, as far as this machine can tell (main thread) ----

        /// <summary>
        /// The ID of this player's machine: a Steam ID (Steam lobbies), an Epic product user ID (the Crossplay exe and Game Pass;
        /// Steam players there too) or an IP address (direct IP). The host knows every machine's, as its connection to that machine
        /// carries it. Any machine knows its own players': the account it signed in with (Steam on the Steam exe, Epic on the
        /// Crossplay exe and Game Pass), also offline and in a direct-IP game. Null when unknown: another machine's player seen from
        /// an online client, a remote player whose connection isn't there yet, Steam or Epic not signed in, off the main thread.
        /// Split-screen players share their machine's. It's an account or an address, not a person: keep it out of logs and screens.
        /// </summary>
        public string PlatformId { get { try { return PlayerIdentity.Of(this).Id; } catch { return null; } } }

        /// <summary>Which kind of ID <see cref="PlatformId"/> is (Unknown when it's null). How far the host can trust each kind: see the README.</summary>
        public ModPlatform Platform { get { try { return PlayerIdentity.Of(this).Platform; } catch { return ModPlatform.Unknown; } } }

        /// <summary>
        /// The platform the player's game says it runs on ("Steam", "XboxWindows", "PlayStation", ...: the game's own names, which a
        /// game update may change), or "" when it hasn't said, on game 0.9.6.5, or off the main thread. Known on every machine. For
        /// display only: any modded game can send any value, and a Steam player on the Crossplay exe says "Steam" while its
        /// <see cref="Platform"/> is Epic.
        /// </summary>
        public string ReportedPlatform { get { try { return PlayerIdentity.Reported(this); } catch { return ""; } } }

        // ---- moving the player (the host, or offline) ----

        /// <summary>
        /// Which way this player's body faces, in degrees around the up axis (as Unity's eulerAngles.y: 0 is +z, 90 is +x). Known on
        /// every machine (a remote player's is replicated, so slightly behind). Null when there's no character, the player has gone,
        /// the body points straight up or down (lying flat), or off the main thread. For placing someone in front of another player:
        /// Teleport(..., Quaternion.Euler(0, yaw + 180, 0)).
        /// </summary>
        public float? Yaw => PlayerReads.Yaw(this);

        /// <summary>
        /// Moves this player's character to <paramref name="position"/> (the feet), facing <paramref name="rotation"/> (null: as now). On
        /// the host for any player, their PC needs no mod; offline for this PC's players; an online client gets NotAuthority. A seated
        /// player is asked out of the seat first (a vehicle exit doesn't knock them out), the destination's chunks and terrain load on
        /// this machine first (up to 12 s, then the move goes on even if the place isn't there yet), and a PC with ModdingToolkit
        /// 0.6.0 or later loads the new area at once instead of bit by bit. <paramref name="done"/> runs
        /// exactly once on the main thread: before this returns when it's refused at once, otherwise
        /// within about 25 s. Called from another thread, it answers Failed at once, on that thread. A rotation must be a valid
        /// quaternion (not default(Quaternion)); it's normalised. Never throws. Doesn't check <see cref="ModPermissions"/>, doesn't
        /// switch achievements off, doesn't tell the player: all of that is the caller's to decide. A job the player is in may fail or
        /// call them back, by the game's own rules. If something put back or put down at the place moves them clear in the same moment,
        /// the answer is Done with the position they ended at. Something that comes back at the place before the player gets there
        /// isn't looked at: they arrive inside it.
        /// </summary>
        public void Teleport(PluginBase mod, UnityEngine.Vector3 position, UnityEngine.Quaternion? rotation = null, Action<ModMoveResult> done = null)
            => PlayerMoves.Teleport(this, mod, position, rotation, done);

        /// <summary>
        /// Moves this player as the other Teleport does. With <paramref name="landOnFeet"/> someone who is lying or knocked out stands up
        /// at the place, and Done means there and standing. Without a rotation they keep the way they face, also when lying. If something
        /// holds them down (a mod's lock), they are moved and the answer is StillLying. (0.8.0)
        /// </summary>
        public void Teleport(PluginBase mod, UnityEngine.Vector3 position, UnityEngine.Quaternion? rotation, bool landOnFeet, Action<ModMoveResult> done = null)
            => PlayerMoves.Teleport(this, mod, position, rotation, done, landOnFeet);

        /// <summary>
        /// Puts this player into a seat of a vehicle. From the host, or you when playing alone; the player's PC needs no mod. Someone in
        /// another seat gets out first, without being knocked out. When the vehicle is over 100 m away, its surroundings load first (up to
        /// 12 s). <paramref name="done"/> runs exactly once on the main thread: before this returns when it's refused at once, otherwise
        /// when the host sees them sit. Done also when they already sit in it, in whichever seat. Passenger is checked at the call: seat the
        /// driver first and wait for Done. The game may swap a parked vehicle for a copy when someone gets in: go on with
        /// <see cref="ModMoveResult.Vehicle"/>. Throws when mod or vehicle is null, or the seat isn't a known one. Doesn't check ModPermissions. (0.8.0)
        /// </summary>
        public void EnterVehicle(PluginBase mod, UnityEngine.GameObject vehicle, ModVehicleSeat seat, Action<ModMoveResult> done = null)
            => PlayerMoves.EnterVehicle(this, mod, vehicle, seat, done);

        /// <summary>
        /// The game's own respawn (as from the pause menu: the respawn point the game picks), with a fresh character. Same rules as
        /// <see cref="Teleport"/>, plus the game's: RespawnNotAllowed while a job or mission holds the player, while they sleep, or in a
        /// game mode without respawns. Done when the new character is there (up to 10 s).
        /// Respawns them now. Where a player who died comes back is <see cref="ModPlayerRespawns.Offer"/>, in the empty world <see cref="ModEmptyWorld.OfferStart"/>.
        /// </summary>
        public void Respawn(PluginBase mod, Action<ModMoveResult> done = null) => PlayerMoves.Respawn(this, mod, null, null, done);

        /// <summary>
        /// A respawn at <paramref name="position"/>, facing <paramref name="rotation"/> (null: facing as before; straight along +z
        /// when the old body lay flat). Same rules as the other Respawn.
        /// Respawns them now. Where a player who died comes back is <see cref="ModPlayerRespawns.Offer"/>, in the empty world <see cref="ModEmptyWorld.OfferStart"/>.
        /// </summary>
        public void Respawn(PluginBase mod, UnityEngine.Vector3 position, UnityEngine.Quaternion? rotation = null, Action<ModMoveResult> done = null)
            => PlayerMoves.Respawn(this, mod, position, rotation, done);

        // ---- state reads: null means this machine can't know (read them on the main thread) ----

        /// <summary>
        /// Where this player's body is, in metres with y up: the character, not the seat or vehicle it sits in (checked for
        /// this machine's players). <see cref="Teleport"/> takes the feet, not this point. Known on every machine; a remote player's is replicated, so
        /// slightly behind. Null when there's no character (not spawned yet,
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
