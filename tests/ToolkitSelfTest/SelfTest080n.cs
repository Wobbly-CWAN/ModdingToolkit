using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    // A watch for physics values that stop being numbers, and the probe of the camerafix drive on game versions before 1.0.
    public partial class SelfTest
    {
        private sealed class NanBody
        {
            internal Rigidbody Body;
            internal Vector3 Position, Velocity, Angular;
            internal bool Kinematic, Seen, Told;
        }

        private Action _nanFixed;   // run once per FixedUpdate while the watch is on
        private string _nanStep = "";
        private readonly Dictionary<int, NanBody> _nanBodies = new Dictionary<int, NanBody>();
        private int _nanTicks, _nanVehicles, _nanFound;
        private float _nanAt;
        private string _nanFirst = "";

        private void NanStart(string step)
        {
            _nanStep = step;
            _nanBodies.Clear();
            _nanTicks = _nanFound = 0;
            _nanVehicles = -1;
            _nanAt = -1f;
            _nanFirst = "";
            _nanFixed = NanTick;
        }

        private void NanStop() => _nanFixed = null;

        private string NanSummary() => _nanFound == 0
            ? $"{_nanBodies.Count} bodies watched over {_nanTicks} steps"
            : $"{_nanFound} bodies, the first {_nanFirst}";

        private static bool NanFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        private static bool NanFinite(Vector3 v) => NanFinite(v.x) && NanFinite(v.y) && NanFinite(v.z);

        private static string NanPath(Transform t)
        {
            var parts = new List<string>();
            for (; t; t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }

        private void NanTick()
        {
            if (_nanFound > 10) return;   // the first and ten more, then quiet
            int vehicles = UnityEngine.Object.FindObjectsOfType<PlayerVehicle>().Length;
            if (_nanTicks % 30 == 0 || vehicles != _nanVehicles)
            {
                _nanVehicles = vehicles;
                foreach (var b in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
                    if (!_nanBodies.ContainsKey(b.GetInstanceID())) _nanBodies[b.GetInstanceID()] = new NanBody { Body = b };
            }
            _nanTicks++;
            foreach (var pair in _nanBodies)
            {
                var n = pair.Value;
                var b = n.Body;
                if (n.Told || !b) continue;
                Vector3 position = b.position, velocity = b.velocity, angular = b.angularVelocity;
                var q = b.rotation;
                string bad = !NanFinite(position) ? "position " + position
                    : !(NanFinite(q.x) && NanFinite(q.y) && NanFinite(q.z) && NanFinite(q.w)) ? "rotation " + q
                    : !NanFinite(velocity) ? "velocity " + velocity
                    : !NanFinite(angular) ? "angular velocity " + angular : null;
                if (bad == null)
                {
                    n.Position = position;
                    n.Velocity = velocity;
                    n.Angular = angular;
                    n.Kinematic = b.isKinematic;
                    n.Seen = true;
                    continue;
                }
                n.Told = true;
                _nanFound++;
                if (_nanFound == 1) NanTellFirst(b, n, pair.Key, bad);
                else Info($"nanwatch: next {NanPath(b.transform)} id={pair.Key} frame={Time.frameCount} fixed={Time.fixedTime:0.00} step={_nanStep} value={bad}");
                if (_nanFound > 10) return;
            }
        }

        private void NanTellFirst(Rigidbody b, NanBody n, int id, string bad)
        {
            _nanAt = Time.time;
            var joints = b.GetComponents<Joint>().Select(j => j.connectedBody ? j.connectedBody.name : "the world")
                .Concat(UnityEngine.Object.FindObjectsOfType<Joint>().Where(j => j.connectedBody == b).Select(j => j.name))
                .ToArray();
            var car = P5CarBody();
            float distance = car && n.Seen && _nanBodies.TryGetValue(car.GetInstanceID(), out var c) && c.Seen ? Vector3.Distance(n.Position, c.Position) : -1f;
            var pc = LocalPcs().FirstOrDefault();
            var ch = pc ? pc.GetPlayerCharacter() : null;
            var hip = ch ? ch.GetHipRigidbody() : null;
            _nanFirst = $"{NanPath(b.transform)} id={id} frame={Time.frameCount} fixed={Time.fixedTime:0.00} step={_nanStep} value={bad}";
            string last = n.Seen ? $"pos {n.Position.ToString("F2")}, vel {n.Velocity.ToString("F2")}, angvel {n.Angular.ToString("F2")}, kinematic {n.Kinematic}" : "none (never read as numbers)";
            Info($"nanwatch: FIRST {_nanFirst}; last good {last}; joints to {(joints.Length > 0 ? string.Join(", ", joints) : "nothing")}; "
                + $"{distance:0.0} m from the test car; player's hip finite {(hip ? NanFinite(hip.position).ToString() : "no hip")}");
        }

        // ================================================================== nanprobe

        private bool NanProbeWanted => (_only?.Value ?? "").Contains("nanprobe");

        // a: a real drive (dynamic car) with the camera fix switched off and on. b: the fix's patches off.
        // c: the camerafix section's old drive (kinematic) without them.
        private IEnumerator NanProbe()
        {
            yield return EnsureCar();
            if (!P5Seated) { Check("nanprobe: a seated car", false); yield break; }
            var focus = _p5Car.GetComponentInChildren<CameraFocusVehicle>(true);
            var rb = P5CarBody();
            if (!focus || !rb) { Check("nanprobe: the car has a camera focus and a body", false); yield break; }

            var interpolation = rb.interpolation;
            bool kinematic = rb.isKinematic, gravity = rb.useGravity;
            var start = rb.position;
            int fps = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            var fwd = rb.transform.forward;
            fwd.y = 0f;
            _p5Dir = fwd.normalized;
            var dir = _p5Dir;
            try
            {
                Application.targetFrameRate = 144;
                QualitySettings.vSyncCount = 0;
                P5Exec("fixes vehiclecamera on");
                NanStart("a");
                rb.useGravity = false;
                rb.interpolation = RigidbodyInterpolation.None;
                P5MoveAll(rb, Vector3.up * 60f);
                _p5Speed = 0f;
                _p5Turn = 0f;
                _p5Dynamic = true;
                _p5Drive = rb;
                _p5Fixed = P5DriveStep;
                yield return Wait(1f);

                // Eight pieces of 5 s. Each but the first starts with a 1 s U-turn; the fix changes in the middle, at full speed.
                var frames = new List<P5Frame>();
                bool on = true;
                int pieces = 0;
                float began = Time.time;
                for (int i = 0; i < 8 && _nanFound == 0 && rb; i++)
                {
                    if (i > 0)
                    {
                        _nanStep = $"a{i + 1} turn, fix {(on ? "on" : "off")}";
                        var next = -_p5Dir;
                        _p5Turn = Mathf.PI;
                        yield return P5Drive(focus, 10f, 1f, frames);
                        _p5Turn = 0f;
                        _p5Dir = next;
                    }
                    for (int half = 0; half < 2; half++)
                    {
                        if (half == 1) { on = !on; P5Exec("fixes vehiclecamera " + (on ? "on" : "off")); }
                        _nanStep = $"a{i + 1}.{half + 1}, fix {(on ? "on" : "off")}";
                        frames.Clear();
                        yield return P5Drive(focus, 10f, i == 0 ? 2.5f : 2f, frames);
                        Info($"nanprobe a: {Time.time - began:0.0} s, fix {KitProbe.GameFixState(P5Fix)}, {P5Show(frames, 0.2f)}, {(rb ? rb.velocity.magnitude : -1f):0.0} m/s");
                    }
                    pieces++;
                }
                P5Exec("fixes vehiclecamera on");
                _nanStep = "a, put back";
                _p5Fixed = null;
                _p5Drive = null;
                _p5Dynamic = false;
                if (rb) P5PutBack(rb, start, gravity);
                yield return Wait(2f);
                bool clean = _nanFound == 0 && rb && pieces == 8;
                Check("nanprobe: a real drive with the camera fix switched on and off: no NaN", clean, $"{pieces} of 8 pieces; {NanSummary()}");
                NanStop();
                if (!clean) { Info("nanprobe: a. failed, b and c not run"); yield break; }

                // b
                var method = AccessTools.Method(GameTypes050p("CameraFocusVehicle"), "UpdateCamera");
                var owners = Harmony.GetPatchInfo(method)?.Owners.Where(o => o.StartsWith("cwan.moddingtoolkit.game-fix")).ToList() ?? new List<string>();
                foreach (var owner in owners) Harmony.UnpatchID(owner);   // HarmonyX: UnpatchAll(owner) is an error here
                int left = Harmony.GetPatchInfo(method)?.Owners.Count(o => o.StartsWith("cwan.moddingtoolkit")) ?? 0;
                Check("nanprobe: no toolkit patch is left on UpdateCamera", owners.Count > 0 && left == 0,
                    $"removed {string.Join(", ", owners)}; toolkit owners left {left}");
                if (left > 0) yield break;

                // c: the old drive, as the camerafix section does it on 1.0 and later.
                _p5Dir = dir;
                NanStart("c");
                float t0 = Time.time;
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.None;
                rb.position = rb.transform.position = rb.position + Vector3.up * 30f;
                _p5Drive = rb;
                _p5Fixed = P5DriveStep;
                yield return Wait(1f);
                for (int i = 0; i < 30 && _nanFound == 0 && rb && focus; i++)
                {
                    _nanStep = $"c, second {i + 1}";
                    frames.Clear();
                    yield return P5Drive(focus, 10f, 1f, frames);
                }
                _p5Fixed = null;
                _p5Drive = null;
                _nanStep = "c, dynamic again";
                if (rb) rb.isKinematic = kinematic;
                yield return Wait(3f);
                Info("nanprobe kinematic, no camera patch: " + (_nanFound > 0 ? $"NaN after {_nanAt - t0:0.0} s; {NanSummary()}" : $"none in 30 s; {NanSummary()}"));
            }
            finally
            {
                _p5Fixed = null;
                _p5Drive = null;
                _p5Dynamic = false;
                NanStop();
                if (rb)
                {
                    rb.isKinematic = kinematic;
                    rb.useGravity = gravity;
                    rb.interpolation = interpolation;
                }
                Application.targetFrameRate = fps;
                QualitySettings.vSyncCount = vsync;
            }
        }
    }
}
