// A camera opened without the 0.9.0 options moves as in 0.8.0: one scripted flight through every part of FlyMotion, with the
// numbers 0.8.0's own FlyMotion gave (28cbcfb). A changed number here is a changed camera for the mods that are out.
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ModdingToolkit;
using UnityEngine;
using Xunit;

public class FlyPinnedTests
{
    // A wall across +z at 6 m, met by the sphere's surface.
    private static bool Wall(Vector3 from, Vector3 direction, float distance, out float hit, out Vector3 normal)
    {
        normal = new Vector3(0, 0, -1);
        hit = 0f;
        if (direction.z <= 0.00001f) return false;
        hit = (6f - FlyMotion.Radius - from.z) / direction.z;
        return hit >= -0.0001f && hit <= distance;
    }

    private static string Flight()
    {
        var seen = new List<string>();
        var m = new FlyMotion();
        var hips = new Vector3(1f, 1f, 1f);
        void Note()
        {
            seen.Add(string.Join(" ", new[] { m.Position.x, m.Position.y, m.Position.z, m.Velocity.x, m.Velocity.y, m.Velocity.z, m.Yaw, m.Pitch }
                .Select(v => v.ToString("F4", CultureInfo.InvariantCulture))) + (m.AtRange ? " at range" : ""));
        }
        void Run(int frames, Vector3 move, bool boost, float lookX, float lookY, float dt, float range)
        {
            for (int i = 0; i < frames; i++) m.Step(move, boost, lookX, lookY, dt, Wall, hips, range);
            Note();
        }

        m.StartBehind(hips, 30f, Wall);
        Note();
        Run(3, new Vector3(0f, 0f, 1f), false, 0f, 0f, 1f / 60f, 80f);   // still gathering speed
        Run(40, new Vector3(1f, 0f, 1f), false, 0.3f, -0.1f, 1f / 60f, 80f);   // diagonal, turning
        Run(20, new Vector3(0f, 1f, 0f), true, 0f, 0f, 1f / 30f, 80f);   // up, fast
        Run(2, new Vector3(0f, 0f, 1f), true, -2f, 1f, 1f, 80f);   // long frames, into the wall
        Run(60, new Vector3(-0.4f, -0.2f, 0.7f), false, 0.05f, 0f, 1f / 144f, 80f);
        Run(90, new Vector3(0f, 0f, -1f), true, 0f, 0f, 1f / 60f, 9f);   // the range holds it
        Run(1, new Vector3(0f, 0f, 0f), false, 0f, -40f, 1f / 60f, 9f);   // let go, pitch at its limit
        Run(20, new Vector3(0f, 0f, 0f), false, 100f, 100f, 1f / 60f, 9f);
        var thing = new Vector3(3f, 2f, 4f);
        float distance = m.OrbitStart(thing);
        Note();
        for (int i = 0; i < 25; i++) m.OrbitStep(thing, distance, 0.4f, 0.05f, Wall);
        Note();
        return string.Join("\n", seen);
    }

    private const string In080 =
        "-0.7500 2.5000 -2.0311 0.0000 0.0000 0.0000 30.0000 15.0000\n" +
        "-0.7083 2.5000 -1.9589 1.2500 0.0000 2.1651 30.0000 15.0000\n" +
        "2.2437 2.5000 -2.7868 3.5355 0.0000 -3.5355 90.0000 35.0000\n" +
        "2.3737 11.9487 -2.9167 0.0000 15.0000 0.0000 90.0000 35.0000\n" +
        "3.1370 12.6549 -2.7102 10.0445 4.4272 3.2084 70.0000 25.0000\n" +
        "4.7458 12.5103 -1.5745 3.3124 -1.0000 2.2974 85.0000 25.0000\n" +
        "-7.6548 3.1178 -0.2688 -14.9429 0.0000 -1.3073 85.0000 25.0000 at range\n" +
        "-7.6675 3.0713 -0.2587 -12.4524 0.0000 -1.0894 85.0000 85.0000 at range\n" +
        "-7.7136 2.8937 -0.2198 0.0000 0.0000 0.0000 5.0000 -85.0000 at range\n" +
        "-7.7136 2.8937 -0.2198 0.0000 0.0000 0.0000 68.5017 4.4380\n" +
        "-0.2141 1.8843 5.7452 0.0000 0.0000 0.0000 118.5017 -1.8120";

    [Fact]
    public void AFlightWithoutTheNewOptionsIsTheSameAsIn080() => Assert.Equal(In080, Flight());
}
