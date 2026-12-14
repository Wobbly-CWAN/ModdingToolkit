using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The world's time of day, read-only. Works offline, on the host and on online clients (whose time follows the host's).
    /// The island, Space and the arcade each have their own day-night cycle; on the main menu there's none.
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

        /// <summary>The cycle's sun light, or null when there's no cycle.</summary>
        public static Light Sun => TimeFeature.Light(true);

        /// <summary>The cycle's moon light, or null when there's no cycle.</summary>
        public static Light Moon => TimeFeature.Light(false);

        /// <summary>
        /// Day began (true) or night began (false). Not raised for the time a world loads with. On an online client the time
        /// follows the host's by the shortest way round, so after the host jumps the time it can run backwards and cross either
        /// boundary either way: the argument is always the new state. A plain event: each handler is guarded on its own.
        /// </summary>
        public static event Action<bool> DayChanged { add { TimeFeature.DayHandlers += value; } remove { TimeFeature.DayHandlers -= value; } }
    }
}
