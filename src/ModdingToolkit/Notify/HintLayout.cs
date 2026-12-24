using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>
    /// Sizes and places of <see cref="ModHints"/>. Every size is in 1080ths of the screen's height, not of the view's: a
    /// quarter of a TV gets letters nearly as big as the whole. No game types: the offline tests compile it.
    /// </summary>
    internal static class HintLayout
    {
        internal const float Edge = 20f, AfterMinimap = 16f, Bottom = 24f;
        internal const float Between = 24f, Near = 8f, Pair = 4f;   // between hints, picture to text, picture to picture
        internal const float Widest = 1.5f;                         // a picture's width, in heights
        internal const float RowPad = 6f, Dot = 12f;

        internal static float Picture(bool split) => split ? 36f : 44f;
        internal static float Text(bool split) => split ? 28f : 34f;
        internal static float Title(bool split) => split ? 30f : 40f;

        /// <summary>Where each row starts: one row, or two of the most even widths when one is wider than the room.</summary>
        internal static int[] Rows(IList<float> widths, float room, float between)
        {
            if (widths.Count < 2 || Width(widths, 0, widths.Count, between) <= room) return new[] { 0 };
            int best = 1;
            float least = float.MaxValue;
            for (int i = 1; i < widths.Count; i++)
            {
                float wider = Math.Max(Width(widths, 0, i, between), Width(widths, i, widths.Count, between));
                if (wider >= least) continue;
                least = wider;
                best = i;
            }
            return new[] { 0, best };
        }

        internal static float Width(IList<float> widths, int from, int to, float between)
        {
            float sum = 0f;
            for (int i = from; i < to; i++) sum += widths[i] + (i > from ? between : 0f);
            return sum;
        }

        /// <summary>The left end of a row: in the middle of the view, moved right when that would touch the minimap.</summary>
        internal static float Left(float view, float from, float to, float row) => Math.Max(from, Math.Min(to - row, (view - row) / 2f));
    }
}
