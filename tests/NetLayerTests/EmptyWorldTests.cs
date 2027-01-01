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

    // Nothing may be written in the empty world; the arcade's own sandbox (mode Game) behaves as any arcade game.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Protects(int mode, bool expected) => Assert.Equal(expected, KindRules.Protects(mode));

    [Fact]
    public void AnUnsetTripHasAReason() => Assert.Equal("The world couldn't be loaded.", default(ModWorldTrip).Reason);

    [Theory]
    [InlineData(0f, 0f, true)]
    [InlineData(1490f, -1490f, true)]
    [InlineData(1491f, 0f, false)]
    [InlineData(0f, -1491f, false)]
    [InlineData(float.NaN, 0f, false)]
    public void Area(float x, float z, bool inside) => Assert.Equal(inside, EmptyWorldRules.InArea(x, z));

    [Theory]
    // available, host, loading, kind, no arcade: the first "no" in this order answers.
    [InlineData(false, false, true, WorldKind.Arcade, false, ModWorldTripStatus.Unavailable)]
    [InlineData(true, false, true, WorldKind.Arcade, false, ModWorldTripStatus.NotHost)]
    [InlineData(true, true, true, WorldKind.Arcade, false, ModWorldTripStatus.Loading)]
    [InlineData(true, true, true, WorldKind.None, true, ModWorldTripStatus.Loading)]
    [InlineData(true, true, false, WorldKind.Arcade, true, ModWorldTripStatus.NotHere)]
    [InlineData(true, true, false, WorldKind.Space, true, ModWorldTripStatus.NotHere)]
    [InlineData(true, true, false, WorldKind.Empty, true, ModWorldTripStatus.NotHere)]
    [InlineData(true, true, false, WorldKind.Island, false, ModWorldTripStatus.NotHere)]
    [InlineData(true, true, false, WorldKind.Island, true, ModWorldTripStatus.Started)]
    public void GoOrder(bool available, bool host, bool loading, WorldKind kind, bool noArcade, ModWorldTripStatus expected) =>
        Assert.Equal(expected, EmptyWorldRules.Go(available, host, loading, kind, noArcade));

    [Theory]
    [InlineData(WorldKind.Island, false, true, ModWorldTripStatus.NotHere)]
    [InlineData(WorldKind.None, true, true, ModWorldTripStatus.NotHere)]
    [InlineData(WorldKind.Empty, false, true, ModWorldTripStatus.NotHost)]
    [InlineData(WorldKind.Empty, true, true, ModWorldTripStatus.Loading)]
    [InlineData(WorldKind.Empty, true, false, ModWorldTripStatus.Started)]
    public void LeaveOrder(WorldKind kind, bool host, bool loading, ModWorldTripStatus expected) =>
        Assert.Equal(expected, EmptyWorldRules.Leave(kind, host, loading));

    [Theory]
    [InlineData(ModWorldTripStatus.Started, false, null)]
    [InlineData(ModWorldTripStatus.NotHost, false, "Only the host can do that.")]
    [InlineData(ModWorldTripStatus.NotHere, false, "You can go there from the island only.")]
    [InlineData(ModWorldTripStatus.NotHere, true, "You aren't in the empty world.")]
    [InlineData(ModWorldTripStatus.Loading, false, "Wait until the world has loaded.")]
    [InlineData(ModWorldTripStatus.Unavailable, false, "This game version has no empty world.")]
    [InlineData(ModWorldTripStatus.Failed, false, "The world couldn't be loaded.")]
    public void Reasons(ModWorldTripStatus status, bool leaving, string reason)
    {
        var trip = EmptyWorldRules.Answer(status, leaving);
        Assert.Equal(reason, trip.Reason);
        Assert.Equal(status == ModWorldTripStatus.Started, trip.Started);
        Assert.False(default(ModWorldTrip).Started);
    }

    [Fact]
    public void TheVersionSwitch()
    {
        var old = new Version(0, 9, 6, 5);
        Assert.True(EmptyWorldRules.AllowedOn(old));   // nothing is switched off until a run on a version fails
        Assert.False(EmptyWorldRules.AllowedOn(old, new[] { old }));
        Assert.True(EmptyWorldRules.AllowedOn(new Version(1, 2, 0, 0), new[] { old }));
        Assert.True(EmptyWorldRules.AllowedOn(null, new[] { old }));
    }
}
