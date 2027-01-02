using System;
using System.Collections.Generic;
using BepInEx;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// A kit window on screen: a copy of the game's Options screen (its frame, title, tab strip and one page's scroll view;
    /// the page logic and the Apply/Defaults buttons go), with kit rows in the page. In a world it hangs under the player's
    /// own gameplay canvas and uses that player's event system; on the main menu it's a screen canvas of its own on the
    /// ConstantEventSystem, as the Mods window. Each tab keeps a history of pages: a sub-page pushes, B (Esc) pops and at
    /// a tab's top page closes. Plain C#: no MonoBehaviour of its own; <see cref="KitWindows"/> ticks it. Main thread.
    /// </summary>
    internal sealed partial class KitWindowView : KitHost
    {
        private sealed class Page
        {
            internal PluginBase Owner;
            internal string Title;
            internal Action<MenuPage> Build;
            internal string SavedCursor;
            internal readonly Dictionary<int, string> Queries = new Dictionary<int, string>();   // its lists' searches
            internal readonly KitSideCursor Side = new KitSideCursor();   // where the cursor was in the grid and in the side panel
        }

        internal readonly ModWindow Window;
        private readonly PlayerEventSystem es;
        private GameObject rootGo;                 // destroyed on close
        private RectTransform root, anchor, frame, titleRT, pages, bar, scrollView, closeRT;
        private TMP_Text titleText;
        private Button closeButton;
        private readonly List<Button> tabButtons = new List<Button>();
        private Sprite tabShow, tabHidden;
        private Rect frame0, pages0, title0, close0;
        private float barFromTop, barHeight;
        private Vector2 svMin0, svMax0, laidOutFor = new Vector2(-1f, -1f);
        private KitText.Block info;
        private float tabWidth0;

        private readonly List<List<Page>> history = new List<List<Page>>();
        private Page shown;
        private float nextAutoRefresh;
        private readonly object inputHandle = new object();
        private PlayerControllerInputManager im;
        private int cancelActionId = -2, lbActionId = -2, rbActionId = -2;
        private int openedFrame;
        private CanvasGroup muted;                 // the Tab menu's group under this window (shared by the player's windows over it)
        private GameObject selectedBefore;         // the cursor when the window opened (the Tab menu's row), put back when it closes
        private GameObject ownSelected;            // this window's cursor, put back when a window over it closes

        /// <summary>A Tab menu's group as it was before the first window over it muted it.</summary>
        private sealed class Mute { internal float Alpha; internal bool Interactable, Blocks; }
        private static readonly Dictionary<CanvasGroup, Mute> mutes = new Dictionary<CanvasGroup, Mute>();
        /// <summary>Tab menus muted under windows now (the test seam).</summary>
        internal static int MuteCount => mutes.Count;

        internal int TabIndex { get; private set; }
        internal LoadScene OpenedScene;
        internal bool MainMenu => Pc == null;
        internal string PageTitle => shown?.Title;
        internal int Depth => TabIndex < history.Count ? history[TabIndex].Count : 0;

        private KitWindowView(ModWindow w, PlayerController pc, PlayerEventSystem es)
        {
            Window = w; Pc = pc; this.es = es; Plugin = w.Mod;
        }

        // =====================================================================================================
        // building the window
        // =====================================================================================================

        /// <summary>Makes the window's objects, or returns null with <paramref name="error"/>.</summary>
        internal static KitWindowView Make(ModWindow w, PlayerController pc, out string error)
        {
            error = null;
            KitPrefabs.Resolve();
            var prefab = KitPrefabs.SandboxButton();
            if (!prefab) { error = "the game's Sandbox button isn't loaded yet"; return null; }
            PlayerEventSystem es;
            RectTransform parent = null;
            if (pc)
            {
                var external = pc.GetPlayerBasedUI()?.GetUIGameplayCanvas()?.GetExternalCanvas();
                if (!external || !external.gameObject.activeInHierarchy) { error = "the player's view isn't showing"; return null; }
                es = external.GetPlayerEventSystem();
                parent = (RectTransform)external.transform;
            }
            else es = UnitySingleton<ConstantEventSystem>.Instance;
            if (!es) { error = "no event system for the window"; return null; }
            var v = new KitWindowView(w, pc, es) { ButtonPrefab = prefab };
            try { v.Build(parent); }
            catch (Exception e)
            {
                v.Teardown();
                error = "building it failed: " + e.Message;
                Once("build", "Kit window: building the window failed: " + e);
                return null;
            }
            return v;
        }

        private void Build(RectTransform parent)
        {
            var src = KitPrefabs.OptionsCanvasPrefab() ?? throw new InvalidOperationException("the game's Options screen wasn't found");
            var staging = new GameObject("ModdingToolkit staging");
            staging.SetActive(false);
            try
            {
                var copy = UnityEngine.Object.Instantiate(src.gameObject, staging.transform, false);
                var oc = copy.GetComponent<UIOptionsCanvas>();
                // The game shows a canvas by fading its groups in; the copy is shown by the kit, so they start shown.
                foreach (var g in copy.GetComponentsInChildren<CanvasGroup>(true)) { g.alpha = 1f; g.interactable = true; g.blocksRaycasts = true; }
                var allPages = copy.GetComponentsInChildren<UIOptionsPage>(true);
                UIOptionsPage page = null;
                foreach (var p in allPages) if (KitPrefabs.UsablePage(p)) { page = p; break; }
                if (!page) throw new InvalidOperationException("no Options page with a scroll view and a tab");
                var srcTab = KitPrefabs.PageTabButton[page];
                tabShow = KitPrefabs.PageTabShow[page];
                tabHidden = KitPrefabs.PageTabHidden[page];
                var srcPage = (RectTransform)page.transform;
                var pagesRT = srcPage.parent as RectTransform;
                var barRT = srcTab ? srcTab.transform.parent as RectTransform : null;
                if (!pagesRT || !barRT || barRT.parent != pagesRT) throw new InvalidOperationException("the Options tabs aren't beside the pages");

                Button applyB = null, defaultsB = null, cancelB = null;
                foreach (var b in copy.GetComponentsInChildren<Button>(true))
                {
                    if (ButtonCloner.HasPersistent(b, "Apply")) applyB = b;
                    else if (ButtonCloner.HasPersistent(b, "Defaults")) defaultsB = b;
                    else if (ButtonCloner.HasPersistent(b, "Discard")) cancelB = b;
                }
                Image frameImg = null;
                foreach (var img in copy.GetComponentsInChildren<Image>(true))
                    if (img.sprite && img.sprite.name == "options_background") { frameImg = img; break; }
                if (!frameImg) throw new InvalidOperationException("the Options frame (options_background) wasn't found");
                var frameRT = frameImg.rectTransform;
                var anchorRT = frameRT.parent as RectTransform;
                var titleTr = frameRT.Find("Title");
                var titleT = titleTr ? titleTr.GetComponent<TMP_Text>() : frameRT.GetComponentInChildren<TMP_Text>(true);
                if (!titleT || !anchorRT || !pagesRT.IsChildOf(anchorRT)) throw new InvalidOperationException("unexpected Options layout");

                // The game's layout, read before anything moves (anchor space).
                frame0 = KitLayoutMath.InAncestor(frameRT, anchorRT);
                pages0 = KitLayoutMath.InAncestor(pagesRT, anchorRT);
                title0 = KitLayoutMath.InAncestor((RectTransform)titleT.transform, anchorRT);
                close0 = cancelB ? KitLayoutMath.InAncestor((RectTransform)cancelB.transform, anchorRT) : default(Rect);
                var pr = pagesRT.rect;
                var barR = KitLayoutMath.InParent(barRT);
                var pg = KitLayoutMath.InParent(srcPage);
                barFromTop = pr.yMax - barR.center.y; barHeight = barR.height;

                foreach (var rt in new[] { pagesRT, cancelB ? (RectTransform)cancelB.transform : null })
                    if (rt && rt.parent != anchorRT) rt.SetParent(anchorRT, false);
                titleRT = (RectTransform)titleT.transform;
                titleRT.SetParent(anchorRT, false);
                titleRT.SetSiblingIndex(frameRT.GetSiblingIndex() + 1);
                ButtonCloner.StripLocalizers(titleT.gameObject);
                titleText = titleT;
                frameImg.sprite = KitLayoutMath.Rebordered(frameImg.sprite, 200f);

                // One page: its background and scroll view, stretched over the pages with the game's insets; the rest goes.
                foreach (var p in allPages) if (p && p != page) UnityEngine.Object.DestroyImmediate(p.gameObject);
                UnityEngine.Object.DestroyImmediate(page);
                srcPage.name = "Rows";
                srcPage.anchorMin = Vector2.zero; srcPage.anchorMax = Vector2.one; srcPage.pivot = new Vector2(0.5f, 0.5f);
                srcPage.offsetMin = new Vector2(pg.xMin - pr.xMin, pg.yMin - pr.yMin);
                srcPage.offsetMax = new Vector2(pg.xMax - pr.xMax, pg.yMax - pr.yMax);
                var kids = new List<RectTransform>();
                foreach (Transform c in srcPage) if (c is RectTransform crt) kids.Add(crt);
                foreach (var c in kids) KitLayoutMath.StretchKeep(c, srcPage);
                rowsScroll = srcPage.GetComponentInChildren<ScrollRect>(true);
                if (!rowsScroll || !rowsScroll.content) throw new InvalidOperationException("the Options page has no scroll view");
                while (rowsScroll.content.childCount > 0) UnityEngine.Object.DestroyImmediate(rowsScroll.content.GetChild(0).gameObject);
                Content = rowsScroll.content;
                var vl = Content.GetComponent<VerticalLayoutGroup>() ?? Content.gameObject.AddComponent<VerticalLayoutGroup>();
                vl.padding = new RectOffset(0, 0, 0, 0); vl.spacing = 0f;
                // Rows fill the width, except button rows: sized to their text (SizeRow), never window-wide (owner).
                vl.childControlWidth = true; vl.childForceExpandWidth = false;
                vl.childControlHeight = false; vl.childForceExpandHeight = false;   // rows set their own heights, as in the Tab menu
                vl.childAlignment = TextAnchor.UpperLeft;
                var fit = Content.GetComponent<ContentSizeFitter>() ?? Content.gameObject.AddComponent<ContentSizeFitter>();
                fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize; fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                Content.anchorMin = new Vector2(0f, 1f); Content.anchorMax = new Vector2(1f, 1f); Content.pivot = new Vector2(0.5f, 1f);
                rowsScroll.horizontal = false;
                scrollView = (RectTransform)rowsScroll.transform;
                svMin0 = scrollView.offsetMin; svMax0 = scrollView.offsetMax;

                // Tabs: the first one is the template; one per window tab, clickable; none for a single tab.
                var tabs = new List<Button>();
                foreach (Transform t in barRT) { var b = t.GetComponent<Button>(); if (b) tabs.Add(b); }
                for (int i = 1; i < tabs.Count; i++) UnityEngine.Object.DestroyImmediate(tabs[i].gameObject);
                var tmpl = tabs.Count > 0 ? tabs[0] : null;
                int n = Window.Tabs.Count;
                Style = KitPrefabs.ButtonTitle[ButtonPrefab];
                extra = KitExtra.Wanted(Window.Options.Placement == ModWindowPlacement.DockedRight, Window.Options.Size == ModWindowSize.ExtraWide, Window.Options.Footer != null);
                if (tmpl && Window.IconTabbed && n > 1)
                {
                    tmpl.gameObject.SetActive(false);
                    MakeIconTabs(barRT);
                }
                else if (tmpl)
                {
                    tabWidth0 = ((RectTransform)tmpl.transform).sizeDelta.x;
                    ButtonCloner.StripLocalizers(tmpl.gameObject);
                    tmpl.onClick = new Button.ButtonClickedEvent();
                    tmpl.navigation = new Navigation { mode = Navigation.Mode.None };
                    for (int i = 0; i < n; i++)
                    {
                        var b = i == 0 ? tmpl : UnityEngine.Object.Instantiate(tmpl.gameObject, barRT, false).GetComponent<Button>();
                        b.name = "Tab " + (i + 1);
                        b.gameObject.SetActive(true);
                        int k = i;
                        b.onClick.AddListener(GameDelegate.Ui(() => ClickTab(k)));
                        var tt = b.GetComponentInChildren<TMP_Text>(true);
                        if (tt) { tt.enableAutoSizing = true; tt.fontSizeMin = TabTextLeast; tt.fontSizeMax = tabText0 = i == 0 ? Mathf.Max(tt.fontSize, 20f) : tabText0; tt.enableWordWrapping = false; tt.text = GameFont.Clean(Window.Tabs[i].Title); }
                        tabButtons.Add(b);
                    }
                }
                var hl = barRT.GetComponent<HorizontalLayoutGroup>();
                if (hl) { hl.childControlWidth = false; hl.childForceExpandWidth = false; hl.childAlignment = TextAnchor.UpperCenter; hl.spacing = 6f; }
                barRT.anchorMin = new Vector2(0f, 1f); barRT.anchorMax = new Vector2(1f, 1f); barRT.pivot = new Vector2(0.5f, 0.5f);
                barRT.sizeDelta = new Vector2(0f, barHeight);
                barRT.anchoredPosition = new Vector2(0f, -barFromTop);
                barRT.gameObject.SetActive(n > 1 && tabButtons.Count > 0);
                bar = barRT;
                if (n > 1 && tabButtons.Count > 0)
                {
                    if (hl && Window.IconTabbed) { hl.childControlHeight = false; hl.childForceExpandHeight = false; }
                    MakeTabKeys(barRT, ((RectTransform)tabButtons[0].transform).sizeDelta.y);
                }
                else if (!extra) FoldStrip(pagesRT, srcPage, barRT, pr, pg);

                // Close: the Cancel button, renamed, for a mouse; Apply and Defaults go (rows apply at once).
                if (applyB) UnityEngine.Object.DestroyImmediate(applyB.gameObject);
                if (defaultsB) UnityEngine.Object.DestroyImmediate(defaultsB.gameObject);
                var lbB = KitPrefabs.CanvasLB(oc); var rbB = KitPrefabs.CanvasRB(oc);
                if (lbB) UnityEngine.Object.DestroyImmediate(lbB.gameObject);
                if (rbB) UnityEngine.Object.DestroyImmediate(rbB.gameObject);
                if (cancelB)
                {
                    closeButton = cancelB;
                    closeRT = (RectTransform)cancelB.transform;
                    ButtonCloner.StripLocalizers(cancelB.gameObject);
                    cancelB.onClick = new Button.ButtonClickedEvent();
                    cancelB.onClick.AddListener(GameDelegate.Ui(() => Window.End(ModWindowEnd.ClosedByPlayer, null)));
                    cancelB.navigation = new Navigation { mode = Navigation.Mode.None };
                    var ct = cancelB.GetComponentInChildren<TMP_Text>(true);
                    if (ct) ct.text = Window.Options.Footer != null ? "Cancel" : "Close";
                    PinGlyph(closeRT, close0.width);
                    // The pad's picture on it: the game's script that hid it for a mouse is gone from this copy.
                    foreach (Transform c in closeRT) if (c && c.name.IndexOf("Glyp", StringComparison.OrdinalIgnoreCase) >= 0) closeGlyphs.Add(c.gameObject);
                    if (Window.Options.Footer != null) MakeFooter(cancelB, Window.Options.Footer);
                }

                if (extra)
                {
                    BuildExtra(anchorRT, frameImg, pagesRT, srcPage);
                    if (closeButton) closeButton.gameObject.SetActive(false);   // kept: the question's Yes and Cancel are copies of it
                }

                var area = scrollView.parent ? scrollView.parent : srcPage;   // the text area and the band share the rows' parent, as in the Tab menu
                info = KitText.Block.Make("Kit text area (ModdingToolkit)", area, KitLayout.InfoSize, Style, KitLayout.LeftInset - 8f, 10f);
                info.Text.color = KitLayout.InfoInk;
                info.Text.fontStyle = FontStyles.Italic;
                info.Back.color = new Color(0f, 0f, 0f, 0f);   // no panel: the text sits on the page (owner); the clear back still takes the wheel
                info.Root.anchorMin = new Vector2(scrollView.anchorMin.x, scrollView.anchorMax.y);
                info.Root.anchorMax = scrollView.anchorMax;
                info.Root.pivot = new Vector2(0.5f, 1f);
                info.Root.gameObject.SetActive(false);
                MakeBand(area);
                band.anchorMin = scrollView.anchorMin;
                band.anchorMax = new Vector2(scrollView.anchorMax.x, scrollView.anchorMin.y);
                band.pivot = new Vector2(0.5f, 0f);
                Content.gameObject.AddComponent<KitScroll>().Host = this;
                if (Window.Options.FocusLine) MakeFocusLine(area);
                if (Window.IconTabbed && n > 1) MakeTabName(area);

                foreach (var a in anchorRT.GetComponents<Animator>()) UnityEngine.Object.DestroyImmediate(a);
                foreach (var a in anchorRT.GetComponents<Animation>()) UnityEngine.Object.DestroyImmediate(a);
                if (oc) UnityEngine.Object.DestroyImmediate(oc);

                if (parent)
                {
                    // In the player's view: a plain stretched object under their gameplay canvas, the anchor moved into it.
                    rootGo = GameTypes.NewObject("Kit window: " + Window.Title + ButtonCloner.Suffix, typeof(RectTransform));
                    rootGo.layer = parent.gameObject.layer;
                    root = (RectTransform)rootGo.transform;
                    root.SetParent(parent, false);
                    root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.offsetMin = root.offsetMax = Vector2.zero;
                    root.SetAsLastSibling();
                    anchorRT.SetParent(root, false);
                    foreach (var t in anchorRT.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = rootGo.layer;
                    UnityEngine.Object.DestroyImmediate(copy);
                }
                else
                {
                    // The main menu: the copy's own screen canvas, above the menus (the Mods window sits at the same order).
                    rootGo = copy;
                    rootGo.name = "Kit window: " + Window.Title + ButtonCloner.Suffix;
                    var canvas = copy.GetComponent<Canvas>();
                    if (canvas) { canvas.overrideSorting = true; canvas.sortingOrder = MainMenuOrder(canvas); }
                    var safe = copy.GetComponentInChildren<UISafeAreaRectTransform>(true);
                    root = safe ? (RectTransform)safe.transform : (RectTransform)copy.transform;
                    if (anchorRT.parent != root) anchorRT.SetParent(root, false);
                    copy.transform.SetParent(null, false);
                }
                anchor = anchorRT;
                frame = frameRT;
                this.pages = pagesRT;
                anchor.anchorMin = anchor.anchorMax = new Vector2(0.5f, 0.5f);
                anchor.pivot = new Vector2(0.5f, 0.5f);
                anchor.anchoredPosition = Vector2.zero;
                rootGo.SetActive(true);
                SetTitle();
            }
            finally { UnityEngine.Object.Destroy(staging); }
        }

        internal void SetTitle()
        {
            if (!titleText) return;
            if (extra)
            {
                titleText.text = GameFont.Clean(Depth > 1 && shown != null ? Window.Title + ": " + shown.Title : Window.Title);
                PlaceTitle();
                return;
            }
            // A compact window has no tab name line: the title says which tab.
            var tab = compact && tabName && TabIndex < Window.Tabs.Count ? Window.Tabs[TabIndex] : null;
            titleText.text = GameFont.Clean(tab == null ? Window.Title : Window.Title + ": " + tab.Title);
        }

        // =====================================================================================================
        // open, close
        // =====================================================================================================

        /// <summary>Shows the first page, takes the player's input (in a world), and mutes the Tab menu underneath.</summary>
        internal void Open(UIPlayerBasedSandBoxMenuCanvas under)
        {
            openedFrame = Time.frameCount;
            OpenedScene = KitWindows.CurrentScene();
            for (int i = 0; i < Math.Max(1, Window.Tabs.Count); i++) history.Add(new List<Page>());
            if (Pc)
            {
                try
                {
                    im = Pc.GetPlayerControllerInputManager();
                    if (im) { im.DisableGameplayInput(GameTypes.Key(inputHandle), true); im.ShowCursor(GameTypes.Key(inputHandle)); }
                }
                catch (Exception e) { Once("input", "Kit window: taking the player's input failed: " + e.Message); }
                if (under && under.gameObject.activeInHierarchy)
                {
                    muted = under.GetComponent<CanvasGroup>();
                    if (!muted) muted = under.gameObject.AddComponent<CanvasGroup>();
                    if (!mutes.ContainsKey(muted)) mutes[muted] = new Mute { Alpha = muted.alpha, Interactable = muted.interactable, Blocks = muted.blocksRaycasts };
                }
            }
            try { selectedBefore = es ? es.GetSelected() : null; } catch { selectedBefore = null; }
            if (muted) ApplyMute(muted, null);
            int start = Window.WantTab >= 0 ? Window.WantTab : Window.Options.Tab;
            Window.WantTab = -1;
            OpenStats = new KitOpenStats();
            Layout(true);
            ShowTab(Mathf.Clamp(start, 0, Math.Max(0, Window.Tabs.Count - 1)));
            openedAtTop = Content && CursorAtStart();
            nextAutoRefresh = Time.unscaledTime + Window.Options.RefreshSeconds;
            Dirty = true;   // once more next frame: the text was measured before the new objects' first canvas update
        }

        /// <summary>
        /// Called once this window has left the open list: lets go of the player's input, puts the Tab menu back once the
        /// player's last window over it has closed, and gives the cursor back (the window now on top, else where it was).
        /// </summary>
        internal void Destroy()
        {
            DropAsk();
            if (KitField.EditingHost == this) KitField.End(false);
            Expire();
            try { if (im) { im.EnableGameplayInput(GameTypes.Key(inputHandle)); im.HideCursor(GameTypes.Key(inputHandle)); } } catch { }
            var group = muted;
            muted = null;
            if (group) ApplyMute(group, this);
            bool hadCursor = false;
            try { var sel = es ? es.GetSelected() : null; hadCursor = sel && rootGo && sel.transform.IsChildOf(rootGo.transform); } catch { }
            Teardown();
            if (!hadCursor && !(es && !es.GetSelected())) return;   // the cursor is elsewhere already
            try
            {
                var next = KitWindows.Top(Pc);
                if (MainMenu && next == null) next = KitWindows.Top(null);
                if (next != null && next != this) { next.TakeCursorBack(); return; }
                if (selectedBefore && selectedBefore.activeInHierarchy) { es.SetSelected(selectedBefore); return; }
                var kit = Pc ? MenuCanvases.OpenKitOf(Pc) : null;
                var first = kit?.FirstSelectable();
                if (first) es.SetSelected(first);
            }
            catch (Exception e) { Once("cursor back", "Kit window: giving the cursor back failed: " + e.Message); }
        }

        /// <summary>Mutes <paramref name="g"/> while any of its player's windows are over it (docked ones hide it); puts it back after the last.</summary>
        private static void ApplyMute(CanvasGroup g, KitWindowView leaving)
        {
            if (!g || !mutes.TryGetValue(g, out var m)) return;
            bool any = false, docked = false;
            foreach (var v in KitWindows.Views())
            {
                if (v == leaving || v.muted != g) continue;
                any = true;
                if (v.Window.Options.Placement == ModWindowPlacement.DockedRight) docked = true;
            }
            if (!any)
            {
                g.alpha = m.Alpha; g.interactable = m.Interactable; g.blocksRaycasts = m.Blocks;
                mutes.Remove(g);
                return;
            }
            g.interactable = false; g.blocksRaycasts = false;
            g.alpha = docked ? 0f : m.Alpha;
        }

        /// <summary>A window over this one closed: the cursor comes back to the row it was on.</summary>
        internal void TakeCursorBack()
        {
            if (ownSelected && ownSelected.activeInHierarchy) Select(ownSelected);
            else { var f = FirstSelectable(); if (f) Select(f); }
        }

        private void Teardown()
        {
            foreach (var v in views) v.Destroy();
            views.Clear();
            if (rootGo) UnityEngine.Object.Destroy(rootGo);
            rootGo = null;
        }

        /// <summary>The window's objects are still there and showing.</summary>
        internal bool Alive => rootGo && root && root.gameObject.activeInHierarchy;
        internal bool Destroyed => !rootGo;

        // =====================================================================================================
        // pages and tabs
        // =====================================================================================================

        internal override bool HasPage => shown != null;
        internal override GameObject Selected => es ? es.GetSelected() : null;
        protected override void SetSelected(GameObject go) { if (es) es.SetSelected(go); }
        internal override bool HasTabs => Window.Tabs.Count > 1;

        internal void MarkDirty() => Dirty = true;

        private void ShowTab(int index)
        {
            int n = Math.Max(1, Window.Tabs.Count);
            TabIndex = (index % n + n) % n;
            var h = history[TabIndex];
            h.Clear();
            var tab = Window.Tabs.Count > 0 ? Window.Tabs[TabIndex] : null;
            h.Add(new Page { Owner = Window.Mod, Title = tab?.Title ?? Window.Title, Build = tab?.Build });
            RefreshTabs();
            if (tabName) tabName.text = GameFont.Clean(tab?.Title ?? "");
            SetTitle();
            Show(h[h.Count - 1], false);
        }

        private void ClickTab(int k)
        {
            if (!KitWindows.IsTop(this) || !KitStack.OnTop(this) || k == TabIndex) return;   // not under a prompt
            ShowTab(k);
        }

        internal override void SwitchTab(int dir)
        {
            if (Window.Tabs.Count < 2 || KitField.Editing || ConfirmBusy || Wheel != null) return;
            ShowTab(dimmed == null ? TabIndex + dir : KitTabMath.Next(Window.Tabs.Count, TabIndex, dir, i => dimmed[i]));
        }

        private void RefreshTabs()
        {
            for (int i = 0; i < tabButtons.Count; i++)
            {
                var b = tabButtons[i];
                if (!b) continue;
                bool cur = i == TabIndex;
                b.interactable = !cur;
                var sprite = cur ? tabShow : tabHidden;
                if (b.image && sprite) b.image.sprite = sprite;
            }
            SlideTabs();
        }

        private void Show(Page page, bool keepCursor)
        {
            if (!keepCursor) openedAtTop = false;   // another page: Open sets it again after its own first draw
            Dirty = false;
            string cursor = null; int cursorIndex = -1;
            var sel = Selected;
            if (keepCursor && shown == page)
            {
                var sv = ViewOf(sel);
                if (sv != null) { cursor = KeyOf(sv); cursorIndex = SelectableIndex(sv); }
            }
            else
            {
                if (shown != null && shown != page && ViewOf(sel) != null && rememberedFrame != Time.frameCount) shown.SavedCursor = KeyOf(ViewOf(sel));
                cursor = page.SavedCursor;
            }
            bool samePage = shown == page;
            shown = page;
            if (extra) SetTitle();   // before the rows: the search's place in the header follows the title's width
            PageQueries = page.Queries;
            SideState = page.Side;
            var player = Pc ? Players.For(Pc) : null;
            BuildAndDraw(lines =>
            {
                var specs = KitBuild.Run(page.Owner ?? Window.Mod, player, page.Title, page.Build, Window, lines);
                foreach (var s in specs)
                    if (s.Kind == RowKind.GamePage)
                    {
                        // The game's own pages need the Tab menu's canvas: greyed here, logged once.
                        s.Enabled = false;
                        if (logged.Add("window gamepage " + Callbacks.Name(s.Owner) + "/" + s.Label))
                            ModdingToolkitPlugin.LogSource?.LogInfo($"[{Callbacks.Name(s.Owner)}] '{s.Label}': a game page can't open in a window (the Tab menu only); it's greyed");
                    }
                return specs;
            }, samePage);
            if (!Window.Active) return;   // a kept field's setter closed the window: nothing left to lay out
            AskDim();
            if (!keepCursor && Content) Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, 0f);
            UpdateFooter();
            // The panel is one for every page, so a new page starts at its top, before the cursor scrolls to a remembered row.
            if (!keepCursor && SideContent)
            {
                SideContent.anchoredPosition = new Vector2(SideContent.anchoredPosition.x, 0f);
                SideScroll.velocity = Vector2.zero;
            }
            PlaceCursor(cursor, cursorIndex, false, keepCursor && samePage);
            // Opened on its first row: from the very top. The view may not have its size yet, so scrolling to the row can't be trusted.
            if (!keepCursor && Content && CursorAtStart()) Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, 0f);
        }

        /// <summary>The cursor is where a page opened: on its first row, or in an ExtraWide window on its first picture.</summary>
        private bool CursorAtStart()
        {
            var sel = Selected;
            return sel && (sel == FirstSelectable() || (startCell && sel == startCell));
        }

        private int rememberedFrame = -1;

        protected override void RememberCursor(string key)
        {
            if (shown == null) return;
            shown.SavedCursor = key;
            rememberedFrame = Time.frameCount;   // the row pressed: Show mustn't overwrite it with the selection (a click elsewhere, the test seam)
        }

        protected override void OpenPage(PluginBase owner, string title, Action<MenuPage> build)
        {
            var h = history[TabIndex];
            var p = new Page { Owner = owner ?? Window.Mod, Title = title, Build = build };
            h.Add(p);
            Show(p, false);
        }

        protected override void OpenGamePage(PluginBase owner, string label, Func<ModPlayer, object> make) { }   // greyed in windows

        /// <summary>B or Esc: back a page, or close at a tab's top page.</summary>
        internal override void Escape()
        {
            if (KitField.Editing || EscapeAsk()) return;
            if (Wheel != null) { Wheel.Leave(false); return; }
            var h = history[TabIndex];
            if (h.Count > 1)
            {
                h.RemoveAt(h.Count - 1);
                Show(h[h.Count - 1], false);
                return;
            }
            Window.End(ModWindowEnd.ClosedByPlayer, null);
        }

        protected override string HintsLine(bool pad, bool arrows, out TMP_SpriteAsset asset)
        {
            if (Wheel == null) return KitHints.WindowLine(Pc, pad, arrows, HasTabs, Depth > 1, out asset);
            asset = null;
            return KitHints.WheelLine(pad, Wheel.HasCells);
        }

        /// <summary>
        /// Goes back a page, as B does, unless the mod's callback did something else itself: closed the window, showed another
        /// page, or asked for a rebuild (it shows something else on the same page).
        /// </summary>
        internal override void LeaveWheel(Action call)
        {
            var page = shown;
            Dirty = false;
            call();
            if (!Window.Active || shown != page) return;
            var h = history[TabIndex];
            if (!Dirty && h.Count > 1)
            {
                h.RemoveAt(h.Count - 1);
                Show(h[h.Count - 1], false);
            }
            else Dirty = true;
        }

        // =====================================================================================================
        // per frame
        // =====================================================================================================

        // Opened on its first row: the second draw, a frame later, must leave it at the very top too.
        private bool openedAtTop;

        /// <summary>Every frame while open. <paramref name="onTop"/>: nothing is over it, and it's the player's top window.</summary>
        internal void Tick(bool onTop)
        {
            Layout(false);
            if (shown != null && DrawnNarrow != Narrow) Dirty = true;   // sized after the first draw (split-screen, docked)
            if (onTop && !ConfirmBusy && Window.WantTab >= 0) { int t = Window.WantTab; Window.WantTab = -1; ShowTab(t); }   // not under a prompt or the question
            if (onTop)
            {
                var sel = Selected;
                if (sel && rootGo && sel.transform.IsChildOf(rootGo.transform)) ownSelected = sel;
                // LB/RB from the pad directly: the game's event system fires its LB/RB only while something is selected,
                // and a tab may have no row to select.
                if (Time.frameCount > openedFrame && !KitField.Editing && Wheel == null && Time.frameCount - KitField.PadClosedFrame > 1)
                {
                    if (PadPressed("UILB", ref lbActionId, "LB")) SwitchTab(-1);
                    else if (PadPressed("UIRB", ref rbActionId, "RB")) SwitchTab(1);
                }
            }
            if (Window.Options.RefreshSeconds > 0f && Time.unscaledTime >= nextAutoRefresh)
            {
                nextAutoRefresh = Time.unscaledTime + Window.Options.RefreshSeconds;
                Dirty = true;
            }
            if (Dirty && onTop && shown != null && !Busy() && !ConfirmOpen)
            {
                Show(shown, true);   // the question's row stays the one it answers
                if (openedAtTop)
                {
                    openedAtTop = false;
                    // The view may still have a wrong height here, when ScrollIntoView can't tell that the first row fits.
                    if (Content && CursorAtStart()) Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, 0f);
                }
            }
            TickRows(onTop);
            LogOpening();
            TickTabKeys();
            TickCloseGlyph();
            TickPill();
            if (onTop) TickAsk();
            if (onTop && Time.frameCount > openedFrame + 1 && CancelPressed()) Escape();
        }

        /// <summary>Once, when the opening's redraw and spare lines are done: what it cost, for a window with icon grids.</summary>
        private void LogOpening()
        {
            var s = OpenStats;
            if (s == null || Time.frameCount < openedFrame + 8) return;
            OpenStats = null;
            if (s.Made == 0) return;
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ModdingToolkitPlugin.LogSource?.LogDebug($"Kit window '{Window.Title}' opened: {s.Made} icon cells made, {s.Binds} binds (most on one cell {s.MostOnOne}), {s.Kept} not bound again for a new width; "
                + $"building the page {s.BuildTicks * ms:0.0} ms, making cells {s.CellTicks * ms:0.0} ms, layout {s.LayoutTicks * ms:0.0} ms");
        }

        /// <summary>A pad button (a Rewired action) pressed this frame by this window's player's pad (anyone's on the main menu).</summary>
        private bool PadPressed(string action, ref int id, string fed)
        {
            if (KitInput.PadFed(Pc, fed)) return true;
            try
            {
                if (!ReInput.isReady) return false;
                if (id == -2) id = ReInput.mapping.GetActionId(action);
                if (id < 0) return false;
                if (Pc)
                {
                    var rp = Pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    return rp != null && rp.GetButtonDown(id) && GameInput.LastActive(rp)?.type == ControllerType.Joystick;
                }
                foreach (var p in GameList.Items(ReInput.players.Players))
                    if (p != null && p.GetButtonDown(id) && GameInput.LastActive(p)?.type == ControllerType.Joystick) return true;
            }
            catch { }
            return false;
        }

        /// <summary>B on this window's player's pad (anyone's on the main menu). Esc is the keyboard's (KitKeys).</summary>
        private bool CancelPressed()
        {
            if (KitField.Editing || Time.frameCount - KitField.PadClosedFrame <= 1 || KitField.KeyEndedFrame == Time.frameCount) return false;
            if (KitInput.PadFed(Pc, "B")) return true;
            try
            {
                if (!ReInput.isReady) return false;
                if (cancelActionId == -2) cancelActionId = ReInput.mapping.GetActionId("UICancel");
                if (cancelActionId < 0) return false;
                if (Pc)
                {
                    var rp = Pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    return rp != null && rp.GetButtonDown(cancelActionId) && GameInput.LastActive(rp)?.type == ControllerType.Joystick;
                }
                foreach (var p in GameList.Items(ReInput.players.Players))
                    if (p != null && p.GetButtonDown(cancelActionId) && GameInput.LastActive(p)?.type == ControllerType.Joystick) return true;
            }
            catch { }
            return false;
        }

        internal override void ScrollText(float amount)
        {
            if (shown == null) return;
            if (SelectedView is TextViewView tv) { tv.Block.ScrollBy(amount); return; }
            if (info.Root && info.Root.gameObject.activeInHierarchy) info.ScrollBy(amount);
        }

        internal override float ColumnWidth => Content && Content.rect.width > 10f ? Content.rect.width : 900f;

        // =====================================================================================================
        // layout
        // =====================================================================================================

        /// <summary>Scale for the view (split-screen shrinks it), then the frame by placement and size; the rest keeps its place relative to the frame.</summary>
        private void Layout(bool force)
        {
            if (!root || !anchor) return;
            var size = root.rect.size;
            Rect hud = default(Rect);
            // An ExtraWide window doesn't make way for the money display: it needs the height.
            try { if (!extra) hud = HudInRoot(); } catch { }
            if (!force && (size - laidOutFor).sqrMagnitude < 0.25f && hud == hudSeen) return;
            if (size.x < 100f || size.y < 100f) return;
            if ((size - laidOutFor).sqrMagnitude >= 0.25f) ResetHudInset();   // another view size: measure again
            laidOutFor = size;
            hudSeen = hud;
            float k = Mathf.Clamp(Mathf.Min(size.x / 1600f, size.y / 900f), 0.45f, 1f);
            anchor.localScale = new Vector3(k, k, 1f);
            anchor.anchoredPosition = Vector2.zero;
            var avail = size / k;

            float padL = pages0.xMin - frame0.xMin, padR = frame0.xMax - pages0.xMax;
            float padT = frame0.yMax - pages0.yMax, padB = pages0.yMin - frame0.yMin;
            Rect f;
            var share = ViewShare();
            bool split = share.x < SplitShare || share.y < SplitShare;
            bool quarter = share.x < SplitShare && share.y < SplitShare;
            bool low = KitExtra.IsLow(share.x, share.y, SplitShare);
            iconCap = Window.Options.Size == ModWindowSize.Wide && split ? 3 : extra ? KitExtra.Of(split, quarter, low).Columns : int.MaxValue;
            splitView = split && (Window.Options.Size == ModWindowSize.Wide || extra);
            // A Wide window with a focus line in the whole screen: a taller frame and less above and below the rows.
            compact = Window.Options.Placement != ModWindowPlacement.DockedRight && Window.Options.Size == ModWindowSize.Wide && !split && Window.Options.FocusLine;
            if (extra)
            {
                LayoutExtra(avail, split, quarter, low, k);
                LayoutRows();
                return;
            }
            SetTitle();
            if (Window.Options.Placement == ModWindowPlacement.DockedRight)
            {
                float w = Mathf.Clamp(avail.x * 0.46f, Mathf.Min(560f + padL + padR, avail.x * 0.96f), 900f + padL + padR);
                float h = avail.y * 0.94f;
                f = new Rect(avail.x / 2f - w - avail.x * 0.015f, -h / 2f, w, h);
            }
            else
            {
                float fw, fh;
                switch (Window.Options.Size)
                {
                    case ModWindowSize.Small: fw = 0.5f; fh = 0.62f; break;
                    case ModWindowSize.Medium: fw = 0.7f; fh = 0.8f; break;
                    case ModWindowSize.Wide:
                        if (split) { fw = 0.5f; fh = 0.9f; }
                        else { fw = 0f; fh = compact ? 0.96f : 0.9f; }
                        break;
                    default: fw = 0.92f; fh = 0.9f; break;
                }
                float w = fw > 0f ? Mathf.Min(avail.x * fw, 1760f) : Mathf.Min(padL + padR + WideRows + 80f, avail.x * 0.96f);
                w = Mathf.Max(w, Mathf.Min(padL + padR + 480f, avail.x * 0.96f));
                float h = avail.y * fh;
                f = new Rect(-w / 2f, -h / 2f, w, h);
            }
            f = AvoidHud(f, k);
            var p = new Rect(f.xMin + padL, f.yMin + padB, Mathf.Max(100f, f.width - padL - padR), Mathf.Max(100f, f.height - padT - padB));
            KitLayoutMath.Place(frame, f);
            KitLayoutMath.Place(pages, p);
            if (Window.Options.Placement != ModWindowPlacement.DockedRight && Window.Options.Size == ModWindowSize.Wide && !split && Content && scrollView)
            {
                // The page's own insets and scrollbar aren't known up front: measure the rows and widen the frame by what's missing.
                // A page without rows yet hides its scrollbar and gives the rows its room (AutoHideAndExpandViewport): count it as shown.
                LayoutRebuilder.ForceRebuildLayoutImmediate(scrollView);
                float have = Content.rect.width;
                var sb = rowsScroll.verticalScrollbar;
                if (sb && rowsScroll.verticalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport)
                    have = Mathf.Min(have, scrollView.rect.width - ((RectTransform)sb.transform).rect.width - rowsScroll.verticalScrollbarSpacing);
                float more = Mathf.Min(WideRows - have, avail.x * 0.96f - f.width);
                if (Mathf.Abs(more) > 0.5f)
                {
                    f = new Rect(f.xMin - more / 2f, f.yMin, f.width + more, f.height);
                    p = new Rect(p.xMin - more / 2f, p.yMin, p.width + more, p.height);
                    KitLayoutMath.Place(frame, f);
                    KitLayoutMath.Place(pages, p);
                }
            }
            // The title on the frame's middle, where its header plate is (the Options screen's sits right of its mascot).
            var tsize = new Vector2(Mathf.Min(title0.width * 1.6f, p.width), title0.height);
            var tc = new Vector2(f.center.x, f.yMax - (frame0.yMax - title0.center.y));
            KitLayoutMath.Place(titleRT, new Rect(tc - tsize / 2f, tsize));
            if (closeRT) PlaceFooter(p, f);
            tabsRoom = p.width - 12f;
            if (bar && tabName) SlideTabs();
            else if (bar && tabButtons.Count > 0)
            {
                float each = TextTabWidth(1f);
                foreach (var b in tabButtons) { var r = (RectTransform)b.transform; r.sizeDelta = new Vector2(each, r.sizeDelta.y); }
            }
            LayoutRows();
        }

        /// <summary>The end of a layout: the page under it, and rows whose columns go by the width.</summary>
        private void LayoutRows()
        {
            if (shown != null) LayoutPage();
            foreach (var v in views) if (v is ItemRowView || v is ColumnsView) Dirty = true;   // columns may come or go with the width
        }

        protected override void LayoutPage()
        {
            if (!scrollView) return;
            long from = OpenStats != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            LayoutRebuilder.ForceRebuildLayoutImmediate(Content);
            float rows = 0f;
            foreach (var v in views) if (v.Root && v.Root.gameObject.activeSelf && v.Spec?.Side != true) rows += v.Root.rect.height;
            var parent = scrollView.parent as RectTransform;
            float span = parent ? parent.rect.height * (scrollView.anchorMax.y - scrollView.anchorMin.y) : scrollView.rect.height;
            float total = span + (svMax0.y - svMin0.y);
            float bottom = svMin0.y, top = svMax0.y - LayoutTabName();
            float nameH = svMax0.y - top;
            float bandH = BandNow();
            band.gameObject.SetActive(true);
            band.offsetMin = new Vector2(svMin0.x, bottom);
            band.offsetMax = new Vector2(svMax0.x, bottom + bandH);
            float focusH = LayoutFocusLine(bottom + bandH);
            float rowsBottom = bottom + bandH + focusH + KitLayout.InfoGap;
            float rowsTop = top;
            if (infoLines.Count > 0)
            {
                info.Root.gameObject.SetActive(true);
                float rightInset = rowsScroll && rowsScroll.viewport ? Mathf.Max(0f, scrollView.rect.width - rowsScroll.viewport.rect.width) : KitLayout.RightMargin;
                info.Root.offsetMin = new Vector2(svMin0.x, top - 10f);
                info.Root.offsetMax = new Vector2(svMax0.x - rightInset, top);
                float h = KitText.FitInfo(info, infoLines, total - nameH - bandH - focusH - KitLayout.InfoGap - rows, total, KitPageView.FirstRowIsHeader(views), out float gap, out infoNeeded);
                info.Root.offsetMin = new Vector2(svMin0.x, top - h);
                info.Scroll.verticalNormalizedPosition = 1f;
                rowsTop = top - h - gap;
            }
            else { info.Root.gameObject.SetActive(false); infoNeeded = 0f; }
            var rowsMax = new Vector2(svMax0.x - SideRoomTaken, svMax0.y);   // the side panel is beside pinned chips and the rows
            PlaceSide(rowsBottom, rowsTop);
            rowsTop = PinRows(scrollView, svMin0, rowsMax, rowsTop);
            scrollView.offsetMin = new Vector2(svMin0.x, rowsBottom);
            scrollView.offsetMax = new Vector2(rowsMax.x, rowsTop);
            hintsKey = null;
            if (OpenStats != null) OpenStats.LayoutTicks += System.Diagnostics.Stopwatch.GetTimestamp() - from;
        }

        // =====================================================================================================
        // icon tabs
        // =====================================================================================================

        /// <summary>The rows' width of a Wide window: five 150 cells, their gaps and the grid's margins, and a unit or two to spare.</summary>
        private const float WideRows = 5f * KitList.CellSize + 4f * KitList.CellGap + KitLayout.LeftInset + KitLayout.RightMargin + 2f;
        private const float TabNameHeight = 44f, IconTabGap = 6f;
        private TMP_Text tabName;
        private float tabsRoom, iconTabSize;
        private int firstTab;
        private int iconCap = int.MaxValue;
        private bool compact;                      // see Layout

        private bool extra, splitView;             // ExtraWide, not docked; a Wide or ExtraWide window in split screen
        private bool[] dimmed;                     // the icon tabs their Dim greys, or null

        internal override int IconColumnsCap => iconCap;
        internal override bool SplitView => splitView;

        private const float TabTextLeast = 14f;
        private float tabText0;                    // the name tabs' largest text, as the game's

        /// <summary>A name tab's width: the game's, <paramref name="grow"/> times as wide, or less where they don't all fit.</summary>
        private float TextTabWidth(float grow) =>
            Mathf.Min((tabWidth0 > 0f ? tabWidth0 : 157f) * grow, (tabsRoom - TabKeysWidth) / tabButtons.Count - 6f);

        /// <summary>An ExtraWide window's name tabs, grown as its chips and texts are; returns the row's height. The game's own
        /// layout group gives them their width, so without this they have none.</summary>
        private float SizeTextTabs()
        {
            float k = metrics.K, high = Mathf.Min(KitTabMath.Most, barHeight * k), wide = Mathf.Max(1f, TextTabWidth(k));
            foreach (var b in tabButtons)
            {
                if (!b) continue;
                ((RectTransform)b.transform).sizeDelta = new Vector2(wide, high);
                var t = b.GetComponentInChildren<TMP_Text>(true);
                if (t) { t.fontSizeMin = TabTextLeast * k; t.fontSizeMax = tabText0 * k; }
            }
            SizeTabKeys(high);
            bar.sizeDelta = new Vector2(0f, high);
            return high;
        }

        /// <summary>An ExtraWide window's tabs at the size the row and the view allow (<see cref="KitTabMath.Size"/>), under the header.</summary>
        private void SizeIconTabs(bool split, float scale)
        {
            float pixels = bar.rect.width > 1f ? KitHost.OnScreen(bar).width / bar.rect.width : scale;
            iconTabSize = KitTabMath.Size(tabsRoom - TabKeysWidth, tabButtons.Count, IconTabGap, pixels, split);
            float margin = iconTabSize < 64f ? 4f : 8f;
            foreach (var b in tabButtons)
            {
                if (!b) continue;
                ((RectTransform)b.transform).sizeDelta = new Vector2(iconTabSize, iconTabSize);
                if (b.transform.Find("Icon") is RectTransform art) KitText.Stretch(art, margin, margin, margin, margin);
            }
            SizeTabKeys(iconTabSize);
            bar.sizeDelta = new Vector2(0f, iconTabSize);
            bar.anchoredPosition = new Vector2(0f, -(metrics.Header + metrics.Gap + iconTabSize / 2f));
        }

        /// <summary>Asks every icon tab's <see cref="ModIconTab.Dim"/> and draws the answer.</summary>
        private void AskDim()
        {
            if (!tabName) return;
            for (int i = 0; i < tabButtons.Count && i < Window.Tabs.Count; i++)
            {
                var ask = Window.Tabs[i].Dim;
                if (ask == null || !tabButtons[i]) continue;
                bool dim = false;
                Callbacks.Guard(Window.Mod, $"whether the tab '{Window.Tabs[i].Title}' is dim", () => dim = ask());
                if (dimmed == null) dimmed = new bool[Window.Tabs.Count];
                dimmed[i] = dim;
                var go = tabButtons[i].gameObject;
                var group = go.GetComponent<CanvasGroup>();
                if (!group) group = go.AddComponent<CanvasGroup>();
                group.alpha = dim ? DimAlpha : 1f;
            }
        }

        private const float DimAlpha = 0.4f;

        private void MakeIconTabs(RectTransform barRT)
        {
            iconTabSize = Mathf.Clamp(barHeight, 48f, 72f);
            for (int i = 0; i < Window.Tabs.Count; i++)
            {
                var tab = Window.Tabs[i];
                var rt = KitText.NewUI("Tab " + (i + 1) + ButtonCloner.Suffix, barRT);
                rt.sizeDelta = new Vector2(iconTabSize, iconTabSize);
                var back = rt.gameObject.AddComponent<Image>();
                back.sprite = tabHidden;
                back.type = Image.Type.Sliced;
                back.raycastTarget = true;
                var b = rt.gameObject.AddComponent<Button>();
                b.transition = Selectable.Transition.None;
                b.targetGraphic = back;
                b.navigation = new Navigation { mode = Navigation.Mode.None };
                int k = i;
                b.onClick.AddListener(GameDelegate.Ui(() => ClickTab(k)));
                var sprite = tab.Icon != null ? KitIcons.ForRow(tab.Icon, Window.Mod) : null;
                if (sprite)
                {
                    var art = KitText.NewUI("Icon", rt);
                    var img = art.gameObject.AddComponent<Image>();
                    img.sprite = sprite; img.preserveAspect = true; img.raycastTarget = false;
                    KitText.Stretch(art, 8f, 8f, 8f, 8f);
                }
                else
                {
                    // No picture to show: the title's first letter.
                    var t = KitText.NewText("Letter", rt, tab.Title.Length > 0 ? GameFont.Clean(tab.Title.Substring(0, 1)) : "?", KitLayout.HeaderSize,
                                            KitLayout.Paper, TextAlignmentOptions.Center, Style);
                    KitText.Stretch(t.rectTransform, 0f, 0f, 0f, 0f);
                }
                tabButtons.Add(b);
            }
        }

        private void MakeTabName(Transform area)
        {
            tabName = KitText.NewText("Kit tab title (ModdingToolkit)", area, "", KitLayout.HeaderSize, KitLayout.Ink, TextAlignmentOptions.Midline, Style);
            tabName.enableWordWrapping = false; tabName.overflowMode = TextOverflowModes.Ellipsis;
            var rt = tabName.rectTransform;
            rt.anchorMin = new Vector2(scrollView.anchorMin.x, scrollView.anchorMax.y);
            rt.anchorMax = scrollView.anchorMax;
            rt.pivot = new Vector2(0.5f, 1f);
        }

        /// <summary>Places the chosen tab's title at the top of the page; returns its height, 0 without icon tabs or in a compact window.</summary>
        private float LayoutTabName()
        {
            if (!tabName) return 0f;
            tabName.gameObject.SetActive(!compact && !extra);
            if (compact || extra) return 0f;
            tabName.rectTransform.offsetMin = new Vector2(svMin0.x, svMax0.y - TabNameHeight);
            tabName.rectTransform.offsetMax = new Vector2(svMax0.x, svMax0.y);
            return TabNameHeight;
        }

        /// <summary>Shows as many icon tabs as fit, slid as far as the chosen one needs to be in view.</summary>
        private void SlideTabs()
        {
            if (!tabName) return;
            int n = tabButtons.Count;
            int fit = Mathf.Max(1, Mathf.FloorToInt((tabsRoom - TabKeysWidth + IconTabGap) / (iconTabSize + IconTabGap)));
            firstTab = KitGridMath.Slide(n, fit, TabIndex, firstTab, extra ? 1 : 0);
            for (int i = 0; i < n; i++)
                if (tabButtons[i]) tabButtons[i].gameObject.SetActive(i >= firstTab && i < firstTab + fit);
        }

        // =====================================================================================================
        // the focus line
        // =====================================================================================================

        private RectTransform focusLine;
        private TMP_Text focusName, focusHelp;
        private const float FocusNameHeight = 44f;

        private void MakeFocusLine(Transform area)
        {
            focusLine = KitText.NewUI("Kit focus line (ModdingToolkit)", area);
            focusLine.anchorMin = band.anchorMin; focusLine.anchorMax = band.anchorMax; focusLine.pivot = band.pivot;
            var rule = KitText.Rule(focusLine, KitLayout.LeftInset, KitLayout.RightMargin, 0f, 2f, KitLayout.BandRule);
            var rrt = rule.rectTransform;
            rrt.anchorMin = new Vector2(0f, 1f); rrt.anchorMax = new Vector2(1f, 1f); rrt.pivot = new Vector2(0.5f, 1f);
            rrt.offsetMin = new Vector2(KitLayout.LeftInset, -2f); rrt.offsetMax = new Vector2(-KitLayout.RightMargin, 0f);
            if (extra) rule.gameObject.SetActive(false);
            focusName = FocusText("Name", KitLayout.HeaderSize, KitLayout.Ink, 2f, FocusNameHeight);
            focusHelp = FocusText("Help", KitLayout.HelpSize, KitLayout.HelpInk, 2f + FocusNameHeight, KitLayout.HelpHeight);
            focusLine.gameObject.SetActive(false);
        }

        private TMP_Text FocusText(string name, float size, Color ink, float fromTop, float height)
        {
            var t = KitText.NewText(name, focusLine, "", size, ink, TextAlignmentOptions.Midline, Style);
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Ellipsis;
            var rt = t.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(KitLayout.LeftInset, -fromTop - height);
            rt.offsetMax = new Vector2(-KitLayout.RightMargin, -fromTop);
            return t;
        }

        /// <summary>Places the focus line over <paramref name="bottom"/> on a page with a grid; returns its height, 0 without one.</summary>
        private float LayoutFocusLine(float bottom)
        {
            if (!focusLine) return 0f;
            bool grid = false;
            foreach (var b in Bodies()) if (b.IsGrid) { grid = true; break; }
            focusLine.gameObject.SetActive(grid);
            if (!grid) return 0f;
            if (extra)
            {
                float line = LayoutNameLine();
                if (metrics.NameBeside) return line;   // placed beside the tabs, not over the band
                focusLine.offsetMin = new Vector2(svMin0.x, bottom);
                focusLine.offsetMax = new Vector2(svMax0.x, bottom + line);
                return line;
            }
            var share = ViewShare();
            bool quarter = share.x < SplitShare && share.y < SplitShare;
            bool oneLine = quarter || compact;   // compact: the help follows the name (ShowFocus)
            focusHelp.gameObject.SetActive(!oneLine);
            float h = 2f + FocusNameHeight + (oneLine ? 0f : KitLayout.HelpHeight);
            focusLine.offsetMin = new Vector2(svMin0.x, bottom);
            focusLine.offsetMax = new Vector2(svMax0.x, bottom + h);
            return h;
        }

        protected override bool CellHelpElsewhere => Window.Options.FocusLine;

        protected override void ShowFocus(KitRowView v)
        {
            if (!focusLine || !focusLine.gameObject.activeSelf) return;
            if (extra) { ShowName(v); return; }
            var s = v?.Spec;
            var item = s?.Kind == RowKind.Cell ? s.Item : null;
            string name = item == null ? "" : GameFont.Clean(item.Label ?? "");
            string help = item == null ? "" : GameFont.Clean(s.Help ?? s.ListSpec?.Help ?? "", false);
            if (compact && help.Length > 0) name += ": <size=" + (int)KitLayout.HelpSize + ">" + help.Replace('\n', ' ') + "</size>";
            if (focusName.text != name) focusName.text = name;
            if (focusHelp.text != help) focusHelp.text = help;
        }

        /// <summary>A view under this share of the screen's width or height is a split screen's.</summary>
        private const float SplitShare = 0.75f;

        internal override void ViewKind(out bool split, out bool quarter, out bool low)
        {
            var share = ViewShare();
            split = share.x < SplitShare || share.y < SplitShare;
            quarter = share.x < SplitShare && share.y < SplitShare;
            low = KitExtra.IsLow(share.x, share.y, SplitShare);
        }

        /// <summary>The share of the screen's width and height the view takes (1, 1 when it can't be told).</summary>
        private Vector2 ViewShare()
        {
            try
            {
                if (!root || Screen.width <= 0 || Screen.height <= 0) return Vector2.one;
                var c = new Vector3[4];
                GameArrays.WorldCorners(root, c);
                var canvas = root.GetComponentInParent<Canvas>()?.rootCanvas;
                Camera camera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                var a = RectTransformUtility.WorldToScreenPoint(camera, c[0]);
                var b = RectTransformUtility.WorldToScreenPoint(camera, c[2]);
                return new Vector2(Mathf.Abs(b.x - a.x) / Screen.width, Mathf.Abs(b.y - a.y) / Screen.height);
            }
            catch { return Vector2.one; }
        }

        /// <summary>The frame's rect in the view, in screen pixels (for the test seam's screenshots and checks).</summary>
        internal Rect FrameOnScreen()
        {
            if (!frame) return default(Rect);
            var c = new Vector3[4];
            GameArrays.WorldCorners(frame, c);
            var cam = frame.GetComponentInParent<Canvas>()?.rootCanvas;
            Camera camera = cam && cam.renderMode != RenderMode.ScreenSpaceOverlay ? cam.worldCamera : null;
            var a = RectTransformUtility.WorldToScreenPoint(camera, c[0]);
            var b = RectTransformUtility.WorldToScreenPoint(camera, c[2]);
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }

        // =====================================================================================================
        // row widths and the footer
        // =====================================================================================================

        /// <summary>Button rows (actions, sub-pages) as wide as their text, between a minimum and a maximum; every other row fills the width.</summary>
        protected override void SizeRow(KitRowView v)
        {
            if (!v.Root) return;
            var le = v.Root.GetComponent<LayoutElement>() ?? v.Root.gameObject.AddComponent<LayoutElement>();
            if (le.ignoreLayout) return;
            var k = v.Spec?.Kind;
            if (v is ButtonRowView b && (k == RowKind.Button || k == RowKind.SubMenu || k == RowKind.GamePage || k == RowKind.Root))
            {
                float most = Mathf.Max(KitLayout.WindowButtonMin, Mathf.Min(KitLayout.WindowButtonMax, WidthOf(v.Spec) - KitLayout.RightMargin));
                float least = KitLayout.WindowButtonMin;
                if (v.Spec.Side)
                {
                    // The panel can be narrower than the least button.
                    most = Mathf.Min(KitLayout.WindowButtonMax, WidthOf(v.Spec) - KitLayout.RightMargin);
                    least = Mathf.Min(least, most);
                }
                le.preferredWidth = Mathf.Clamp(b.NaturalWidth(), least, most);
                le.flexibleWidth = 0f;
            }
            else { le.preferredWidth = -1f; le.flexibleWidth = 1f; }
        }

        private Button footerButton;
        private RectTransform footerRT;
        private CanvasGroup footerGroup;
        private const float FooterGap = 40f;

        /// <summary>The footer action is the end of the cursor's round through the rows (as the Tab menu's Back is).</summary>
        internal override Selectable BackButton => footerButton && footerButton.gameObject.activeInHierarchy ? footerButton : null;

        /// <summary>A copy of the Close button (the Options screen's art) without its controller glyph: the window's main action.</summary>
        private void MakeFooter(Button close, KitFooterAction a)
        {
            var go = UnityEngine.Object.Instantiate(close.gameObject, close.transform.parent, false);
            foreach (var anim in go.GetComponentsInChildren<Animation>(true)) if (anim && anim.gameObject != go) UnityEngine.Object.DestroyImmediate(anim.gameObject);
            foreach (var c in go.GetComponentsInChildren<Component>(true))
                if (c && c.gameObject != go && c.GetType().Name.IndexOf("Glyph", StringComparison.OrdinalIgnoreCase) >= 0) UnityEngine.Object.DestroyImmediate(c.gameObject);
            foreach (Transform c in go.transform)
                if (c && c.name.IndexOf("Glyp", StringComparison.OrdinalIgnoreCase) >= 0) UnityEngine.Object.DestroyImmediate(c.gameObject);
            ButtonCloner.StripLocalizers(go);
            ButtonCloner.SetLabel(go, GameFont.Clean(a.Label ?? ""), false);
            go.name = "Footer: " + a.Label + ButtonCloner.Suffix;
            footerButton = go.GetComponent<Button>();
            footerButton.onClick = new Button.ButtonClickedEvent();
            footerButton.onClick.AddListener(GameDelegate.Ui(PressFooter));
            footerButton.interactable = true;
            footerRT = (RectTransform)go.transform;
            footerGroup = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
            go.AddComponent<KitScroll>().Host = this;   // the right stick still scrolls the text with the cursor here
            UpdateFooter();
        }

        /// <summary>The footer action's reason not to act now, or null.</summary>
        private string FooterReason()
        {
            var a = Window.Options.Footer;
            if (a?.Reason == null) return null;
            try { return a.Reason(); } catch (Exception e) { Once("footer reason", "Kit window: the footer action's check failed: " + e.Message); return null; }
        }

        /// <summary>Greyed while it can't act (still focusable: its help says why).</summary>
        private void UpdateFooter()
        {
            if (!footerButton) return;
            FooterEnabled = FooterReason() == null;
            if (footerGroup) { footerGroup.alpha = FooterEnabled ? 1f : KitLayout.GreyAlpha; footerGroup.interactable = true; footerGroup.blocksRaycasts = true; }
        }

        internal bool FooterEnabled { get; private set; }
        internal string FooterLabel => footerButton ? Window.Options.Footer?.Label : null;
        internal Button FooterButton => footerButton;

        /// <summary>A press on the footer action (A or Enter on it, a click): acts when it can.</summary>
        internal void PressFooter()
        {
            if (!KitWindows.IsTop(this) || !KitStack.OnTop(this) || ConfirmBusy || KitField.Editing) return;
            UpdateFooter();
            if (!FooterEnabled) return;
            try { Window.Options.Footer?.Press?.Invoke(); }
            catch (Exception e) { Once("footer press", "Kit window: the footer action failed: " + e); }
        }

        protected override string OtherHelp()
        {
            if (!footerButton || Selected != footerButton.gameObject) return null;
            return FooterReason() ?? Window.Options.Footer?.Help;
        }

        protected override bool OtherHasHelp => footerButton && Window.Options.Footer != null;

        /// <summary>The controller glyph of a footer button kept at its place from the button's left edge when the button widens.</summary>
        private static void PinGlyph(RectTransform button, float width)
        {
            if (!button) return;
            foreach (Transform c in button)
            {
                if (!c || c.name.IndexOf("Glyp", StringComparison.OrdinalIgnoreCase) < 0 || !(c is RectTransform rt)) continue;
                if (Mathf.Abs(rt.anchorMin.x - 0.5f) > 0.01f || Mathf.Abs(rt.anchorMax.x - 0.5f) > 0.01f) continue;
                var pos = rt.anchoredPosition;
                rt.anchorMin = new Vector2(0f, rt.anchorMin.y); rt.anchorMax = new Vector2(0f, rt.anchorMax.y);
                rt.anchoredPosition = new Vector2(pos.x + width / 2f, pos.y);
            }
        }

        /// <summary>A footer button's width: the game's 200, or wider for a longer label.</summary>
        private float FooterWidth(Button b)
        {
            var t = b ? b.GetComponentInChildren<TMP_Text>(true) : null;
            if (!t || string.IsNullOrEmpty(t.text)) return Mathf.Max(close0.width, KitLayout.FooterButtonMin);
            float size = t.enableAutoSizing ? t.fontSizeMax : t.fontSize;
            float was = t.fontSize; bool auto = t.enableAutoSizing;
            t.enableAutoSizing = false; t.fontSize = size;
            float w = t.GetPreferredValues(t.text).x;
            t.fontSize = was; t.enableAutoSizing = auto;
            var trt = t.rectTransform;
            float inset = Mathf.Max(0f, -trt.sizeDelta.x) + t.margin.x + t.margin.z;   // the label's own inset in the button (76 on 1.2)
            return Mathf.Max(Mathf.Max(close0.width, KitLayout.FooterButtonMin), w + inset + 24f);
        }

        /// <summary>The footer: [main action] [Close or Cancel], each sized to its label, centred under the page.</summary>
        private void PlaceFooter(Rect p, Rect f)
        {
            float cy = f.yMin + (close0.center.y - frame0.yMin), h = close0.height;
            float cw = FooterWidth(closeButton);
            float fw = footerButton ? FooterWidth(footerButton) : 0f;
            float total = cw + (footerButton ? fw + FooterGap : 0f);
            float x = p.center.x - total / 2f;
            if (footerRT)
            {
                KitLayoutMath.Place(footerRT, new Rect(x, cy - h / 2f, fw, h));
                x += fw + FooterGap;
            }
            KitLayoutMath.Place(closeRT, new Rect(x, cy - h / 2f, cw, h));
        }

        private readonly List<GameObject> closeGlyphs = new List<GameObject>();
        private bool? glyphsShown;

        /// <summary>The pad's picture on Close shows only to a pad.</summary>
        private void TickCloseGlyph()
        {
            if (closeGlyphs.Count == 0) return;
            bool pad = PadActive();
            if (glyphsShown == pad) return;
            glyphsShown = pad;
            foreach (var g in closeGlyphs) if (g) g.SetActive(pad);
        }

        internal IList<Button> TabButtons => tabButtons;
        /// <summary>What closes the window by a click: Close, or an ExtraWide window's x.</summary>
        internal Button CloseButton => extra ? xButton : closeButton;
        internal RectTransform TitleRect => titleRT;
        /// <summary>The title's text centre on screen in pixels (its letters, not its rect), for the test seam.</summary>
        internal float TitleTextCentre()
        {
            if (!titleText) return 0f;
            titleText.ForceMeshUpdate();
            var b = titleText.textBounds;
            var c = titleText.rectTransform.TransformPoint(b.center);
            var rc = titleText.GetComponentInParent<Canvas>()?.rootCanvas;
            Camera cam = rc && rc.renderMode != RenderMode.ScreenSpaceOverlay ? rc.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(cam, c).x;
        }
    }
}
