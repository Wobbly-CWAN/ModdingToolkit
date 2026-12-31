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
    public void DownAndUpInOneFrameIsAPressAndATap()
    {
        var s = new FlyButtonState();
        int i = (int)ModFlyButton.Use;
        s.Step(ModFlyButton.Use, false, false, 0f);
        Assert.True(s.Step(ModFlyButton.Use, true, false, 1f));      // what GetMouseButtonDown alone gives
        Assert.False(s.Step(ModFlyButton.Use, false, false, 1.02f));
        Assert.True(s.Tapped[i]);
    }

    [Fact]
    public void LetGoAndPressedInOneFrameIsANewPress()
    {
        var s = new FlyButtonState();
        int i = (int)ModFlyButton.Use;
        s.Step(ModFlyButton.Use, false, false, 0f);
        s.Step(ModFlyButton.Use, true, false, 1f);
        Assert.True(s.StepAgain(ModFlyButton.Use, false, 1.1f));
        Assert.True(s.Tapped[i]);
        Assert.Equal(0.1f, s.Released[i], 3);
        Assert.Equal(0f, s.HeldFor[i]);
        int presses = 0;
        for (int f = 0; f < 3; f++) if (s.StepAgain(ModFlyButton.Use, false, 1.2f + f * 0.02f)) presses++;
        Assert.Equal(3, presses);
    }

    [Fact]
    public void StepAgainAfterDisarmGivesNothingUntilSeenUp()
    {
        var s = new FlyButtonState();
        s.Step(ModFlyButton.Use, false, false, 0f);
        s.Step(ModFlyButton.Use, true, false, 1f);
        s.Disarm();
        Assert.False(s.StepAgain(ModFlyButton.Use, false, 1.1f));
        Assert.False(s.Tapped[(int)ModFlyButton.Use]);
        s.Step(ModFlyButton.Use, false, false, 1.2f);
        Assert.True(s.StepAgain(ModFlyButton.Use, false, 1.3f));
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

    [Fact]
    public void ThePadStaysReadWhileAButtonIsStillDown()
    {
        var s = new FlyButtonState();
        Assert.False(s.ReadPad(false, true));    // a button doesn't switch to the pad by itself
        Assert.True(s.ReadPad(true, false));
        Assert.True(s.ReadPad(false, true));     // the mouse was bumped with A held
        s.Disarm();
        Assert.True(s.ReadPad(false, true));
        Assert.False(s.ReadPad(false, false));   // let go: the mouse has it
        Assert.False(s.ReadPad(false, true));
    }
}

public class FlyKeysTests
{
    [Theory]
    [InlineData(0f, false, null)]
    [InlineData(0f, true, null)]
    [InlineData(1f, false, ModFlyButton.TurnRight)]
    [InlineData(-1f, false, ModFlyButton.TurnLeft)]
    [InlineData(1f, true, ModFlyButton.Raise)]
    [InlineData(-1f, true, ModFlyButton.Lower)]
    public void TheWheelTurnsAndWithCtrlRaises(float wheel, bool ctrl, object button) => Assert.Equal((ModFlyButton?)button, FlyKeys.Notch(wheel, ctrl));

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]    // the action alone (Q, or a rebound key)
    [InlineData(true, true, false, false)]    // Ctrl doesn't fly down
    [InlineData(true, true, true, true)]      // Q still does with Ctrl held
    [InlineData(false, true, true, false)]    // no input for the camera
    public void CtrlDoesNotFlyDown(bool action, bool ctrl, bool q, bool down) => Assert.Equal(down, FlyKeys.Down(action, ctrl, q));

    [Theory]
    [InlineData(0x2Cu, 'Z')]
    [InlineData(0x15u, 'Y')]
    [InlineData(0x11u, 'W')]
    [InlineData(0x1Eu, '\0')]
    [InlineData(0u, '\0')]
    public void AScanCodeNamesAUsKey(uint scan, char key) => Assert.Equal(key, FlyKeys.PlaceOf(scan));
}

public class MenuButtonWaitTests
{
    [Fact]
    public void TheMenuButtonIsTheCamerasUntilItHasBeenUpAfterTheFlight()
    {
        var w = new MenuButtonWait();
        Assert.False(w.Blocks(false, false));
        Assert.False(w.Blocks(false, true));
        Assert.True(w.Blocks(true, false));
        Assert.True(w.Blocks(true, true));
        Assert.True(w.Blocks(false, true));    // the flight ended with it down
        Assert.True(w.Blocks(false, true));
        Assert.False(w.Blocks(false, false));  // seen up
        Assert.False(w.Blocks(false, true));   // the next press counts
    }

    [Theory]
    [InlineData(ModFlyButton.Delete)]
    [InlineData(ModFlyButton.Menu)]
    public void DeleteAndMenuCountOnceAndOnlyAfterBeingSeenUp(ModFlyButton b)
    {
        var s = new FlyButtonState();
        Assert.False(s.Step(b, true, false, 0f));    // down since before
        s.Step(b, false, false, 0.1f);
        Assert.True(s.Step(b, true, false, 0.2f));
        for (int i = 1; i <= 100; i++) Assert.False(s.Step(b, true, false, 0.2f + i * 0.02f));
    }
}

public class FlyPadTests
{
    [Fact]
    public void DeleteIsTheRightSticksClickAndMenuIsY()
    {
        Assert.Equal("SandboxMenu", FlyPad.Actions[(int)ModFlyButton.Delete]);
        Assert.Equal("ActionEnterExitInteract", FlyPad.Actions[(int)ModFlyButton.Menu]);
        Assert.Equal("SandboxMenu", FlyPad.Glyphs[(int)ModFlyButton.Delete]);
        Assert.Equal("ActionEnterExitInteract", FlyPad.Glyphs[(int)ModFlyButton.Menu]);
    }

    [Fact]
    public void ANintendoPadHasUseOnAAndAPlayStationPadRaisesOnTheDPad()
    {
        // Jump is a Nintendo pad's B, the same as Back; Map is a PlayStation pad's touchpad and a Nintendo pad's Minus.
        Assert.Equal("UISubmit", FlyPad.Actions[(int)ModFlyButton.Use]);
        Assert.Equal("UICancel", FlyPad.Actions[(int)ModFlyButton.Back]);
        Assert.Equal("UIVertical", FlyPad.Actions[(int)ModFlyButton.Raise]);
        Assert.Equal("UIVertical:P", FlyPad.Glyphs[(int)ModFlyButton.Raise]);
        Assert.Equal("VehicleHeight:N", FlyPad.Glyphs[(int)ModFlyButton.FlyDown]);
        Assert.Equal("VehicleHeight:P", FlyPad.Glyphs[(int)ModFlyButton.FlyUp]);
        Assert.Equal(FlyButtonState.Count, FlyPad.Actions.Length);
        Assert.Equal(FlyButtonState.Count, FlyPad.Glyphs.Length);
        Assert.DoesNotContain(FlyPad.Actions, a => a.Contains(":"));
    }

    [Theory]
    [InlineData("d74a350e-fe8b-4e9e-bbcd-efff16d34115", true)]
    [InlineData("19002688-7406-4f4a-8340-8d25335406c8", true)]
    [InlineData("CD9718BF-A87A-44BC-8716-60A0DEF28A9F", true)]
    [InlineData("5286706d-19b4-4a45-b635-207ce78d8394", true)]
    [InlineData("2694f4b9-9d84-4f55-9ee8-78fbba744b7d", true)]
    [InlineData("521b808c-0248-4526-bc10-f1d16ee76bf1", false)]   // a pad the game has no pictures of (Switch Pro)
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    public void OnlyTheGamesOwnPadTypesAreAskedForPictures(string type, bool pictured) => Assert.Equal(pictured, FlyPad.HasPictures(type));

    [Theory]
    [InlineData("PS4_Cross", "PS4_")]
    [InlineData("PS5_Cross", "PS5_")]
    [InlineData("360_A", "360_")]
    [InlineData("XboxOne_A", "XboxOne_")]
    [InlineData("SteamController_A", "XboxOne_")]
    [InlineData(null, "XboxOne_")]
    public void TheStickAndTheDPadComeFromThePadsOwnSet(string glyph, string set) => Assert.Equal(set, FlyPad.StickSet(glyph));
}

public class FlyOrbitTests
{
    private static readonly Vector3 Centre = new Vector3(10f, 2f, 10f);

    private static float Off(FlyMotion m) => (m.Position - Centre).magnitude;

    private static void LooksAtCentre(FlyMotion m) => Assert.True(Vector3.Dot(m.Forward, (Centre - m.Position).normalized) > 0.999f);

    [Theory]
    [InlineData(10f, 5f, 4f)]
    [InlineData(13f, 3f, 13f)]
    [InlineData(2f, 4f, 16f)]
    public void EnteringDoesNotMoveBetweenTheLimits(float x, float y, float z)
    {
        var m = new FlyMotion();
        var at = new Vector3(x, y, z);
        m.Start(at, 0f, 123f);
        float distance = m.OrbitStart(Centre);
        m.OrbitStep(Centre, distance, 0f, 0f, null);
        Assert.InRange((m.Position - at).magnitude, 0f, 0.001f);
        LooksAtCentre(m);
    }

    [Theory]
    [InlineData(0.5f, FlyMotion.OrbitNearest)]
    [InlineData(40f, FlyMotion.OrbitFurthest)]
    public void TheDistanceIsHeldBetweenTheLimits(float away, float kept)
    {
        var m = new FlyMotion();
        m.Start(Centre + new Vector3(0f, 0f, -away), 0f, 0f);
        Assert.Equal(kept, m.OrbitStart(Centre), 3);
    }

    [Fact]
    public void GoingRoundKeepsTheDistanceAndFollowsTheThing()
    {
        var m = new FlyMotion();
        m.Start(Centre + new Vector3(0f, 1f, -6f), 0f, 0f);
        float distance = m.OrbitStart(Centre);
        var before = m.Position;
        for (int i = 0; i < 100; i++)
        {
            m.OrbitStep(Centre, distance, 0.3f, 0.02f, null);
            Assert.Equal(distance, Off(m), 3);
            LooksAtCentre(m);
        }
        Assert.True((m.Position - before).magnitude > 1f);
        var moved = Centre + new Vector3(3f, 0f, 0f);
        m.OrbitStep(moved, distance, 0f, 0f, null);
        Assert.Equal(distance, (m.Position - moved).magnitude, 3);
    }

    [Fact]
    public void AWallBehindBringsItNearerUntilItIsGone()
    {
        var m = new FlyMotion();
        m.Start(Centre + new Vector3(0f, 0f, -8f), 0f, 0f);
        float distance = m.OrbitStart(Centre);
        FlySweep wall = (Vector3 from, Vector3 way, float length, out float hit, out Vector3 normal) =>
        {
            hit = 3f;
            normal = new Vector3(0f, 0f, 1f);
            return length >= hit;
        };
        m.OrbitStep(Centre, distance, 0f, 0f, wall);
        Assert.Equal(3f - FlyMotion.Skin, Off(m), 3);
        m.OrbitStep(Centre, distance, 0f, 0f, null);
        Assert.Equal(8f, Off(m), 3);
    }
}

public class FlyReleasedTests
{
    [Theory]
    [InlineData(0.1f)]
    [InlineData(1.5f)]
    public void ReleasedSaysHowLongItWasHeld_OnceOnly(float held)
    {
        var s = new FlyButtonState();
        int i = (int)ModFlyButton.Use;
        s.Step(ModFlyButton.Use, false, false, 0f);
        s.Step(ModFlyButton.Use, true, false, 1f);
        Assert.Equal(0f, s.Released[i]);
        s.Step(ModFlyButton.Use, true, false, 1f + held / 2f);
        Assert.Equal(0f, s.Released[i]);
        s.Step(ModFlyButton.Use, false, false, 1f + held);
        Assert.Equal(held, s.Released[i], 3);
        s.Step(ModFlyButton.Use, false, false, 2f + held);
        Assert.Equal(0f, s.Released[i]);
    }

    [Fact]
    public void APressThatNeverCountedIsNotReleased()
    {
        var s = new FlyButtonState();
        s.Step(ModFlyButton.Use, true, false, 0f);   // held since before
        s.Step(ModFlyButton.Use, false, false, 1f);
        Assert.Equal(0f, s.Released[(int)ModFlyButton.Use]);
        s.Step(ModFlyButton.Use, true, false, 2f);
        s.Disarm();
        s.Step(ModFlyButton.Use, false, false, 3f);
        Assert.Equal(0f, s.Released[(int)ModFlyButton.Use]);
    }
}

public class FlyArrowTests
{
    [Fact]
    public void APressIsOneStepThenItRepeatsAfterAWhile()
    {
        var a = new FlyArrowState();
        a.Step(0, 0, 0f);
        int steps = 0;
        float first = -1f, second = -1f;
        for (int frame = 0; frame <= 140; frame++)   // 1.4 s at 100 frames a second, starting at 1 s
        {
            float now = 1f + frame * 0.01f;
            if (a.Step(1, 0, now).x != 1) continue;
            steps++;
            if (first < 0f) first = now;
            else if (second < 0f) second = now;
        }
        Assert.Equal(1f, first, 2);
        Assert.InRange(second, 1.39f, 1.42f);
        Assert.InRange(steps, 11, 12);   // one, then ten a second from 0.4 s on
    }

    [Fact]
    public void ALongFrameGivesOneStepAndTheAxesAreOnTheirOwn()
    {
        var a = new FlyArrowState();
        a.Step(0, 0, 0f);
        var s = a.Step(-1, 1, 1f);
        Assert.Equal(-1, s.x);
        Assert.Equal(1, s.y);
        Assert.Equal(-1, a.Step(-1, 0, 5f).x);
        Assert.Equal(0, a.Step(-1, 0, 5.01f).x);
        Assert.Equal(1, a.Step(1, 0, 5.02f).x);   // the other way is a new press
    }

    [Fact]
    public void AnArrowHeldSinceBeforeDoesNotCount()
    {
        var a = new FlyArrowState();
        Assert.Equal(0, a.Step(0, 1, 0f).y);
        Assert.Equal(0, a.Step(0, 1, 2f).y);
        a.Step(0, 0, 2.1f);
        Assert.Equal(1, a.Step(0, 1, 2.2f).y);
        a.Disarm();
        Assert.Equal(0, a.Step(0, 1, 2.3f).y);
    }

    [Theory]
    [InlineData(1f, 1, 0f)]
    [InlineData(-1f, -1, 0f)]
    [InlineData(1f, -1, 1f)]     // the other way isn't the arrow's doing
    [InlineData(0.5f, 0, 0.5f)]
    public void AnArrowKeyIsTakenOutOfTheMovement(float axis, int arrow, float left) => Assert.Equal(left, FlyKeys.Without(axis, arrow));

    [Theory]
    [InlineData(true, 0f, 0f)]    // orbiting: the arrow keys are Arrow's
    [InlineData(false, 1f, -1f)]  // flying: they still move
    public void TheArrowKeysAreTheCamerasOnlyWhileOrbiting(bool orbiting, float side, float forward)
    {
        var move = FlyKeys.Movement(new Vector3(1f, 0.5f, -1f), orbiting, 1, -1);
        Assert.Equal(side, move.x);
        Assert.Equal(0.5f, move.y);
        Assert.Equal(forward, move.z);
    }
}
