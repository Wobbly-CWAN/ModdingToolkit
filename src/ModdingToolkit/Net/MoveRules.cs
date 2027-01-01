// The rules behind Teleport and Respawn. No Unity or game types: the offline tests compile this file.
using System;
using System.Globalization;

namespace ModdingToolkit
{
    internal static class MoveRules
    {
        // Seconds. The load budget is shared by the chunk and terrain waits. Exit + load + the longest verify stays under
        // the cap, so the cap only fires when something stalls.
        internal const float ExitSeconds = 1f, LoadSeconds = 12f, VerifyTeleportSeconds = 2f, VerifyRespawnSeconds = 10f,
            MoveSeconds = 25f, HoldSeconds = 25f, NetworkSeconds = 2f, SeatGapSeconds = 0.5f,
            ReplaceSeconds = 10f;   // the game loads a copy of a vehicle it replaces

        /// <summary>A vehicle farther off has its place loaded before someone is put in it.</summary>
        internal const float FarMetres = 100f;

        /// <summary>Within 2 m across and 5 m up or down (the kit's rule).</summary>
        internal static bool Near(V3? position, V3 target)
        {
            if (!position.HasValue) return false;
            var d = position.Value - target;
            return Math.Sqrt(d.X * d.X + d.Z * d.Z) <= 2.0 && Math.Abs(d.Y) <= 5f;
        }

        /// <summary>
        /// Where a move expects its player once the toolkit has moved them clear of a piece: the new spot when they had arrived,
        /// otherwise as before (still on the way, or a body that a respawn is about to replace).
        /// </summary>
        internal static V3? Shifted(bool acted, V3? expected, V3 from, V3 to) =>
            acted && expected.HasValue && Near(from, expected.Value) ? to : expected;

        /// <summary>Whether the mover's PC is told to skip the pop-in: remote, with a toolkit that has the channel.</summary>
        internal static bool ShouldSendPrep(bool isLocal, bool hasPeer, bool hasChannel) => !isLocal && hasPeer && hasChannel;

        /// <summary>False for a NaN, infinite or near-zero rotation; otherwise the unit rotation.</summary>
        internal static bool TryNormalise(float x, float y, float z, float w, out float nx, out float ny, out float nz, out float nw)
        {
            nx = ny = nz = nw = 0f;
            if (!Finite(x) || !Finite(y) || !Finite(z) || !Finite(w)) return false;
            double sq = (double)x * x + (double)y * y + (double)z * z + (double)w * w;
            if (sq < 1e-6) return false;
            double l = Math.Sqrt(sq);
            nx = (float)(x / l); ny = (float)(y / l); nz = (float)(z / l); nw = (float)(w / l);
            return true;
        }

        internal static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        internal static ModCommandResult KindOf(ModMoveStatus status)
        {
            switch (status)
            {
                case ModMoveStatus.Done: return ModCommandResult.Ran;
                case ModMoveStatus.Failed:
                case ModMoveStatus.Unavailable:
                case ModMoveStatus.NotArrived:
                case ModMoveStatus.StillLying: return ModCommandResult.Failed;
                default: return ModCommandResult.Refused;
            }
        }

        // ---- the reason lines ----

        internal const string OffThread = "Players can only be moved from the main thread.";
        internal const string Broke = "That didn't work (see the log).";
        internal const string Unavailable = "Moving players doesn't work on this game version (see the log).";
        internal const string Left = "That player has left.";
        internal const string NotAuthority = "Only the host can move players in an online game.";
        internal const string NotInWorld = "Not in a world where players can be moved.";
        internal const string BadNumber = "That position or rotation isn't a valid number.";
        internal const string RespawnByMode = "Respawning isn't possible in this game mode.";
        internal const string WorldChanged = "The world changed before the move finished.";
        internal const string TooLong = "That took too long, so it stopped.";

        internal const string SeatsUnavailable = "Seating players doesn't work on this game version (see the log).";
        internal const string UnknownRider = "Someone aboard couldn't be identified.";
        internal const string NoDriver = "Nobody drives the new vehicle.";

        /// <summary>A vehicle that can't be used at all.</summary>
        internal static string Vehicle(ModMoveStatus status) =>
            status == ModMoveStatus.NotAVehicle ? "That isn't a vehicle with seats." : "That vehicle is gone, or not ready yet.";
        internal static string VehicleHeld(string holder) => holder + " is holding one of the vehicles.";
        internal static string SeatTaken(bool one) => one ? "That seat is taken." : "Every seat is taken.";

        /// <summary>Why a player doesn't get the seat.</summary>
        internal static string Seat(ModMoveStatus status, string name, ModVehicleSeat seat)
        {
            if (status == ModMoveStatus.SeatTaken) return SeatTaken(seat == ModVehicleSeat.Driver);
            if (status != ModMoveStatus.SeatRefused) return Vehicle(status);
            return seat == ModVehicleSeat.Passenger
                ? name + " can't get in as a passenger: the vehicle is locked, doesn't let them in, or nobody is driving."
                : name + " can't get into that vehicle (it's locked, or doesn't let them in).";
        }

        internal static string NotSeated(string name) => name + " didn't get in: the host doesn't see them sitting in the vehicle.";
        internal static string Name(string name, string id) => string.IsNullOrEmpty(name) ? "Player " + id : name;
        internal static string Busy(string name, string holder) => name + " is already being moved by " + holder + ".";
        internal static string Dead(string name) => name + " is dead; the game respawns them by itself.";
        internal static string NoCharacter(string name) => name + " has no character right now.";
        internal static string InCutscene(string name) => name + " is in a cutscene.";
        internal static string RespawnHeld(string name) => "The game doesn't let " + name + " respawn right now (a job, a mission or sleeping).";
        internal static string StillSeated(string name) => name + " can't leave that seat right now (it's locked, as in some jobs).";
        internal static string LeftDuring(string name) => name + " left before the move finished.";
        internal static string NotThere(string name, float metres) =>
            name + " didn't arrive: the host sees them " + metres.ToString("0", CultureInfo.InvariantCulture) + " m from the spot.";
        internal static string StillLying(string name) => name + " was moved but is still lying down: something holds them there.";
        internal static string NoNewCharacter(string name) => name + " has no new character after 10 s.";
    }
}
