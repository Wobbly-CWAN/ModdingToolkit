using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Vehicles and the players in them. (0.8.0)</summary>
    public static class ModVehicles
    {
        /// <summary>Whether this game version can seat players and move them between vehicles. (0.8.0)</summary>
        public static bool Available => PlayerMoves.SeatsAvailable;

        /// <summary>
        /// Moves everyone in one vehicle straight into another, in seat order, so the driver keeps driving; without a driver the first
        /// passenger becomes it. From the host, or you when playing alone; nobody else needs a mod. It happens before this returns: set the
        /// new vehicle's speed right after (a plane needs more: use the call with a speed). Keys stay down across the change: a standing
        /// car drives off at once. Until <paramref name="done"/>, a Teleport of these players is Busy. With fewer seats in <paramref name="to"/> than people, those for whom there's no seat get out
        /// first, without being knocked out; the status is still Done and <see cref="ModVehicleMoveResult.LeftOut"/> holds them. When it's
        /// refused, everybody still sits in the old one. The old vehicle is emptied,
        /// unhitched, switched off and hidden on every PC. It stays yours: delete it after a second or more, because a camera still on it
        /// would freeze. Meant for vehicles your mod made. <paramref name="done"/> runs exactly once on the main thread. To hold a vehicle
        /// with the game's own lock: its handles are a list, so add one once and remember it yourself; the game's "is it locked" is wrong
        /// for a new vehicle. Throws when mod, from or to is null, or both are the same. (0.8.0)
        /// </summary>
        public static void MovePlayers(PluginBase mod, GameObject from, GameObject to, Action<ModVehicleMoveResult> done = null)
            => VehicleMoves.MovePlayers(mod, from, to, done);
    }

    /// <summary>The result of <see cref="ModVehicles.MovePlayers"/>. (0.8.0)</summary>
    public sealed class ModVehicleMoveResult
    {
        internal ModVehicleMoveResult(ModMoveStatus status, GameObject vehicle, IReadOnlyList<ModPlayer> moved, IReadOnlyList<ModPlayer> leftOut, string reason)
        { Status = status; Vehicle = vehicle; Moved = moved ?? new ModPlayer[0]; LeftOut = leftOut ?? new ModPlayer[0]; Reason = reason; }

        /// <summary>What came of it: Done when everyone who had a seat was seen sitting in the new vehicle.</summary>
        public ModMoveStatus Status { get; }
        /// <summary>
        /// Where they sit now: the new vehicle, or the copy the game made of it (go on with this one). When refused, the old one.
        /// Null when that vehicle is gone.
        /// </summary>
        public GameObject Vehicle { get; }
        /// <summary>Who sits in <see cref="Vehicle"/> now, in seat order; never null.</summary>
        public IReadOnlyList<ModPlayer> Moved { get; }
        /// <summary>Who got out because there was no seat for them, or the game gave them none; never null.</summary>
        public IReadOnlyList<ModPlayer> LeftOut { get; }
        /// <summary>One line for the person who asked, for every status but Done; else null.</summary>
        public string Reason { get; }
        /// <summary>The status, how many moved and were left out, and the reason.</summary>
        public override string ToString() => Status + " (" + Moved.Count + " moved, " + LeftOut.Count + " left out)" + (Reason != null ? ": " + Reason : "");
    }
}
