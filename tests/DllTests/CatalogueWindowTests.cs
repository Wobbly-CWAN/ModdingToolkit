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
        Assert.Contains("CrossMark", Public("MenuListItem"));
        Assert.Contains(Toolkit.Type(edition, "ModWindowSize").Fields, f => f.Name == "ExtraWide");
        var page = Toolkit.Type(edition, "MenuPage").Methods.Where(m => m.IsPublic).ToList();
        Assert.Contains(page, m => m.Name == "AddChips" && m.Parameters.Count == 5);
        Assert.Contains(page, m => m.Name == "AddSearch" && m.Parameters.Count == 5);
        Assert.Contains(page, m => m.Name == "AddSearch" && m.Parameters.Count == 3);
    }

    [Theory]
    [InlineData("KitWindowView", "Layout", "KitTabMath::Window")]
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
    [InlineData("KitWindowView", "Tick", "KitWindowView::TickCloseGlyph")]           // the pad's picture on Close, in every window
    [InlineData("KitWindowView", "TickCloseGlyph", "KitHost::PadActive")]
    public void TheCodeUsesThem(string type, string method, string used)
    {
        foreach (var edition in new[] { "net472", "net6.0" }) Assert.Contains(used, Toolkit.Uses(edition, type, method));
    }
}
