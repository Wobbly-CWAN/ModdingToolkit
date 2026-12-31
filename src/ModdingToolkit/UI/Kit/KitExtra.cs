using System;

namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    /// <summary>
    /// The layout of a <see cref="ModWindowSize.ExtraWide"/> window in one view (a whole screen, a half, a quarter), in the
    /// window's units: 1 unit is 1 pixel at 1080p for one player, and a split screen's view has more of them.
    /// </summary>
    internal struct KitExtra
    {
        internal float Edge, Gap, Rim;          // from the view's edge; between header, tabs, chips and the hint pill; the plate's border
        internal float Header, NameLine;
        internal float Hint, HintText;          // the pill under the window
        internal float NameText, MeasureText;   // the name line's two sizes
        internal float K;                       // how much chips, labels, the search text and the cells' badge grow
        internal float WrapK;                   // how much a wrapped block of chips grows: the page of filters
        internal float CellCap;
        internal int Columns, LeastRows;
        internal bool Split, Quarter;
        internal bool Low, NameBeside;          // a half wider than high; the name line is beside the tabs, not under the pictures

        /// <summary>The window has this look: ExtraWide, centred, and no footer.</summary>
        internal static bool Wanted(bool docked, bool extraWide, bool footer) => !docked && extraWide && !footer;

        internal static KitExtra Of(bool split, bool quarter, bool low = false) =>
            quarter ? new KitExtra { Edge = 10f, Gap = 8f, Rim = 22f, Header = 62f, NameLine = 60f, Hint = 60f, HintText = 44f, NameText = 48f, MeasureText = 35f, K = 1.25f, WrapK = 1.25f, CellCap = 240f, Columns = 6, LeastRows = 2, Split = true, Quarter = true }
            : low ? new KitExtra { Edge = 20f, Gap = 12f, Rim = 22f, Header = 100f, NameLine = 114f, Hint = 80f, HintText = 58f, NameText = 62f, MeasureText = 45f, K = 2f, WrapK = 1.6f, CellCap = 280f, Columns = 16, LeastRows = 2, Split = true, Low = true }
            : split ? new KitExtra { Edge = 20f, Gap = 12f, Rim = 22f, Header = 100f, NameLine = 114f, Hint = 80f, HintText = 58f, NameText = 62f, MeasureText = 45f, K = 2f, WrapK = 2f, CellCap = 380f, Columns = 4, LeastRows = 2, Split = true }
            : new KitExtra { Edge = 10f, Gap = 8f, Rim = 22f, Header = 56f, NameLine = 50f, Hint = 46f, HintText = 34f, NameText = 44f, MeasureText = 32f, K = 1.15f, WrapK = 1.15f, CellCap = 200f, Columns = 6, LeastRows = 3 };

        /// <summary>What a page has drawn for <paramref name="was"/>'s view doesn't fit this one: it is made again. A half that is
        /// wide and low and one that is tall differ in <see cref="Low"/> only.</summary>
        internal bool DrawnUnlike(KitExtra was) => K != was.K || Quarter != was.Quarter || Split != was.Split || Low != was.Low;

        /// <summary>The view is wide and low: a screen split top and bottom. The shares are the view's of the screen's width and height.</summary>
        internal static bool IsLow(float shareW, float shareH, float limit) => shareW >= limit && shareH < limit;

        /// <summary>The least width the name has beside the tabs, and its distance from them.</summary>
        internal const float NameLeast = 900f, NameGap = 40f;

        // KitLayout.LeftInset and RightMargin: the offline tests don't link KitLayout.
        private const float KitLayoutLeft = 24f, KitLayoutRight = 22f;

        /// <summary>The width left for the name beside tabs this wide.</summary>
        internal float NameRoom(float plateW, float tabsW) => plateW - 2f * Rim - KitLayoutLeft - tabsW - NameGap - KitLayoutRight;

        /// <summary>A low view with room beside its tabs: the name goes there, and the pictures take its line.</summary>
        internal KitExtra Beside(float plateW, float tabsW)
        {
            if (!Low || tabsW <= 0f || NameRoom(plateW, tabsW) < NameLeast) return this;
            var beside = this;
            beside.NameBeside = true;
            beside.NameLine = 0f;
            beside.NameText = 50f;
            beside.MeasureText = 36f;
            return beside;
        }

        /// <summary>A half of the screen: the name and the measures are on two lines.</summary>
        internal bool TwoLines => Split && !Quarter;

        internal float ChipHeight => (float)Math.Round(48f * K);
        internal float TitleText => 44f * K;

        internal float PlateWidth(float viewW) => Split ? 0.94f * viewW : Math.Min(1520f, 0.96f * viewW);

        /// <summary>The plate's height: from the view's top edge down to the hint pill.</summary>
        internal float PlateHeight(float viewH) => viewH - 2f * Edge - Hint - Gap;

        /// <summary>The plate is never lower than this for <see cref="Free"/>.</summary>
        internal const float PlateLeast = 560f;

        /// <summary>The height left free at the view's bottom for this share of it (ModWindowOptions.FreeBottom).</summary>
        internal float Free(float viewH, float share)
        {
            if (!(share > 0f)) return 0f;   // NaN too
            return Math.Max(0f, Math.Min(Math.Min(share, 0.35f) * viewH, PlateHeight(viewH) - PlateLeast));
        }

        /// <summary>The width the tabs and their two keys have.</summary>
        internal float TabsRoom(float plateW) => plateW - 2f * Rim - 12f;

        /// <summary>The pictures' height under <paramref name="chipLines"/> pinned lines of chips.</summary>
        internal float GridHeight(float viewH, float tab, int chipLines) =>
            viewH - 2f * Edge - 2f * Rim - Header - 3f * Gap - tab - chipLines * (ChipHeight + 6f) - 6f - NameLine - Hint;

        /// <summary>A page without pictures (the funnel, Settings): no chip lines and no name line.</summary>
        internal float PageHeight(float viewH, float tab) => viewH - 2f * Edge - 2f * Rim - Header - 3f * Gap - tab - Hint;
    }
}
