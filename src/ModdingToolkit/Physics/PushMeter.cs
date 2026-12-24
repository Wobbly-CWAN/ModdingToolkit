// "What pushed this": what each physics step changed on a body beyond gravity and damping. Internal in 0.5.0 (debug page, log).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    internal struct MotionWindow
    {
        internal Vector3 Outside;
        internal bool Teleported;
        internal float Dt, At;
        internal bool Kinematic, FromVehiclePass;
    }

    internal static class PushMeter
    {
        private struct Sample { internal Vector3 V, P; internal int Step; }

        private sealed class Tracked
        {
            internal Rigidbody Body;
            internal PlayerVehicleMovement Movement;
            internal PlayerVehicle Vehicle;
            internal Sample Before, Pass, Late;
            internal float Dt, At, LastAsked;
            internal int CompletedStep;
            internal int PassCalls, PassCallsLast, EnabledSteps, Matched, RawSeen;
            internal MotionWindow Last;
            internal readonly Queue<MotionWindow> Ring = new Queue<MotionWindow>();
            internal Vector3 LogSum;
            internal float LogTime, LogLargest;
            internal int LogSteps, LogTeleports;
        }

        internal static ModdingToolkitPlugin Plugin;
        internal static bool LogOn { get; set; }
        private static readonly Dictionary<int, Tracked> ByBody = new Dictionary<int, Tracked>();
        private static readonly Dictionary<object, Tracked> ByMovement = new Dictionary<object, Tracked>(ReferenceComparer.Instance);
        private static bool started, passOff, notReachedLogged, notMatchedLogged;
        private static int rawCalls, linesThisSecond;
        private static readonly List<int> Keys = new List<int>();   // reused: no list per step
        private static float lineSecond;
        private static long prefixTicks, prefixCalls, tickTicks, tickSteps;

        internal static int RawCallsLastStep { get; private set; }
        internal static double PrefixMeanMs => prefixCalls == 0 ? 0 : prefixTicks * 1000.0 / Stopwatch.Frequency / prefixCalls;
        internal static double TickMeanMs => tickSteps == 0 ? 0 : tickTicks * 1000.0 / Stopwatch.Frequency / tickSteps;

        /// <summary>The last complete window of the body; Dt 0 until one whole step was seen. Asking keeps the body tracked for 1 s.</summary>
        internal static MotionWindow Since(Rigidbody body)
        {
            if (body == null) return default;
            Start();
            int key = body.GetInstanceID();
            if (!ByBody.TryGetValue(key, out var t))
            {
                ByBody[key] = t = new Tracked { Body = body };
                try { Vehicle(t); }
                catch (Exception e) { PhysicsFeature.LogOnce("meter-vehicle", "no vehicle pass for the push meter: " + e.Message); }
            }
            t.LastAsked = Time.unscaledTime;
            return t.Last;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Vehicle(Tracked t)
        {
            var movement = t.Body.GetComponent<PlayerVehicleMovement>();
            if (movement == null) return;
            // The space hopper calls base after its own write, so its pass sample would include it: it uses the coroutine's.
            var hopper = GameTypes.ByName("PlayerSpaceHopperMovement");
            if (hopper != null && t.Body.GetComponent(GameTypes.Of(hopper)) != null) return;
            t.Movement = movement;
            t.Vehicle = t.Body.GetComponentInParent<PlayerVehicle>();
            if (!passOff) ByMovement[movement] = t;
        }

        private static void Start()
        {
            if (started) return;
            started = true;   // once: a second patch group of the same name throws
            ModPatches.Group(Plugin, "push meter", g => g.Patch(g.Method(typeof(PlayerVehicleMovement), "FixedUpdate_Special"),
                prefix: new HarmonyMethod(typeof(PushMeter), nameof(VehiclePassPrefix)) { priority = Priority.First }));
            Plugin.StartCoroutine(AfterPhysics());
        }

        internal static void VehiclePassPrefix(object __instance)
        {
            if (ByMovement.Count == 0) return;   // the only cost while nothing is tracked
            rawCalls++;
            SampleInPass(__instance);
        }

        /// <summary>
        /// Takes this step's vehicle pass sample and completes the body's window at once, so a reader inside the pass sees it.
        /// Once per step per body; the plane and helicopter prefixes call it before the base prefix runs.
        /// </summary>
        internal static void SampleInPass(object movement)
        {
            if (passOff || ByMovement.Count == 0) return;   // the only cost while nothing is tracked
            try
            {
                long start = Stopwatch.GetTimestamp();
                if (ByMovement.TryGetValue(movement, out var t) && t.Pass.Step != PhysicsTick.Step)
                {
                    var body = t.Body;
                    t.Pass = new Sample { V = body.velocity, P = body.position, Step = PhysicsTick.Step };
                    t.PassCalls++;
                    // A body first tracked this step has no "before" sample: it completes at the next Before().
                    if (t.Dt > 0f && t.Before.Step == PhysicsTick.Step)
                    {
                        t.At = Time.fixedTime;
                        Complete(t);
                        t.CompletedStep = PhysicsTick.Step;
                    }
                }
                prefixTicks += Stopwatch.GetTimestamp() - start;
                prefixCalls++;
            }
            catch (Exception e)
            {
                passOff = true;
                ByMovement.Clear();
                PhysicsFeature.LogOnce("meter-pass", "the push meter's vehicle pass sampling is off: " + e);
            }
        }

        private static IEnumerator AfterPhysics()
        {
            var wait = new WaitForFixedUpdate();
            while (true)
            {
                yield return wait;
                if (ByBody.Count == 0) continue;
                long start = Stopwatch.GetTimestamp();
                try
                {
                    foreach (var t in ByBody.Values)
                        if (t.Body != null) t.Late = new Sample { V = t.Body.velocity, P = t.Body.position, Step = PhysicsTick.Step };
                }
                catch (Exception e) { PhysicsFeature.LogOnce("meter-after", "the push meter's sample failed: " + e); }
                tickTicks += Stopwatch.GetTimestamp() - start;
            }
        }

        /// <summary>Once per step, before the physics: completes the last window, then takes the new "before" sample.</summary>
        internal static void Before()
        {
            RawCallsLastStep = rawCalls;
            rawCalls = 0;
            if (LogOn)
                try { foreach (var body in PipelinePage.WatchedBodies()) Since(body); }
                catch (Exception e) { PhysicsFeature.LogOnce("meter-watch", "the push meter can't list bodies: " + e); }
            if (ByBody.Count == 0) return;
            long start = Stopwatch.GetTimestamp();
            float now = Time.unscaledTime;
            Keys.Clear();
            foreach (var key in ByBody.Keys) Keys.Add(key);
            for (int i = 0; i < Keys.Count; i++)
            {
                var t = ByBody[Keys[i]];
                if (t.Body == null || now - t.LastAsked > 1f)
                {
                    ByBody.Remove(Keys[i]);
                    if (!ReferenceEquals(t.Movement, null)) ByMovement.Remove(t.Movement);
                    continue;
                }
                t.PassCallsLast = t.PassCalls;
                t.PassCalls = 0;
                if (t.Dt > 0f && t.CompletedStep != t.Before.Step) Complete(t);   // else the pass completed it
                t.Before = new Sample { V = t.Body.velocity, P = t.Body.position, Step = PhysicsTick.Step };
                t.Dt = Time.fixedDeltaTime;
                t.At = Time.fixedTime;
            }
            tickTicks += Stopwatch.GetTimestamp() - start;
            tickSteps++;
        }

        private static V3 V(Vector3 v) => new V3(v.x, v.y, v.z);

        private static void Complete(Tracked t)
        {
            if (t.Movement != null && t.Vehicle != null) CountPass(t);
            bool pass = t.Pass.Step == t.Before.Step;
            var after = pass ? t.Pass : t.Late;
            var w = new MotionWindow { At = t.At, Kinematic = t.Body.isKinematic };
            if (!w.Kinematic && after.Step == t.Before.Step)
            {
                MotionMath.Window(V(t.Before.V), V(t.Before.P), V(after.V), V(after.P), V(Physics.gravity), t.Body.useGravity, t.Body.drag, t.Dt,
                                  out var outside, out w.Teleported);
                w.Outside = new Vector3(outside.X, outside.Y, outside.Z);
                w.Dt = t.Dt;
                w.FromVehiclePass = pass;
            }
            t.Last = w;
            t.Ring.Enqueue(w);
            while (t.Ring.Count > 64) t.Ring.Dequeue();
            if (LogOn) Accumulate(t, w);
        }

        // 50 steps of an enabled vehicle without a matched call: say which of the two it is.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CountPass(Tracked t)
        {
            if (!t.Vehicle.IsVehicleEnabled() || t.EnabledSteps >= 50) return;
            t.Matched += t.PassCallsLast;
            t.RawSeen += RawCallsLastStep;
            if (++t.EnabledSteps < 50 || t.Matched > 0) return;
            if (t.RawSeen == 0 && !notReachedLogged)
            {
                notReachedLogged = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("[pipeline] the vehicle pass isn't reached on this build; sampling after physics instead");
            }
            else if (t.RawSeen > 0 && !notMatchedLogged)
            {
                notMatchedLogged = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("[pipeline] the vehicle pass is reached but its object isn't matched; sampling after physics");
            }
        }

        private static void Accumulate(Tracked t, MotionWindow w)
        {
            if (w.Dt <= 0f) return;
            t.LogSum += w.Outside;
            t.LogTime += w.Dt;
            t.LogSteps++;
            t.LogLargest = Mathf.Max(t.LogLargest, w.Outside.magnitude);
            if (w.Teleported) t.LogTeleports++;
            if (t.LogTime < 0.999f) return;
            if ((t.LogSum.magnitude > 0.05f || t.LogTeleports > 0) && LineBudget())
                ModdingToolkitPlugin.LogSource?.LogInfo(string.Format(CultureInfo.InvariantCulture,
                    "[pipeline] meter {0}#{1}: outside ({2:0.00}, {3:0.00}, {4:0.00}) m/s in {5:0.00} s ({6} steps, largest {7:0.00}), teleported {8}, source: not a Harmony patch, unknown",
                    t.Body.name, t.Body.GetInstanceID(), t.LogSum.x, t.LogSum.y, t.LogSum.z, t.LogTime, t.LogSteps, t.LogLargest, t.LogTeleports));
            t.LogSum = default;
            t.LogTime = t.LogLargest = 0f;
            t.LogSteps = t.LogTeleports = 0;
        }

        private static bool LineBudget()
        {
            if (Time.unscaledTime - lineSecond >= 1f) { lineSecond = Time.unscaledTime; linesThisSecond = 0; }
            return linesThisSecond++ < 8;
        }

        internal static int PrefixCallsLastStep(Rigidbody body) =>
            body != null && ByBody.TryGetValue(body.GetInstanceID(), out var t) ? t.PassCallsLast : 0;

        /// <summary>The body's windows of the last second: their sum, the largest one and how many teleported.</summary>
        internal static bool LastSecond(Rigidbody body, out Vector3 sum, out float largest, out int teleported)
        {
            sum = default; largest = 0f; teleported = 0;
            if (body == null || !ByBody.TryGetValue(body.GetInstanceID(), out var t)) return false;
            foreach (var w in t.Ring)
            {
                if (w.At < Time.fixedTime - 1f) continue;
                sum += w.Outside;
                largest = Mathf.Max(largest, w.Outside.magnitude);
                if (w.Teleported) teleported++;
            }
            return true;
        }
    }
}
