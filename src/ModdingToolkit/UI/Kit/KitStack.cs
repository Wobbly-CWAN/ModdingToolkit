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
        private static readonly Dictionary<UIPlayerBasedSandBoxMenuCanvas, int> coveredAt = new Dictionary<UIPlayerBasedSandBoxMenuCanvas, int>();
        private static int pruneAt;

        /// <summary>True when nothing is over this player's open Tab menu now or in the last frame.</summary>
        internal static bool OnTop(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc)
        {
            if (!canvas || !pc) return false;
            int frame = Time.frameCount;
            if (Covered(pc)) { coveredAt[canvas] = frame; return false; }
            if (coveredAt.TryGetValue(canvas, out int at) && frame - at <= 1) return false;
            if (frame >= pruneAt)
            {
                pruneAt = frame + 600;
                var dead = new List<UIPlayerBasedSandBoxMenuCanvas>();
                foreach (var k in coveredAt.Keys) if (!k) dead.Add(k);
                foreach (var k in dead) coveredAt.Remove(k);
            }
            return true;
        }

        private static bool Covered(PlayerController pc)
        {
            try
            {
                if (NotifyGame.PromptShowing(NotifyGame.BasicPrompt(pc))) return true;
            }
            catch { }
            if (KeyboardPromptShowing(pc)) return true;
            var pause = UnitySingleton<UIPauseMenuCanvas>.GetRawInstance();
            if (pause && pause.IsShowing()) return true;
            var options = UnitySingleton<UIOptionsCanvas>.GetRawInstance();
            if (options && options.IsShowing()) return true;
            try { if (SettingsFeature.WindowShowing) return true; } catch { }
            try { if (ModNotify.IsTyping) return true; } catch { }   // ModNotify's input line, or the console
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