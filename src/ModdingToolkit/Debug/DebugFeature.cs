using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    // STUB: the debug screen (F). Replaced by the real implementation.
    internal static class DebugFeature
    {
        internal static bool Visible { get; set; }
        internal static void Init(ModdingToolkitPlugin plugin) { }
        internal static void AddPlayerSection(BaseUnityPlugin mod, string title, Func<ModPlayer, IEnumerable<string>> lines) { }
        internal static void AddSection(BaseUnityPlugin mod, string title, Func<IEnumerable<string>> lines) { }
    }
}
