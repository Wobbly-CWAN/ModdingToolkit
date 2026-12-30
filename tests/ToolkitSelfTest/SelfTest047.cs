// ToolkitSelfTest: checks for ModdingToolkit 0.4.7 phase A (knowledge/ui-kit.md, section 0 and "Windows (0.4.7)"): the custom
// game window on the main menu's World page (ModHostSetup: sections, validate, Start → the slot picker, BeforeHost, Current),
// and ModUI.OpenWindow with tabs, the new rows (checkbox, slider, input, list), sub-pages and Back, stacking, the ends, and
// screenshots in single, docked, 2-way and 4-way split. Rows are read and driven through KitProbe.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string HostTitle = "ST Host rules";
        private string _hReason, _hName = "ST server";
        private bool _hFriendly, _bhCancel;
        private float _hMax = 4f;
        private int _hSetMax, _bhCalls, _bhSlot = -99, _hSectionBuilds;
        private Action<ModHostContext> _bhHandler;
        private bool _bhSawCurrent;

        private bool _wCheck; private float _wSlide = 1f; private int _wSlideSets; private string _wText = "", _wNum = "5";
        private string _wSubText = "";
        private bool _wInputBefore, _wCursorBefore;

        /// <summary>The open Tab menu's canvas group takes input and shows (or there's no group: nothing muted it).</summary>
        private static bool MenuGroupLive047()
        {
            var c = UnityEngine.Object.FindObjectsOfType<UIPlayerBasedSandBoxMenuCanvas>().FirstOrDefault(x => x && x.gameObject.activeInHierarchy);
            var g = c ? c.GetComponent<CanvasGroup>() : null;
            return c && (!g || (g.interactable && g.blocksRaycasts && g.alpha > 0.99f));
        }

        private static string MenuGroupText047()
        {
            var c = UnityEngine.Object.FindObjectsOfType<UIPlayerBasedSandBoxMenuCanvas>().FirstOrDefault(x => x && x.gameObject.activeInHierarchy);
            var g = c ? c.GetComponent<CanvasGroup>() : null;
            return !c ? "no menu canvas" : !g ? "no group" : $"interactable {g.interactable}, raycasts {g.blocksRaycasts}, alpha {g.alpha}";
        }
        private int _wBuilds, _wListBuilds, _wPicks, _wDone, _w2Builds; private ModWindowEnd _wHow; private MenuListItem _wPicked;
        private ModWindow _wSeenWindow; private ModPlayer _wSeenPlayer;
        private readonly List<MenuListItem> _wItems = new List<MenuListItem>();

        private void Awake047()
        {
            Reg("ModHostSetup.AddSection", () => ModHostSetup.AddSection(this, HostTitle, BuildHostSection, () => _hReason));
            _bhHandler = ctx => { _bhCalls++; _bhSlot = ctx.Slot; _bhSawCurrent = ModHostSetup.Current == ctx; if (_bhCancel) ctx.Cancel("ST cancelled"); };
            Reg("ModHostSetup.BeforeHost", () => ModHostSetup.BeforeHost += _bhHandler);
            for (int i = 1; i <= 6; i++)
            {
                var it = new MenuListItem("ST Player " + i) { Key = "id" + i, Value = i == 2 ? "" : i + " ms", Owned = i == 2, Help = "ST item help " + i };
                it.Columns.Add(i % 2 == 0 ? "Steam" : "Epic");
                it.Columns.Add((10 * i) + " ms");
                if (i == 3) it.Locked = true;
                if (i == 4) it.Checked = false;
                if (i == 5) it.SubPage = sp => { sp.Info("ST sub of 5"); sp.AddButton("ST Kick 5", () => _wPicks += 100); };
                if (i == 6) { it.Selected = true; it.Badge = "Guest"; }
                _wItems.Add(it);
            }
        }

        private void BuildHostSection(MenuPage p)
        {
            _hSectionBuilds++;
            p.AddCheckbox("ST Friendly fire", () => _hFriendly, v => _hFriendly = v);
            p.AddSlider("ST Max players", () => _hMax, v => { _hMax = v; _hSetMax++; }, 1f, 2f, 16f, "0");
            p.AddInput("ST Server name", () => _hName, t => _hName = t, new MenuInputOptions { MaxLength = 24, Placeholder = "ST name", Validate = t => t.Trim().Length == 0 ? "ST a name is needed" : null });
        }

        // ================================================================== main menu: the custom game window

        /// <summary>The World page's tree, two levels below each layout parent: names, active, positions, sizes, layout groups.</summary>
        private static string DumpColumn047(Transform t, int depth = 0)
        {
            if (!t || depth > 6) return "";
            var rt = t as RectTransform;
            var sb = new System.Text.StringBuilder();
            sb.Append("\n" + new string(' ', depth * 2) + t.name + (t.gameObject.activeSelf ? "" : " (off)"));
            if (rt) sb.Append($" pos {rt.anchoredPosition} size {rt.rect.width:0}x{rt.rect.height:0} anchors {rt.anchorMin}-{rt.anchorMax} pivot {rt.pivot}");
            var lg = t.GetComponent<UnityEngine.UI.HorizontalOrVerticalLayoutGroup>();
            if (lg) sb.Append($" [{lg.GetType().Name} spacing {lg.spacing} pad {lg.padding.top}/{lg.padding.bottom} align {lg.childAlignment} ctrlH {lg.childControlHeight} expandH {lg.childForceExpandHeight} reverse {lg.reverseArrangement}]");
            var csf = t.GetComponent<UnityEngine.UI.ContentSizeFitter>();
            if (csf) sb.Append($" [fitter {csf.horizontalFit}/{csf.verticalFit}]");
            var le = t.GetComponent<UnityEngine.UI.LayoutElement>();
            if (le) sb.Append($" [element ignore {le.ignoreLayout} minH {le.minHeight} prefH {le.preferredHeight}]");
            var img = t.GetComponent<UnityEngine.UI.Image>();
            if (img) sb.Append($" [image {(img.sprite ? img.sprite.name : "none")} on {img.enabled}]");
            var b = t.GetComponent<UnityEngine.UI.Button>();
            if (b) sb.Append(" [button " + string.Join(",", Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Select(i => b.onClick.GetPersistentMethodName(i))) + "]");
            if (t.name.Contains("(ModdingToolkit)") || (t.parent && t.parent.name.Contains("(ModdingToolkit)")) || t.name == "Tutorial" || (t.parent && t.parent.name == "Tutorial")) sb.Append(" {" + string.Join(",", t.GetComponents<Component>().Where(c => c).Select(c => c.GetType().Name)) + "}");
            var tx = t.GetComponent<TMPro.TMP_Text>();
            if (tx) sb.Append($" [text '{tx.text}']");
            foreach (Transform c in t) sb.Append(DumpColumn047(c, depth + 1));
            return sb.ToString();
        }

        private IEnumerator HostSetupChecks047()
        {
            Check("custom game: ModHostSetup.Available on this game", ModHostSetup.Available);
            Check("custom game: no custom session on the main menu at start", ModHostSetup.Current == null && !ModHostSetup.IsCustomSession);
            var wc = UnityEngine.Object.FindObjectsOfType<UIMainMenuWorldCanvas>(true).FirstOrDefault(c => c);
            Check("custom game: the World page (UIMainMenuWorldCanvas) is there", wc);
            if (!wc || !ModHostSetup.Available) yield break;
            var mm = UnityEngine.Object.FindObjectsOfType<UIMainMenu>(true).FirstOrDefault(m => m);
            bool mmShown = mm && mm.gameObject.activeInHierarchy;
            // Go to the World page as the player does (the main page's Play World: the camera moves, the pages swap).
            bool navigated = false;
            if (mm && mmShown)
            {
                mm.OnPlayButtonClicked();
                float t0 = Time.unscaledTime;
                while (Time.unscaledTime - t0 < 8f && !wc.IsShowing()) yield return null;
                navigated = wc.IsShowing();
                yield return Wait(2f);   // the camera move and the fades
            }
            if (!navigated) { Info("custom game: Play World didn't bring the World page; showing it directly"); wc.Show(); yield return Frames(3); }
            Check("custom game: the World page shows a \"Custom Game\" button once a section is registered", KitProbe.HostSetupButtonShown);
            var clone = wc.GetComponentsInChildren<UnityEngine.UI.Button>(true).FirstOrDefault(b => b.name.EndsWith("(ModdingToolkit)"));
            Transform cloneUnit = clone ? clone.transform : null;
            while (cloneUnit && cloneUnit.parent && !cloneUnit.name.EndsWith("(ModdingToolkit)")) cloneUnit = cloneUnit.parent;
            if (!cloneUnit && clone) cloneUnit = clone.transform;
            Info("custom game: World page layout with the button: " + DumpColumn047(wc.transform));
            yield return Frames(2);
            string cloneLabel = clone ? clone.GetComponentInChildren<TMPro.TMP_Text>(true)?.text : null;
            Check("custom game: the button reads \"Custom Game\"", cloneLabel == "Custom Game", cloneLabel);
            var cloneRt = cloneUnit as RectTransform;
            var screen = cloneUnit && cloneUnit.parent ? cloneUnit.parent.GetComponent<UnityEngine.UI.VerticalLayoutGroup>() : null;
            Check("custom game: the button is a row of the World page's column (not inside another button's row)", screen, cloneUnit ? cloneUnit.parent?.name : "no button");
            if (cloneRt && screen)
            {
                // Every row of the column stays inside the page, and none overlaps the next.
                Vector3[] corners;
                var rects = new List<Rect>();
                foreach (Transform c in screen.transform)
                {
                    if (!c.gameObject.activeInHierarchy) continue;
                    corners = StGame.Corners((RectTransform)c);
                    rects.Add(new Rect(corners[0].x, corners[0].y, corners[2].x - corners[0].x, corners[2].y - corners[0].y));
                }
                corners = StGame.Corners((RectTransform)wc.transform);
                float pageBottom = corners[0].y, pageTop = corners[2].y;
                bool inside = rects.All(r => r.yMin >= pageBottom - 0.5f && r.yMax <= pageTop + 0.5f);
                bool apart = true;
                for (int i = 1; i < rects.Count; i++) if (rects[i].yMax > rects[i - 1].yMin + 0.5f) apart = false;
                Check("custom game: the World page's column stays inside the page with the button, its rows apart", inside && apart,
                    string.Join(" ", rects.Select(r => $"[{r.yMin:0}..{r.yMax:0}]")) + $" page {pageBottom:0}..{pageTop:0}");
            }
            if (cloneUnit)
            {
                cloneUnit.gameObject.SetActive(false);
                yield return Frames(3);
                Info("custom game: World page layout without it: " + DumpColumn047(wc.transform));
                yield return Shot("047-world-page-vanilla");
                cloneUnit.gameObject.SetActive(true);
                yield return Frames(3);
            }
            var host = wc.GetComponentsInChildren<UnityEngine.UI.Button>(true).FirstOrDefault(b => !b.name.EndsWith("(ModdingToolkit)") && Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i => b.onClick.GetPersistentMethodName(i) == "OnHostButtonClicked"));
            Check("custom game: the game's Host button is still there, active, with its own handler", host && host.gameObject.activeInHierarchy);
            yield return Shot("047-world-page");

            // The window.
            int builds0 = _hSectionBuilds;
            Check("custom game: the button can be pressed (the window's own checks follow)", KitProbe.PressHostSetupButton());
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(3);
            var w = KitProbe.Window(null);
            Check("custom game: a main-menu window titled \"Custom Multiplayer Game\" is open", w != null && w.Active && w.Title == "Custom Multiplayer Game" && w.Player == null, $"{w?.Title} active {w?.Active}");
            Check("custom game: the World page hides while the window shows", !wc.gameObject.activeInHierarchy || !wc.IsShowing());
            var rows = KitProbe.Rows(null);
            Check("custom game: the section's header and rows are drawn, then Start", rows.Any(r => r.Kind == "header" && r.Label == HostTitle) && rows.Any(r => r.Kind == "checkbox" && r.Label == "ST Friendly fire")
                && rows.Any(r => r.Kind == "slider" && r.Label == "ST Max players") && rows.Any(r => r.Kind == "input" && r.Label == "ST Server name") && rows.Any(r => r.Kind == "footer" && r.Label == "Start"),
                string.Join(" | ", rows.Select(r => r.ToString())));
            Check("custom game: the section's build ran with no player (the main menu)", _hSectionBuilds > builds0);
            Check("custom game: Start is enabled while the sections are valid", rows.FirstOrDefault(r => r.Label == "Start")?.Enabled == true);
            yield return FooterChecks047c(rows);
            yield return Shot("047-host-window");

            // Rows on the main menu (no player): checkbox, input, slider.
            _hFriendly = false;
            KitProbe.Press(null, "ST Friendly fire"); yield return Frames(2);
            Check("custom game: a click on the checkbox row flips it (main menu, no player)", _hFriendly && KitProbe.Rows(null).FirstOrDefault(r => r.Label == "ST Friendly fire")?.Checked == true);
            string err = KitProbe.Type(null, "ST Server name", "ST Island party");
            Check("custom game: typing into the input row sets it", err == null && _hName == "ST Island party", $"err {err}, name '{_hName}'");
            err = KitProbe.Type(null, "ST Server name", "   ");
            Check("custom game: an input Validate refuses (the reason comes back, the value stays)", err == "ST a name is needed" && _hName == "ST Island party", $"err {err}, name '{_hName}'");
            _hSetMax = 0;
            KitProbe.Slide(null, "ST Max players", 7.4f);
            yield return Frames(1);
            Check("custom game: a slider previews while held (no write yet)", _hSetMax == 0, $"{_hSetMax} writes");
            yield return Frames(4);
            Check("custom game: a slider commits once, snapped to its step, on release", _hSetMax == 1 && Mathf.Approximately(_hMax, 7f), $"{_hSetMax} writes, value {_hMax}");

            // Validate: a reason shows and Start is off.
            _hReason = "ST two names clash";
            yield return Wait(0.5f);
            rows = KitProbe.Rows(null);
            var start = rows.FirstOrDefault(r => r.Label == "Start");
            Check("custom game: a section's validate reason shows on the window", rows.Any(r => r.Label == "ST two names clash"), string.Join(" | ", rows.Select(r => r.Label)));
            Check("custom game: Start is off while there's a reason", start != null && !start.Enabled);
            int picker0 = KitProbe.HostSetupPickerOpened;
            KitProbe.Press(null, "Start"); yield return Frames(2);
            Check("custom game: pressing a disabled Start does nothing", KitProbe.HostSetupPickerOpened == picker0 && KitProbe.Window(null) != null);
            yield return Shot("047-host-window-reason");
            _hReason = null;
            yield return Wait(0.5f);
            Check("custom game: Start comes back on once the reason clears", KitProbe.Rows(null).FirstOrDefault(r => r.Label == "Start")?.Enabled == true);

            // B (Back) closes it, back to the World page; nothing applied.
            KitProbe.Back(null); yield return Frames(3);
            Check("custom game: Back closes the window (How = ClosedByPlayer) and the World page shows again", !w.Active && w.How == ModWindowEnd.ClosedByPlayer && wc.IsShowing(), $"{w.How}");
            Check("custom game: closing the window runs no BeforeHost and starts no session", _bhCalls == 0 && ModHostSetup.Current == null);

            // Start → the slot picker; backing out of it applies nothing.
            KitProbe.PressHostSetupButton();
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(2);
            KitProbe.Press(null, "Start");
            yield return Frames(2);
            var picker = UnitySingleton<UISaveSystemCanvas>.Instance;
            var load = picker ? picker.saveSystemLoad : null;
            yield return WaitFor(() => load && load.IsShowing(), 8f);
            CheckMenu("custom game: Start closes the window and opens the game's save slot picker", KitProbe.Window(null) == null && KitProbe.HostSetupPickerOpened == picker0 + 1 && load && load.IsShowing(),
                $"window {KitProbe.Window(null) != null}, picker calls {KitProbe.HostSetupPickerOpened - picker0}, showing {load && load.IsShowing()}");
            Check("custom game: BeforeHost hasn't run while the picker shows", _bhCalls == 0 && ModHostSetup.Current == null);
            yield return Shot("047-slot-picker");
            if (load && load.backButton) load.backButton.onClick.Invoke();
            yield return WaitFor(() => !load || !load.IsShowing(), 5f);
            yield return Frames(3);
            Check("custom game: backing out of the picker applies nothing (no BeforeHost, no session)", _bhCalls == 0 && ModHostSetup.Current == null && (!load || !load.IsShowing()));

            // The picker's callback, without hosting (the seam): cancel, then go.
            _bhCancel = true;
            bool hosted = KitProbe.HostSetupSlotChosenNoPlay();
            Check("custom game: a BeforeHost Cancel stops the hosting (no session)", !hosted && _bhCalls == 1 && ModHostSetup.Current == null, $"hosted {hosted}, calls {_bhCalls}");
            _bhCancel = false;
            hosted = KitProbe.HostSetupSlotChosenNoPlay();
            var cur = ModHostSetup.Current;
            Check("custom game: after BeforeHost, Current is set and IsCustomSession is true", hosted && _bhCalls == 2 && cur != null && ModHostSetup.IsCustomSession && !cur.Cancelled && cur.CancelReason == null,
                $"hosted {hosted}, calls {_bhCalls}");
            Check("custom game: the context carries the active save slot", cur != null && cur.Slot == _bhSlot && cur.Slot >= 0 && cur.Slot <= 5, $"slot {cur?.Slot}, player slot {cur?.PlayerSlot}");
            var probeCtx = cur;
            Check("custom game: Cancel on a context sets Cancelled and its reason once", Probe(() => { probeCtx.Cancel("ST late"); probeCtx.Cancel("ST later"); return probeCtx.Cancelled && probeCtx.CancelReason == "ST late"; }));
            ModHostSetup.BeforeHost -= _bhHandler;
            ModHostSetup.BeforeHost += _bhHandler;
            Check("custom game: Current is already the context while BeforeHost runs", _bhSawCurrent);

            // A hosting that never happened (the game's Play returned early): the World page shows again on the main menu.
            wc.Show(); yield return Frames(2);
            Check("custom game: the World page showing again before the main menu was left clears Current", ModHostSetup.Current == null && !ModHostSetup.IsCustomSession);
            KitProbe.HostSetupSlotChosenNoPlay();   // set again, for the world check that the kit's own Play clears it

            yield return BackToMainPage047(mm, wc);   // as a player: the World page's Back
            Info("custom game: the kit's own offline Play next must clear Current (checked in the world)");
        }

        private static bool Probe(Func<bool> f)
        {
            try { return f(); } catch { return false; }
        }

        // ================================================================== in a world: ModUI.OpenWindow

        private void WindowRowsTab(MenuPage p)
        {
            _wBuilds++;
            _wSeenWindow = p.Window; _wSeenPlayer = p.Player;
            p.Info("ST window info line");
            p.AddHeader("ST Window header");
            p.AddButton("ST Window button", () => _wPicks++).Help = "ST window button help";
            p.AddCheckbox("ST Window checkbox", () => _wCheck, v => _wCheck = v);
            p.AddSlider("ST Window slider", () => _wSlide, v => { _wSlide = v; _wSlideSets++; }, 0.5f, 0f, 5f, "0.0", " x");
            p.AddInput("ST Window text", () => _wText, t => _wText = t, new MenuInputOptions { Placeholder = "ST type here", Validate = t => t == "bad" ? "ST not that" : null });
            p.AddInput("ST Window number", () => _wNum, t => _wNum = t, new MenuInputOptions { NumbersOnly = true, MaxLength = 3 });
            p.AddToggle("ST Window toggle", () => _wCheck, v => _wCheck = v);
            p.AddSubMenu("ST Window sub", s => { s.AddButton("ST Window sub button", () => _wPicks += 10); s.AddInput("ST Window sub text", () => _wSubText, t => _wSubText = t); });
            p.AddGamePage("ST Window game page", pl => null);
        }

        private void WindowListTab(MenuPage p)
        {
            _wListBuilds++;
            var opt = new MenuListOptions { Empty = "ST nobody" };
            opt.Columns.Add("Platform"); opt.Columns.Add("Ping");
            p.AddList(_wItems, it => { _wPicked = it; _wPicks++; }, opt);
        }

        private IEnumerator WindowChecks047()
        {
            Check("custom session: the kit's own (offline) Play cleared ModHostSetup.Current", ModHostSetup.Current == null && !ModHostSetup.IsCustomSession);
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("windows: a local player", false); yield break; }
            Check("windows: ModNotify.IsTyping is false with nothing typed", !ModNotify.IsTyping);

            // Can't open: no player, no build.
            int nsDone = 0; ModWindowEnd nsHow = ModWindowEnd.Failed;
            var bad = ModUI.OpenWindow(this, null, "ST none", p => { }, x => { nsDone++; nsHow = x.How; });
            Check("windows: OpenWindow without a player returns an inactive window (NotShown, Error) and runs done once", bad != null && !bad.Active && bad.How == ModWindowEnd.NotShown && !string.IsNullOrEmpty(bad.Error) && nsDone == 1 && nsHow == ModWindowEnd.NotShown, bad?.Error);
            var bad2 = ModUI.OpenWindow(this, p1, "ST none", (Action<MenuPage>)null);
            Check("windows: OpenWindow without a build is NotShown", bad2 != null && !bad2.Active && bad2.How == ModWindowEnd.NotShown);

            var tabs = new List<ModWindowTab> { new ModWindowTab("ST Rows", WindowRowsTab), new ModWindowTab("ST List", WindowListTab, _iconPng), new ModWindowTab("ST Empty", p => p.AddList(new List<MenuListItem>(), null, new MenuListOptions { Empty = "ST nobody" })) };
            Check("windows: ModWindowTab keeps its title, build and icon", tabs[1].Title == "ST List" && tabs[1].Build != null && tabs[1].Icon == _iconPng);
            _wDone = 0;
            var imBefore = (p1.GameController as PlayerController)?.GetPlayerControllerInputManager();
            _wInputBefore = imBefore != null && imBefore.IsGameplayInputEnabled(); _wCursorBefore = imBefore != null && imBefore.IsCursorVisible();
            var w = ModUI.OpenWindow(this, p1, "ST Window", tabs, x => { _wDone++; _wHow = x.How; }, new ModWindowOptions { Size = ModWindowSize.Large });
            yield return Frames(3);
            Check("windows: OpenWindow with tabs opens an active window for the player", w.Active && w.How == ModWindowEnd.Failed && w.Error == null && w.Mod == this && w.Player == p1 && KitProbe.Window(p1) == w,
                $"active {w.Active}, how {w.How}, error {w.Error}");
            Check("windows: the page's Window and Player are the window's", _wSeenWindow == w && _wSeenPlayer == p1);
            Check("windows: it opens on tab 0", w.Tab == 0 && KitProbe.Tab(p1) == 0);
            var rows = KitProbe.Rows(p1);
            Check("windows: the tab's rows are drawn (info, header, button, checkbox, slider, input, toggle, submenu, gamepage)",
                new[] { "info", "header", "button", "checkbox", "slider", "input", "toggle", "submenu", "gamepage" }.All(k => rows.Any(r => r.Kind == k)), string.Join(" | ", rows.Select(r => r.Kind + ":" + r.Label)));
            var gpRow = rows.FirstOrDefault(r => r.Label == "ST Window game page");
            Check("windows: a game page row is greyed in a window", gpRow?.Greyed == true && gpRow?.Enabled == false, gpRow == null ? "no row" : $"enabled {gpRow.Enabled}, greyed {gpRow.Greyed}");
            Check("windows: the input row shows its placeholder when empty", rows.FirstOrDefault(r => r.Label == "ST Window text")?.Value == "");
            Check("windows: the hints line fits and names the tabs", KitProbe.HintsFit(p1) && (KitProbe.Hints(p1) ?? "").Contains("Tabs"), KitProbe.Hints(p1));
            KitProbe.Focus(p1, "ST Window button"); yield return Frames(2);
            Check("windows: the help line shows the focused row's help", KitProbe.Help(p1) == "ST window button help", KitProbe.Help(p1));
            yield return Shot("047-window-single");

            // Rows.
            int picks0 = _wPicks;
            KitProbe.Press(p1, "ST Window button"); yield return Frames(1);
            Check("windows: a button row runs its click", _wPicks == picks0 + 1);
            _wCheck = false;
            KitProbe.Press(p1, "ST Window checkbox"); yield return Frames(1);
            Check("windows: a checkbox row flips on a press and shows it", _wCheck && KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Window checkbox")?.Checked == true);
            _wSlideSets = 0;
            KitProbe.Slide(p1, "ST Window slider", 2.6f);
            yield return Frames(1);
            Check("windows: a held slider shows the snapped value and writes nothing yet", _wSlideSets == 0 && KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Window slider")?.Value == "2.5 x",
                $"{_wSlideSets} writes, shows {KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Window slider")?.Value}");
            yield return Frames(4);
            Check("windows: the slider commits once on release, on its step", _wSlideSets == 1 && Mathf.Approximately(_wSlide, 2.5f), $"{_wSlideSets} writes, {_wSlide}");
            KitProbe.Move(p1, "ST Window slider", 1);
            yield return Frames(5);
            Check("windows: left/right steps a slider by its step (one write)", _wSlideSets == 2 && Mathf.Approximately(_wSlide, 3f), $"{_wSlideSets} writes, {_wSlide}");
            string err = KitProbe.Type(p1, "ST Window text", "hello");
            Check("windows: typing into an input row sets it", err == null && _wText == "hello", $"{err} '{_wText}'");
            err = KitProbe.Type(p1, "ST Window text", "bad");
            Check("windows: Validate's reason comes back and the value stays", err == "ST not that" && _wText == "hello", $"{err} '{_wText}'");
            err = KitProbe.Type(p1, "ST Window number", "12x34");
            Check("windows: NumbersOnly drops letters and MaxLength cuts", err == null && _wNum == "123", $"{err} '{_wNum}'");
            Check("windows: ModNotify.IsTyping is false once typing ended", !ModNotify.IsTyping);

            // The real key path (KitField.Tick, then KitKeys in the same frame): a press opens the field, keys type, Enter keeps
            // the text once and doesn't press the row again; Esc drops it and doesn't also go back; a pad's B ends it.
            KitProbe.Press(p1, "ST Window text"); yield return Frames(1);
            Check("windows: a press opens the input row's field on the keys", KitProbe.FieldOpen("ST Window text"));
            KitProbe.FeedKeys("\b\b\b\b\bkeys"); yield return null;
            KitProbe.FeedKeys("", KeyCode.Return); yield return Frames(3);
            Check("windows: typed keys and Enter set the text once, and Enter doesn't reopen the field or act again", _wText == "keys" && !KitProbe.FieldOpen("ST Window text") && w.Active && KitProbe.Depth(p1) == 1,
                $"'{_wText}', open {KitProbe.FieldOpen("ST Window text")}, active {w.Active}, depth {KitProbe.Depth(p1)}");
            KitProbe.Press(p1, "ST Window sub"); yield return Frames(2);
            KitProbe.Press(p1, "ST Window sub text"); yield return Frames(1);
            KitProbe.FeedKeys("zz", KeyCode.Escape); yield return Frames(3);
            Check("windows: Esc drops the field's text and only closes the field (the page stays)", !KitProbe.FieldOpen("ST Window sub text") && w.Active && KitProbe.Depth(p1) == 2 && _wSubText == "",
                $"open {KitProbe.FieldOpen("ST Window sub text")}, depth {KitProbe.Depth(p1)}, text '{_wSubText}'");
            KitProbe.Press(p1, "ST Window sub text"); yield return Frames(1);
            KitProbe.FeedPad(p1, "B"); yield return Frames(3);
            Check("windows: a pad's B ends a field typed on the keys (and only that)", !KitProbe.FieldOpen("ST Window sub text") && w.Active && KitProbe.Depth(p1) == 2, $"depth {KitProbe.Depth(p1)}");
            KitProbe.FeedPad(p1, "B"); yield return Frames(3);
            Check("windows: a pad's B (the real read) goes back a page", w.Active && KitProbe.Depth(p1) == 1, $"depth {KitProbe.Depth(p1)}");
            KitProbe.Press(p1, "ST Window number"); yield return Frames(1);
            KitProbe.FeedKeys("\b\b\b-1-.2", KeyCode.Return); yield return Frames(2);
            Check("windows: NumbersOnly on the keys takes one leading '-' and one '.'", _wNum == "-1.", $"'{_wNum}'");
            err = KitProbe.PadType(p1, "ST Window number", "9.8.7");
            Check("windows: NumbersOnly applies to the on-screen keyboard's text too", err == null && _wNum == "9.8", $"{err} '{_wNum}'");
            err = KitProbe.PadType(p1, "ST Window number", "a1b,2");
            Check("windows: NumbersOnly drops letters and ',' from the on-screen keyboard's text", err == null && _wNum == "12", $"{err} '{_wNum}'");
            err = KitProbe.PadType(p1, "ST Window text", "bad");
            Check("windows: Validate refuses the on-screen keyboard's text: the reason comes back, the field closes, the value stays", err == "ST not that" && _wText == "keys" && !KitProbe.FieldOpen("ST Window text"), $"{err} '{_wText}'");

            // Sub-pages and Back.
            KitProbe.Press(p1, "ST Window sub"); yield return Frames(2);
            Check("windows: a submenu opens as a page in the window (depth 2, its title)", KitProbe.Depth(p1) == 2 && KitProbe.Title(p1) == "ST Window sub" && KitProbe.Rows(p1).Any(r => r.Label == "ST Window sub button"),
                $"depth {KitProbe.Depth(p1)}, title {KitProbe.Title(p1)}");
            KitProbe.Back(p1); yield return Frames(2);
            Check("windows: Back returns to the tab's top page with the cursor on the row that opened it", w.Active && KitProbe.Depth(p1) == 1 && KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label == "ST Window sub",
                $"active {w.Active}, depth {KitProbe.Depth(p1)}, focus {KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label}");

            // Tabs.
            KitProbe.SwitchTab(p1, 1); yield return Frames(2);
            rows = KitProbe.Rows(p1);
            Check("windows: RB switches to the next tab", KitProbe.Tab(p1) == 1 && w.Tab == 1 && rows.Any(r => r.Kind == "item"), $"tab {KitProbe.Tab(p1)}");
            Check("windows: a list with columns draws a column header and one row per item", rows.Count(r => r.Kind == "item") == _wItems.Count && rows.Any(r => r.Kind == "columns"),
                string.Join(" | ", rows.Select(r => r.ToString())));
            Check("windows: an Owned item with no value shows \"Owned\"", rows.FirstOrDefault(r => r.Label == "ST Player 2")?.Value == "Owned");
            var locked = rows.FirstOrDefault(r => r.Label == "ST Player 3");
            Check("windows: a Locked item is read-only with the \"Locked\" badge", locked != null && !locked.Enabled && locked.Badge == "Locked");
            Check("windows: an item's own Help is its help", rows.FirstOrDefault(r => r.Label == "ST Player 1")?.Help == "ST item help 1");
            yield return Shot("047-window-list");
            _wPicked = null;
            KitProbe.Press(p1, "ST Player 1"); yield return Frames(1);
            Check("windows: pressing an item runs onPick with that item", _wPicked == _wItems[0]);
            _wPicked = null;
            KitProbe.Press(p1, "ST Player 3"); yield return Frames(1);
            Check("windows: pressing a Locked item does nothing", _wPicked == null);
            KitProbe.Press(p1, "ST Player 4"); yield return Frames(1);
            Check("windows: an item with a checkbox flips it, then onPick runs", _wItems[3].Checked == true && _wPicked == _wItems[3] && KitProbe.Rows(p1).FirstOrDefault(r => r.Label == "ST Player 4")?.Checked == true);
            KitProbe.Press(p1, "ST Player 5"); yield return Frames(2);
            Check("windows: an item with a SubPage opens it", KitProbe.Depth(p1) == 2 && KitProbe.Title(p1) == "ST Player 5" && KitProbe.Rows(p1).Any(r => r.Label == "ST Kick 5"));
            KitProbe.Back(p1); yield return Frames(2);
            Check("windows: the cursor comes back to that item (matched by Key)", KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label == "ST Player 5", KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label);
            KitProbe.ClickTab(p1, 0); yield return Frames(2);
            Check("windows: a click on a tab switches to it", KitProbe.Tab(p1) == 0);
            w.Tab = 2; yield return Frames(2);
            Check("windows: setting Tab switches (queued) and an empty list shows its Empty line", KitProbe.Tab(p1) == 2 && KitProbe.Rows(p1).Any(r => r.Label == "ST nobody"));
            KitProbe.FeedPad(p1, "LB"); yield return Frames(2);
            Check("windows: LB (the real read) works on a tab with no row to select", KitProbe.Tab(p1) == 1, $"tab {KitProbe.Tab(p1)}");
            w.Tab = 2; yield return Frames(2);
            KitProbe.FeedPad(p1, "RB"); yield return Frames(2);
            Check("windows: RB wraps from the last tab to the first", KitProbe.Tab(p1) == 0, $"tab {KitProbe.Tab(p1)}");

            // Refresh, Title.
            int b0 = _wBuilds;
            w.Refresh(); w.Refresh(); yield return Frames(2);
            Check("windows: Refresh rebuilds the page once (coalesced)", _wBuilds == b0 + 1, $"{_wBuilds - b0} builds");
            w.Title = "ST Window renamed"; yield return Frames(1);
            Check("windows: Title can be set", w.Title == "ST Window renamed");

            // Stacking, RefreshSeconds, Close.
            int done2 = 0; ModWindowEnd how2 = ModWindowEnd.Failed;
            var w2 = ModUI.OpenWindow(this, p1, "ST Window 2", p => { _w2Builds++; p.AddButton("ST Second", () => { }); }, x => { done2++; how2 = x.How; },
                new ModWindowOptions { Placement = ModWindowPlacement.DockedRight, RefreshSeconds = 0.25f });
            yield return Frames(3);
            Check("windows: a second window stacks on top (the probe and the keys reach it)", w2.Active && KitProbe.Window(p1) == w2 && KitProbe.Rows(p1).Any(r => r.Label == "ST Second") && !KitProbe.Rows(p1).Any(r => r.Label == "ST Window button"));
            int b2 = _w2Builds;
            yield return Wait(1f);
            Check("windows: RefreshSeconds rebuilds the page on its own", _w2Builds >= b2 + 2, $"{_w2Builds - b2} builds in 1 s");
            yield return Shot("047-window-docked");
            w2.Dispose(); w2.Close(); yield return Frames(2);
            Check("windows: Dispose closes (How = Closed), done runs once, the first window is on top again", !w2.Active && how2 == ModWindowEnd.Closed && done2 == 1 && KitProbe.Window(p1) == w);

            // B at the top page closes.
            KitProbe.Back(p1); yield return Frames(2);
            Check("windows: Back on a tab's top page closes the window (ClosedByPlayer), done once", !w.Active && _wHow == ModWindowEnd.ClosedByPlayer && _wDone == 1 && KitProbe.Window(p1) == null, $"{_wHow}, done {_wDone}");
            var imw = (p1.GameController as PlayerController)?.GetPlayerControllerInputManager();
            Check("windows: once it closes, the player's gameplay input and cursor are as before it opened", imw == null || (imw.IsGameplayInputEnabled() == _wInputBefore && imw.IsCursorVisible() == _wCursorBefore),
                imw == null ? "" : $"input {imw.IsGameplayInputEnabled()} (was {_wInputBefore}), cursor {imw.IsCursorVisible()} (was {_wCursorBefore})");
            w.Close(); yield return Frames(1);
            Check("windows: Close after it closed does nothing (done still once)", _wDone == 1);

            // Over the Tab menu.
            yield return OpenMenu(p1);
            var im1 = (p1.GameController as PlayerController)?.GetPlayerControllerInputManager();
            bool inputMenu = im1 != null && im1.IsGameplayInputEnabled(), cursorMenu = im1 != null && im1.IsCursorVisible();
            var w3 = ModUI.OpenWindow(this, p1, "ST Over menu", p => p.AddButton("ST Over", () => { }));
            yield return Frames(3);
            Check("windows: a window opens over the open Tab menu and takes its input", w3.Active && KitProbe.Rows(p1).Any(r => r.Label == "ST Over"));
            yield return Shot("047-window-over-menu");
            w3.Close(); yield return Frames(3);
            Check("windows: the Tab menu is back once the window closes (its rows read again)", ModMenu.IsOpen(p1) && KitProbe.Window(p1) == null && KitProbe.Rows(p1).Count > 0,
                string.Join(" | ", KitProbe.Rows(p1).Select(r => r.ToString())));
            Check("windows: after it, the Tab menu's group takes input again (interactable, raycasts, shown)", MenuGroupLive047(), MenuGroupText047());
            Check("windows: after it, the Tab menu has the cursor again", KitProbe.Rows(p1).Any(r => r.Focused), string.Join(" | ", KitProbe.Rows(p1).Select(r => r.ToString())));
            Check("windows: after it, the player's input is as it was with the menu open", im1 == null || (im1.IsGameplayInputEnabled() == inputMenu && im1.IsCursorVisible() == cursorMenu),
                im1 == null ? "" : $"input {im1.IsGameplayInputEnabled()} (was {inputMenu}), cursor {im1.IsCursorVisible()} (was {cursorMenu})");

            // Two windows over the menu, closed out of order: the menu stays muted until the last one closes.
            var wa = ModUI.OpenWindow(this, p1, "ST Over A", p => p.AddButton("ST A", () => { }));
            yield return Frames(2);
            var wb = ModUI.OpenWindow(this, p1, "ST Over B", p => p.AddButton("ST B", () => { }), null, new ModWindowOptions { Placement = ModWindowPlacement.DockedRight });
            yield return Frames(2);
            wa.Close(); yield return Frames(2);
            Check("windows: closing the lower of two windows over the menu keeps the menu muted and B on top with the cursor", wb.Active && !MenuGroupLive047() && KitProbe.Window(p1) == wb && KitProbe.Rows(p1).Any(r => r.Label == "ST B" && r.Focused),
                MenuGroupText047() + " | " + string.Join(" | ", KitProbe.Rows(p1).Select(r => r.ToString())));
            wb.Close(); yield return Frames(3);
            Check("windows: closing the last one gives the menu back (group, cursor, input)", MenuGroupLive047() && KitProbe.Rows(p1).Any(r => r.Focused) && (im1 == null || im1.IsGameplayInputEnabled() == inputMenu),
                MenuGroupText047());
            yield return CloseMenu(p1);
        }

        private IEnumerator WindowSplitChecks047()
        {
            foreach (int n in new[] { 2, 4 })
            {
                bool joined = true;
                while (LocalPcs().Count < n && joined)
                {
                    var r = new Outcome();
                    yield return JoinLocalPlayer(r);
                    joined = r.Ok;
                }
                if (!joined) { Check($"windows split: local players join ({LocalPcs().Count} of {n})", false); break; }
                var players = Net.LocalPlayers.ToList();
                var ends = new Dictionary<ModPlayer, ModWindowEnd>();
                var wins = players.Select((p, i) => ModUI.OpenWindow(this, p, "ST Split " + (i + 1),
                    new[] { new ModWindowTab("ST List", WindowListTab), new ModWindowTab("ST Rows", WindowRowsTab) }, x => ends[p] = x.How,
                    new ModWindowOptions { Placement = i % 2 == 1 ? ModWindowPlacement.DockedRight : ModWindowPlacement.Centered })).ToList();
                yield return Frames(4);
                Check($"windows split: each of {n} players has their own window", wins.All(x => x.Active) && players.All(p => KitProbe.Window(p) != null && KitProbe.Window(p).Player == p));
                Check($"windows split: every hints line fits ({n} players)", players.All(p => KitProbe.HintsFit(p)), string.Join(" | ", players.Select(p => KitProbe.Hints(p))));
                var frames = players.Select(p => KitProbe.Frame(p)).ToList();
                Check($"windows split: the windows sit in their own views ({n} players)", frames.Distinct().Count() == n, string.Join(" ; ", frames));
                // A docked window takes under half its view's width: too narrow for list columns in a half-width view (side-by-side
                // two players, four players), wide enough in a full-width one (the game's top-and-bottom two-player split). A
                // centred window keeps them in every view.
                // A view wider than 2:1 (a quarter of an ultrawide screen) gives even a docked window room for the columns.
                Func<ModPlayer, Camera> camOf = p => ModCameras.All.FirstOrDefault(c => Equals(c.Player, p))?.Camera;
                Func<ModPlayer, bool> halfWidth = p => camOf(p) is Camera cam && cam && cam.rect.width < 0.75f && cam.pixelWidth < 2f * cam.pixelHeight;
                Check($"windows split: a docked window's list puts its columns on the help line in a half-width view, a centred one keeps them ({n} players)",
                    players.Select((p, i) => KitProbe.Narrow(p) == (i % 2 == 1 && halfWidth(p))).All(x => x),
                    string.Join(",", players.Select(p => KitProbe.Narrow(p))) + "; views " + ViewportRects() + "; pixels " + string.Join(" ", players.Select(p => camOf(p) is Camera c && c ? c.pixelWidth + "x" + c.pixelHeight : "?")));
                yield return Shot($"047-split-{n}");
                if (players.Count > 1)
                {
                    int before = _wPicks;
                    KitProbe.Press(players[1], "ST Player 1"); yield return Frames(1);
                    Check($"windows split: a press in player 2's window runs its row ({n} players)", _wPicks == before + 1);
                }
                if (n == 4)
                {
                    yield return DropJoinedPlayers();
                    yield return Frames(5);
                    Check("windows split: a player leaving ends their window (PlayerLeft)", players.Skip(1).All(p => ends.TryGetValue(p, out var h) && h == ModWindowEnd.PlayerLeft),
                        string.Join(",", players.Select(p => ends.TryGetValue(p, out var h) ? h.ToString() : "open")));
                }
                foreach (var x in wins) x.Close();
                yield return Frames(3);
            }
            yield return DropJoinedPlayers();
        }
    }
}
