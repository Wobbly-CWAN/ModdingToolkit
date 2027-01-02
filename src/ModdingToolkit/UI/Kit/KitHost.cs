using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>A window's opening: icon cells made and bound, and the time building the page, making cells and laying out.</summary>
    internal sealed class KitOpenStats
    {
        internal int Made, Binds, MostOnOne, Kept;   // Kept: cells a new width did not bind again
        internal long BuildTicks, CellTicks, LayoutTicks;
    }

    /// <summary>
    /// What every kit host shares (the Tab menu's <see cref="KitPageView"/>, a window's <see cref="KitWindowView"/>): the rows
    /// drawn from a page's specs and reused by drawer and label (the nth of that label), explicit up/down navigation, the
    /// cursor kept across rebuilds, presses and left/right with one owner per event, confirm questions, the help and hints
    /// lines. A host says where rows live, how the cursor is read and set, and what opening a page means. Main thread.
    /// </summary>
    internal abstract partial class KitHost
    {
        internal PlayerController Pc;                       // null on the main menu
        internal UIPlayerBasedSandBoxTextMenuButton ButtonPrefab;
        internal TMP_Text Style;
        internal RectTransform Content;
        internal PluginBase Plugin;
        internal KitRowView Hovered;
        /// <summary>Whether <see cref="Hovered"/> or the cursor's row is shown.</summary>
        private readonly KitPointer pointer = new KitPointer();
        /// <summary>The test seam: a made-up pointer over <see cref="FedHover"/>, in the mouse's place while set; another number is a move.</summary>
        internal int? FedPointerAt;
        internal KitRowView FedHover;
        /// <summary>The player moved with the arrow keys since the mouse last moved: the cursor row is drawn highlighted for them.</summary>
        internal bool KeyboardNav;
        internal bool Dirty;
        /// <summary>A row's Focus asked during its page's build: the cursor starts there.</summary>
        internal RowSpec FocusNext;
        /// <summary>The host whose page is building now (a row's Focus during the build goes to it).</summary>
        internal static KitHost BuildingHost;

        protected readonly List<KitRowView> views = new List<KitRowView>();
        protected readonly List<string> infoLines = new List<string>();
        protected List<RowSpec> specs = new List<RowSpec>();
        protected RowSpec pendingFocus;
        protected ScrollRect rowsScroll;
        protected RectTransform band;
        protected TextMeshProUGUI help, hints;
        protected string hintsKey;
        protected static readonly HashSet<string> logged = new HashSet<string>();

        internal IReadOnlyList<KitRowView> Views => views;
        /// <summary>The page's rows as built.</summary>
        internal IReadOnlyList<RowSpec> Specs => specs;
        /// <summary>The layout of an ExtraWide window, or null: every other host looks as it always has.</summary>
        internal virtual KitExtra? Extra => null;
        /// <summary>The first picture cell, where an ExtraWide window's cursor started this time it was placed.</summary>
        protected GameObject startCell;
        internal ScrollRect RowsScroll => rowsScroll;

        /// <summary>The page showing's list searches by list (set by the host before each build): kept across its builds and sub-pages.</summary>
        internal Dictionary<int, string> PageQueries;
        /// <summary>The page showing, as an identity (its saved searches live as long as it): custom blocks are kept per page.</summary>
        internal object PageIdentity => PageQueries;
        internal string SavedQuery(int ordinal) => ordinal >= 0 && PageQueries != null && PageQueries.TryGetValue(ordinal, out var q) ? q : null;
        internal void SaveQuery(int ordinal, string q) { if (ordinal >= 0 && PageQueries != null) PageQueries[ordinal] = q ?? ""; }

        /// <summary>Lays the page out again (a list's body changed its height).</summary>
        internal void Relayout() { if (HasPage) LayoutPage(); }

        /// <summary>What a window's opening cost, counted while it opens (null otherwise).</summary>
        internal KitOpenStats OpenStats;
        /// <summary>The colour wheel holding this host's input (this player's page only), or null.</summary>
        internal KitColourWheel Wheel;

        /// <summary>What kind of view of the screen this host is in (a window knows; the Tab menu has no wheel).</summary>
        internal virtual void ViewKind(out bool split, out bool quarter, out bool low) { split = quarter = low = false; }

        /// <summary>The text size of the key hints: the line under the page, or an ExtraWide window's pill.</summary>
        internal float HintSize => Extra?.HintText ?? KitLayout.HintsSize;

        /// <summary>The height the page's other scrolling rows take.</summary>
        internal float OtherRows(RowSpec but)
        {
            float sum = 0f;
            foreach (var v in views)
                if (v.Root && v.Root.gameObject.activeSelf && v.Spec != null && v.Spec != but && !v.Spec.Pinned && !v.Spec.Side) sum += v.Root.rect.height;
            return sum;
        }

        /// <summary>The wheel was left with A or B; <paramref name="call"/> tells the mod.</summary>
        internal virtual void LeaveWheel(Action call) => call();
        /// <summary>Links the navigation again (a list's body drew other rows).</summary>
        internal void Relink()
        {
            // Only the list's drawn rows changed: custom blocks keep what they collected (their layout didn't move).
            // Re-setting the other rows' navigation to what it was is free (Selectable ignores an equal value).
            RelinkingRows = true;
            try { LinkNavigation(); }
            finally { RelinkingRows = false; }
        }
        internal bool RelinkingRows;

        /// <summary>The page's list and grid bodies.</summary>
        internal IEnumerable<ListBodyView> Bodies()
        {
            foreach (var v in views) if (v is ListBodyView b && b.Root) yield return b;
        }

        /// <summary>The drawn icon cells' pictures, asked again (<see cref="ModWindow.RedrawCells"/>).</summary>
        internal void RedrawCells(object tag)
        {
            foreach (var b in Bodies()) b.RedrawCells(tag);
        }

        /// <summary>Every row drawn, top to bottom, with a list's drawn items in its place (the test seam reads these).</summary>
        internal List<KitRowView> AllViews()
        {
            var list = new List<KitRowView>();
            foreach (var v in views)
            {
                if (v is ListBodyView b) { if (b.Root && b.Root.gameObject.activeSelf) b.AddDrawn(list); continue; }
                list.Add(v);
            }
            return list;
        }

        /// <summary>The first showing row labelled <paramref name="label"/>; a list item the search shows is drawn (and scrolled to) when it isn't yet.</summary>
        internal KitRowView ViewLabelled(string label)
        {
            string want = GameFont.Clean(label ?? "");
            foreach (var v in AllViews())
                if (v.Spec != null && v.Root && v.Root.gameObject.activeSelf && GameFont.Clean(v.Spec.Label ?? "") == want) return v;
            foreach (var b in Bodies())
            {
                var v = b.RealizeLabel(want);
                if (v != null) { if (v.Sel) Select(v.Go); return v; }
            }
            return null;
        }

        /// <summary>Each list body draws the rows it needs now (the scroll, the view or the cursor moved); the navigation follows.</summary>
        internal void SyncLists(bool force)
        {
            FitPinned();
            bool changed = false;
            for (int i = 0; i < views.Count; i++)
            {
                if (!(views[i] is ListBodyView b) || !b.Root) continue;
                try { changed |= b.SyncUnlinked(force); }
                catch (Exception e) { Once("list sync", "Kit list: updating the drawn rows failed: " + e); }
            }
            if (changed) Relink();
        }

        /// <summary>
        /// The icon grid before (<paramref name="step"/> -1) or after (1) <paramref name="body"/> with only unselectable rows
        /// (headers, notes) between, or null.
        /// </summary>
        internal ListBodyView NeighbourGrid(ListBodyView body, int step)
        {
            int i = views.IndexOf(body);
            if (i < 0) return null;
            for (i += step; i >= 0 && i < views.Count; i += step)
            {
                var v = views[i];
                if (!v.Root || !v.Root.gameObject.activeSelf || v.Spec?.Side == true) continue;
                if (v is ListBodyView b)
                {
                    if (b.ShownCount == 0 && b.IsIconGrid) continue;
                    return b.IsIconGrid ? b : null;
                }
                if (v.Sel) return null;
            }
            return null;
        }

        private string focusKey;
        private object focusPage;

        /// <summary>Tells an icon grid's OnFocus that the cursor came to another of its items.</summary>
        private void FocusCells(KitRowView sel)
        {
            if (!ReferenceEquals(focusPage, PageIdentity)) { focusPage = PageIdentity; focusKey = null; }
            if (sel == null) return;
            var s = sel.Spec;
            var o = s?.Kind == RowKind.Cell ? s.ListSpec?.IconOptions : null;
            string key = o == null || s.Expired || s.Item == null ? null : s.Item.Key;
            if (key == focusKey) return;
            focusKey = key;
            var item = s?.Item;
            if (key != null && o.OnFocus != null) Callbacks.Guard(s.Owner, $"the focus of '{item.Label}'", () => o.OnFocus(item));
        }

        /// <summary>X, F or a right click on a row: an icon grid's OnOptions, when it's one of its cells.</summary>
        internal void CellOptions(KitRowView view)
        {
            var s = view?.Spec;
            var o = s?.Kind == RowKind.Cell ? s.ListSpec?.IconOptions : null;
            if (o?.OnOptions == null || s.Expired || s.Item == null || !HasPage) return;
            var item = s.Item;
            Callbacks.Guard(s.Owner, $"the options of '{item.Label}'", () => o.OnOptions(item));
            RelabelAll();
        }

        private ScrollRect hookedScroll;
        /// <summary>The rows' scroll moving (the wheel, a drag, the game centring the cursor) draws the list rows now in view.</summary>
        private void HookScroll()
        {
            if (!rowsScroll || hookedScroll == rowsScroll) return;
            hookedScroll = rowsScroll;
            rowsScroll.onValueChanged.AddListener(GameDelegate.Ui<Vector2>(_ => { if (HasPage) SyncLists(false); }));
        }

        /// <summary>
        /// The pinned rows (a search field that is the page's first row, chips before a grid) sit above the scrolling rows,
        /// under the text area, one under another (moved out of the rows' content into the area beside it). Returns where the
        /// rows' top is then.
        /// </summary>
        protected float PinRows(RectTransform scrollView, Vector2 svMin, Vector2 svMax, float top)
        {
            pinned.Clear();
            var area = band ? band.parent as RectTransform : null;
            if (!area || !scrollView) return top;
            foreach (var v in views)
            {
                if (v.Spec == null || !v.Spec.Pinned || v.Spec.Side || !v.Root || !v.Root.gameObject.activeSelf) continue;
                var rt = v.Root;
                if (rt.parent != area) rt.SetParent(area, false);
                if (PlaceInHeader(v, scrollView)) continue;   // it takes no room from the rows, and FitPinned leaves it
                rt.anchorMin = new Vector2(scrollView.anchorMin.x, scrollView.anchorMax.y);
                rt.anchorMax = scrollView.anchorMax;
                rt.pivot = new Vector2(0.5f, 1f);
                float h = v.Height;
                pinned.Add(rt); pinnedView = scrollView; pinnedLeft = svMin.x; pinnedRight = svMax.x;
                rt.offsetMin = new Vector2(svMin.x, top - h);
                rt.offsetMax = new Vector2(svMax.x - RowsInset(scrollView), top);
                top -= h + 6f;
            }
            return top;
        }

        /// <summary>Puts a pinned row in the host's header instead; false (no header): it stays above the rows.</summary>
        protected virtual bool PlaceInHeader(KitRowView v, RectTransform scrollView) => false;

        private readonly List<RectTransform> pinned = new List<RectTransform>();
        private RectTransform pinnedView;
        private float pinnedLeft, pinnedRight;

        /// <summary>
        /// How far the rows' viewport stops short of the scroll view's right edge (the scrollbar). Read from the two rects,
        /// which can be stale while a window is first sized (a new window, a split-screen view): the difference then runs to
        /// the scroll view's whole width, and a pinned row drawn that wide inverts out past the window's left edge. So it is
        /// kept between 0 and the scrollbar's width.
        /// </summary>
        private float RowsInset(RectTransform scrollView)
        {
            if (!rowsScroll || !rowsScroll.viewport) return KitLayout.RightMargin;
            var bar = rowsScroll.verticalScrollbar;
            float most = (bar ? ((RectTransform)bar.transform).rect.width + Mathf.Max(0f, rowsScroll.verticalScrollbarSpacing) : KitLayout.RightMargin) + 1f;
            float d = scrollView.rect.width - rowsScroll.viewport.rect.width;
            if ((d > most || d < 0f) && !staleLogged)
            {
                staleLogged = true;
                ModdingToolkitPlugin.LogSource?.LogInfo($"Kit: the rows' viewport isn't sized yet (scroll view {scrollView.rect.width:0}, viewport {rowsScroll.viewport.rect.width:0}); the pinned row takes the scrollbar's inset until it is.");
            }
            return Mathf.Clamp(d, 0f, most);
        }
        private static bool staleLogged;

        /// <summary>Each tick: the pinned rows' width follows the rows' viewport once the window has its size.</summary>
        private void FitPinned()
        {
            if (pinned.Count == 0 || !pinnedView || !rowsScroll || !rowsScroll.viewport) return;
            float right = pinnedRight - RowsInset(pinnedView);
            foreach (var rt in pinned)
            {
                if (!rt || rt.parent != pinnedView.parent) continue;
                if (Mathf.Abs(rt.offsetMax.x - right) > 0.5f || Mathf.Abs(rt.offsetMin.x - pinnedLeft) > 0.5f)
                {
                    rt.offsetMin = new Vector2(pinnedLeft, rt.offsetMin.y);
                    rt.offsetMax = new Vector2(right, rt.offsetMax.y);
                }
            }
        }

        /// <summary>A rect on screen in pixels (the test seam's checks).</summary>
        internal static Rect OnScreen(RectTransform rt)
        {
            if (!rt) return default(Rect);
            var c = new Vector3[4];
            GameArrays.WorldCorners(rt, c);
            var canvas = rt.GetComponentInParent<Canvas>()?.rootCanvas;
            Camera camera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            var a = RectTransformUtility.WorldToScreenPoint(camera, c[0]);
            var b = RectTransformUtility.WorldToScreenPoint(camera, c[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }
        internal IReadOnlyList<string> InfoLines => infoLines;
        internal string HelpText => help && band && band.gameObject.activeSelf && help.gameObject.activeSelf ? help.text : "";
        internal virtual string HintsText => hints && band && band.gameObject.activeSelf ? hints.text : "";
        /// <summary>The hints line shows whole (no ellipsis) in its band.</summary>
        internal bool HintsFit => !hints || string.IsNullOrEmpty(hints.text) || hints.GetPreferredValues(hints.text).x <= hints.rectTransform.rect.width + 0.5f;

        internal virtual float ColumnWidth => Content && Content.rect.width > 10f ? Content.rect.width : KitLayout.Column;
        /// <summary>Too narrow for list columns: they show on the help line instead (the Tab menu, a docked window, split-screen).</summary>
        internal bool Narrow => ColumnWidth < KitLayout.ColumnsMinWidth;
        internal ModPlayer Player => Pc ? Players.For(Pc) : null;

        /// <summary>A page is on screen (presses and moves do nothing otherwise).</summary>
        internal abstract bool HasPage { get; }
        /// <summary>The object with this host's cursor (the player's event system, or the main menu's).</summary>
        internal abstract GameObject Selected { get; }
        protected abstract void SetSelected(GameObject go);
        /// <summary>A Back button in the navigation chain (the Tab menu's), or null.</summary>
        internal virtual Selectable BackButton => null;
        /// <summary>Esc on the keyboard: back a page, or close at the top.</summary>
        internal abstract void Escape();
        /// <summary>Q/E (and LB/RB, wired by the host): the window's tabs.</summary>
        internal virtual void SwitchTab(int dir) { }
        internal virtual bool HasTabs => false;
        /// <summary>A sub-page: the Tab menu pushes a page on the game's canvas, a window on its tab's history.</summary>
        protected abstract void OpenPage(PluginBase owner, string title, Action<MenuPage> build);
        /// <summary>A sub-page opened by <paramref name="control"/> inside a custom block of the kit's own; in a window, Back puts the cursor there again.</summary>
        internal void OpenFrom(PluginBase owner, string title, Action<MenuPage> build, GameObject control)
        {
            var view = ViewOf(control);
            if (view != null)
            {
                int number = (view.Spec?.CustomState as KitBlockState)?.NumberOf(control) ?? -1;
                RememberCursor(KitCursorKey.With(KeyOf(view), number));
            }
            OpenPage(owner, title, build);
        }

        protected abstract void OpenGamePage(PluginBase owner, string label, Func<ModPlayer, object> make);
        protected virtual void OpenRoot(RowSpec s) { }
        /// <summary>A row that opens something was pressed: remember it so Back puts the cursor there again.</summary>
        protected virtual void RememberCursor(string key) { }
        /// <summary>Lays the page out after its rows were drawn (text area, help band, the rows' view).</summary>
        protected abstract void LayoutPage();
        /// <summary>A rule-of-thumb "is a pad driving this host": the player's last controller, or anyone's on the main menu.</summary>
        internal virtual bool PadActive()
        {
            if (KitInput.ForcedPad.HasValue) return KitInput.ForcedPad.Value;
            try
            {
                Controller c;
                if (Pc)
                {
                    var rp = Pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    c = GameInput.LastActive(rp);
                }
                else c = ReInput.isReady ? ReInput.controllers.GetLastActiveController() : null;
                return c != null && c.type == ControllerType.Joystick;
            }
            catch { return false; }
        }

        // =====================================================================================================
        // drawing
        // =====================================================================================================

        /// <summary>Runs <paramref name="build"/> with this host as the building one and draws its rows, reusing views.</summary>
        protected void BuildAndDraw(Func<List<string>, List<RowSpec>> build, bool samePage)
        {
            Expire();
            if (this is KitWindowView gone && !gone.Window.Active) return;   // a kept field's setter closed the window
            Hovered = null;
            if (!samePage) pointer.Reset();
            infoLines.Clear();
            var outer = BuildingHost;
            BuildingHost = this;
            long from = OpenStats != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            try { specs = build(infoLines) ?? new List<RowSpec>(); }
            finally { BuildingHost = outer; }
            if (OpenStats != null) OpenStats.BuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - from;
            // A list's search as the page last had it, before its field and its body draw.
            // A list without a field this build drops its saved search: nothing filters it, and no list after inherits it.
            foreach (var s in specs)
            {
                if (s.ListState == null) continue;
                if (!s.ListState.Searchable) { s.ListState.Query = ""; if (!string.IsNullOrEmpty(SavedQuery(s.ListState.Ordinal))) SaveQuery(s.ListState.Ordinal, ""); }
                else if (s.ListState.Query == null) s.ListState.Query = SavedQuery(s.ListState.Ordinal) ?? "";
            }
            Draw(samePage);
            pendingFocus = null;
        }

        /// <summary>
        /// Puts the cursor on a row asked for in the build, else the same row (key), else the same position, else the first row,
        /// else the Back button. <paramref name="keep"/>: a rebuild of the page showing (a value changed): the rows stay where
        /// they are, scrolled only as far as the cursor's row needs to be in view.
        /// </summary>
        protected void PlaceCursor(string cursor, int cursorIndex, bool onBack, bool keep = false)
        {
            KitRowView target = null;
            cursor = KitCursorKey.Split(cursor, out int number);
            // The view split with the cursor in the panel: its rows are on a page of their own now, so back to the cell.
            if (cursor != null && cursor.Length > 0 && cursor[0] == KitCursorKey.Side && !sideUsed) { cursor = SideState.CellKey; number = -1; }
            var asked = FocusNext; FocusNext = null;
            if (asked != null && specs.Contains(asked) && asked.View is KitRowView av && av.Sel) target = av;
            var sels = Selectables();
            if (target == null && cursor != null && sideUsed && cursor.Length > 0 && cursor[0] == KitCursorKey.Side) target = SideRow(cursor);
            if (target == null && cursor != null) foreach (var v in sels) if (KeyOf(v) == cursor) { target = v; break; }
            if (target == null && cursor != null)
                foreach (var b in Bodies()) { var v = b.Realize(cursor); if (v != null && v.Sel) { target = v; break; } }
            if (target == null && cursorIndex >= 0 && sels.Count > 0) target = sels[Mathf.Clamp(cursorIndex, 0, sels.Count - 1)];
            var start = startCell;
            startCell = null;
            if (target == null && !onBack && !keep && Extra != null)
            {
                // A new page or tab: on the first picture, so that a name shows from the first frame.
                foreach (var b in Bodies())
                {
                    var first = b.IsGrid ? b.RealizeFirst() : null;
                    if (first == null || !first.Sel) continue;
                    target = first; startCell = first.Go;
                    break;
                }
            }
            if (target == null && !onBack && sels.Count > 0) target = sels[0];
            if (target == null && !onBack && sideUsed) target = SideRow(null);   // nothing beside the panel takes the cursor
            if (keep && start && target != null && target.Go == start) startCell = start;   // still where the page opened, also with a row pinned over the grid
            var was = Selected;
            var control = number >= 0 && target != null && KeyOf(target) == cursor ? (target.Spec?.CustomState as KitBlockState)?.Control(number) : null;
            if (control) Select(control, !keep);
            else if ((target is CustomRowView || (target is InputRowView field && field.HasChip(was))) && was && was.activeInHierarchy && was.transform.IsChildOf(target.Root)) Select(was, !keep);   // the same control in the block or among the search's chips
            else if (target != null) Select(target.Go, !keep);
            else if (BackButton) Select(BackButton.gameObject, !keep);
        }

        protected void Expire()
        {
            // Before any row is marked Expired, else its setter is skipped. A field that drops its text ends in the loop below.
            if (KitField.EditingHost == this && KitField.Keeps) KitField.Leave();
            Wheel = null;   // a wheel drawn again takes it back
            // A slider moved but not let go yet: its value lands before the rows go (a rebuild, the window closing).
            foreach (var v in views) if (v is SliderRowView sv) sv.CommitPending();
            foreach (var s in specs) { s.Expired = true; s.View = null; if (KitField.EditingSpec == s) KitField.End(false); }
            specs = new List<RowSpec>();
        }

        /// <summary>The page's handles end now (it's closing); the rows stay drawn until they're hidden.</summary>
        internal void EndHandles()
        {
            if (specs.Count > 0) Expire();
        }

        protected static string Drawer(RowSpec s)
        {
            switch (s.Kind)
            {
                case RowKind.Toggle: case RowKind.Choice: case RowKind.Stepper: return KitPrefabs.Selection() ? "arrow" : "button";
                case RowKind.Slider: return KitPrefabs.SliderPrefab() ? "slider" : KitPrefabs.Selection() ? "arrow" : "button";
                case RowKind.Checkbox: return "checkbox";
                case RowKind.Input: case RowKind.Search: return "input";
                case RowKind.ListBody: return "listbody";
                case RowKind.Item: return "item";
                case RowKind.ListHeader: return "columns";
                case RowKind.Header: return "header";
                case RowKind.Note: return "note";
                case RowKind.Separator: return "separator";
                case RowKind.TextView: return "textview";
                case RowKind.Custom: return "custom";
                default: return "button";
            }
        }

        private KitRowView MakeView(string drawer)
        {
            switch (drawer)
            {
                case "arrow": return ArrowRowView.Make(this);
                case "slider": return SliderRowView.Make(this);
                case "checkbox": return CheckboxRowView.Make(this);
                case "input": return InputRowView.Make(this);
                case "item": return ItemRowView.Make(this);
                case "listbody": return ListBodyView.Make(this);
                case "columns": return ColumnsView.Make(this);
                case "header": return HeaderView.Make(this);
                case "note": return NoteView.Make(this);
                case "separator": return SeparatorView.Make(this);
                case "textview": return TextViewView.Make(this);
                case "custom": return CustomRowView.Make(this);
                default: return ButtonRowView.Make(this);
            }
        }

        /// <summary>Whether the rows were last drawn narrow (columns on the help line); a host redraws when its width crosses the line.</summary>
        protected bool DrawnNarrow;

        /// <summary>Matches the specs to the views on screen (same drawer and label, the nth of that label; else any of that drawer), makes the rest, drops the leftovers, binds and orders them.</summary>
        /// <param name="samePage">A rebuild of the page showing: a row with its Confirm question up hands it to its new self.</param>

        private void Draw(bool samePage)
        {
            ArrangeSideRows();   // first: it narrows the rows, and a note measures itself against their width as it's bound
            DrawnNarrow = Narrow;
            var old = new List<KitRowView>(views);
            views.Clear();
            var keys = new List<string>(specs.Count);
            var count = new Dictionary<string, int>();
            foreach (var s in specs)
            {
                string k = (s.Side ? "side\n" : "") + Drawer(s) + "\n" + (s.ReuseLabel ?? "");
                count.TryGetValue(k, out int n);
                count[k] = n + 1;
                keys.Add(k + "\n" + n);
            }
            var oldKeys = new Dictionary<KitRowView, string>();
            var oldCount = new Dictionary<string, int>();
            foreach (var v in old)
            {
                if (!v.Root) continue;
                string k = (v.Spec?.Side == true ? "side\n" : "") + v.Drawer + "\n" + (v.Spec?.ReuseLabel ?? "");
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

            // Whatever else is in Content now isn't a row of this page (the game's buttons of a game menu shown before).
            HideOthers(Content, chosen);
            if (SideContent) HideOthers(SideContent, chosen);

            for (int i = 0; i < specs.Count; i++)
            {
                var v = chosen[i];
                if (v == null) continue;
                var s = specs[i];
                if (!v.Root.gameObject.activeSelf) v.Root.gameObject.SetActive(true);
                var into = s.Side && SideContent ? SideContent : Content;
                if (v.Root.parent != into) v.Root.SetParent(into, false);   // a search row pinned above the rows last time
                try { v.Bind(s); }
                catch (Exception e) { Once("bind " + v.Drawer, $"Mods menu: drawing the row '{s.Label}' failed: {e}"); }
                s.View = v;
                v.Root.SetAsLastSibling();
                SizeRow(v);
                views.Add(v);
            }
            LayoutPage();
            HookScroll();
            SyncLists(true);
            LinkNavigation();   // after the layout and the lists: a custom block's controls are wired by where they sit
            hintsKey = null;
        }

        private static void HideOthers(RectTransform content, KitRowView[] chosen)
        {
            foreach (Transform ch in content)
            {
                bool ours = false;
                foreach (var v in chosen) if (v != null && v.Root == ch) { ours = true; break; }
                if (!ours && ch.gameObject.activeSelf) ch.gameObject.SetActive(false);
            }
        }

        /// <summary>A row's width in the host's column, after it was drawn (a window sizes its button rows to their text).</summary>
        protected virtual void SizeRow(KitRowView v) { }

        /// <summary>Explicit up/down through the rows, wrapping through the Back button where the host has one (the Tab menu), else round.</summary>
        protected void LinkNavigation()
        {
            var sels = Selectables();
            var back = BackButton;
            for (int i = 0; i < sels.Count; i++)
            {
                var up = i > 0 ? sels[i - 1].NavBottom : back ? back : sels[sels.Count - 1].NavBottom;
                var down = i < sels.Count - 1 ? sels[i + 1].NavTop : back ? back : sels[0].NavTop;
                sels[i].Link(up, down);
            }
            if (back)
            {
                var nav = back.navigation;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = sels.Count > 0 ? sels[sels.Count - 1].NavBottom : null;
                nav.selectOnDown = sels.Count > 0 ? sels[0].NavTop : null;
                back.navigation = nav;
            }
            foreach (var b in Bodies()) b.LinkGrid();
            LinkSide();
        }

        internal List<KitRowView> Selectables()
        {
            var list = new List<KitRowView>();
            foreach (var v in views)
            {
                if (v is ListBodyView b) { if (b.Root && b.Root.gameObject.activeSelf) b.AddSelectables(list); continue; }
                if (v.Sel && v.Root && v.Root.gameObject.activeSelf && v.Spec?.Side != true) list.Add(v);
            }
            return list;
        }

        /// <summary>The first row that takes the cursor, else the Back button.</summary>
        internal GameObject FirstSelectable()
        {
            var s = Selectables();
            return s.Count > 0 ? s[0].Go : BackButton ? BackButton.gameObject : null;
        }

        protected int SelectableIndex(KitRowView v) => Selectables().IndexOf(v);

        protected static string KeyOf(KitRowView v) => v?.Spec == null ? null : (v.Spec.Side ? KitCursorKey.Side.ToString() : "") + v.Drawer + "\n" + (v.Spec.ReuseLabel ?? "");

        internal KitRowView ViewOf(GameObject go)
        {
            if (!go) return null;
            foreach (var v in views)
            {
                if (v is ListBodyView b) { var bv = b.ViewOf(go); if (bv != null) return bv; continue; }
                if (v.Root && v.Root.gameObject == go) return v;
                if (v is InputRowView field && field.HasChip(go)) return v;
            }
            foreach (var v in views) if (v is CustomRowView && v.Root && go.transform.IsChildOf(v.Root)) return v;   // a control inside a custom block
            return null;
        }

        internal KitRowView SelectedView => ViewOf(Selected);

        // =====================================================================================================
        // the cursor
        // =====================================================================================================

        /// <summary>
        /// Moves the cursor to <paramref name="go"/> and scrolls it into view: centred when it was out of view (as the game's own
        /// navigation does), or with <paramref name="centre"/> false only as far as it needs. Keyboard players get the highlight a
        /// pad would get.
        /// </summary>
        internal void Select(GameObject go, bool centre = true)
        {
            if (!go) return;
            SetSelected(go);
            if (Selected != go) return;
            if (KeyboardNav && !PadActive())
                ExecuteEvents.Execute(go, new BaseEventData(EventSystem.current), ExecuteEvents.selectHandler);
            ScrollIntoView(go.transform as RectTransform, centre);
            SyncLists(false);
            TrackSide();
        }

        /// <summary>Shows the highlight on the cursor row for a keyboard player (the game draws it only for pads).</summary>
        internal void HighlightCursor()
        {
            var go = Selected;
            if (go && !PadActive()) ExecuteEvents.Execute(go, new BaseEventData(EventSystem.current), ExecuteEvents.selectHandler);
        }

        /// <summary>
        /// After a list's search changed its height: the rows scroll as little as they can with the search field still in
        /// view (one pinned above the rows needs nothing: the list's top shows).
        /// </summary>
        internal void KeepSearchInView(KitListState state)
        {
            if (!Content || !rowsScroll || !rowsScroll.viewport) return;
            Canvas.ForceUpdateCanvases();
            float viewH = rowsScroll.viewport.rect.height, max = Mathf.Max(0f, Content.rect.height - viewH);
            float pos = Mathf.Clamp(Content.anchoredPosition.y, 0f, max);
            RectTransform field = null;
            foreach (var v in views)
                if (v.Spec != null && v.Spec.Kind == RowKind.Search && v.Spec.ListState == state && v.Root) { field = v.Root; break; }
            if (field == null || !field.IsChildOf(Content)) pos = 0f;   // pinned, or none: the list's top
            else
            {
                float top = -Content.InverseTransformPoint(field.TransformPoint(new Vector3(0f, field.rect.yMax, 0f))).y;
                float bottom = top + field.rect.height;
                if (top < pos || bottom > pos + viewH) pos = Mathf.Clamp(top - 6f, 0f, max);
            }
            Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, pos);
        }

        protected void ScrollIntoView(RectTransform row, bool centre = true)
        {
            // The row's own column: the rows, or the side panel.
            bool beside = sideUsed && row && row.IsChildOf(SideContent);
            var scroll = beside ? SideScroll : rowsScroll;
            var content = beside ? SideContent : Content;
            if (!row || !scroll || !scroll.viewport || !row.IsChildOf(content)) return;
            float viewH = scroll.viewport.rect.height, contentH = content.rect.height;
            if (contentH <= viewH) return;
            var mid = content.InverseTransformPoint(row.TransformPoint(row.rect.center));
            float y = -mid.y;   // from the content's top (its pivot is at the top)
            float pos = content.anchoredPosition.y;
            float half = row.rect.height / 2f;
            float target = KitScrollMath.Target(y, half, pos, viewH, contentH, centre, row.gameObject == (beside ? SideRow(null)?.Go : FirstSelectable()));
            if (target != pos) content.anchoredPosition = new Vector2(content.anchoredPosition.x, target);
        }

        /// <summary>
        /// The game's event system centres the cursor's row on every move of a pad's stick, left and right too
        /// (PlayerEventSystem.OnMove calls ScrollRect.ScrollToCenter before the row's own OnUIMove), so changing a value on a
        /// row near the edge jumped the page. For a kit row, a left/right move keeps the rows where they were (scrolled only
        /// as far as the row needs to show whole). Called around OnMove by a Harmony patch (<see cref="MenuCanvases"/>).
        /// </summary>
        internal static RectTransform MoveScrollBefore(Selectable sel, AxisEventData e, out float y)
        {
            y = 0f;
            try
            {
                if (!sel || e == null || (e.moveDir != MoveDirection.Left && e.moveDir != MoveDirection.Right)) return null;
                var sr = sel.GetComponentInParent<ScrollRect>();
                var content = sr ? sr.content : null;
                if (!content) return null;
                var ks = content.GetComponent<KitScroll>();
                if (!ks || ks.Host == null || (ks.Host.Content != content && ks.Host.SideContent != content)) return null;
                y = content.anchoredPosition.y;
                return content;
            }
            catch { return null; }
        }

        internal static void MoveScrollAfter(Selectable sel, RectTransform content, float y)
        {
            try
            {
                if (!content) return;
                var ks = content.GetComponent<KitScroll>();
                var host = ks ? ks.Host : null;
                if (host == null) return;
                if (Mathf.Abs(content.anchoredPosition.y - y) > 0.01f)
                {
                    content.anchoredPosition = new Vector2(content.anchoredPosition.x, y);
                    var sr = content == host.SideContent ? host.SideScroll : host.rowsScroll;
                    if (sr) sr.velocity = Vector2.zero;
                    MovesKept++;
                }
                if (sel && host.Selected == sel.gameObject) host.ScrollIntoView(sel.transform as RectTransform, false);
            }
            catch { }
        }

        /// <summary>How many times a left/right move's scroll was put back (the test seam).</summary>
        internal static int MovesKept;

        // =====================================================================================================
        // presses, moves, the queue (from the rows' events, the keys and the test seam)
        // =====================================================================================================

        private static bool Opens(RowSpec s) =>
            s.Kind == RowKind.Button || s.Kind == RowKind.SubMenu || s.Kind == RowKind.GamePage || s.Kind == RowKind.Root
            || (s.Kind == RowKind.Item && s.Item?.SubPage != null);

        /// <summary>A press on a row: pad A, Enter, a click. Greyed rows ignore it; a row with Confirm asks first.</summary>
        internal void Press(KitRowView view)
        {
            try
            {
                var s = view?.Spec;
                if (s == null || s.Expired || !s.Enabled || s.Asking || !HasPage) return;
                if (!TakeKeptText(s)) return;
                bool action = Opens(s);
                // The side rows' own page: Back goes to the grid's cell, not to the row that opened it.
                if (action) RememberCursor(s.SideDoor ? DoorCursor(view) : KeyOf(view));   // the game selects its Back before the next page shows: remember the row now
                if (action && !string.IsNullOrEmpty(s.Confirm)) { Ask(s); return; }
                Act(s, view);
            }
            catch (Exception e) { Once("press", "A mods menu row failed: " + e); }
        }

        /// <summary>
        /// A field that keeps its text gives it before another row, or a control on it, acts. False when that row can't act any
        /// more: the field's setter may have closed the window or switched the row off.
        /// </summary>
        internal bool TakeKeptText(RowSpec s)
        {
            if (KitField.EditingHost != this || KitField.EditingSpec == s || !KitField.Keeps) return true;
            KitField.Leave();
            return HasPage && (s == null || (!s.Expired && s.Enabled));
        }

        private void Ask(RowSpec s)
        {
            var owner = s.Owner ?? Plugin;
            var player = Player;
            if (Pc && (player == null || owner == null)) return;   // as 0.4.6: no prompt, no action
            s.Asking = true;
            if (!Pc)
            {
                // The main menu has no player for ModNotify's prompt: the host asks itself (a window's own Yes / Cancel).
                if (!AskHere(s, yes => Answered(s, yes)))
                {
                    s.Asking = false;
                    Once("noconfirm " + s.Label, $"[{Callbacks.Name(owner)}] '{s.Label}': its Confirm question couldn't be shown here, so the row did nothing");
                }
                return;
            }
            ModNotify.Prompt(owner, player, GameFont.Clean(s.Label ?? ""), s.Confirm, new[] { "Yes", "Cancel" },
                a => Answered(s, a != null && a.How == ModPromptEnd.Chosen && a.Choice == 0));
        }

        /// <summary>A Confirm question's answer: the row acts only on Yes, and only if it (or what it became when its page was rebuilt with the question up) is still there.</summary>
        private void Answered(RowSpec s, bool yes)
        {
            var t = s;
            t.Asking = false;
            while (t.Expired && t.Next != null) { t = t.Next; t.Asking = false; }
            if (yes && !t.Expired && HasPage && t.Enabled) Act(t, t.View as KitRowView);
        }

        /// <summary>Asks <paramref name="s"/>'s Confirm question in the host itself (the main menu, which has no player prompt); false when it can't.</summary>
        protected virtual bool AskHere(RowSpec s, Action<bool> answer) => false;

        /// <summary>The host's own question is up (or just closed): the page's keys (Y's search, tabs) wait.</summary>
        protected virtual bool Modal => false;

        private void Act(RowSpec s, KitRowView view)
        {
            switch (s.Kind)
            {
                case RowKind.Button:
                    if (s.OnClick != null) Callbacks.Guard(s.Owner, s.What, s.OnClick);
                    RelabelAll();
                    break;
                case RowKind.Toggle:
                case RowKind.Checkbox:
                {
                    if (s.SetBool == null) return;
                    bool on = KitValues.GetBool(s);
                    Callbacks.Guard(s.Owner, s.What, () => s.SetBool(!on));
                    RelabelAll();
                    break;
                }
                case RowKind.Choice:
                    if ((s.Options?.Count ?? 0) > KitList.PickerFrom && s.SetInt != null) { RememberCursor(KeyOf(view)); OpenPicker(s); }
                    else Step(s, 1, true);
                    break;
                case RowKind.Stepper: Step(s, 1, true); break;
                case RowKind.Slider:
                    if (!(view is SliderRowView)) Step(s, 1, true);   // drawn as an arrow row: a press steps, as a stepper's does
                    break;
                case RowKind.Input: case RowKind.Search: KitField.Begin(this, view as InputRowView); break;
                case RowKind.Item:
                case RowKind.Cell:
                {
                    var it = s.Item;
                    var list = s.ListSpec;
                    if (it == null || it.Locked) return;
                    if (it.Checked.HasValue)
                    {
                        it.Checked = !it.Checked.Value;
                        view?.Relabel();
                    }
                    if (it.SubPage != null) OpenPage(s.Owner, it.Label, it.SubPage);
                    if (list?.OnPick != null) Callbacks.Guard(s.Owner, $"list item '{it.Label}'", () => list.OnPick(it));
                    RelabelAll();
                    break;
                }
                case RowKind.SubMenu:
                    if (s.Build != null) OpenPage(s.Owner, s.Label, s.Build);
                    break;
                case RowKind.GamePage: OpenGamePage(s.Owner, s.Label, s.MakeGamePage); break;
                case RowKind.Root: OpenRoot(s); break;
            }
        }

        /// <summary>Left/right on an arrow row: Toggle sets Off/On, Choice steps and wraps, Stepper steps and clamps; a slider steps and previews.</summary>
        internal void Move(KitRowView view, int dir)
        {
            try
            {
                var s = view?.Spec;
                if (s == null || s.Expired || !s.Enabled || dir == 0 || !HasPage) return;
                if (!TakeKeptText(s)) return;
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
                    case RowKind.Slider:
                        if (view is SliderRowView sv) sv.StepBy(dir);
                        else Step(s, dir, false);
                        break;
                }
            }
            catch (Exception e) { Once("move", "Mods menu left/right failed: " + e); }
        }

        /// <summary>
        /// A Choice with many options: a page with them as a list (with search from 30), the current one marked and under the
        /// cursor; picking one sets it and goes back.
        /// </summary>
        private void OpenPicker(RowSpec s)
        {
            var options = new List<string>(s.Options);
            int cur = KitValues.GetInt(s);
            OpenPage(s.Owner, s.Label, p =>
            {
                int now = KitValues.GetInt(s);
                var items = new List<MenuListItem>(options.Count);
                for (int i = 0; i < options.Count; i++) items.Add(new MenuListItem(options[i] ?? "") { Key = "#" + i, Selected = i == now, Tag = i });
                p.AddList(items, it =>
                {
                    int k = it.Tag is int t ? t : 0;
                    if (KitValues.GetInt(s) != k) Callbacks.Guard(s.Owner, s.What, () => s.SetInt(k));
                    Escape();
                });
            });
            // The cursor on the current option (the window shows the page at once; the Tab menu too, through DisplayMenu).
            foreach (var b in Bodies())
            {
                var v = b.Realize("item\n" + KitCursorKey.Item + "#" + cur);
                if (v != null && v.Sel) { Select(v.Go); break; }
            }
        }

        protected bool HasSearch()
        {
            for (int i = 0; i < views.Count; i++) if (views[i].Spec != null && views[i].Spec.Kind == RowKind.Search && views[i].Spec.Enabled) return true;
            return false;
        }

        /// <summary>Y on a pad: the page's first search field takes the cursor and opens for typing.</summary>
        private void FocusSearch()
        {
            foreach (var v in views)
            {
                if (!(v is InputRowView) || v.Spec == null || v.Spec.Kind != RowKind.Search || !v.Spec.Enabled || !v.Root || !v.Root.gameObject.activeInHierarchy) continue;
                Select(v.Go);
                Press(v);
                return;
            }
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
            else if ((s.Kind == RowKind.Stepper || s.Kind == RowKind.Slider) && s.SetFloat != null)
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
            if (!HasPage) return;
            foreach (var v in views)
            {
                try { if (v is ListBodyView b) b.RelabelRows(); else v.Relabel(); }
                catch (Exception e) { Once("relabel", "Mods menu: relabelling a row failed: " + e); }
            }
        }

        /// <summary>A handle changed a drawn row: draw it again (and lay out, a note's height may change).</summary>
        internal void Redraw(RowSpec s)
        {
            if (!(s.View is KitRowView v) || !v.Root || s.Expired) return;
            float h = v.Root.rect.height;
            bool reserved = HelpReserved;
            v.Bind(s);
            if (Mathf.Abs(v.Height - h) > 0.5f || (!reserved && !string.IsNullOrEmpty(s.Help))) LayoutPage();   // a help set later reserves its line
        }

        internal void Focus(RowSpec s) => pendingFocus = s;

        /// <summary>The right stick or Page Up/Down: the focused text view, else the text area.</summary>
        internal abstract void ScrollText(float amount);

        /// <summary>Whether a rebuild must wait: a slider is held or a field is being typed in.</summary>
        protected bool Busy()
        {
            if (KitField.EditingHost == this || Wheel != null) return true;
            foreach (var v in views) if (v is SliderRowView sv && sv.Holding) return true;
            return false;
        }

        /// <summary>Per frame while showing: the queued focus, slider commits, the help line and the hints line.</summary>
        protected void TickRows(bool onTop)
        {
            TrackSide();
            SyncLists(false);
            if (onTop && !Modal && !KitField.Editing && Wheel == null && Time.frameCount - KitField.PadClosedFrame > 1 && KitInput.PadY(Pc)) FocusSearch();
            if (pendingFocus != null)
            {
                var f = pendingFocus; pendingFocus = null;
                if (!f.Expired && f.View is KitRowView fv && fv.Sel) Select(fv.Go);
            }
            for (int i = 0; i < views.Count; i++)   // by index: a block's tick may end the page
                if (views[i] is CustomRowView cv && cv.Spec?.CustomTick != null && !cv.Spec.Expired && cv.Block)
                {
                    try { cv.Spec.CustomTick(this, cv.Block, onTop && !Modal && !KitField.Editing); }
                    catch (Exception e) { Once("custom tick", "A kit block failed: " + e); }
                }
            var sel = SelectedView;
            foreach (var v in views) if (v is InputRowView field) field.ChipFrames(Selected);
            FocusCells(sel);
            MarkKept();
            if (onTop && !Modal && !KitField.Editing && Wheel == null)
            {
                if (KitInput.PadX(Pc)) CellOptions(sel);
                else if (Input.GetMouseButtonDown(1) && Hovered != null && Hovered.Root && Hovered.Root.gameObject.activeInHierarchy) CellOptions(Hovered);
            }
            foreach (var v in views)
                if (v is SliderRowView sv)
                {
                    try { sv.Tick(onTop, sel == sv); }
                    catch (Exception e) { Once("slider", "A kit slider failed: " + e); }
                }
            var at = Input.mousePosition;
            if (FedPointerAt.HasValue) { at = new Vector3(FedPointerAt.Value, -1f); Hovered = FedHover; }   // -1: no real mouse is there
            var on = Selected;
            pointer.Tick(!Pc || Pc == KitWindows.KeyboardPc(), at.x, at.y, on ? on.GetInstanceID() : 0, KeyOf(sel));
            if (!help) return;
            var hv = pointer.Counts && Hovered != null && Hovered.Root && Hovered.Root.gameObject.activeInHierarchy ? Hovered : sel;
            ShowFocus(hv);
            string h = GameFont.Clean(hv == null ? OtherHelp() ?? "" : HelpOf(hv), false);
            if (help.text != h) help.text = h;
            bool pad = PadActive();
            bool search = pad && HasSearch();
            string key = (pad ? "pad" : "keys") + (sel != null && sel.Spec != null && KitValues.IsArrow(sel.Spec.Kind) ? "+arrows" : "") + (HasTabs ? "+tabs" : "") + (search ? "+search" : "");
            bool options = sel?.Spec?.Kind == RowKind.Cell && sel.Spec.ListSpec?.IconOptions?.OnOptions != null;
            string optionsText = options ? sel.Spec.ListSpec.IconOptions.OptionsText : null;
            if (string.IsNullOrEmpty(optionsText)) optionsText = "Options";
            if (options) key += "+options:" + optionsText;
            if (Wheel != null) key += Wheel.HasCells ? "+wheel+cells" : "+wheel";
            if (key != hintsKey && Extra == null)   // an ExtraWide window says them on its pill
            {
                hintsKey = key;
                hints.text = HintsLine(pad, key.Contains("+arrows"), out var asset)
                    + (options && Wheel == null ? KitHints.More(pad ? "X" : "F", optionsText) : "") + (search && Wheel == null ? KitHints.More("Y", "Search") : "");
                hints.spriteAsset = asset;
            }
        }

        /// <summary>The row under the pointer while it counts (<see cref="KitPointer"/>), else the cursor's, for a host with a focus line.</summary>
        protected virtual void ShowFocus(KitRowView v) { }
        /// <summary>The most columns an icon grid gets here.</summary>
        internal virtual int IconColumnsCap => int.MaxValue;
        /// <summary>A split screen's view in a window that sizes its grids for it.</summary>
        internal virtual bool SplitView => false;
        /// <summary>Cells' help is shown on a focus line, not on the help line.</summary>
        protected virtual bool CellHelpElsewhere => false;

        protected virtual string HintsLine(bool pad, bool arrows, out TMP_SpriteAsset asset) => KitHints.Line(Pc, pad, arrows, out asset);

        /// <summary>The help line with the cursor (or the mouse) on something that isn't a row (a window's footer action), or null.</summary>
        protected virtual string OtherHelp() => null;
        /// <summary>Something besides the rows can show help (a window's footer action): the band keeps the help line.</summary>
        protected virtual bool OtherHasHelp => false;

        /// <summary>The help line for a row: an input's error, the row's help (a list item: the list's help), and in a narrow view an item's columns.</summary>
        private string HelpOf(KitRowView v)
        {
            var s = v?.Spec;
            if (s == null) return "";
            if (s.Kind == RowKind.Input && !string.IsNullOrEmpty(s.Error)) return s.Error;
            if (s.Kind == RowKind.Cell && CellHelpElsewhere) return "";
            string h = s.Help ?? s.ListSpec?.Help ?? "";
            if (s.Kind == RowKind.Item && Narrow && s.Columns != null && s.Columns.Count > 0)
            {
                var names = s.ListSpec?.ListOptions?.Columns;
                var parts = new List<string>();
                for (int i = 0; i < s.Columns.Count; i++)
                {
                    if (string.IsNullOrEmpty(s.Columns[i])) continue;
                    parts.Add(names != null && i < names.Count && !string.IsNullOrEmpty(names[i]) ? names[i] + ": " + s.Columns[i] : s.Columns[i]);
                }
                string cols = string.Join("  \u00B7  ", parts.ToArray());
                h = string.IsNullOrEmpty(h) ? cols : cols + "  \u00B7  " + h;
            }
            return h;
        }

        /// <summary>The text area's height as last laid out and what its whole text wants (0 and 0 with no text area).</summary>
        protected float infoNeeded;
        internal float InfoNeeded => infoNeeded;

        /// <summary>The band reserves the help line on this page (some row can show help).</summary>
        internal bool HelpReserved { get; private set; }

        /// <summary>
        /// The band's height for the page drawn: the help line and the hints line when any row on the page can show help (its
        /// own, a list's, an input's error, a narrow list's columns), else the hints line alone, so the rows get the room. The
        /// whole page decides, not the focused row, so moving between rows never makes the list jump.
        /// </summary>
        protected float BandNow()
        {
            bool any = false;
            foreach (var s in specs)
            {
                if (s == null) continue;
                if (CellHelpElsewhere && (s.Kind == RowKind.Grid || s.ListSpec?.Kind == RowKind.Grid)) continue;
                if (!string.IsNullOrEmpty(s.Help) || !string.IsNullOrEmpty(s.ListSpec?.Help) || s.Kind == RowKind.Input
                    || (s.Kind == RowKind.Item && Narrow && s.Columns != null && s.Columns.Count > 0)) { any = true; break; }
                if ((s.Kind == RowKind.List || s.Kind == RowKind.Grid) && s.Items != null)
                {
                    // A recycling list's items aren't rows here: one with help, or columns a narrow list shows on the help line.
                    bool cols = Narrow && s.ListOptions?.Columns != null && s.ListOptions.Columns.Count > 0;
                    foreach (var it in s.Items) if (it != null && (cols || !string.IsNullOrEmpty(it.Help))) { any = true; break; }
                    if (any) break;
                }
            }
            if (OtherHasHelp) any = true;
            HelpReserved = any;
            if (help && help.gameObject.activeSelf != any) help.gameObject.SetActive(any);
            if (Extra != null) return any ? KitLayout.HelpHeight + 3f : 0f;   // the help line alone, and only when there is one
            return any ? KitLayout.BandHeight : KitLayout.HintsBandHeight;
        }

        /// <summary>"height needed" of the text area in its own units ("0 0" without one), and the band's height: for the test seam.</summary>
        internal static string InfoText(RectTransform infoRoot, KitHost h) =>
            infoRoot ? $"{infoRoot.rect.height:0} {h.infoNeeded:0}" : "0 0";

        /// <summary>The gap between the text area's bottom and the first row's top as drawn (a header's: its letters' top), for the test seam.</summary>
        internal static string InfoGapText(RectTransform ir, KitHost kit)
        {
            if (!ir) return "-1";
            KitRowView first = null;
            foreach (var v in kit.views) if (v.Root && v.Root.gameObject.activeSelf && v.Spec?.Side != true) { first = v; break; }
            if (first == null) return "-1";
            var c = new Vector3[4];
            GameArrays.WorldCorners(ir, c);
            float scale = ir.lossyScale.y > 0f ? ir.lossyScale.y : 1f;
            float infoBottom = c[0].y;
            float top;
            if (first is HeaderView && first.LabelText)
            {
                first.LabelText.ForceMeshUpdate();
                var b = first.LabelText.textBounds;
                top = first.LabelText.rectTransform.TransformPoint(new Vector3(0f, b.max.y, 0f)).y;
            }
            else { GameArrays.WorldCorners(first.Root, c); top = c[1].y; }
            return ((infoBottom - top) / scale).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + (first is HeaderView ? " header" : " " + first.Drawer);
        }

        internal float BandShown => band && band.gameObject.activeSelf ? band.rect.height : 0f;

        /// <summary>The help and hints band: help on top, hints under it, straight on the page under a thin rule (no dark strip).</summary>
        protected void MakeBand(Transform host)
        {
            band = KitText.NewUI("Kit help and hints (ModdingToolkit)", host);
            bool bare = Extra != null;   // no rule, no back and no hints line: the pill under the window says the keys
            if (!bare)
            {
                var bandBack = band.gameObject.AddComponent<Image>();
                bandBack.color = KitLayout.BandBack;
                bandBack.raycastTarget = false;
                var rule = KitText.Rule(band, KitLayout.LeftInset, KitLayout.RightMargin, 0f, 2f, KitLayout.BandRule);
                var rrt = rule.rectTransform;
                rrt.anchorMin = new Vector2(0f, 1f); rrt.anchorMax = new Vector2(1f, 1f); rrt.pivot = new Vector2(0.5f, 1f);
                rrt.offsetMin = new Vector2(KitLayout.LeftInset, -2f); rrt.offsetMax = new Vector2(-KitLayout.RightMargin, 0f);
            }
            help = KitText.NewText("Help", band, "", KitLayout.HelpSize, KitLayout.HelpInk, TextAlignmentOptions.MidlineLeft, Style);
            help.enableWordWrapping = false; help.overflowMode = TextOverflowModes.Ellipsis;
            help.rectTransform.anchorMin = new Vector2(0f, 1f); help.rectTransform.anchorMax = new Vector2(1f, 1f); help.rectTransform.pivot = new Vector2(0.5f, 1f);
            help.rectTransform.offsetMin = new Vector2(KitLayout.LeftInset, -KitLayout.HelpHeight - 3f);
            help.rectTransform.offsetMax = new Vector2(-KitLayout.RightMargin, -3f);
            hints = KitText.NewText("Hints", band, "", KitLayout.HintsSize, KitLayout.HintsInk, TextAlignmentOptions.Midline, Style);
            hints.enableWordWrapping = false; hints.overflowMode = TextOverflowModes.Ellipsis;
            hints.rectTransform.anchorMin = new Vector2(0f, 0f); hints.rectTransform.anchorMax = new Vector2(1f, 0f); hints.rectTransform.pivot = new Vector2(0.5f, 0f);
            hints.rectTransform.offsetMin = new Vector2(12f, 3f);
            hints.rectTransform.offsetMax = new Vector2(-12f, 3f + KitLayout.HintsHeight);
            if (bare) hints.gameObject.SetActive(false);
            band.gameObject.SetActive(false);
        }

        protected static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }
}
