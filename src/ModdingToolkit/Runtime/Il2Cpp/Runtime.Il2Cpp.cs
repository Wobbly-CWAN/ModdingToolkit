// Game Pass (IL2CPP, BepInEx 6): compiled only into the net6.0 build. Runtime/Mono has the same names for Steam.
// Public signatures written with PluginBase take UnityPlugin here, which mods name BaseUnityPlugin (WobblyCWAN.Sdk alias).
global using PluginBase = ModdingToolkit.UnityPlugin;

namespace ModdingToolkit
{
    // BasePlugin already has a public Log, so ToolkitMod declares none here.
    public abstract partial class ToolkitMod { }

    /// <summary>Which edition this DLL was built for.</summary>
    internal static class Edition
    {
        internal static readonly bool GamePass = true;
        /// <summary>Whether an exception a finalizer returns reaches the patched method's caller. IL2CPP: no, the detour
        /// trampoline catches and logs it, and the native caller gets the method's default result.</summary>
        internal static readonly bool PatchesPassExceptions = false;
        /// <summary>Game Pass ships no version.txt: GameInfo.Version is the game's Application.version (1.2.0.0 in its PlayerSettings, as Steam's).</summary>
        internal static readonly bool VersionFromApplication = true;
        /// <summary>
        /// The achievement managers whose UpdateAchievementToken hands a token to the platform (Xbox: GameCore; Lite). The Game
        /// Pass build has no SteamAchievementManager (RefCheck against the interop).
        /// </summary>
        internal static readonly string[] TokenAchievementManagers = { "GameCoreAchievementManager", "LiteAchievementManager" };
    }
}
