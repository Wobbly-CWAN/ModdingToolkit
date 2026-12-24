using System;

namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    /// <summary>The numbers of <see cref="ModWindowSize.ExtraWide"/> and of its row of picture tabs.</summary>
    internal static class KitTabMath
    {
        /// <summary>A tab's largest size, in units.</summary>
        internal const float Most = 90f;
        /// <summary>A tab's least size on the screen in pixels: a whole screen's view, a split screen's.</summary>
        internal const float LeastPixels = 32f, LeastPixelsSplit = 40f;
        /// <summary>The rows' width of an ExtraWide window in a whole screen: six cells of 199, gaps, margins and a few units to spare.</summary>
        internal const float Rows = 1292f;

        /// <summary>
        /// The size of <paramref name="count"/> tabs <paramref name="gap"/> apart on a row <paramref name="room"/> wide: the
        /// largest that lets all fit, at most <see cref="Most"/>, and not under the least size on the screen (but never over
        /// <see cref="Most"/> for that). <paramref name="pixels"/>: screen pixels per unit.
        /// </summary>
        internal static float Size(float room, int count, float gap, float pixels, bool split)
        {
            if (count <= 0) return Most;
            if (!(pixels > 0f)) pixels = 1f;
            float least = (float)Math.Ceiling((split ? LeastPixelsSplit : LeastPixels) / pixels - 0.001f);
            float fit = (float)Math.Floor((room + gap) / count - gap);
            return Math.Min(Most, Math.Max(least, fit));
        }

        /// <summary>The next tab from <paramref name="from"/> that isn't dim, going round; <paramref name="from"/> when all others are.</summary>
        internal static int Next(int count, int from, int dir, Func<int, bool> dim)
        {
            if (count <= 0 || dir == 0) return from;
            int step = dir > 0 ? 1 : -1, i = from;
            for (int n = 1; n < count; n++)
            {
                i = ((i + step) % count + count) % count;
                if (!dim(i)) return i;
            }
            return from;
        }

        /// <summary>
        /// An ExtraWide window in a view: the shares of its width and height (width 0: by the rows, <see cref="Rows"/>) and the
        /// most cells on an icon grid's line.
        /// </summary>
        internal static void Window(bool split, bool quarter, out float width, out float height, out int columns)
        {
            if (quarter) { width = 0.9f; height = 0.9f; columns = 6; }
            else if (split) { width = 0.85f; height = 0.9f; columns = 4; }
            else { width = 0f; height = 0.96f; columns = 6; }
        }
    }
}
