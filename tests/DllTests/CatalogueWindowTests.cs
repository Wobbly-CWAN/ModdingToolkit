using System.Linq;
using Xunit;

/// <summary>What the parts for a picture catalogue's window offer, and that the code which needs the game uses them.</summary>
public class CatalogueWindowTests
{
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TheNewNamesArePublic(string edition)
    {
        string[] Public(string type) => Toolkit.Type(edition, type).Properties.Select(p => p.Name).ToArray();
        foreach (var name in new[] { "Id", "Text", "Icon", "Count", "On", "Enabled", "Cross", "SubPage", "Tag" })
            Assert.Contains(name, Public("MenuChip"));
        Assert.Contains("Dim", Public("ModIconTab"));
        Assert.Contains("OptionsText", Public("MenuIconGridOptions"));
        Assert.Contains("PickText", Public("MenuIconGridOptions"));
        Assert.Contains("RestText", Public("MenuIconGridOptions"));
        Assert.Contains("TabsText", Public("ModWindowOptions"));
        Assert.Contains("CrossMark", Public("MenuListItem"));
        Assert.Contains(Toolkit.Type(edition, "ModWindowSize").Fields, f => f.Name == "ExtraWide");
        var page = Toolkit.Type(edition, "MenuPage").Methods.Where(m => m.IsPublic).ToList();
        Assert.Contains(page, m => m.Name == "AddChips" && m.Parameters.Count == 5);
        Assert.Contains(page, m => m.Name == "AddSearch" && m.Parameters.Count == 5);
        Assert.Contains(page, m => m.Name == "AddSearch" && m.Parameters.Count == 3);
    }

    [Theory]
    [InlineData("KitWindowView", "Layout", "KitWindowView::LayoutExtra")]
    [InlineData("KitWindowView", "Build", "KitExtra::Wanted")]
    [InlineData("KitWindowView", "Build", "KitWindowView::BuildExtra")]
    [InlineData("KitWindowView", "LayoutExtra", "KitExtra::Of")]
    [InlineData("KitWindowView", "LayoutExtra", "KitExtra::DrawnUnlike")]            // the split changed: the page is made again
    [InlineData("KitWindowView", "PlaceTabs", "KitWindowView::focusLine")]            // no name line, no name beside the tabs
    [InlineData("KitWindowView", "Layout", "KitExtra::IsLow")]                        // a half wider than high
    [InlineData("KitWindowView", "PlaceTabs", "KitExtra::Beside")]                    // its name line, beside the tabs
    [InlineData("KitChips", "get_K", "KitExtra::WrapK")]                             // its smaller page of filters
    [InlineData("KitHost", "PinRows", "KitHost::PlaceInHeader")]                     // the search goes into the header
    [InlineData("KitWindowView", "PlaceInHeader", "KitWindowView::extra")]           // in that look only
    [InlineData("KitWindowView", "BuildExtra", "KitChips::CrossSprite")]             // the x
    [InlineData("KitWindowView", "get_CloseButton", "KitWindowView::xButton")]
    [InlineData("KitWindowView", "Tick", "KitWindowView::TickCloseGlyph")]           // the pad's picture on Close, in every window
    [InlineData("KitWindowView", "TickCloseGlyph", "KitHost::PadActive")]
    [InlineData("KitWindowView", "Tick", "KitWindowView::TickPill")]
    [InlineData("KitWindowView", "ShowFocus", "KitWindowView::ShowName")]
    [InlineData("KitHost", "PlaceCursor", "ListBodyView::RealizeFirst")]
    [InlineData("ListBodyView", "FitCells", "KitGridMath::FitLoose")]
    [InlineData("KitChips", "PlaceBlock", "KitHost::get_Specs")]
    [InlineData("CustomRowView", "Bind", "KitChips::Into")]
    [InlineData("KitChips", "Draw", "KitChips::get_K")]                              // what grows in a split screen
    [InlineData("InputRowView", "Bind", "KitExtra::K")]
    [InlineData("InputRowView", "get_Height", "KitExtra::Header")]
    [InlineData("GridCellView", "Relabel", "KitExtra::K")]
    [InlineData("ListBodyView", "Bind", "KitExtra::CellCap")]
    [InlineData("KitHost", "BandNow", "KitHost::get_Extra")]
    [InlineData("KitHost", "MakeBand", "KitHost::get_Extra")]
    [InlineData("KitWindowView", "SizeIconTabs", "KitExtra::Header")]
    [InlineData("KitWindowView", "SizeIconTabs", "KitTabMath::Size")]
    [InlineData("KitWindowView", "SwitchTab", "KitWindowView::dimmed")]
    [InlineData("KitWindowView", "Show", "KitWindowView::AskDim")]
    [InlineData("ListBodyView", "Sync", "KitGridMath::Take")]
    [InlineData("ListBodyView", "FitCells", "KitHost::get_SplitView")]
    [InlineData("GridCellView", "Relabel", "MenuListItem::get_CrossMark")]
    [InlineData("KitHost", "TickRows", "MenuIconGridOptions::get_OptionsText")]
    [InlineData("KitBuild", "Map", "KitBuild::PinChips")]
    [InlineData("InputRowView", "Bind", "KitChips::PlaceRight")]
    [InlineData("InputRowView", "Link", "KitChips::LinkAfter")]
    public void TheCodeUsesThem(string type, string method, string used)
    {
        foreach (var edition in new[] { "net472", "net6.0" }) Assert.Contains(used, Toolkit.Uses(edition, type, method));
    }

    // Every part of the new look asks its host for Extra: only a window has one, and only the ExtraWide look sets it.
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void OtherHostsHaveNoExtraLook(string edition)
    {
        var overriding = Toolkit.Type(edition, "KitHost").Module.Types.Where(t => t.BaseType?.Name == "KitHost" && t.Methods.Any(m => m.Name == "get_Extra")).Select(t => t.Name);
        Assert.Equal(new[] { "KitWindowView" }, overriding.ToArray());
        Assert.Contains("KitWindowView::extra", Toolkit.Uses(edition, "KitWindowView", "get_Extra"));
    }
}
