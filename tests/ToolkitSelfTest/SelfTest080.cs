// 0.8.0 (--only 0.8.0): key squares in the hint line, shaders from the DLL, the pattern window's side panel, and what a
// world setting takes. The short click has no game check: fed presses last whole frames.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator Checks080()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("0.8.0: a local player", false); yield break; }
            yield return HintKeys080(me);
            yield return Shaders080();
            me = Net.LocalPlayers.FirstOrDefault();   // the world was reloaded: the old player is gone
            if (me == null) Check("0.8.0: a local player after the reload", false);
            else yield return Pattern080(me);
            ConfigTypes080();
        }

        // ---- the pattern window: a grid with a panel beside it, or a page of its own in split screen ----

        private const int Cells080 = 94;   // eleven lines of eight and a short one of six, out of view at first

        private static void Panel080(MenuPage p)
        {
            p.AddHeader("Mix a colour");
            p.AddButton("Mix them", () => { });
            p.AddButton("Start over", () => { });
            p.AddSubMenu("More colours", sub => sub.AddButton("Inner", () => { }));
            p.AddSwatches("cols", Enumerable.Range(0, 24).Select(i => (Color32)Color.HSVToRGB(i / 24f, 0.7f, 0.9f)).ToList(), _ => { },
                new MenuSwatchOptions { Columns = 6 });
            p.AddNote("A colour here changes the chosen pattern.");
        }

        private ModWindow Open080(ModPlayer p)
        {
            var items = Enumerable.Range(0, Cells080).Select(i => new MenuListItem("p" + i)).ToList();
            var tabs = new List<ModWindowTab>
            {
                new ModWindowTab("Patterns", page =>
                {
                    page.AddIconGrid(items, _ => { }, new MenuIconGridOptions { MostColumns = 8, RestText = "Pick a pattern" });
                    page.AddSide(new MenuSideOptions { Label = "Its colours", Name = "Stripes" }, Panel080);
                }),
                new ModWindowTab("Other", page => page.AddButton("Elsewhere", () => { })),
            };
            return ModUI.OpenWindow(this, p, "ST Pattern", tabs, null,
                new ModWindowOptions { Size = ModWindowSize.ExtraWide, FreeBottom = 0.2f, FocusLine = true });
        }

        private static bool Beside080(ModPlayer p)
        {
            var go = KitProbe.Selected(p);
            for (var t = go ? go.transform : null; t; t = t.parent)
                if (t.name.StartsWith("Kit side panel", StringComparison.Ordinal)) return true;
            return false;
        }

        private static string On080(ModPlayer p) =>
            KitProbe.Rows(p).FirstOrDefault(r => r.Focused)?.Label ?? (KitProbe.Selected(p) ? KitProbe.Selected(p).name : "nothing");

        // Right from each cell into the panel, and left back to the same one.
        private IEnumerator Cross080(ModPlayer p, string when, params string[] cells)
        {
            foreach (var cell in cells)
            {
                KitProbe.Focus(p, cell);
                yield return Frames(4);
                yield return IgKey(KeyCode.RightArrow);
                bool beside = Beside080(p);
                var there = On080(p);
                yield return IgKey(KeyCode.LeftArrow);
                // From a line of swatches, left goes along the line first.
                for (int i = 0; i < 6 && Beside080(p); i++) yield return IgKey(KeyCode.LeftArrow);
                Check($"0.8.0 pattern{when}: right from {cell} goes into the panel and left goes back to it", beside && !Beside080(p) && On080(p) == cell,
                    $"right: {(beside ? "panel" : "not the panel")} '{there}', back on '{On080(p)}'");
            }
        }

        // Each pictured row of the window lies over the free strip.
        private static string Strip080(ModPlayer p)
        {
            var frame = (KitProbe.Frame(p) ?? "").Split(' ');
            if (frame.Length != 4 || !float.TryParse(frame[1], out float bottom)) return "no frame";
            if (bottom < Screen.height * 0.2f - 2f) return $"the window reaches {bottom:0} of {Screen.height}";
            var root = WindowRoot047b(p);
            var pill = root ? root.GetComponentsInChildren<RectTransform>(false).FirstOrDefault(t => t.name.StartsWith("Kit keys", StringComparison.Ordinal)) : null;
            if (!pill) return "no key pill";
            var canvas = pill.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            float low = RectTransformUtility.WorldToScreenPoint(camera, pill.TransformPoint(new Vector3(pill.rect.xMin, pill.rect.yMin))).y;
            return low >= Screen.height * 0.2f - 2f ? "" : $"the key pill reaches {low:0} of {Screen.height}";
        }

        // The scroll of the window's rows (the grid's), and of the side panel.
        private static ScrollRect GridScroll080(ModPlayer p)
        {
            var root = WindowRoot047b(p);
            var cell = root ? root.GetComponentsInChildren<RectTransform>(false).FirstOrDefault(t => t.name.StartsWith("Kit grid cell:", StringComparison.Ordinal)) : null;
            return cell ? cell.GetComponentInParent<ScrollRect>() : null;
        }

        private static ScrollRect SideScroll080(ModPlayer p)
        {
            var root = WindowRoot047b(p);
            var side = root ? root.GetComponentsInChildren<RectTransform>(false).FirstOrDefault(t => t.name.StartsWith("Kit side panel", StringComparison.Ordinal)) : null;
            return side ? side.GetComponentInChildren<ScrollRect>() : null;
        }

        private IEnumerator Left080(ModPlayer p)
        {
            yield return IgKey(KeyCode.LeftArrow);
            // From a line of swatches, left goes along the line first.
            for (int i = 0; i < 6 && Beside080(p); i++) yield return IgKey(KeyCode.LeftArrow);
        }

        // In the panel while the grid scrolls, the page rebuilds, and a panel button's page is opened and left.
        private IEnumerator InPanel080(ModPlayer me, ModWindow w)
        {
            KitProbe.Focus(me, "p7");
            yield return Frames(4);
            yield return IgKey(KeyCode.RightArrow);
            var grid = GridScroll080(me);
            float at = grid ? grid.content.anchoredPosition.y : 0f;
            if (grid) grid.verticalNormalizedPosition = 0f;
            yield return Frames(5);
            bool moved = grid && grid.content.anchoredPosition.y > at + 50f;
            yield return Left080(me);
            Check("0.8.0 pattern: the grid scrolled to its end under the panel, left goes back to the same cell",
                moved && !Beside080(me) && On080(me) == "p7", $"scrolled {moved}, on '{On080(me)}'");

            KitProbe.Focus(me, "Start over");
            yield return Frames(4);
            yield return IgKey(KeyCode.DownArrow);
            yield return IgKey(KeyCode.DownArrow);
            var had = KitProbe.Selected(me);
            w.Refresh();
            yield return Frames(5);
            Check("0.8.0 pattern: a rebuild leaves the cursor on the panel's control", had && Beside080(me) && KitProbe.Selected(me) == had,
                $"had {(had ? had.name : "nothing")}, on '{On080(me)}'");

            KitProbe.Focus(me, "More colours");
            yield return Frames(4);
            KitProbe.Press(me, "More colours");
            yield return Frames(5);
            bool opened = KitProbe.Depth(me) == 2 && KitProbe.Labels(me).Contains("Inner");
            KitProbe.Back(me);
            yield return Frames(5);
            Check("0.8.0 pattern: a panel button's page opens, and Back returns to the button",
                opened && KitProbe.Depth(me) == 1 && Beside080(me) && On080(me) == "More colours", $"opened {opened}, on '{On080(me)}'");
        }

        private float _gap080, _view080, _cell080;
        private int _cols080;

        // A grid with this many pictures and this share left free: its columns and cell size over 30 frames.
        private IEnumerator Steady080(ModPlayer me, int count, float share, List<string> unsteady)
        {
            var items = Enumerable.Range(0, count).Select(i => new MenuListItem("f" + i)).ToList();
            var tabs = new List<ModWindowTab>
            {
                new ModWindowTab("Patterns", page =>
                {
                    page.AddIconGrid(items, _ => { }, new MenuIconGridOptions { MostColumns = 8 });
                    page.AddSide(new MenuSideOptions { Label = "Its colours" }, Panel080);
                }),
            };
            var w = ModUI.OpenWindow(this, me, "ST Fit", tabs, null, new ModWindowOptions { Size = ModWindowSize.ExtraWide, FreeBottom = share, FocusLine = true });
            yield return Wait(0.5f);
            var seen = new HashSet<string>();
            var scroll = GridScroll080(me);
            var cell = scroll ? scroll.content.GetComponentsInChildren<RectTransform>(false).FirstOrDefault(t => t.name.StartsWith("Kit grid cell:", StringComparison.Ordinal)) : null;
            for (int i = 0; i < 30; i++)
            {
                seen.Add($"{KitProbe.List(me)?.Columns} of {(cell ? cell.rect.width.ToString("0.0") : "?")}");
                yield return null;
            }
            if (seen.Count != 1) unsteady.Add($"{count} at {share:0.000}: {string.Join(" / ", seen)}");
            _cols080 = KitProbe.List(me)?.Columns ?? 0;
            _cell080 = cell ? cell.rect.width : 0f;
            _view080 = scroll && scroll.viewport ? scroll.viewport.rect.height : 0f;
            _gap080 = scroll && scroll.viewport ? scroll.content.rect.height - _view080 : float.NaN;
            w.Close();
            yield return Frames(3);
        }

        // Lines that only just fit, where a scrollbar coming and going could change the cells' size without end: the share left
        // free is searched for the height at which the grid is as high as its view.
        private IEnumerator Fit080(ModPlayer me)
        {
            var unsteady = new List<string>();
            yield return Steady080(me, 40, 0.15f, unsteady);
            int count = Math.Max(1, _cols080) * Math.Max(1, (int)(_view080 / Math.Max(1f, _cell080 + 8f)));
            float low = 0f, high = 0.35f, best = 0f, nearest = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                float share = (low + high) / 2f;
                yield return Steady080(me, count, share, unsteady);
                if (Math.Abs(_gap080) < nearest) { nearest = Math.Abs(_gap080); best = share; }
                if (_gap080 > 0f) high = share; else low = share;
            }
            foreach (float off in new[] { -0.012f, -0.006f, 0.006f, 0.012f })
                yield return Steady080(me, count, Mathf.Clamp(best + off, 0f, 0.35f), unsteady);
            Info($"0.8.0 fit: {count} pictures, the grid and its view differ by {nearest:0.0} at the nearest, {best:0.000} left free");
            Check("0.8.0 fit: columns and cell size hold still where the lines just fit", unsteady.Count == 0 && nearest < float.MaxValue, nearest < float.MaxValue ? string.Join("; ", unsteady) : "no grid to measure");
        }

        // A long panel on each of two tabs: the second one opens at its top however far the first was scrolled.
        private IEnumerator LongPanel080(ModPlayer me)
        {
            Func<string, ModWindowTab> tab = name => new ModWindowTab(name, page =>
            {
                page.AddIconGrid(Enumerable.Range(0, 16).Select(i => new MenuListItem(name + i)).ToList(), _ => { }, new MenuIconGridOptions { MostColumns = 8 });
                page.AddSide(new MenuSideOptions { Label = "Long" }, p =>
                {
                    for (int i = 0; i < 30; i++) p.AddButton(name + " row " + i, () => { });
                });
            });
            var w = ModUI.OpenWindow(this, me, "ST Long", new List<ModWindowTab> { tab("A"), tab("B") }, null,
                new ModWindowOptions { Size = ModWindowSize.ExtraWide, FreeBottom = 0.2f });
            yield return Wait(0.5f);
            KitProbe.Focus(me, "A row 0");
            yield return Frames(4);
            var side = SideScroll080(me);
            if (side) side.verticalNormalizedPosition = 0f;
            yield return Frames(5);
            float down = side ? side.content.anchoredPosition.y : 0f;
            KitProbe.SwitchTab(me, 1);
            yield return Frames(5);
            side = SideScroll080(me);
            float top = side ? side.content.anchoredPosition.y : -1f;
            Check("0.8.0 pattern: another tab's long panel starts at its first row", down > 50f && top >= 0f && top < 1f && KitProbe.Labels(me).Contains("B row 0"),
                $"the first was scrolled {down:0}, the second is at {top:0}");
            yield return Shot("080-pattern-long-panel");
            w.Close();
            yield return Frames(3);
        }

        // Side rows whose build throws: what was made before stays, and so does the grid.
        private IEnumerator Throwing080(ModPlayer me)
        {
            var log = new LogCapture(true);
            ModWindow w;
            try
            {
                w = ModUI.OpenWindow(this, me, "ST Throws", new List<ModWindowTab>
                {
                    new ModWindowTab("Patterns", page =>
                    {
                        page.AddIconGrid(Enumerable.Range(0, 16).Select(i => new MenuListItem("t" + i)).ToList(), _ => { }, new MenuIconGridOptions { MostColumns = 8 });
                        page.AddSide(new MenuSideOptions { Label = "Breaks" }, p =>
                        {
                            p.AddButton("Made before", () => { });
                            throw new InvalidOperationException("thrown by the self-test on purpose");
                        });
                    }),
                }, null, new ModWindowOptions { Size = ModWindowSize.ExtraWide });
                yield return Wait(0.5f);
                var list = KitProbe.List(me);
                Check("0.8.0 pattern: side rows that throw leave the grid and the rows made before",
                    w.Active && list != null && list.Columns == 8 && KitProbe.Labels(me).Contains("Made before"),
                    $"{list}; {string.Join(", ", KitProbe.Labels(me).Take(6))}");
                Check("0.8.0 pattern: the throw is in the log", log.Lines.Any(l => l.Contains("thrown by the self-test on purpose")));
            }
            finally { log.Dispose(); }
            w.Close();
            yield return Frames(3);
        }

        // A rect on the screen, in pixels.
        private static Rect Pixels080(RectTransform r)
        {
            var canvas = r.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(camera, r.TransformPoint(new Vector3(r.rect.xMin, r.rect.yMin))),
                    b = RectTransformUtility.WorldToScreenPoint(camera, r.TransformPoint(new Vector3(r.rect.xMax, r.rect.yMax)));
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }

        private static RectTransform Part080(ModPlayer p, string name)
        {
            var root = WindowRoot047b(p);
            return root ? root.GetComponentsInChildren<RectTransform>(false).FirstOrDefault(t => t.name.StartsWith(name, StringComparison.Ordinal)) : null;
        }

        // Every tab shows its whole name, large enough to read, beside the others.
        private static string Tabs080(ModPlayer p, params string[] names)
        {
            var wrong = new List<string>();
            float after = float.MinValue;
            for (int i = 0; i < names.Length; i++)
            {
                var tab = Part080(p, "Tab " + (i + 1));
                var text = tab ? tab.GetComponentInChildren<TMPro.TMP_Text>(false) : null;
                if (!text) { wrong.Add(names[i] + ": no tab"); continue; }
                text.ForceMeshUpdate();
                var at = Pixels080(tab);
                float letters = text.fontSize * at.height / Mathf.Max(1f, tab.rect.height);
                int seen = 0;
                for (int c = 0; c < text.textInfo.characterCount; c++) if (text.textInfo.characterInfo[c].isVisible) seen++;
                if (text.text != names[i] || seen != names[i].Length || at.width < 40f || at.height < 20f || letters < 9f || at.xMin < after - 1f)
                    wrong.Add($"{names[i]}: '{text.text}', {seen} letters {letters:0.0} high seen, at {at}");
                after = at.xMax;
            }
            return string.Join("; ", wrong);
        }

        // The grid's scrollbar shows and ends before the panel; the panel's own shows when it has more rows than fit.
        private static string Bars080(ModPlayer p)
        {
            var grid = GridScroll080(p);
            var side = SideScroll080(p);
            var panel = Part080(p, "Kit side panel");
            if (!grid || !side || !panel) return "no grid or no panel";
            var bar = grid.verticalScrollbar;
            if (!bar || !bar.gameObject.activeInHierarchy) return "the grid's scrollbar doesn't show";
            Rect b = Pixels080((RectTransform)bar.transform), at = Pixels080(panel);
            if (b.xMax > at.xMin) return $"the scrollbar {b} is over the panel {at}";
            bool more = side.content.rect.height > side.viewport.rect.height + 0.5f;
            bool shows = side.verticalScrollbar && side.verticalScrollbar.gameObject.activeInHierarchy;
            if (more != shows) return $"the panel has more rows than fit: {more}, its scrollbar shows: {shows}";
            if (!shows) return "";
            Rect own = Pixels080((RectTransform)side.verticalScrollbar.transform);
            float rows = side.content.GetComponentsInChildren<Button>(false).Select(x => Pixels080((RectTransform)x.transform).xMax).DefaultIfEmpty(0f).Max();
            return own.width >= 4f && own.xMin >= rows && own.xMax <= Screen.width ? "" : $"the panel's scrollbar {own} is over its rows, which end at {rows:0}";
        }

        // The drawn cell with this name lies whole in the grid's view.
        private static string InView080(ModPlayer p, string name)
        {
            var scroll = GridScroll080(p);
            var cell = Part080(p, "Kit grid cell: " + name + " ");
            if (!scroll || !cell) return name + " isn't drawn";
            Rect c = Pixels080(cell), v = Pixels080(scroll.viewport);
            return c.yMin >= v.yMin - 1f && c.yMax <= v.yMax + 1f && c.xMin >= v.xMin - 1f && c.xMax <= v.xMax + 1f ? "" : $"{name} at {c}, the view is {v}";
        }

        // The cells that look like the cursor's, and those marked as the one it goes back to.
        private static string Marks080(ModPlayer p)
        {
            var root = WindowRoot047b(p);
            var said = new List<string>();
            if (root)
                foreach (var t in root.GetComponentsInChildren<RectTransform>(false))
                {
                    if (!t.name.StartsWith("Kit grid cell: ", StringComparison.Ordinal)) continue;
                    var name = t.name.Substring(15).Split(' ')[0];
                    var button = t.GetComponent<Button>();
                    if (button && button.image && button.spriteState.selectedSprite && button.image.overrideSprite == button.spriteState.selectedSprite) said.Add("cursor " + name);
                    var kept = t.Find("Kept");
                    if (kept && kept.gameObject.activeSelf) said.Add("kept " + name);
                }
            return string.Join(", ", said);
        }

        private IEnumerator Pattern080(ModPlayer me)
        {
            var w = Open080(me);
            yield return Wait(1f);
            var list = KitProbe.List(me);
            Check("0.8.0 pattern: eight columns beside the panel", w.Active && list != null && list.Columns == 8, list?.ToString() ?? "no grid");
            Check("0.8.0 pattern: the panel's rows are there, without a row that opens them",
                KitProbe.CustomBlock(me, "swatches:cols") && !KitProbe.Labels(me).Contains("Its colours"), string.Join(", ", KitProbe.Labels(me).Take(12)));
            var strip = Strip080(me);
            Check("0.8.0 pattern: the bottom fifth stays free", strip.Length == 0, strip);
            var tabs = Tabs080(me, "Patterns", "Other");
            Check("0.8.0 pattern: the tabs show their names", tabs.Length == 0, tabs);
            var bars = Bars080(me);
            Check("0.8.0 pattern: the grid's scrollbar is clear of the panel, and the panel shows when there's more", bars.Length == 0, bars);
            var view = InView080(me, "p0");
            Check("0.8.0 pattern: opens with the first picture in view", On080(me) == "p0" && view.Length == 0, $"on '{On080(me)}'; {view}");
            yield return Shot("080-pattern-whole");

            yield return Cross080(me, "", "p7", "p15", "p23", "p31");
            yield return InPanel080(me, w);
            w.Refresh();
            yield return Frames(5);
            yield return Cross080(me, ", after a rebuild", "p15");
            yield return Cross080(me, ", after the grid scrolled, from the short last line", "p93");

            KitProbe.Focus(me, "p7");
            yield return Frames(4);
            yield return IgKey(KeyCode.RightArrow);
            yield return IgKey(KeyCode.DownArrow);
            var used = KitProbe.Selected(me);
            yield return IgKey(KeyCode.LeftArrow);
            for (int i = 0; i < 6 && Beside080(me); i++) yield return IgKey(KeyCode.LeftArrow);
            KitProbe.Focus(me, "p15");
            yield return Wait(0.3f);
            var marks = Marks080(me);
            view = InView080(me, "p15");
            Check("0.8.0 pattern: the cursor's cell is in view and looks chosen", marks == "cursor p15" && view.Length == 0, $"{marks}; {view}");
            yield return Shot("080-pattern-cell");
            yield return IgKey(KeyCode.RightArrow);
            yield return Wait(0.3f);
            marks = Marks080(me);
            Check("0.8.0 pattern: from the panel, the cell it goes back to is marked", marks == "kept p15", marks);
            Check("0.8.0 pattern: right goes to the panel's control used last", used && KitProbe.Selected(me) == used,
                $"on '{On080(me)}', used {(used ? used.name : "nothing")}");
            yield return Shot("080-pattern-panel");

            KitProbe.SwitchTab(me, 1);
            yield return Frames(5);
            Check("0.8.0 pattern: the other tab from the panel has no panel", !Beside080(me) && On080(me) == "Elsewhere" && !KitProbe.CustomBlock(me, "swatches:cols"), On080(me));
            yield return Shot("080-pattern-other-tab");
            w.Close();
            yield return Frames(3);
            yield return LongPanel080(me);
            yield return Throwing080(me);
            yield return Fit080(me);

            // Two players, then four: the panel is a page of its own, opened from a row above the grid.
            foreach (int count in new[] { 2, 4 })
            {
                bool joined = true;
                while (LocalPcs().Count < count && joined)
                {
                    var r = new Outcome();
                    yield return JoinLocalPlayer(r);
                    joined = r.Ok;
                }
                if (!joined) { Check($"0.8.0 pattern split: {count} local players join ({LocalPcs().Count})", false); break; }
                var split = Open080(me);
                yield return Wait(1f);
                string players = count + " players";
                tabs = Tabs080(me, "Patterns", "Other");
                Check($"0.8.0 pattern, {players}: the tabs show their names", tabs.Length == 0, tabs);
                view = InView080(me, "p0");
                Check($"0.8.0 pattern, {players}: opens with the first picture in view", On080(me) == "p0" && view.Length == 0, $"on '{On080(me)}'; {view}");
                Check($"0.8.0 pattern, {players}: a row above the grid opens the colours",
                    KitProbe.Labels(me).Contains("Its colours") && !KitProbe.CustomBlock(me, "swatches:cols"), string.Join(", ", KitProbe.Labels(me).Take(6)));
                strip = Strip080(me);
                Info($"0.8.0 pattern, {players}: {(strip.Length == 0 ? "the window stays over the bottom fifth of the screen" : strip)}");
                yield return Shot("080-pattern-split-" + count);
                KitProbe.Focus(me, "p9");
                yield return Frames(4);
                KitProbe.Press(me, "Its colours");
                yield return Frames(5);
                Check($"0.8.0 pattern, {players}: the row opens the panel's rows", KitProbe.Depth(me) == 2 && KitProbe.CustomBlock(me, "swatches:cols"), "depth " + KitProbe.Depth(me));
                yield return Shot("080-pattern-split-" + count + "-page");
                KitProbe.Back(me);
                yield return Frames(5);
                Check($"0.8.0 pattern, {players}: Back returns to the same cell", KitProbe.Depth(me) == 1 && On080(me) == "p9", "on " + On080(me));
                split.Close();
                yield return Frames(3);
            }
            yield return DropJoinedPlayers();
        }

        private static int Count080(string probe, string what) =>
            probe != null && Regex.Match(probe, what + " (\\d+)") is Match m && m.Success ? int.Parse(m.Groups[1].Value) : -1;

        private static RectTransform Hints080() =>
            UnityEngine.Object.FindObjectsOfType<RectTransform>().FirstOrDefault(r => r.name.StartsWith("ModHints P1", StringComparison.Ordinal));

        private static Rect World080(RectTransform r)
        {
            Vector3 a = r.TransformPoint(new Vector3(r.rect.xMin, r.rect.yMin)), b = r.TransformPoint(new Vector3(r.rect.xMax, r.rect.yMax));
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }

        // Every picture, key square and text that shows lies on one of the dark plates.
        private static string Outside080()
        {
            var root = Hints080();
            if (!root) return "no hint line";
            var parts = Enumerable.Range(0, root.childCount).Select(i => (RectTransform)root.GetChild(i)).Where(r => r.gameObject.activeSelf).ToList();
            var plates = parts.Where(r => r.name == "Back").Select(World080).ToList();
            var outside = parts.Where(r => r.name == "Picture" || r.name == "Cap" || r.name == "Hint").Where(r =>
            {
                var w = World080(r);
                return !plates.Any(p => w.xMin >= p.xMin - 1f && w.yMin >= p.yMin - 1f && w.xMax <= p.xMax + 1f && w.yMax <= p.yMax + 1f);
            }).Select(r => r.name + " " + World080(r)).ToArray();
            return plates.Count == 0 ? "no plate" : string.Join("; ", outside);
        }

        private IEnumerator HintKeys080(ModPlayer me)
        {
            var hints = new[]
            {
                new ModHint(ModFlyButton.Use, "Paint"), new ModHint(KeyCode.Z, "Undo"), new ModHint(KeyCode.C, "Copy"),
                new ModHint(KeyCode.Keypad1, "Top view"), new ModHint(KeyCode.Q, ""), new ModHint(KeyCode.E, "Turn"),
                new ModHint(KeyCode.R, ModFlyButton.Extra2, "Rotate"),
            };
            try
            {
                KitProbe.ForcePad(false);
                ModHints.Set(this, me, "0.8.0 keys", hints, false);
                yield return Frames(3);
                yield return WaitFor(() => (KitProbe.FlyHints(me) ?? "").Contains("words False"), 8f);
                yield return Wait(1.5f);   // a key square gives way to the game's picture once that's loaded
                var said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: seven keys show as pictures or squares, no words", said != null && said.Contains("words False")
                    && Count080(said, "pictures") + Count080(said, "caps") == 7 && Count080(said, "caps") >= 1, said ?? "(no line)");
                var outside = Outside080();
                Check("0.8.0 hints: every piece is on a plate", outside.Length == 0, outside);
                yield return Shot("080-hints-keys");

                KitProbe.ForcePad(true);
                yield return Frames(5);
                said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: on a pad the keys without a pad button are gone", said != null && said.Contains("words False")
                    && Count080(said, "pictures") == 2 && Count080(said, "caps") == 0, said ?? "(no line)");
                yield return Shot("080-hints-pad");

                ModHints.Set(this, me, "", new[] { new ModHint(KeyCode.Z, "Undo"), new ModHint(KeyCode.C, "Copy") }, false);
                yield return Frames(5);
                said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: a line of keys alone leaves no plate on a pad", Count080(said, "rows") == 0, said ?? "(no line)");
                KitProbe.ForcePad(false);
                yield return Frames(5);
                said = KitProbe.FlyHints(me);
                Check("0.8.0 hints: and is back on the keyboard", Count080(said, "rows") == 1, said ?? "(no line)");
            }
            finally
            {
                ModHints.Clear(this, me);
                KitProbe.ForcePad(null);
            }
        }

        private IEnumerator Shaders080()
        {
            const string Name = "CwanSelfTest/Flat";
            L.LogInfo($"{Prefix}0.8.0 shaders: Unity {Application.unityVersion}, {SystemInfo.graphicsDeviceName}");
            // The test DLL only has a 2022.3 shader file: on a 2020.3 game null and a log line are right.
            if (Application.unityVersion.StartsWith("2020.", StringComparison.Ordinal))
            {
                var old = new LogCapture(true);
                try
                {
                    var shader = ModAssets.LoadShader(this, Name);
                    var fill = ModAssets.LoadComputeShader(this, "CwanFill");
                    Check("0.8.0 shaders: with no file for this Unity both loads give null and the log says so",
                        !shader && !fill && old.Lines.Any(l => l.Contains("no shaders for Unity 2020.3")), string.Join(" | ", old.Lines.ToArray()));
                }
                finally { old.Dispose(); }
                yield break;
            }
            var first = ModAssets.LoadShader(this, Name);
            Check("0.8.0 shaders: Flat loads, and is the same object on a second call", first && ReferenceEquals(first, ModAssets.LoadShader(this, Name)));
            var compute = ModAssets.LoadComputeShader(this, "CwanFill");
            Check("0.8.0 shaders: the compute shader loads", compute);
            if (!first || !compute) yield break;

            var log = new LogCapture(true);
            try
            {
                var none = ModAssets.LoadShader(this, "CwanSelfTest/NoSuch");
                var again = ModAssets.LoadShader(this, "CwanSelfTest/NoSuch");
                var said = log.Lines.Where(l => l.Contains("CwanSelfTest/NoSuch")).ToArray();
                Check("0.8.0 shaders: a wrong name gives null and one log line for two calls", !none && !again && said.Length == 1, string.Join(" | ", said));
            }
            finally { log.Dispose(); }

            var result = new Outcome();
            yield return ReloadWorld(result);
            Check("0.8.0 shaders: the world loads again", result.Ok);
            yield return SkipDialogs();
            var after = ModAssets.LoadShader(this, Name);
            Check("0.8.0 shaders: after a world reload the same shader is still there", first && ReferenceEquals(first, after));
            if (!first) yield break;

            var asked = new Color(0.2f, 0.6f, 0.8f, 1f);
            var material = new Material(first);
            material.SetColor("_Color", asked);
            var target = RenderTexture.GetTemporary(16, 16, 0, RenderTextureFormat.ARGB32);
            var read = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            var before = RenderTexture.active;
            try
            {
                Graphics.Blit(Texture2D.whiteTexture, target, material);
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0f, 0f, 16f, 16f), 0, 0);
                var got = read.GetPixel(8, 8);
                Check("0.8.0 shaders: a quad drawn with it has the asked colour",
                    Mathf.Abs(got.r - asked.r) < 0.02f && Mathf.Abs(got.g - asked.g) < 0.02f && Mathf.Abs(got.b - asked.b) < 0.02f, $"{got}, asked {asked}");
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(material);
                UnityEngine.Object.Destroy(read);
            }

            var same = ModAssets.LoadComputeShader(this, "CwanFill");
            var buffer = new ComputeBuffer(64, 4);
            try
            {
                int kernel = same.FindKernel("Fill");
                same.SetBuffer(kernel, "Result", buffer);
                same.Dispatch(kernel, 4, 1, 1);
                var values = StGame.ReadInts(buffer, 64);
                int wrong = Enumerable.Range(0, 64).Count(i => values[i] != i * 3 + 1);
                Check("0.8.0 shaders: the compute shader fills its buffer", wrong == 0, $"{wrong} of 64 wrong, the last {values[63]}");
            }
            finally { buffer.Release(); }
        }

        // Which types a world setting takes: only logged, it settles what the doc comments may say.
        private void ConfigTypes080()
        {
            var file = WorldConfig.For(this);
            Takes080("Vector3", () => file.Bind("0.8.0 types", "vector", new Vector3(1f, 2f, 3f), "").Value.ToString());
            Takes080("Color", () => file.Bind("0.8.0 types", "colour", Color.red, "").Value.ToString());
        }

        private static void Takes080(string type, Func<string> bind)
        {
            string said;
            try { said = "works, value " + bind(); }
            catch (Exception e) { said = "throws " + e.GetType().Name + ": " + e.Message; }
            Info("0.8.0 world setting of " + type + ": " + said);
        }
    }
}
