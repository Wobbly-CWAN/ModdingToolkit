using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

/// <summary>
/// The sizes of an ExtraWide window in its six views. Units and pixels per unit are those measured in game: a whole screen is
/// 1920 x 1080 units (1 px at 1080p, 0.6667 at 720p), a half 1920 x 2160 and a quarter 1920 x 1080 (0.5 and 0.333).
/// </summary>
public class KitExtraTests
{
    private const float Gap = 10f, Pad = 8f;   // between cells, over the first line (KitList)

    [Theory]
    // split, quarter, view height, px per unit; then the plan's: tab px, pictures' height with one and two chip lines,
    // cell px, across, rows in view with one and two chip lines, plate px, the chips' letters in px
    [InlineData(false, false, 1080, 1.0, 61, 712, 651, 200, 6, 3.35, 3.06, 1520, 1006, 27)]
    [InlineData(false, false, 1080, 0.6667, 40, 712, 651, 133, 6, 3.35, 3.06, 1013, 670, 18)]
    [InlineData(true, false, 2160, 0.5, 40, 1558, 1456, 190, 4, 3.97, 3.71, 902, 1014, 24)]
    [InlineData(true, false, 2160, 0.333, 29, 1548, 1446, 126, 4, 3.95, 3.69, 600, 675, 15)]
    [InlineData(true, true, 1080, 0.5, 40, 658, 592, 120, 6, 2.60, 2.33, 902, 496, 15)]
    [InlineData(true, true, 1080, 0.333, 29, 648, 582, 79, 6, 2.56, 2.29, 600, 330, 9)]
    public void EachView(bool split, bool quarter, float viewH, float px, int tabPx, int grid1, int grid2, int cellPx, int across,
                         double rows1, double rows2, int plateW, int plateH, int chipPx)
    {
        const float viewW = 1920f;
        var m = KitExtra.Of(split, quarter);
        float plate = m.PlateWidth(viewW);
        float tab = KitTabMath.Size(m.TabsRoom(plate) - 112f, 20, 6f, px, split);
        Assert.True(tab * px >= tabPx, $"tab {tab * px} px");
        Assert.True(plate * px >= plateW && m.PlateHeight(viewH) * px >= plateH, $"plate {plate * px} x {m.PlateHeight(viewH) * px}");
        Assert.True(24f * m.K * px >= chipPx, $"chip letters {24f * m.K * px} px");

        foreach (var (lines, grid, rows) in new[] { (1, grid1, rows1), (2, grid2, rows2) })
        {
            float high = m.GridHeight(viewH, tab, lines);
            Assert.Equal(grid, (int)Math.Round(high));
            // The parts add up to the view's height.
            Assert.Equal(viewH, m.Edge + m.Rim + m.Header + m.Gap + tab + m.Gap + lines * (m.ChipHeight + 6f) + high + 6f + m.NameLine + m.Rim + m.Gap + m.Hint + m.Edge, 3);
            float cell = KitGridMath.FitLoose(high, m.LeastRows, Math.Min(400f, m.CellCap), Gap, Pad);
            Assert.True(cell * px >= cellPx, $"cell {cell * px} px");
            Assert.Equal(m.CellCap, cell);   // a tag's line doesn't shrink the cells
            float room = plate - 2f * m.Rim - 24f - 22f - 22f;   // the rows' insets and the scrollbar
            Assert.Equal(across, Math.Min(m.Columns, (int)((room + Gap) / (cell + Gap))));
            Assert.True((high - Pad) / (cell + Gap) >= rows - 0.005, $"rows {(high - Pad) / (cell + Gap)}");
        }
    }

    [Theory]
    // split, quarter, low, view height
    [InlineData(false, false, false, 1080f)]
    [InlineData(true, false, false, 2160f)]
    [InlineData(true, false, true, 1080f)]
    [InlineData(true, true, false, 1080f)]
    public void AFreeStrip(bool split, bool quarter, bool low, float viewH)
    {
        var m = KitExtra.Of(split, quarter, low);
        foreach (var share in new[] { 0f, 0.2f, 0.35f })
        {
            float free = m.Free(viewH, share), plate = m.PlateHeight(viewH - free);
            Assert.True(free >= 0f && free <= share * viewH + 0.01f);
            Assert.True(plate >= KitExtra.PlateLeast, $"plate {plate}");
            // The share, unless the plate's least height cuts it.
            if (free < share * viewH - 0.01f) Assert.Equal(KitExtra.PlateLeast, plate, 3);
            // From the top: the edge, the plate, a gap, the pill, the edge, the strip.
            Assert.Equal(viewH, m.Edge + plate + m.Gap + m.Hint + m.Edge + free, 3);
            // The pictures and a page without them give up what the strip takes.
            Assert.Equal(m.GridHeight(viewH, 60f, 1) - free, m.GridHeight(viewH - free, 60f, 1), 3);
            Assert.Equal(m.PageHeight(viewH, 60f) - free, m.PageHeight(viewH - free, 60f), 3);
        }
        Assert.Equal(m.Free(viewH, 0.35f), m.Free(viewH, 0.9f));
        Assert.Equal(0f, m.Free(viewH, -1f));
        Assert.Equal(0f, m.Free(viewH, float.NaN));
        Assert.Equal(0f, m.Free(400f, 0.2f));   // a view with no room to give
    }

    [Theory]
    // px per unit of a view 3840 x 1080: two players, top and bottom
    [InlineData(0.5)]
    [InlineData(0.3333)]
    public void ALowView(double scale)
    {
        const float viewW = 3840f, viewH = 1080f;
        var low = KitExtra.Of(true, false, true);
        float plate = low.PlateWidth(viewW);
        float tab = KitTabMath.Size(low.TabsRoom(plate) - 112f, 22, 6f, (float)scale, true);
        Assert.Equal(90f, tab);
        float tabsW = 22 * (tab + 6f) - 6f + 112f;
        Assert.Equal(2218f, tabsW);
        var m = low.Beside(plate, tabsW);
        Assert.True(m.NameBeside);
        foreach (var (lines, grid, cellU, across) in new[] { (1, 582, 278, 12), (2, 480, 227, 14) })
        {
            float high = m.GridHeight(viewH, tab, lines);
            Assert.Equal(grid, (int)Math.Round(high));
            float cell = KitGridMath.FitLoose(high, m.LeastRows, Math.Min(400f, m.CellCap), Gap, Pad);
            Assert.Equal(cellU, (int)Math.Round(cell));
            float room = plate - 2f * m.Rim - 24f - 22f - 22f;
            Assert.Equal(across, Math.Min(m.Columns, (int)((room + Gap) / (cell + Gap))));
            Assert.True((high - Pad) / (cell + Gap) >= 1.99, $"rows {(high - Pad) / (cell + Gap)}");
        }
        Assert.Equal(948f, m.PlateHeight(viewH));
        Assert.Equal(690f, m.PageHeight(viewH, tab));
    }

    [Fact]
    public void ALowViewWithoutRoomBesideTheTabs()
    {
        var low = KitExtra.Of(true, false, true);
        var m = low.Beside(low.PlateWidth(2880f), 2218f);
        Assert.False(m.NameBeside);
        Assert.Equal(114f, m.NameLine);
        Assert.Equal(468, (int)Math.Round(m.GridHeight(1080f, 90f, 1)));
    }

    [Theory]
    [InlineData(1f, 1f, false)]
    [InlineData(1f, 0.5f, true)]
    [InlineData(0.5f, 1f, false)]
    [InlineData(0.5f, 0.5f, false)]
    public void OnlyAWideLowShareIsLow(float w, float h, bool low) => Assert.Equal(low, KitExtra.IsLow(w, h, 0.75f));

    [Fact]
    public void OnlyTheLowViewShrinksWrappedChips()
    {
        foreach (var m in new[] { KitExtra.Of(false, false), KitExtra.Of(true, false), KitExtra.Of(true, true) }) Assert.Equal(m.K, m.WrapK);
        var low = KitExtra.Of(true, false, true);
        Assert.Equal((2f, 1.6f), (low.K, low.WrapK));
    }

    [Fact]
    public void ASplitThatChangesUnderAnOpenWindowMakesItsPageAgain()
    {
        // The two halves differ in nothing else the page is drawn with: the cells' size and the columns come with Low.
        var low = KitExtra.Of(true, false, true);
        var tall = KitExtra.Of(true, false);
        Assert.Equal((low.K, low.Quarter, low.Split), (tall.K, tall.Quarter, tall.Split));
        Assert.True(tall.DrawnUnlike(low));
        Assert.True(low.DrawnUnlike(tall));
        Assert.False(low.DrawnUnlike(low.Beside(3600f, 2218f)));   // the name's move beside the tabs alone draws nothing again
        Assert.True(KitExtra.Of(false, false).DrawnUnlike(low));
        Assert.True(KitExtra.Of(true, true).DrawnUnlike(tall));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TheNameStaysUnderThePicturesInTheOtherViews(bool split, bool quarter)
    {
        var m = KitExtra.Of(split, quarter);
        Assert.Equal(m, m.Beside(3600f, 2218f));
    }

    [Theory]
    [InlineData(false, false, 44, 32, 34, 46)]
    [InlineData(true, false, 62, 45, 58, 80)]
    [InlineData(true, true, 48, 35, 44, 60)]
    public void Texts(bool split, bool quarter, int name, int measures, int hint, int pill)
    {
        var m = KitExtra.Of(split, quarter);
        Assert.Equal((name, measures, hint, pill), ((int)m.NameText, (int)m.MeasureText, (int)m.HintText, (int)m.Hint));
    }

    [Theory]
    [InlineData(false, 1080, 61, 829)]
    [InlineData(true, 2160, 80, 1780)]
    public void APageWithoutPictures(bool split, float viewH, float tab, int high) => Assert.Equal(high, (int)KitExtra.Of(split, false).PageHeight(viewH, tab));

    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, false)]    // docked
    [InlineData(false, false, false, false)]  // any other size: the look it always had
    [InlineData(false, true, true, false)]    // with a footer
    public void OnlyACentredExtraWideWindowWithoutAFooterHasTheLook(bool docked, bool extraWide, bool footer, bool wanted) =>
        Assert.Equal(wanted, KitExtra.Wanted(docked, extraWide, footer));

    [Theory]
    [InlineData(712, 3, 200, 200)]   // the cap
    [InlineData(592, 2, 400, 283)]   // two lines, not rounded to whole ones
    [InlineData(200, 3, 200, 60)]    // never under 60
    [InlineData(300, 3, 200, 88)]    // and no rule of 96, unlike Fit
    public void CellsFitLoosely(float view, int least, float cap, float cell) => Assert.Equal(cell, KitGridMath.FitLoose(view, least, cap, Gap, Pad));

    private static string Words(bool pad, bool pictures = true, bool deeper = false) =>
        KitHintList.Words(KitHintList.Page(pad, pictures, "Take it", pictures ? "Its colours" : null, deeper ? null : "Kind", pad && !deeper, deeper));

    [Fact]
    public void OnlyTheKeysOfTheDeviceInUse()
    {
        Assert.Equal("Click Take it, Right click Its colours, Q E Kind, Esc Close", Words(false));
        Assert.Equal("A Take it, X Its colours, LB RB Kind, Y Search, B Close", Words(true));
        Assert.Equal("Click Choose, Esc Back", Words(false, false, true));
        Assert.Equal("A Choose, B Back", Words(true, false, true));
        var keyboard = KitHintList.Page(false, true, "Take it", "Its colours", "Kind", false, false).SelectMany(g => g.Keys).Select(k => k.Picture).ToArray();
        Assert.Equal(new[] { "Mouse_Left", "Mouse_Right", "Q", "E", "Esc" }, keyboard);
        Assert.Equal("Arrows Colour, Q E Light, Enter Use, Esc Back", KitHintList.Words(KitHintList.Wheel(false)));
        Assert.Equal("Stick Colour, LT RT Light, A Use, B Back", KitHintList.Words(KitHintList.Wheel(true)));
        Assert.Equal("Arrows Colour, Q E Light, Tab Last colours, Enter Use, Esc Back", KitHintList.Words(KitHintList.Wheel(false, true)));
        Assert.Equal("Stick Colour, LT RT Light, Y Last colours, A Use, B Back", KitHintList.Words(KitHintList.Wheel(true, true)));
    }

    [Fact]
    public void TabIsSaidOnlyWhereItCloses()
    {
        static KitHintList.Group Last(bool pad, bool deeper) => KitHintList.Page(pad, true, "Take it", null, null, false, deeper, true).Last();
        Assert.Equal("Tab Esc Close", KitHintList.Words(new[] { Last(false, false) }));
        Assert.Equal(new[] { "Tab", "Esc" }, Last(false, false).Keys.Select(k => k.Picture));
        Assert.True(Last(false, false).Keep);
        Assert.Equal("Esc Back", KitHintList.Words(new[] { Last(false, true) }));
        Assert.Equal("B Close", KitHintList.Words(new[] { Last(true, false) }));
    }

    [Theory]
    [InlineData(1000, "A Take it, X Its colours, LB RB Kind, Y Search, B Close")]
    [InlineData(400, "A Take it, X Its colours, B Close")]
    [InlineData(10, "B Close")]
    public void ATooWidePillDropsFromTheEndButNeverClose(float room, string left)
    {
        var groups = KitHintList.Page(true, true, "Take it", "Its colours", "Kind", true, false);
        var widths = new List<float>(groups.Select(_ => 100f));
        KitHintList.Cut(groups, widths, room, 34f);
        Assert.Equal(left, KitHintList.Words(groups));
        Assert.Equal(groups.Count, widths.Count);
    }
}
