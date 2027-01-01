using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>An ExtraWide window's side panel: a brown line and a column of rows that scrolls, right of the rows.</summary>
    internal sealed partial class KitWindowView
    {
        /// <summary>Between the rows' view and the panel's right edge, over the panel's width.</summary>
        private const float SideGaps = 24f, SideLine = 3f, SidePad = 12f;

        private RectTransform side, sideContent;   // made when a page first has side rows
        private ScrollRect sideScroll;
        private Scrollbar sideBar;                 // a copy of the rows' one, at the window's edge as theirs is without a panel
        private float sideWidth;                   // the panel's width on the page showing, 0: none

        internal override bool SideRoom => extra && !metrics.Split;
        internal override bool SidePins => extra;
        internal override RectTransform SideContent => sideContent;
        internal override ScrollRect SideScroll => sideScroll;

        internal override float WidthOf(RowSpec s) => s != null && s.Side && sideWidth > 0f ? sideWidth - SidePad : ColumnWidth;

        /// <summary>How much earlier the rows end for the panel.</summary>
        private float SideRoomTaken => sideWidth > 0f ? sideWidth + SideGaps + BarOver : 0f;

        /// <summary>How far the game's scrollbar stands out over the right edge of what it scrolls.</summary>
        private float BarOver
        {
            get
            {
                var bar = rowsScroll ? rowsScroll.verticalScrollbar : null;
                return bar ? Mathf.Max(0f, ((RectTransform)bar.transform).offsetMax.x) : 0f;
            }
        }

        protected override void ArrangeSide(float width)
        {
            if (width <= 0f && sideWidth <= 0f) return;
            bool another = Mathf.Abs(width - sideWidth) > 0.5f;
            sideWidth = width;
            if (width > 0f && !side) MakeSide();
            if (side) side.gameObject.SetActive(width > 0f);
            if (!another) return;
            // The rows' new width, before they're bound.
            scrollView.offsetMax = new Vector2(svMax0.x - SideRoomTaken, scrollView.offsetMax.y);
            LayoutRebuilder.ForceRebuildLayoutImmediate(scrollView);
        }

        private void MakeSide()
        {
            side = KitText.NewUI("Kit side panel (ModdingToolkit)", scrollView.parent);
            var line = KitText.NewUI("Line", side).gameObject.AddComponent<Image>();
            line.color = PlateDark;
            line.raycastTarget = false;
            var lrt = line.rectTransform;
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = new Vector2(0f, 1f); lrt.pivot = new Vector2(0f, 0.5f);
            lrt.offsetMin = Vector2.zero; lrt.offsetMax = new Vector2(SideLine, 0f);

            var view = KitText.NewUI("Rows", side);
            KitText.Stretch(view, SidePad, 0f, 0f, 0f);
            var back = view.gameObject.AddComponent<Image>();
            back.color = new Color(0f, 0f, 0f, 0f);   // unseen: it takes the wheel and a drag
            view.gameObject.AddComponent<RectMask2D>();
            sideScroll = view.gameObject.AddComponent<ScrollRect>();

            sideContent = KitText.NewUI("Content", view);
            sideContent.anchorMin = new Vector2(0f, 1f); sideContent.anchorMax = new Vector2(1f, 1f); sideContent.pivot = new Vector2(0.5f, 1f);
            sideContent.offsetMin = sideContent.offsetMax = Vector2.zero;
            var from = Content.GetComponent<VerticalLayoutGroup>();
            var vl = sideContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.padding = from.padding; vl.spacing = from.spacing; vl.childAlignment = from.childAlignment;
            vl.childControlWidth = from.childControlWidth; vl.childForceExpandWidth = from.childForceExpandWidth;
            vl.childControlHeight = from.childControlHeight; vl.childForceExpandHeight = from.childForceExpandHeight;
            var fit = sideContent.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize; fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            sideContent.gameObject.AddComponent<KitScroll>().Host = this;

            sideScroll.viewport = view;
            sideScroll.content = sideContent;
            sideScroll.horizontal = false;
            sideScroll.movementType = ScrollRect.MovementType.Clamped;
            sideScroll.scrollSensitivity = rowsScroll.scrollSensitivity;
            MakeSideBar();
            side.gameObject.layer = scrollView.gameObject.layer;
            foreach (var t in side.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = scrollView.gameObject.layer;
        }

        /// <summary>The rows' scrollbar again for the panel: it shows only while the panel has more rows than fit.</summary>
        private void MakeSideBar()
        {
            var from = rowsScroll.verticalScrollbar;
            if (!from) return;
            sideBar = UnityEngine.Object.Instantiate(from.gameObject, side, false).GetComponent<Scrollbar>();
            sideBar.name = "Side scrollbar" + ButtonCloner.Suffix;
            sideBar.navigation = new Navigation { mode = Navigation.Mode.None };
            float right = SideGaps / 2f + BarOver, width = ((RectTransform)from.transform).rect.width;
            var rt = (RectTransform)sideBar.transform;
            rt.anchorMin = new Vector2(1f, 0f); rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(right - width, 0f); rt.offsetMax = new Vector2(right, 0f);
            sideScroll.verticalScrollbar = sideBar;
            sideScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }

        /// <summary>The panel beside the rows' view, between <paramref name="bottom"/> and <paramref name="top"/> as the rows' offsets are.</summary>
        private void PlaceSide(float bottom, float top)
        {
            if (sideWidth <= 0f || !side) return;
            side.anchorMin = new Vector2(scrollView.anchorMax.x, scrollView.anchorMin.y);
            side.anchorMax = scrollView.anchorMax;
            side.pivot = new Vector2(1f, 0.5f);
            float right = svMax0.x - SideGaps / 2f;
            side.offsetMin = new Vector2(right - sideWidth, bottom);
            side.offsetMax = new Vector2(right, top);
            LayoutRebuilder.ForceRebuildLayoutImmediate(sideContent);
        }
    }
}
