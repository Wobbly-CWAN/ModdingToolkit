using ModdingToolkit;
using Xunit;

public class KitCursorKeyTests
{
    public static TheoryData<string> Keys() => new TheoryData<string>
    {
        "button\nPlay",
        "item\n\u0001ST Player 5",
        "cell\n\u000142",   // a key that is a number
        "custom\n\u0002swatches",
        "button\na\u0003b",
    };

    [Theory]
    [MemberData(nameof(Keys))]
    [InlineData(null)]
    public void AKeyWithoutAControlStaysWhole(string key)
    {
        Assert.Equal(key, KitCursorKey.Split(key, out int control));
        Assert.Equal(-1, control);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void AControlsNumberComesBackOffTheKey(string key)
    {
        Assert.Equal(key, KitCursorKey.Split(KitCursorKey.With(key, 3), out int control));
        Assert.Equal(3, control);
        Assert.Equal(key, KitCursorKey.With(key, -1));
    }

    [Fact]
    public void TheMarksDiffer()
    {
        Assert.NotEqual(KitCursorKey.Item, KitCursorKey.Custom);
        Assert.NotEqual(KitCursorKey.Item, KitCursorKey.Control);
        Assert.NotEqual(KitCursorKey.Custom, KitCursorKey.Control);
    }
}
