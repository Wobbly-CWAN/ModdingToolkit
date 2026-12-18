using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The kit's side of one player's Tab menu: draws a <see cref="ToolkitMenuPage"/> into the Sandbox text menu's Content
    /// (the game only destroys the buttons it made itself, so kit rows can live there), with the text area above the rows
    /// and the help and hints lines below them. Rows are reused by drawer and label (the nth of that label), navigation is
    /// explicit up/down through the rows and the Back button, and the cursor is kept across rebuilds. Hidden while one of
    /// the game's own menus (a GamePage) is shown. Main thread; reached only from <see cref="MenuCanvases"/>.
    /// </summary>
    internal sealed class KitPageView
    {
        internal readonly UIPlayerBasedSandBoxMenuCanvas Canvas;
        internal readonly PlayerController Pc;
        internal readonly UIPlayerBasedSandBoxTextMenu TextMenu;
        internal readonly RectTransform Content;
        internal readonly UIPlayerBasedSandBoxTextMenuButton ButtonPrefab;
        internal readonly TMP_Text Style;
        internal readonly Button Back;
        internal KitRowView Hovered;
        /// <summary>The player moved with the arrow keys since the mouse last moved: the cursor row is drawn highlighted for them.</summary>
        internal bool KeyboardNav;

        private readonly ScrollRect rowsScroll;
        private readonly RectTransform scrollView, menuArea;
        private readonly Vector2 svMin0, svMax0;
        private readonly List<KitRowView> views = new List<KitRowView>();
        private readonly List<string> infoLines = new List<string>();
        private readonly KitText.Block info;
        private readonly RectTransform band;
        private readonly TextMeshProUGUI help, hints;
        private readonly BepInEx.BaseUnityPlugin plugin;
        private List<RowSpec> specs = new List<RowSpec>();
        private RowSpec pendingFocus;
        private string hintsKey;
        private bool laidOut;
        private static readonly HashSet<string> logged = new HashSet<string>();

        /// <summary>The kit page on screen; null while the menu is closed or shows one of the game's menus.</summary>
        internal ToolkitMenuPage Shown { get; private set; }
        internal bool Dirty;
        /// <summary>A row's Focus asked during its page's build: the cursor starts there.</summary>
        internal RowSpec FocusNext;
        /// <summary>The view whose page is building now (a row's Focus during the build goes to it).</summary>
        internal static KitPageView BuildingView;

        private KitPageView(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc, UIPlayerBasedSandBoxTextMenu tm, RectTransform content,
                            UIPlayerBasedSandBoxTextMenuButton prefab, Button back, BepInEx.BaseUnityPlugin plugin)
        {
            Canvas = canvas; Pc = pc; TextMenu = tm; Content = content; ButtonPrefab = prefab; Back = back; this.plugin = plugin;
            Style = KitPrefabs.ButtonTitle(prefab);
            rowsScroll = content.GetComponentInParent<ScrollRect>();
            scrollView = rowsScroll ? (RectTransform)rowsScroll.transform : content;
            menuArea = scrollView.parent as RectTransform;
            svMin0 = scrollView.offsetMin; svMax0 = scrollView.offsetMax;
            content.gameObject.AddComponent<KitScroll>().Host = this;
            // The right stick also scrolls the text with the cursor on Back, which sits outside the rows.
            if (back && !back.GetComponent<KitScroll>()) back.gameObject.AddComponent<KitScroll>().Host = this;

            var host = menuArea ? (Transform)menuArea : scrollView;
            info = KitText.Block.Make("Kit text area (ModdingToolkit)", host, KitLayout.InfoSize, Style, KitLayout.LeftInset - 8f, 10f);
            // Page info, not a row: smaller than notes, the notes' ink softened, italic, on its darker panel.
            info.Text.color = KitLayout.InfoInk;
            info.Text.fontStyle = FontStyles.Italic;
            info.Root.anchorMin = new Vector2(scrollView.anchorMin.x, scrollView.anchorMax.y);
            info.Root.anchorMax = scrollView.anchorMax;
            info.Root.pivot = new Vector2(0.5f, 1f);
            info.Root.gameObject.SetActive(false);

            band = KitText.NewUI("Kit help and hints (ModdingToolkit)", host);
            band.anchorMin = scrollView.anchorMin;
            band.anchorMax = new Vector2(scrollView.anchorMax.x, scrollView.anchorMin.y);
            band.pivot = new Vector2(0.5f, 0f);
            var bandBack = band.gameObject.AddComponent<Image>();
            bandBack.color = KitLayout.AreaBack;
            bandBack.raycastTarget = false;
            help = KitText.NewText("Help", band, "", KitLayout.HelpSize, KitLayout.Paper, TextAlignmentOptions.MidlineLeft, Style);
            help.enableWordWrapping = false; help.overflowMode = TextOverflowModes.Ellipsis;
            help.rectTransform.anchorMin = new Vector2(0f, 1f); help.rectTransform.anchorMax = new Vector2(1f, 1f); help.rectTransform.pivot = new Vector2(0.5f, 1f);
            help.rectTransform.offsetMin = new Vector2(KitLayout.LeftInset, -KitLayout.HelpHeight - 3f);
            help.rectTransform.offsetMax = new Vector2(-KitLayout.RightMargin, -3f);
            hints = KitText.NewText("Hints", band, "", KitLayout.HintsSize, KitLayout.Paper, TextAlignmentOptions.Midline, Style);
            hints.enableWordWrapping = false; hints.overflowMode = TextOverflowModes.Ellipsis;
            hints.rectTransform.anchorMin = new Vector2(0f, 0f); hints.rectTransform.anchorMax = new Vector2(1f, 0f); hints.rectTransform.pivot = new Vector2(0.5f, 0f);
            hints.rectTransform.offsetMin = new Vector2(12f, 3f);
            hints.rectTransform.offsetMax = new Vector2(-12f, 3f + KitLayout.HintsHeight);
            band.gameObject.SetActive(false);
        }

        /// <summary>The kit for one Tab menu, or null (logged once) when its parts aren't there.</summary>
        internal static KitPageView Make(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc, UIPlayerBasedSandBoxTextMenu tm, BepInEx.BaseUnityPlugin plugin)
        {
            var content = tm ? KitPrefabs.TextContent(tm) : null;
            var prefab = tm ? KitPrefabs.TextButtonPrefab(tm) : null;
            var back = canvas ? KitPrefabs.CanvasBack(canvas) : null;
            if (!content || !prefab || !back)
            {
                Once("parts", $"Mods menu: the Sandbox screen lacks a part the kit needs (content {(bool)content}, button {(bool)prefab}, back {(bool)back}); the menu shows no rows");
                return null;
            }
            return new KitPageView(canvas, pc, tm, content, prefab, back, plugin);
        }

        internal float ColumnWidth => Content && Content.rect.width > 10f ? Content.rect.width : KitLayout.Column;
        internal ModPlayer Player => Players.For(Pc);
        internal IReadOnlyList<KitRowView> Views => views;
        internal IReadOnlyList<string> InfoLines => infoLines;
        internal string HelpText => help && band.gameObject.activeSelf ? help.text : "";
        internal string HintsText => hints && band.gameObject.activeSelf ? hints.text : "";
        /// <summary>The hints line shows whole (no ellipsis) in its band.</summary>
        internal bool HintsFit => !hints || string.IsNullOrEmpty(hints.text) || hints.GetPreferredValues(hints.text).x <= hints.rectTransform.rect.width + 0.5f;

        // =====================================================================================================
        // showing a page
        // =====================================================================================================

        /// <summary>Builds <paramref name="page"/> and draws it, reusing rows. <paramref name="keepCursor"/>: a rebuild of the page on screen.</summary>
        internal void Show(ToolkitMenuPage page, bool keepCursor)
        {
            if (page == null) return;
            Dirty = false;
            string cursor = null; int cursorIndex = -1; bool onBack = false;
            var sel = Canvas.GetSelected();
            if (keepCursor && Shown == page)
            {
                var sv = ViewOf(sel);
                if (sv != null) { cursor = KeyOf(sv); cursorIndex = SelectableIndex(sv); }
                else onBack = sel && Back && sel == Back.gameObject;
            }
            else
            {
                if (Shown != null && Shown != page && ViewOf(sel) != null) Shown.SavedCursor = KeyOf(ViewOf(sel));
                cursor = page.SavedCursor;
            }
            bool samePage = Shown == page;
            Expire();
            Shown = page;
            Hovered = null;

            infoLines.Clear();
            var outer = BuildingView;
            BuildingView = this;
            try { specs = page.BuildRows(infoLines); }
            finally { BuildingView = outer; }
            Draw(samePage);
            pendingFocus = null;
            if (!keepCursor) Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, 0f);

            // The cursor: the same row (key), else the same position, else the first row, else Back.
            KitRowView target = null;
            var asked = FocusNext; FocusNext = null;
            if (asked != null && specs.Contains(asked) && asked.View is KitRowView av && av.Sel) target = av;
            if (target == null && cursor != null) foreach (var v in views) if (v.Sel && KeyOf(v) == cursor) { target = v; break; }
            if (target == null && cursorIndex >= 0)
            {
                var sels = Selectables();
                if (sels.Count > 0) target = sels[Mathf.Clamp(cursorIndex, 0, sels.Count - 1)];
            }
            if (target == null && !onBack) target = Selectables().Count > 0 ? Selectables()[0] : null;
            var first = Selectables().Count > 0 ? Selectables()[0].Go : Back.gameObject;
            try { TextMenu.SetFirstSelected(first, false); } catch { }
            if (target != null) Select(target.Go);
            else if (Back) Select(Back.gameObject);
        }

        /// <summary>Hides the kit (one of the game's menus is shown, or the menu closed). The page's handles end.</summary>
        internal void Hide()
        {
            var selView = ViewOf(Canvas ? Canvas.GetSelected() : null);
            if (Shown != null && selView != null) Shown.SavedCursor = KeyOf(selView);
            Expire();
            Shown = null;
            Hovered = null;
            pendingFocus = null;
            foreach (var v in views) if (v.Root) v.Root.gameObject.SetActive(false);
            if (info.Root) info.Root.gameObject.SetActive(false);
            if (band) band.gameObject.SetActive(false);
            if (laidOut && scrollView) { scrollView.offsetMin = svMin0; scrollView.offsetMax = svMax0; laidOut = false; }
        }

        /// <summary>The kit's objects go (the canvas is going).</summary>
        internal void Destroy()
        {
            Expire();
            foreach (var v in views) v.Destroy();
            views.Clear();
            if (info.Root) UnityEngine.Object.Destroy(info.Root.gameObject);
            if (band) UnityEngine.Object.Destroy(band.gameObject);
        }

        /// <summary>The menu is closing: the page's handles end now, the rows stay drawn until it's hidden.</summary>
        internal void EndHandles()
        {
            if (specs.Count > 0) Expire();
        }

        private void Expire()
        {
            foreach (var s in specs) { s.Expired = true; s.View = null; }
            specs = new List<RowSpec>();
        }

        private static string Drawer(RowSpec s)
        {
            switch (s.Kind)
            {
                case RowKind.Toggle: case RowKind.Choice: case RowKind.Stepper: return KitPrefabs.Selection() ? "arrow" : "button";
                case RowKind.Header: return "header";
                case RowKind.Note: return "note";
                case RowKind.Separator: return "separator";
                case RowKind.TextView: return "textview";
                default: return "button";
            }
        }

        private KitRowView MakeView(string drawer)
        {
            switch (drawer)
            {
                case "arrow": return ArrowRowView.Make(this);
                case "header": return HeaderView.Make(this);
                case "note": return NoteView.Make(this);
                case "separator": return SeparatorView.Make(this);
                case "textview": return TextViewView.Make(this);
                default: return ButtonRowView.Make(this);
            }
        }

        /// <summary>Matches the specs to the views on screen (same drawer and label, the nth of that label; else any of that drawer), makes the rest, drops the leftovers, binds and orders them.</summary>
        /// <param name="samePage">A rebuild of the page showing: a row with its Confirm question up hands it to its new self.</param>
        private void Draw(bool samePage)
        {
            var old = new List<KitRowView>(views);
            views.Clear();
            var keys = new List<string>(specs.Count);
            var count = new Dictionary<string, int>();
            foreach (var s in specs)
            {
                string k = Drawer(s) + "\n" + (s.Label ?? "");
                count.TryGetValue(k, out int n);
                count[k] = n + 1;
                keys.Add(k + "\n" + n);
            }
            var oldKeys = new Dictionary<KitRowView, string>();
            var oldCount = new Dictionary<string, int>();
            foreach (var v in old)
            {
                if (!v.Root) continue;
                string k = v.Drawer + "\n" + (v.Spec?.Label ?? "");
                oldCount.TryGetValue(k, out int n);
                oldCount[k] = n + 1;
                oldKeys[v] = k + "\n" + n;
            }
            var chosen = new KitRowView[specs.Count];
            var used = new HashSet<KitRowView>();
            for (int i = 0; i < specs.Count; i++)
                foreach (var v in old)
                    if (!used.Contains(v) && oldKeys.TryGetValue(v, out var ok) && ok == keys[i])
                    {
                        chosen[i] = v; used.Add(v);
                        if (samePage && v.Spec != null && v.Spec.Asking) { specs[i].Asking = true; v.Spec.Next = specs[i]; }
                        break;
                    }
            for (int i = 0; i < specs.Count; i++)
            {
                if (chosen[i] != null) continue;
                string d = Drawer(specs[i]);
                foreach (var v in old)
                    if (!used.Contains(v) && v.Root && v.Drawer == d) { chosen[i] = v; used.Add(v); break; }
                if (chosen[i] == null)
                {
                    try { chosen[i] = MakeView(d); }
                    catch (Exception e) { Once("make " + d, $"Mods menu: making a {d} row failed: {e}"); }
                    if (chosen[i] == null && d != "button") chosen[i] = ButtonRowView.Make(this);
                }
            }
            foreach (var v in old) if (!used.Contains(v)) v.Destroy();

            // Whatever else is in Content now is the game's (buttons of a game menu shown before, destroyed at the end of the frame).
            foreach (Transform ch in Content)
            {
                bool ours = false;
                foreach (var v in chosen) if (v != null && v.Root == ch) { ours = true; break; }
                if (!ours && ch.gameObject.activeSelf) ch.gameObject.SetActive(false);
            }

            for (int i = 0; i < specs.Count; i++)
            {
                var v = chosen[i];
                if (v == null) continue;
                var s = specs[i];
                if (!v.Root.gameObject.activeSelf) v.Root.gameObject.SetActive(true);
                try { v.Bind(s); }
                catch (Exception e) { Once("bind " + v.Drawer, $"Mods menu: drawing the row '{s.Label}' failed: {e}"); }
                s.View = v;
                v.Root.SetAsLastSibling();
                views.Add(v);
            }
            LinkNavigation();
            Layout();
        }

        /// <summary>Sizes the text area (the space the rows leave, at least 2 lines) and the help band; the rows' view takes the rest.</summary>
        private void Layout()
        {
            if (!scrollView) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(Content);
            float rows = 0f;
            foreach (var v in views) if (v.Root && v.Root.gameObject.activeSelf) rows += v.Root.rect.height;
            float span = menuArea ? menuArea.rect.height * (scrollView.anchorMax.y - scrollView.anchorMin.y) : scrollView.rect.height;
            float total = span + (svMax0.y - svMin0.y);
            float bottom = svMin0.y, top = svMax0.y;

            band.gameObject.SetActive(true);
            band.offsetMin = new Vector2(svMin0.x, bottom);
            band.offsetMax = new Vector2(svMax0.x, bottom + KitLayout.BandHeight);
            float rowsBottom = bottom + KitLayout.BandHeight + KitLayout.InfoGap;

            float rowsTop = top;
            if (infoLines.Count > 0)
            {
                info.Root.gameObject.SetActive(true);
                float rightInset = rowsScroll && rowsScroll.viewport ? Mathf.Max(0f, scrollView.rect.width - rowsScroll.viewport.rect.width) : KitLayout.RightMargin;
                info.Root.offsetMin = new Vector2(svMin0.x, top - 10f);
                info.Root.offsetMax = new Vector2(svMax0.x - rightInset, top);
                var lines = new List<string>(infoLines.Count);
                foreach (var l in infoLines) lines.Add(GameFont.Clean(l));
                info.Text.text = string.Join("\n", lines.ToArray());
                float width = info.Root.rect.width - (KitLayout.LeftInset - 8f) - 10f;
                float needed = info.NeededHeight(width);
                float minH = 2f * KitLayout.InfoSize * KitLayout.LineFactor + 12f;
                // Half a row between the text area and the first row; a header's own space above its letters counts toward it.
                float gap = KitLayout.InfoRowsGap - (FirstRowIsHeader() ? KitLayout.HeaderTopSpace : 0f);
                float avail = total - KitLayout.BandHeight - KitLayout.InfoGap - gap - rows;
                // Room the rows leave, else up to about a third of the page (at least 2 lines), in whole lines so no line shows cut.
                float h = Mathf.Min(needed, Mathf.Max(avail, Mathf.Max(minH, total * 0.33f)));
                if (h < needed)
                {
                    float line = info.Text.GetPreferredValues("A\nA", width, 0f).y - info.Text.GetPreferredValues("A", width, 0f).y;
                    if (line > 1f) h = Mathf.Max(12f + line * Mathf.Max(2f, Mathf.Floor((h - 12f) / line)), minH);
                }
                info.Root.offsetMin = new Vector2(svMin0.x, top - h);
                info.Scroll.verticalNormalizedPosition = 1f;
                rowsTop = top - h - gap;
                InfoGapShown = gap;
            }
            else info.Root.gameObject.SetActive(false);
            scrollView.offsetMin = new Vector2(svMin0.x, rowsBottom);
            scrollView.offsetMax = new Vector2(svMax0.x, rowsTop);
            laidOut = true;
            hintsKey = null;
        }

        /// <summary>The gap between the text area and the rows' top as last laid out (for the test seam).</summary>
        internal float InfoGapShown;
        internal RectTransform InfoRoot => info.Root && info.Root.gameObject.activeSelf ? info.Root : null;

        private bool FirstRowIsHeader()
        {
            foreach (var v in views) if (v.Root && v.Root.gameObject.activeSelf) return v is HeaderView;
            return false;
        }

        private void LinkNavigation()
        {
            var sels = Selectables();
            for (int i = 0; i < sels.Count; i++)
            {
                var nav = new Navigation { mode = Navigation.Mode.Explicit };
                nav.selectOnUp = i > 0 ? sels[i - 1].Sel : Back;
                nav.selectOnDown = i < sels.Count - 1 ? sels[i + 1].Sel : Back;
                sels[i].Sel.navigation = nav;
            }
            if (Back)
            {
                var nav = Back.navigation;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = sels.Count > 0 ? sels[sels.Count - 1].Sel : null;
                nav.selectOnDown = sels.Count > 0 ? sels[0].Sel : null;
                Back.navigation = nav;
            }
        }

        private List<KitRowView> Selectables()
        {
            var list = new List<KitRowView>();
            foreach (var v in views) if (v.Sel && v.Root && v.Root.gameObject.activeSelf) list.Add(v);
            return list;
        }

        private int SelectableIndex(KitRowView v) => Selectables().IndexOf(v);

        private static string KeyOf(KitRowView v) => v?.Spec == null ? null : v.Drawer + "\n" + (v.Spec.Label ?? "");

        internal KitRowView ViewOf(GameObject go)
        {
            if (!go) return null;
            foreach (var v in views) if (v.Root && v.Root.gameObject == go) return v;
            return null;
        }

        internal KitRowView SelectedView => ViewOf(Canvas ? Canvas.GetSelected() : null);

        // =====================================================================================================
        // the cursor
        // =====================================================================================================

        /// <summary>Moves the player's cursor to <paramref name="go"/> and scrolls it into view. Keyboard players get the highlight a pad would get.</summary>
        internal void Select(GameObject go)
        {
            if (!go || !Canvas) return;
            Canvas.SetSelected(go);
            if (Canvas.GetSelected() != go) return;
            if (KeyboardNav && !PadActive())
                ExecuteEvents.Execute(go, new BaseEventData(EventSystem.current), ExecuteEvents.selectHandler);
            ScrollIntoView(go.transform as RectTransform);
        }

        /// <summary>Shows the highlight on the cursor row for a keyboard player (the game draws it only for pads).</summary>
        internal void HighlightCursor()
        {
            var go = Canvas ? Canvas.GetSelected() : null;
            if (go && !PadActive()) ExecuteEvents.Execute(go, new BaseEventData(EventSystem.current), ExecuteEvents.selectHandler);
        }

        internal bool PadActive()
        {
            try
            {
                var rp = Pc ? Pc.GetPlayerControllerInputManager()?.GetRewiredPlayer() : null;
                var c = rp?.controllers.GetLastActiveController();
                return c != null && c.type == ControllerType.Joystick;
            }
            catch { return false; }
        }

        private void ScrollIntoView(RectTransform row)
        {
            if (!row || !rowsScroll || !rowsScroll.viewport || !row.IsChildOf(Content)) return;
            float viewH = rowsScroll.viewport.rect.height, contentH = Content.rect.height;
            if (contentH <= viewH) return;
            var centre = Content.InverseTransformPoint(row.TransformPoint(row.rect.center));
            float y = -centre.y;   // from the content's top (its pivot is at the top)
            float pos = Content.anchoredPosition.y;
            float half = row.rect.height / 2f;
            if (y - half >= pos && y + half <= pos + viewH) return;
            float target = Mathf.Clamp(y - viewH / 2f, 0f, contentH - viewH);
            Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, target);
        }

        // =====================================================================================================
        // presses, moves, the queue (from the rows' events, the keys and the test seam)
        // =====================================================================================================

        /// <summary>A press on a row: pad A, Enter, a click. Greyed rows ignore it; a row with Confirm asks first.</summary>
        internal void Press(KitRowView view)
        {
            try
            {
                var s = view?.Spec;
                if (s == null || s.Expired || !s.Enabled || s.Asking || Shown == null) return;
                bool action = s.Kind == RowKind.Button || s.Kind == RowKind.SubMenu || s.Kind == RowKind.GamePage || s.Kind == RowKind.Root;
                if (action) Shown.SavedCursor = KeyOf(view);   // the game selects its Back before the next page shows: remember the row now
                if (action && !string.IsNullOrEmpty(s.Confirm)) { Ask(s); return; }
                Act(s);
            }
            catch (Exception e) { Once("press", "A mods menu row failed: " + e); }
        }

        private void Ask(RowSpec s)
        {
            var owner = s.Owner ?? plugin;
            var player = Player;
            if (player == null || owner == null) return;
            s.Asking = true;
            ModNotify.Prompt(owner, player, GameFont.Clean(s.Label ?? ""), s.Confirm, new[] { "Yes", "Cancel" }, a =>
            {
                // The row the answer is for: this one, or what it became when its page was rebuilt with the question up.
                var t = s;
                t.Asking = false;
                while (t.Expired && t.Next != null) { t = t.Next; t.Asking = false; }
                if (a != null && a.How == ModPromptEnd.Chosen && a.Choice == 0 && !t.Expired && Shown != null && t.Enabled) Act(t);
            });
        }

        private void Act(RowSpec s)
        {
            switch (s.Kind)
            {
                case RowKind.Button:
                    if (s.OnClick != null) Callbacks.Guard(s.Owner, s.What, s.OnClick);
                    RelabelAll();
                    break;
                case RowKind.Toggle:
                {
                    if (s.SetBool == null) return;
                    bool on = KitValues.GetBool(s);
                    Callbacks.Guard(s.Owner, s.What, () => s.SetBool(!on));
                    RelabelAll();
                    break;
                }
                case RowKind.Choice: Step(s, 1, true); break;
                case RowKind.Stepper: Step(s, 1, true); break;
                case RowKind.SubMenu:
                    if (s.Build != null) Canvas.DisplayMenu(new ToolkitMenuPage(Canvas, s.Label, s.Owner, Pc, s.Build));
                    break;
                case RowKind.GamePage: PushGamePage(s.Owner, s.Label, s.MakeGamePage); break;
                case RowKind.Root:
                {
                    var e = s.Entry;
                    if (e == null) return;
                    if (e.Build != null) Canvas.DisplayMenu(new ToolkitMenuPage(Canvas, e.Title, e.Owner, Pc, e.Build));
                    else PushGamePage(e.Owner, e.Title, e.Make);
                    break;
                }
            }
        }

        private void PushGamePage(BepInEx.BaseUnityPlugin owner, string label, Func<ModPlayer, object> make)
        {
            var player = Player;
            var made = Callbacks.Guard<object>(owner, $"menu row '{label}'", () => make?.Invoke(player), null);
            if (made is SandboxMenuBase menu) Canvas.DisplayMenu(menu);
            else if (made != null && logged.Add("gamepage " + label))
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(owner)}] GamePage '{label}' returned a {made.GetType().FullName}, not a SandboxMenuBase");
        }

        /// <summary>Left/right on an arrow row: Toggle sets Off/On, Choice steps and wraps, Stepper steps and clamps.</summary>
        internal void Move(KitRowView view, int dir)
        {
            try
            {
                var s = view?.Spec;
                if (s == null || s.Expired || !s.Enabled || dir == 0 || Shown == null) return;
                switch (s.Kind)
                {
                    case RowKind.Toggle:
                    {
                        if (s.SetBool == null) return;
                        bool want = dir > 0;
                        if (KitValues.GetBool(s) != want) Callbacks.Guard(s.Owner, s.What, () => s.SetBool(want));
                        RelabelAll();
                        break;
                    }
                    case RowKind.Choice: Step(s, dir, true); break;
                    case RowKind.Stepper: Step(s, dir, false); break;
                }
            }
            catch (Exception e) { Once("move", "Mods menu left/right failed: " + e); }
        }

        /// <summary>Choice: ±1, wrapping. Stepper: ±step clamped, or (a press) +step wrapping to min at max, snapped to the step grid from min.</summary>
        private void Step(RowSpec s, int dir, bool wrap)
        {
            if (s.Kind == RowKind.Choice)
            {
                int n = s.Options?.Count ?? 0;
                if (n == 0 || s.SetInt == null) return;
                int cur = KitValues.GetInt(s);
                int next = ((cur + dir) % n + n) % n;
                Callbacks.Guard(s.Owner, s.What, () => s.SetInt(next));
            }
            else if (s.Kind == RowKind.Stepper && s.SetFloat != null)
            {
                float min = Math.Min(s.Min, s.Max), max = Math.Max(s.Min, s.Max), step = Math.Abs(s.Step);
                if (step <= 0f) return;
                float v = KitValues.GetFloat(s, min);
                float next = wrap && dir > 0 && v >= max - step * 0.001f ? min : Mathf.Clamp(v + dir * step, min, max);
                if (next > min && next < max) next = Mathf.Clamp(min + Mathf.Round((next - min) / step) * step, min, max);
                if (next != v) Callbacks.Guard(s.Owner, s.What, () => s.SetFloat(next));
            }
            RelabelAll();
        }

        /// <summary>Every row's value from its getter, in place.</summary>
        internal void RelabelAll()
        {
            if (Shown == null) return;
            foreach (var v in views)
            {
                try { v.Relabel(); }
                catch (Exception e) { Once("relabel", "Mods menu: relabelling a row failed: " + e); }
            }
        }

        /// <summary>A handle changed a drawn row: draw it again (and lay out, a note's height may change).</summary>
        internal void Redraw(RowSpec s)
        {
            if (!(s.View is KitRowView v) || !v.Root || s.Expired) return;
            float h = v.Root.rect.height;
            v.Bind(s);
            if (Mathf.Abs(v.Height - h) > 0.5f) Layout();
        }

        internal void Focus(RowSpec s) => pendingFocus = s;

        /// <summary>The right stick or Page Up/Down: the focused text view, else the text area.</summary>
        internal void ScrollText(float amount)
        {
            if (Shown == null) return;
            if (SelectedView is TextViewView tv) { tv.Block.ScrollBy(amount); return; }
            if (info.Root && info.Root.gameObject.activeInHierarchy) info.ScrollBy(amount);
        }

        /// <summary>Every frame while open: a queued rebuild or focus, the help line and the hints line.</summary>
        /// <param name="onTop">Nothing is over the menu. A rebuild waits until it is, so a confirm prompt's row stays the one it answers.</param>
        internal void Tick(bool onTop)
        {
            if (Shown == null) return;
            if (Dirty && onTop) Show(Shown, true);
            if (pendingFocus != null)
            {
                var f = pendingFocus; pendingFocus = null;
                if (!f.Expired && f.View is KitRowView fv && fv.Sel) Select(fv.Go);
            }
            var hv = Hovered != null && Hovered.Root && Hovered.Root.gameObject.activeInHierarchy ? Hovered : SelectedView;
            string h = GameFont.Clean(hv?.Spec?.Help ?? "", false);
            if (help.text != h) help.text = h;
            bool pad = PadActive();
            var sel = SelectedView;
            string key = (pad ? "pad" : "keys") + (sel != null && sel.Spec != null && KitValues.IsArrow(sel.Spec.Kind) ? "+arrows" : "");
            if (key != hintsKey)
            {
                hintsKey = key;
                hints.text = KitHints.Line(Pc, pad, key.EndsWith("+arrows"), out var asset);
                hints.spriteAsset = asset;
            }
        }

        private static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }
}
