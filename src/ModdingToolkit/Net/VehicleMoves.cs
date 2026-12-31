using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="ModVehicles.MovePlayers"/>: checks, then everything the game is asked inside the call. Each rider then has an
    /// entry in <see cref="PlayerMoves"/> until the host sees them sit; the last one to end answers. With a speed, that answer goes
    /// to a job here, which holds the new vehicle still until it may go (<see cref="Tick"/>).
    /// </summary>
    internal static class VehicleMoves
    {
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[players] " + s);
        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[players] " + s);

        /// <summary>A change with a speed, from the swap until the vehicle has been seen to go.</summary>
        private sealed class Job
        {
            internal PluginBase Mod;
            internal Component Vehicle;
            internal float Speed, Since, PushedAt;
            internal bool Original;            // the game replaces it when they get in: nothing is held
            internal bool Locked, KeptAwake;   // what Free takes off again
            internal bool Answered, Pushed;
            internal Vector3 From;
            internal List<ModPlayer> LeftOut;
            internal ModVehicleMoveResult Result;   // the seats' answer; null until everyone's is in
            internal Action<ModVehicleMoveResult> Done;
            internal Action<ModCommandResult, string> Release;
        }

        private static readonly List<Job> Jobs = new List<Job>();
        private static bool jobWarned;

        // After PlayerMoves' own handlers: by then the riders' entries have ended and the jobs have their answers.
        internal static void Init()
        {
            NetFeature.SessionChanged += EndAll;
            WorldEvents.UnloadingHandlers += _ => EndAll();
        }

        internal static void MovePlayers(PluginBase mod, GameObject from, GameObject to, float? speed, Action<ModVehicleMoveResult> done)
        {
            // (object): Unity's == off the main thread can crash Game Pass.
            if ((object)mod == null) throw new ArgumentNullException(nameof(mod));
            if ((object)from == null) throw new ArgumentNullException(nameof(from));
            if ((object)to == null) throw new ArgumentNullException(nameof(to));
            if (ReferenceEquals(from, to)) throw new ArgumentException("the two vehicles are the same", nameof(to));
            if (speed.HasValue && !VehicleRules.SpeedOk(speed.Value)) throw new ArgumentOutOfRangeException(nameof(speed), speed, "must be 0 or more");
            if (!NetFeature.OnMain)
            {
                var off = new ModVehicleMoveResult(ModMoveStatus.Failed, null, null, null, MoveRules.OffThread);
                Callbacks.Guard(mod, "move result", () => done?.Invoke(off));
                return;
            }
            try { Move(mod, from, to, speed, done); }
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

        private static void Move(PluginBase mod, GameObject from, GameObject to, float? speed, Action<ModVehicleMoveResult> done)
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
            bool original = PlayerMovesGame.IsOriginal(b);
            var job = speed.HasValue && going > 0
                ? new Job { Mod = mod, Vehicle = b, Speed = speed.Value, Original = original, Done = done } : null;
            bool handedOn = false;
            try
            {
                if (job != null && !original)
                {
                    job.Locked = job.KeptAwake = true;
                    PlayerMovesGame.Hold(b, job);
                }

                var leftOut = new List<ModPlayer>();
                for (int i = going; i < riders.Count; i++)
                {
                    PlayerMovesGame.ExitSeat(riders[i].GameController);
                    // Transfer would put a rider without a seat out without telling their PC.
                    if (PlayerMovesGame.SitsAmong(riders[i].GameController, a))
                    {
                        if (job != null) Free(job);
                        Answer(mod, done, ModMoveStatus.StillSeated, still, MoveRules.StillSeated(PlayerMoves.NameOf(riders[i])), leftOut);
                        return;
                    }
                    leftOut.Add(riders[i]);
                }
                if (going > 0) PlayerMovesGame.Transfer(a, b);

                var across = new List<ModPlayer>();
                for (int i = 0; i < going; i++)
                {
                    var pc = riders[i].GameController;
                    // A vehicle the game replaces does so later than this call, so everyone who got in still sits here.
                    if (PlayerMovesGame.SitsAmong(pc, b)) { across.Add(riders[i]); continue; }
                    PlayerMovesGame.TellExited(pc, a);
                    Warn(riders[i].Name + " got no seat in the new vehicle; they're out");
                    leftOut.Add(riders[i]);
                }
                PlayerMovesGame.PutAway(a);
                Log((mod.Info?.Metadata?.GUID ?? Callbacks.Name(mod)) + " moved " + across.Count + " from " + from.name + " to " + to.name
                    + (leftOut.Count > 0 ? ", " + leftOut.Count + " left out" : ""));

                if (across.Count == 0) { Answer(mod, done, ModMoveStatus.Done, to, null, leftOut); return; }
                var release = ConsoleFeature.HoldCurrent(MoveRules.HoldSeconds);
                if (job == null)
                {
                    Wait(mod, to, b, original, across, leftOut, result => Deliver(mod, done, release, result));
                    return;
                }
                job.Release = release;
                job.LeftOut = leftOut;
                job.Since = Time.unscaledTime;
                Jobs.Add(job);
                handedOn = true;
                Wait(mod, to, b, original, across, leftOut, result => job.Result = result);
            }
            finally
            {
                if (job != null && !handedOn) Free(job);
            }
        }

        private static void Deliver(PluginBase mod, Action<ModVehicleMoveResult> done, Action<ModCommandResult, string> release, ModVehicleMoveResult result)
        {
            if (done != null) Callbacks.Guard(mod, "move result", () => done(result));
            release?.Invoke(MoveRules.KindOf(result.Status), result.Reason);
        }

        private static void Wait(PluginBase mod, GameObject to, Component vehicle, bool original, List<ModPlayer> across, List<ModPlayer> leftOut,
            Action<ModVehicleMoveResult> then)
        {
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
                    then(new ModVehicleMoveResult(status, now ? now : to ? to : null, moved, leftOut, first?.Reason));
                });
            }
        }

        // ------------------------------------------------------------------ a vehicle that goes on

        internal static void Tick()
        {
            if (Jobs.Count == 0) return;
            foreach (var job in new List<Job>(Jobs))
            {
                if (!Jobs.Contains(job)) continue;
                try { Advance(job); }
                catch (Exception e)
                {
                    if (!jobWarned) { jobWarned = true; Warn("setting a vehicle's speed failed (later failures aren't logged): " + e); }
                    Drop(job);
                    Answer(job, new ModVehicleMoveResult(ModMoveStatus.Failed, null, null, job.LeftOut, MoveRules.Broke));
                }
            }
        }

        private static void Advance(Job job)
        {
            float now = Time.unscaledTime;
            if (job.Pushed)
            {
                if (now - job.PushedAt < 0.3f) return;
                // Hidden: the caller has moved the riders on, and that says nothing about the speed.
                if (job.Vehicle && job.Vehicle.gameObject.activeInHierarchy)
                {
                    float metres = Vector3.Distance(job.Vehicle.transform.position, job.From);
                    if (metres < Math.Min(5f, job.Speed * 0.15f))
                        Log((job.Mod.Info?.Metadata?.GUID ?? Callbacks.Name(job.Mod)) + ": " + job.Vehicle.name + " hardly moved after getting its speed: "
                            + metres.ToString("0.0", CultureInfo.InvariantCulture) + " m");
                }
                Drop(job);
                return;
            }

            if (job.Original)
            {
                // The one asked for goes away when the game's copy comes: nothing to look at until they sit.
                if (job.Result == null) return;
                job.Vehicle = PlayerMoves.Vehicle(job.Result.Vehicle).Item2;
            }
            if (!job.Vehicle || !job.Vehicle.gameObject.activeInHierarchy)
            {
                Drop(job);
                if (job.Result == null) PlayerMoves.EndWatch(job.Vehicle);
                Answer(job, new ModVehicleMoveResult(ModMoveStatus.VehicleGone, null, null, job.LeftOut, MoveRules.Vehicle(ModMoveStatus.VehicleGone)));
                return;
            }
            var seats = job.Result;
            if (seats == null) return;
            if (seats.Moved.Count == 0 || !PlayerMovesGame.HasDriver(job.Vehicle))
            {
                Drop(job);
                Answer(job, seats.Status != ModMoveStatus.Done ? seats
                    : new ModVehicleMoveResult(ModMoveStatus.NotArrived, seats.Vehicle, seats.Moved, seats.LeftOut, MoveRules.NoDriver));
                return;
            }

            var yaw = PlayerMovesGame.PilotYaw(job.Vehicle);
            bool looks = yaw.HasValue && VehicleRules.Looks(yaw.Value, PlayerMovesGame.Heading(job.Vehicle));
            // A copy of the game's was never held, so it goes at once.
            if (!job.Original && !VehicleRules.Ready(yaw.HasValue, looks, now - job.Since)) return;
            Unlock(job);
            PlayerMovesGame.Push(job.Vehicle, job.Speed);
            job.Pushed = true;
            job.PushedAt = now;
            job.From = job.Vehicle.transform.position;
            Answer(job, seats);
        }

        private static void Answer(Job job, ModVehicleMoveResult result)
        {
            if (job.Answered) return;
            job.Answered = true;
            Deliver(job.Mod, job.Done, job.Release, result);
        }

        private static void Unlock(Job job)
        {
            if (!job.Locked) return;
            job.Locked = false;
            try { if (job.Vehicle) PlayerMovesGame.LetGo(job.Vehicle, job); }
            catch (Exception e) { Warn("letting a held vehicle go failed: " + e.GetType().Name + ": " + e.Message); }
        }

        // Everything the toolkit put on the vehicle comes off, each thing once.
        private static void Free(Job job)
        {
            Unlock(job);
            if (!job.KeptAwake) return;
            job.KeptAwake = false;
            try { if (job.Vehicle) PlayerMovesGame.AllowOptimization(job.Vehicle, job); }
            catch (Exception e) { Warn("letting a held vehicle go failed: " + e.GetType().Name + ": " + e.Message); }
        }

        private static void Drop(Job job)
        {
            Jobs.Remove(job);
            Free(job);
        }

        private static void EndAll()
        {
            foreach (var job in new List<Job>(Jobs))
            {
                try
                {
                    Drop(job);
                    // Seats that went well say nothing now: the vehicle was still waiting to go.
                    var seats = job.Result;
                    Answer(job, seats != null && seats.Status != ModMoveStatus.Done ? seats
                        : new ModVehicleMoveResult(ModMoveStatus.NotInWorld, null, null, job.LeftOut, MoveRules.WorldChanged));
                }
                catch (Exception e) { Warn("a vehicle change couldn't be ended: " + e.GetType().Name + ": " + e.Message); }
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
