using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    internal enum DebugPage { Main, Pipelines }

    /// <summary>The debug screen (F3). The drawing and hotkeys live in <see cref="DebugBehaviour"/>; this holds the switch and the mod sections.</summary>
    internal static class DebugFeature
    {
        internal sealed class Section
        {
            internal PluginBase Mod;
            internal string Title;
            internal Func<IEnumerable<string>> Lines;
            internal Func<ModPlayer, IEnumerable<string>> PlayerLines;
            internal bool ErrorLogged;
        }

        private static readonly List<Section> Sections = new List<Section>();
        internal static ConfigEntry<KeyboardShortcut> Toggle;
        internal static bool Visible { get; set; }
        internal static DebugPage Page { get; set; }
        internal static bool PipelinesVisible => Visible && Page == DebugPage.Pipelines;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Toggle = plugin.Config.Bind("Debug screen", "Toggle", new KeyboardShortcut(KeyCode.F3),
                "Shows or hides the debug screen. Hold it and press C to copy player 1's position as a \"tp x y z\" line.");
            DebugInfo.RequireGameTypes();   // throws on a game without the types the screen reads: the feature stays off
            plugin.gameObject.AddComponent<DebugBehaviour>();
        }

        internal static void AddPlayerSection(PluginBase mod, string title, Func<ModPlayer, IEnumerable<string>> lines)
        {
            if (lines == null) return;
            lock (Sections) Sections.Add(new Section { Mod = mod, Title = title ?? "", PlayerLines = lines });
        }

        internal static void AddSection(PluginBase mod, string title, Func<IEnumerable<string>> lines)
        {
            if (lines == null) return;
            lock (Sections) Sections.Add(new Section { Mod = mod, Title = title ?? "", Lines = lines });
        }

        internal static List<Section> SnapshotSections() { lock (Sections) return new List<Section>(Sections); }

        private static bool patchStatusShown;

        /// <summary>Adds the "switched off" section the first time a patch group fails; nothing is shown while every group is on.</summary>
        internal static void ShowPatchStatus()
        {
            lock (Sections)
            {
                if (patchStatusShown) return;
                patchStatusShown = true;
                Sections.Insert(0, new Section { Mod = null, Title = "Switched off on this game version", Lines = () => ModPatches.Failed().Select(g => Callbacks.Name(g.Mod) + ": " + g.FullName + " (" + g.Error + ")") });
            }
        }

        /// <summary>Runs a mod section guarded. A failing section logs once, then shows an error line until it works again.</summary>
        internal static List<string> Run(Section s, ModPlayer player)
        {
            var res = new List<string>();
            string error = null;
            Callbacks.Guard(s.Mod, "debug section '" + s.Title + "'", () =>
            {
                try
                {
                    var lines = player == null ? s.Lines() : s.PlayerLines(player);
                    if (lines != null) foreach (var line in lines) res.Add(line ?? "");
                    s.ErrorLogged = false;
                }
                catch (Exception e)
                {
                    error = e.GetType().Name + ": " + e.Message;
                    if (!s.ErrorLogged) { s.ErrorLogged = true; throw; }   // Guard logs the first failure only
                }
            });
            if (error != null) res.Add("(error: " + error + ")");
            return res;
        }
    }
}
