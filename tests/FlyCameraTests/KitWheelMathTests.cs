using System;
using System.Collections.Generic;
using ModdingToolkit;
using Xunit;

public class KitWheelMathTests
{
    // Width, height, split, quarter, low: a whole view, a low half twice, a narrow docked window, a tall half, a quarter.
    public static IEnumerable<object[]> Views()
    {
        var views = new[]
        {
            (1430f, 800f, false, false, false), (1430f, 560f, true, false, true), (500f, 600f, false, false, false),
            (900f, 1500f, true, false, false), (1700f, 600f, true, false, true), (760f, 420f, true, true, false),
            // The real rooms: top or bottom half, left or right half, quarter, whole.
            (3500f, 640f, true, false, true), (1700f, 1700f, true, false, false), (1700f, 740f, true, true, false),
            (1430f, 765f, false, false, false),
            // A docked window's rooms.
            (779f, 499f, false, false, false), (779f, 700f, false, false, false), (500f, 499f, false, false, false), (500f, 900f, false, false, false),
        };
        foreach (var v in views)
            foreach (int recent in new[] { 0, 8 })
                yield return new object[] { v.Item1, v.Item2, v.Item3, v.Item4, v.Item5, recent };
    }

    private static List<KeyValuePair<string, KitWheelRect>> Parts(KitWheelLayout at)
    {
        var parts = new List<KeyValuePair<string, KitWheelRect>>();
        void Add(string name, KitWheelRect r) { if (r.Shown) parts.Add(new KeyValuePair<string, KitWheelRect>(name, r)); }
        Add("frame", at.Frame); Add("bar", at.Bar); Add("beforelabel", at.BeforeLabel); Add("before", at.Before);
        Add("arrow", at.Arrow); Add("nowlabel", at.NowLabel); Add("now", at.Now); Add("cellslabel", at.CellsLabel);
        Add("use", at.Use); Add("back", at.Back); Add("name", at.Name);
        for (int i = 0; i < at.Cells.Length; i++) Add("cell" + i, at.Cells[i]);
        return parts;
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void Nothing_overlaps_or_leaves_the_block(float width, float height, bool split, bool quarter, bool low, int recent)
    {
        var at = KitWheelLayout.Of(width, height, split, quarter, low, recent);
        var parts = Parts(at);
        const float slack = 0.5f;
        foreach (var p in parts)
            Assert.True(p.Value.X >= -slack && p.Value.Y >= -slack && p.Value.Right <= at.Width + slack && p.Value.Bottom <= at.Height + slack, p.Key + " leaves the block");
        for (int i = 0; i < parts.Count; i++)
            for (int j = i + 1; j < parts.Count; j++)
            {
                var a = parts[i].Value; var b = parts[j].Value;
                Assert.False(a.X < b.Right - slack && b.X < a.Right - slack && a.Y < b.Bottom - slack && b.Y < a.Bottom - slack,
                    parts[i].Key + " overlaps " + parts[j].Key);
            }
        Assert.True(at.Disc.W >= KitWheelLayout.LeastDisc - slack, "disc " + at.Disc.W);
        Assert.True(at.Disc.X >= at.Frame.X && at.Disc.Right <= at.Frame.Right);
        Assert.True(at.Width <= width + slack, "wider than the room: " + at.Width);
        Assert.Equal(quarter ? 0 : recent, at.Cells.Length);
    }

    [Fact]
    public void A_whole_wide_view_has_the_big_disc()
    {
        var at = KitWheelLayout.Of(1430f, 900f, false, false, false, 8);
        Assert.Equal(660f, at.Disc.W, 0);
        Assert.Equal(1f, at.Scale);
        Assert.Equal(112f, at.Cells[0].W);
        Assert.Equal(314f, at.Use.W);
    }

    [Fact]
    public void A_low_page_shrinks_the_wide_block_to_fit()
    {
        var at = KitWheelLayout.Of(1430f, 600f, false, false, false, 8);
        Assert.True(at.Height <= 600.5f && at.Scale < 1f);
    }

    [Theory]
    [InlineData(3500f, 640f, false, true)]
    [InlineData(1700f, 1700f, false, false)]
    [InlineData(1700f, 740f, true, false)]
    public void A_split_view_is_filled(float width, float height, bool quarter, bool low)
    {
        foreach (int recent in new[] { 0, 8 })
        {
            var at = KitWheelLayout.Of(width, height, true, quarter, low, recent);
            Assert.True(at.Width >= 0.85f * width || at.Height >= 0.85f * height || Math.Abs(at.Scale - 2f) < 0.001f,
                $"{recent} colours: {at.Width}x{at.Height} at {at.Scale} in {width}x{height}");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void A_low_narrow_room_has_the_column_beside_the_disc(int recent)
    {
        var at = KitWheelLayout.Of(779f, 499f, false, false, false, recent);
        Assert.True(at.Squeezed && at.Height <= 499.5f, $"{at.Width}x{at.Height}");
        Assert.InRange(at.Disc.W, 370f, 380f);
        Assert.True(at.Before.X > at.Bar.Right);
        Assert.False(KitWheelLayout.Of(779f, 700f, false, false, false, recent).Squeezed);
        Assert.False(KitWheelLayout.Of(500f, 900f, false, false, false, recent).Squeezed);
        // Too narrow for a disc of 240 beside the column: under it, and the page scrolls.
        var narrow = KitWheelLayout.Of(480f, 499f, false, false, false, recent);
        Assert.True(!narrow.Squeezed && narrow.Height > 499f && narrow.Disc.W >= KitWheelLayout.LeastDisc - 0.5f);
    }

    [Fact]
    public void A_narrow_page_has_one_line_of_cells_under_the_disc()
    {
        var at = KitWheelLayout.Of(560f, 1200f, false, false, false, 8);
        Assert.Equal(430f, at.Frame.W);
        Assert.All(at.Cells, c => Assert.Equal(at.Cells[0].Y, c.Y));
        Assert.True(at.Cells[0].Y > at.Frame.Bottom);
    }

    [Fact]
    public void More_than_eight_colours_show_eight()
        => Assert.Equal(8, KitWheelLayout.Of(1430f, 900f, false, false, false, 20).Cells.Length);
}
