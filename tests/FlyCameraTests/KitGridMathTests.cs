using ModdingToolkit;
using Xunit;

public class KitGridMathTests
{
    // 8 cells in 3 columns: 0 1 2 / 3 4 5 / 6 7
    [Theory]
    [InlineData(0, KitGridMath.Out, 3, KitGridMath.Out, 1)]
    [InlineData(2, KitGridMath.Out, 5, 1, KitGridMath.Out)]
    [InlineData(5, 2, 7, 4, KitGridMath.Out)]   // nothing under it: the last cell
    [InlineData(7, 4, KitGridMath.Out, 6, KitGridMath.Out)]
    public void Neighbours(int p, int up, int down, int left, int right)
    {
        Assert.Equal(up, KitGridMath.Up(p, 3));
        Assert.Equal(down, KitGridMath.Down(p, 8, 3));
        Assert.Equal(left, KitGridMath.Left(p, 3));
        Assert.Equal(right, KitGridMath.Right(p, 8, 3));
    }

    [Theory]
    [InlineData(1, 8, false, 1)]
    [InlineData(2, 2, false, 1)]
    [InlineData(0, 8, true, 6)]
    [InlineData(2, 8, true, 7)]
    [InlineData(4, 8, false, 2)]   // from a wider grid
    [InlineData(0, 0, false, KitGridMath.Out)]
    public void EnteringTheNextGridKeepsTheColumn(int column, int count, bool fromBelow, int cell) =>
        Assert.Equal(cell, KitGridMath.Enter(column, count, 3, fromBelow));

    // room: a line's width less its insets. 200 cells: 1406 in a whole view, 960 with a 420 panel.
    [Theory]
    [InlineData(1406, 0, 6, 0, 200, 6)]    // most 0: what fits, at the view's cap
    [InlineData(960, 0, 6, 0, 200, 4)]
    [InlineData(960, 3, 6, 0, 200, 3)]
    [InlineData(1640, 0, 4, 0, 380, 4)]    // a half
    [InlineData(1640, 0, 6, 0, 240, 6)]    // a quarter
    [InlineData(3300, 0, 16, 0, 280, 11)]  // a low half
    [InlineData(960, 0, 6, 8, 200, 8)]     // eight of about 110 beside the panel
    [InlineData(960, 0, 6, 12, 200, 9)]    // the tenth would be under 96.6
    [InlineData(960, 5, 6, 8, 200, 5)]     // never more than the mod's Columns
    [InlineData(960, 0, 6, 3, 200, 4)]     // never fewer than without it
    [InlineData(300, 0, 6, 8, 200, 2)]
    [InlineData(100, 0, 6, 8, 200, 1)]     // not laid out yet
    public void MoreColumns(float room, int wanted, int cap, int most, float cell, int columns) =>
        Assert.Equal(columns, KitGridMath.Columns(room, wanted, cap, most, cell, KitGridMath.LeastCell * 1.15f, 10f));

    [Fact]
    public void MoreColumnsNeverNarrowACellPastTheLeast()
    {
        float least = KitGridMath.LeastCell * 2f;
        for (int room = 200; room <= 3000; room += 7)
        {
            int plain = KitGridMath.Columns(room, 0, 4, 0, 380f, least, 10f), more = KitGridMath.Columns(room, 0, 4, 12, 380f, least, 10f);
            Assert.True(more >= plain);
            if (more > plain) Assert.True(KitGridMath.CellWidth(room, more, 380f, 10f) >= least, $"room {room}: {more} across");
        }
    }

    [Theory]
    [InlineData(356, 3, 106, 3)]
    [InlineData(486, 3, 150, 3)]
    [InlineData(420, 3, 128, 3)]
    [InlineData(215, 3, 150, 1)]   // too short for three of 96: one line, at the cap
    [InlineData(900, 3, 139, 6)]
    public void FittedCellsFillTheViewWithWholeLines(float view, int least, float cell, int lines)
    {
        Assert.Equal(cell, KitGridMath.Fit(view, least, 150f, 10f, 8f, out int got));
        Assert.Equal(lines, got);
    }

    // The squares with buttons beside them take 164 off the row; before the first layout the row is 100 wide.
    [Theory]
    [InlineData(453 - 164, 8, 40, 30)]
    [InlineData(1024 - 164, 8, 40, 40)]
    [InlineData(100 - 164, 8, 40, 1)]
    [InlineData(100, 8, 48, 7)]
    [InlineData(0, 16, 48, 1)]
    public void CellsAlwaysRunFromLeftToRight(float room, int cols, float max, float width) =>
        Assert.Equal(width, KitGridMath.CellWidth(room, cols, max, 6f));

    [Theory]
    [InlineData(12, 5, 0, 0, 0)]
    [InlineData(12, 5, 4, 0, 0)]
    [InlineData(12, 5, 5, 0, 1)]
    [InlineData(12, 5, 11, 0, 7)]   // LB from the first tab goes round to the last
    [InlineData(12, 5, 0, 7, 0)]
    [InlineData(12, 5, 8, 7, 7)]    // in view: the row stays
    [InlineData(4, 5, 3, 2, 0)]     // all fit
    public void TabRowSlides(int count, int visible, int chosen, int first, int shown) =>
        Assert.Equal(shown, KitGridMath.Slide(count, visible, chosen, first));

    // Eight cells in lines of three: the lines' ends lead into the side panel, the short last line's too.
    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    [InlineData(-1, false)]
    public void Right_crosses_into_the_panel_from_a_lines_end(int p, bool crosses) =>
        Assert.Equal(crosses, KitGridMath.Crosses(p, 8, 3));

    [Theory]
    [InlineData(5, 32, 5)]
    [InlineData(31, 8, 7)]   // the grid got shorter: its last
    [InlineData(-1, 8, 0)]
    [InlineData(3, 0, KitGridMath.Out)]
    public void Back_from_the_panel_finds_the_cell_in_the_same_place(int place, int count, int want) =>
        Assert.Equal(want, KitGridMath.Same(place, count));
}
