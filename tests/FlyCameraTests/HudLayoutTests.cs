using ModdingToolkit;
using Xunit;

// ModHud's texts and places.
public class HudLayoutTests
{
    [Theory]
    [InlineData(0, "0:00 left", "0:00")]
    [InlineData(0.4, "0:01 left", "0:00")]
    [InlineData(59.6, "1:00 left", "0:59")]
    [InlineData(60, "1:00 left", "1:00")]
    [InlineData(599, "9:59 left", "9:59")]
    [InlineData(600, "10:00 left", "10:00")]
    [InlineData(3599.5, "1:00:00 left", "59:59")]
    [InlineData(3600, "1:00:00 left", "1:00:00")]
    [InlineData(-1, "0:00 left", "0:00")]
    public void HL1_TheClocksText(double seconds, string down, string up)
    {
        Assert.Equal(down, HudLayout.Clock(seconds, true));
        Assert.Equal(up, HudLayout.Clock(seconds, false));
    }

    [Fact]
    public void HL2_TheSlotStaysWhileTheDigitsChange()
    {
        Assert.Equal("0:00", HudLayout.Slot(9, false));
        Assert.Equal(HudLayout.Slot(9, false), HudLayout.Slot(10, false));
        Assert.Equal(HudLayout.Slot(119, true), HudLayout.Slot(71, true));
        Assert.Equal("0:00 left", HudLayout.Slot(71, true));
        Assert.Equal("00:00 left", HudLayout.Slot(600, true));
        Assert.Equal("0:00:00", HudLayout.Slot(3600, false));
    }

    [Fact]
    public void WhenTheTextChanges()
    {
        Assert.Equal(0.25, HudLayout.NextChange(12.25, true), 6);
        Assert.Equal(1, HudLayout.NextChange(12, true), 6);
        Assert.Equal(0.75, HudLayout.NextChange(12.25, false), 6);
        Assert.True(double.IsPositiveInfinity(HudLayout.NextChange(0, true)));
    }

    // The view as a part of the screen: whole, side by side, on top of each other, a quarter.
    [Theory]
    [InlineData(1f, 1f, 1, 38f, 26f)]
    [InlineData(0.5f, 1f, 2, 38f, 28f)]
    [InlineData(1f, 0.5f, 2, 38f, 28f)]
    [InlineData(0.5f, 0.5f, 4, 40f, 30f)]
    public void HL5_SizesBySplit(float width, float height, int views, float text, float details)
    {
        Assert.Equal(views, HudLayout.Views(width, height));
        Assert.Equal(text, HudLayout.Text(views));
        Assert.Equal(details, HudLayout.Details(views));
    }

    // View widths in 1080ths of the screen's height: one view, two side by side, two on top of each other, four.
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(3440, 1440)]
    [InlineData(1280, 720)]
    public void HL3_RoomAndLeftEnd(int w, int h)
    {
        float full = w * 1080f / h, half = full / 2f;
        foreach (var (view, topLeft) in new[] { (full, true), (half, true), (half, false) })
        {
            HudLayout.Room(view, topLeft, out float from, out float to);
            Assert.Equal(topLeft ? 464f : 20f, from, 3);
            Assert.Equal(view - 20f, to, 3);
            // A short display is in the middle unless the banner's corner is there.
            Assert.Equal(System.Math.Max(from, (view - 300f) / 2f), HintLayout.Left(view, from, to, 300f), 3);
        }
    }

    private static HudLayout.Box Box(float top, float bottom) => new HudLayout.Box(800, top, 1100, bottom);

    [Fact]
    public void HL4_BelowWhatTheGameShows()
    {
        Assert.Equal(16f, HudLayout.Top(700, 500, 80, new HudLayout.Box[0]));
        Assert.Equal(68f, HudLayout.Top(700, 500, 80, new[] { Box(10, 60) }));
        Assert.Equal(148f, HudLayout.Top(700, 500, 80, new[] { Box(10, 60), Box(70, 140) }));
        Assert.Equal(148f, HudLayout.Top(700, 500, 80, new[] { Box(70, 140), Box(10, 60) }));
        Assert.Equal(16f, HudLayout.Top(100, 500, 80, new[] { Box(10, 60) }));   // beside it, not under
    }

    [Fact]
    public void HL4_UpOnlyAfterASecondFree()
    {
        double since = -1;
        Assert.Equal(68f, HudLayout.Settle(16, 68, 0, ref since));
        Assert.Equal(68f, HudLayout.Settle(68, 16, 1, ref since));
        Assert.Equal(68f, HudLayout.Settle(68, 16, 1.9, ref since));
        Assert.Equal(16f, HudLayout.Settle(68, 16, 2.1, ref since));
    }
}
