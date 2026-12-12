using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using IngameDebugConsole;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The parts of the console that touch game or library types, each in its own method so a missing type fails only that call.
    /// Private game member used: GameInstance.ingameDebugConsolePrefab (AccessTools field, read and write).
    /// </summary>
    internal static class ConsoleGame
    {
        private static FieldInfo prefabField;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RequireLibrary()
        {
            var t = new[] { typeof(DebugLogConsole), typeof(DebugLogManager) };
            if (t[0] == null) throw new InvalidOperationException();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool GameInstanceExists() => UnitySingleton<GameInstance>.InstanceExists;

        /// <summary>True when the game's F6 would do nothing (prefab field null). False when it is set or the field can't be read.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool GamePrefabNull()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return false;
            if (Field() == null) return false;
            return !(prefabField.GetValue(UnitySingleton<GameInstance>.Instance) as UnityEngine.Object);
        }

        private static FieldInfo Field() => prefabField ?? (prefabField = AccessTools.Field(typeof(GameInstance), "ingameDebugConsolePrefab"));

        /// <summary>Fills the game's null prefab with the library's loaded prefab asset. Returns "wired", "already set", "no game instance" or "asset not found".</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Wire()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return "no game instance";
            var f = Field();
            if (f == null) return "field missing";
            var gi = UnitySingleton<GameInstance>.Instance;
            if (f.GetValue(gi) as UnityEngine.Object) return "already set";
            foreach (var m in Resources.FindObjectsOfTypeAll<DebugLogManager>())
            {
                if (m == null || m.gameObject.scene.IsValid()) continue;   // the asset, not a live instance
                f.SetValue(gi, m.gameObject);
                return "wired";
            }
            return "asset not found";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object FirstInputManager()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var pc = UnitySingleton<GameInstance>.Instance.GetFirstLocalPlayerController();
            return pc != null ? pc.GetPlayerControllerInputManager() : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void DisableInput(object manager, object handle) { (manager as PlayerControllerInputManager)?.DisableGameplayInput(handle); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void EnableInput(object manager, object handle) { (manager as PlayerControllerInputManager)?.EnableGameplayInput(handle); }

        // ---- the library's command table ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Register(string name, string desc, Action<string[]> run)
        {
            DebugLogConsole.AddCommand(name, desc, () => run(new string[0]));
            DebugLogConsole.AddCommand<string>(name, desc, a => run(new[] { a }), "arg1");
            DebugLogConsole.AddCommand<string, string>(name, desc, (a, b) => run(new[] { a, b }), "arg1", "arg2");
            DebugLogConsole.AddCommand<string, string, string>(name, desc, (a, b, c) => run(new[] { a, b, c }), "arg1", "arg2", "arg3");
            DebugLogConsole.AddCommand<string, string, string, string>(name, desc, (a, b, c, d) => run(new[] { a, b, c, d }), "arg1", "arg2", "arg3", "arg4");
        }

        /// <summary>True while the game's own console window (the wired prefab) is shown. Public members only.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool GameConsoleVisible()
        {
            var m = DebugLogManager.Instance;
            return m != null && m.IsLogWindowVisible;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Execute(string line) => DebugLogConsole.ExecuteCommand(line);
    }
}
