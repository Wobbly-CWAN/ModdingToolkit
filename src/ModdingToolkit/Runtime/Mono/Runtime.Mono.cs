// Steam (Mono, BepInEx 5): compiled only into the net472 build (WobblyCWAN.Sdk's Mono/ folders). Runtime/Il2Cpp has the
// same names for Game Pass. The alias vanishes in IL, so every signature written with PluginBase is the 0.4.x
// BaseUnityPlugin one, byte for byte.
global using PluginBase = BepInEx.BaseUnityPlugin;
using BepInEx.Logging;

namespace ModdingToolkit
{
    public abstract partial class ToolkitMod
    {
        /// <summary>Log source of this mod.</summary>
        protected ManualLogSource Log => Logger;
    }

    /// <summary>Which edition this DLL was built for.</summary>
    internal static class Edition
    {
        internal static readonly bool GamePass = false;
        /// <summary>Whether an exception a finalizer returns reaches the patched method's caller.</summary>
        internal static readonly bool PatchesPassExceptions = true;
        /// <summary>Steam: version.txt only, as before.</summary>
        internal static readonly bool VersionFromApplication = false;
        /// <summary>The achievement managers whose UpdateAchievementToken hands a token to the platform.</summary>
        internal static readonly string[] TokenAchievementManagers = { "SteamAchievementManager" };
    }
}
