// ToolkitSelfTest: checks for ModdingToolkit 0.4.7 phase B, the list work (knowledge/ui-kit.md, "List items and options
// (0.4.7)" and KitList.cs): long lists that recycle their rows (the cursor kept by key across moves, scrolling and
// refreshes), the built-in search (live, no rebuild), MenuPage.AddSearch, the Choice picker, AddGrid's cells and two-way
// navigation, a list on the Tab menu, screenshots in a single view and 4-way split, and the row-count spike (200, 1,000
// and 3,000 items: build time, frame time while moving the cursor and while scrolling, managed memory). Rows are read
// and driven through KitProbe, keys through FeedKeys and the pad's Y and B through FeedPad.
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

        private List<MenuListItem> _lItems;
        private MenuListItem _lPicked, _gPicked, _tPicked;
        private int _lBuilds, _msBuilds, _lChoice = 2, _lSmall;
        private string _lFind = "";
        private const string TabListEntry = "ST Lists";

        private void Awake047b()
        {
            var tabItems = SpikeItems047b(300, "ST Tab ");
            Reg("ModMenu.Add (a long list)", () => ModMenu.Add(this, TabListEntry, p =>
            {
                p.Info("ST a long list on the Tab menu");
                p.AddList(tabItems, it => _tPicked = it);
            }));
        }

        private KitProbeRow Focused047b(ModPlayer p) => KitProbe.Rows(p).FirstOrDefault(r => r.Focused);

        private static string Brief047b(ModPlayer p) => string.Join(" | ", KitProbe.Rows(p).Take(14).Select(r => r.ToString()));

        /// <summary>What the built-in search shows for <paramref name="q"/>: every word somewhere in the label, a column or the value.</summary>
        private static int Expect047b(List<MenuListItem> items, string q)
        {
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return items.Count(it => words.All(w => new[] { it.Label, it.Value }.Concat(it.Columns).Any(x => x != null && x.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)));
        }

        private static Rect? ParseRect047b(string s)
        {
            var p = s?.Split(' ');
            if (p == null || p.Length != 4) return null;
            var f = p.Select(x => float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : float.NaN).ToArray();
            if (f.Any(float.IsNaN)) return null;
            return new Rect(f[0], f[1], f[2], f[3]);
        }

        /// <summary>The window's search field lies inside its frame on screen, at a sensible width (not inverted, not stranded).</summary>
        private bool SearchInFrame047b(ModPlayer p, out string detail)
        {
            string fs = KitProbe.Frame(p), ss = KitProbe.RowRect(p, "Search");
            detail = $"frame {fs}, search {ss}";
            var f = ParseRect047b(fs); var r = ParseRect047b(ss);
            if (f == null || r == null) return false;
            var F = f.Value; var R = r.Value;
            return R.width > F.width * 0.4f && R.height > 4f && R.xMin >= F.xMin - 2f && R.xMax <= F.xMax + 2f && R.yMin >= F.yMin - 2f && R.yMax <= F.yMax + 2f;
        }

        private IEnumerator Keys047b(int times, KeyCode key)
        {
            for (int i = 0; i < times; i++) { KitProbe.FeedKeys("", key); yield return null; }
            yield return Frames(2);
        }

        private IEnumerator Type047b(string text, params KeyCode[] then)
        {
            KitProbe.FeedKeys(text);
            yield return null;
            if (then.Length > 0) { KitProbe.FeedKeys("", then); yield return null; }
            yield return Frames(2);
        }

        private void BuildLongList047b(MenuPage p)
        {
            _lBuilds++;
            p.Info("ST a long list: " + _lItems.Count + " players");
            var opt = new MenuListOptions();
            opt.Columns.Add("Platform"); opt.Columns.Add("Ping");
            p.AddList(_lItems, it => { _lPicked = it; }, opt);
        }

        private void BuildSmallLists047b(MenuPage p)
        {
            p.AddHeader("ST Forty");
            p.AddList(SpikeItems047b(40, "ST Forty "), it => _lSmall++);
            p.AddHeader("ST Twenty");
            p.AddList(SpikeItems047b(20, "ST Twenty "), null);
            p.AddList(SpikeItems047b(150, "ST NoSearch "), null, new MenuListOptions { Search = false });
        }

        private void BuildModSearch047b(MenuPage p)
        {
            _msBuilds++;
            p.AddSearch(() => _lFind, q => _lFind = q, "ST Find");
            p.AddList(SpikeItems047b(80, "ST Log ").Where(it => it.Label.Contains(_lFind)).ToList(), null, new MenuListOptions { Search = false, Empty = "ST nothing found" });
        }

        private void BuildChoice047b(MenuPage p)
        {
            p.AddChoice("ST Big choice", Enumerable.Range(1, 12).Select(i => "Option " + i).ToList(), () => _lChoice, i => _lChoice = i);
            p.AddChoice("ST Small choice", new[] { "A", "B", "C" }, () => _lSmall % 3, i => _lSmall = i);
        }

        private IEnumerator ListChecks047b()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("list: a local player", false); yield break; }
            _lItems = SpikeItems047b(500, "ST Player ");
            for (int i = 7; i < _lItems.Count; i += 10)
            {
                var it = _lItems[i];
                it.SubPage = sp => sp.AddButton("ST Kick " + it.Label, () => { });
            }
            var w = ModUI.OpenWindow(this, p1, "ST Lists", new List<ModWindowTab>
            {
                new ModWindowTab("ST Long", BuildLongList047b), new ModWindowTab("ST Small", BuildSmallLists047b),
                new ModWindowTab("ST Mod search", BuildModSearch047b), new ModWindowTab("ST Choice", BuildChoice047b),
            });
            yield return Frames(4);
            var L = KitProbe.List(p1);
            Check("list: a 500-item list counts every item and draws only some (it recycles)", L != null && L.Items == 500 && L.Shown == 500 && L.Recycles && L.Drawn > 5 && L.Drawn < 60, L?.ToString());
            var rows = KitProbe.Rows(p1);
            Check("list: the rows the probe reads are the drawn ones, in item order", rows.Count(r => r.Kind == "item") == L?.Drawn && rows.First(r => r.Kind == "item").Label == "ST Player 0000", Brief047b(p1));
            var search = rows.FirstOrDefault(r => r.Kind == "search");
            var first = rows.FirstOrDefault(r => r.Kind == "item");
            var sr = first?.Object ? first.Object.GetComponentInParent<ScrollRect>() : null;
            Check("list: a list of 30 or more items gets the search field, the page's first row", search != null && rows.First(r => r.Kind != "info").Kind == "search", Brief047b(p1));
            bool above = false;
            if (search?.Object && sr && sr.viewport)
            {
                var a = new Vector3[4]; var b = new Vector3[4];
                ((RectTransform)search.Object.transform).GetWorldCorners(a);
                sr.viewport.GetWorldCorners(b);
                above = !search.Object.transform.IsChildOf(sr.content) && a[0].y >= b[1].y - 1f;
            }
            Check("list: the search field stays above the scrolling rows", above);
            Check("list: the search field lies inside the window's frame (a window with tabs)", SearchInFrame047b(p1, out var inside), inside);
            yield return Shot("047b-list-window");

            // The cursor through drawn rows: the arrow keys' own path, one item a frame.
            KitProbe.Focus(p1, "ST Player 0000"); yield return Frames(2);
            yield return Keys047b(40, KeyCode.DownArrow);
            var f = Focused047b(p1);
            Check("list: the arrow keys move the cursor item by item (40 down)", f?.Label == "ST Player 0040", f?.ToString());
            Check("list: still only some rows drawn after moving", KitProbe.List(p1)?.Drawn < 60, KitProbe.List(p1)?.ToString());
            var go = f?.Object;
            int b0 = _lBuilds;
            w.Refresh(); yield return Frames(2);
            f = Focused047b(p1);
            Check("list: a Refresh rebuilds and keeps the cursor on its item and its row", _lBuilds == b0 + 1 && f?.Label == "ST Player 0040" && f?.Object == go, $"{_lBuilds - b0} builds, on {f}");
            _lItems.InsertRange(0, new[] { new MenuListItem("ST New 1"), new MenuListItem("ST New 2"), new MenuListItem("ST New 3") });
            w.Refresh(); yield return Frames(2);
            f = Focused047b(p1);
            Check("list: items added above it: the cursor stays on its item (by key)", f?.Label == "ST Player 0040" && KitProbe.List(p1)?.Items == 503, f?.ToString());
            if (sr) sr.verticalNormalizedPosition = 0f;
            yield return Frames(3);
            rows = KitProbe.Rows(p1);
            f = rows.FirstOrDefault(r => r.Focused);
            Check("list: scrolled to the bottom: the last item is drawn, the cursor's row stays on its item", rows.Any(r => r.Label == "ST Player 0499") && f?.Label == "ST Player 0040" && KitProbe.List(p1)?.Drawn < 60,
                $"on {f}, {KitProbe.List(p1)}");
            yield return Keys047b(1, KeyCode.DownArrow);
            Check("list: the cursor moves on from there (its neighbours are drawn)", Focused047b(p1)?.Label == "ST Player 0041", Focused047b(p1)?.ToString());
            _lPicked = null;
            KitProbe.Press(p1, "ST Player 0250"); yield return Frames(1);
            Check("list: pressing an item not drawn yet (the probe scrolls to it) runs onPick with it", _lPicked?.Label == "ST Player 0250");
            KitProbe.Focus(p1, "ST New 1"); yield return Frames(1);
            yield return Keys047b(1, KeyCode.UpArrow);
            Check("list: up from the first item goes to the search field", Focused047b(p1)?.Kind == "search", Focused047b(p1)?.ToString());

            // The built-in search: live, no rebuild.
            b0 = _lBuilds;
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            Check("list: a press on the search field opens it for typing", KitProbe.FieldOpen("Search"));
            yield return Type047b("0042");
            L = KitProbe.List(p1);
            rows = KitProbe.Rows(p1);
            Check("list: typing filters as you type, with no rebuild of the page", L?.Query == "0042" && L.Shown == 1 && rows.Count(r => r.Kind == "item") == 1 && rows.Any(r => r.Label == "ST Player 0042") && _lBuilds == b0,
                $"{L}, {_lBuilds - b0} builds");
            yield return Shot("047b-list-search");
            yield return Type047b("", KeyCode.Escape);
            L = KitProbe.List(p1);
            Check("list: Esc drops the search text: every item again", L?.Shown == 503 && L.Query == "" && !KitProbe.FieldOpen("Search"), L?.ToString());
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            yield return Type047b("epic 7", KeyCode.Return);
            int want = Expect047b(_lItems, "epic 7");
            L = KitProbe.List(p1);
            Check("list: every word has to match (label, columns, value); Enter keeps the search", L?.Shown == want && L.Query == "epic 7" && !KitProbe.FieldOpen("Search") && w.Active, $"{L}, expected {want}");
            w.Refresh(); yield return Frames(2);
            L = KitProbe.List(p1);
            Check("list: the search stays across a rebuild", L?.Shown == want && L.Query == "epic 7", L?.ToString());
            KitProbe.Press(p1, "ST Player 0007"); yield return Frames(2);
            Check("list: an item with a SubPage opens it", KitProbe.Depth(p1) == 2);
            KitProbe.Back(p1); yield return Frames(2);
            L = KitProbe.List(p1);
            Check("list: after the sub-page and Back the search is kept and the cursor is on the item", L?.Query == "epic 7" && L.Shown == want && Focused047b(p1)?.Label == "ST Player 0007", $"{L}, on {Focused047b(p1)}");
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            yield return Type047b(new string('\b', 10) + "zzzz", KeyCode.Return);
            rows = KitProbe.Rows(p1);
            Check("list: a search with no match says \"No matches.\"", KitProbe.List(p1)?.Shown == 0 && rows.Any(r => r.Label == "No matches."), Brief047b(p1));
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            yield return Type047b(new string('\b', 10), KeyCode.Return);
            Check("list: an emptied search shows every item", KitProbe.List(p1)?.Shown == 503);
            KitProbe.FeedPad(p1, "Y"); yield return Frames(2);
            Check("list: Y on a pad opens the search field", KitProbe.FieldOpen("Search"));
            yield return Type047b("", KeyCode.Escape);

            // Shorter lists: every row real; the search only from 30 items, and drawn inline below other rows.
            KitProbe.SwitchTab(p1, 1); yield return Frames(3);
            var l0 = KitProbe.List(p1, 0); var l1 = KitProbe.List(p1, 1); var l2 = KitProbe.List(p1, 2);
            rows = KitProbe.Rows(p1);
            Check("list: 40 and 20 items: every row is drawn, no recycling", l0?.Items == 40 && l0.Drawn == 40 && !l0.Recycles && l1?.Items == 20 && l1.Drawn == 20, $"{l0} / {l1}");
            Check("list: the search shows for the 40-item list only (not under 30 items, not with Search = false)", rows.Count(r => r.Kind == "search") == 1 && l2?.Recycles == true, $"{rows.Count(r => r.Kind == "search")} search rows; {l2}");
            var s2 = rows.FirstOrDefault(r => r.Kind == "search");
            var sr2 = rows.FirstOrDefault(r => r.Kind == "item")?.Object?.GetComponentInParent<ScrollRect>();
            Check("list: a search that isn't the page's first row scrolls with the rows", s2?.Object && sr2 && s2.Object.transform.IsChildOf(sr2.content));
            KitProbe.Focus(p1, "ST Forty 0039"); yield return Frames(1);
            yield return Keys047b(1, KeyCode.DownArrow);
            Check("list: the cursor goes from one list's last item on to the next rows", Focused047b(p1)?.Label == "ST Twenty 0000", Focused047b(p1)?.ToString());

            // AddSearch: the mod filters, on Enter, with a rebuild.
            KitProbe.SwitchTab(p1, 1); yield return Frames(3);
            rows = KitProbe.Rows(p1);
            Check("list: AddSearch draws a search row (its placeholder is its label)", rows.FirstOrDefault(r => r.Kind != "info")?.Kind == "search" && rows.Any(r => r.Label == "ST Find"), Brief047b(p1));
            int m0 = _msBuilds;
            string err = KitProbe.Type(p1, "ST Find", "7");
            yield return Frames(3);
            L = KitProbe.List(p1);
            int want7 = SpikeItems047b(80, "ST Log ").Count(it => it.Label.Contains("7"));
            Check("list: AddSearch's set runs with the text and the page builds again", err == null && _lFind == "7" && _msBuilds > m0 && L?.Items == want7, $"err {err}, find '{_lFind}', {_msBuilds - m0} builds, {L}");
            yield return Shot("047b-mod-search");
            KitProbe.Type(p1, "ST Find", "xyz"); yield return Frames(3);
            Check("list: AddSearch with nothing found: the list's Empty line", KitProbe.Rows(p1).Any(r => r.Label == "ST nothing found"));

            // The Choice picker.
            KitProbe.SwitchTab(p1, 1); yield return Frames(3);
            _lChoice = 2;
            KitProbe.Press(p1, "ST Big choice"); yield return Frames(3);
            rows = KitProbe.Rows(p1);
            Check("list: a Choice with more than 8 options opens a picker page on a press, the current option under the cursor",
                KitProbe.Depth(p1) == 2 && KitProbe.Title(p1) == "ST Big choice" && rows.Count(r => r.Kind == "item") == 12 && Focused047b(p1)?.Label == "Option 3", $"depth {KitProbe.Depth(p1)}, on {Focused047b(p1)}");
            yield return Shot("047b-choice-picker");
            KitProbe.Press(p1, "Option 8"); yield return Frames(3);
            Check("list: picking an option sets it and goes back, the cursor on the Choice", _lChoice == 7 && KitProbe.Depth(p1) == 1 && Focused047b(p1)?.Label == "ST Big choice", $"choice {_lChoice}, depth {KitProbe.Depth(p1)}, on {Focused047b(p1)}");
            KitProbe.Move(p1, "ST Big choice", 1); yield return Frames(1);
            Check("list: left/right still step a big Choice", _lChoice == 8);
            _lSmall = 0;
            KitProbe.Press(p1, "ST Small choice"); yield return Frames(2);
            Check("list: a Choice with 8 options or fewer steps on a press (no picker)", KitProbe.Depth(p1) == 1 && _lSmall == 1);
            w.Close(); yield return Frames(3);
        }

        private IEnumerator GridChecks047b()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("grid: a local player", false); yield break; }
            var cells = new List<MenuListItem>();
            for (int i = 0; i < 30; i++)
            {
                var it = new MenuListItem("ST Cell " + i.ToString("00")) { Icon = _iconPng };
                if (i % 4 == 1) it.Value = "$" + (i * 25);
                if (i == 2) it.Owned = true;
                if (i == 3) it.Locked = true;
                if (i == 4) { it.Badge = "NEW"; it.BadgeColor = new Color(0.8f, 0.2f, 0.2f, 1f); }
                if (i == 6) it.Checked = true;
                if (i == 8) it.Selected = true;
                cells.Add(it);
            }
            var big = SpikeItems047b(600, "ST Big ");
            foreach (var it in big) it.Icon = _iconPng;
            var w = ModUI.OpenWindow(this, p1, "ST Grid", new List<ModWindowTab>
            {
                new ModWindowTab("ST Cells", p => p.AddGrid(cells, it => _gPicked = it)),
                new ModWindowTab("ST Three", p => p.AddGrid(cells, it => _gPicked = it, 3)),
                new ModWindowTab("ST Big grid", p => p.AddGrid(big, it => _gPicked = it)),
            });
            yield return Frames(4);
            var G = KitProbe.List(p1);
            var rows = KitProbe.Rows(p1);
            Check("grid: AddGrid draws its 30 cells (no recycling), as many columns as fit", G != null && G.Grid && G.Columns >= 3 && G.Drawn == 30 && !G.Recycles && rows.Count(r => r.Kind == "cell") == 30, G?.ToString());
            int c = G?.Columns ?? 1;
            Check("grid: an owned cell with no value shows \"Owned\", a locked one is read-only with \"Locked\"",
                rows.FirstOrDefault(r => r.Label == "ST Cell 02")?.Value == "Owned" && rows.FirstOrDefault(r => r.Label == "ST Cell 03") is KitProbeRow lk && !lk.Enabled && lk.Badge == "Locked");
            Check("grid: cells draw their icons", rows.Where(r => r.Kind == "cell").All(r => r.HasIcon));
            var o0 = rows.FirstOrDefault(r => r.Label == "ST Cell 00")?.Object; var o1 = rows.FirstOrDefault(r => r.Label == "ST Cell 01")?.Object;
            var oc = rows.FirstOrDefault(r => r.Label == "ST Cell " + c.ToString("00"))?.Object;
            bool laid = o0 && o1 && oc && Mathf.Abs(((RectTransform)o1.transform).anchoredPosition.x - ((RectTransform)o0.transform).anchoredPosition.x - 160f) < 1f
                && Mathf.Abs(((RectTransform)oc.transform).anchoredPosition.y - ((RectTransform)o0.transform).anchoredPosition.y + 160f) < 1f && Mathf.Abs(((RectTransform)o0.transform).rect.width - 150f) < 1f;
            Check("grid: cells are 150x150 with 10 between them, in lines of the columns", laid);
            yield return Shot("047b-grid");
            KitProbe.Focus(p1, "ST Cell 00"); yield return Frames(1);
            yield return Keys047b(1, KeyCode.RightArrow);
            string a = Focused047b(p1)?.Label;
            yield return Keys047b(1, KeyCode.DownArrow);
            string b = Focused047b(p1)?.Label;
            yield return Keys047b(1, KeyCode.LeftArrow);
            string d = Focused047b(p1)?.Label;
            yield return Keys047b(1, KeyCode.UpArrow);
            string e = Focused047b(p1)?.Label;
            Check("grid: the arrows move in two directions (right, down, left, up)", a == "ST Cell 01" && b == "ST Cell " + (1 + c).ToString("00") && d == "ST Cell " + c.ToString("00") && e == "ST Cell 00", $"{a}, {b}, {d}, {e} ({c} columns)");
            yield return Keys047b(1, KeyCode.LeftArrow);
            Check("grid: left at a line's start stays", Focused047b(p1)?.Label == "ST Cell 00");
            _gPicked = null;
            KitProbe.Press(p1, "ST Cell 05"); yield return Frames(1);
            Check("grid: pressing a cell runs onPick with its item", _gPicked == cells[5]);
            _gPicked = null;
            KitProbe.Press(p1, "ST Cell 03"); yield return Frames(1);
            Check("grid: pressing a locked cell does nothing", _gPicked == null);
            KitProbe.Press(p1, "ST Cell 06"); yield return Frames(1);
            Check("grid: a cell with a checkbox flips it, then onPick runs", cells[6].Checked == false && _gPicked == cells[6]);

            KitProbe.SwitchTab(p1, 1); yield return Frames(3);
            G = KitProbe.List(p1);
            KitProbe.Focus(p1, "ST Cell 00"); yield return Frames(1);
            yield return Keys047b(1, KeyCode.DownArrow);
            Check("grid: columns = 3 draws three columns", G?.Columns == 3 && Focused047b(p1)?.Label == "ST Cell 03", $"{G}, on {Focused047b(p1)}");
            yield return Shot("047b-grid-3");

            KitProbe.SwitchTab(p1, 1); yield return Frames(3);
            G = KitProbe.List(p1);
            Check("grid: 600 cells recycle per line (only some drawn)", G?.Recycles == true && G.Drawn < 150 && G.Items == 600, G?.ToString());
            KitProbe.Focus(p1, "ST Big 0000"); yield return Frames(1);
            yield return Keys047b(10, KeyCode.DownArrow);
            c = G?.Columns ?? 1;
            Check("grid: down 10 lines in a recycled grid", Focused047b(p1)?.Label == "ST Big " + (10 * c).ToString("0000"), $"{Focused047b(p1)}, {KitProbe.List(p1)}");
            yield return Shot("047b-grid-big");
            w.Close(); yield return Frames(3);
        }

        private IEnumerator TabListChecks047b()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("tab list: a local player", false); yield break; }
            if (_wsActive != null) _wsActive.Value = true;   // the mod's entries show only where it's on
            if (ModMenu.IsOpen(p1)) yield return CloseMenu(p1);
            yield return OpenMenu(p1);
            Check("tab list: the entry opens", KitProbe.OpenEntry(p1, TabListEntry));
            yield return new WaitForSecondsRealtime(0.4f);
            var L = KitProbe.List(p1);
            var rows = KitProbe.Rows(p1);
            Check("tab list: a 300-item list on the Tab menu recycles, with its search first", L?.Items == 300 && L.Recycles && L.Drawn < 40 && rows.FirstOrDefault(r => r.Kind != "info")?.Kind == "search", $"{L}; {Brief047b(p1)}");
            KitProbe.Focus(p1, "ST Tab 0000"); yield return Frames(1);
            yield return Keys047b(20, KeyCode.DownArrow);
            Check("tab list: the arrow keys move through it", Focused047b(p1)?.Label == "ST Tab 0020", Focused047b(p1)?.ToString());
            Check("tab list: the help line shows the item's columns (narrow)", (KitProbe.Help(p1) ?? "").Contains("Steam"), KitProbe.Help(p1));
            yield return Shot("047b-tab-menu-list");
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            yield return Type047b("0123");
            Check("tab list: the search filters on the Tab menu too", KitProbe.List(p1)?.Shown == 1, KitProbe.List(p1)?.ToString());
            yield return Shot("047b-tab-menu-search");
            yield return Type047b("", KeyCode.Escape);
            Check("tab list: Esc leaves the field and keeps the menu open", ModMenu.IsOpen(p1) && !KitProbe.FieldOpen("Search") && KitProbe.List(p1)?.Shown == 300);
            _tPicked = null;
            KitProbe.Press(p1, "ST Tab 0222"); yield return Frames(1);
            Check("tab list: pressing an item far down runs onPick", _tPicked?.Label == "ST Tab 0222");
            yield return CloseMenu(p1);
        }

        private IEnumerator ListSplitChecks047b()
        {
            bool joined = true;
            while (LocalPcs().Count < 4 && joined)
            {
                var r = new Outcome();
                yield return JoinLocalPlayer(r);
                joined = r.Ok;
            }
            if (!joined) { Check($"list split: local players join ({LocalPcs().Count} of 4)", false); yield return DropJoinedPlayers(); yield break; }
            var players = Net.LocalPlayers.ToList();
            var items = SpikeItems047b(400, "ST Split ");
            var cells = SpikeItems047b(120, "ST Cell ");
            foreach (var it in cells) it.Icon = _iconPng;
            var wins = new List<ModWindow>();
            for (int i = 0; i < players.Count; i++)
            {
                var opt = new MenuListOptions(); opt.Columns.Add("Platform"); opt.Columns.Add("Ping");
                Action<MenuPage> build = i % 2 == 0 ? (Action<MenuPage>)(p => p.AddList(items, null, opt)) : p => p.AddGrid(cells, null);
                wins.Add(ModUI.OpenWindow(this, players[i], "ST Split " + (i + 1), build, null,
                    new ModWindowOptions { Placement = i >= 2 ? ModWindowPlacement.DockedRight : ModWindowPlacement.Centered }));
            }
            yield return Frames(5);
            Check("list split: each of 4 players has a window with a list or a grid", wins.All(x => x.Active) && players.All(p => KitProbe.List(p) != null),
                string.Join(" | ", players.Select(p => KitProbe.List(p)?.ToString() ?? "none")));
            Check("list split: the long lists recycle in every view", players.All(p => KitProbe.List(p)?.Recycles == true));
            Check("list split: every hints line fits", players.All(p => KitProbe.HintsFit(p)));
            var lists = players.Where((p, i) => i % 2 == 0).ToList();
            string where = "";
            bool fine = lists.All(p => { bool ok = SearchInFrame047b(p, out var d); where += d + "; "; return ok; });
            Check("list split: each list window's search field lies inside its frame (1-tab windows, centred and docked)", fine, where);
            wins[0].Refresh(); yield return Frames(3);
            Check("list split: still inside after a Refresh", SearchInFrame047b(players[0], out var again), again);
            yield return Shot("047b-split-4");
            foreach (var x in wins) x.Close();
            yield return Frames(3);
            yield return DropJoinedPlayers();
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
                var lp = KitProbe.List(p1);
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
                    + $"managed +{(gc1 - gc0) / 1024} KB (+{(gc1c - gc0) / 1024} KB after a collect), mono used +{(mono1 - mono0) / 1024} KB; {objects} objects, {itemRows} item rows drawn ({lp}), {builds} builds");
            }
            Info("list spike table (ms per frame; the game's frame included):");
            foreach (var line in table) Info("  " + line);
        }
    }
}
