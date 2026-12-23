using ModdingToolkit;
using UnityEngine;
using Xunit;

public class FlyMotionTests
{
    private const float Dt = 1f / 60f;
    private static readonly Vector3 Zero = default;

    private static FlyMotion At(float pitch = 0f, float yaw = 0f)
    {
        var m = new FlyMotion();
        m.Start(Zero, pitch, yaw);
        return m;
    }

    private static void Run(FlyMotion m, Vector3 move, int frames, bool boost = false, FlySweep sweep = null, float range = 80f)
    {
        for (int i = 0; i < frames; i++) m.Step(move, boost, 0f, 0f, Dt, sweep, Zero, range);
    }

    [Fact]
    public void LookingDownDoesNotDive()
    {
        var m = At(pitch: 60f);
        Run(m, new Vector3(0, 0, 1), 60);
        Assert.Equal(0f, m.Position.y, 3);
        Assert.InRange(m.Position.z, 4.5f, 5f);
    }

    [Fact]
    public void FollowsYaw()
    {
        var m = At(yaw: 90f);
        Run(m, new Vector3(0, 0, 1), 60);
        Assert.True(m.Position.x > 4f);
        Assert.Equal(0f, m.Position.z, 3);
        Assert.Equal(1f, m.Forward.x, 3);
    }

    [Fact]
    public void UpIsWorldUpAndBoostIsFaster()
    {
        var m = At(pitch: -40f);
        Run(m, new Vector3(0, 1, 0), 60, boost: true);
        Assert.InRange(m.Position.y, 13f, 15f);
        Assert.Equal(0f, m.Position.z, 3);
    }

    [Fact]
    public void DiagonalIsNoFaster()
    {
        var straight = At();
        var diagonal = At();
        Run(straight, new Vector3(0, 0, 1), 60);
        Run(diagonal, new Vector3(1, 0, 1), 60);
        Assert.Equal(straight.Position.magnitude, diagonal.Position.magnitude, 3);
    }

    [Fact]
    public void ALongFrameIsCapped()
    {
        var m = At();
        for (int i = 0; i < 2; i++) m.Step(new Vector3(0, 0, 1), false, 0, 0, 1f, null, Zero, 80f);
        Assert.InRange(m.Position.z, 0f, 2 * FlyMotion.Speed * FlyMotion.MaxStep + 0.001f);
    }

    [Fact]
    public void PitchIsClampedAndReadAsSigned()
    {
        var m = At(pitch: 350f);
        Assert.Equal(-10f, m.Pitch, 3);
        m.Step(Zero, false, 0f, -100f, Dt, null, Zero, 80f);
        Assert.Equal(85f, m.Pitch, 3);
    }

    // A wall across +z at 2 m, met by the sphere's surface.
    private static bool Wall(Vector3 from, Vector3 direction, float distance, out float hit, out Vector3 normal)
    {
        normal = new Vector3(0, 0, -1);
        hit = 0f;
        if (direction.z <= 0.00001f) return false;
        hit = (2f - FlyMotion.Radius - from.z) / direction.z;
        return hit >= -0.0001f && hit <= distance;
    }

    [Fact]
    public void SlidesAlongAWall()
    {
        var m = At(yaw: 45f);
        Run(m, new Vector3(0, 0, 1), 90, sweep: Wall);
        Assert.InRange(m.Position.z, 1.7f, 2f - FlyMotion.Radius);
        Assert.True(m.Position.x > 4f, "slid " + m.Position.x);
    }

    [Fact]
    public void TheRangeHoldsIt()
    {
        var m = At();
        Run(m, new Vector3(0, 0, 1), 30, range: 10f);
        Assert.False(m.AtRange);
        Run(m, new Vector3(0, 0, 1), 200, range: 10f);
        Assert.True(m.AtRange);
        Assert.Equal(10f, m.Position.magnitude, 3);
        Run(m, Zero, 30, range: 10f);
        Assert.True(m.AtRange);
    }
}

public class FlyButtonTests
{
    [Fact]
    public void CountsOnlyAfterBeingSeenUp()
    {
        var s = new FlyButtonState();
        Assert.False(s.Step(ModFlyButton.Use, true, false, 0f));
        Assert.False(s.Step(ModFlyButton.Use, true, false, 1f));
        Assert.False(s.Step(ModFlyButton.Use, false, false, 1.1f));
        Assert.True(s.Step(ModFlyButton.Use, true, false, 1.2f));
        s.Disarm();
        Assert.False(s.Step(ModFlyButton.Use, true, false, 1.3f));
    }

    [Fact]
    public void UseAndBackNeverRepeat()
    {
        foreach (var b in new[] { ModFlyButton.Use, ModFlyButton.Back, ModFlyButton.Extra1, ModFlyButton.Extra2 })
        {
            var s = new FlyButtonState();
            s.Step(b, false, false, 0f);
            Assert.True(s.Step(b, true, false, 0.1f));
            for (float t = 0.2f; t < 3f; t += 0.1f) Assert.False(s.Step(b, true, false, t));
        }
    }

    [Fact]
    public void RaiseRepeatsWhenHeld()
    {
        var s = new FlyButtonState();
        s.Step(ModFlyButton.Raise, false, false, 0f);
        Assert.True(s.Step(ModFlyButton.Raise, true, false, 1f));
        Assert.False(s.Step(ModFlyButton.Raise, true, false, 1.39f));
        Assert.True(s.Step(ModFlyButton.Raise, true, false, 1.41f));
        Assert.False(s.Step(ModFlyButton.Raise, true, false, 1.47f));
        Assert.True(s.Step(ModFlyButton.Raise, true, false, 1.49f));
        Assert.True(s.Step(ModFlyButton.Raise, true, false, 5f));      // a long frame: one press
        Assert.False(s.Step(ModFlyButton.Raise, true, false, 5.01f));
    }

    [Fact]
    public void TurnDoesNotRepeat()
    {
        var s = new FlyButtonState();
        s.Step(ModFlyButton.TurnRight, false, false, 0f);
        Assert.True(s.Step(ModFlyButton.TurnRight, true, false, 1f));
        for (float t = 1.1f; t < 3f; t += 0.1f) Assert.False(s.Step(ModFlyButton.TurnRight, true, false, t));
    }

    [Fact]
    public void AShortPressIsATapAndALongOneIsHeld()
    {
        var s = new FlyButtonState();
        int i = (int)ModFlyButton.TurnLeft;
        s.Step(ModFlyButton.TurnLeft, false, false, 0f);
        s.Step(ModFlyButton.TurnLeft, true, false, 1f);
        Assert.False(s.Tapped[i]);
        s.Step(ModFlyButton.TurnLeft, true, false, 1.1f);
        Assert.Equal(0.1f, s.HeldFor[i], 3);
        s.Step(ModFlyButton.TurnLeft, false, false, 1.2f);
        Assert.True(s.Tapped[i]);
        Assert.Equal(0f, s.HeldFor[i]);
        s.Step(ModFlyButton.TurnLeft, false, false, 1.21f);
        Assert.False(s.Tapped[i]);
        s.Step(ModFlyButton.TurnLeft, true, false, 2f);
        s.Step(ModFlyButton.TurnLeft, true, false, 2.5f);
        Assert.Equal(0.5f, s.HeldFor[i], 3);
        s.Step(ModFlyButton.TurnLeft, false, false, 2.6f);
        Assert.False(s.Tapped[i]);
    }

    [Fact]
    public void DisarmMidPressIsNoTap()
    {
        var s = new FlyButtonState();
        int i = (int)ModFlyButton.TurnLeft;
        s.Step(ModFlyButton.TurnLeft, false, false, 0f);
        s.Step(ModFlyButton.TurnLeft, true, false, 1f);
        s.Fast = true;
        s.Disarm();
        Assert.False(s.Fast);
        Assert.Equal(0f, s.HeldFor[i]);
        s.Step(ModFlyButton.TurnLeft, false, false, 1.1f);
        Assert.False(s.Tapped[i]);
    }

    [Fact]
    public void EveryWheelNotchCountsOnceArmed()
    {
        var s = new FlyButtonState();
        Assert.False(s.Step(ModFlyButton.TurnLeft, false, true, 0f));
        Assert.True(s.Step(ModFlyButton.TurnLeft, false, true, 0.01f));
        Assert.True(s.Step(ModFlyButton.TurnLeft, false, true, 0.02f));
        Assert.True(s.Notched[(int)ModFlyButton.TurnLeft]);
        s.Step(ModFlyButton.TurnLeft, false, false, 0.03f);
        Assert.False(s.Notched[(int)ModFlyButton.TurnLeft]);
    }
}
