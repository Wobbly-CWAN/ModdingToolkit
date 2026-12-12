using System;
using BepInEx;

namespace ModdingToolkit
{
    // STUB: the settings tab feature (A). Replaced by the real implementation.
    internal static class SettingsFeature
    {
        internal static void Init(ModdingToolkitPlugin plugin) { }
        internal static void AddPage(BaseUnityPlugin mod, string title, Action<SettingsPage> build) { }
        internal static void AddConfig(BaseUnityPlugin mod, string title) { }
    }
}
