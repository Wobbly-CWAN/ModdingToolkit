using System;
using ModdingToolkit;
using Xunit;

public class KitTabMathTests
{
    // The six views of an ExtraWide window with 20 tabs: the row's room in units and pixels per unit (worked out, not measured).
    [Theory]
    [InlineData(1200, 1.0, false, 54, 20)]      // one player, 1080p
    [InlineData(1200, 0.6667, false, 54, 20)]   // one player, 720p: 36 px
    [InlineData(1170, 0.6, true, 67, 16)]       // two players, 1080p: 40 px
    [InlineData(1146, 0.4, true, 90, 12)]       // two players, 720p: the cap, 36 px
    [InlineData(1250, 0.6, true, 67, 17)]       // three or four, 1080p
    [InlineData(1250, 0.4, true, 90, 13)]       // three or four, 720p
    public void TabsAreAsLargeAsTheRowAndTheScreenAllow(float room, float pixels, bool split, float size, int inView)
    {
        Assert.Equal(size, KitTabMath.Size(room, 20, 6f, pixels, split));
        Assert.Equal(inView, Math.Min(20, (int)((room + 6f) / (size + 6f))));
    }

    [Fact]
    public void FewTabsStopAtTheCap() => Assert.Equal(90f, KitTabMath.Size(1200f, 5, 6f, 1f, false));

    [Theory]
    [InlineData(20, 15, 0, 1)]    // the neighbour after comes into view
    [InlineData(20, 4, 5, 3)]     // and the one before
    [InlineData(20, 19, 0, 4)]    // the last tab: nothing after it
    [InlineData(20, 0, 4, 0)]     // the first
    [InlineData(20, 8, 0, 0)]     // well inside: the row stays
    public void OneNeighbourStaysInView(int count, int chosen, int first, int shown) =>
        Assert.Equal(shown, KitGridMath.Slide(count, 16, chosen, first, 1));

    [Fact]
    public void ARowOfOneInViewHasNoNeighbours() => Assert.Equal(3, KitGridMath.Slide(9, 1, 3, 0, 1));

    [Theory]
    [InlineData(0, 1, 2)]    // the dim one is passed by
    [InlineData(2, -1, 0)]
    [InlineData(4, 1, 0)]    // round at the end
    [InlineData(0, -1, 4)]
    public void DimTabsArePassedBy(int from, int dir, int to) => Assert.Equal(to, KitTabMath.Next(5, from, dir, i => i == 1));

    [Fact]
    public void WithEveryOtherTabDimTheChosenOneStays() => Assert.Equal(2, KitTabMath.Next(5, 2, 1, i => i != 2));

    [Theory]
    [InlineData(false, false, 0f, 0.96f, 6)]
    [InlineData(true, false, 0.85f, 0.9f, 4)]
    [InlineData(true, true, 0.9f, 0.9f, 6)]
    public void TheWindowInEachView(bool split, bool quarter, float width, float height, int columns)
    {
        KitTabMath.Window(split, quarter, out float w, out float h, out int c);
        Assert.Equal((width, height, columns), (w, h, c));
    }

    [Theory]
    [InlineData(40, 0, 0, 8)]     // a frame's first call
    [InlineData(40, 0, 5, 3)]     // a later one in the same frame
    [InlineData(40, 0, 8, 0)]
    [InlineData(40, 2, 8, 2)]     // the cursor's cell is made all the same
    [InlineData(3, 1, 0, 3)]
    public void AtMostEightCellsAFrame(int missing, int must, int done, int now) => Assert.Equal(now, KitGridMath.Take(missing, must, done));
}
