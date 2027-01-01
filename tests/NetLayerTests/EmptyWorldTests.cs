using System;
using System.Collections.Generic;
using ModdingToolkit;
using Xunit;

public class EmptyWorldTests
{
    // Free roam and playable, per kind. A new kind fails the test below until it's decided here.
    private static readonly Dictionary<WorldKind, (bool freeRoam, bool playable)> Kinds = new Dictionary<WorldKind, (bool, bool)>
    {
        { WorldKind.None, (false, false) },
        { WorldKind.MainMenu, (false, false) },
        { WorldKind.Island, (true, true) },
        { WorldKind.Space, (true, true) },
        { WorldKind.ArcadeLobby, (false, false) },
        { WorldKind.Arcade, (false, false) },
        { WorldKind.Other, (true, true) },
        { WorldKind.Empty, (false, true) },
    };

    [Fact]
    public void EveryKindIsDecided()
    {
        foreach (WorldKind k in Enum.GetValues(typeof(WorldKind)))
        {
            Assert.True(Kinds.ContainsKey(k), k + " isn't decided");
            Assert.Equal(Kinds[k].freeRoam, KindRules.FreeRoam(k));   // money is refused outside free roam, so also in Empty
            Assert.Equal(Kinds[k].playable, KindRules.Playable(k));
        }
        Assert.Equal(7, (int)WorldKind.Empty);
    }

    [Theory]
    [InlineData(0, true, false, WorldKind.Empty)]
    [InlineData(1, true, false, WorldKind.Empty)]    // a guest's stale lobby data
    [InlineData(2, true, false, WorldKind.Arcade)]   // the arcade's own sandbox
    [InlineData(0, false, false, WorldKind.None)]    // another unnamed scene
    [InlineData(1, false, false, WorldKind.Arcade)]
    [InlineData(2, false, false, WorldKind.Arcade)]
    [InlineData(0, false, true, WorldKind.MainMenu)]
    [InlineData(2, false, true, WorldKind.Arcade)]
    public void UnnamedScenes(int mode, bool emptyHere, bool menuScene, WorldKind expected) =>
        Assert.Equal(expected, KindRules.Unnamed(mode, emptyHere, menuScene));

    [Theory]
    [InlineData(0f, 0f, true)]
    [InlineData(1490f, -1490f, true)]
    [InlineData(1491f, 0f, false)]
    [InlineData(0f, -1491f, false)]
    [InlineData(float.NaN, 0f, false)]
    public void Area(float x, float z, bool inside) => Assert.Equal(inside, EmptyWorldRules.InArea(x, z));
}
