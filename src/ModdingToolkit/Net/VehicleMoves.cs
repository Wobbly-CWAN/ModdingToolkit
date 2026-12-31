using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="ModVehicles.MovePlayers"/>: checks, then everything the game is asked inside the call. Each rider then has an
    /// entry in <see cref="PlayerMoves"/> until the host sees them sit; the last one to end answers.
    /// </summary>
    internal static class VehicleMoves
    {
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[players] " + s);
        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[players] " + s);

        internal static void MovePlayers(PluginBase mod, GameObject from, GameObject to, Action<ModVehicleMoveResult> done)
        {
            // (object): Unity's == off the main thread can crash Game Pass.
            if ((object)mod == null) throw new ArgumentNullException(nameof(mod));
            if ((object)from == null) throw new ArgumentNullException(nameof(from));
            if ((object)to == null) throw new ArgumentNullException(nameof(to));
            if (ReferenceEquals(from, to)) throw new ArgumentException("the two vehicles are the same", nameof(to));
            if (!NetFeature.OnMain)
            {
                var off = new ModVehicleMoveResult(ModMoveStatus.Failed, null, null, null, MoveRules.OffThread);
                Callbacks.Guard(mod, "move result", () => done?.Invoke(off));
                return;
            }
            try { Move(mod, from, to, done); }
            catch (ArgumentException e) when (e.ParamName == "to") { throw; }   // the two objects are one vehicle
            catch (Exception e)
            {
                Warn("moving the players of a vehicle failed: " + e);
                Answer(mod, done, ModMoveStatus.Failed, null, MoveRules.Broke);
            }
        }

        // An answer known at once: done before the call returns, and Ran gets the outcome.
        private static void Answer(PluginBase mod, Action<ModVehicleMoveResult> done, ModMoveStatus status, GameObject vehicle, string reason,
            IReadOnlyList<ModPlayer> leftOut = null)
        {
            var result = new ModVehicleMoveResult(status, vehicle, null, leftOut, reason);
            var release = ConsoleFeature.HoldCurrent(0f);
            if (done != null) Callbacks.Guard(mod, "move result", () => done(result));
            release?.Invoke(MoveRules.KindOf(status), reason);
        }

        private static void Move(PluginBase mod, GameObject from, GameObject to, Action<ModVehicleMoveResult> done)
        {
            GameObject still = from ? from : null;   // where a refusal leaves them
            if (!PlayerMoves.SeatsAvailable) { Answer(mod, done, ModMoveStatus.Unavailable, still, MoveRules.SeatsUnavailable); return; }
            if (Net.IsOnlineClient) { Answer(mod, done, ModMoveStatus.NotAuthority, still, MoveRules.NotAuthority); return; }
            if (!Net.InSession || !ModWorld.IsFreeRoam) { Answer(mod, done, ModMoveStatus.NotInWorld, still, MoveRules.NotInWorld); return; }

            var (fromStatus, a) = PlayerMoves.Vehicle(from);
            var (toStatus, b) = PlayerMoves.Vehicle(to);
            if (a != null && ReferenceEquals(a, b)) throw new ArgumentException("the two objects are the same vehicle", nameof(to));
            var bad = a == null ? fromStatus : toStatus;
            if (a != null && b != null) bad = PlayerMovesGame.VehicleProblem(a) ?? PlayerMovesGame.VehicleProblem(b) ?? ModMoveStatus.Done;
            if (bad != ModMoveStatus.Done) { Answer(mod, done, bad, still, MoveRules.Vehicle(bad)); return; }

            var holder = ClaimedBy(mod, a) ?? ClaimedBy(mod, b);
            if (holder != null) { Answer(mod, done, ModMoveStatus.Busy, still, MoveRules.VehicleHeld(Callbacks.Name(holder))); return; }

            // ---- the riders, in seat order; nothing changes until all of them may go ----
            var riders = new List<ModPlayer>();
            foreach (var controller in PlayerMovesGame.Riders(a))
            {
                var p = Net.PlayerFor(controller);
                if (p == null) { Answer(mod, done, ModMoveStatus.Failed, still, MoveRules.UnknownRider); return; }
                riders.Add(p);
            }
            if (!VehicleRules.Fit(riders.Count, PlayerMovesGame.FreeSeats(b), out int going))
            {
                Answer(mod, done, ModMoveStatus.SeatTaken, still, MoveRules.SeatTaken(false));
                return;
            }
            foreach (var p in riders)
            {
                var other = PlayerMoves.Mover(p);
                if (other != null) { Answer(mod, done, ModMoveStatus.Busy, still, MoveRules.Busy(PlayerMoves.NameOf(p), Callbacks.Name(other))); return; }
                var (status, reason) = PlayerMoves.Blocked(p, false);
                if (reason == null && PlayerMovesGame.Locked(p.GameController, a))
                {
                    status = ModMoveStatus.StillSeated;
                    reason = MoveRules.StillSeated(PlayerMoves.NameOf(p));
                }
                if (reason == null && going > 0)
                {
                    var refused = PlayerMovesGame.SeatProblem(p.GameController, b, ModVehicleSeat.Any);
                    if (refused.HasValue) { status = refused.Value; reason = MoveRules.Seat(status, PlayerMoves.NameOf(p), ModVehicleSeat.Any); }
                }
                if (reason != null) { Answer(mod, done, status, still, reason); return; }
            }

            // ---- out, across, away ----
            var leftOut = new List<ModPlayer>();
            for (int i = going; i < riders.Count; i++)
            {
                PlayerMovesGame.ExitSeat(riders[i].GameController);
                // Transfer would put a rider without a seat out without telling their PC.
                if (PlayerMovesGame.SitsAmong(riders[i].GameController, a))
                {
                    Answer(mod, done, ModMoveStatus.StillSeated, still, MoveRules.StillSeated(PlayerMoves.NameOf(riders[i])), leftOut);
                    return;
                }
                leftOut.Add(riders[i]);
            }
            bool original = PlayerMovesGame.IsOriginal(b);
            if (going > 0) PlayerMovesGame.Transfer(a, b);

            var across = new List<ModPlayer>();
            for (int i = 0; i < going; i++)
            {
                var pc = riders[i].GameController;
                // A vehicle the game is replacing may already have let them go, to ask them into the copy.
                if (PlayerMovesGame.SitsAmong(pc, b) || PlayerMovesGame.Replaced(b)) { across.Add(riders[i]); continue; }
                PlayerMovesGame.TellExited(pc, a);
                Warn(riders[i].Name + " got no seat in the new vehicle; they're out");
                leftOut.Add(riders[i]);
            }
            PlayerMovesGame.PutAway(a);
            Log((mod.Info?.Metadata?.GUID ?? Callbacks.Name(mod)) + " moved " + across.Count + " from " + from.name + " to " + to.name
                + (leftOut.Count > 0 ? ", " + leftOut.Count + " left out" : ""));

            if (across.Count == 0) { Answer(mod, done, ModMoveStatus.Done, to, null, leftOut); return; }
            Wait(mod, to, b, original, across, leftOut, done);
        }

        private static void Wait(PluginBase mod, GameObject to, Component vehicle, bool original, List<ModPlayer> across, List<ModPlayer> leftOut,
            Action<ModVehicleMoveResult> done)
        {
            var release = ConsoleFeature.HoldCurrent(MoveRules.HoldSeconds);
            var results = new ModMoveResult[across.Count];
            int open = across.Count;
            for (int i = 0; i < across.Count; i++)
            {
                int n = i;
                PlayerMoves.WatchSeat(across[i], mod, vehicle, original, r =>
                {
                    results[n] = r;
                    if (--open > 0) return;
                    var moved = new List<ModPlayer>();
                    ModMoveResult first = null;
                    GameObject now = null;
                    foreach (var one in results)
                    {
                        if (one.Status != ModMoveStatus.Done) { if (first == null) first = one; continue; }
                        moved.Add(one.Player);
                        if (now == null) now = one.Vehicle;
                    }
                    var status = first?.Status ?? ModMoveStatus.Done;
                    var result = new ModVehicleMoveResult(status, now ? now : to ? to : null, moved, leftOut, first?.Reason);
                    if (done != null) Callbacks.Guard(mod, "move result", () => done(result));
                    release?.Invoke(MoveRules.KindOf(status), first?.Reason);
                });
            }
        }

        // Another mod's claim on any of the vehicle's bodies.
        private static PluginBase ClaimedBy(PluginBase mod, Component vehicle)
        {
            foreach (var body in vehicle.GetComponentsInChildren<Rigidbody>(true))
                if (ModPhysics.IsClaimed(body, out var by, out _) && !ReferenceEquals(by, mod)) return by;
            return null;
        }
    }
}
