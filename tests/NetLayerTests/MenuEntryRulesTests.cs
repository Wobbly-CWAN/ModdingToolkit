using ModdingToolkit;
using Xunit;

/// <summary>The mods menu's root when entries with a shown callback come and go (0.10.0).</summary>
public class MenuEntryRulesTests
{
    private const string A = "a", B = "b", C = "c", D = "d";
    private static readonly string[] Order = { A, B, C, D };

    [Fact]
    public void TheSameEntriesNeedNoNewDraw() => Assert.False(MenuEntryRules.Changed(new[] { A, C }, new[] { A, C }));

    [Theory]
    [InlineData(new[] { "a" })]                     // one went
    [InlineData(new[] { "a", "b", "c" })]           // one came
    [InlineData(new[] { "a", "d" })]                // one for another
    public void OtherEntriesAreDrawnAgain(string[] now) => Assert.True(MenuEntryRules.Changed(new[] { A, C }, now));

    [Theory]
    [InlineData("b", new[] { "a", "c", "d" }, "c")]  // the next one
    [InlineData("b", new[] { "a", "d" }, "d")]       // the next shown one
    [InlineData("d", new[] { "a", "b" }, "b")]       // none after: the one before
    public void AGoneEntrysCursorGoesToTheNearest(string gone, string[] shown, string nearest) =>
        Assert.Equal(nearest, MenuEntryRules.Nearest(Order, shown, gone));

    [Fact]
    public void NoNeighbourIsAskedFor()
    {
        Assert.Null(MenuEntryRules.Nearest(Order, new[] { A, B }, B));       // still shown
        Assert.Null(MenuEntryRules.Nearest(Order, new string[0], B));        // nothing shown
        Assert.Null(MenuEntryRules.Nearest(Order, new[] { A }, "elsewhere"));   // not in this root
    }
}
