using System;
using BepInEx;

namespace ModdingToolkit
{
    // STUB: the per-world settings feature (D). Replaced by the real implementation.
    internal static class WorldFeature
    {
        internal static void Init(ModdingToolkitPlugin plugin) { }
        internal static WorldConfigFile For(BaseUnityPlugin mod) => new WorldConfigFile(mod);
        internal static WorldSetting<T> Bind<T>(WorldConfigFile f, string section, string key, Func<T> def, string description) => new WorldSetting<T>(f, section, key, def, description);
        internal static bool IsActive(WorldConfigFile f) => false;
        internal static int Slot(WorldConfigFile f) => 0;
        internal static T Get<T>(WorldSetting<T> s) => s.DefaultValue();
        internal static void Set<T>(WorldSetting<T> s, T v) { }
    }
}
