// ToolkitSelfTest: checks for ModdingToolkit 0.4.7 phase B, all but the list work (knowledge/ui-kit.md): MenuPage.AddCustom in a
// window and on the Tab menu, the main menu's own Yes / Cancel question for a row's Confirm, the LB/RB (Q/E) keys beside a
// window's tab strip, a single tab's strip folded away, and windows kept clear of the money HUD in split-screen. Read and
// driven through KitProbe; screenshots for the owner's look check.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string ConfirmSection = "ST Confirm section", ConfirmRow = "ST Confirm me", ConfirmQuestion = "ST Really do it?";
        private int _cConfirmed;
        private int _cCreates, _cUpdates, _cClicksA, _cClicksB, _cCanvasCreates;
        private string _cKey = "st-custom";
        private const string MainSearch = "ST Main search";
        private bool _cDisabled, _cMenuCustom;
        private int _cMenuCreates;

        private void Awake047bMisc()
        {
            Reg("ModHostSetup.AddSection (confirm)", () => ModHostSetup.AddSection(this, ConfirmSection, p =>
            {
                p.AddButton(ConfirmRow, () => _cConfirmed++).Confirm = ConfirmQuestion;
                p.AddSearch(() => "", q => { }, MainSearch);
            }));
        }

        /// <summary>The "Self-test menu" page's extra row while the phase B section runs (off otherwise, so other sections see the page as before).</summary>
        private void BuildMenu047b(MenuPage m)
        {
            BuildInfoPages047b(m);
            if (!_cMenuCustom) return;
            m.AddCustom("st-menu-custom", 80f, rt =>
            {
                _cMenuCreates++;
                StButton(rt, "ST Menu A", 0f, 0.5f, () => _cClicksA++);
                StButton(rt, "ST Menu B", 0.5f, 1f, () => _cClicksB++);
            }).Help = "ST custom help";
        }

        /// <summary>Tab menu pages for the text area and band checks (on only while those run).</summary>
        private bool _cInfoPages;
        private static readonly string[] InfoPages = { "ST Info one", "ST Info three", "ST Info none", "ST Help rows" };

        private void BuildInfoPages047b(MenuPage m)
        {
            if (!_cInfoPages) return;
            m.AddSubMenu(InfoPages[0], s => { s.Info("ST one info line"); s.AddButton("ST one a", () => { }); s.AddButton("ST one b", () => { }); });
            m.AddSubMenu(InfoPages[1], s =>
            {
                s.Info("ST info line one"); s.Info("ST info line two"); s.Info("ST info line three");
                s.AddButton("ST three a", () => { }); s.AddButton("ST three b", () => { });
            });
            m.AddSubMenu(InfoPages[2], s => { s.AddButton("ST none a", () => { }); s.AddButton("ST none b", () => { }); });
            m.AddSubMenu(InfoPages[3], s =>
            {
                s.Info("ST rows here have help");
                s.AddButton("ST helped a", () => { }).Help = "ST help for a";
                s.AddButton("ST plain b", () => { });
                s.AddButton("ST helped c", () => { }).Help = "ST help for c";
            });
        }

        /// <summary>A plain Unity button in a custom block, from <paramref name="x0"/> to <paramref name="x1"/> of its width.</summary>
        private static Button StButton(RectTransform parent, string name, float x0, float x1, Action click, float y0 = 0f, float y1 = 1f)
        {
            var go = StGame.NewObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(x0, y0); rt.anchorMax = new Vector2(x1, y1);
            rt.offsetMin = new Vector2(8f, 6f); rt.offsetMax = new Vector2(-8f, -6f);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.15f, 0.3f, 0.6f, 0.9f);
            var b = go.AddComponent<Button>();
            b.targetGraphic = img;
            var cb = b.colors; cb.selectedColor = cb.highlightedColor = new Color(1f, 0.9f, 0.3f, 1f); b.colors = cb;
            b.onClick.AddListener(StGame.Ui(() => click()));
            var t = StGame.NewObject("Text", typeof(RectTransform));
            t.layer = go.layer;
            var trt = (RectTransform)t.transform;
            trt.SetParent(rt, false);
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
            var tmp = t.AddComponent<TextMeshProUGUI>();
            tmp.text = name; tmp.fontSize = 28f; tmp.alignment = TextAlignmentOptions.Center; tmp.color = Color.white; tmp.raycastTarget = false;
            return b;
        }

        /// <summary>"x y w h" (screen pixels) as a rect, or null.</summary>
        private static Rect? ScreenRect047b(string s)
        {
            var p = (s ?? "").Split(' ');
            if (p.Length != 4) return null;
            var v = new float[4];
            for (int i = 0; i < 4; i++) if (!float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i])) return null;
            return new Rect(v[0], v[1], v[2], v[3]);
        }

        // ================================================================== main menu: a row's Confirm on the custom game window

        private IEnumerator MainMenuConfirmChecks047b()
        {
            var wc = UnityEngine.Object.FindObjectsOfType<UIMainMenuWorldCanvas>(true).FirstOrDefault(c => c);
            var mm = UnityEngine.Object.FindObjectsOfType<UIMainMenu>(true).FirstOrDefault(m => m);
            if (!wc || !ModHostSetup.Available) { Skip("main menu confirm: the custom game window", "not on this game"); yield break; }
            bool navigated = false;
            if (mm && mm.gameObject.activeInHierarchy)
            {
                mm.OnPlayButtonClicked();
                float t0 = Time.unscaledTime;
                while (Time.unscaledTime - t0 < 8f && !wc.IsShowing()) yield return null;
                navigated = wc.IsShowing();
                yield return Wait(2f);
            }
            if (!navigated) { wc.Show(); yield return Frames(3); }
            Check("main menu confirm: the custom game window opens", KitProbe.PressHostSetupButton());
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(3);
            var w = KitProbe.Window(null);
            if (w == null) yield break;
            Check("main menu confirm: the Confirm row is drawn", KitProbe.Rows(null).Any(r => r.Label == ConfirmRow), string.Join(" | ", KitProbe.Rows(null).Select(r => r.Label)));

            _cConfirmed = 0;
            KitProbe.Press(null, ConfirmRow); yield return Frames(2);
            Check("main menu confirm: a press asks first (the window's own question, nothing done yet)", KitProbe.Confirm(null) == ConfirmQuestion && _cConfirmed == 0, $"question '{KitProbe.Confirm(null)}', done {_cConfirmed}");
            Check("main menu confirm: the cursor starts on Cancel", KitProbe.ConfirmFocus(null) == "cancel", KitProbe.ConfirmFocus(null));
            string box = KitProbe.ConfirmBox(null);
            Info($"main menu confirm: box {box}, art '{KitProbe.ConfirmArt(null)}'");
            var bp = (box ?? "").Split(' ');
            float bw = 0f, bh = 0f, fw = 0f, fh = 0f;
            bool parsed = bp.Length == 5 && float.TryParse(bp[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out bw)
                && float.TryParse(bp[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out bh)
                && float.TryParse(bp[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fw)
                && float.TryParse(bp[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fh);
            Check("main menu confirm: the box is sized to its question (at least 720 wide, well under the window's height)",
                parsed && bw >= 719f && bw <= fw + 1f && bh < fh * 0.6f, box);

            // The window's canvas: above the main menu's other screen canvases, under the game's prompts, slot picker, constant overlay and loading screen.
            string cv = KitProbe.Canvases(null) ?? "";
            Info("main menu canvases: " + cv);
            var cans = cv.Split(new[] { "; " }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('|')).Where(x => x.Length == 3).ToList();
            var ours = cans.FirstOrDefault(x => x[2].EndsWith(" ours"));
            int Ord(string[] x) => int.TryParse(x[2].Split(' ')[0], out int o) ? o : 0;
            Check("main menu canvases: the window is a screen overlay canvas", ours != null && ours[1] == "overlay", cv);
            if (ours != null)
            {
                int o = Ord(ours);
                var under = cans.Where(x => x != ours && x[1] == "overlay" && !x[2].EndsWith(" over") && !x[2].EndsWith(" kit") && Ord(x) >= o).ToList();
                Check("main menu canvases: no other main-menu overlay canvas sorts at or above the window", under.Count == 0, string.Join("; ", under.Select(x => string.Join("|", x))));
                var over = cans.Where(x => x[2].EndsWith(" over")).ToList();
                Check("main menu canvases: the game's prompts, keyboard, slot picker, constant overlay and loading screen sort above the window", over.All(x => x[1] != "overlay" || Ord(x) > o),
                    over.Count == 0 ? "none found" : string.Join("; ", over.Select(x => string.Join("|", x))));
            }
            yield return Shot("047b-main-menu-confirm");
            KitProbe.FeedPad(null, "Y"); yield return Frames(3);
            Check("main menu confirm: pad Y under the question doesn't open the page's search", !KitProbe.FieldOpen(MainSearch) && KitProbe.Confirm(null) == ConfirmQuestion,
                $"field open {KitProbe.FieldOpen(MainSearch)}, question '{KitProbe.Confirm(null)}'");
            KitProbe.Press(null, ConfirmRow); yield return Frames(2);
            Check("main menu confirm: a second press while asking does nothing", KitProbe.Confirm(null) == ConfirmQuestion && _cConfirmed == 0);

            // Esc (the real key path) cancels, and only the question goes.
            KitProbe.FeedKeys("", KeyCode.Escape); yield return Frames(3);
            Check("main menu confirm: Esc cancels: nothing done, the window stays", KitProbe.Confirm(null) == null && _cConfirmed == 0 && w.Active, $"question '{KitProbe.Confirm(null)}', done {_cConfirmed}, active {w.Active}");
            Check("main menu confirm: the cursor is back on the row", KitProbe.Rows(null).FirstOrDefault(r => r.Label == ConfirmRow)?.Focused == true);

            // B (the real pad read) cancels.
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            KitProbe.FeedPad(null, "B"); yield return Frames(3);
            Check("main menu confirm: a pad's B cancels: nothing done, the window stays", KitProbe.Confirm(null) == null && _cConfirmed == 0 && w.Active, $"done {_cConfirmed}, active {w.Active}");
            KitProbe.FeedPad(null, "Y"); yield return Frames(3);
            Check("main menu confirm: with no question up, pad Y opens the search", KitProbe.FieldOpen(MainSearch));
            KitProbe.FeedKeys("", KeyCode.Escape); yield return Frames(3);

            // A click on Cancel.
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            KitProbe.AnswerConfirm(null, false); yield return Frames(2);
            Check("main menu confirm: Cancel (a click) does nothing", KitProbe.Confirm(null) == null && _cConfirmed == 0);

            // The arrow keys move to Yes, Enter presses it: the row acts once.
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            KitProbe.FeedKeys("", KeyCode.LeftArrow); yield return Frames(2);
            Check("main menu confirm: Left moves the cursor to Yes", KitProbe.ConfirmFocus(null) == "yes", KitProbe.ConfirmFocus(null));
            KitProbe.FeedKeys("", KeyCode.Return); yield return Frames(3);
            Check("main menu confirm: Enter on Yes acts once, the question goes and the window stays", _cConfirmed == 1 && KitProbe.Confirm(null) == null && w.Active, $"done {_cConfirmed}, active {w.Active}");

            // A click on Yes.
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            KitProbe.AnswerConfirm(null, true); yield return Frames(2);
            Check("main menu confirm: Yes (a click) acts", _cConfirmed == 2 && KitProbe.Confirm(null) == null);

            // A click in the frame the question opened is ignored (the press that opened it can't also answer it).
            KitProbe.Press(null, ConfirmRow);
            KitProbe.AnswerConfirm(null, true); yield return Frames(2);
            Check("main menu confirm: an answer in the same frame as the press is ignored", _cConfirmed == 2 && KitProbe.Confirm(null) == ConfirmQuestion, $"done {_cConfirmed}");
            KitProbe.AnswerConfirm(null, false); yield return Frames(2);

            // Closing the window with the question up acts on nothing.
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            w.Close(); yield return Frames(3);
            Check("main menu confirm: closing the window with the question up does nothing", _cConfirmed == 2 && !w.Active);

            yield return BackToMainPage047(mm, wc);   // as a player: the World page's Back
        }

        // ================================================================== in a world

        private void CustomPage047b(MenuPage p)
        {
            p.Info("ST custom page: a block of the mod's own UI between two rows");
            p.AddButton("ST Before", () => { });
            var row = p.AddCustom(_cKey, 120f, rt =>
            {
                _cCreates++;
                var back = rt.gameObject.AddComponent<Image>();
                back.color = new Color(0f, 0f, 0f, 0.15f);
                StButton(rt, "ST Custom A", 0f, 0.33f, () => _cClicksA++);
                StButton(rt, "ST Custom B", 0.33f, 0.66f, () => _cClicksB++);
                StButton(rt, "ST Custom C", 0.66f, 1f, () => { });
            }, rt => _cUpdates++);
            row.Help = "ST custom help";
            row.Enabled = !_cDisabled;
            p.AddCustom("st-canvas", 60f, rt =>
            {
                _cCanvasCreates++;
                var child = StGame.NewObject("ST nested canvas", typeof(RectTransform));
                child.transform.SetParent(rt, false);
                child.AddComponent<Canvas>();
                child.AddComponent<GraphicRaycaster>();
                var t = child.AddComponent<TextMeshProUGUI>();
                t.text = "ST no canvas here"; t.fontSize = 26f; t.color = Color.black;
            });
            p.AddButton("ST After", () => { });
        }

        private static string SelName047b(ModPlayer p) { var s = KitProbe.Selected(p); return s ? s.name : "none"; }

        private IEnumerator WindowChecks047b()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("phase B: a local player", false); yield break; }

            // ---- a single tab: no strip, the page takes its place; AddCustom ----
            var w = ModUI.OpenWindow(this, p1, "ST Custom window", CustomPage047b);
            yield return Frames(4);
            Check("single tab: the window opens", w.Active && KitProbe.Window(p1) == w);
            Check("single tab: no tab strip and no tab keys", KitProbe.TabStrip(p1) == "hidden" && KitProbe.TabKeys(p1) == "", $"strip {KitProbe.TabStrip(p1)}, keys '{KitProbe.TabKeys(p1)}'");
            Info("single tab: folded " + KitProbe.StripFolded(p1));
            var f1 = ScreenRect047b(KitProbe.Frame(p1));
            float gapSingle = f1.HasValue ? f1.Value.yMax - KitProbe.RowsTop(p1) : -1f;

            var rows = KitProbe.Rows(p1).ToList();
            var cr = rows.FirstOrDefault(r => r.Kind == "custom" && r.Label == "st-custom");
            Check("custom: the block is a row of kind custom, its key as label, between its neighbours",
                cr != null && rows.IndexOf(cr) > rows.FindIndex(r => r.Label == "ST Before") && rows.IndexOf(cr) < rows.FindIndex(r => r.Label == "ST After"),
                string.Join(" | ", rows.Select(r => r.ToString())));
            var block = KitProbe.CustomBlock(p1, "st-custom");
            Check("custom: create ran once with the block, update after it", _cCreates == 1 && _cUpdates >= 1 && block && block.Find("ST Custom A"), $"creates {_cCreates}, updates {_cUpdates}");
            int updates0 = _cUpdates;
            Check("custom: the block is as tall as asked (120)", cr?.Object && Mathf.Abs(((RectTransform)cr.Object.transform).rect.height - 120f) < 1f,
                cr?.Object ? ((RectTransform)cr.Object.transform).rect.height.ToString("0") : "no row");
            var cb = KitProbe.CustomBlock(p1, "st-canvas");
            Check("custom: a Canvas inside a block is removed (and its raycaster), its content stays", cb && cb.GetComponentsInChildren<Canvas>(true).Length == 0 && cb.GetComponentsInChildren<GraphicRaycaster>(true).Length == 0
                && cb.GetComponentInChildren<TextMeshProUGUI>(true) && KitProbe.CustomCanvasesRemoved > 0, $"removed {KitProbe.CustomCanvasesRemoved}");
            var sameCanvas = cb ? cb.GetComponentInParent<Canvas>() : null;
            Check("custom: the block draws in the window's own canvas", sameCanvas && block && block.GetComponentInParent<Canvas>() == sameCanvas);
            yield return Shot("047b-window-single-tab");

            // Rebuilds keep the block; update runs on each.
            w.Refresh(); yield return Frames(2);
            Check("custom: a rebuild keeps the block (create still once, update again)", _cCreates == 1 && _cUpdates > updates0 && KitProbe.CustomBlock(p1, "st-custom") == block, $"creates {_cCreates}, updates {updates0} -> {_cUpdates}");

            // The keys: up/down lead into and out of the block, left/right move along it, Enter presses the mod's button.
            KitProbe.Focus(p1, "ST Before"); yield return Frames(1);
            KitProbe.FeedKeys("", KeyCode.DownArrow); yield return Frames(2);
            Check("custom: Down from the row above goes to the block's first control", SelName047b(p1) == "ST Custom A", SelName047b(p1));
            Check("custom: the probe shows the block row focused", KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "st-custom")?.Focused == true);
            Check("custom: the block's help shows on the help line", KitProbe.Help(p1) == "ST custom help", KitProbe.Help(p1));
            KitProbe.FeedKeys("", KeyCode.RightArrow); yield return Frames(2);
            Check("custom: Right moves along the block", SelName047b(p1) == "ST Custom B", SelName047b(p1));
            int b0 = _cClicksB;
            KitProbe.FeedKeys("", KeyCode.Return); yield return Frames(2);
            Check("custom: Enter presses the mod's own button", _cClicksB == b0 + 1, $"{_cClicksB - b0} clicks");
            w.Refresh(); yield return Frames(2);
            Check("custom: a rebuild keeps the cursor on the same control in the block", SelName047b(p1) == "ST Custom B", SelName047b(p1));
            KitProbe.FeedKeys("", KeyCode.DownArrow); yield return Frames(2);
            Check("custom: Down from the block skips a block without controls to the next row", KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label == "ST After", SelName047b(p1));
            KitProbe.FeedKeys("", KeyCode.UpArrow); yield return Frames(2);
            Check("custom: Up from the row below goes back into the block", SelName047b(p1).StartsWith("ST Custom"), SelName047b(p1));
            int a0 = _cClicksA;
            KitProbe.Press(p1, "st-custom"); yield return Frames(1);
            Check("custom: a press on the row (the probe) reaches its first control", _cClicksA == a0 + 1);
            yield return Shot("047b-window-custom-focus");

            // Greyed: the cursor skips it. Another key: made again.
            _cDisabled = true; w.Refresh(); yield return Frames(2);
            KitProbe.Focus(p1, "ST Before"); yield return Frames(1);
            KitProbe.FeedKeys("", KeyCode.DownArrow); yield return Frames(2);
            var grey = KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "st-custom");
            Check("custom: Enabled false greys the block and the cursor skips it", grey != null && grey.Greyed && KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label == "ST After", SelName047b(p1));
            _cDisabled = false;
            _cKey = "st-custom-2"; w.Refresh(); yield return Frames(2);
            Check("custom: a new key makes the block again (create runs, the old one is gone)", _cCreates == 2 && !block && KitProbe.CustomBlock(p1, "st-custom-2"), $"creates {_cCreates}");
            _cKey = "st-custom";
            w.Close(); yield return Frames(3);

            // ---- tabs: the LB/RB (Q/E) keys beside the strip ----
            var tabs = new List<ModWindowTab> { new ModWindowTab("ST One", p => p.AddButton("ST Tab one", () => { })), new ModWindowTab("ST Two", p => p.AddButton("ST Tab two", () => { })), new ModWindowTab("ST Three", p => p.AddButton("ST Tab three", () => { })) };
            var wt = ModUI.OpenWindow(this, p1, "ST Tab keys", tabs);
            yield return Frames(4);
            Check("tab keys: a window with tabs shows its strip", KitProbe.TabStrip(p1) == "shown");
            var f2 = ScreenRect047b(KitProbe.Frame(p1));
            float gapTabs = f2.HasValue ? f2.Value.yMax - KitProbe.RowsTop(p1) : -1f;
            Check("single tab: the rows start higher without the strip (frame top to page top, single vs tabs)", gapSingle > 0f && gapTabs > 0f && gapTabs - gapSingle > 20f, $"single {gapSingle:0} px, tabs {gapTabs:0} px");
            KitProbe.ForcePad(false); yield return Frames(2);
            Check("tab keys: a keyboard player sees Q and E caps", KitProbe.TabKeys(p1) == "keys Q E", KitProbe.TabKeys(p1));
            yield return Shot("047b-tab-keys-keyboard");
            KitProbe.ForcePad(true); yield return Frames(2);
            string padKeys = KitProbe.TabKeys(p1);
            Check("tab keys: a pad player sees LB and RB (the pad's glyphs, or caps when it has none)", padKeys == "pad glyphs" || padKeys == "pad LB RB", padKeys);
            Info("tab keys with a pad: " + padKeys + "; hints: " + KitProbe.Hints(p1));
            if (padKeys != "pad glyphs") Skip("tab keys: the pad's own LB/RB glyphs on the strip", "needs a pad plugged in (the game has glyphs only for a pad's last use)");
            yield return Shot("047b-tab-keys-pad");
            KitProbe.ForcePad(null); yield return Frames(2);
            KitProbe.ClickTabKey(p1, 1); yield return Frames(2);
            Check("tab keys: a click on the right key goes to the next tab", KitProbe.Tab(p1) == 1, $"tab {KitProbe.Tab(p1)}");
            KitProbe.ClickTabKey(p1, -1); yield return Frames(2);
            KitProbe.ClickTabKey(p1, -1); yield return Frames(2);
            Check("tab keys: a click on the left key goes back, wrapping to the last", KitProbe.Tab(p1) == 2, $"tab {KitProbe.Tab(p1)}");
            Check("tab keys: the hints line still fits", KitProbe.HintsFit(p1), KitProbe.Hints(p1));
            Check("window: a page without Info lines has no text area", KitProbe.InfoHeight(p1) == "0 0", KitProbe.InfoHeight(p1));
            Check("window: a page without help has the hints line alone in the band", Near(KitProbe.BandHeight(p1), HintsBand, 4f), KitProbe.BandHeight(p1).ToString("0"));
            wt.Close(); yield return Frames(3);

            // ---- the Tab menu: a custom block there ----
            _cMenuCustom = true;
            if (_wsActive != null) _wsActive.Value = true;   // our mod on in this world, so the root lists its page
            yield return OpenMenu(p1);
            KitProbe.OpenEntry(p1, "Self-test menu"); yield return Frames(3);
            var mrows = KitProbe.Rows(p1).ToList();
            var mc = mrows.FirstOrDefault(r => r.Kind == "custom" && r.Label == "st-menu-custom");
            Check("tab menu custom: the block is drawn on the Tab menu, made once", mc != null && _cMenuCreates == 1, string.Join(" | ", mrows.Select(r => r.ToString())));
            int prev = mrows.IndexOf(mc) - 1;
            while (prev >= 0 && !(new[] { "button", "submenu", "toggle", "choice", "stepper" }.Contains(mrows[prev].Kind))) prev--;
            if (mc != null && prev >= 0)
            {
                KitProbe.Focus(p1, mrows[prev].Label); yield return Frames(1);
                KitProbe.FeedKeys("", KeyCode.DownArrow); yield return Frames(2);
                Check("tab menu custom: Down from the row above goes into the block", KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "st-menu-custom")?.Focused == true,
                    string.Join(" | ", KitProbe.Rows(p1).Select(r => r.ToString())));
                int ma = _cClicksA;
                KitProbe.FeedKeys("", KeyCode.Return); yield return Frames(2);
                Check("tab menu custom: Enter presses the mod's button there", _cClicksA == ma + 1);
                KitProbe.FeedKeys("", KeyCode.DownArrow); yield return Frames(2);
                Check("tab menu custom: Down leaves the block for the next row or Back", KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "st-menu-custom")?.Focused == false);
            }
            yield return Shot("047b-tab-menu-custom");
            _cMenuCustom = false;
            yield return CloseMenu(p1);
        }

        // ================================================================== the money HUD: single view and split-screen

        private static void ShowMoney047b(ModPlayer p, object handle, bool show)
        {
            try
            {
                var pc = p?.GameController as PlayerController;
                var gen = pc ? pc.GetPlayerBasedUI()?.GetUIGameplayCanvas()?.GetGenericCanvas() : null;
                if (!gen) return;
                if (show) gen.ShowMoney(StGame.Key(handle)); else gen.HideMoney(StGame.Key(handle));
            }
            catch (Exception e) { Info("money HUD: showing it failed: " + e.Message); }
        }

        /// <summary>Every player's window frame keeps clear of their money HUD (when the window reads one).</summary>
        private void HudClear047b(IList<ModPlayer> players, string what)
        {
            var parts = new List<string>();
            bool ok = true;
            int withHud = 0;
            foreach (var p in players)
            {
                var fr = ScreenRect047b(KitProbe.Frame(p));
                var hud = ScreenRect047b(KitProbe.MoneyHud(p));
                parts.Add($"frame {KitProbe.Frame(p)} hud '{KitProbe.MoneyHud(p)}' inset {KitProbe.HudInset(p)}");
                if (!fr.HasValue || !hud.HasValue) continue;
                withHud++;
                if (fr.Value.Overlaps(hud.Value)) ok = false;
            }
            Check($"money HUD: {what}: every window keeps clear of its player's money HUD", ok && withHud > 0, string.Join(" ; ", parts));
        }

        private const float HintsBand = 36f, FullBand = 68f;   // KitLayout: the hints line (30) + 6; with the help line (32) on top

        /// <summary>"height needed" from KitProbe.InfoHeight.</summary>
        private static bool InfoParts(string s, out float h, out float need)
        {
            h = need = -1f;
            var parts = (s ?? "").Split(' ');
            return parts.Length == 2 && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out h)
                && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out need);
        }

        private static float RowY(ModPlayer p, string label)
        {
            var o = KitProbe.Rows(p).FirstOrDefault(r => r.Label == label)?.Object;
            return o ? o.transform.position.y : float.NaN;
        }

        /// <summary>
        /// The owner's 0.4.6 notes: the text area as tall as its lines (none without them), no dark panel behind it, a small
        /// gap to the first row; the band's help line only on pages where a row has help.
        /// </summary>
        private IEnumerator TextAreaChecks047b()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("text area: a local player exists", false); yield break; }
            _cInfoPages = true;
            if (_wsActive != null) _wsActive.Value = true;
            yield return OpenMenu(p1);
            KitProbe.OpenEntry(p1, "Self-test menu"); yield return Frames(3);
            var heights = new Dictionary<string, float>();
            foreach (var page in InfoPages)
            {
                KitProbe.Focus(p1, page); KitProbe.Press(p1, page); yield return Frames(3);
                string ih = KitProbe.InfoHeight(p1), gap = KitProbe.InfoGap(p1);
                float band = KitProbe.BandHeight(p1);
                Info($"text area: '{page}': info {ih}, gap {gap}, band {band:0}, help '{KitProbe.Help(p1)}'");
                InfoParts(ih, out float h, out float need);
                heights[page] = h;
                if (page == "ST Info none")
                {
                    Check("text area: a page without Info lines has none (height 0)", ih == "0 0", ih);
                    yield return Shot("047b-info-none");
                }
                else
                {
                    Check($"text area: '{page}' is as tall as its lines", h > 0f && Mathf.Abs(h - need) <= 2f, ih);
                    Check($"text area: '{page}' leaves a small gap (about 10) to the first row", GapIn(gap, "button", 4f, 16f), gap);
                }
                if (page == "ST Help rows")
                {
                    Check("band: a page where rows have help keeps the help line", Near(band, FullBand, 4f), band.ToString("0"));
                    KitProbe.Focus(p1, "ST helped a"); yield return Frames(2);
                    float ya = RowY(p1, "ST plain b"), ba = KitProbe.BandHeight(p1);
                    string helpA = KitProbe.Help(p1);
                    yield return Shot("047b-help-rows");
                    KitProbe.Focus(p1, "ST plain b"); yield return Frames(2);
                    float yb = RowY(p1, "ST plain b"), bb = KitProbe.BandHeight(p1);
                    string helpB = KitProbe.Help(p1);
                    Check("band: the focused row's help shows, a row without shows none", helpA == "ST help for a" && string.IsNullOrEmpty(helpB), $"'{helpA}' / '{helpB}'");
                    Check("band: moving between rows with and without help keeps the band and the rows still", Near(ba, bb, 0.5f) && Near(ya, yb, 0.5f), $"band {ba:0}/{bb:0}, row y {ya:0.0}/{yb:0.0}");
                }
                else
                {
                    Check($"band: '{page}' (no row has help) is the hints line alone", Near(band, HintsBand, 4f), band.ToString("0"));
                    if (page == "ST Info one") yield return Shot("047b-info-one");
                    if (page == "ST Info three") yield return Shot("047b-info-three");
                }
                KitProbe.Back(p1); yield return Frames(3);
            }
            float one = heights.TryGetValue("ST Info one", out var o1) ? o1 : -1f, three = heights.TryGetValue("ST Info three", out var o3) ? o3 : -1f;
            Check("text area: three lines are two lines taller than one (no 2-line minimum)", one > 0f && three > one && Near(three - one, 2f * (one - 12f), 6f), $"one {one:0}, three {three:0}");
            _cInfoPages = false;
            yield return CloseMenu(p1);
            yield return new WaitForSecondsRealtime(0.6f);   // the Tab menu's panel slides out before the window's shot

            // A window: the same text area and band.
            var w = ModUI.OpenWindow(this, p1, "ST Info window", pg => { pg.Info("ST window info line"); pg.AddButton("ST window a", () => { }); });
            yield return Frames(4);
            string wih = KitProbe.InfoHeight(p1);
            InfoParts(wih, out float wh, out float wneed);
            Check("window: the text area is as tall as its one line", wh > 0f && Mathf.Abs(wh - wneed) <= 2f && Near(wh, one, 2f), $"{wih} (Tab menu one line {one:0})");
            Check("window: a small gap to the first row", GapIn(KitProbe.InfoGap(p1), "button", 4f, 16f), KitProbe.InfoGap(p1));
            Check("window: no help on the page, the hints line alone", Near(KitProbe.BandHeight(p1), HintsBand, 4f), KitProbe.BandHeight(p1).ToString("0"));
            yield return Shot("047b-window-info-one");
            w.Close(); yield return Frames(3);
        }

        private IEnumerator HudChecks047b()
        {
            var handle = new object();
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) yield break;
            ShowMoney047b(p1, handle, true);
            var w1 = ModUI.OpenWindow(this, p1, "ST Docked", p => { p.AddButton("ST Docked row", () => { }); }, null, new ModWindowOptions { Placement = ModWindowPlacement.DockedRight });
            yield return Frames(6);
            HudClear047b(new[] { p1 }, "single view, docked");
            yield return Shot("047b-docked-single-money");
            w1.Close();
            ShowMoney047b(p1, handle, false);
            yield return Frames(3);

            foreach (int n in new[] { 2, 4 })
            {
                bool joined = true;
                while (LocalPcs().Count < n && joined)
                {
                    var r = new Outcome();
                    yield return JoinLocalPlayer(r);
                    joined = r.Ok;
                }
                if (!joined) { Check($"money HUD: local players join ({LocalPcs().Count} of {n})", false); break; }
                var players = Net.LocalPlayers.ToList();
                foreach (var p in players) ShowMoney047b(p, handle, true);
                var wins = players.Select((p, i) => ModUI.OpenWindow(this, p, "ST Docked " + (i + 1),
                    i == 0 ? new[] { new ModWindowTab("ST Only", q => q.AddButton("ST Docked row", () => { })) } : new[] { new ModWindowTab("ST One", q => q.AddButton("ST Docked row", () => { })), new ModWindowTab("ST Two", q => q.AddButton("ST Two row", () => { })) },
                    null, new ModWindowOptions { Placement = n == 4 && i == 2 ? ModWindowPlacement.Centered : ModWindowPlacement.DockedRight })).ToList();
                yield return Frames(8);
                Check($"money HUD: every player's window opens ({n} players)", wins.All(x => x.Active));
                HudClear047b(players, $"{n}-way split");
                Check($"money HUD: every hints line fits ({n} players)", players.All(p => KitProbe.HintsFit(p)), string.Join(" | ", players.Select(p => KitProbe.Hints(p))));
                yield return Shot($"047b-split-{n}-docked");
                foreach (var x in wins) x.Close();
                foreach (var p in players) ShowMoney047b(p, handle, false);
                yield return Frames(3);
            }
            yield return DropJoinedPlayers();
        }
    

        // ================================================================== review fixes (0.4.7 phase B)

        private int _rvCount = 35;
        private bool _rvGrid;
        private readonly List<string> _rvMade = new List<string>();

        private static void Mark047b(RectTransform rt, string name) { var go = StGame.NewObject(name, typeof(RectTransform)); go.transform.SetParent(rt, false); }

        private void ReviewPage047b(MenuPage p)
        {
            p.AddCustom("st-same", 60f, rt => { _rvMade.Add("root"); Mark047b(rt, "ST made root"); });
            p.AddSubMenu("ST Rv sub", s => s.AddCustom("st-same", 60f, rt => { _rvMade.Add("sub"); Mark047b(rt, "ST made sub"); }));
            if (_rvGrid) p.AddGrid(SpikeItems047b(6, "ST Cell "), null);
            p.AddList(SpikeItems047b(_rvCount, "ST Rv "), null);
        }

        private void ReviewScrollPage047b(MenuPage p)
        {
            for (int i = 0; i < 24; i++) p.AddButton("ST Above " + i, () => { });
            p.AddList(SpikeItems047b(300, "ST Far "), null);
        }

        private IEnumerator ReviewChecks047b()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("review: a local player", false); yield break; }
            _rvCount = 35; _rvGrid = false; _rvMade.Clear();
            var w = ModUI.OpenWindow(this, p1, "ST Review", ReviewPage047b);
            yield return Frames(4);

            // A saved search goes with the list's field.
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            yield return Type047b("0001", KeyCode.Return);
            Check("review search: a 35-item list filters", KitProbe.List(p1)?.Query == "0001" && KitProbe.List(p1)?.Shown == 1, KitProbe.List(p1)?.ToString());
            _rvCount = 25; w.Refresh(); yield return Frames(3);
            var L = KitProbe.List(p1);
            Check("review search: the list down to 25 (no field) shows every item, unfiltered", L?.Query == "" && L.Shown == 25 && !KitProbe.Rows(p1).Any(r => r.Kind == "search"), L?.ToString());
            _rvCount = 35; w.Refresh(); yield return Frames(3);
            L = KitProbe.List(p1);
            Check("review search: back to 35, the field is empty (the old search was dropped)", L?.Query == "" && L.Shown == 35 && KitProbe.Rows(p1).Any(r => r.Kind == "search"), L?.ToString());
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            yield return Type047b("0002", KeyCode.Return);
            _rvGrid = true; w.Refresh(); yield return Frames(3);
            var g = KitProbe.List(p1, 0); L = KitProbe.List(p1, 1);
            Check("review search: a grid added before the list doesn't take the list's search", g?.Grid == true && L?.Query == "0002" && L.Shown == 1, $"grid {g}; list {L}");
            _rvGrid = false;

            // AddCustom: the same key on another page is another block.
            int roots = _rvMade.Count(x => x == "root");
            KitProbe.Press(p1, "ST Rv sub"); yield return Frames(3);
            var sb = KitProbe.CustomBlock(p1, "st-same");
            Check("review custom: the same key on a sub-page runs its own create", KitProbe.Depth(p1) == 2 && _rvMade.Contains("sub") && sb && sb.Find("ST made sub") && !sb.Find("ST made root"),
                $"depth {KitProbe.Depth(p1)}, made {string.Join(",", _rvMade)}");
            KitProbe.Back(p1); yield return Frames(3);
            var rb = KitProbe.CustomBlock(p1, "st-same");
            Check("review custom: back on the first page, its own block again", rb && rb.Find("ST made root") && !rb.Find("ST made sub") && _rvMade.Count(x => x == "root") == roots + 1,
                $"made {string.Join(",", _rvMade)}");
            w.Close(); yield return Frames(3);

            // A keystroke in a search far down the page keeps the field in view.
            var ws = ModUI.OpenWindow(this, p1, "ST Review scroll", ReviewScrollPage047b);
            yield return Frames(4);
            KitProbe.Focus(p1, "Search"); yield return Frames(2);
            KitProbe.Press(p1, "Search"); yield return Frames(1);
            yield return Type047b("0001");
            bool inView = SearchInFrame047b(p1, out var where);
            Check("review scroll: typing in a search below the fold keeps the field on screen", KitProbe.List(p1)?.Shown == 1 && inView, $"{KitProbe.List(p1)}; {where}");
            yield return Shot("047b-review-search-scroll");
            yield return Type047b("", KeyCode.Escape);
            ws.Close(); yield return Frames(3);
        }
    }
}
