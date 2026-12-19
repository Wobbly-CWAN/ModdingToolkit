// ToolkitSelfTest: checks for ModdingToolkit 0.4.7 phase B, the list work (knowledge/ui-kit.md, "List items and options
// (0.4.7)" and KitList.cs): the row-count spike (lists of 200, 1,000 and 3,000 items in a window: build time, frame time
// while moving the cursor and while scrolling, managed memory). Rows are read and driven through KitProbe.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        /// <summary>Spike items: two columns, a value on every third, an icon on every fifth, a checkbox on every seventh.</summary>
        private List<MenuListItem> SpikeItems047b(int n, string prefix = "ST Item ")
        {
            var list = new List<MenuListItem>(n);
            for (int i = 0; i < n; i++)
            {
                var it = new MenuListItem(prefix + i.ToString("0000")) { Key = prefix + "#" + i };
                it.Columns.Add(i % 2 == 0 ? "Steam" : "Epic");
                it.Columns.Add((10 + i % 90) + " ms");
                if (i % 3 == 0) it.Value = "$" + (i * 7 % 1000);
                if (i % 5 == 0) it.Icon = _iconPng;
                if (i % 7 == 0) it.Checked = i % 14 == 0;
                list.Add(it);
            }
            return list;
        }

        private static string Stats047b(List<double> ms)
        {
            if (ms.Count == 0) return "n/a";
            var s = ms.OrderBy(x => x).ToList();
            double avg = s.Average(), p95 = s[Math.Min(s.Count - 1, (int)(s.Count * 0.95))], max = s[s.Count - 1];
            return $"avg {avg:0.0} p95 {p95:0.0} max {max:0.0}";
        }

        /// <summary>The kit window's root object (for counting what it made), from a drawn row.</summary>
        private static Transform WindowRoot047b(ModPlayer p)
        {
            var row = KitProbe.Rows(p).FirstOrDefault(r => r.Object);
            var t = row?.Object ? row.Object.transform : null;
            while (t && !t.name.StartsWith("Kit window:")) t = t.parent;
            return t;
        }

        private IEnumerator ListSpike047b()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("list spike: a local player", false); yield break; }
            var table = new List<string>();
            // The game's own frame time with no window, as the yardstick.
            var baseMs = new List<double>();
            var sw = new Stopwatch();
            for (int i = 0; i < 90; i++) { sw.Restart(); yield return null; baseMs.Add(sw.Elapsed.TotalMilliseconds); }
            table.Add("baseline frame (no window): " + Stats047b(baseMs));

            foreach (int n in new[] { 200, 1000, 3000 })
            {
                var items = SpikeItems047b(n);
                var opt = new MenuListOptions { Search = false };
                opt.Columns.Add("Platform"); opt.Columns.Add("Ping");
                GC.Collect();
                yield return Frames(3);
                long gc0 = GC.GetTotalMemory(true), mono0 = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                int builds = 0;
                sw.Restart();
                var w = ModUI.OpenWindow(this, p1, "ST Spike " + n, p => { builds++; p.AddList(items, it => { }, opt); });
                double openMs = sw.Elapsed.TotalMilliseconds;
                sw.Restart(); yield return null; double firstFrame = sw.Elapsed.TotalMilliseconds;
                yield return Frames(3);
                long gc1 = GC.GetTotalMemory(false), mono1 = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                long gc1c = GC.GetTotalMemory(true);
                var root = WindowRoot047b(p1);
                int objects = root ? root.GetComponentsInChildren<Transform>(true).Length : -1;
                var rows = KitProbe.Rows(p1);
                int itemRows = rows.Count(r => r.Kind == "item");
                Check($"list spike {n}: the window opened with the list", w.Active && itemRows > 0, $"{itemRows} item rows drawn");

                // A rebuild (the mod's Refresh, or RefreshSeconds): one frame.
                var refresh = new List<double>();
                for (int k = 0; k < 5; k++) { w.Refresh(); sw.Restart(); yield return null; refresh.Add(sw.Elapsed.TotalMilliseconds); }

                // The cursor moving down continuously (the arrow key's own path, one row a frame).
                KitProbe.Focus(p1, items[0].Label);
                yield return Frames(2);
                var move = new List<double>();
                for (int k = 0; k < 150; k++) { KitProbe.FeedKeys("", KeyCode.DownArrow); sw.Restart(); yield return null; move.Add(sw.Elapsed.TotalMilliseconds); }
                string focused = KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label;
                Check($"list spike {n}: the cursor moved down 150 items, one a frame", focused == items[Math.Min(150, n - 1)].Label, $"on '{focused}'");

                // Scrolling from the top to the bottom over 150 frames (the wheel or a drag move the content the same way).
                var row0 = KitProbe.Rows(p1).FirstOrDefault(r => r.Kind == "item" && r.Object);
                var sr = row0?.Object ? row0.Object.GetComponentInParent<ScrollRect>() : null;
                var scroll = new List<double>();
                if (sr)
                {
                    for (int k = 0; k <= 150; k++) { sr.verticalNormalizedPosition = 1f - k / 150f; sw.Restart(); yield return null; scroll.Add(sw.Elapsed.TotalMilliseconds); }
                }
                yield return Frames(2);
                rows = KitProbe.Rows(p1);
                bool lastShown = rows.Any(r => r.Label == items[n - 1].Label);
                Check($"list spike {n}: scrolled to the bottom, the last item is drawn", lastShown);
                yield return Shot($"047b-spike-{n}");
                w.Close();
                yield return Frames(3);
                GC.Collect();
                yield return Frames(2);
                table.Add($"{n} items: open {openMs:0.0} ms, first frame {firstFrame:0.0} ms, refresh frame {Stats047b(refresh)}; moving {Stats047b(move)}; scrolling {Stats047b(scroll)}; "
                    + $"managed +{(gc1 - gc0) / 1024} KB (+{(gc1c - gc0) / 1024} KB after a collect), mono used +{(mono1 - mono0) / 1024} KB; {objects} objects, {itemRows} item rows drawn, {builds} builds");
            }
            Info("list spike table (ms per frame; the game's frame included):");
            foreach (var line in table) Info("  " + line);
        }
    }
}
