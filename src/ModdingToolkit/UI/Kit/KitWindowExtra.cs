using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// An ExtraWide window's own look (<see cref="KitExtra"/>): a plate of the toolkit's in place of the Options art, a header
    /// with the title, the search and an x, a name line under the pictures and the keys on a pill under the window. Everything
    /// here is behind <c>extra</c>; other windows keep the Options screen's look. Main thread.
    /// </summary>
    internal sealed partial class KitWindowView
    {
        private KitExtra metrics = KitExtra.Of(false, false);
        private float nameLeft;   // where the name starts when it's beside the tabs
        private float freeH;      // left free under the window (ModWindowOptions.FreeBottom)
        private Button xButton;
        private KitHintPill pill;
        private static Sprite plateSprite;
        private static bool chainLogged;
        private static readonly Color PlateDark = new Color32(0x4E, 0x27, 0x00, 0xFF), PlateRim = new Color32(0xE4, 0xAA, 0x28, 0xFF);

        internal override KitExtra? Extra => extra ? metrics : (KitExtra?)null;

        /// <summary>The plate: a dark outline, a light rim and a dark line round the page's gold, the corners round.</summary>
        private static Sprite PlateSprite()
        {
            if (plateSprite) return plateSprite;
            plateSprite = KitColourWheel.Drawn(64, (x, y) =>
            {
                const float half = 32f, radius = 24f;
                float qx = Mathf.Abs(x - half) - (half - radius), qy = Mathf.Abs(y - half) - (half - radius);
                float outside = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f));
                float depth = radius - outside - Mathf.Min(Mathf.Max(qx, qy), 0f);   // how far in from the edge
                var c = depth < 6f ? PlateDark : depth < 16f ? PlateRim : depth < 21f ? PlateDark : PageGold;
                c.a = Mathf.Clamp01(depth + 0.5f);
                return c;
            }, new Vector4(28f, 28f, 28f, 28f));
            return plateSprite;
        }

        /// <summary>The window's objects changed over to this look, once, as it's built.</summary>
        private void BuildExtra(RectTransform anchorRT, Image frameImg, RectTransform pagesRT, RectTransform srcPage)
        {
            frameImg.sprite = PlateSprite();
            frameImg.type = Image.Type.Sliced;
            frameImg.pixelsPerUnitMultiplier = 1f;
            frameImg.color = Color.white;
            frameImg.material = null;

            // The page's and the tab strip's own backgrounds go; never what the rows or their scrollbar are in.
            var scrollbar = rowsScroll.verticalScrollbar ? rowsScroll.verticalScrollbar.transform : null;
            var own = srcPage.GetComponent<Image>();
            if (own) own.enabled = false;
            foreach (var holder in new Transform[] { pagesRT, srcPage })
                foreach (Transform c in holder)
                {
                    if (c == srcPage || scrollView.IsChildOf(c) || (scrollbar && scrollbar.IsChildOf(c))) continue;
                    var img = c.GetComponent<Image>();
                    if (img) img.enabled = false;
                }

            if (!chainLogged)
            {
                chainLogged = true;
                var names = new System.Text.StringBuilder();
                for (var t = (Transform)scrollView; t && t != pagesRT; t = t.parent) names.Append(names.Length > 0 ? " < " : "").Append(t.name);
                ModdingToolkitPlugin.LogSource?.LogInfo("Kit: an ExtraWide window's rows are in " + names);
            }

            // The page and everything down to the rows' view fill the pages' rect; the rows' own place is set by Layout.
            for (var t = scrollView; t && t != pagesRT; t = t.parent as RectTransform) KitText.Stretch(t, 0f, 0f, 0f, 0f);
            svMin0 = Vector2.zero;
            svMax0 = Vector2.zero;

            var title = titleText.gameObject.GetComponent<ContentSizeFitter>();
            if (title) UnityEngine.Object.DestroyImmediate(title);
            titleText.enableAutoSizing = false;
            titleText.enableWordWrapping = false;
            titleText.overflowMode = TextOverflowModes.Ellipsis;
            titleText.alignment = TextAlignmentOptions.MidlineLeft;
            titleRT.SetAsLastSibling();   // over the pages, which the header is part of

            var x = KitText.NewUI("Close x" + ButtonCloner.Suffix, anchorRT);
            var frame = x.gameObject.AddComponent<Image>();
            frame.color = KitChips.Edge;
            xButton = x.gameObject.AddComponent<Button>();
            xButton.transition = Selectable.Transition.None;
            xButton.targetGraphic = frame;
            xButton.navigation = new Navigation { mode = Navigation.Mode.None };   // the pad's cursor never lands on it
            xButton.onClick.AddListener(GameDelegate.Ui(() => Window.End(ModWindowEnd.ClosedByPlayer, null)));
            var fill = KitText.NewUI("Fill", x).gameObject.AddComponent<Image>();
            fill.color = KitLayout.FieldFill;
            fill.raycastTarget = false;
            var cross = KitText.NewUI("Cross", x).gameObject.AddComponent<Image>();
            cross.sprite = KitChips.CrossSprite();
            cross.raycastTarget = false;

            pill = new KitHintPill(anchorRT, Style);
        }

        /// <summary>The plate, the header and the tabs for this view.</summary>
        private void LayoutExtra(Vector2 view, bool split, bool quarter, bool low, float scale)
        {
            float k = metrics.K;
            var next = KitExtra.Of(split, quarter, low);
            bool changed = next.DrawnUnlike(metrics);
            metrics = next;
            if (changed && shown != null) Dirty = true;   // chips, texts, badges and the side panel are drawn for one view's size

            freeH = metrics.Free(view.y, Window.Options.FreeBottom);
            float w = metrics.PlateWidth(view.x), h = metrics.PlateHeight(view.y - freeH);
            var f = new Rect(-w / 2f, view.y / 2f - metrics.Edge - h, w, h);
            var p = new Rect(f.xMin + metrics.Rim, f.yMin + metrics.Rim, f.width - 2f * metrics.Rim, f.height - 2f * metrics.Rim);
            KitLayoutMath.Place(frame, f);
            KitLayoutMath.Place(pages, p);
            if (xButton)
            {
                float side = 48f * metrics.K;
                var x = (RectTransform)xButton.transform;
                KitLayoutMath.Place(x, new Rect(p.xMax - 10f - side, p.yMax - (metrics.Header + side) / 2f, side, side));
                KitText.Stretch((RectTransform)x.Find("Fill"), 3f * metrics.K, 3f * metrics.K, 3f * metrics.K, 3f * metrics.K);
                KitText.Stretch((RectTransform)x.Find("Cross"), 9f * metrics.K, 9f * metrics.K, 9f * metrics.K, 9f * metrics.K);
            }
            PlaceTitle();
            tabsRoom = metrics.TabsRoom(w);
            float tab = 0f;
            if (bar && tabName) { SizeIconTabs(split, scale); SlideTabs(); tab = iconTabSize; PlaceTabs(w); }
            else if (bar && bar.gameObject.activeSelf)
            {
                tab = SizeTextTabs();
                bar.anchoredPosition = new Vector2(0f, -(metrics.Header + metrics.Gap + tab / 2f));
            }
            svMax0 = new Vector2(0f, -(metrics.Header + metrics.Gap + (tab > 0f ? tab + metrics.Gap : 0f)));
            pill?.Place(-view.y / 2f + metrics.Edge + freeH, metrics.Hint, metrics.HintText, w);
        }

        /// <summary>Where the icon tabs are: in the middle, or at the left edge with the name beside them.</summary>
        private void PlaceTabs(float plateW)
        {
            var hl = bar.GetComponent<HorizontalLayoutGroup>();
            if (!hl) return;
            int n = 0;
            foreach (var b in tabButtons) if (b && b.gameObject.activeSelf) n++;
            float tabsW = n * (iconTabSize + IconTabGap) - IconTabGap + TabKeysWidth;
            if (focusLine) metrics = metrics.Beside(plateW, tabsW);   // no name line: the tabs stay in the middle
            hl.childAlignment = metrics.NameBeside ? TextAnchor.UpperLeft : TextAnchor.UpperCenter;
            if (metrics.NameBeside)
            {
                bar.sizeDelta = new Vector2(-KitLayout.LeftInset, iconTabSize);
                bar.anchoredPosition = new Vector2(KitLayout.LeftInset / 2f, bar.anchoredPosition.y);
            }
            nameLeft = KitLayout.LeftInset + tabsW + KitExtra.NameGap;
        }

        /// <summary>The title at the header's left, as wide as its words.</summary>
        private void PlaceTitle()
        {
            if (!titleText || !pages || !titleRT) return;
            var p = KitLayoutMath.InAncestor(pages, anchor);
            titleText.fontSize = metrics.TitleText;
            float w = Mathf.Ceil(titleText.GetPreferredValues(titleText.text).x) + 2f;
            KitLayoutMath.Place(titleRT, new Rect(p.xMin + 14f, p.yMax - metrics.Header, Mathf.Min(w, p.width / 2f), metrics.Header));
        }

        /// <summary>The pinned search goes into the header, between the title and the x.</summary>
        protected override bool PlaceInHeader(KitRowView v, RectTransform scrollView)
        {
            if (!extra || v.Spec.Kind != RowKind.Search) return false;
            float title = titleRT ? titleRT.rect.width : 0f;
            var rt = v.Root;
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(14f + title + 18f, -metrics.Header);
            rt.offsetMax = new Vector2(-(10f + 48f * metrics.K + 12f), 0f);
            return true;
        }

        // ---- the name line ----

        /// <summary>The line's two texts for this view: one line, or in a half the name with the measures under it; beside the tabs in
        /// a low view, where the line takes no height.</summary>
        private float LayoutNameLine()
        {
            float line = metrics.NameLine;
            bool two = metrics.TwoLines;
            focusName.fontSize = metrics.NameText;
            focusHelp.fontSize = metrics.MeasureText;
            focusHelp.color = KitLayout.Ink;
            focusHelp.gameObject.SetActive(two);
            focusName.alignment = focusHelp.alignment = metrics.NameBeside ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Midline;
            float high = metrics.NameText * KitLayout.LineFactor, low = metrics.MeasureText * KitLayout.LineFactor;
            if (metrics.NameBeside)
            {
                // Level with the tabs' middle: a little higher than they are, into the gap above and below.
                float box = high + low, middle = metrics.Header + metrics.Gap + iconTabSize / 2f;
                focusLine.anchorMin = new Vector2(0f, 1f);
                focusLine.anchorMax = new Vector2(1f, 1f);
                focusLine.offsetMin = new Vector2(nameLeft, -middle - box / 2f);
                focusLine.offsetMax = new Vector2(-KitLayout.RightMargin, -middle + box / 2f);
                PlaceFocusText(focusName.rectTransform, 0f, high, 0f, 0f);
                PlaceFocusText(focusHelp.rectTransform, high, low, 0f, 0f);
                return 0f;
            }
            focusLine.anchorMin = band.anchorMin;
            focusLine.anchorMax = band.anchorMax;
            PlaceFocusText(focusName.rectTransform, two ? 0f : (line - high) / 2f, high, KitLayout.LeftInset, KitLayout.RightMargin);
            if (two) PlaceFocusText(focusHelp.rectTransform, line - low, low, KitLayout.LeftInset, KitLayout.RightMargin);
            return line;
        }

        private static void PlaceFocusText(RectTransform rt, float fromTop, float height, float left, float right)
        {
            rt.offsetMin = new Vector2(left, -fromTop - height);
            rt.offsetMax = new Vector2(-right, -fromTop);
        }

        private static bool IsCell(KitRowView v) => v != null && v.Spec?.Kind == RowKind.Cell && v.Spec.Item != null && v.Root && v.Root.gameObject.activeInHierarchy;

        /// <summary><paramref name="shownRow"/>'s cell (the pointer's or the cursor's), else the cursor's, else the grid's rest text.</summary>
        private void ShowName(KitRowView shownRow)
        {
            var cell = IsCell(shownRow) ? shownRow : SelectedView;
            if (!IsCell(cell) && OnSide(Selected)) cell = backCell;   // from the side panel: the cell the cursor came from
            string name, help = "";
            if (IsCell(cell))
            {
                var s = cell.Spec;
                name = GameFont.Clean(s.Item.Label ?? "");
                help = GameFont.Clean(s.Help ?? s.ListSpec?.Help ?? "", false).Replace('\n', ' ');
            }
            else
            {
                string rest = null;
                foreach (var b in Bodies()) if (b.IsIconGrid) { rest = b.Icons.RestText; break; }
                name = GameFont.Clean(rest ?? "");
            }
            if (!metrics.TwoLines && help.Length > 0)
            {
                name += ": <size=" + (int)metrics.MeasureText + ">" + help + "</size>";
                help = "";
            }
            if (focusName.text != name) focusName.text = name;
            if (focusHelp.text != help) focusHelp.text = help;
        }

        // ---- the pill ----

        private void TickPill()
        {
            if (!extra || pill == null) return;
            bool pad = PadActive();
            bool pictures = false;
            string pick = null, options = null;
            foreach (var b in Bodies())
            {
                if (!b.IsIconGrid) continue;
                pictures = true;
                pick = b.Icons.PickText;
                if (b.Icons.OnOptions != null) options = string.IsNullOrEmpty(b.Icons.OptionsText) ? "Options" : b.Icons.OptionsText;
                break;
            }
            pill.Show(Pc, pad, Wheel != null, pictures, pick, options,
                HasTabs && Depth <= 1 ? Window.Options.TabsText : null, pad && HasSearch(), Depth > 1, Window.Options.TabCloses, Wheel != null && Wheel.HasCells);
        }

        internal override string HintsText => extra ? pill?.Words ?? "" : base.HintsText;
    }
}
