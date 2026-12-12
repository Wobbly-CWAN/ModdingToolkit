using System;
using BepInEx;

namespace ModdingToolkit
{
    // STUB: the in-game mods menu (B) and its hotkeys (C). Replaced by the real implementation.
    internal static class MenuFeature
    {
        internal static void Init(ModdingToolkitPlugin plugin) { }
        internal static void Add(BaseUnityPlugin mod, string title, Action<MenuPage> build) { }
        internal static bool IsOpen(ModPlayer p) => false;
        internal static void Open(ModPlayer p) { }
        internal static void Close(ModPlayer p) { }
        internal static void Refresh(ModPlayer p) { }
    }
}
