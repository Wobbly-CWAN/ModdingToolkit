using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>Where a value set on a per-world setting goes.</summary>
    internal enum SettingTarget { Refused, File, Memory }

    /// <summary>Pure, so it's tested offline.</summary>
    internal static class SettingRules
    {
        /// <param name="guarded">The empty world: nothing set here may reach the world's file.</param>
        /// <param name="closed">The island's values are back and the next world isn't in yet.</param>
        /// <param name="events">World loads are seen, so a value kept in memory will be dropped on leaving.</param>
        /// <param name="allowed">The setting asked for changes in the empty world.</param>
        internal static SettingTarget Target(bool guarded, bool closed, bool events, bool allowed)
        {
            if (closed) return SettingTarget.Refused;
            if (!guarded) return SettingTarget.File;
            return events && allowed ? SettingTarget.Memory : SettingTarget.Refused;
        }

        /// <summary>
        /// Puts the world's own value back and says whether mods should hear of a change. Set before it's compared, so a type
        /// whose Equals throws can't keep the value from the empty world.
        /// </summary>
        internal static bool PutBack<T>(ref T current, T kept)
        {
            var was = current;
            current = kept;
            try { return !EqualityComparer<T>.Default.Equals(was, kept); }
            catch (Exception) { return true; }
        }

        /// <summary>What the console says after a per-world setting's value.</summary>
        internal static string Tag(bool inMemory, bool loaded, bool readOnly) =>
            (inMemory ? "[until you leave the empty world" : loaded ? "[this world" : "[this world, no world loaded")
            + (readOnly ? ", read-only]" : "]");
    }
}
