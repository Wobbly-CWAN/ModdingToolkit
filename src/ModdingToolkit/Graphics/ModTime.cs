using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The world's time of day, read-only. Works offline, on the host and on online clients (whose time follows the host's).
    /// The island, Space, the arcade and the main menu each have their own day-night cycle. Read the state in
    /// <see cref="ModWorld.Loaded"/>, then follow <see cref="DayChanged"/>.
    /// </summary>
    public static class ModTime
    {
        /// <summary>False when this game version lacks what the toolkit reads; then the reads give their no-cycle values and nothing fires.</summary>
        public static bool Available => TimeFeature.Ready;

        /// <summary>The loaded world has a day-night cycle now.</summary>
        public static bool HasCycle => TimeFeature.Cycle() != null;

        /// <summary>
        /// The time in the game's units, from 0 up to (not including) 360: 0 morning, 90 midday, 180 evening, 270 midnight.
        /// 90 when there's no cycle.
        /// </summary>
        public static float TimeOfDay => TimeFeature.TimeOfDay();

        /// <summary>The game's day flag: true from 0 to 180 inclusive. True when there's no cycle.</summary>
        public static bool IsDay => TimeFeature.IsDay();

        /// <summary>The cycle's sun light, or null when there's no cycle (or it's been destroyed).</summary>
        public static Light Sun => TimeFeature.Light(true);

        /// <summary>The cycle's moon light, or null when there's no cycle (or it's been destroyed).</summary>
        public static Light Moon => TimeFeature.Light(false);

        /// <summary>
        /// Day began (true) or night began (false). Not raised while a world loads (from <see cref="ModWorld.Unloading"/> until
        /// <see cref="ModWorld.Loaded"/>), so the time a world loads with isn't a change: read <see cref="IsDay"/> in Loaded.
        /// On an online client the time follows the host's by the shortest way round, so after the host jumps the time it can
        /// run backwards and cross either boundary either way, and just after joining it can still be catching up, which can
        /// raise one event after Loaded. The argument is always the new state. A handler that changes the time gets no nested
        /// event: the new state goes out once every handler has seen this one. A plain event: each handler is guarded on its own.
        /// </summary>
        public static event Action<bool> DayChanged { add { TimeFeature.DayHandlers += value; } remove { TimeFeature.DayHandlers -= value; } }
    }
}
