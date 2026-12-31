namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    internal static class KitGridMath
    {
        /// <summary>
        /// A square cell's size so that at least <paramref name="least"/> whole lines fill a view <paramref name="viewH"/> high
        /// exactly, at most <paramref name="max"/> (and at least 60). A view too short for that at 96 gets as many lines of 96
        /// or more as it takes. <paramref name="lines"/>: how many fill the view (fewer show when the cell is at the cap).
        /// </summary>
        internal static float Fit(float viewH, int least, float max, float gap, float pad, out int lines)
        {
            float usable = viewH - 2f * pad + gap;
            lines = System.Math.Max(least, (int)System.Math.Ceiling(usable / (max + gap)));
            float cell = (float)System.Math.Floor(usable / lines - gap);
            if (cell < 96f)
            {
                lines = System.Math.Max(1, (int)System.Math.Floor(usable / (96f + gap)));
                cell = (float)System.Math.Floor(usable / lines - gap);
            }
            return System.Math.Max(60f, System.Math.Min(max, cell));
        }

        /// <summary>
        /// As <see cref="Fit"/> without whole lines: the size at which <paramref name="least"/> lines fit, at most
        /// <paramref name="max"/> and at least 60. The view may end in a part of a line, which shows that there is more.
        /// </summary>
        internal static float FitLoose(float viewH, int least, float max, float gap, float pad)
        {
            float cell = (float)System.Math.Floor((viewH - 2f * pad + gap) / System.Math.Max(1, least) - gap);
            return System.Math.Max(60f, System.Math.Min(max, cell));
        }

        /// <summary>
        /// The width of <paramref name="cols"/> cells on a line <paramref name="room"/> wide, at most <paramref name="max"/>.
        /// Never under 1: a page is wired before its first layout, when a row is 100 wide, and cells of a negative width would
        /// run from right to left and put the cursor on the last one.
        /// </summary>
        internal static float CellWidth(float room, int cols, float max, float gap) =>
            System.Math.Max(1f, (float)System.Math.Floor(System.Math.Min(max, (room - (cols - 1) * gap) / cols)));

        /// <summary>The least width of a cell <see cref="Columns"/> narrows, times the view's <c>KitExtra.K</c>.</summary>
        internal const float LeastCell = 84f;

        /// <summary>
        /// The cells on a grid's line <paramref name="room"/> wide whose cells are <paramref name="cell"/> wide: what fits, at
        /// most <paramref name="cap"/> and, when set, <paramref name="wanted"/>. With <paramref name="most"/> over that, up to
        /// <paramref name="most"/> (or <paramref name="wanted"/>, when lower) as long as the narrower cells are still
        /// <paramref name="least"/> wide.
        /// </summary>
        internal static int Columns(float room, int wanted, int cap, int most, float cell, float least, float gap)
        {
            int n = System.Math.Max(1, System.Math.Min((int)System.Math.Floor((room + gap) / (cell + gap)), cap));
            if (wanted > 0) n = System.Math.Min(wanted, n);
            if (most <= 0) return n;
            for (int m = wanted > 0 ? System.Math.Min(most, wanted) : most; m > n; m--)
                if (System.Math.Floor((room - (m - 1) * gap) / m) >= least) return m;
            return n;
        }

        /// <summary>The cursor leaves the grid: what's before or after it takes it.</summary>
        internal const int Out = -1;

        /// <summary>The cell above <paramref name="p"/>, or <see cref="Out"/> from the first line.</summary>
        internal static int Up(int p, int cols) => p >= cols ? p - cols : Out;

        /// <summary>The cell under <paramref name="p"/>: the last one when the last line is short there; <see cref="Out"/> from the last line.</summary>
        internal static int Down(int p, int count, int cols) =>
            p + cols < count ? p + cols : p / cols < (count - 1) / cols ? count - 1 : Out;

        /// <summary>The cell left of <paramref name="p"/> on its line, or <see cref="Out"/>.</summary>
        internal static int Left(int p, int cols) => p % cols > 0 ? p - 1 : Out;

        /// <summary>The cell right of <paramref name="p"/> on its line, or <see cref="Out"/>.</summary>
        internal static int Right(int p, int count, int cols) => p % cols < cols - 1 && p + 1 < count ? p + 1 : Out;

        /// <summary>Right from cell <paramref name="p"/> leads into the side panel: nothing of the grid is there (a short last line too).</summary>
        internal static bool Crosses(int p, int count, int cols) => p >= 0 && p < count && Right(p, count, cols) == Out;

        /// <summary>Back from the panel to a cell that is gone: the one in its place now, or <see cref="Out"/> for an empty grid.</summary>
        internal static int Same(int place, int count) => count <= 0 ? Out : place < 0 ? 0 : place < count ? place : count - 1;

        /// <summary>
        /// The cell the cursor lands on coming into another grid in <paramref name="column"/>: on its first line from above,
        /// on its last line from below. A shorter line gives its last cell. <see cref="Out"/> for an empty grid.
        /// </summary>
        internal static int Enter(int column, int count, int cols, bool fromBelow)
        {
            if (count <= 0 || cols <= 0) return Out;
            int start = fromBelow ? (count - 1) / cols * cols : 0;
            int p = start + (column < cols ? column : cols - 1);
            return p < count ? p : count - 1;
        }

        /// <summary>
        /// The first tab an icon tab row shows: <paramref name="visible"/> of <paramref name="count"/> fit, the row showed from
        /// <paramref name="first"/>, and it slides only as far as <paramref name="chosen"/> needs to be in view.
        /// </summary>
        internal static int Slide(int count, int visible, int chosen, int first, int around = 0)
        {
            if (visible <= 0 || count <= visible) return 0;
            around = System.Math.Max(0, System.Math.Min(around, (visible - 1) / 2));
            if (chosen - around < first) first = chosen - around;
            else if (chosen + around >= first + visible) first = chosen + around - visible + 1;
            return first < 0 ? 0 : first > count - visible ? count - visible : first;
        }

        /// <summary>The most cells an icon grid makes or binds in a frame.</summary>
        internal const int PerFrame = 8;

        /// <summary>
        /// How many of <paramref name="missing"/> cells to make now, <paramref name="done"/> already made this frame: up to
        /// <see cref="PerFrame"/> in all, but always the <paramref name="must"/> first ones (the cursor's).
        /// </summary>
        internal static int Take(int missing, int must, int done) =>
            System.Math.Min(missing, System.Math.Max(must, PerFrame - done));
    }
}
