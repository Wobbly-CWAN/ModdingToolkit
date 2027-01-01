// The 0.9.0 parts of the fly camera that need no game: a mod's own steering, its speed, flying through things above the
// ground, GoTo, and holding the body.
using ModdingToolkit;
using UnityEngine;
using Xunit;

public class FlySteeredTests
{
    private const float Dt = 1f / 60f;
    private static readonly Vector3 Zero = default;

    private static FlyMotion Steered()
    {
        var m = new FlyMotion { PerLook = 1f };
        m.Start(Zero, 0f, 0f);
        return m;
    }

    private static void Step(FlyMotion m, FlyDrive drive, float dt = Dt, FlySweep sweep = null, float range = 2500f)
    {
        drive.Take(out var move, out var look, out bool fast);
        m.Step(move, fast, look.x, look.y, dt, sweep, Zero, range);
    }

    [Fact]
    public void OneDriveIsOneStep()
    {
        var m = Steered();
        var d = new FlyDrive();
        d.Set(new Vector3(0, 0, 1), new Vector2(10f, 0f), true);
        Step(m, d);
        float speed = m.Velocity.magnitude, yaw = m.Yaw;
        Assert.True(speed > 0f);
        Step(m, d);   // nothing handed over: it slows down as when the keys are let go, and doesn't turn
        Assert.Equal(yaw, m.Yaw);
        Assert.True(m.Velocity.magnitude < speed);
        for (int i = 0; i < 10; i++) Step(m, d);
        Assert.Equal(0f, m.Velocity.magnitude, 4);
        d.Take(out var move, out var look, out bool fast);
        Assert.Equal(0f, move.magnitude);
        Assert.Equal(0f, look.x);
        Assert.False(fast);
    }

    [Fact]
    public void LookIsInDegrees()
    {
        var m = Steered();
        var d = new FlyDrive();
        d.Set(Zero, new Vector2(30f, 20f), false);
        Step(m, d);
        Assert.Equal(30f, m.Yaw, 4);
        Assert.Equal(-20f, m.Pitch, 4);   // looking up is a negative pitch
        d.Set(Zero, new Vector2(0f, -500f), false);
        Step(m, d);
        Assert.Equal(FlyMotion.PitchLimit, m.Pitch);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void WhatIsNoNumberCountsAsNothing(float bad)
    {
        var d = new FlyDrive();
        d.Set(new Vector3(bad, bad, bad), new Vector2(bad, bad), false);
        d.Take(out var move, out var look, out _);
        Assert.Equal(0f, move.x);
        Assert.Equal(0f, move.y);
        Assert.Equal(0f, move.z);
        Assert.Equal(0f, look.x);
        Assert.Equal(0f, look.y);
    }

    [Fact]
    public void AnAxisIsNeverMoreThanOne()
    {
        var d = new FlyDrive();
        d.Set(new Vector3(7f, -7f, 0.5f), default, false);
        d.Take(out var move, out _, out _);
        Assert.Equal(1f, move.x);
        Assert.Equal(-1f, move.y);
        Assert.Equal(0.5f, move.z);
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(2f, 2f)]
    [InlineData(150f, 150f)]
    [InlineData(1000f, 200f)]
    [InlineData(float.NaN, 5f)]
    public void TheSpeedIsHeldBetweenOneAndTwoHundred(float asked, float got)
    {
        var m = Steered();
        m.SetCruise(asked);
        Assert.Equal(got, m.Cruise);
    }

    [Fact]
    public void AtAHundredAndFiftyAndTwentyFramesItMovesSevenAndAHalfMetresAStep()
    {
        var m = Steered();
        m.SetCruise(150f);
        for (int i = 0; i < 4; i++) m.Step(new Vector3(0, 0, 1), false, 0, 0, 0.05f, null, Zero, 2500f);
        float before = m.Position.z;
        m.Step(new Vector3(0, 0, 1), false, 0, 0, 0.05f, null, Zero, 2500f);
        Assert.Equal(7.5f, m.Position.z - before, 3);
    }

    [Fact]
    public void FastIsThreeTimesTheSpeed()
    {
        var m = Steered();
        m.SetCruise(20f);
        for (int i = 0; i < 30; i++) m.Step(new Vector3(0, 0, 1), true, 0, 0, Dt, null, Zero, 2500f);
        Assert.Equal(60f, m.Velocity.magnitude, 3);
    }

    // A wall across +z at 2 m, as a sweep sees it.
    private static bool Wall(Vector3 from, Vector3 direction, float distance, out float hit, out Vector3 normal)
    {
        normal = new Vector3(0, 0, -1);
        hit = 0f;
        if (direction.z <= 0.00001f) return false;
        hit = (2f - FlyMotion.Radius - from.z) / direction.z;
        return hit >= -0.0001f && hit <= distance;
    }

    private static bool Ground(Vector3 at, out float height)
    {
        height = -3f;
        return true;
    }

    private static bool NoGround(Vector3 at, out float height)
    {
        height = 0f;
        return false;
    }

    [Fact]
    public void PassingThroughGoesThroughAWallAndStopsAboveTheGround()
    {
        var m = Steered();
        m.Floor = Ground;
        for (int i = 0; i < 60; i++) m.Step(new Vector3(0, -1, 1), false, 0, 0, Dt, Wall, Zero, 2500f);
        Assert.True(m.Position.z > 4f, "through " + m.Position.z);
        Assert.Equal(-3f + FlyMotion.FloorGap, m.Position.y, 4);
    }

    [Fact]
    public void WithoutGroundUnderItPassingThroughIsFree()
    {
        var m = Steered();
        m.Floor = NoGround;
        for (int i = 0; i < 60; i++) m.Step(new Vector3(0, -1, 0), false, 0, 0, Dt, null, Zero, 2500f);
        Assert.True(m.Position.y < -4f);
    }

    [Fact]
    public void TheRangeCannotPullItUnderTheGround()
    {
        var m = Steered();
        m.Floor = (Vector3 at, out float height) => { height = 20f; return true; };
        m.Step(new Vector3(0, 0, 1), false, 0, 0, Dt, null, Zero, 1f);
        Assert.Equal(20f + FlyMotion.FloorGap, m.Position.y, 4);
    }

    [Fact]
    public void GoToPutsItThereAtRest()
    {
        var m = Steered();
        for (int i = 0; i < 30; i++) m.Step(new Vector3(0, 0, 1), false, 0, 0, Dt, null, Zero, 2500f);
        Assert.True(m.GoTo(new Vector3(10, 20, 30), 400f, -350f, Zero, 2500f));
        Assert.Equal(10f, m.Position.x);
        Assert.Equal(20f, m.Position.y);
        Assert.Equal(30f, m.Position.z);
        Assert.Equal(0f, m.Velocity.magnitude);
        Assert.Equal(40f, m.Yaw, 3);
        Assert.Equal(10f, m.Pitch, 3);
    }

    [Fact]
    public void GoToPastTheRangeStopsAtIt()
    {
        var m = Steered();
        Assert.True(m.GoTo(new Vector3(0, 0, 5000), 0f, 0f, Zero, 2500f));
        Assert.Equal(2500f, m.Position.z, 2);
        Assert.True(m.AtRange);
    }

    [Fact]
    public void GoToSomewhereThatIsNoPlaceDoesNothing()
    {
        var m = Steered();
        m.GoTo(new Vector3(1, 2, 3), 4f, 5f, Zero, 80f);
        Assert.False(m.GoTo(new Vector3(float.NaN, 0, 0), 0f, 0f, Zero, 80f));
        Assert.False(m.GoTo(Zero, float.PositiveInfinity, 0f, Zero, 80f));
        Assert.False(m.GoTo(Zero, 0f, float.NaN, Zero, 80f));
        Assert.Equal(1f, m.Position.x);
        Assert.Equal(4f, m.Yaw);
        Assert.Equal(5f, m.Pitch);
    }

    [Fact]
    public void TheBodyIsLookedAtTwiceASecondAndIsAwayPastOneAndAHalfMetres()
    {
        var hold = new FlyHold(new Vector3(0, 1, 0));
        Assert.True(hold.Due(10f));
        Assert.False(hold.Due(10.49f));
        Assert.True(hold.Due(10.5f));
        Assert.False(hold.Away(new Vector3(0, 1, 1.49f)));
        Assert.True(hold.Away(new Vector3(0, 1, 1.51f)));
        Assert.True(hold.Away(new Vector3(0, -2, 0)));
    }
}
