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
    internal sealed class KitPageView : KitHost
    {
        internal readonly UIPlayerBasedSandBoxMenuCanvas Canvas;
        internal readonly UIPlayerBasedSandBoxTextMenu TextMenu;
        internal readonly Button Back;

        private readonly RectTransform scrollView, menuArea;
        private readonly Vector2 svMin0, svMax0;
        private readonly KitText.Block info;
        private bool laidOut;

        /// <summary>The kit page on screen; null while the menu is closed or shows one of the game's menus.</summary>
        internal ToolkitMenuPage Shown { get; private set; }

        private KitPageView(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc, UIPlayerBasedSandBoxTextMenu tm, RectTransform content,
                            UIPlayerBasedSandBoxTextMenuButton prefab, Button back, PluginBase plugin)
        {
            Canvas = canvas; Pc = pc; TextMenu = tm; Content = content; ButtonPrefab = prefab; Back = back; Plugin = plugin;
            Style = KitPrefabs.ButtonTitle[prefab];
            rowsScroll = content.GetComponentInParent<ScrollRect>();
            scrollView = rowsScroll ? (RectTransform)rowsScroll.transform : content;
            menuArea = scrollView.parent as RectTransform;
            svMin0 = scrollView.offsetMin; svMax0 = scrollView.offsetMax;
            content.gameObject.AddComponent<KitScroll>().Host = this;
            // The right stick also scrolls the text with the cursor on Back, which sits outside the rows.
            if (back && !back.GetComponent<KitScroll>()) back.gameObject.AddComponent<KitScroll>().Host = this;

            var host = menuArea ? (Transform)menuArea : scrollView;
            info = KitText.Block.Make("Kit text area (ModdingToolkit)", host, KitLayout.InfoSize, Style, KitLayout.LeftInset - 8f, 10f);
            // Page info, not a row: smaller than notes, the notes' ink softened, italic, straight on the page.
            info.Text.color = KitLayout.InfoInk;
            info.Text.fontStyle = FontStyles.Italic;
            info.Back.color = new Color(0f, 0f, 0f, 0f);   // no panel: the text sits on the page (owner); the clear back still takes the wheel
            info.Root.anchorMin = new Vector2(scrollView.anchorMin.x, scrollView.anchorMax.y);
            info.Root.anchorMax = scrollView.anchorMax;
            info.Root.pivot = new Vector2(0.5f, 1f);
            info.Root.gameObject.SetActive(false);

            MakeBand(host);
            band.anchorMin = scrollView.anchorMin;
            band.anchorMax = new Vector2(scrollView.anchorMax.x, scrollView.anchorMin.y);
            band.pivot = new Vector2(0.5f, 0f);
        }

        /// <summary>The kit for one Tab menu, or null (logged once) when its parts aren't there.</summary>
        internal static KitPageView Make(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc, UIPlayerBasedSandBoxTextMenu tm, PluginBase plugin)
        {
            var content = tm ? KitPrefabs.TextContent[tm] : null;
            var prefab = tm ? KitPrefabs.TextButtonPrefab[tm] : null;
            var back = canvas ? KitPrefabs.CanvasBack[canvas] : null;
            if (!content || !prefab || !back)
            {
                Once("parts", $"Mods menu: the Sandbox screen lacks a part the kit needs (content {(bool)content}, button {(bool)prefab}, back {(bool)back}); the menu shows no rows");
                return null;
            }
            return new KitPageView(canvas, pc, tm, content, prefab, back, plugin);
        }

        internal override bool HasPage => Shown != null;
        internal override GameObject Selected => Canvas ? Canvas.GetSelected() : null;
        protected override void SetSelected(GameObject go) { if (Canvas) Canvas.SetSelected(go); }
        internal override Selectable BackButton => Back;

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
            Shown = page;
            PageQueries = page.Queries;
            SideState = page.Side;
            BuildAndDraw(page.BuildRows, samePage);
            if (!keepCursor) Content.anchoredPosition = new Vector2(Content.anchoredPosition.x, 0f);
            var first = FirstSelectable() ?? Back.gameObject;
            try { TextMenu.SetFirstSelected(first, false); } catch { }
            PlaceCursor(cursor, cursorIndex, onBack, keepCursor && samePage);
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

        protected override void RememberCursor(string key) { if (Shown != null) Shown.SavedCursor = key; }

        protected override void OpenPage(PluginBase owner, string title, Action<MenuPage> build) =>
            Canvas.DisplayMenu(new ToolkitMenuPage(Canvas, title, owner, Pc, build).Menu);

        protected override void OpenRoot(RowSpec s)
        {
            var e = s.Entry;
            if (e == null) return;
            if (Shown != null) Shown.CursorEntry = e;
            if (e.Run != null) MenuCanvases.RunAction(Pc, e);
            else if (e.Build != null) Canvas.DisplayMenu(new ToolkitMenuPage(Canvas, e.Title, e.Owner, Pc, e.Build).Menu);
            else OpenGamePage(e.Owner, e.Title, e.Make);
        }

        protected override void OpenGamePage(PluginBase owner, string label, Func<ModPlayer, object> make)
        {
            var player = Player;
            var made = Callbacks.Guard<object>(owner, $"menu row '{label}'", () => make?.Invoke(player), null);
            if (made is SandboxMenuBase menu) Canvas.DisplayMenu(menu);
            else if (made != null && logged.Add("gamepage " + label))
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(owner)}] GamePage '{label}' returned a {made.GetType().FullName}, not a SandboxMenuBase");
        }

        /// <summary>Esc: the game's Back, on a kit page or one of the game's own pages (up a page, or closed at the root).</summary>
        internal override void Escape()
        {
            var back = KitPrefabs.CanvasBack[Canvas];
            if (back && back.gameObject.activeInHierarchy && back.interactable) back.onClick.Invoke();
        }

        /// <summary>Sizes the text area (its lines, within the space the rows leave) and the help band; the rows' view takes the rest.</summary>
        protected override void LayoutPage()
        {
            if (!scrollView) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(Content);
            float rows = 0f;
            foreach (var v in views) if (v.Root && v.Root.gameObject.activeSelf) rows += v.Root.rect.height;
            float span = menuArea ? menuArea.rect.height * (scrollView.anchorMax.y - scrollView.anchorMin.y) : scrollView.rect.height;
            float total = span + (svMax0.y - svMin0.y);
            float bottom = svMin0.y, top = svMax0.y;

            float bandH = BandNow();
            band.gameObject.SetActive(true);
            band.offsetMin = new Vector2(svMin0.x, bottom);
            band.offsetMax = new Vector2(svMax0.x, bottom + bandH);
            float rowsBottom = bottom + bandH + KitLayout.InfoGap;

            float rowsTop = top;
            if (infoLines.Count > 0)
            {
                info.Root.gameObject.SetActive(true);
                float rightInset = rowsScroll && rowsScroll.viewport ? Mathf.Max(0f, scrollView.rect.width - rowsScroll.viewport.rect.width) : KitLayout.RightMargin;
                info.Root.offsetMin = new Vector2(svMin0.x, top - 10f);
                info.Root.offsetMax = new Vector2(svMax0.x - rightInset, top);
                float h = KitText.FitInfo(info, infoLines, total - bandH - KitLayout.InfoGap - rows, total, FirstRowIsHeader(views), out float gap, out infoNeeded);
                info.Root.offsetMin = new Vector2(svMin0.x, top - h);
                info.Scroll.verticalNormalizedPosition = 1f;
                rowsTop = top - h - gap;
                InfoGapShown = gap;
            }
            else { info.Root.gameObject.SetActive(false); infoNeeded = 0f; }
            rowsTop = PinRows(scrollView, svMin0, svMax0, rowsTop);
            scrollView.offsetMin = new Vector2(svMin0.x, rowsBottom);
            scrollView.offsetMax = new Vector2(svMax0.x, rowsTop);
            laidOut = true;
            hintsKey = null;
        }

        /// <summary>The gap between the text area and the rows' top as last laid out (for the test seam).</summary>
        internal float InfoGapShown;
        internal RectTransform InfoRoot => info.Root && info.Root.gameObject.activeSelf ? info.Root : null;

        internal static bool FirstRowIsHeader(List<KitRowView> rows)
        {
            foreach (var v in rows) if (v.Root && v.Root.gameObject.activeSelf && v.Spec?.Side != true) return v is HeaderView;
            return false;
        }

        /// <summary>The right stick or Page Up/Down: the focused text view, else the text area.</summary>
        internal override void ScrollText(float amount)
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
            if (Dirty && onTop && !Busy()) Show(Shown, true);
            TickRows(onTop);
        }
    }
}
