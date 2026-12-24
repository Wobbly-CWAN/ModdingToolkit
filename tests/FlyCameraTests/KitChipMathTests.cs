using System.Linq;
using ModdingToolkit;
using Xunit;

public class KitChipMathTests
{
    private static int Lay(float[] widths, float room, bool wrap, out float[] x, out int[] line, out float[] w)
    {
        x = new float[widths.Length]; line = new int[widths.Length]; w = new float[widths.Length];
        return KitChipMath.Lay(widths, room, wrap, x, line, w);
    }

    [Fact]
    public void NoChipsAreOneEmptyLine()
    {
        Assert.Equal(1, Lay(new float[0], 500f, true, out _, out _, out _));
        Assert.Equal(48f, KitChipMath.Tall(1));
    }

    [Fact]
    public void OneChipStartsTheLine()
    {
        Assert.Equal(1, Lay(new[] { 80f }, 500f, true, out var x, out var line, out var w));
        Assert.Equal((0f, 0, 80f), (x[0], line[0], w[0]));
    }

    [Fact]
    public void ManyChipsWrapAndNoneSticksOut()
    {
        int lines = Lay(Enumerable.Repeat(100f, 41).ToArray(), 500f, true, out var x, out var line, out var w);
        Assert.Equal(11, lines);   // four to a line: 4 x 100 + 3 x 6 = 418, a fifth would end at 524
        Assert.True(Enumerable.Range(0, 41).All(i => x[i] + w[i] <= 500f));
        Assert.Equal((0f, 1), (x[4], line[4]));
        Assert.Equal(11 * 54f - 6f, KitChipMath.Tall(lines));
    }

    [Fact]
    public void OneLineKeepsThemAll()
    {
        Assert.Equal(1, Lay(Enumerable.Repeat(100f, 41).ToArray(), 500f, false, out var x, out _, out _));
        Assert.Equal(40 * 106f, x[40]);
    }

    [Fact]
    public void AChipWiderThanTheLineIsCutToIt()
    {
        Assert.Equal(2, Lay(new[] { 900f, 50f }, 500f, true, out var x, out var line, out var w));
        Assert.Equal(500f, w[0]);
        Assert.Equal((0f, 1), (x[1], line[1]));
    }

    [Theory]
    [InlineData(-1, 0, 0)]       // no cursor: as it was
    [InlineData(9, 0, 554)]      // the last chip: to the end
    [InlineData(0, 554, 0)]      // back to the first
    [InlineData(2, 100, 100)]    // in view: the line stays
    [InlineData(-1, 9999, 554)]  // never past the end
    public void TheLineSlidesToTheCursorsChip(int focus, float from, float to)
    {
        Lay(Enumerable.Repeat(100f, 10).ToArray(), 500f, false, out var x, out _, out var w);
        Assert.Equal(to, KitChipMath.Slide(x, w, 10, focus, 500f, from));
    }
}
