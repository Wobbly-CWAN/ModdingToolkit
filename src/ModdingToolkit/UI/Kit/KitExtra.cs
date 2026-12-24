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
        internal float CellCap;
        internal int Columns, LeastRows;
        internal bool Split, Quarter;

        /// <summary>The window has this look: ExtraWide, centred, and no footer.</summary>
        internal static bool Wanted(bool docked, bool extraWide, bool footer) => !docked && extraWide && !footer;

        internal static KitExtra Of(bool split, bool quarter) =>
            quarter ? new KitExtra { Edge = 10f, Gap = 8f, Rim = 22f, Header = 62f, NameLine = 60f, Hint = 60f, HintText = 44f, NameText = 48f, MeasureText = 35f, K = 1.25f, CellCap = 240f, Columns = 6, LeastRows = 2, Split = true, Quarter = true }
            : split ? new KitExtra { Edge = 20f, Gap = 12f, Rim = 22f, Header = 100f, NameLine = 114f, Hint = 80f, HintText = 58f, NameText = 62f, MeasureText = 45f, K = 2f, CellCap = 380f, Columns = 4, LeastRows = 2, Split = true }
            : new KitExtra { Edge = 10f, Gap = 8f, Rim = 22f, Header = 56f, NameLine = 50f, Hint = 46f, HintText = 34f, NameText = 44f, MeasureText = 32f, K = 1.15f, CellCap = 200f, Columns = 6, LeastRows = 3 };

        /// <summary>A half of the screen: the name and the measures are on two lines.</summary>
        internal bool TwoLines => Split && !Quarter;

        internal float ChipHeight => (float)Math.Round(48f * K);
        internal float TitleText => 44f * K;

        internal float PlateWidth(float viewW) => Split ? 0.94f * viewW : Math.Min(1520f, 0.96f * viewW);

        /// <summary>The plate's height: from the view's top edge down to the hint pill.</summary>
        internal float PlateHeight(float viewH) => viewH - 2f * Edge - Hint - Gap;

        /// <summary>The width the tabs and their two keys have.</summary>
        internal float TabsRoom(float plateW) => plateW - 2f * Rim - 12f;

        /// <summary>The pictures' height under <paramref name="chipLines"/> pinned lines of chips.</summary>
        internal float GridHeight(float viewH, float tab, int chipLines) =>
            viewH - 2f * Edge - 2f * Rim - Header - 3f * Gap - tab - chipLines * (ChipHeight + 6f) - 6f - NameLine - Hint;

        /// <summary>A page without pictures (the funnel, Settings): no chip lines and no name line.</summary>
        internal float PageHeight(float viewH, float tab) => viewH - 2f * Edge - 2f * Rim - Header - 3f * Gap - tab - Hint;
    }
}
