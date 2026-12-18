using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Every size, font size and colour of the kit's rows (knowledge/ui-kit.md, "Layout constants"). Font sizes are fixed: no TMP auto-size.</summary>
    internal static class KitLayout
    {
        // ---- the Tab menu column ----
        internal const float Column = 499f;          // the Sandbox text menu's Content
        internal const float RightMargin = 22f;      // the scrollbar's width: arrows and values keep clear of it
        internal const float LeftInset = 24f;        // an icon's left edge, and the label of a row without an icon
        internal const float IconSize = 44f;
        internal const float IconGap = 14f;          // icon to label
        internal const float ValueInside = 16f;      // the value slot ends this far inside the right margin
        internal const float ValueMinWidth = 120f;
        internal const float LabelValueGap = 12f;

        // ---- row heights ----
        /// <summary>An arrow row's value slot (sized to its longest value between these) and arrows. The Options screen has 166 and 50.</summary>
        internal const float ArrowValueMin = 56f, ArrowValueMax = 140f, ArrowSize = 28f;
        internal const float RowHeight = 66f;        // tighter than the game's Sandbox button (93): about 8 rows show; arrow rows match it
        internal const float HeaderHeight = 50f;
        internal const float SeparatorHeight = 20f;
        internal const float NoteMinHeight = 40f;

        // ---- font sizes ----
        internal const float LabelSize = 36f;        // the Sandbox button's own size
        internal const float ValueSize = 32f;
        internal const float ArrowLabelSize = 28f;   // arrow rows: a smaller label, so a normal label fits beside the arrows
        internal const float ArrowValueSize = 28f;
        internal const float HeaderSize = 40f;
        internal const float NoteSize = 28f;
        internal const float InfoSize = 26f;         // one size under notes: page info, not a row
        internal const float TextViewSize = 28f;
        internal const float HelpSize = 26f;
        internal const float HintsSize = 18f;
        internal const float BadgeSize = 22f;

        // ---- the bottom band (help line and hints line) ----
        internal const float HelpHeight = 32f;
        internal const float HintsHeight = 30f;
        internal const float BandHeight = HelpHeight + HintsHeight + 6f;

        internal const float LineFactor = 1.25f;     // a TMP line in the game font is about 1.25 times its size
        internal const float InfoGap = 6f;           // between the rows and the help band
        internal const float InfoRowsGap = RowHeight / 2f;   // between the text area and the first row
        internal const float HeaderTopSpace = 4f;    // the empty space a header's row has above its letters (bottom-aligned; measured in game)

        internal static float LabelLeft(bool icon) => icon ? LeftInset + IconSize + IconGap : LeftInset;
        internal static float ValueRight => RightMargin + ValueInside;

        // ---- colours ----
        internal static readonly Color Ink = new Color32(0x16, 0x16, 0x16, 0xFF);           // the Options rows' dark text
        internal static readonly Color Paper = Color.white;                                  // text on the panel's dark areas and buttons
        internal static readonly Color AreaBack = new Color(0f, 0f, 0f, 0.18f);              // text area and text view
        internal static readonly Color InfoInk = new Color32(0x16, 0x16, 0x16, 0xC0);        // the text area: the notes' ink, softer
        internal const string KeyCapFill = "#0000005C";                                      // a key name's cap in the hints line (TMP draws a mark over its text: keep it light)
        internal static readonly Color BadgeBack = new Color(0.12f, 0.12f, 0.14f, 0.92f);
        internal const float GreyAlpha = 0.45f;                                              // a read-only row
    }
}
