using System;
using ModdingToolkit;
using Xunit;

public class HintListTests
{
    private static readonly ModHint[] Kept = { new ModHint(ModFlyButton.Use, "Take"), new ModHint(ModFlyButton.Back, "Back") };

    [Fact]
    public void TheSameHintsInAnotherListAreTheSame() => Assert.True(HintList.Same(
        new[] { new ModHint(ModFlyButton.Use, "Take"), null, new ModHint(ModFlyButton.Back, "Back") }, Kept));

    [Fact]
    public void AnotherTextButtonOrNumberIsNot()
    {
        Assert.False(HintList.Same(new[] { Kept[0], new ModHint(ModFlyButton.Back, "Out") }, Kept));
        Assert.False(HintList.Same(new[] { Kept[0], new ModHint(ModFlyButton.Use, "Back") }, Kept));
        Assert.False(HintList.Same(new[] { Kept[0] }, Kept));
        Assert.False(HintList.Same(new[] { Kept[0], Kept[1], Kept[0] }, Kept));
        Assert.False(HintList.Same(null, Kept));
        Assert.True(HintList.Same(null, new ModHint[0]));
        Assert.False(HintList.Same(new ModHint[0], null));
    }

    [Fact]
    public void AskingEveryFrameMakesNoGarbage()
    {
        var given = new[] { Kept[0], Kept[1] };
        HintList.Same(given, Kept);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) HintList.Same(given, Kept);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
