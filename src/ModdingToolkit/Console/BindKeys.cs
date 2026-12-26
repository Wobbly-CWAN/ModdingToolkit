using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using Rewired;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>What else reads a key <c>bind</c> is given: the game's actions and mods' key settings. Only to say so.</summary>
    internal static class BindKeys
    {
        private const int Max = 3;   // of each source
        private static bool gameWarned, modsWarned;

        internal static List<string> Uses(KeyCode code, bool ctrl, bool shift, bool alt)
        {
            var uses = new List<string>();
            try { uses.AddRange(Game(code)); }
            catch (Exception e)
            {
                if (!gameWarned) { gameWarned = true; BindsFeature.Warn("the game's keys couldn't be read: " + e.GetType().Name + ": " + e.Message); }
            }
            try { uses.AddRange(Mods(code, ctrl, shift, alt)); }
            catch (Exception e)
            {
                if (!modsWarned) { modsWarned = true; BindsFeature.Warn("the mods' keys couldn't be read: " + e.GetType().Name + ": " + e.Message); }
            }
            return uses;
        }

        // The game ignores the modifiers, so they aren't compared.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<string> Game(KeyCode code)
        {
            var uses = new List<string>();
            if (!ReInput.isReady) return uses;
            var keyboards = new List<Rewired.Player>();
            foreach (var rp in GameList.Items(ReInput.players.Players)) if (rp != null && rp.controllers.hasKeyboard) keyboards.Add(rp);
            var maps = new List<ActionElementMap>();
            foreach (var action in GameList.Items(ReInput.mapping.Actions))
            {
                foreach (var rp in keyboards)
                {
                    BindMaps.Keyboard(rp, action.id, maps);
                    if (!maps.Any(m => m != null && m.keyCode == code)) continue;
                    uses.Add("the game (" + (string.IsNullOrEmpty(action.descriptiveName) ? action.name : action.descriptiveName) + ")");
                    break;
                }
                if (uses.Count >= Max) break;
            }
            return uses;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<string> Mods(KeyCode code, bool ctrl, bool shift, bool alt)
        {
            var uses = new List<string>();
            foreach (var info in PluginTable.All)
            {
                if (info == null || info.Instance == null || info.Metadata == null) continue;
                var mod = PluginTable.Instance(info);
                if (mod == null || mod.Config == null) continue;
                foreach (var e in ((IDictionary<ConfigDefinition, ConfigEntryBase>)mod.Config).Values)
                {
                    if (e == null || !(e.BoxedValue is KeyboardShortcut shortcut) || !Same(shortcut, code, ctrl, shift, alt)) continue;
                    uses.Add(info.Metadata.Name + " (" + e.Definition.Section + "." + e.Definition.Key + ")");
                    if (uses.Count >= Max) return uses;
                }
            }
            return uses;
        }

        // The same main key with the same modifiers, and no other key held with it.
        private static bool Same(KeyboardShortcut shortcut, KeyCode code, bool ctrl, bool shift, bool alt)
        {
            if (shortcut.MainKey != code) return false;
            bool c = false, s = false, a = false;
            foreach (var m in shortcut.Modifiers)
            {
                if (m == KeyCode.LeftControl || m == KeyCode.RightControl) c = true;
                else if (m == KeyCode.LeftShift || m == KeyCode.RightShift) s = true;
                else if (m == KeyCode.LeftAlt || m == KeyCode.RightAlt) a = true;
                else return false;
            }
            return c == ctrl && s == shift && a == alt;
        }
    }
}
