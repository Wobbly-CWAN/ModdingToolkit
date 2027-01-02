using System;

namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.

    /// <summary>A rectangle in the colour wheel's block: from its left edge and its top, y down.</summary>
    internal struct KitWheelRect
    {
        internal float X, Y, W, H;

        internal KitWheelRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

        internal float Right => X + W;
        internal float Bottom => Y + H;
        internal float CentreX => X + W / 2f;
        internal float CentreY => Y + H / 2f;
        internal bool Shown => W > 0f && H > 0f;
        internal bool Holds(float x, float y) => Shown && x >= X && x <= Right && y >= Y && y <= Bottom;

        internal KitWheelRect Moved(float dx, float dy, float k) => new KitWheelRect((X + dx) * k, (Y + dy) * k, W * k, H * k);
    }

    /// <summary>
    /// Where the colour wheel's parts are for the room the page has: a wide block (the disc, the bar, and a column with Before
    /// and Now, the last colours and the two buttons), one for a low half with a smaller disc and the last colours at the right, a quarter's without the
    /// last colours, and a narrow one with everything under the disc.
    /// </summary>
    internal sealed class KitWheelLayout
    {
        internal float Width, Height;
        /// <summary>How much texts, outlines and the dot shrink or grow with the block.</summary>
        internal float Scale;
        internal KitWheelRect Frame, Disc, Bar, BeforeLabel, Before, Arrow, NowLabel, Now, CellsLabel, Use, Back, Name;
        internal KitWheelRect[] Cells;
        /// <summary>The wide block, shrunk for a narrow room too low for the narrow one: its texts have a least size.</summary>
        internal bool Squeezed;

        internal const int MostCells = 8;
        internal const float LeastDisc = 240f, WideWidth = 1100f;

        private const float BarW = 84f, BarGap = 20f, ColumnGap = 26f, NameH = 52f, NameGap = 10f;
        private const float DiscShare = 660f / 740f;   // the disc in its frame
        private const float NarrowFrame = 430f;

        internal static KitWheelLayout Of(float width, float height, bool split, bool quarter, bool low, int recent)
        {
            int cells = quarter ? 0 : Math.Max(0, Math.Min(MostCells, recent));
            if (!(width > 0f)) width = NarrowFrame + BarGap + BarW;
            if (!(height > 0f)) height = float.MaxValue;
            // In split screen a unit is half a pixel (or the view is a small one), so the block also grows into its room.
            if (quarter) return Fit(Quarter(), width, height, 2f);
            if (low) return Fit(Low(cells), width, height, 2f);
            if (width >= WideWidth && !split) return Fit(Side(740f, cells), width, height);
            if (split)
            {
                var tall = Narrow(NarrowFrame + BarGap + BarW, float.MaxValue, cells);
                if (width > tall.Width && height > tall.Height) return Fit(tall, width, height, 2f);
            }
            var narrow = Narrow(width, height, cells);
            if (narrow.Height <= height + 0.5f) return narrow;
            // Too low for everything under the disc: the column goes beside it, unless that takes the disc under its least.
            var beside = Side(740f, cells, true);
            float k = Math.Min(1f, Math.Min(width / beside.Width, height / beside.Height));
            if (beside.Disc.W * k < LeastDisc) return narrow;
            beside.Resize(k);
            beside.Squeezed = true;
            return beside;
        }

        /// <summary>A low half: Before, Now and the buttons beside the disc, the last colours at their right.</summary>
        private static KitWheelLayout Low(int cells)
        {
            const float cell = 112f, gap = 12f;
            var at = Side(430f, 0);
            if (cells == 0) return at;
            float x = at.Width + 40f;
            at.CellsLabel = new KitWheelRect(x, 0f, 484f, 40f);
            at.Cells = new KitWheelRect[cells];
            for (int i = 0; i < cells; i++) at.Cells[i] = new KitWheelRect(x + (i % 4) * (cell + gap), 46f + (i / 4) * (cell + gap), cell, cell);
            at.Width = x + 484f;
            at.Name.W = at.Width;
            return at;
        }

        private static KitWheelLayout Framed(float frame, float left)
        {
            var at = new KitWheelLayout { Scale = 1f, Cells = new KitWheelRect[0] };
            at.Frame = new KitWheelRect(left, 0f, frame, frame);
            float disc = frame * DiscShare, edge = (frame - disc) / 2f;
            at.Disc = new KitWheelRect(left + edge, edge, disc, disc);
            at.Bar = new KitWheelRect(left + frame + BarGap, 0f, BarW, frame);
            return at;
        }

        /// <summary>The disc on the left, the column beside it. <paramref name="stacked"/>: the buttons one above the other, each
        /// the column's width, so their words still fit when the block is small and the words aren't.</summary>
        private static KitWheelLayout Side(float frame, int cells, bool stacked = false)
        {
            const float column = 500f, cell = 112f, gap = 12f;
            var at = Framed(frame, 0f);
            float x = at.Bar.Right + ColumnGap;

            int lines = (cells + 3) / 4;
            float cellsHigh = lines > 0 ? 46f + lines * cell + (lines - 1) * gap : 0f;
            // Before and Now, the cells, the buttons.
            float high = 214f + (lines > 0 ? 20f + cellsHigh : 0f) + 50f + 90f + (stacked ? 102f : 0f);
            float all = Math.Max(frame, high);
            float y = (all - high) / 2f;

            at.BeforeLabel = new KitWheelRect(x, y, 220f, 40f);
            at.Before = new KitWheelRect(x, y + 44f, 220f, 170f);
            at.Arrow = new KitWheelRect(x + 224f, y + 104f, 52f, 50f);
            at.NowLabel = new KitWheelRect(x + column - 220f, y, 220f, 40f);
            at.Now = new KitWheelRect(x + column - 220f, y + 44f, 220f, 170f);
            y += 214f;
            if (lines > 0)
            {
                y += 20f;
                at.CellsLabel = new KitWheelRect(x, y, column, 40f);
                at.Cells = new KitWheelRect[cells];
                for (int i = 0; i < cells; i++) at.Cells[i] = new KitWheelRect(x + (i % 4) * (cell + gap), y + 46f + (i / 4) * (cell + gap), cell, cell);
                y += cellsHigh;
            }
            y += 50f;
            at.Use = new KitWheelRect(x, y, stacked ? column : 314f, 90f);
            at.Back = stacked ? new KitWheelRect(x, y + 102f, column, 90f) : new KitWheelRect(x + column - 176f, y, 176f, 90f);

            at.Width = x + column;
            float top = (all - frame) / 2f;
            at.Frame.Y += top; at.Disc.Y += top; at.Bar.Y += top;
            at.Name = new KitWheelRect(0f, all + NameGap, at.Width, NameH);
            at.Height = at.Name.Bottom;
            return at;
        }

        /// <summary>A quarter of the screen: small swatches and the buttons in one column, no last colours.</summary>
        private static KitWheelLayout Quarter()
        {
            const float column = 240f;
            var at = Framed(420f, 0f);
            float x = at.Bar.Right + ColumnGap;
            at.BeforeLabel = new KitWheelRect(x, 0f, column, 34f);
            at.Before = new KitWheelRect(x, 36f, column, 80f);
            at.NowLabel = new KitWheelRect(x, 124f, column, 34f);
            at.Now = new KitWheelRect(x, 160f, column, 80f);
            at.Use = new KitWheelRect(x, 260f, column, 74f);
            at.Back = new KitWheelRect(x, 346f, column, 74f);
            at.Width = x + column;
            at.Name = new KitWheelRect(0f, at.Frame.Bottom + NameGap, at.Width, NameH);
            at.Height = at.Name.Bottom;
            return at;
        }

        private static KitWheelLayout Narrow(float width, float height, int cells)
        {
            const float labels = 34f, swatch = 120f, button = 80f;
            float frame = Math.Min(NarrowFrame, width - BarW - BarGap);
            float least = LeastDisc / DiscShare;
            // Everything under the disc keeps its size; the disc gives way to the height, down to its least.
            float cellSide = cells > 0 ? CellSide(Math.Max(frame, least) + BarGap + BarW, cells) : 0f;
            float under = 12f + labels + swatch + (cells > 0 ? 12f + labels + cellSide : 0f) + 14f + button + NameGap + NameH;
            frame = Math.Max(least, Math.Min(frame, height - under));
            float w = frame + BarGap + BarW;

            var at = Framed(frame, 0f);
            float y = frame + 12f;
            float each = (w - 60f) / 2f;
            at.BeforeLabel = new KitWheelRect(0f, y, each, labels);
            at.NowLabel = new KitWheelRect(w - each, y, each, labels);
            y += labels;
            at.Before = new KitWheelRect(0f, y, each, swatch);
            at.Arrow = new KitWheelRect(each + 6f, y + (swatch - 46f) / 2f, 48f, 46f);
            at.Now = new KitWheelRect(w - each, y, each, swatch);
            y += swatch;
            if (cells > 0)
            {
                cellSide = CellSide(w, cells);
                y += 12f;
                at.CellsLabel = new KitWheelRect(0f, y, w, labels);
                y += labels;
                at.Cells = new KitWheelRect[cells];
                for (int i = 0; i < cells; i++) at.Cells[i] = new KitWheelRect(i * (cellSide + 8f), y, cellSide, cellSide);
                y += cellSide;
            }
            y += 14f;
            float use = (w - 10f) * 0.64f;
            at.Use = new KitWheelRect(0f, y, use, button);
            at.Back = new KitWheelRect(use + 10f, y, w - use - 10f, button);
            at.Width = w;
            at.Name = new KitWheelRect(0f, y + button + NameGap, w, NameH);
            at.Height = at.Name.Bottom;
            // Narrower than the least disc and its bar: everything shrinks, the disc included.
            if (w > width) at.Resize(width / w);
            return at;
        }

        private static float CellSide(float width, int cells) => Math.Min(84f, (width - (cells - 1) * 8f) / cells);

        /// <summary>
        /// Sizes the block to the room, up to <paramref name="most"/> times, but never so far down that the disc is under its
        /// least: the page scrolls then.
        /// </summary>
        private static KitWheelLayout Fit(KitWheelLayout at, float width, float height, float most = 1f)
        {
            float k = Math.Min(most, Math.Min(width / at.Width, height / at.Height));
            k = Math.Max(k, LeastDisc / at.Disc.W);
            if (Math.Abs(k - 1f) > 0.001f) at.Resize(k);
            return at;
        }

        private void Resize(float k)
        {
            Scale *= k;
            Width *= k; Height *= k;
            Frame = Frame.Moved(0f, 0f, k); Disc = Disc.Moved(0f, 0f, k); Bar = Bar.Moved(0f, 0f, k);
            BeforeLabel = BeforeLabel.Moved(0f, 0f, k); Before = Before.Moved(0f, 0f, k); Arrow = Arrow.Moved(0f, 0f, k);
            NowLabel = NowLabel.Moved(0f, 0f, k); Now = Now.Moved(0f, 0f, k); CellsLabel = CellsLabel.Moved(0f, 0f, k);
            Use = Use.Moved(0f, 0f, k); Back = Back.Moved(0f, 0f, k); Name = Name.Moved(0f, 0f, k);
            for (int i = 0; i < Cells.Length; i++) Cells[i] = Cells[i].Moved(0f, 0f, k);
        }
    }
}
