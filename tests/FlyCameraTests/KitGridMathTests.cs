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
}
