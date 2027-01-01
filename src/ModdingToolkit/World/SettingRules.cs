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
    }
}
