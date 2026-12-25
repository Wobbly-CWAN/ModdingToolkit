using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    public class PipelineTests060
    {
        // ---- StageList ----

        private static StageEntry E(string guid, int order = 0, long seq = 0, string[] before = null, string[] after = null) =>
            new StageEntry { Hook = guid + seq, Guid = guid, Order = order, Seq = seq, Before = before, After = after };

        private static string Sorted(out string[] cycle, params StageEntry[] e) =>
            string.Join(",", StageList.Sort(e, e.Select(x => x.Guid).ToList(), out cycle).Select(x => (string)x.Hook));

        [Fact]
        public void S1_order_then_registration()
        {
            Assert.Equal("c3,a1,b2", Sorted(out var c, E("a", 1, 1), E("b", 1, 2), E("c", 0, 3)));
            Assert.Empty(c);
        }

        [Fact]
        public void S2_before_and_after_beat_order()
        {
            Assert.Equal("b2,a1", Sorted(out _, E("a", 0, 1), E("b", 5, 2, before: new[] { "A" })));
            Assert.Equal("b2,a1", Sorted(out _, E("a", 0, 1, after: new[] { "b" }), E("b", 5, 2)));
        }

        [Fact]
        public void S3_unknown_guid_ignored()
        {
            var list = StageList.Sort(new[] { E("a", 0, 1, after: new[] { "nobody" }), E("b", 1, 2) }, new[] { "a", "b" }, out var c);
            Assert.Equal("a", list[0].Guid);
            Assert.Empty(c);
        }

        [Fact]
        public void S4_same_guid_edges_ignored()
        {
            Assert.Equal("a1,a2", Sorted(out var c, E("a", 0, 1, after: new[] { "a" }), E("a", 1, 2, before: new[] { "a" })));
            Assert.Empty(c);
        }

        [Fact]
        public void S5_two_mod_cycle()
        {
            Assert.Equal("b2,a1", Sorted(out var c, E("a", 1, 1, before: new[] { "b" }), E("b", 0, 2, before: new[] { "a" })));
            Assert.Equal(new[] { "a", "b" }, c.OrderBy(x => x));
        }

        [Fact]
        public void S6_three_mod_cycle_and_a_bystander()
        {
            Assert.Equal("d4,a1,b2,c3", Sorted(out var c, E("a", 1, 1, before: new[] { "b" }), E("b", 2, 2, before: new[] { "c" }),
                                               E("c", 3, 3, before: new[] { "a" }), E("d", 0, 4)));
            Assert.Equal(new[] { "a", "b", "c" }, c.OrderBy(x => x));
        }

        [Fact]
        public void S7_stable_for_equal_keys() => Assert.Equal("c1,b2,a3", Sorted(out _, E("a", 0, 3), E("b", 0, 2), E("c", 0, 1)));

        // ---- ModifierMath ----

        private static ValueAcc Acc(params ModModifier[] m)
        {
            var a = new ValueAcc();
            a.Clear();
            for (int i = 0; i < m.Length; i++) a.Apply(m[i].Kind, m[i].Value, i, i);
            return a;
        }

        [Fact] public void M1_add_then_times() => Assert.Equal(18f, Acc(ModModifier.Times(1.5f), ModModifier.Add(2)).Result(10));

        [Fact] public void M2_set_after_both() => Assert.Equal(7f, Acc(ModModifier.Set(7), ModModifier.Times(3), ModModifier.Add(2)).Result(10));

        [Fact]
        public void M3_two_sets()
        {
            var a = Acc(ModModifier.Set(3), ModModifier.Set(4));
            Assert.Equal(4f, a.Result(10));
            Assert.True(a.SetClash);
            var same = new ValueAcc();
            same.Clear();
            same.Apply(ModModifierKind.Set, 3, 0, 1);
            same.Apply(ModModifierKind.Set, 4, 0, 1);
            Assert.False(same.SetClash);
        }

        [Fact] public void M4_both_limits_clamp() => Assert.Equal(12f, Acc(ModModifier.AtLeast(5), ModModifier.AtMost(12)).Result(20));

        [Fact]
        public void M5_crossed_limits()
        {
            var a = Acc(ModModifier.AtMost(5), ModModifier.AtLeast(8));
            Assert.Equal(8f, a.Result(6));
            Assert.True(a.LimitClash);
            var b = Acc(ModModifier.AtLeast(8), ModModifier.AtMost(5));
            Assert.Equal(5f, b.Result(6));
        }

        [Fact]
        public void M6_nan_and_infinity_ignored()
        {
            var a = Acc(ModModifier.Add(float.NaN), ModModifier.Times(float.PositiveInfinity), ModModifier.Set(float.NegativeInfinity));
            Assert.Equal(10f, a.Result(10));
            Assert.Equal(0, a.Touched);
        }

        [Fact]
        public void M7_clear_resets()
        {
            var a = Acc(ModModifier.Set(1), ModModifier.Add(3));
            a.Clear();
            Assert.Equal(10f, a.Result(10));
            Assert.Equal(0, a.Touched);
        }

        [Fact]
        public void M8_no_compounding_across_steps()
        {
            var a = new ValueAcc();
            float first = 0, second = 0;
            for (int step = 0; step < 2; step++)
            {
                a.Clear();
                a.Apply(ModModifierKind.Set, 50, 0, 0);
                a.Apply(ModModifierKind.Times, 2, 1, 1);
                if (step == 0) first = a.Result(50); else second = a.Result(50);
            }
            Assert.Equal(first, second);
        }

        // ---- ValueKeeper ----

        private sealed class Slots : IValueSlots
        {
            internal readonly float[] F = new float[6];
            public float Get(int i) => F[i];
            public void Set(int i, float v) => F[i] = v;
        }

        // One pass as the adapter runs it: the ValuesBefore modifiers, the write, the game's code, the put-back.
        private static float Pass(ValueKeeper k, bool values, out int adopted, Action inside = null)
        {
            k.StartPass();
            var a = new ValueAcc();
            a.Clear();
            float seen = float.NaN;
            if (values)
            {
                k.Load(0);
                a.Apply(ModModifierKind.Times, 2, 0, 0);
                k.Write(0, a.Result(k.Base[0]));
                seen = k.Written[0];
            }
            inside?.Invoke();
            k.PutBack(out adopted);
            return seen;
        }

        [Fact]
        public void K1_first_touch_on_a_later_pass()
        {
            var s = new Slots();
            s.F[0] = 50;
            var k = new ValueKeeper(s);
            Pass(k, false, out _);
            Assert.Equal(100f, Pass(k, true, out _));
            Assert.Equal(50f, s.F[0]);
        }

        [Fact]
        public void K2_changed_between_passes_is_the_base()
        {
            var s = new Slots();
            s.F[0] = 50;
            var k = new ValueKeeper(s);
            Pass(k, true, out _);
            s.F[0] = 70;
            Assert.Equal(140f, Pass(k, true, out _));
            Assert.Equal(70f, s.F[0]);
        }

        [Fact]
        public void K3_changed_inside_the_pass_is_kept()
        {
            var s = new Slots();
            s.F[0] = 50;
            var k = new ValueKeeper(s);
            Pass(k, true, out int adopted, () => s.F[0] = 33);
            Assert.Equal(1, adopted);
            Assert.Equal(33f, s.F[0]);
            Assert.Equal(66f, Pass(k, true, out _));
        }

        [Fact]
        public void K4_no_values_no_writes()
        {
            var s = new Slots();
            s.F[0] = 50;
            var k = new ValueKeeper(s);
            Pass(k, true, out _);
            Pass(k, false, out int adopted);
            Assert.Equal(50f, s.F[0]);
            Assert.Equal(0, k.PutBack(out _));
            Assert.Equal(0, adopted);
        }

        // ---- PushMath ----

        private const float Dt = 0.02f;

        [Fact]
        public void P1_force_modes()
        {
            var v = new V3(10, 0, 0);
            Assert.Equal(0.1f, PushMath.ToVelocityChange(v, 0, 2, Dt).X, 5);
            Assert.Equal(0.2f, PushMath.ToVelocityChange(v, 5, 2, Dt).X, 5);
            Assert.Equal(5f, PushMath.ToVelocityChange(v, 1, 2, Dt).X, 5);
            Assert.Equal(10f, PushMath.ToVelocityChange(v, 2, 2, Dt).X, 5);
        }

        [Fact]
        public void P2_keep_over_a_second()
        {
            double left = Math.Pow(PushMath.Keep(1f / 60f), 60);
            Assert.InRange(left, 0.05, 0.07);
        }

        [Fact]
        public void P3_ease_drops_small_residuals()
        {
            var r = new V3(1, 0, 0);
            for (int i = 0; i < 200; i++)
            {
                r = PushMath.Ease(r, Dt);
                Assert.True(r.X == 0 || r.Length >= PushMath.Cutoff);
            }
            Assert.Equal(0f, r.X);
        }

        [Theory]
        [InlineData(0.02f)]
        [InlineData(1f / 60f)]
        public void P4_distance_of_one_push(float dt)
        {
            var r = new V3(10, 0, 0);
            double sum = 0;
            for (float t = 0; t < 3f; t += dt)
            {
                sum += r.X * dt;
                r = PushMath.Ease(r, dt);
            }
            double expected = 10 * dt / (1 - PushMath.Keep(dt));
            Assert.InRange(sum, expected * 0.99, expected * 1.01);
        }

        [Fact]
        public void P5_forward_split()
        {
            double a = Math.PI / 6;
            var push = new V3((float)Math.Sin(a) * 10, 0, (float)Math.Cos(a) * 10);
            Assert.Equal(8.660254f, PushMath.Forward(push, new V3(0, 0, 1)), 4);
        }

        private static float Speed(float s, float throttle, bool deep = false) => PushMath.GameSpeed(s, throttle, 10, 50, -20, deep, Dt);

        [Fact]
        public void P6_game_speed_rule()
        {
            Assert.Equal(30 - 0.2f * 10 * Dt, Speed(30, 0), 5);
            Assert.Equal(0f, Speed(0, 0));
            Assert.Equal(30 + 10 * Dt, Speed(30, 1), 5);
            Assert.Equal(60 - 10 * Dt, Speed(60, 1), 5);
            Assert.Equal(-30 + 10 * Dt, Speed(-30, 0), 5);
            Assert.Equal(30 + (0 - 30) * Dt, Speed(30, 1, true), 5);
        }

        // A plane the game flies, as the postfix runs it: the forward residual, then this pass's push.
        private sealed class Flown
        {
            internal float Speed, Residual;

            internal void Step(float throttle, float push, bool stuck = false)
            {
                float speedIn = Speed;
                float speedOut = PushMath.GameSpeed(speedIn, throttle, 10, 50, -20, false, Dt);
                // Airborne and nearly still: the game cuts the speed (PM:247-250).
                if (stuck) speedOut += (0 - speedOut) * Dt * 10;
                Speed = speedOut;
                if (Residual != 0)
                {
                    Residual = PushMath.ForwardStep(Residual, speedIn, speedOut, throttle, 10, 50, -20, false, Dt, out float s, out bool write);
                    if (write) Speed = s;
                }
                if (push != 0) { Speed += push; Residual += push; }
            }
        }

        private static (float after1, float worst, float at3) Against(float start, float throttle)
        {
            Flown pushed = new Flown { Speed = start }, control = new Flown { Speed = start };
            float after1 = 0, worst = 0, at3 = 0;
            for (int i = 0; i < 200; i++)
            {
                pushed.Step(throttle, i == 0 ? 10 : 0);
                control.Step(throttle, 0);
                float extra = pushed.Speed - control.Speed;
                worst = Math.Min(worst, extra);
                if (i == 50) after1 = extra;
                if (i == 150) at3 = extra;
            }
            return (after1, worst, at3);
        }

        [Fact] public void P7a_full_throttle() => Assert.True(Against(40, 1).after1 < 0.7f);

        [Fact]
        public void P7b_top_speed_no_throttle()
        {
            var r = Against(50, 0);
            Assert.True(r.worst >= -0.5f, "worst " + r.worst);
            Assert.InRange(r.at3, -0.05f, 0.05f);
        }

        [Fact] public void P7c_top_speed_full_throttle() => Assert.True(Against(50, 1).worst >= -0.5f);

        [Fact]
        public void P7d_stuck_plane()
        {
            Flown pushed = new Flown(), control = new Flown();
            float last = float.MaxValue;
            for (int i = 0; i < 200; i++)
            {
                pushed.Step(1, i == 0 ? 5 : 0, true);
                control.Step(1, 0, true);
                Assert.True(Math.Abs(pushed.Residual) <= last);
                if (i > 0) last = Math.Abs(pushed.Residual);
                if (i >= 50)
                {
                    Assert.Equal(0f, pushed.Residual);
                    Assert.InRange(pushed.Speed - control.Speed, -0.05f, 0.05f);
                }
            }
        }

        [Fact]
        public void P7e_the_residual_only_shrinks()
        {
            var r = new Random(1);
            float N() => (float)(r.NextDouble() * 140 - 70);
            for (int i = 0; i < 10000; i++)
            {
                float fr = N();
                float left = PushMath.ForwardStep(fr, N(), N(), 1, 10, 50, -20, false, Dt, out _, out _);
                Assert.True(Math.Abs(left) <= Math.Abs(fr) * PushMath.Keep(Dt));
                Assert.True(left == 0 || Math.Sign(left) == Math.Sign(fr));
            }
        }

        [Fact]
        public void P8_refeed_per_axis()
        {
            V3 residual = default, sum = default;
            for (int i = 0; i < 30; i++)
                sum += PushMath.Refeed(ref residual, i == 0 ? new V3(0, 5, 0) : default, true, false, Dt);
            Assert.Equal(5f, sum.Y);
            Assert.Equal(0f, residual.Y);

            residual = default;
            for (int i = 0; i <= 50; i++)
                PushMath.Refeed(ref residual, i == 0 ? new V3(0, 5, 0) : default, false, true, Dt);
            Assert.InRange(residual.Y, 0.25f, 0.35f);

            residual = default;
            var add = PushMath.Refeed(ref residual, new V3(1, 2, 3), true, false, Dt);
            Assert.Equal((1f, 2f, 3f), (add.X, add.Y, add.Z));
            Assert.Equal((1f, 0f, 3f), (residual.X, residual.Y, residual.Z));
        }

        [Fact]
        public void P8b_written_axes()
        {
            PushMath.Written(new V3(0, 1, 30), new V3(0, 2, 30), out bool xz, out bool y);
            Assert.True(xz && y);
            PushMath.Written(new V3(0, 1, 30), new V3(0, 1, 31), out xz, out y);
            Assert.True(xz && !y);
            PushMath.Written(new V3(0, 1, 30), new V3(0, 1, 30), out xz, out y);
            Assert.True(!xz && !y);
            PushMath.Written(new V3(3, 1, 4), new V3(3, 2, 4), out xz, out y);
            Assert.True(xz);

            V3 residual = default, sum = default;
            for (int i = 0; i < 100; i++)
            {
                var before = new V3(0, 0, 30);
                PushMath.Written(before, new V3(0, 0, 30.1f), out xz, out y);
                sum += PushMath.Refeed(ref residual, i == 0 ? new V3(10, 0, 0) : default, xz, y, Dt);
            }
            double expected = 10 / (1 - PushMath.Keep(Dt));
            Assert.InRange(sum.X, expected * 0.99, expected * 1.01);
        }

        // ---- OwnerPick ----

        private static List<OwnerCandidate> Two() => new List<OwnerCandidate>
        {
            new OwnerCandidate { Hook = "b", Guid = "mod.b", LoadIndex = 7, Seq = 1 },
            new OwnerCandidate { Hook = "a", Guid = "mod.a", LoadIndex = 2, Seq = 2 },
        };

        [Fact] public void O1_no_candidates() => Assert.Null(OwnerPick.Role(new List<OwnerCandidate>(), "", out _));

        [Fact]
        public void O2_first_loaded()
        {
            Assert.Equal("a", OwnerPick.Role(Two(), "", out var why));
            Assert.Contains("loads first", why);
        }

        [Fact] public void O3_setting_game() => Assert.Null(OwnerPick.Role(Two(), "game", out _));

        [Fact] public void O4_setting_guid() => Assert.Equal("b", OwnerPick.Role(Two(), "mod.b", out _));

        [Fact]
        public void O5_setting_missing_guid()
        {
            Assert.Equal("a", OwnerPick.Role(Two(), "mod.c", out var why));
            Assert.Contains("isn't there", why);
        }

        [Fact]
        public void O6_step()
        {
            var role = new object();
            object Step(object r, bool u, bool h, bool l, bool f, bool w, out StepWhy why) => OwnerPick.Step(r, u, h, l, f, w, out why);
            Assert.Null(Step(null, false, false, false, false, true, out var y)); Assert.Equal(StepWhy.NoRole, y);
            Assert.Null(Step(role, true, false, false, false, true, out y)); Assert.Equal(StepWhy.Unknown, y);
            Assert.Null(Step(role, false, true, false, false, true, out y)); Assert.Equal(StepWhy.Held, y);
            Assert.Null(Step(role, false, false, true, false, true, out y)); Assert.Equal(StepWhy.Locked, y);
            Assert.Null(Step(role, false, false, false, true, true, out y)); Assert.Equal(StepWhy.Failed, y);
            Assert.Null(Step(role, false, false, false, false, false, out y)); Assert.Equal(StepWhy.NotWanted, y);
            Assert.Same(role, Step(role, false, false, false, false, true, out y)); Assert.Equal(StepWhy.Owner, y);
        }

        // ---- no allocation on the per-step path ----

        [Fact]
        public void No_allocation_per_step()
        {
            var acc = new ValueAcc[6];
            var slots = new Slots();
            var k = new ValueKeeper(slots);
            var role = new object();
            V3 residual = default;
            float speed = 30, fr = 5;
            void Run(int steps)
            {
                for (int n = 0; n < steps; n++)
                {
                    k.StartPass();
                    for (int i = 0; i < 6; i++)
                    {
                        acc[i].Clear();
                        acc[i].Apply(ModModifierKind.Add, 1, 0, 0);
                        acc[i].Apply(ModModifierKind.Times, 1.1f, 1, 1);
                        acc[i].Apply(ModModifierKind.AtMost, 100, 2, 2);
                        k.Write(i, acc[i].Result(k.Load(i)));
                    }
                    k.PutBack(out _);
                    residual = PushMath.Ease(residual, Dt);
                    speed = PushMath.GameSpeed(speed, 1, 10, 50, -20, false, Dt);
                    fr = PushMath.ForwardStep(fr, speed, speed + 0.1f, 1, 10, 50, -20, false, Dt, out _, out _);
                    PushMath.Written(residual, residual, out bool xz, out bool y);
                    PushMath.Refeed(ref residual, new V3(1, 1, 1), xz, y, Dt);
                    OwnerPick.Step(role, false, false, false, false, true, out _);
                }
            }
            Run(10);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Run(10000);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }
}
