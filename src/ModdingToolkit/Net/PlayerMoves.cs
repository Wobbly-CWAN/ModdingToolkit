using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The host's (and offline) moves and respawns behind <see cref="ModPlayer.Teleport"/> and Respawn: the checks that answer
    /// at once, then one step per frame (out of the seat, load the destination, check again, move, verify). Getting into a vehicle
    /// (<see cref="ModPlayer.EnterVehicle"/>, and the end of <see cref="ModVehicles.MovePlayers"/>) is a third kind in the same table.
    /// </summary>
    internal static class PlayerMoves
    {
        private enum Step { Exit, Load, Recheck, Act, Verify }
        private enum LoadStep { Chunk, TerrainFirst, TerrainUpdate, Terrain }

        private sealed class Move
        {
            internal readonly int Order = ++asked;   // moves advance in the order they were asked for
            internal ModPlayer Player;
            internal PluginBase Mod;
            internal Action<ModMoveResult> Done;
            internal Action<ModCommandResult, string> Release;
            internal uint Key, ConnectionId;
            internal bool Respawn;
            internal bool Land;           // Teleport with landOnFeet: Done means there and standing
            internal Vector3? Target;
            internal Vector3? LoadPlace;  // what the Load step loads: Target, or a far vehicle's place

            internal bool Seating;        // getting into Vehicle
            internal Component Vehicle;
            internal ModVehicleSeat Seat;
            internal bool WasOriginal;    // a map or spawned vehicle the game may replace when someone gets in
            internal float SeatAfter, NetworkWait;
            internal GameObject SatIn;
            internal Vector3? Expected;   // where they should end up: Target, unless the toolkit moved them clear of a piece since
            internal Quaternion? Rotation;
            internal Quaternion Landing; // the way they were set down with, for landOnFeet
            internal float Started;
            internal Step Step;
            internal bool Acted;

            internal bool ExitAsked;
            internal float ExitAt;

            internal bool LoadStarted;
            internal float LoadAt;
            internal LoadStep Loading;
            internal object Chunks, Terrain;
            internal GameObject Holder;

            internal int OldCharacter, ActFrame;
            internal float ActAt;
            internal Component SpawnPoint;
        }

        private static int asked;
        private static readonly Dictionary<uint, Move> Pending = new Dictionary<uint, Move>();
        private static readonly HashSet<string> WarnedSteps = new HashSet<string>();
        private static readonly List<GameObject> Holders = new List<GameObject>();
        private static bool available, nullModWarned;

        // Read by KitProbe.
        internal static int PrepsSent, ChunkTimeouts;
        internal static bool LastWaitedChunk, LastChunkLoaded;
        internal static float LastNoDelayAge = -1f;
        internal static string LastKnockoutGuard = "none";

        internal static int PendingCount => Pending.Count;

        private static bool seatsAvailable;
        internal static bool SeatsAvailable => available && seatsAvailable;

        internal static int ChunkHolders
        {
            get { Holders.RemoveAll(h => !h); return Holders.Count; }
        }

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[players] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[players] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            MoveNet.Init(plugin);
            NetFeature.SessionChanged += () => EndAll(ModMoveStatus.NotInWorld, _ => MoveRules.WorldChanged);
            WorldEvents.UnloadingHandlers += _ => EndAll(ModMoveStatus.NotInWorld, m => MoveRules.WorldChanged);
            VehicleMoves.Init();
            NetFeature.PeerLeft += peer => EndAll(ModMoveStatus.TargetLeft, m => MoveRules.LeftDuring(NameOf(m.Player)), m => m.ConnectionId == peer.ConnectionId);
            try { available = PlayerMovesGame.Probe(); }
            catch (Exception e) { Warn("moving players is off on this game version: " + e.GetType().Name + ": " + e.Message); return; }
            if (!available) Warn("moving players is off on this game version: a game method it needs is missing.");
            try { seatsAvailable = PlayerMovesGame.ProbeSeats(); }
            catch (Exception e) { Warn("seating players is off on this game version: " + e.GetType().Name + ": " + e.Message); return; }
            if (!seatsAvailable) Warn("seating players is off on this game version: a game method it needs is missing.");
        }

        internal static string NameOf(ModPlayer p) => MoveRules.Name(p.Name, p.Id);

        private static Quaternion Unit(Quaternion q, out bool ok)
        {
            ok = MoveRules.TryNormalise(q.x, q.y, q.z, q.w, out var x, out var y, out var z, out var w);
            return new Quaternion(x, y, z, w);
        }

        private static bool Finite(Vector3 v) => MoveRules.Finite(v.x) && MoveRules.Finite(v.y) && MoveRules.Finite(v.z);

        // ------------------------------------------------------------------ asking

        internal static void Teleport(ModPlayer p, PluginBase mod, Vector3 position, Quaternion? rotation, Action<ModMoveResult> done, bool land = false)
            => Ask(p, mod, false, position, rotation, done, land);

        internal static void Respawn(ModPlayer p, PluginBase mod, Vector3? position, Quaternion? rotation, Action<ModMoveResult> done)
            => Ask(p, mod, true, position, rotation, done);

        private static void Ask(ModPlayer p, PluginBase mod, bool respawn, Vector3? position, Quaternion? rotation, Action<ModMoveResult> done, bool land = false)
        {
            // First, before any Unity object: an unattached thread touching one crashes Game Pass.
            if (!NetFeature.OnMain)
            {
                var off = new ModMoveResult(p, ModMoveStatus.Failed, null, MoveRules.OffThread);
                Callbacks.Guard(mod, "move result", () => done?.Invoke(off));
                return;
            }
            try { Check(p, mod, respawn, position, rotation, done, land); }
            catch (Exception e)
            {
                Warn("a move couldn't be started: " + e.GetType().Name + ": " + e.Message);
                Answer(p, mod, done, ModMoveStatus.Failed, MoveRules.Broke);
            }
        }

        private static void Check(ModPlayer p, PluginBase mod, bool respawn, Vector3? position, Quaternion? rotation, Action<ModMoveResult> done, bool land)
        {
            if (mod == null)
            {
                if (!nullModWarned) { nullModWarned = true; Warn("Teleport or Respawn was called without a mod"); }
                Answer(p, mod, done, ModMoveStatus.Failed, MoveRules.Broke);
                return;
            }
            if (!available) { Answer(p, mod, done, ModMoveStatus.Unavailable, MoveRules.Unavailable); return; }
            if (p == null || !p.IsValid) { Answer(p, mod, done, ModMoveStatus.TargetLeft, MoveRules.Left); return; }
            if (Net.IsOnlineClient) { Answer(p, mod, done, ModMoveStatus.NotAuthority, MoveRules.NotAuthority); return; }
            if (!Net.InSession || !ModWorld.IsPlayable) { Answer(p, mod, done, ModMoveStatus.NotInWorld, MoveRules.NotInWorld); return; }

            // A Respawn without a position takes no rotation either.
            Quaternion? clean = null;
            if (position.HasValue)
            {
                bool ok = Finite(position.Value);
                if (rotation.HasValue)
                {
                    clean = Unit(rotation.Value, out var turns);
                    ok &= turns;
                }
                if (!ok) { Answer(p, mod, done, ModMoveStatus.Failed, MoveRules.BadNumber); return; }
            }

            if (Pending.TryGetValue(p.NetworkId, out var other))
            {
                Answer(p, mod, done, ModMoveStatus.Busy, MoveRules.Busy(NameOf(p), Callbacks.Name(other.Mod)));
                return;
            }
            var (status, reason) = Blocked(p, respawn);
            if (reason != null) { Answer(p, mod, done, status, reason); return; }

            Pending[p.NetworkId] = new Move
            {
                Player = p, Mod = mod, Done = done, Key = p.NetworkId, ConnectionId = p.ConnectionId, Respawn = respawn, Land = land,
                Target = position, Expected = position, LoadPlace = position, Rotation = clean, Started = Time.unscaledTime, Step = Step.Exit,
                Release = ConsoleFeature.HoldCurrent(MoveRules.HoldSeconds),
            };
        }

        // ------------------------------------------------------------------ getting into a vehicle

        internal static void EnterVehicle(ModPlayer p, PluginBase mod, GameObject vehicle, ModVehicleSeat seat, Action<ModMoveResult> done)
        {
            // (object): Unity's == off the main thread can crash Game Pass.
            if ((object)mod == null) throw new ArgumentNullException(nameof(mod));
            if ((object)vehicle == null) throw new ArgumentNullException(nameof(vehicle));
            if (seat != ModVehicleSeat.Any && seat != ModVehicleSeat.Driver && seat != ModVehicleSeat.Passenger)
                throw new ArgumentOutOfRangeException(nameof(seat), seat, "not a seat");
            if (!NetFeature.OnMain)
            {
                var off = new ModMoveResult(p, ModMoveStatus.Failed, null, MoveRules.OffThread);
                Callbacks.Guard(mod, "move result", () => done?.Invoke(off));
                return;
            }
            try { CheckSeat(p, mod, vehicle, seat, done); }
            catch (Exception e)
            {
                Warn("getting into a vehicle couldn't be started: " + e.GetType().Name + ": " + e.Message);
                Answer(p, mod, done, ModMoveStatus.Failed, MoveRules.Broke);
            }
        }

        /// <summary>The vehicle behind an object; otherwise null and the status that says why.</summary>
        internal static (ModMoveStatus, Component) Vehicle(GameObject go)
        {
            if (!go || !go.activeInHierarchy) return (ModMoveStatus.VehicleGone, null);
            var vehicle = PlayerMovesGame.VehicleOf(go);
            if (!vehicle) return (ModMoveStatus.NotAVehicle, null);
            return vehicle.gameObject.activeInHierarchy ? (ModMoveStatus.Done, vehicle) : (ModMoveStatus.VehicleGone, (Component)null);
        }

        private static void CheckSeat(ModPlayer p, PluginBase mod, GameObject go, ModVehicleSeat seat, Action<ModMoveResult> done)
        {
            if (!SeatsAvailable) { Answer(p, mod, done, ModMoveStatus.Unavailable, MoveRules.SeatsUnavailable); return; }
            if (p == null || !p.IsValid) { Answer(p, mod, done, ModMoveStatus.TargetLeft, MoveRules.Left); return; }
            if (Net.IsOnlineClient) { Answer(p, mod, done, ModMoveStatus.NotAuthority, MoveRules.NotAuthority); return; }
            if (!Net.InSession || !ModWorld.IsPlayable) { Answer(p, mod, done, ModMoveStatus.NotInWorld, MoveRules.NotInWorld); return; }
            var (found, vehicle) = Vehicle(go);
            if (vehicle == null) { Answer(p, mod, done, found, MoveRules.Vehicle(found)); return; }
            var other = Mover(p);
            if (other != null) { Answer(p, mod, done, ModMoveStatus.Busy, MoveRules.Busy(NameOf(p), Callbacks.Name(other))); return; }
            var (status, reason) = Blocked(p, false);
            if (reason != null) { Answer(p, mod, done, status, reason); return; }
            var sits = PlayerMovesGame.SitsIn(p.GameController);
            // One the game is copying right now is waited for.
            bool replaced = PlayerMovesGame.Replaced(vehicle);
            if (sits == vehicle && !replaced) { Answer(p, mod, done, ModMoveStatus.Done, null, vehicle.gameObject); return; }
            // A vehicle that isn't on the network yet is waited for, and checked then.
            if (!replaced && PlayerMovesGame.OnNetwork(vehicle))
            {
                var refused = PlayerMovesGame.SeatProblem(p.GameController, vehicle, seat);
                if (refused.HasValue) { Answer(p, mod, done, refused.Value, MoveRules.Seat(refused.Value, NameOf(p), seat)); return; }
            }

            var at = vehicle.transform.position;
            var here = p.Position;
            Pending[p.NetworkId] = new Move
            {
                Player = p, Mod = mod, Done = done, Key = p.NetworkId, ConnectionId = p.ConnectionId, Started = Time.unscaledTime, Step = Step.Exit,
                Seating = true, Vehicle = vehicle, Seat = seat,
                LoadPlace = here.HasValue && Vector3.Distance(here.Value, at) > MoveRules.FarMetres ? at : (Vector3?)null,
                Release = ConsoleFeature.HoldCurrent(MoveRules.HoldSeconds),
            };
        }

        /// <summary>
        /// The game has made a copy of a vehicle: whoever still waits to get into it gets into the copy. A moment later, as the game
        /// puts those who already sat in the old one back first, or a newcomer would become the driver.
        /// </summary>
        internal static void VehicleReplaced(GameObject old, GameObject copy)
        {
            if (Pending.Count == 0 || !old || !copy) return;
            Component now = null;
            foreach (var m in Pending.Values)
            {
                if (!m.Seating || m.Acted || !m.Vehicle || !m.Vehicle.transform.IsChildOf(old.transform)) continue;
                if (!now) now = PlayerMovesGame.VehicleOf(copy);
                if (!now) return;
                m.Vehicle = now;
                m.NetworkWait = 0f;
                m.SeatAfter = Mathf.Max(m.SeatAfter, Time.unscaledTime + 0.1f);
            }
        }

        /// <summary>The mod that's moving this player right now, or null.</summary>
        internal static PluginBase Mover(ModPlayer p) => Pending.TryGetValue(p.NetworkId, out var m) ? m.Mod : null;

        /// <summary>For a rider the game has just been asked to move across: only the wait until the host sees them sit.</summary>
        internal static void WatchSeat(ModPlayer p, PluginBase mod, Component vehicle, bool original, Action<ModMoveResult> done)
        {
            Pending[p.NetworkId] = new Move
            {
                Player = p, Mod = mod, Done = done, Key = p.NetworkId, ConnectionId = p.ConnectionId, Started = Time.unscaledTime,
                Step = Step.Verify, Seating = true, Vehicle = vehicle, Seat = ModVehicleSeat.Any, WasOriginal = original,
                Acted = true, ActAt = Time.unscaledTime, ActFrame = Time.frameCount,
            };
        }

        private static void SitDown(Move m)
        {
            float now = Time.unscaledTime;
            if (now < m.SeatAfter) return;
            var p = m.Player;
            var pc = p.GameController;
            if (!m.Vehicle || !m.Vehicle.gameObject.activeInHierarchy)
            {
                End(m, ModMoveStatus.VehicleGone, MoveRules.Vehicle(ModMoveStatus.VehicleGone));
                return;
            }
            // The game is copying it: VehicleReplaced moves this on to the copy.
            if (PlayerMovesGame.Replaced(m.Vehicle))
            {
                if (m.NetworkWait == 0f) m.NetworkWait = now;
                if (now - m.NetworkWait > MoveRules.ReplaceSeconds) End(m, ModMoveStatus.VehicleGone, MoveRules.Vehicle(ModMoveStatus.VehicleGone));
                return;
            }
            if (!PlayerMovesGame.OnNetwork(m.Vehicle))
            {
                if (m.NetworkWait == 0f) m.NetworkWait = now;
                if (now - m.NetworkWait > MoveRules.NetworkSeconds) End(m, ModMoveStatus.VehicleGone, MoveRules.Vehicle(ModMoveStatus.VehicleGone));
                return;
            }
            var refused = PlayerMovesGame.SeatProblem(pc, m.Vehicle, m.Seat);
            if (refused.HasValue) { End(m, refused.Value, MoveRules.Seat(refused.Value, NameOf(p), m.Seat)); return; }

            m.Acted = true;
            m.Step = Step.Verify;
            m.ActAt = now;
            m.ActFrame = Time.frameCount;
            m.WasOriginal = PlayerMovesGame.IsOriginal(m.Vehicle);
            if (m.LoadPlace.HasValue)
            {
                PlayerMovesGame.NoLoadingDelay();
                SendPrep(p);
            }
            PlayerMovesGame.Enter(pc, m.Vehicle);
        }

        private static void SendPrep(ModPlayer p)
        {
            var peer = p.Peer;
            if (!MoveRules.ShouldSendPrep(p.IsLocal, peer != null, peer?.HasChannel(MoveNet.ChannelName) == true)) return;
            MoveNet.SendPrep(p);
            PrepsSent++;
        }

        // Before the answer, so that a mod's next step finds every PC up to date. They do sit: a failure here doesn't fail the move.
        private static void Sat(Move m)
        {
            try { PlayerMovesGame.TellTransform(m.Player.GameController); }
            catch (Exception e)
            {
                if (WarnedSteps.Add("tell transform " + e.GetType().Name)) Warn("telling the other PCs about a seat failed: " + e.GetType().Name + ": " + e.Message);
            }
            End(m, ModMoveStatus.Done, null);
        }

        private static void VerifySeat(Move m)
        {
            float since = Time.unscaledTime - m.ActAt;
            if (Time.frameCount >= m.ActFrame + 3 && since >= 0.1f)
            {
                var sits = PlayerMovesGame.SitsIn(m.Player.GameController);
                if (sits)
                {
                    bool asked = sits == m.Vehicle;
                    // A vehicle being replaced lets everyone out and asks them into the copy: wait for that.
                    if (asked ? !PlayerMovesGame.Replaced(m.Vehicle) : m.WasOriginal && !PlayerMovesGame.IsOriginal(sits))
                    {
                        m.SatIn = sits.gameObject;
                        Sat(m);
                        return;
                    }
                }
            }
            // A copy takes a while to load.
            bool replacing = m.Vehicle && PlayerMovesGame.Replaced(m.Vehicle);
            if (since <= (replacing ? MoveRules.ReplaceSeconds : MoveRules.VerifyTeleportSeconds)) return;
            // No copy came (the game's mark stays): they sit in the one that was asked for.
            if (replacing && m.Vehicle.gameObject.activeInHierarchy && PlayerMovesGame.SitsIn(m.Player.GameController) == m.Vehicle)
            {
                m.SatIn = m.Vehicle.gameObject;
                Sat(m);
            }
            else End(m, ModMoveStatus.NotArrived, MoveRules.NotSeated(NameOf(m.Player)));
        }

        // Dead, no character, a cutscene, and for a respawn the game's own rules. A null reason: go ahead.
        internal static (ModMoveStatus, string) Blocked(ModPlayer p, bool respawn)
        {
            if (p.IsDead == true) return (ModMoveStatus.Dead, MoveRules.Dead(NameOf(p)));
            if (!PlayerMovesGame.HasCharacter(p.GameController)) return (ModMoveStatus.NoCharacter, MoveRules.NoCharacter(NameOf(p)));
            if (p.InCutscene == true) return (ModMoveStatus.InCutscene, MoveRules.InCutscene(NameOf(p)));
            if (respawn && !PlayerMovesGame.RespawnAllowed(p.GameController, out bool byMode))
                return (ModMoveStatus.RespawnNotAllowed, byMode ? MoveRules.RespawnByMode : MoveRules.RespawnHeld(NameOf(p)));
            return (ModMoveStatus.Done, null);
        }

        // An answer known at once: done before the call returns, and Ran gets the outcome. Main thread.
        private static void Answer(ModPlayer p, PluginBase mod, Action<ModMoveResult> done, ModMoveStatus status, string reason, GameObject vehicle = null)
        {
            var result = new ModMoveResult(p, status, null, reason, vehicle);
            var release = ConsoleFeature.HoldCurrent(0f);
            if (done != null) Callbacks.Guard(mod, "move result", () => done(result));
            release?.Invoke(MoveRules.KindOf(status), reason);
        }

        // ------------------------------------------------------------------ per frame

        internal static void Tick()
        {
            if (Pending.Count == 0) return;
            // A snapshot: a done callback may ask again. Sorted, as the table reuses freed places: of two who want one seat the first gets it.
            var now = new List<Move>(Pending.Values);
            now.Sort((x, y) => x.Order.CompareTo(y.Order));
            foreach (var m in now)
            {
                if (!Current(m)) continue;
                try { Advance(m); }
                catch (Exception e)
                {
                    if (WarnedSteps.Add(e.GetType().Name)) Warn("a move step failed: " + e.GetType().Name + ": " + e.Message);
                    if (Current(m)) End(m, ModMoveStatus.Failed, MoveRules.Broke);
                }
            }
        }

        private static bool Current(Move m) => Pending.TryGetValue(m.Key, out var cur) && ReferenceEquals(cur, m);

        private static void EndAll(ModMoveStatus status, Func<Move, string> reason, Func<Move, bool> which = null)
        {
            if (Pending.Count == 0) return;
            foreach (var m in new List<Move>(Pending.Values))
            {
                try
                {
                    if (Current(m) && (which == null || which(m))) End(m, status, reason(m));
                }
                catch (Exception e) { Warn("a move couldn't be ended: " + e.GetType().Name + ": " + e.Message); }
            }
        }

        /// <summary>Ends the waits for riders of a vehicle that is gone, so a move asked for right after isn't Busy.</summary>
        internal static void EndWatch(Component vehicle) => EndAll(ModMoveStatus.VehicleGone, _ => MoveRules.Vehicle(ModMoveStatus.VehicleGone),
            m => m.Seating && m.Acted && ReferenceEquals(m.Vehicle, vehicle));

        private static void Advance(Move m)
        {
            var p = m.Player;
            if (!p.IsValid) { End(m, ModMoveStatus.TargetLeft, MoveRules.LeftDuring(NameOf(p))); return; }
            if (!Net.IsAuthority || !ModWorld.IsPlayable) { End(m, ModMoveStatus.NotInWorld, MoveRules.WorldChanged); return; }
            if (Time.unscaledTime - m.Started > MoveRules.MoveSeconds)
            {
                if (m.Acted && m.Seating) End(m, ModMoveStatus.NotArrived, MoveRules.NotSeated(NameOf(p)));
                else if (m.Acted) NotArrived(m, NewCharacter(m));
                else End(m, ModMoveStatus.Failed, MoveRules.TooLong);
                return;
            }

            if (m.Step == Step.Exit && !Exit(m)) return;
            if (m.Step == Step.Load && !Load(m)) return;
            if (m.Step == Step.Recheck)
            {
                var (status, reason) = Blocked(p, m.Respawn);
                if (reason != null) { End(m, status, reason); return; }
                m.Step = Step.Act;
            }
            if (m.Step == Step.Act)
            {
                if (m.Seating) SitDown(m);
                else Act(m);
                return;
            }
            if (m.Step != Step.Verify) return;
            if (m.Seating) VerifySeat(m);
            else Verify(m);
        }

        // True once the player is on foot (the next step runs this same frame).
        private static bool Exit(Move m)
        {
            var pc = m.Player.GameController;
            if (!m.ExitAsked)
            {
                if (PlayerMovesGame.Seated(pc))
                {
                    m.ExitAsked = true;
                    m.ExitAt = Time.unscaledTime;
                    LastKnockoutGuard = PlayerMovesGame.ExitSeat(pc);
                    // "Out" and "in" are two messages to their PC, and Crossplay doesn't promise their order.
                    if (m.Seating && !m.Player.IsLocal) m.SeatAfter = Time.unscaledTime + MoveRules.SeatGapSeconds;
                }
            }
            if (PlayerMovesGame.Seated(pc))
            {
                if (Time.unscaledTime - m.ExitAt >= MoveRules.ExitSeconds)
                    End(m, ModMoveStatus.StillSeated, MoveRules.StillSeated(NameOf(m.Player)));
                return false;
            }
            if (!PlayerMovesGame.HasCharacter(pc))
            {
                End(m, ModMoveStatus.NoCharacter, MoveRules.NoCharacter(NameOf(m.Player)));
                return false;
            }
            m.Step = m.LoadPlace.HasValue ? Step.Load : Step.Recheck;
            return true;
        }

        // The destination's chunk, then its terrain, on this machine. One budget for both; running out goes on, as Cheats does.
        private static bool Load(Move m)
        {
            // The empty world is one scene with no map squares and no WorldManager: nothing to load, and a hold could make one.
            if (ModWorld.Kind == WorldKind.Empty) { m.Step = Step.Recheck; return true; }
            var at = m.LoadPlace.Value;
            if (!m.LoadStarted)
            {
                m.LoadStarted = true;
                m.LoadAt = Time.unscaledTime;
                m.Holder = PlayerMovesGame.HoldChunk(at);
                Holders.RemoveAll(h => !h);
                Holders.Add(m.Holder);
                m.Chunks = PlayerMovesGame.FindChunks();
                m.Terrain = PlayerMovesGame.FindTerrain();
                LastWaitedChunk = m.Chunks != null && PlayerMovesGame.ChunkValid(m.Chunks, at);
                m.Loading = LastWaitedChunk ? LoadStep.Chunk : LoadStep.TerrainFirst;
                return false;
            }
            bool late = Time.unscaledTime - m.LoadAt > MoveRules.LoadSeconds;
            if (late) ChunkTimeouts++;
            else
            {
                switch (m.Loading)
                {
                    case LoadStep.Chunk:
                        if (PlayerMovesGame.ChunkLoaded(m.Chunks, at)) m.Loading = LoadStep.TerrainFirst;
                        return false;
                    case LoadStep.TerrainFirst:
                        if (m.Terrain == null) break;
                        m.Loading = LoadStep.TerrainUpdate;
                        return false;
                    case LoadStep.TerrainUpdate:
                        PlayerMovesGame.UpdateTerrains(m.Terrain);
                        m.Loading = LoadStep.Terrain;
                        return false;
                    case LoadStep.Terrain:
                        if (!PlayerMovesGame.TerrainDone(m.Terrain)) return false;
                        break;
                }
            }
            m.Step = Step.Recheck;
            return true;
        }

        private static void Act(Move m)
        {
            var p = m.Player;
            var pc = p.GameController;
            m.Acted = true;
            m.Step = Step.Verify;
            m.ActAt = Time.unscaledTime;
            m.ActFrame = Time.frameCount;

            if (!m.Respawn)
            {
                var at = m.Target.Value;
                LastChunkLoaded = m.Chunks != null && PlayerMovesGame.ChunkLoaded(m.Chunks, at);
                float skipped = Time.realtimeSinceStartup;
                PlayerMovesGame.NoLoadingDelay();   // the host simulates the body; right before the move, as the skip is short
                var peer = p.Peer;
                if (MoveRules.ShouldSendPrep(p.IsLocal, peer != null, peer?.HasChannel(MoveNet.ChannelName) == true))
                {
                    MoveNet.SendPrep(p);
                    PrepsSent++;
                }
                var rotation = m.Land && PlayerMovesGame.Limp(pc) ? Upright(pc, m.Rotation) : m.Rotation ?? PlayerMovesGame.CurrentRotation(pc);
                LastNoDelayAge = Time.realtimeSinceStartup - skipped;
                m.Landing = rotation;
                if (m.Land) PlayerMovesGame.MoveAndLand(pc, at, rotation, m.ExitAsked);   // ExitAsked: this move took them out of a seat
                else PlayerMovesGame.Move(pc, at, rotation);
                return;
            }

            m.OldCharacter = PlayerMovesGame.CharacterId(pc);
            if (!m.Target.HasValue) { PlayerMovesGame.Respawn(pc); return; }
            Quaternion facing;
            if (m.Rotation.HasValue) facing = m.Rotation.Value;
            else
            {
                var yaw = PlayerMovesGame.GameYaw(pc);   // as before; straight along +z when the body lies flat
                facing = yaw.HasValue ? Quaternion.Euler(0f, yaw.Value, 0f) : Quaternion.identity;
            }
            m.SpawnPoint = PlayerMovesGame.SpawnPoint(m.Target.Value, facing);
            PlayerMovesGame.RespawnAt(pc, m.SpawnPoint);
        }

        // Around the up axis only, or a lying body is set down with its tilt: the asked way, else the way they face.
        private static Quaternion Upright(object controller, Quaternion? asked)
        {
            float yaw = asked.HasValue ? asked.Value.eulerAngles.y
                : PlayerMovesGame.GameYaw(controller) ?? PlayerMovesGame.CurrentRotation(controller).eulerAngles.y;
            return Quaternion.Euler(0f, yaw, 0f);
        }

        private static bool NewCharacter(Move m)
        {
            if (!m.Respawn) return false;
            int id = PlayerMovesGame.CharacterId(m.Player.GameController);
            return id != 0 && id != m.OldCharacter;
        }

        private static V3 ToV3(Vector3 v) => new V3(v.x, v.y, v.z);

        private static bool Near(Vector3? position, Vector3 target) =>
            MoveRules.Near(position.HasValue ? ToV3(position.Value) : (V3?)null, ToV3(target));

        /// <summary>The toolkit moved this player clear of a piece: a move that had got them there expects the new spot.</summary>
        internal static void Shifted(ModPlayer p, Vector3 from, Vector3 to)
        {
            if (p == null || !Pending.TryGetValue(p.NetworkId, out var m)) return;
            var expected = MoveRules.Shifted(m.Acted, m.Expected.HasValue ? ToV3(m.Expected.Value) : (V3?)null, ToV3(from), ToV3(to));
            m.Expected = expected.HasValue ? new Vector3(expected.Value.X, expected.Value.Y, expected.Value.Z) : (Vector3?)null;
        }

        private static void Verify(Move m)
        {
            float since = Time.unscaledTime - m.ActAt;
            if (!m.Respawn)
            {
                bool there = Time.frameCount >= m.ActFrame + 3 && since >= 0.1f && Near(m.Player.Position, m.Expected.Value);
                bool lying = there && m.Land && PlayerMovesGame.Limp(m.Player.GameController);
                if (there && !lying)
                {
                    if (m.Land && m.ExitAsked) LandAgain(m);
                    End(m, ModMoveStatus.Done, null);
                }
                else if (since > MoveRules.VerifyTeleportSeconds)
                {
                    if (lying) End(m, ModMoveStatus.StillLying, MoveRules.StillLying(NameOf(m.Player)));
                    else NotArrived(m, false);
                }
                return;
            }
            bool fresh = NewCharacter(m);
            if (fresh && (!m.Target.HasValue || Near(m.Player.Position, m.Expected.Value))) End(m, ModMoveStatus.Done, null);
            else if (since > MoveRules.VerifyRespawnSeconds) NotArrived(m, fresh);
        }

        // Right after the exit the legs are still leaving the sitting pose and push the body off the spot, so it is placed once more,
        // in the frame of the answer. Not for somebody who sits again; they did arrive, so a failure here doesn't fail the move.
        private static void LandAgain(Move m)
        {
            try
            {
                if (m.Player.IsSeated != true) PlayerMovesGame.MoveAndLand(m.Player.GameController, m.Expected.Value, m.Landing, true);
            }
            catch (Exception e)
            {
                if (WarnedSteps.Add("land again " + e.GetType().Name)) Warn("placing a player again failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void NotArrived(Move m, bool newCharacter)
        {
            var name = NameOf(m.Player);
            var seen = m.Player.Position;
            string reason = m.Respawn && !newCharacter ? MoveRules.NoNewCharacter(name)
                : m.Target.HasValue && seen.HasValue ? MoveRules.NotThere(name, Vector3.Distance(seen.Value, m.Expected.Value))
                : MoveRules.NoCharacter(name);
            End(m, ModMoveStatus.NotArrived, reason);
        }

        private static void End(Move m, ModMoveStatus status, string reason)
        {
            // Out of the table first: a throw below can't run the move again, and a done that asks again isn't Busy.
            Pending.Remove(m.Key);
            Vector3? seen = null;
            try
            {
                seen = m.Player.Position;
                if (m.Holder) UnityEngine.Object.Destroy(m.Holder, 2f);   // the chunk stays while the body lands
                if (m.SpawnPoint) UnityEngine.Object.Destroy(m.SpawnPoint.gameObject);
            }
            catch (Exception e) { Warn("cleaning up after a move failed: " + e.GetType().Name + ": " + e.Message); }
            var result = new ModMoveResult(m.Player, status, seen, reason, m.SatIn);
            if (m.Done != null) Callbacks.Guard(m.Mod, "move result", () => m.Done(result));
            m.Release?.Invoke(MoveRules.KindOf(status), reason);
            LogEnd(m, status, seen);
        }

        private static void LogEnd(Move m, ModMoveStatus status, Vector3? seen)
        {
            string line = (m.Mod.Info?.Metadata?.GUID ?? Callbacks.Name(m.Mod)) + " " + (m.Seating ? "seated " : m.Respawn ? "respawned " : "teleported ")
                + m.Player.Name + " (" + m.Player.Id + ")";
            if (m.Target.HasValue) line += " to " + ModMoveResult.F(m.Target.Value);
            if (m.Seating && m.Vehicle) line += " in " + m.Vehicle.name;
            line += ": " + status;
            if (m.Target.HasValue && seen.HasValue)
                line += ", " + Vector3.Distance(seen.Value, m.Target.Value).ToString("0.0", CultureInfo.InvariantCulture) + " m off";
            Log(line);
        }
    }
}
