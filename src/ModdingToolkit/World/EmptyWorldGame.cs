using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace ModdingToolkit
{
    /// <summary>
    /// The game calls behind the empty world, each its own method so a missing member fails only that call.
    /// </summary>
    internal static class EmptyWorldGame
    {
        /// <summary>
        /// The scene's address. The same in the catalogs of 0.9.6.5 to 1.2, and a guest can compare it before the game's data
        /// is in. Never compare the scene's name: it's a GUID.
        /// </summary>
        internal const string Address = "Arcade/Sandbox/Scenes/Sandbox_Empty.unity";

        /// <summary>Throws when this game lacks something used here.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Check()
        {
            Need(typeof(HawkSceneManager), "GetActiveSceneData");
            Need(typeof(HawkSceneManager), "LoadSceneAsync");
            Need(typeof(HawkSceneManager), "HasFinishedAllSceneAsyncLoading");
            Need(typeof(LoadUnloadSceneData), "GetPathRaw");
            Need(typeof(GameInstance), "Load");
            Need(typeof(PersistentContentManager), "GetAllArcadeOfficalModesData");
            Need(typeof(AllArcadeOfficalModesData), "IsSceneAMode");
            Need(typeof(ModdablePlayerController), "ServerSetSandboxUIEnabled");
        }

        private static void Need(Type type, string method)
        {
            if (!AccessTools.GetDeclaredMethods(type).Exists(m => m.Name == method)) throw new MissingMethodException(type.Name, method);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsHere()
        {
            var data = HawkSceneManager.GetActiveSceneData();
            return data != null && string.Equals(data.GetPathRaw(), Address, StringComparison.Ordinal);
        }

        /// <summary>The game's data names the scene. False also while that data is still loading.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SceneNamed()
        {
            var content = UnitySingleton<PersistentContentManager>.GetRawInstance();
            if (!content) return false;
            var modes = content.GetAllArcadeOfficalModesData();
            return modes && modes.IsSceneAMode(Address);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool NoArcade() => Mode() == (int)ArcadeMode.None;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int Mode()
        {
            var arcade = UnitySingleton<ArcadeInstance>.GetRawInstance();
            var lobby = arcade ? arcade.GetLobbyInstance() : null;
            return (int)(lobby ? lobby.GetArcadeMode() : ArcadeMode.None);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ScenesLoading() => !HawkSceneManager.HasFinishedAllSceneAsyncLoading();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Load()
        {
            // Not the constructor with the address: its parameters differ on 0.9.6.5.
            var data = new LoadUnloadSceneData { bAddressables = true };
            data.SetPath(Address);
            HawkSceneManager.LoadSceneAsync(data);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LoadIsland() => UnitySingleton<GameInstance>.GetRawInstance().Load(LoadScene.WobblyIsland);

        /// <summary>The sandbox's spawn menu, off for every player. The game sends nothing when a player's is off already.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SandboxMenuOff()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (!gi) return;
            Exception failed = null;
            foreach (var pc in gi.GetPlayerControllers())
            {
                // Each on its own: one that throws doesn't keep the menu on for those after it.
                try { MenuOff(pc); }
                catch (Exception e) { failed = e; }
            }
            if (failed != null) throw failed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MenuOff(PlayerController pc)
        {
            if (!pc) return;
            var moddable = ModInterop.As<ModdablePlayerController>(pc);
            if (moddable) moddable.ServerSetSandboxUIEnabled(false);
        }
    }
}
