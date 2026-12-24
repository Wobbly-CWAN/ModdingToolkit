using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    /// <summary>Where the chips of a line go (<see cref="MenuPage.AddChips"/>).</summary>
    internal static class KitChipMath
    {
        internal const float Height = 48f, Gap = 6f;

        /// <summary>
        /// Places chips of these widths from the left on a line <paramref name="room"/> wide: on one line, or with
        /// <paramref name="wrap"/> on as many as they take. A chip wider than the line is cut to it. Returns the lines (at
        /// least 1); <paramref name="x"/>, <paramref name="line"/> and <paramref name="width"/> are filled for every chip.
        /// </summary>
        internal static int Lay(IList<float> widths, float room, bool wrap, float[] x, int[] line, float[] width)
        {
            float at = 0f;
            int l = 0;
            for (int i = 0; i < widths.Count; i++)
            {
                float w = Math.Max(1f, Math.Min(widths[i], Math.Max(1f, room)));
                if (wrap && at > 0f && at + w > room + 0.5f) { l++; at = 0f; }
                x[i] = at; line[i] = l; width[i] = w;
                at += w + Gap;
            }
            return l + 1;
        }

        /// <summary>The block's height for so many lines.</summary>
        internal static float Tall(int lines, float height = Height) => Math.Max(1, lines) * (height + Gap) - Gap;

        /// <summary>How much of the next chip stays in view beside the cursor's.</summary>
        internal const float Peek = 64f;

        /// <summary>
        /// How far one line is slid left so the chip <paramref name="focus"/> (-1: none) is in view, moved from
        /// <paramref name="offset"/> only as far as needed and never past either end. <see cref="Peek"/> of its neighbours stays
        /// in view (less where the chip leaves no room for it), so that a mouse can get to the chips beyond.
        /// </summary>
        internal static float Slide(float[] x, float[] width, int count, int focus, float room, float offset)
        {
            float total = count > 0 ? x[count - 1] + width[count - 1] : 0f;
            if (focus >= 0 && focus < count)
            {
                float peek = Math.Max(0f, Math.Min(Peek, room - width[focus]));
                float after = focus < count - 1 ? peek : 0f, before = focus > 0 ? peek : 0f;
                if (x[focus] + width[focus] + after - offset > room) offset = x[focus] + width[focus] + after - room;
                if (x[focus] - before - offset < 0f) offset = x[focus] - before;
            }
            return Math.Max(0f, Math.Min(offset, total - room));
        }
    }
}
