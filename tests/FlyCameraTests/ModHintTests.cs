using System;
using ModdingToolkit;
using UnityEngine;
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

    [Fact]
    public void SameComparesKeys()
    {
        var kept = new[] { new ModHint(KeyCode.Z, "paint") };
        Assert.True(HintList.Same(new[] { new ModHint(KeyCode.Z, "paint") }, kept));
        Assert.False(HintList.Same(new[] { new ModHint(KeyCode.C, "paint") }, kept));
        Assert.False(HintList.Same(new[] { new ModHint(KeyCode.Z, ModFlyButton.Use, "paint") }, kept));
    }

    [Fact]
    public void WithKeepsTheKey()
    {
        var h = new ModHint(KeyCode.Z, ModFlyButton.Extra1, "a").With("b");
        Assert.Equal(KeyCode.Z, h.Key);
        Assert.Equal(ModFlyButton.Extra1, h.Button);
        Assert.True(h.Keyed && h.HasPad);
        Assert.Equal("b", h.Text);
    }

    [Fact]
    public void APadLeavesOutKeysWithoutAPadButton()
    {
        var hints = new[]
        {
            new ModHint(KeyCode.Z, ""), new ModHint(ModFlyButton.Use, "one"),                 // the first half goes
            new ModHint(ModFlyButton.Back, ""), new ModHint(KeyCode.C, "two"),                // the second goes: the first keeps the text
            new ModHint(KeyCode.V, "three"),
            new ModHint(KeyCode.B, ModFlyButton.Extra1, "four"),
            new ModHint(KeyCode.None, "five"),
        };
        Assert.Same(hints, HintList.Shown(hints, false));
        var pad = HintList.Shown(hints, true);
        Assert.Equal(new[] { "one", "two", "four", "five" }, Array.ConvertAll(pad, h => h.Text));
        Assert.Equal(ModFlyButton.Back, pad[1].Button);
    }
}
