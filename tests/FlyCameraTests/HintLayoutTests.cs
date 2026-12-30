using ModdingToolkit;
using UnityEngine;
using Xunit;

public class HintLayoutTests
{
    // Two-way split at 1080p, holding a piece on a pad, in 1080ths: 960 wide, the minimap's right edge at 175.
    private static readonly float[] Holding = { 154f, 171f, 189f, 126f };

    [Fact]
    public void OneRowWhenItFits() => Assert.Equal(new[] { 0 }, HintLayout.Rows(Holding, 749f, 24f));

    [Fact]
    public void TwoEvenRowsWhenItDoesNot() => Assert.Equal(new[] { 0, 2 }, HintLayout.Rows(Holding, 600f, 24f));

    [Fact]
    public void NoHintsIsOneEmptyRow() => Assert.Equal(new[] { 0 }, HintLayout.Rows(new float[0], 600f, 24f));

    [Fact]
    public void InTheMiddleUnlessTheMinimapIsThere()
    {
        Assert.Equal(760f, HintLayout.Left(1920f, 366f, 1900f, 400f));
        Assert.Equal(191f, HintLayout.Left(960f, 191f, 940f, 712f));
        Assert.Equal(191f, HintLayout.Left(960f, 191f, 940f, 900f));   // too wide: it runs out on the right, never over the map
    }
}

public class StartBehindTests
{
    private static FlyMotion From(float yaw, FlySweep sweep)
    {
        var m = new FlyMotion();
        m.StartBehind(new Vector3(0f, 1f, 0f), yaw, sweep);
        return m;
    }

    // A wall at z = -at, seen from inside.
    private static FlySweep Wall(float at) => (Vector3 from, Vector3 way, float length, out float hit, out Vector3 normal) =>
    {
        normal = new Vector3(0f, 0f, 1f);
        hit = way.z < -0.001f ? (from.z + at) / -way.z : float.MaxValue;
        return hit <= length;
    };

    [Fact]
    public void InTheOpenItIsBehindAndAbove()
    {
        var m = From(0f, null);
        Assert.Equal(-3.5f, m.Position.z, 3);
        Assert.Equal(2.5f, m.Position.y, 3);
        Assert.Equal(15f, m.Pitch, 3);
        Assert.Equal(0f, m.Yaw, 3);
    }

    [Fact]
    public void AWallAFewMetresBackOnlyBringsItCloser()
    {
        var m = From(0f, Wall(2.5f));
        Assert.Equal(-2.49f, m.Position.z, 2);
        Assert.Equal(0f, m.Yaw, 3);
    }

    [Fact]
    public void WithTheirBackToAWallItTurnsUntilThereIsRoom()
    {
        var m = From(0f, Wall(0.5f));
        Assert.True(m.Position.z > -0.5f);
        Assert.True(m.Position.magnitude > 2f);
        Assert.True(m.Forward.x * -m.Position.x + m.Forward.z * -m.Position.z > 0f);   // the character is ahead
    }

    [Fact]
    public void ClosedInItStaysWithTheCharacter()
    {
        FlySweep box = (Vector3 f, Vector3 w, float l, out float hit, out Vector3 n) => { hit = 0.3f; n = w * -1f; return true; };
        Assert.True(From(0f, box).Position.magnitude < 2f);
    }
}
