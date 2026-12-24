// The "Plane flight" setting, its settings row and the one-time notice when two mods want to fly planes.
using System;
using System.Collections;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    internal static class PlaneFlightPick
    {
        private static ConfigEntry<string> pick, shown;
        private static string pending;   // the set of GUIDs still to be told about
        private static bool waiting, unloading;

        internal static string Setting => pick?.Value ?? "";

        internal static void Bind(ModdingToolkitPlugin plugin)
        {
            pick = plugin.Config.Bind("Pipelines", "PlaneFlight", "",
                "Who flies planes when mods want to: empty = the mod that loads first, 'game' = the normal game, or a mod's GUID.");
            shown = plugin.Config.Bind("Pipelines", "PlaneFlightNotice", "", "The mods the player was told about. Set by the toolkit.");
            pick.SettingChanged += (_, __) =>
            {
                try { PipelineEngine.Rebuild(); }
                catch (Exception e) { PipelineEngine.LogOnce("pipeline-pick", "the plane flight pick failed: " + e); }
            };
            ModWorld.Unloading += _ => unloading = true;
        }

        private static PipelineReg[] Candidates() =>
            PipelineEngine.PlaneOwners.GroupBy(r => r.Guid).Select(g => g.First()).OrderBy(r => Index(r.Guid)).ToArray();

        private static int Index(string guid)
        {
            int i = 0;
            foreach (var g in PluginTable.Guids)
            {
                if (string.Equals(g, guid, StringComparison.OrdinalIgnoreCase)) return i;
                i++;
            }
            return int.MaxValue;
        }

        internal static void AddRow(SettingsPage page)
        {
            var owners = Candidates();
            if (owners.Length == 0) return;
            var values = new[] { "", "game" }.Concat(owners.Select(r => r.Guid)).ToList();
            var first = owners[0];
            page.Choice("Plane flight", pick, values, v =>
                string.IsNullOrEmpty(v) ? "First loaded (" + Callbacks.Name(first.Mod) + ")"
                : v == "game" ? "The normal game"
                : owners.Where(r => r.Guid == v).Select(r => Callbacks.Name(r.Mod)).FirstOrDefault() ?? v);
        }

        /// <summary>After a rebuild: whether there is something to tell.</summary>
        internal static void Changed()
        {
            pending = null;
            if (pick == null || Setting != "") return;
            var owners = Candidates();
            if (owners.Length < 2) return;
            var set = string.Join(",", owners.Select(r => r.Guid).OrderBy(g => g, StringComparer.Ordinal));
            if (set != shown.Value) pending = set;
        }

        internal static void WorldLoaded()
        {
            unloading = false;
            if (pending == null || waiting) return;
            waiting = true;
            PipelineEngine.Plugin.StartCoroutine(Notice());
        }

        // Waits for the local player and the end of the loading screen.
        private static IEnumerator Notice()
        {
            float loaded = Time.unscaledTime;
            while (!unloading && Time.unscaledTime - loaded < 60f && (Net.LocalPlayers.Count == 0 || Time.unscaledTime - loaded < 5f))
                yield return null;
            waiting = false;
            if (unloading || Net.LocalPlayers.Count == 0 || pending == null) yield break;
            try
            {
                var owners = Candidates();
                if (owners.Length < 2) yield break;
                string a = Callbacks.Name(owners[0].Mod), b = Callbacks.Name(owners[1].Mod);
                var text = $"{a} and {b} both fly planes. {a} flies them (it loads first). Change it in Mods > Modding Toolkit > Plane flight.";
                var result = ModNotify.Show(PipelineEngine.Plugin, Net.LocalPlayers[0], ModNotifyPlace.Feed, text, new ModNotifyOptions { Seconds = 15 });
                ModdingToolkitPlugin.LogSource?.LogInfo("[pipeline] " + text);
                if (result != ModSendResult.Failed)
                {
                    shown.Value = pending;
                    pending = null;
                }
            }
            catch (Exception e) { PipelineEngine.LogOnce("pipeline-notice", "the plane flight notice failed: " + e); }
        }
    }
}
