using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// What's on top for each local player: the Tab menu, or one of the game's UIs over it (a prompt, ModNotify's included;
    /// the pause menu; Options; the Mods window; the console). Only the top UI hears cancel and the keys: under something
    /// else the Tab menu's own Update (it reads UICancel and SandboxMenu straight from Rewired) is skipped, the keyboard hold
    /// is let go, and the kit's keys do nothing. A UI that just went away still counts for one more frame, so the press that
    /// closed it can't also reach the menu. Main thread.
    /// </summary>
    internal static class KitStack
    {
        private static readonly Dictionary<object, int> coveredAt = new Dictionary<object, int>();
        private static int pruneAt;

        /// <summary>True when nothing is over this player's open Tab menu now or in the last frame (a kit window counts).</summary>
        internal static bool OnTop(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc)
        {
            if (!canvas || !pc) return false;
            return Settle(canvas, Covered(pc) || KitWindows.HasWindow(pc));
        }

        /// <summary>True when nothing is over this window now or in the last frame, and it's its player's top window.</summary>
        internal static bool OnTop(KitWindowView w)
        {
            if (w == null) return false;
            bool covered = !KitWindows.IsTop(w) || (w.Pc ? Covered(w.Pc) : CoveredMainMenu());
            return Settle(w, covered);
        }

        private static bool Settle(object key, bool covered)
        {
            int frame = Time.frameCount;
            if (covered) { coveredAt[key] = frame; return false; }
            if (coveredAt.TryGetValue(key, out int at) && frame - at <= 1) return false;
            if (frame >= pruneAt)
            {
                pruneAt = frame + 600;
                var dead = new List<object>();
                foreach (var k in coveredAt.Keys)
                    if (k is UnityEngine.Object o ? !o : k is KitWindowView v && v.Destroyed) dead.Add(k);
                foreach (var k in dead) coveredAt.Remove(k);
            }
            return true;
        }

        /// <summary>The main menu's window: under Options, the Mods window, a prompt or the shared keyboard, or the console's typing.</summary>
        private static bool CoveredMainMenu()
        {
            var options = UnitySingleton<UIOptionsCanvas>.GetRawInstance();
            if (options && options.IsShowing()) return true;
            try { if (SettingsFeature.WindowShowing) return true; } catch { }
            try { if (NotifyInput.IsOpen || ConsoleFeature.InputCaptured) return true; } catch { }
            try
            {
                var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
                if (prompts && prompts.IsShowingGeneric()) return true;
            }
            catch { }
            if (KitField.SharedKeyboardShowing) return true;
            return false;
        }

        /// <summary>A prompt, or what <see cref="OverPrompt"/> names, is up for this player.</summary>
        internal static bool Covered(PlayerController pc)
        {
            try
            {
                if (NotifyGame.PromptShowing(NotifyGame.BasicPrompt(pc))) return true;
            }
            catch { }
            return OverPrompt(pc);
        }

        /// <summary>What can be over a player's prompt: the on-screen keyboard, pause, Options, the Mods window, typing.</summary>
        internal static bool OverPrompt(PlayerController pc)
        {
            if (KeyboardPromptShowing(pc)) return true;
            var pause = UnitySingleton<UIPauseMenuCanvas>.GetRawInstance();
            if (pause && pause.IsShowing()) return true;
            var options = UnitySingleton<UIOptionsCanvas>.GetRawInstance();
            if (options && options.IsShowing()) return true;
            try { if (SettingsFeature.WindowShowing) return true; } catch { }
            try { if (NotifyInput.IsOpen || ConsoleFeature.InputCaptured) return true; } catch { }   // ModNotify's input line, or the console
            return false;
        }

        // The game's on-screen keyboard for pads (UIPlayerBasedPromptKeyboard, per player; not in every game version).
        private static System.Reflection.MethodInfo getKeyboard;
        private static bool keyboardLooked;

        private static bool KeyboardPromptShowing(PlayerController pc)
        {
            try
            {
                if (!keyboardLooked)
                {
                    keyboardLooked = true;
                    getKeyboard = HarmonyLib.AccessTools.Method(typeof(UIPlayerBasedPromptCanvas), "GetKeyboardPrompt", Type.EmptyTypes);
                }
                if (getKeyboard == null) return false;
                var pbui = pc.GetPlayerBasedUI();
                var canvas = pbui ? pbui.GetUIPromptCanvas() : null;
                var kb = canvas ? getKeyboard.Invoke(canvas, null) as UIPlayerBasedCanvas : null;
                return kb && kb.IsShowing();
            }
            catch { return false; }
        }
    }
}