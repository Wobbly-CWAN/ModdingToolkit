using ModdingToolkit;
using Xunit;

// A heading of 50, then the first row of 76 (its middle at 88), in a view of 600 over 900 of content.
public class KitScrollMathTests
{
    private static float First(float pos, bool centre, float contentH = 900f, float mid = 88f) =>
        KitScrollMath.Target(mid, 38f, pos, 600f, contentH, centre, true);

    private static float Later(float pos, bool centre) => KitScrollMath.Target(700f, 38f, pos, 600f, 900f, centre, false);

    [Theory]
    [InlineData(284f, false)]
    [InlineData(50f, false)]
    [InlineData(0f, false)]
    [InlineData(284f, true)]
    public void TheFirstRowOutOfViewOrCentredGoesToTheVeryTop(float pos, bool centre)
    {
        // Kept and in view (50, 0): it stays where it is.
        bool inView = !centre && pos <= 50f;
        Assert.Equal(inView ? pos : 0f, First(pos, centre));
    }

    [Fact]
    public void ALaterRowShowsWholeOrCentred()
    {
        Assert.Equal(138f, Later(0f, false));
        Assert.Equal(300f, Later(0f, true));
    }

    [Fact]
    public void APageThatFitsStays() => Assert.Equal(20f, First(20f, true, 500f));

    [Fact]
    public void AFirstRowFarDownIsNotTheTop() => Assert.NotEqual(0f, First(0f, true, 900f, 700f));
}
