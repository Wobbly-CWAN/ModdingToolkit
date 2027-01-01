// ToolkitSelfTest "icongrid": icon grids, icon tabs, the Wide window and the focus line (0.7.0). One page of 12 headers and
// grids with 743 cells under 12 picture tabs: the time to open it (limit 150 ms) and the median step while the cursor
// moves through it (limit 10 ms on Steam, 25 on Game Pass; the slowest is printed), both over the game's own frame time
// (IgMeasure), then the cursor between groups, the tab row's slide, a page with FitLines and split screen.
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
        private const int IgGroups = 12, IgCells = 743, IgPerGroup = 62;   // eleven groups of 62 and a last one of 61

        private int _igAsked;
        private string _igFocus, _igOptions;
        private List<List<MenuListItem>> _igItems;

        private void IgPage(MenuPage p, int columns, int fit)
        {
            var o = new MenuIconGridOptions
            {
                Columns = columns,
                FitLines = fit,
                Icon = it => { _igAsked++; return _iconPng; },
                OnFocus = it => _igFocus = it.Label,
                OnOptions = it => _igOptions = it.Label,
            };
            for (int g = 0; g < IgGroups; g++)
            {
                p.AddHeader("ST Group " + g);
                p.AddIconGrid(_igItems[g], null, o);
            }
        }

        private List<ModIconTab> IgTabs(int fit)
        {
            var tabs = new List<ModIconTab>();
            for (int t = 0; t < 12; t++)
            {
                int k = t;
                Action<MenuPage> build = k == 0 ? (Action<MenuPage>)(p => IgPage(p, 0, fit))
                    : p => p.AddIconGrid(new List<MenuListItem> { new MenuListItem("ST Tab item " + k) }, null);
                tabs.Add(new ModIconTab("t" + k, "ST Tab " + k, _iconPng, build));
            }
            return tabs;
        }

        private ModWindow IgOpen(ModPlayer p) => IgOpen(p, 0);

        private ModWindow IgOpen(ModPlayer p, int fit) =>
            ModUI.OpenWindow(this, p, "ST Icon grid", (IList<ModWindowTab>)null, null,
                new ModWindowOptions { IconTabs = IgTabs(fit), Size = ModWindowSize.Wide, FocusLine = true });

        private static string IgFocused(ModPlayer p) => KitProbe.Rows(p).FirstOrDefault(r => r.Focused)?.Label;

        /// <summary>The numbers (1-based) of the icon tabs showing.</summary>
        private static List<int> IgShownTabs(ModPlayer p)
        {
            var root = WindowRoot047b(p);
            var shown = new List<int>();
            if (!root) return shown;
            foreach (var b in root.GetComponentsInChildren<Button>(false))
            {
                var words = b.name.Split(' ');
                if (words.Length > 1 && words[0] == "Tab" && int.TryParse(words[1], out int n)) shown.Add(n);
            }
            shown.Sort();
            return shown;
        }

        private IEnumerator IgKey(KeyCode key)
        {
            KitProbe.FeedKeys("", key);
            yield return Frames(2);
        }

        /// <summary>The cursor on an item, one arrow key, and where it must land.</summary>
        private IEnumerator IgStep(ModPlayer p, string from, KeyCode key, string to)
        {
            KitProbe.Focus(p, from);
            yield return Frames(3);
            yield return IgKey(key);
            Check($"icongrid: {key} from {from} goes to {to}", IgFocused(p) == to, $"on '{IgFocused(p)}'");
        }

        /// <summary>The focus line's name and help as shown, or "none".</summary>
        private static string IgFocusLine(ModPlayer p)
        {
            var root = WindowRoot047b(p);
            if (root)
                foreach (var t in root.GetComponentsInChildren<RectTransform>(false))
                    if (t.name.StartsWith("Kit focus line")) return string.Join("|", t.GetComponentsInChildren<TMPro.TMP_Text>(false)
                        .Select(x => System.Text.RegularExpressions.Regex.Replace(x.text, "<[^>]*>", "")));
            return "none";
        }

        /// <summary>The window's grid as laid out: a cell's size and the rows' view height, in the window's units; zeros without one.</summary>
        private static Vector2 IgCellAndView(ModPlayer p)
        {
            var root = WindowRoot047b(p);
            if (root)
                foreach (var t in root.GetComponentsInChildren<RectTransform>(false))
                {
                    if (!t.name.StartsWith("Kit grid cell:")) continue;
                    var scroll = t.GetComponentInParent<ScrollRect>();
                    if (scroll && scroll.viewport) return new Vector2(t.rect.width, scroll.viewport.rect.height);
                }
            return Vector2.zero;
        }

        private const int IgSteps = IgGroups * 13 - 1;   // down the first column: 13 lines a group

        /// <summary>
        /// The two limits, with the frame rate cap off (waiting for the screen would hide or double a frame's time): the page
        /// opened three times and walked down one line a frame each time. A step counts by its fastest pass, so a hitch of the game's
        /// own (which won't hit the same step twice) isn't the grid's. Every window is new, so each makes all its cells.
        /// </summary>
        private IEnumerator IgMeasure(ModPlayer p)
        {
            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate;
            var opens = new double[3];
            var openUsual = new double[3];
            var over = new List<double>[3];
            try
            {
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                var sw = new Stopwatch();
                for (int round = 0; round < 3; round++)
                {
                    yield return Frames(10);
                    var still = new List<double>();
                    for (int i = 0; i < 60; i++) { sw.Restart(); yield return null; still.Add(sw.Elapsed.TotalMilliseconds); }
                    double usual = IgMedian(still);
                    sw.Restart();
                    var w = IgOpen(p);
                    double call = sw.Elapsed.TotalMilliseconds;
                    sw.Restart(); yield return null; double first = sw.Elapsed.TotalMilliseconds;
                    opens[round] = call + Math.Max(0, first - usual);
                    openUsual[round] = usual;
                    Info($"icongrid: open {round + 1}: {opens[round]:0} ms (call {call:0.0}, first frame {first:0.0}, a usual frame {usual:0.0})");
                    yield return Frames(5);
                    KitProbe.Focus(p, "g0 i0");
                    yield return Frames(5);
                    still.Clear();
                    for (int i = 0; i < 60; i++) { sw.Restart(); yield return null; still.Add(sw.Elapsed.TotalMilliseconds); }
                    usual = IgMedian(still);
                    var move = new List<double>();
                    for (int k = 0; k < IgSteps; k++) { KitProbe.FeedKeys("", KeyCode.DownArrow); sw.Restart(); yield return null; move.Add(sw.Elapsed.TotalMilliseconds); }
                    over[round] = move.Select(x => x - usual).ToList();
                    Info($"icongrid: walk {round + 1}: {Stats047b(move)} ms a frame; with the window still {usual:0.0} (max {still.Max():0.0})");
                    w.Close();
                    yield return Frames(3);
                }
            }
            finally { QualitySettings.vSyncCount = vsync; Application.targetFrameRate = cap; }
            var step = Enumerable.Range(0, IgSteps).Select(k => Math.Min(over[0][k], Math.Min(over[1][k], over[2][k]))).ToList();
            double worst = step.Max(), median = IgMedian(step), limit = StGame.GamePass ? 25.0 : 10.0;
            Info($"icongrid: slowest step {worst:0.0} ms over a still frame, at step {step.IndexOf(worst) + 1} of {IgSteps}; median {median:0.0} ms");
            // This window has 12 grids and 743 items, far more than a mod's page; Game Pass (IL2CPP) takes about 160 ms for it.
            double openLimit = StGame.GamePass ? 220.0 : 150.0;
            // On a slow PC the limit says nothing about the grid: over it is a fail only when a usual frame was quick.
            // A slow stretch of the PC only adds time: the faster of the second and third opening counts.
            int best = opens[2] < opens[1] ? 2 : 1;
            string all = $"first {opens[0]:0} ms, second {opens[1]:0} ms, third {opens[2]:0} ms";
            if (opens[best] >= openLimit && openUsual[best] >= 20.0)
                Info($"icongrid: NOT MEASURABLE: a usual frame took {openUsual[best]:0.0} ms ({all})");
            else
                Check($"icongrid: it opens in under {openLimit:0} ms (the faster of the second and third time; the first also loads the kit's code)", opens[best] < openLimit, all);
            Check($"icongrid: the median step down costs at most {limit:0} ms over a still frame", median <= limit, $"median {median:0.0} ms, slowest {worst:0.0} ms");
        }

        private static double IgMedian(List<double> ms) => ms.OrderBy(x => x).ElementAt(ms.Count / 2);

        private IEnumerator IconGridChecks()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("icongrid: a local player", false); yield break; }
            _igItems = new List<List<MenuListItem>>();
            for (int g = 0, left = IgCells; g < IgGroups; g++, left -= IgPerGroup)
                _igItems.Add(Enumerable.Range(0, Math.Min(IgPerGroup, left))
                    .Select(i => new MenuListItem($"g{g} i{i}") { Help = $"ST help {g} {i}", Tag = g }).ToList());
            Check("icongrid: 743 cells in 12 groups", _igItems.Sum(x => x.Count) == IgCells, _igItems.Sum(x => x.Count).ToString());

            yield return IgMeasure(p1);

            _igAsked = 0; _igFocus = _igOptions = null;
            var w = IgOpen(p1);
            yield return Frames(3);
            var bodies = Enumerable.Range(0, IgGroups).Select(i => KitProbe.List(p1, i)).ToList();
            int drawn = bodies.Sum(b => b?.Drawn ?? 0);
            Info($"icongrid: {drawn} of {IgCells} cells drawn, icons asked {_igAsked} times");
            Check("icongrid: the window opened with 12 grids of 743 items", w.Active && bodies.All(b => b != null && b.Grid) && bodies.Sum(b => b.Items) == IgCells);
            Check("icongrid: a Wide window has five columns", bodies.All(b => b != null && b.Columns == 5), string.Join(" ", bodies.Select(b => b?.Columns.ToString() ?? "-")));
            Check("icongrid: only cells in or near the view are drawn, and only those are asked for icons", drawn > 0 && drawn < 150 && _igAsked < 300, $"{drawn} drawn, {_igAsked} asked");
            yield return Shot("icongrid-open");

            // The pointer is made up, so that where the real mouse rests says nothing. The last input wins: the line names the
            // cell the pointer moved to, then the cursor's once that moves and the pointer rests.
            KitProbe.Focus(p1, "g0 i1");
            yield return Frames(3);
            bool fed = KitProbe.FeedPointer(p1, "g0 i2", 1);
            yield return Frames(3);
            var line = IgFocusLine(p1);
            Check("icongrid: the focus line names the cell the pointer moved to", fed && line == "g0 i2: ST help 0 2", line);
            KitProbe.Focus(p1, "g0 i0");
            yield return Frames(3);
            Check("icongrid: OnFocus names the cursor's item", _igFocus == "g0 i0", _igFocus);
            line = IgFocusLine(p1);
            Check("icongrid: the focus line shows its name and help", line == "g0 i0: ST help 0 0", line);
            yield return IgKey(KeyCode.RightArrow);
            line = IgFocusLine(p1);
            Check("icongrid: with the pointer resting on a cell, a key names the cursor's cell", IgFocused(p1) == "g0 i1" && line == "g0 i1: ST help 0 1", $"on '{IgFocused(p1)}', line {line}");
            KitProbe.FeedPointer(p1, "g0 i2", 2);
            yield return Frames(3);
            line = IgFocusLine(p1);
            Check("icongrid: and the pointer moving names the pointed cell again", IgFocused(p1) == "g0 i1" && line == "g0 i2: ST help 0 2", $"on '{IgFocused(p1)}', line {line}");
            KitProbe.FeedPointer(p1, null, -1);

            // Between the groups: the same column, on the next grid's first line or the one before's last.
            yield return IgStep(p1, "g0 i57", KeyCode.DownArrow, "g0 i61");
            yield return IgStep(p1, "g0 i61", KeyCode.DownArrow, "g1 i1");
            yield return IgStep(p1, "g1 i1", KeyCode.UpArrow, "g0 i61");
            yield return IgStep(p1, "g1 i3", KeyCode.UpArrow, "g0 i61");
            yield return IgStep(p1, "g1 i0", KeyCode.UpArrow, "g0 i60");
            yield return IgStep(p1, "g0 i60", KeyCode.DownArrow, "g1 i0");

            // X, F and RedrawCells: the cursor stays.
            yield return IgKey(KeyCode.F);
            Check("icongrid: F calls OnOptions for the cursor's item", _igOptions == "g1 i0", _igOptions);
            _igOptions = null;
            KitProbe.FeedPad(p1, "X");
            yield return Frames(2);
            Check("icongrid: X on the pad calls OnOptions", _igOptions == "g1 i0", _igOptions);
            int asked = _igAsked;
            w.RedrawCells(1);
            int tagged = _igAsked - asked;
            w.RedrawCells();
            int all = _igAsked - asked - tagged;
            yield return Frames(2);
            Check("icongrid: RedrawCells asks the drawn cells again, a tag only its own, and the cursor stays",
                tagged > 0 && all > tagged && IgFocused(p1) == "g1 i0", $"tag {tagged}, all {all}, on '{IgFocused(p1)}'");
            KitProbe.Focus(p1, "g5 i33");
            yield return Frames(3);
            w.Refresh();
            yield return Frames(5);
            Check("icongrid: a Refresh keeps the cursor on its cell", IgFocused(p1) == "g5 i33", IgFocused(p1));

            // Down the first column through every group (13 lines each), one line a frame.
            KitProbe.Focus(p1, "g0 i0");
            yield return Frames(3);
            for (int k = 0; k < IgSteps; k++) { KitProbe.FeedKeys("", KeyCode.DownArrow); yield return null; }
            yield return Frames(2);
            Check("icongrid: moving down the first column ends on the last group's last line", IgFocused(p1) == $"g{IgGroups - 1} i60", IgFocused(p1));
            yield return Shot("icongrid-bottom");

            // The tab row: it slides to the chosen tab, goes round at the ends and remembers ids.
            w.TabId = "t11";
            yield return Frames(3);
            var tabs = IgShownTabs(p1);
            Info($"icongrid: {tabs.Count} of 12 tabs show");
            Check("icongrid: TabId jumps to the last tab, in view", w.TabId == "t11" && w.Tab == 11 && tabs.Contains(12) && (tabs.Count == 12 || !tabs.Contains(1)), string.Join(" ", tabs));
            w.TabId = "st-no-such-tab";
            yield return Frames(2);
            Check("icongrid: an id no tab has does nothing", w.TabId == "t11", w.TabId);
            yield return IgKey(KeyCode.E);
            tabs = IgShownTabs(p1);
            Check("icongrid: E on the last tab goes round to the first, in view", w.TabId == "t0" && tabs.Contains(1), $"{w.TabId}: {string.Join(" ", tabs)}");
            yield return IgKey(KeyCode.Q);
            Check("icongrid: and Q goes back round", w.TabId == "t11", w.TabId);
            w.Close();
            yield return Frames(3);

            // FitLines: at least three whole lines, filling the view.
            var fitted = IgOpen(p1, 3);
            yield return Frames(10);
            var size = IgCellAndView(p1);
            int lines = size.x > 0f ? Mathf.RoundToInt((size.y - 6f) / (size.x + 10f)) : 0;
            float off = size.y - (lines * (size.x + 10f) - 10f + 16f);
            // The cell is a whole number, so up to a unit a line is left over.
            Check("icongrid: with FitLines 3 at least three whole lines fill the view", lines >= 3 && Mathf.Abs(off) <= Mathf.Max(2f, lines),
                $"cells of {size.x:0}, view {size.y:0.0}, {lines} lines, {off:0.0} over, {KitProbe.List(p1)?.Columns} columns");
            yield return Shot("icongrid-fit");
            fitted.Close();
            yield return Frames(3);

            // Split screen: Small's width, three columns.
            bool joined = true;
            while (LocalPcs().Count < 4 && joined)
            {
                var r = new Outcome();
                yield return JoinLocalPlayer(r);
                joined = r.Ok;
            }
            if (!joined) { Check($"icongrid split: local players join ({LocalPcs().Count} of 4)", false); yield return DropJoinedPlayers(); yield break; }
            var players = Net.LocalPlayers.ToList();
            var wins = players.Select(x => IgOpen(x)).ToList();
            yield return Frames(5);
            // A quarter of a screen narrower than 16:9 has room for two cells of the height's size only.
            int leastCols = Screen.width * 9 >= Screen.height * 16 ? 3 : 2;
            Check($"icongrid split: each of 4 players has the window, at {(leastCols == 3 ? "three" : "two or three")} columns ({Screen.width}x{Screen.height})",
                wins.All(x => x.Active) && players.All(p => { var b = KitProbe.List(p); return b != null && b.Columns >= leastCols && b.Columns <= 3; }),
                string.Join(" | ", players.Select(p => KitProbe.List(p)?.ToString() ?? "none")));
            Check("icongrid split: the chosen tab shows and the hints line fits", players.All(p => IgShownTabs(p).Contains(1) && KitProbe.HintsFit(p)),
                string.Join(" | ", players.Select(p => string.Join(" ", IgShownTabs(p)))));
            yield return Shot("icongrid-split-4");
            foreach (var x in wins) x.Close();
            yield return Frames(3);
            yield return DropJoinedPlayers();
        }
    }
}
