using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using IngameDebugConsole;
using Rewired;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The parts of the console that touch game or library types, each in its own method so a missing type fails only that call.
    /// Private game member used: GameInstance.UpdateInGameConsole (AccessTools, patched with a prefix that skips it).
    /// </summary>
    internal static class ConsoleGame
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RequireLibrary()
        {
            var t = new[] { typeof(DebugLogConsole), typeof(GameInstance), typeof(ReInput) };
            if (t[0] == null) throw new InvalidOperationException();
        }

        /// <summary>
        /// The game's F6 opens yasirkula's console when its prefab field is set (it is at startup, and dead in a world).
        /// The toolkit's window replaces it, so the game's F6 handler is skipped. False if this game has no such method.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SuppressGameConsole(string harmonyId)
        {
            var m = AccessTools.Method(typeof(GameInstance), "UpdateInGameConsole");
            if (m == null) return false;
            new Harmony(harmonyId).Patch(m, prefix: new HarmonyMethod(AccessTools.Method(typeof(ConsoleGame), nameof(SkipOriginal))));
            return true;
        }

        private static bool SkipOriginal() => false;

        // ---- player 1's input and the cursor ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object FirstInputManager()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var pc = UnitySingleton<GameInstance>.Instance.GetFirstLocalPlayerController();
            return pc != null ? pc.GetPlayerControllerInputManager() : null;
        }

        /// <summary>Turns player 1's gameplay input off and asks the game to show the cursor, both under <paramref name="handle"/>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Lock(object manager, object handle)
        {
            var m = manager as PlayerControllerInputManager;
            if (m == null) return;
            m.DisableGameplayInput(GameTypes.Key(handle));
            m.ShowCursor(GameTypes.Key(handle));
        }

        /// <summary>
        /// Gives the input back and drops the cursor request. The game only touches Cursor.visible while the player last used
        /// mouse and keyboard, so the cursor is then set the way the game's own rule has it (visible only when some menu still
        /// wants it and the player is on mouse and keyboard; confined when wanted, else locked).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Unlock(object manager, object handle)
        {
            var m = manager as PlayerControllerInputManager;
            if (m == null) return;
            m.EnableGameplayInput(GameTypes.Key(handle));
            m.HideCursor(GameTypes.Key(handle));
            bool wanted = m.IsCursorVisible();
            Cursor.visible = wanted && m.IsUsingMouseKeyboard();
            Cursor.lockState = wanted ? CursorLockMode.Confined : CursorLockMode.Locked;
        }

        /// <summary>
        /// Turns off Rewired's keyboard (and the mouse when asked), so typing and clicking reach no game action (pause, map,
        /// emotes, the game's menus under the window). Sets the flags for the ones it turned off; leaves ones already off alone.
        /// Through <see cref="KeyboardHold"/>, which counts who holds them.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void HoldKeyboardMouse(ref bool keyboard, ref bool mouse, bool withMouse)
        {
            if (!ReInput.isReady) return;
            var kb = ReInput.controllers.Keyboard;
            if (kb != null && kb.enabled) { kb.enabled = false; keyboard = true; }
            if (!withMouse) return;
            var ms = ReInput.controllers.Mouse;
            if (ms != null && ms.enabled) { ms.enabled = false; mouse = true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ReleaseKeyboardMouse(bool keyboard, bool mouse)
        {
            if (!ReInput.isReady) return;
            if (keyboard && ReInput.controllers.Keyboard != null) ReInput.controllers.Keyboard.enabled = true;
            if (mouse && ReInput.controllers.Mouse != null) ReInput.controllers.Mouse.enabled = true;
        }

        // ---- the library's command table ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Register(string name, string desc, Action<string[]> run)
        {
            GameCalls.AddConsoleCommand(name, desc, run);
        }

        /// <summary>Replaces the library's help (same signatures), which lists each toolkit command five times, once per overload.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ReplaceHelp(Action all, Action<string> matching) => GameCalls.ReplaceConsoleHelp(all, matching);

        /// <summary>Every command the library knows (name, signature with markup), one per overload.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<KeyValuePair<string, string>> LibraryCommands()
        {
            var found = GameCalls.FindConsoleCommands();
            var res = new List<KeyValuePair<string, string>>(found.Count);
            foreach (var m in found) if (m != null) res.Add(new KeyValuePair<string, string>(m.command, m.signature));
            return res;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Execute(string line) => DebugLogConsole.ExecuteCommand(line);

        /// <summary>
        /// Lines other code sends straight to the library reach the toolkit's parser for the toolkit-parsed commands. False if
        /// the library has no such method.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool RouteExecute(string harmonyId)
        {
            var m = AccessTools.Method(typeof(DebugLogConsole), "ExecuteCommand", new[] { typeof(string) });
            if (m == null) throw new MissingMethodException("DebugLogConsole", "ExecuteCommand");
            new Harmony(harmonyId).Patch(m, prefix: new HarmonyMethod(AccessTools.Method(typeof(ConsoleGame), nameof(RoutePrefix))));
            return true;
        }

        private static bool routeWarned;

        private static bool RoutePrefix(string __0)
        {
            try { return !ConsoleFeature.Intercept(__0); }
            catch (Exception e)
            {
                if (!routeWarned) { routeWarned = true; ModdingToolkitPlugin.LogSource?.LogWarning("Console: routing a line failed (logged once): " + e); }
                return false;   // it may have run in part: not twice
            }
        }
    }
}
