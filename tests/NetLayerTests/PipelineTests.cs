using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using ModdingToolkit;
using Xunit;
using Xunit.Abstractions;

namespace NetLayerTests
{
    public class PipelineTests
    {
        private readonly ITestOutputHelper output;
        public PipelineTests(ITestOutputHelper output) => this.output = output;

        // ---- the camera rule, beside the game's own ----

        private struct Frame { internal float T; internal bool Ours, Game, Jumped, Reset; internal CameraStanding.Verdict V; }

        private static readonly V3 Forward = new V3(0, 0, 1);

        // pos(t) is what the camera reads; times are the frames' Time.time.
        private static List<Frame> Run(IEnumerable<float> times, Func<float, V3> pos, float seed)
        {
            var s = new CameraStanding.State();
            var list = new List<Frame>();
            V3 prevGame = pos(0);
            int frame = 100;
            foreach (var t in times)
            {
                var p = pos(t);
                var v = CameraStanding.Step(ref s, p, Forward, 0f, t, ++frame, seed);
                var d = V3.Sub(p, prevGame);
                bool game = d.Length <= 0.1f || V3.Dot(Forward, d.Normalized) <= CameraStanding.Reverse;
                prevGame = p;
                list.Add(new Frame { T = t, Ours = v.Standing, Game = game, Jumped = v.Jumped, Reset = v.Reset, V = v });
            }
            return list;
        }

        private static IEnumerable<float> At(float fps, float seconds) =>
            Enumerable.Range(1, (int)(fps * seconds)).Select(i => i / fps);

        private static IEnumerable<float> Alternating(float seconds)
        {
            float t = 0; int i = 0;
            while (t < seconds) { t += i++ % 2 == 0 ? 0.033f : 0.003f; yield return t; }
        }

        private static Func<float, V3> Stepped(float speed, float hz) => t => new V3(0, 0, speed * (float)Math.Floor(t * hz + 1e-3f) / hz);
        private static Func<float, V3> Smooth(float speed) => t => new V3(0, 0, speed * t);

        private static List<Frame> G1() => Run(At(144, 3), Stepped(10, 60), 0);
        private static List<Frame> G5() => Run(Alternating(3), Smooth(10), 0);
        private static List<Frame> G6(float seed) => Run(At(144, 3), t => V3.Add(Stepped(10, 60)(t), new V3(0, 0, t > 1.5f ? 50 : 0)), seed);

        [Fact]
        public void G1_HighFpsWithoutInterpolation()
        {
            var late = G1().Where(f => f.T > 0.3f).ToList();
            Assert.DoesNotContain(late, f => f.Ours);
            Assert.True(late.Count(f => f.Game) > late.Count / 2);
        }

        [Fact]
        public void G2_SlowStands() => Assert.All(Run(At(144, 3), Smooth(4), 0).Where(f => f.T > 0.3f), f => Assert.True(f.Ours));

        [Fact]
        public void G3_ReversingStands() => Assert.All(Run(At(144, 3), Smooth(-10), 0).Where(f => f.T > 0.3f), f => Assert.True(f.Ours));

        [Fact]
        public void G4_LowFpsBothMove() => Assert.All(Run(At(30, 3), Smooth(10), 0).Where(f => f.T > 0.3f), f => { Assert.False(f.Ours); Assert.False(f.Game); });

        [Fact]
        public void G5_UnevenFrames() => Assert.All(G5().Where(f => f.T > 0.5f), f => Assert.False(f.Ours));

        [Theory]
        [InlineData(10f, false)]
        [InlineData(0f, true)]
        public void G6_Jump(float seed, bool standing)
        {
            var frames = G6(seed);
            var j = Assert.Single(frames.Where(f => f.Jumped));
            Assert.Equal(standing, j.Ours);
            if (!standing)
            {
                Assert.Equal(1f, j.V.Dir.Z, 3);
                Assert.Equal(CameraStanding.MinLength, j.V.Length);
            }
            Assert.All(frames.Where(f => f.T > j.T + 0.3f), f => Assert.False(f.Ours));
        }

        [Fact]
        public void G7_NoDirectionYetUsesForward()
        {
            var s = new CameraStanding.State();
            CameraStanding.Step(ref s, default, Forward, 0, 1f, 1, 20f);
            var v = CameraStanding.Step(ref s, default, Forward, 0, 1.007f, 2, 20f);
            Assert.False(v.Standing);
            Assert.Equal(1f, v.Dir.Z, 3);
        }

        [Fact]
        public void G8_NoTimeStands()
        {
            var s = new CameraStanding.State();
            CameraStanding.Step(ref s, default, Forward, 0, 1f, 1, 20f);
            Assert.True(CameraStanding.Step(ref s, new V3(0, 0, 1), Forward, 0, 1f, 2, 20f).Standing);
        }

        [Fact]
        public void G9_MovingVerdictsReadAsMovingByTheGame()
        {
            var rng = new Random(50);
            var s = new CameraStanding.State();
            var pos = default(V3);
            float t = 0, heading = 0;
            int frame = 0, moving = 0;
            for (int i = 0; i < 10000; i++)
            {
                t += 0.002f + (float)rng.NextDouble() * 0.03f;
                if (i % 20 == 0) heading = (float)(rng.NextDouble() * Math.PI * 2);
                float a = heading + (float)(rng.NextDouble() - 0.5) * 0.2f;
                float step = (float)rng.NextDouble() * 0.5f;
                pos = V3.Add(pos, new V3((float)Math.Sin(a) * step, 0, (float)Math.Cos(a) * step));
                var v = CameraStanding.Step(ref s, pos, Forward, 0, t, ++frame, 15f);
                if (v.Standing) continue;
                moving++;
                Assert.True(v.Length * v.Dir.Length > 0.1f);
                Assert.True(V3.Dot(Forward, v.Dir) > CameraStanding.ReverseMargin);
            }
            Assert.True(moving > 1000, "moving frames: " + moving);
        }

        [Theory]
        [InlineData(10f, false)]
        [InlineData(4f, true)]
        public void G10_ForceResetReseeds(float seed, bool standing)
        {
            var s = new CameraStanding.State();
            CameraStanding.Step(ref s, default, Forward, 0, 1f, 1, 20f);
            s.ForceReset = true;
            var v = CameraStanding.Step(ref s, new V3(0, 0, 0.2f), Forward, 0, 1.007f, 2, seed);
            Assert.True(v.Reset);
            Assert.Equal(seed, v.Speed);
            Assert.Equal(standing, v.Standing);
        }

        [Fact]
        public void G11_PacketGapsInformational()
        {
            var frames = Run(At(144, 5), Stepped(10, 10), 0);
            output.WriteLine("lowest smoothed speed after 1 s at 10 Hz position steps: " + frames.Where(f => f.T > 1f).Min(f => f.V.Speed));
        }

        [Fact]
        public void Golden()
        {
            var lines = new List<string> { "case,frame,standing,jumped,reset" };
            foreach (var (name, frames) in new[] { ("G1", G1()), ("G5", G5()), ("G6seed10", G6(10)), ("G6seed0", G6(0)) })
                lines.AddRange(frames.Select((f, i) => $"{name},{i},{(f.Ours ? 1 : 0)},{(f.Jumped ? 1 : 0)},{(f.Reset ? 1 : 0)}"));
            var path = Path.Combine(Path.GetDirectoryName(Here()), "data", "camera-standing-golden.csv");
            if (Environment.GetEnvironmentVariable("GOLDEN_WRITE") == "1") File.WriteAllLines(path, lines);
            Assert.Equal(File.ReadAllLines(path), lines);
        }

        private static string Here([CallerFilePath] string p = "") => p;

        // ---- the probe ----

        private static readonly V3 Pos = new V3(100, 0, 100), Wrote = new V3(100, 0, 99.89f);

        // Feeds no-store frames at 60 fps; returns the frames that disagreed and the frame of the first self-off (0: none).
        private static (List<int>, int) NoStore(int count, float age, bool boolPrefix, float frameTime = 1f / 60f)
        {
            var s = new CameraProbe.State();
            var at = new List<int>();
            int off = 0;
            for (int i = 1; i <= count; i++)
            {
                var r = CameraProbe.Judge(ref s, Wrote, Wrote, Pos, true, 1f, 1f, i * frameTime, age + (i - 1) * frameTime, boolPrefix);
                Assert.True(r.ForceReset);
                if (r.Disagreement != null) { Assert.Equal(CameraProbe.NotStored, r.Disagreement); at.Add(i); }
                if (r.SelfOff && off == 0) off = i;
            }
            return (at, off);
        }

        [Fact]
        public void PA_NoStoreSwitchesOff()
        {
            var (at, off) = NoStore(90, 1f, false);
            Assert.Equal(new[] { 30, 60, 90 }, at);
            Assert.Equal(90, off);
        }

        [Fact]
        public void PB_ASkippingPrefixIsNoDisagreement() => Assert.Empty(NoStore(90, 1f, true).Item1);

        [Fact]
        public void PC_NotBeforeHalfASecond()
        {
            var at = NoStore(90, 0.2f, false).Item1;
            Assert.True(at.Count > 0 && 0.2f + (at[0] - 1) / 60f > 0.5f, string.Join(",", at));
        }

        [Fact]
        public void PF_TheFocusGuardAlone() => Assert.Empty(NoStore(90, 5f, false, 0.1f / 90f).Item1);

        private static bool Spread(params int[] at)
        {
            var s = new CameraProbe.State();
            bool off = false;
            for (int i = 1; i <= at.Max(); i++)
            {
                bool bad = at.Contains(i);
                var r = CameraProbe.Judge(ref s, Pos, Wrote, Pos, true, 1f, bad ? 2f : 1f, i / 60f, 5f, false);
                Assert.Equal(bad, r.Disagreement != null);
                off |= r.SelfOff;
            }
            return off;
        }

        [Fact]
        public void PD_ALoneOneNowAndThenNeverSwitchesOff() => Assert.False(Spread(Enumerable.Range(1, 50).Select(i => i * 200).ToArray()));

        [Fact]
        public void PE_ThreeClose()
        {
            Assert.True(Spread(1, 60, 120));
            Assert.False(Spread(1, 60, 122));
        }

        // ---- the claim book ----

        private static ClaimBook<object>.Claim Open(ClaimBook<object> b, int key, out bool first, object player = null, string mod = "m", float x = 0) =>
            b.Open(key, "body" + key, player, mod, "r", new ClaimBook<object>.Pose { px = x }, out first);

        [Fact]
        public void Book_CountsAndOldest()
        {
            var b = new ClaimBook<object>();
            var a = Open(b, 1, out var f1, mod: "a");
            var c = Open(b, 1, out var f2, mod: "c");
            Assert.True(f1); Assert.False(f2);
            Assert.Equal(2, b.Count); Assert.Equal(1, b.BodyCount);
            Assert.Same(a, b.Oldest(1));
            Assert.True(b.Close(a, out var e1)); Assert.Null(e1);
            Assert.False(b.Close(a, out _));
            Assert.Same(c, b.Oldest(1));
            Assert.True(b.Close(c, out var e2)); Assert.NotNull(e2);
            Assert.Null(b.Oldest(1));
            Assert.Equal(0, b.Count);
        }

        [Fact]
        public void Book_EndKeepsTheLastPose()
        {
            var b = new ClaimBook<object>();
            var a = Open(b, 1, out _, x: 7);
            var e = b.End(1);
            Assert.Equal(7, e.Last.px);
            Assert.False(a.Open);
            Assert.False(b.Close(a, out _));
            Assert.Null(b.End(1));
        }

        [Fact]
        public void Book_EndAllIsOldestFirstAndOnlyTheLeftovers()
        {
            var b = new ClaimBook<object>();
            var scoped = Open(b, 1, out _);
            Open(b, 3, out _);
            Open(b, 2, out _);
            var closed = Open(b, 4, out _);
            b.Close(scoped, out _); b.Close(closed, out _);
            Assert.Equal(new[] { 3, 2 }, b.EndAll().Select(e => e.Key));
            Assert.Equal(0, b.Count); Assert.Equal(0, b.BodyCount);
        }

        [Fact]
        public void Book_PlayerStaysOnTheEntry()
        {
            var b = new ClaimBook<object>();
            var plain = Open(b, 1, out _);
            Assert.Null(plain.Entry.Player);
            var p = Open(b, 1, out _, player: "p1");
            Assert.Equal("p1", plain.Entry.Player);
            b.Close(p, out _);
            Assert.Equal("p1", plain.Entry.Player);
        }

        [Fact]
        public void Book_OpenFromInsideAHandler()
        {
            var b = new ClaimBook<object>();
            var a = Open(b, 1, out _);
            b.Close(a, out var emptied);
            var again = Open(b, 1, out var first);   // as a Released handler would
            Assert.True(first);
            Assert.NotSame(emptied, again.Entry);
        }

        // ---- the meter's math ----

        private const float Dt = 1f / 60f;
        private static readonly V3 G = new V3(0, -9.81f, 0);

        private static (V3, bool) Window(V3 v0, V3 v1, V3 moved, bool gravity = true, float drag = 0, float dt = Dt)
        {
            MotionMath.Window(v0, default, v1, moved, G, gravity, drag, dt, out var outside, out var teleported);
            return (outside, teleported);
        }

        [Fact]
        public void Math_FreeFallAndAPush()
        {
            var v0 = new V3(1, 2, 3);
            var v1 = V3.Add(v0, G.Scale(Dt));
            Assert.True(Window(v0, v1, v1.Scale(Dt)).Item1.Length < 1e-5f);
            var pushed = Window(v0, V3.Add(v1, new V3(0, 3, 0)), v1.Scale(Dt)).Item1;
            Assert.Equal(3f, pushed.Y, 4);
            Assert.True(Window(v0, v0, v0.Scale(Dt), gravity: false).Item1.Length < 1e-5f);
            var damped = V3.Add(v0, G.Scale(Dt)).Scale(1 - 0.5f * Dt);
            Assert.True(Window(v0, damped, damped.Scale(Dt), drag: 0.5f).Item1.Length < 1e-5f);
        }

        [Fact]
        public void Math_Teleport()
        {
            var v = new V3(0, 0, 10);
            Assert.True(Window(v, v, new V3(0, 0, 20), gravity: false).Item2);
            Assert.False(Window(v, v, new V3(0, 0, 0.5f), gravity: false).Item2);
            var none = Window(v, default, new V3(0, 0, 20), dt: 0);
            Assert.Equal(0f, none.Item1.Length);
            Assert.False(none.Item2);
        }
    }
}
