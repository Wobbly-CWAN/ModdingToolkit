using System;
using ModdingToolkit;
using Xunit;

public class ModHintTests
{
    // A mod's switch over a hint's Button meets only named values.
    [Fact]
    public void MoveAndArrowsAreNamedValuesAfterTheButtons()
    {
        Assert.True(Enum.IsDefined(typeof(ModFlyButton), ModHint.Move("m").Button));
        Assert.True(Enum.IsDefined(typeof(ModFlyButton), ModHint.Arrows("a").Button));
        Assert.Equal(FlyButtonState.Count, (int)ModHint.Move("m").Button);
        Assert.Equal(FlyButtonState.Count + 1, (int)ModHint.Arrows("a").Button);
        Assert.True(Enum.IsDefined(typeof(ModFlyButton), ModFlyButton.TurnFine));
        Assert.Equal(FlyButtonState.Count + 2, (int)ModFlyButton.TurnFine);
        Assert.Equal(FlyButtonState.Count + 3, Enum.GetValues(typeof(ModFlyButton)).Length);
    }
}
