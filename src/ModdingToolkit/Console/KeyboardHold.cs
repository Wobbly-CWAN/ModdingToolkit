using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Rewired's keyboard (and mouse) switched off while the toolkit takes typing: the console window and ModNotify's input
    /// line. Switched off, a key reaches no game action, Esc included (the game reads its pause key without checking the
    /// gameplay flag). Counted by owner, so one closing never hands the keyboard back under the other. Given back once
    /// nothing holds it and the keys that closed it are up: a release while Esc or Enter is still down would read as a fresh
    /// press (the pause menu). Controllers that were already off aren't touched. Main thread only.
    /// </summary>
    internal static class KeyboardHold
    {
        private static readonly Dictionary<object, bool> Owners = new Dictionary<object, bool>(ReferenceComparer.Instance);   // owner -> wants the mouse too
        private static bool keyboardOff, mouseOff;   // the ones we turned off
        private static int errors;

        /// <summary>Something holds the keyboard now.</summary>
        internal static bool Held => Owners.Count > 0;

        /// <summary>For the test seam: who holds it and what this class has switched off; "" when nothing.</summary>
        internal static string Describe()
        {
            if (Owners.Count == 0 && !keyboardOff && !mouseOff) return "";
            return $"keyboard hold: {Owners.Count} owner(s){(Owners.Values.Any(m => m) ? " with the mouse" : "")}, off by the toolkit: keyboard {keyboardOff}, mouse {mouseOff}";
        }

        /// <summary>Holds the keyboard (and the mouse) for <paramref name="owner"/>. Call it every frame while holding: the game may switch a controller back on.</summary>
        internal static void Take(object owner, bool mouse)
        {
            if (owner == null) return;
            Owners[owner] = mouse;
            Apply();
        }

        /// <summary>Ends <paramref name="owner"/>'s hold; the controllers come back once no one holds them and the closing keys are up.</summary>
        internal static void Give(object owner)
        {
            if (owner == null || !Owners.Remove(owner)) return;
            Tick();
        }

        /// <summary>Gives everything back now (the toolkit going away).</summary>
        internal static void ReleaseAll()
        {
            Owners.Clear();
            Release(keyboardOff, mouseOff);
        }

        /// <summary>Every frame, from the toolkit's Update.</summary>
        internal static void Tick()
        {
            Apply();
            bool wantKeyboard = Owners.Count > 0, wantMouse = Owners.Values.Any(m => m);
            bool kb = keyboardOff && !wantKeyboard, ms = mouseOff && !wantMouse;
            if (!kb && !ms) return;
            // The keyboard comes back once the closing keys are up; the mouse also waits for its buttons. A keyboard-only
            // hold (the input line) doesn't wait on a held mouse button (a player grabbing).
            if (ClosingKeysHeld()) return;
            Release(kb, ms && !MouseButtonsHeld());
        }

        private static void Apply()
        {
            if (Owners.Count == 0) return;
            bool kb = false, ms = false;
            try { ConsoleGame.HoldKeyboardMouse(ref kb, ref ms, Owners.Values.Any(m => m)); }
            catch (Exception e) { Fail("turning off Rewired's keyboard", e); }
            keyboardOff |= kb; mouseOff |= ms;
        }

        private static void Release(bool kb, bool ms)
        {
            if (!kb && !ms) return;
            if (kb) keyboardOff = false;
            if (ms) mouseOff = false;
            try { ConsoleGame.ReleaseKeyboardMouse(kb, ms); }
            catch (Exception e) { Fail("giving Rewired's keyboard back", e); }
        }

        private static bool ClosingKeysHeld()
        {
            var key = ConsoleFeature.Key?.Value.MainKey ?? KeyCode.None;
            // The mods menu holds the keyboard too: its key (F2) and the Sandbox key (Tab, or what the player bound) close it.
            var menuKey = MenuFeature.OpenKey?.Value.MainKey ?? KeyCode.None;
            var closeKey = MenuFeature.CloseKey();
            return Input.GetKey(KeyCode.Escape) || Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter)
                || (key != KeyCode.None && Input.GetKey(key)) || (menuKey != KeyCode.None && Input.GetKey(menuKey))
                || (closeKey != KeyCode.None && Input.GetKey(closeKey));
        }

        private static bool MouseButtonsHeld() => Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);

        private static void Fail(string what, Exception e)
        {
            if (errors++ < 5) ModdingToolkitPlugin.LogSource?.LogWarning("Keyboard: " + what + " failed: " + e);
        }
    }
}
