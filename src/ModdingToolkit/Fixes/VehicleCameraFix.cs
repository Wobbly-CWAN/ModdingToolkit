// D116: the game counts a vehicle as standing when it moved 0.1 m or less in one frame, so at high frame rates the camera
// stops following it. A prefix writes CameraFocusVehicle.previousPosition so the game's own test reads what the speed says.
// Later (the camera pipeline) this prefix is camera stage 0 unchanged; the other stages hook GameplayCamera.UpdateCamera.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    internal static class VehicleCameraFix
    {
        internal sealed class CamState
        {
            internal CameraStanding.State Rule;
            internal CameraProbe.State Probe;
            internal Rigidbody Body;
            internal Quaternion LastRot;
            internal float CreatedAt, SeenAt, MovedBefore, Speed;
            internal V3 Wrote, Pos;
            internal bool Moving, Armed;
            internal int CameraId;
        }

        private static GameField<CameraFocusVehicle, Vector3> previousPosition;
        private static GameField<CameraFocusVehicle, float> timeSinceMoved;
        private static GameField<CameraFocusVehicle, HawkTransformSync> transformSync;

        internal static readonly Dictionary<long, CamState> States = new Dictionary<long, CamState>();
        private static readonly List<long> stale = new List<long>();
        private static MethodBase target;
        private static float nextSweep, boolPrefixUntil;
        private static bool boolPrefix, firstDisagreementLogged, errorLogged;

        internal static int Frames, StandingFrames, Disagreements;
        private static long ticks, calls;
        internal static double MeanMs => calls == 0 ? 0 : ticks * 1000.0 / Stopwatch.Frequency / calls;
        internal static void ResetCost() => ticks = calls = 0;

        internal static int TestDisagreeFrames, TestShortFrames;
        internal static bool TestNoSelfOff;

        internal static void Install(PatchGroup g)
        {
            var m = g.Method(typeof(CameraFocusVehicle), "UpdateCamera", typeof(GameplayCamera));
            g.Check(m);
            previousPosition = new GameField<CameraFocusVehicle, Vector3>("previousPosition");
            timeSinceMoved = new GameField<CameraFocusVehicle, float>("timeSinceMoved");
            _ = new GameField<CameraFocusVehicle, float>("timeSinceMouseDeltaMoved");   // part of the shape the fix relies on
            transformSync = new GameField<CameraFocusVehicle, HawkTransformSync>("transformSync");
            if (!CameraFixBody.Check(m, out string why)) throw new InvalidOperationException("CameraFocusVehicle.UpdateCamera changed: " + why);
            target = m;
            g.Patch(m, prefix: new HarmonyMethod(typeof(VehicleCameraFix), nameof(Prefix)) { priority = Priority.First },
                       postfix: new HarmonyMethod(typeof(VehicleCameraFix), nameof(Postfix)) { priority = Priority.First });
        }

        private static void Prefix(object __instance, object __0)
        {
            var fix = GameFixes.Camera;
            if (fix == null || !fix.On) return;
            long start = Stopwatch.GetTimestamp();
            try { Before(__instance, __0); }
            catch (Exception e) { FailInternal(e); }
            ticks += Stopwatch.GetTimestamp() - start;
        }

        private static void Postfix(object __instance, object __0)
        {
            var fix = GameFixes.Camera;
            if (fix == null || !fix.On) return;
            long start = Stopwatch.GetTimestamp();
            try { After(__instance, __0); }
            catch (Exception e) { FailInternal(e); }
            ticks += Stopwatch.GetTimestamp() - start;
            calls++;
        }

        private static void FailInternal(Exception e)
        {
            if (!errorLogged) ModdingToolkitPlugin.LogSource?.LogError("[game fixes] vehicle camera: " + e);
            errorLogged = true;
            if (!GameFixes.Camera.SelfOff) GameFixes.Camera.SwitchOff($"internal error: {e.GetType().Name}: {e.Message}", "an error, see the log");
        }

        private static long Key(GameplayCamera camera, CameraFocusVehicle focus) =>
            ((long)camera.GetInstanceID() << 32) | (uint)focus.GetInstanceID();

        private static V3 V(Vector3 v) => new V3(v.x, v.y, v.z);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Before(object instance, object cameraArg)
        {
            var focus = ModInterop.As<CameraFocusVehicle>(instance);
            var camera = ModInterop.As<GameplayCamera>(cameraArg);
            if (focus == null || camera == null) return;
            var sync = transformSync[focus];
            if (!sync) return;
            var tr = sync.transform;
            Vector3 pos = tr.position, fwd = tr.forward;
            Quaternion rot = tr.rotation;
            float unscaled = Time.unscaledTime;
            Sweep(unscaled);
            long key = Key(camera, focus);
            if (!States.TryGetValue(key, out var s))
                States[key] = s = new CamState { Body = focus.GetComponentInParent<Rigidbody>(), LastRot = rot, CreatedAt = unscaled, CameraId = camera.GetInstanceID() };
            s.SeenAt = unscaled;
            float turned = Quaternion.Angle(rot, s.LastRot);
            s.LastRot = rot;
            float seed = s.Body != null && !s.Body.isKinematic ? s.Body.velocity.magnitude : 0f;
            var v = CameraStanding.Step(ref s.Rule, V(pos), V(fwd), turned, Time.time, Time.frameCount, seed);
            Vector3 dir = new Vector3(v.Dir.X, v.Dir.Y, v.Dir.Z);
            Vector3 write = v.Standing ? pos : pos - dir * v.Length;
            if (TestShortFrames > 0 && !v.Standing) { write = pos - dir * 0.05f; TestShortFrames--; }
            previousPosition[focus] = write;
            s.Wrote = V(write); s.Pos = V(pos); s.Moving = !v.Standing; s.MovedBefore = timeSinceMoved[focus]; s.Armed = true;
            s.Speed = v.Speed;
            Frames++;
            if (v.Standing) StandingFrames++;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void After(object instance, object cameraArg)
        {
            var focus = ModInterop.As<CameraFocusVehicle>(instance);
            var camera = ModInterop.As<GameplayCamera>(cameraArg);
            if (focus == null || camera == null) return;
            if (!States.TryGetValue(Key(camera, focus), out var s) || !s.Armed) return;
            s.Armed = false;
            CameraProbe.Result r = default;
            if (TestDisagreeFrames > 0)
            {
                TestDisagreeFrames--;
                s.Probe.Checked++;
                CameraProbe.Disagree(ref s.Probe, "test", ref r);
            }
            else
            {
                r = CameraProbe.Judge(ref s.Probe, V(previousPosition[focus]), s.Wrote, s.Pos, s.Moving, s.MovedBefore, timeSinceMoved[focus],
                                      Time.time, Time.unscaledTime - s.CreatedAt, s.Probe.NoStore >= 29 && HasBoolPrefix());
                if (r.ForceReset) s.Rule.ForceReset = true;
            }
            if (r.Disagreement == null) return;
            Disagreements++;
            if (r.SelfOff && !TestNoSelfOff)
                GameFixes.Camera.SwitchOff(r.Disagreement + "; foreign patches on the method: " + ForeignOwners(), "the game changed");
            else if (!firstDisagreementLogged)
            {
                firstDisagreementLogged = true;
                ModdingToolkitPlugin.LogSource?.LogInfo($"[game fixes] vehicle camera: one disagreement ({r.Disagreement}), still on");
            }
        }

        private static bool Foreign(Patch p) => !p.owner.StartsWith(ModdingToolkitPlugin.PluginGuid, StringComparison.OrdinalIgnoreCase);

        // A mod that skips the original (a first-person camera, say) is why the game stored nothing; not a game change.
        private static bool HasBoolPrefix()
        {
            if (Time.unscaledTime < boolPrefixUntil) return boolPrefix;
            boolPrefixUntil = Time.unscaledTime + 5f;
            var info = Harmony.GetPatchInfo(target);
            return boolPrefix = info != null && info.Prefixes.Any(p => Foreign(p)
                && (p.PatchMethod.ReturnType == typeof(bool) || p.PatchMethod.GetParameters().Any(a => a.Name == "__runOriginal")));
        }

        private static string ForeignOwners()
        {
            try
            {
                var info = Harmony.GetPatchInfo(target);
                var owners = info == null ? new string[0] : info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
                    .Where(Foreign).Select(p => p.owner).Distinct().ToArray();
                return owners.Length == 0 ? "none" : string.Join(", ", owners);
            }
            catch (Exception e) { return "unknown (" + e.Message + ")"; }
        }

        private static void Sweep(float now)
        {
            if (now < nextSweep) return;
            nextSweep = now + 1f;
            stale.Clear();
            foreach (var kv in States) if (now - kv.Value.SeenAt > 10f) stale.Add(kv.Key);
            foreach (var k in stale) States.Remove(k);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float Timer(object focus) => timeSinceMoved[ModInterop.As<CameraFocusVehicle>(focus)];

        internal static void ResetForTest()
        {
            TestNoSelfOff = false;
            TestDisagreeFrames = TestShortFrames = 0;
            Disagreements = 0;
            foreach (var s in States.Values) s.Probe = default;
            GameFixes.Camera.ClearSelfOff();
        }
    }
}
