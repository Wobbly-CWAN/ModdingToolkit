// 0.6.0: the vehicle pipeline (planes, helicopters) and ModPhysics.Since. One source for both editions.
// Words for [SelfTest] Only: since, helis, planes. They run in that order (P13b turns the plane hooks off for the session).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string P6Heli = "ae817284-a7c1-4bb2-a9c3-f11c06cfee7c";   // Helicopter
        private const string P6OutsideId = "toolkitselftest.outsideflight";

        private static bool? _p6InstalledAtStart;   // before any of these sections registered for planes

        private HawkNetworkBehaviour _p6Nb;
        private PlayerVehicle _p6Veh;
        private PlayerPlaneMovement _p6Move;
        private Rigidbody _p6Body;
        private ModVehicle _p6Vehicle;
        private Vector3 _p6Ground, _p6Home;
        private float _p6Yaw, _p6Throttle;
        private float _p6Gap;   // the pilot's largest hip-to-plane distance in the last flight
        private ModPipelineHook _p6Holder;
        private bool _p6Capture, _p6Captured;
        private float _p6HcSpeed;
        private Vector3 _p6HcVelocity;
        private readonly List<ModPipelineHook> _p6Hooks = new List<ModPipelineHook>();

        private static bool _p6Override;   // the outside prefix sets the lift speed; false: it does nothing

        private static void P6Outside(object __instance)
        {
            if (!_p6Override) return;
            var m = ModInterop.As<PlayerPlaneMovement>(__instance);
            if (m != null) m.SetLiftSpeed(33f);
        }

        // diagnostic: says when the game asked to wreck the test plane (its indestructible check then refuses)
        private static SelfTest _p6Self;   // Info is static on the plugin base, the plane isn't

        private static bool P6Wreck(PlayerVehicle __instance)
        {
            var t = _p6Self;
            if (t != null && __instance == t._p6Veh && t._p6Body)
            {
                var hip = t.P6Hip();
                string pilot = "";
                if (hip) pilot = $", pilot {P6V(hip.velocity)} {(hip.position - t._p6Body.position).magnitude:0.0} m away";
                Info($"planes: the game tried to wreck the test plane at {Time.fixedTime:0.00}, velocity {P6V(t._p6Body.velocity)}, at {P6V(t._p6Body.position)}{pilot}");
            }
            return true;
        }

        // ---- helpers

        private static float P6Dt => Time.fixedDeltaTime;
        private static int P6N(float seconds) => Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
        private static string P6V(Vector3 v) => $"({v.x:0.000}, {v.y:0.000}, {v.z:0.000})";
        private float P6Forward(Vector3 v) => _p6Move.transform.InverseTransformDirection(v).z;
        private KitPlaneState P6State => KitProbe.PlaneState(_p6Body);
        private float P6Game(ModVehicleValue v) => _p6Vehicle.GameValue(v);

        private ModPipelineHook P6Keep(ModPipelineHook hook)
        {
            _p6Hooks.Add(hook);
            return hook;
        }

        private ModPipelineHook P6On(string name, ModVehicleStage stage, ModVehicleHandler handler, int order = 0,
                                     ModVehicleKind kind = ModVehicleKind.Plane) =>
            P6Keep(ModVehiclePipeline.On(this, name, kind, stage, handler, new ModOrder { Order = order }));

        private ModPipelineHook P6Own(Func<ModVehicle, bool> wants, ModVehicleHandler step) =>
            P6Keep(ModVehiclePipeline.OwnMovement(this, "owner", ModVehicleKind.Plane, wants, step));

        private void P6DisposeAll()
        {
            foreach (var h in _p6Hooks) h.Dispose();
            _p6Hooks.Clear();
            _p6Holder = null;
        }

        // The self-test's own host controls: holds the throttle, the nose level and the start heading; and reads a pass.
        private void P6Hold()
        {
            if (_p6Holder != null) return;
            _p6Holder = P6On("holder", ModVehicleStage.HostControls, (ref ModVehicleContext s) =>
            {
                if (s.Vehicle.Body != _p6Body) return;
                s.Input.Throttle = _p6Throttle;
                s.Input.Pitch = 0f;
                s.Input.Yaw = _p6Yaw;
                if (!_p6Capture) return;
                _p6Capture = false;
                _p6Captured = true;
                _p6HcSpeed = s.Speed;
                _p6HcVelocity = s.Velocity;
            }, -100);
        }

        private static void P6Wake()
        {
            var ch = LocalPcs().First().GetPlayerCharacter();
            if (ch) ch.GetRagdollController().Wakeup(true);
        }

        private IEnumerator P6Enter(HawkNetworkBehaviour nb, Action<bool> got)
        {
            var pc = LocalPcs().First();
            var target = nb ? nb.GetComponentInChildren<PlayerVehicle>(true) : null;
            var other = P5Seat();
            if (other != null && other != target)
            {
                Info($"selftest: the player still sat in {other.name}; getting out first");
                yield return P6Exit();
            }
            P6Wake();
            yield return Wait(1f);
            var action = nb.GetComponentInChildren<ActionEnterExitInteract>(true);
            for (int tries = 0; tries < 3 && P5Seat() != target; tries++)
            {
                StGame.RequestEnter(pc.GetPlayerControllerInteractor(), action);
                yield return WaitFor(() => P5Seat() == target, 5f);
            }
            bool ok = target && P5Seat() == target;
            if (!ok)
            {
                var ch = pc ? pc.GetPlayerCharacter() : null;
                var seat = P5Seat();
                var it = pc ? pc.GetPlayerControllerInteractor() : null;
                Info($"selftest: boarding {(nb ? nb.name : "?")} failed: seat {(seat ? seat.name : "none")}, character {(ch ? "there" : "none")}, requesting {(it ? StFields.Requesting(it).ToString() : "?")}, distance {(ch && target ? (ch.GetPlayerTransform().position - target.transform.position).magnitude : -1f):0.0} m");
            }
            got(ok);
        }

        private IEnumerator P6Exit()
        {
            var pc = LocalPcs().FirstOrDefault();
            if (pc && P5Seat() != null) pc.GetPlayerControllerInteractor()?.ForceRequestExit();
            yield return Wait(1f);
        }

        // A YellowPlane with the local player in the pilot's seat.
        private IEnumerator P6Setup(string section, Action<bool> got)
        {
            got(false);
            var prefab = P5Prefab(P5Plane);
            if (prefab == null) { Skip(section, "no YellowPlane on this version"); yield break; }
            var player = LocalPcs().First().GetPlayerTransform().position;
            _p6Ground = player + new Vector3(15f, 3f, 15f);
            _p6Home = player + new Vector3(0f, 150f, 0f);
            _p6Nb = null;
            yield return P5Spawn(prefab, _p6Ground, nb => _p6Nb = nb);
            yield return Wait(2f);
            _p6Veh = _p6Nb ? _p6Nb.GetComponentInChildren<PlayerVehicle>(true) : null;
            _p6Move = _p6Nb ? _p6Nb.GetComponentInChildren<PlayerPlaneMovement>(true) : null;
            if (!_p6Veh || !_p6Move) { Check(section + ": the YellowPlane spawns", false); yield break; }
            _p6Body = _p6Move.GetRigidbody();
            bool seated = false;
            yield return P6Enter(_p6Nb, ok => seated = ok);
            Check(section + ": the player sits in the plane", seated);
            if (!seated) yield break;
            _p6Veh.SetIndestructable(_p6Veh, true);
            _p6Veh.SetVehicleEnabled(true);
            yield return Wait(1f);
            _p6Vehicle = ModVehiclePipeline.Find(_p6Body);
            _p6Yaw = _p6Move.transform.eulerAngles.y;
            _p6Ground = _p6Body.position;
            _p6Throttle = 0f;
            got(_p6Vehicle != null);
        }

        private void P6Place(Vector3 at, float speed)
        {
            var rot = Quaternion.Euler(0f, _p6Yaw, 0f);
            // The pilot's hip is a dynamic body jointed to the plane's (PlayerAttach): move the pilot with it, or the joint drags them together for the next steps.
            var pilot = P6Pilot();
            Vector3 oldPos = _p6Body.position;
            Quaternion turn = rot * Quaternion.Inverse(_p6Body.rotation);
            var poses = pilot.Select(b => (b, at + turn * (b.position - oldPos), turn * b.rotation)).ToArray();
            var v = rot * Vector3.forward * speed;
            _p6Move.transform.SetPositionAndRotation(at, rot);
            _p6Body.position = at;
            _p6Body.rotation = rot;
            _p6Body.velocity = v;
            _p6Body.angularVelocity = Vector3.zero;
            foreach (var (b, p, r) in poses)
            {
                b.position = p;
                b.rotation = r;
                b.velocity = v;
                b.angularVelocity = Vector3.zero;
            }
            KitProbe.SetPlaneSpeed(_p6Body, speed);
        }

        // The seated local player's ragdoll bodies (empty when not in the test plane).
        private Rigidbody[] P6Pilot()
        {
            if (P5Seat() != _p6Veh) return new Rigidbody[0];
            var ch = LocalPcs().First().GetPlayerCharacter();
            if (!ch) return new Rigidbody[0];
            var list = ch.GetComponentsInChildren<Rigidbody>().Where(b => b && !b.isKinematic && b != _p6Body).ToList();
            var hip = ch.GetHipRigidbody();
            if (hip && !hip.isKinematic && hip != _p6Body && !list.Contains(hip)) list.Add(hip);
            return list.ToArray();
        }

        private Rigidbody P6Hip()
        {
            var pc = LocalPcs().FirstOrDefault();
            if (!pc) return null;
            var ch = pc.GetPlayerCharacter();
            if (!ch) return null;
            return ch.GetHipRigidbody();
        }

        private IEnumerator P6Fly(float speed)
        {
            P6Wake();
            _p6Veh.SetVehicleEnabled(true);
            P6Place(_p6Home, speed);
            yield return P5Steps(1);
        }

        private IEnumerator P6Cleanup()
        {
            P6DisposeAll();
            _p6Capture = false;
            if (_p6Body) P6Place(_p6Ground, 0f);
            yield return Wait(1f);
            yield return P6Exit();
            if (_p6Veh) _p6Veh.SetIndestructable(_p6Veh, false);
            P5Remove(_p6Nb);
            _p6Nb = null;
        }

        // One flight from the same start: act(i) runs before step i; each step's speed, velocity and position are recorded.
        private IEnumerator P6Flight(float speed, int steps, Action<int> act, List<(float Speed, Vector3 Velocity, Vector3 Position)> into)
        {
            yield return P6Fly(speed);
            var wait = new WaitForFixedUpdate();
            _p6Gap = 0f;
            for (int i = 0; i < steps; i++)
            {
                act?.Invoke(i);
                yield return wait;
                if (!_p6Body) throw new InvalidOperationException("the test plane is gone: the game destroyed it");
                var hip = P6Hip();
                if (hip) _p6Gap = Mathf.Max(_p6Gap, (hip.position - _p6Body.position).magnitude);
                into.Add((_p6Vehicle.ForwardSpeed, _p6Body.velocity, _p6Body.position));
            }
        }

        // The states of the next `steps` passes, one per pass step.
        private IEnumerator P6Passes(int steps, List<KitPlaneState> into)
        {
            var wait = new WaitForFixedUpdate();
            var seen = new HashSet<int>(into.Select(s => s.PassStep));
            var first = P6State;
            if (first != null) seen.Add(first.PassStep);
            for (int i = 0; i < steps; i++)
            {
                yield return wait;
                var s = P6State;
                if (s != null && seen.Add(s.PassStep)) into.Add(s);
            }
        }

        // ================================================================== since

        private IEnumerator SinceChecks060p()
        {
            if (_p6InstalledAtStart == null) _p6InstalledAtStart = KitProbe.PlaneHooksInstalled();
            var boxes = new List<Rigidbody>();
            try
            {
                var box = P5Box("since box", true);
                boxes.Add(box);
                var first = ModPhysics.Since(box);
                yield return P5Steps(2);
                var later = ModPhysics.Since(box);
                Check("since S1: Available, Dt 0 at first, then a window as long as the step",
                    ModPhysics.Available && first.Dt == 0f && Mathf.Abs(later.Dt - P6Dt) < 1e-5f, $"available {ModPhysics.Available}, first {first.Dt}, later {later.Dt:0.0000}");

                bool ready = false;
                yield return P6Setup("since S2", ok => ready = ok);
                if (ready)
                {
                    float inPass = float.NaN, inPassNow = 0f;
                    P6On("since read", ModVehicleStage.Read, (ref ModVehicleContext s) =>
                    {
                        if (s.Vehicle.Body != _p6Body) return;
                        inPass = ModPhysics.Since(_p6Body).At;
                        inPassNow = Time.fixedTime;
                    });
                    P6Hold();
                    yield return P6Fly(30f);
                    yield return P5Steps(5);
                    float outside = float.NaN, now = 0f;
                    _p5Fixed = () => { _p5Fixed = null; outside = ModPhysics.Since(_p6Body).At; now = Time.fixedTime; };
                    yield return P5Steps(2);
                    Check("since S2: inside a plane's Read handler the window is this step's", inPass == inPassNow, $"{inPass:0.000} at {inPassNow:0.000}");
                    Check("since S2: in FixedUpdate it is the step before's", Mathf.Abs(outside - (now - P6Dt)) < 1e-4f, $"{outside:0.000} at {now:0.000}");
                    yield return P5Steps(P6N(1f));
                    var page = KitProbe.PipelinePageLines();
                    Check("since S2: the Pipelines page has the plane's last second",
                        page.Any(l => l.StartsWith("push meter: P1") && l.Contains("in the last 1 s")), string.Join(" | ", page.Where(l => l.StartsWith("push meter"))));
                }

                float at = -1f;
                ModMotion? got = null;
                var free = P5Box("since push box", true, 3f);
                boxes.Add(free);
                ModPhysics.Since(free);
                yield return P5Steps(3);
                _p5Fixed = () => { _p5Fixed = null; at = Time.fixedTime; free.AddForce(Vector3.up * 3f, ForceMode.VelocityChange); };
                var wait = new WaitForFixedUpdate();
                for (int i = 0; i < 10 && got == null; i++)
                {
                    yield return wait;
                    var w = ModPhysics.Since(free);
                    if (at >= 0f && w.At == at) got = w;
                }
                Check("since S3: a 3 m/s push shows as outside in that step's window", got != null && Mathf.Abs(got.Value.Outside.y - 3f) < 0.05f,
                    got == null ? "no window" : P6V(got.Value.Outside));
            }
            finally
            {
                _p5Fixed = null;
                P5Destroy(boxes.ToArray());
                P6DisposeAll();
            }
            if (_p6Nb) yield return P6Cleanup();
        }

        // ================================================================== planes

        private IEnumerator PlaneChecks060p()
        {
            if (_p6InstalledAtStart == null) _p6InstalledAtStart = KitProbe.PlaneHooksInstalled();
            bool ready = false;
            yield return P6Setup("planes", ok => ready = ok);
            if (!ready)
            {
                yield return P6Cleanup();
                yield break;
            }

            var owned = new List<object>();   // the new owners OwnerChanged told about
            Action<ModVehicle, BaseUnityPlugin> onOwner = (v, o) => { if (v == _p6Vehicle) owned.Add(o); };
            ModVehiclePipeline.OwnerChanged += onOwner;
            _p6Self = this;
            new Harmony(P6OutsideId).Patch(AccessTools.Method(typeof(PlayerVehicle), "DestroyGameObject"),
                prefix: new HarmonyMethod(typeof(SelfTest), nameof(P6Wreck)));
            var game = Enumerable.Range(0, 6).Select(i => P6Game((ModVehicleValue)i)).ToArray();
            string values = string.Join(", ", game.Select(v => v.ToString("0.##")));
            var wait = new WaitForFixedUpdate();
            try
            {
                // P1
                Check("planes P1: no plane hooks before any Plane registration", _p6InstalledAtStart == false, "installed at start: " + _p6InstalledAtStart);
                var probe = P6On("p1", ModVehicleStage.Read, (ref ModVehicleContext s) => { });
                Check("planes P1: after a registration they are installed and available",
                    KitProbe.PlaneHooksInstalled() && ModVehiclePipeline.Available(ModVehicleKind.Plane) && probe.Active, probe.ToString());
                probe.Dispose();
                P6Hold();
                bool host = _p6Holder.Active;
                if (!host) Skip("planes: the held controls", _p6Holder.Error + " (the camera steers the flights)");

                // P2
                {
                    object seenHc = null, seenVb = null;
                    var two = new List<ModPipelineHook>
                    {
                        P6On("read0", ModVehicleStage.Read, (ref ModVehicleContext s) => { }, 0),
                        P6On("read1", ModVehicleStage.Read, (ref ModVehicleContext s) => { }, 1),
                        P6On("hc0", ModVehicleStage.HostControls, (ref ModVehicleContext s) => { if (s.Vehicle.Body == _p6Body) seenHc = s.Owner; }, 0),
                        P6On("hc1", ModVehicleStage.HostControls, (ref ModVehicleContext s) => { }, 1),
                        P6On("vb0", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) => { if (s.Vehicle.Body == _p6Body) seenVb = s.Owner; }, 0),
                        P6On("vb1", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) => { }, 1),
                        P6Own(v => v == _p6Vehicle, (ref ModVehicleContext s) =>
                        {
                            s.SetVelocity(_p6Move.transform.forward * 30f);
                            s.Speed = 30f;
                        })
                    };
                    yield return P6Fly(30f);
                    yield return P5Steps(3);
                    KitProbe.StageOrderStart();
                    yield return P5Steps(5);
                    var log = KitProbe.StageOrderLog();
                    var want = host ? new[] { 100, 101, 900, 200, 201, 202, 300, 301, 400 } : new[] { 100, 101, 900, 300, 301, 400 };
                    int full = 0, wrong = 0;
                    for (int i = 0; i < log.Length; i++)
                    {
                        if (log[i] != 100) continue;
                        int end = i + 1;
                        while (end < log.Length && log[end] != 100) end++;
                        var oneStep = log.Skip(i).Take(end - i).ToArray();
                        if (!oneStep.Contains(900) || end == log.Length && oneStep.Length < want.Length) continue;
                        if (oneStep.SequenceEqual(want)) full++; else wrong++;
                    }
                    Check("planes P2: the stages run in order, the owner decided before HostControls", full >= 4 && wrong == 0,
                        $"{full} steps in order, {wrong} not: {string.Join(" ", log)}");
                    Check("planes P2: HostControls and ValuesBefore see who flies", (!host || ReferenceEquals(seenHc, this)) && ReferenceEquals(seenVb, this));
                    foreach (var h in two) h.Dispose();
                    yield return P5Steps(2);
                }

                // P3
                if (!host) Skip("planes P3: HostControls reach the game", _p6Holder.Error);
                else
                {
                    yield return P6Fly(30f);
                    float s0 = _p6Vehicle.ForwardSpeed;
                    int r0 = P6State.InputRestores, k0 = P6State.InputKept;
                    _p6Throttle = 1f;
                    yield return P5Steps(P6N(1f));
                    float rise = _p6Vehicle.ForwardSpeed - s0;
                    float pilot = _p6Veh.GetComponent<PlayerPlane>().GetPlayerPlaneInput().GetLatestInput().acceleration;
                    string reads = KitProbe.PlaneInputReads(_p6Body);
                    int restores = P6State.InputRestores, kept = P6State.InputKept;
                    _p6Throttle = 0f;
                    Check("planes P3: the throttle reaches the game, and the pilot's input is put back",
                        rise >= 8f && rise <= 12f && restores - r0 >= P6N(1f) - 2 && kept - k0 == 0,
                        $"speed +{rise:0.00}, put back {restores - r0}, left {kept - k0}, pilot's throttle {pilot:0.00} (info), reads {reads} (info)");
                }

                // P4
                {
                    yield return P6Fly(30f);
                    var h = P6On("p4", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) => s.Modify(ModVehicleValue.TopSpeed, ModModifier.Times(2f)));
                    KitPlaneState state = null;
                    for (int i = 0; i < 5; i++)
                    {
                        yield return wait;
                        state = P6State;
                        if (state != null && !float.IsNaN(state.Written[0])) break;
                    }
                    Check("planes P4: the first pass writes twice the game's top speed", state != null && Mathf.Abs(state.Written[0] - 2f * game[0]) < 0.01f,
                        state == null ? "no state" : $"written {state.Written[0]:0.##}, game {game[0]:0.##}");
                    Check("planes P4: after the pass the field is the game's", Mathf.Abs(P6Game(ModVehicleValue.TopSpeed) - game[0]) < 0.01f && state != null && state.PutBack,
                        $"{P6Game(ModVehicleValue.TopSpeed):0.##}");
                    _p6Move.SetForwardMaxSpeed(70f);
                    yield return P5Steps(3);
                    state = P6State;
                    Check("planes P4: a value changed between passes is the base",
                        Mathf.Abs(state.Written[0] - 140f) < 0.01f && Mathf.Abs(P6Game(ModVehicleValue.TopSpeed) - 70f) < 0.01f,
                        $"written {state.Written[0]:0.##}, field {P6Game(ModVehicleValue.TopSpeed):0.##}");
                    h.Dispose();
                    _p6Move.SetForwardMaxSpeed(game[0]);
                }

                // P5
                using (var log = new LogCapture(true))
                {
                    var set = P6On("p5 set", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) => s.Modify(ModVehicleValue.TopSpeed, ModModifier.Set(30f)));
                    var most = P6On("p5 most", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) => s.Modify(ModVehicleValue.TopSpeed, ModModifier.AtMost(25f)));
                    yield return P6Fly(20f);
                    yield return P5Steps(3);
                    var state = P6State;
                    Check("planes P5: a Set and a limit give the limit, with no clash line",
                        Mathf.Abs(state.Written[0] - 25f) < 0.01f && P5Count(log, "two Sets") == 0, $"written {state.Written[0]:0.##}, lines {P5Count(log, "two Sets")}");
                    set.Dispose();
                    most.Dispose();
                }

                // The owner used from P6 to P8c.
                float ownerSpeed = 40f;
                bool wants = true, throwOnce = false, pushInRead = false;
                var handed = new List<(float At, Vector3 Push)>();
                Vector3 stageMost = Vector3.zero, thrownMeasured = Vector3.zero;
                float thrownForward = 0f, pushedAt = -1f, ownerAt = -1f;
                ModPipelineHook owner = null;
                ModVehicleHandler step = (ref ModVehicleContext s) =>
                {
                    ownerAt = Time.fixedTime;
                    if (s.Pushes != Vector3.zero) handed.Add((Time.fixedTime, s.Pushes));
                    if (throwOnce)
                    {
                        throwOnce = false;
                        thrownMeasured = s.Velocity;
                        thrownForward = P6Forward(s.Velocity);
                        throw new InvalidOperationException("selftest: a throwing owner step");
                    }
                    s.SetVelocity(_p6Move.transform.forward * ownerSpeed);
                    s.Speed = ownerSpeed;
                };
                Func<ModVehicle, bool> want1 = v => v == _p6Vehicle && wants;

                // P6
                {
                    yield return P6Fly(30f);
                    owned.Clear();
                    owner = P6Own(want1, step);
                    yield return P5Steps(P6N(1f));
                    float speed = _p6Body.velocity.magnitude;
                    Check("planes P6: the owner flies it", Mathf.Abs(speed - 40f) <= 1f && ReferenceEquals(ModVehiclePipeline.OwnerOf(_p6Vehicle), this),
                        $"speed {speed:0.00}, owner {ModVehiclePipeline.OwnerOf(_p6Vehicle)}");
                    Check("planes P6: OwnerChanged fired once", owned.Count == 1 && ReferenceEquals(owned[0], this), owned.Count.ToString());
                    var passes = new List<KitPlaneState>();
                    long writes = KitProbe.PipelineWrites();
                    int from = P6State.PassStep;
                    yield return P6Passes(20, passes);
                    long grew = KitProbe.PipelineWrites() - writes;
                    int ran = P6State.PassStep - from;
                    Check("planes P6: each pass writes the switch-off and puts it back, and reads the owner's last speed",
                        passes.Count > 10 && passes.All(p => p.Written[4] == 0f && p.Written[5] == 0f && p.Written[2] == -1e6f && p.Written[0] == 1e6f
                                                             && p.Written[1] == -1e6f && p.PutBack && p.SpeedIn == 40f),
                        passes.Count == 0 ? "no passes" : $"{passes.Count} passes, speed in {passes[0].SpeedIn:0.###}, put back {passes[0].PutBack}");
                    var now = Enumerable.Range(0, 6).Select(i => P6Game((ModVehicleValue)i)).ToArray();
                    Check("planes P6: outside passes the fields are the game's", now.SequenceEqual(game), $"{string.Join(", ", now)} (game {values})");
                    Check("planes P6: the write counter counts", ran > 0 && grew >= 5L * ran, $"+{grew} over {ran} passes");
                }

                // P7
                {
                    ownerSpeed = 30f;
                    var zero = new List<ModPipelineHook>
                    {
                        P6On("p7 read", ModVehicleStage.Read, (ref ModVehicleContext s) =>
                        {
                            if (s.Pushes != Vector3.zero) stageMost = s.Pushes;
                            if (!pushInRead) return;
                            pushInRead = false;
                            pushedAt = Time.fixedTime;
                            ModVehiclePipeline.Push(this, _p6Body, Vector3.up * 2f, ForceMode.VelocityChange, true);
                        }),
                        P6On("p7 hc", ModVehicleStage.HostControls, (ref ModVehicleContext s) => { if (s.Pushes != Vector3.zero) stageMost = s.Pushes; }),
                        P6On("p7 vb", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) => { if (s.Pushes != Vector3.zero) stageMost = s.Pushes; })
                    };
                    yield return P6Fly(30f);
                    yield return P5Steps(3);
                    handed.Clear();
                    var passes = new List<KitPlaneState>();
                    ModVehiclePipeline.Push(this, _p6Body, Vector3.up * 10f, ForceMode.VelocityChange, true);
                    yield return P6Passes(4, passes);
                    Check("planes P7: a lasting push is handed to the owner once, and only in its stage",
                        handed.Count == 1 && (handed[0].Push - Vector3.up * 10f).magnitude < 1e-3f && stageMost == Vector3.zero,
                        $"{handed.Count} times {(handed.Count > 0 ? P6V(handed[0].Push) : "")}, other stages {P6V(stageMost)}");
                    Check("planes P7: the toolkit adds nothing to it", passes.Count > 1 && passes.All(p => (p.VelocityAfterPass - p.WrittenVelocity).magnitude < 1e-4f),
                        string.Join(" ", passes.Select(p => P6V(p.VelocityAfterPass - p.WrittenVelocity))));
                    passes.Clear();
                    ModVehiclePipeline.Push(this, _p6Body, Vector3.right * 5f, ForceMode.VelocityChange);
                    yield return P6Passes(4, passes);
                    var added = passes.Select(p => p.VelocityAfterPass - p.WrittenVelocity).ToList();
                    Check("planes P7: a one-step push goes on after the owner's velocity",
                        added.Count(a => (a - Vector3.right * 5f).magnitude < 1e-4f) == 1 && added.Count(a => a.magnitude > 1e-4f) == 1,
                        string.Join(" ", added.Select(P6V)));
                    handed.Clear();
                    pushInRead = true;
                    yield return P5Steps(4);
                    Check("planes P7: a push from a Read handler reaches that pass's owner step", handed.Count == 1 && handed[0].At == pushedAt,
                        $"pushed at {pushedAt:0.000}, handed {(handed.Count > 0 ? handed[0].At.ToString("0.000") : "never")}");
                    foreach (var h in zero) h.Dispose();
                }

                // P8a
                {
                    yield return P6Fly(30f);
                    yield return P5Steps(5);
                    owned.Clear();
                    _p6Captured = false;
                    float y = _p6Body.position.y;
                    wants = false;
                    _p6Capture = true;
                    yield return P5Steps(P6N(1f));
                    var state = P6State;
                    float lost = y - _p6Body.position.y;
                    Check("planes P8a: a declined step leaves the owner's speed", state.Why == "NotWanted" && (!host || _p6Captured && _p6HcSpeed == 30f),
                        $"why {state.Why}, speed in the first declined pass {_p6HcSpeed:0.0000}");
                    Check("planes P8a: the fields are the game's and the change is told once",
                        Enumerable.Range(0, 6).All(i => P6Game((ModVehicleValue)i) == game[i]) && owned.Count == 1 && owned[0] == null,
                        $"{owned.Count} changes");
                    Check("planes P8a: the plane flies on", lost < 15f, $"lost {lost:0.0} m in 1 s");
                    wants = true;
                }

                // P8b
                using (var log = new LogCapture(true))
                {
                    yield return P6Fly(30f);
                    yield return P5Steps(5);
                    throwOnce = true;
                    var passes = new List<KitPlaneState>();
                    KitPlaneState cut = null;
                    float forward = 0f;
                    for (int i = 0; i < 6 && cut == null; i++)
                    {
                        yield return wait;
                        if (throwOnce) continue;
                        cut = P6State;
                        forward = _p6Vehicle.ForwardSpeed;
                    }
                    yield return P5Steps(3);
                    var state = P6State;
                    Check("planes P8b: a throwing owner step hands back from the measured motion",
                        cut != null && (cut.VelocityAfterPass - thrownMeasured).magnitude < 0.05f && Mathf.Abs(forward - thrownForward) < 0.05f,
                        cut == null ? "no pass" : $"velocity {P6V(cut.VelocityAfterPass)} of {P6V(thrownMeasured)}, speed {forward:0.000} of {thrownForward:0.000}");
                    Check("planes P8b: one log line, the hook stays active, failed for this plane",
                        P5Count(log, "'owner' failed on") == 1 && owner.Active && state.Failed.Contains("owner"), $"{P5Count(log, "'owner' failed on")} lines, {string.Join(",", state.Failed)}");
                    wants = false;
                    P6Place(_p6Ground, 0f);
                    yield return Wait(1f);
                    yield return P6Exit();
                    bool back = false;
                    yield return P6Enter(_p6Nb, ok => back = ok);
                    wants = true;
                    yield return P6Fly(30f);
                    yield return P5Steps(5);
                    Check("planes P8b: after re-boarding the owner flies it again", back && ReferenceEquals(ModVehiclePipeline.OwnerOf(_p6Vehicle), this));
                }

                // P8c
                {
                    bool dispose = false;
                    float disposedAt = -1f;
                    var h = P6On("p8c", ModVehicleStage.Read, (ref ModVehicleContext s) =>
                    {
                        if (!dispose) return;
                        dispose = false;
                        disposedAt = Time.fixedTime;
                        owner.Dispose();
                    });
                    yield return P6Fly(30f);
                    yield return P5Steps(5);
                    owned.Clear();
                    _p6Captured = false;
                    dispose = true;
                    _p6Capture = true;
                    yield return P5Steps(5);
                    Check("planes P8c: an owner disposed inside a pass isn't called, and the plane is cut off",
                        disposedAt >= 0f && ownerAt < disposedAt && P6State.Why == "NoRole" && owned.Count == 1 && owned[0] == null
                        && (!host || _p6Captured && Mathf.Abs(_p6HcSpeed - P6Forward(_p6HcVelocity)) <= 0.05f),
                        $"why {P6State.Why}, {owned.Count} changes, speed {_p6HcSpeed:0.000} of {P6Forward(_p6HcVelocity):0.000}");
                    h.Dispose();
                    owner = P6Own(want1, step);
                }

                // P12
                {
                    yield return P6Fly(30f);
                    yield return P5Steps(5);
                    _p6Captured = false;
                    var claim = ModPhysics.Claim(this, _p6Body, "selftest held");
                    _p6Capture = true;
                    float at = Time.fixedTime;
                    yield return P5Steps(5);
                    bool heldCut = !host || _p6Captured && Mathf.Abs(_p6HcSpeed - P6Forward(_p6HcVelocity)) <= 0.05f;
                    Check("planes P12: claimed, the owner isn't called and nobody owns it",
                        ownerAt <= at && ModVehiclePipeline.OwnerOf(_p6Vehicle) == null && _p6Vehicle.IsHeld, $"owner last at {ownerAt:0.000}, claimed at {at:0.000}");
                    Check("planes P12: the first claimed pass is a cut-off", P6State.Why == "Held" && heldCut,
                        $"why {P6State.Why}, speed {_p6HcSpeed:0.000} of {P6Forward(_p6HcVelocity):0.000}");
                    float before = _p6Vehicle.ForwardSpeed;
                    ModVehiclePipeline.Push(this, _p6Body, _p6Move.transform.forward * 10f, ForceMode.VelocityChange, true);
                    float after = before;
                    for (int i = 0; i < 3 && after - before < 5f; i++)
                    {
                        yield return wait;
                        after = _p6Vehicle.ForwardSpeed;
                    }
                    Check("planes P12: a push while claimed follows the game's rule", Mathf.Abs(after - before - 10f) <= 0.5f,
                        $"speed {before:0.00} -> {after:0.00}");
                    claim.Dispose();
                    yield return P5Steps(3);
                    Check("planes P12: after the claim the owner flies it again", ReferenceEquals(ModVehiclePipeline.OwnerOf(_p6Vehicle), this));

                    yield return P6Fly(30f);
                    _p6Veh.SetVehicleEnabled(false);
                    yield return P5Steps(2);
                    var off = ModVehiclePipeline.OwnerOf(_p6Vehicle);
                    float vy = _p6Body.velocity.y, t0 = Time.fixedTime;
                    var bodies = P6Pilot().Append(_p6Body).ToArray();
                    float p0 = bodies.Sum(b => b.mass * b.velocity.y);
                    ModVehiclePipeline.Push(this, _p6Body, Vector3.up * 5f, ForceMode.VelocityChange, true);
                    yield return P5Steps(1);
                    float up = _p6Body.velocity.y - vy - Physics.gravity.y * (Time.fixedTime - t0);
                    float dt1 = Time.fixedTime - t0, p1 = bodies.Sum(b => b.mass * b.velocity.y), mg = bodies.Where(b => b.useGravity).Sum(b => b.mass);
                    float share = (p1 - p0 - Physics.gravity.y * dt1 * mg) / (5f * _p6Body.mass);
                    var state = P6State;
                    Check("planes P12: with controls off nobody owns it, and a push is a plain velocity change (the pilot takes a share)",
                        off == null && up > 4.5f && up < 5.15f && Mathf.Abs(share - 1f) <= 0.03f && state.Residual == Vector3.zero && !state.InActive,
                        $"owner {off}, up {up:0.00}, residual {P6V(state.Residual)}, active {state.InActive}, net of gravity {Physics.gravity.y:0.00} over {Time.fixedTime - t0:0.000} s, momentum share {share:0.000} over {bodies.Length - 1} pilot bodies ({bodies.Sum(b => b.mass) - _p6Body.mass:0.#} kg)");
                    _p6Veh.SetVehicleEnabled(true);
                    yield return P5Steps(5);
                    Check("planes P12: controls on again, the owner flies it", ReferenceEquals(ModVehiclePipeline.OwnerOf(_p6Vehicle), this));
                }

                // P12c
                using (var log = new LogCapture(true))
                {
                    owner.Dispose();
                    yield return P6Fly(30f);
                    yield return P5Steps(3);
                    _p6Veh.SetVehicleEnabled(false);
                    yield return P5Steps(3);
                    float forward = 0f;
                    _p5Fixed = () =>
                    {
                        _p5Fixed = null;
                        forward = P6Forward(_p6Body.velocity);
                        _p6Veh.SetVehicleEnabled(true);
                        ModVehiclePipeline.Push(this, _p6Body, _p6Move.transform.forward * 10f, ForceMode.VelocityChange, true);
                    };
                    float more = 0f;
                    for (int i = 0; i < 4; i++)
                    {
                        yield return wait;
                        if (_p5Fixed == null) more = Mathf.Max(more, _p6Vehicle.ForwardSpeed - forward);
                    }
                    Check("planes P12c: a push right after the controls come back is taken over", Mathf.Abs(more - 10f) <= 1f && P5Count(log, "pass wasn't seen") == 0,
                        $"speed +{more:0.00}, lines {P5Count(log, "pass wasn't seen")}");
                }

                // P13
                using (var log = new LogCapture(true))
                {
                    int counted = 0;
                    var thrower = P6On("p13 thrower", ModVehicleStage.Read, (ref ModVehicleContext s) => throw new InvalidOperationException("selftest: a throwing Read handler"), 0);
                    var counter = P6On("p13 counter", ModVehicleStage.Read, (ref ModVehicleContext s) => { if (s.Vehicle.Body == _p6Body) counted++; }, 1);
                    yield return P6Fly(30f);
                    yield return P5Steps(2);
                    int from = P6State.PassStep;
                    counted = 0;
                    yield return P5Steps(20);
                    int ran = P6State.PassStep - from;
                    Check("planes P13: a throwing handler doesn't stop the others, logs once and is skipped for the plane",
                        ran > 10 && counted >= ran - 1 && P5Count(log, "'p13 thrower' failed on") == 1 && P6State.Failed.Contains("p13 thrower"),
                        $"{counted} of {ran}, {P5Count(log, "'p13 thrower' failed on")} lines");
                    thrower.Dispose();
                    counter.Dispose();
                    var half = P6On("p13 half", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) =>
                    {
                        s.Modify(ModVehicleValue.TopSpeed, ModModifier.Set(5f));
                        throw new InvalidOperationException("selftest: a throwing ValuesBefore handler");
                    });
                    yield return P5Steps(1);
                    var state = P6State;
                    yield return P5Steps(2);
                    var later = P6State;
                    Check("planes P13: a throwing handler's modifiers are dropped",
                        (float.IsNaN(state.Written[0]) || state.Written[0] == game[0]) && float.IsNaN(later.Written[0]) && P6Game(ModVehicleValue.TopSpeed) == game[0],
                        $"written {state.Written[0]:0.##} then {later.Written[0]:0.##}, field {P6Game(ModVehicleValue.TopSpeed):0.##}");
                    half.Dispose();
                }

                // P9
                {
                    int at = P6N(0.5f), steps = P6N(2.1f);
                    var control = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                    var pushed = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                    yield return P6Flight(30f, steps, null, control);
                    yield return P6Flight(30f, steps, i =>
                    {
                        if (i == at) ModVehiclePipeline.Push(this, _p6Body, _p6Move.transform.forward * 10f, ForceMode.VelocityChange, true);
                    }, pushed);
                    var diff = pushed.Select((p, i) => p.Speed - control[i].Speed).ToArray();
                    float right = diff.Skip(at).Take(3).Max(), later = diff[at + P6N(1.5f)], low = diff.Min();
                    Check("planes P9: a lasting push under the game's flight eases away and never ends below",
                        Mathf.Abs(right - 10f) <= 0.5f && later < 1f && low >= -0.5f, $"right after +{right:0.00}, 1.5 s later +{later:0.00}, lowest {low:0.00}");
                    var side = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                    yield return P6Flight(30f, at + P6N(0.5f) + 1, i =>
                    {
                        if (i == at) ModVehiclePipeline.Push(this, _p6Body, _p6Move.transform.right * 10f, ForceMode.VelocityChange, true);
                    }, side);
                    float sideways = _p6Move.transform.InverseTransformDirection(side[side.Count - 1].Velocity).x;
                    Check("planes P9: a sideways push lasts one step", Mathf.Abs(sideways) < 0.5f, $"{sideways:0.00} m/s after 0.5 s");
                }

                // P9b
                {
                    int at = P6N(0.5f), steps = at + P6N(4f) + 1;
                    var control = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                    var pushed = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                    yield return P6Flight(50f, steps, null, control);
                    yield return P6Flight(50f, steps, i =>
                    {
                        if (i == at) ModVehiclePipeline.Push(this, _p6Body, _p6Move.transform.forward * 10f, ForceMode.VelocityChange, true);
                    }, pushed);
                    var diff = pushed.Select((p, i) => p.Speed - control[i].Speed).ToArray();
                    float low = diff.Min(), then = diff[at + P6N(3f)];
                    Check("planes P9b: at top speed the pushed plane doesn't end slower", low >= -0.5f && Mathf.Abs(then) <= 0.3f,
                        $"lowest {low:0.00}, 3 s after {then:0.00}");
                }

                // P9c
                {
                    P6DisposeAll();
                    P5Exec("pipeline hooks off");
                    if (!KitProbe.SetPlaneInput(_p6Body, 0f, 0f, _p6Yaw, out var noInput))
                        Skip("planes P9c: a push with no registrations keeps the passes on until it is gone", noInput);
                    else
                    {
                        int at = P6N(0.5f), steps = at + P6N(1.5f) + 1;
                        var control = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                        var pushed = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                        bool active = false;
                        // the pilot's input, written the same every step in both flights
                        _p5Fixed = () => KitProbe.SetPlaneInput(_p6Body, 0f, 0f, _p6Yaw, out _);
                        yield return P6Flight(30f, steps, null, control);
                        yield return P6Flight(30f, steps, i =>
                        {
                            if (i != at) return;
                            ModVehiclePipeline.Push(this, _p6Body, _p6Move.transform.forward * 10f, ForceMode.VelocityChange, true);
                            active = P6State.InActive;
                        }, pushed);
                        _p5Fixed = null;
                        var diff = pushed.Select((p, i) => p.Speed - control[i].Speed).ToArray();
                        float right = diff.Skip(at).Take(3).Max(), later = diff[at + P6N(1.5f)];
                        yield return P5Steps(P6N(2.5f));
                        var state = P6State;
                        KitProbe.PipelineTiming(true);
                        yield return P5Steps(10);
                        long idle = KitProbe.PlanePassIdleCount();
                        KitProbe.PipelineTiming(false);
                        Check("planes P9c: a push with no registrations keeps the passes on until it is gone",
                            active && Mathf.Abs(right - 10f) <= 0.5f && later < 1f && !state.InActive && idle > 0,
                            $"active {active}, +{right:0.00}, later +{later:0.00}, then active {state.InActive}, idle passes {idle}");
                    }
                }

                // P14
                {
                    P5Exec("pipeline hooks on");
                    yield return P6Fly(30f);
                    yield return P5Steps(10);
                    var means = new double[3];
                    long writes = KitProbe.PipelineWrites();
                    for (int i = 0; i < means.Length; i++)
                    {
                        yield return P6Fly(30f);
                        KitProbe.PipelineTiming(true);
                        yield return P5Steps(100);
                        means[i] = KitProbe.PlanePassMeanMs();
                    }
                    long wrote = KitProbe.PipelineWrites() - writes;
                    double ms = means.Min();
                    Check("planes P14: an empty pass costs little" + (StGame.GamePass ? " (sanity)" : ""), ms > 0 && ms <= (StGame.GamePass ? 0.1 : 0.03),
                        string.Join(", ", means.Select(m => m.ToString("0.00000"))) + " ms a pass");
                    Check("planes P14: the full pass path writes nothing on its own", wrote == 0, $"+{wrote}");
                    P5Exec("pipeline hooks off");
                    yield return P6Fly(30f);
                    for (int i = 0; i < means.Length; i++)
                    {
                        yield return P6Fly(30f);
                        KitProbe.PipelineTiming(true);
                        yield return P5Steps(100);
                        means[i] = KitProbe.PlanePassIdleMeanMs();
                    }
                    ms = means.Min();
                    long counted = KitProbe.PlanePassIdleCount();
                    KitProbe.PipelineTiming(false);
                    if (StGame.GamePass) Info($"planes P14: idle pass {ms:0.000000} ms");
                    else Check("planes P14: an idle pass costs next to nothing", counted > 0 && ms <= 0.003, $"{ms:0.000000} ms, {counted} passes");
                }

                // P10 and P11
                using (var log = new LogCapture(true))
                {
                    P6Hold();
                    P6On("p10", ModVehicleStage.ValuesBefore, (ref ModVehicleContext s) => s.Modify(ModVehicleValue.LiftSpeed, ModModifier.Add(0f)));
                    _p6Override = true;
                    new Harmony(P6OutsideId).Patch(AccessTools.Method(typeof(PlayerPlaneMovement), "FixedUpdate_Special"),
                        prefix: new HarmonyMethod(typeof(SelfTest), nameof(P6Outside)) { priority = 400 });
                    yield return P6Fly(30f);
                    yield return P5Steps(10);
                    var state = P6State;
                    Check("planes P10: an outside writer's value inside the pass is kept, with one line, and is the next base",
                        P6Game(ModVehicleValue.LiftSpeed) == 33f && P5Count(log, "lift speed changed inside the pass") == 1 && state.Written[2] == 33f,
                        $"field {P6Game(ModVehicleValue.LiftSpeed):0.##}, lines {P5Count(log, "lift speed changed inside the pass")}, written {state.Written[2]:0.##}");

                    // P11
                    float ownerCalled = -1f;
                    var mine = P6Own(v => v == _p6Vehicle, (ref ModVehicleContext s) => ownerCalled = Time.fixedTime);
                    KitProbe.RescanOutside();
                    bool unknown = ModVehiclePipeline.IsOwnerUnknown(_p6Vehicle, out var by);
                    float from = Time.fixedTime;
                    yield return P6Fly(30f);
                    yield return P5Steps(P6N(1f));
                    Check("planes P11: an outside patch makes the owner unknown, and pipeline owners wait",
                        unknown && by != null && by.Contains(P6OutsideId) && mine.LostTo == P6OutsideId && ownerCalled < from,
                        $"unknown {unknown} '{by}', lost to '{mine.LostTo}', called at {ownerCalled:0.000}");

                    float expected = 10f * P6Dt / (1f - Mathf.Exp(-P6Dt / 0.35f));
                    var control = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                    var pushed = new List<(float Speed, Vector3 Velocity, Vector3 Position)>();
                    int two = P6N(2f), steps = P6N(2.5f) + 2;
                    yield return P6Flight(30f, steps, null, control);
                    yield return P6Flight(30f, steps, i =>
                    {
                        if (i == 0) ModVehiclePipeline.Push(this, _p6Body, _p6Move.transform.right * 10f, ForceMode.VelocityChange, true);
                    }, pushed);
                    float moved = Vector3.Dot(pushed[two].Position - control[two].Position, Quaternion.Euler(0f, _p6Yaw, 0f) * Vector3.right);
                    Check("planes P11: a lasting push is re-fed after the outside mod and eases away",
                        Mathf.Abs(moved - expected) <= 0.3f * expected && P6State.Residual == Vector3.zero,
                        $"{moved:0.00} m sideways (expected {expected:0.00}), residual {P6V(P6State.Residual)}, pilot within {_p6Gap:0.0} m (info)");

                    // P11b
                    P6Place(_p6Ground, 0f);
                    yield return Wait(2f);
                    ModVehiclePipeline.Push(this, _p6Body, Vector3.up * 5f, ForceMode.VelocityChange, true);
                    float most = 0f;
                    for (int i = 0; i < two; i++)
                    {
                        yield return wait;
                        most = Mathf.Max(most, _p6Body.velocity.y);
                    }
                    Check("planes P11b: on an axis the outside mod keeps, the push is added once (4 to 5.5 m/s)", most >= 4f && most <= 5.5f, $"highest {most:0.00} m/s up");

                    // P11c
                    _p6Override = false;
                    _p6Move.SetLiftSpeed(game[2]);
                    yield return P6Fly(30f);
                    yield return P5Steps(2);
                    Check("planes P11c: the lift speed is the game's again", P6Game(ModVehicleValue.LiftSpeed) == game[2], $"{P6Game(ModVehicleValue.LiftSpeed):0.##}");
                    expected = 5f * P6Dt / (1f - Mathf.Exp(-P6Dt / 0.35f));
                    control.Clear();
                    pushed.Clear();
                    yield return P6Flight(30f, two + 1, null, control);
                    float fed = 0f, first = 0f;
                    int seen = P6State?.PassStep ?? -1;
                    yield return P6Flight(30f, two + 1, i =>
                    {
                        if (i == 0) ModVehiclePipeline.Push(this, _p6Body, Vector3.up * 5f, ForceMode.VelocityChange, true);
                        // each pass once, by its step: its residual is what that pass added
                        var st = P6State;
                        if (st != null && st.PassStep != seen)
                        {
                            seen = st.PassStep;
                            float r = st.Residual.y;
                            if (first == 0f && r != 0f) first = r;
                            fed += r * P6Dt;
                        }
                    }, pushed);
                    float rose = pushed[two].Position.y - control[two].Position.y;
                    Check("planes P11c: on an axis the outside mod writes, the push is re-fed",
                        Mathf.Abs(fed - expected) <= 0.05f * expected && Mathf.Abs(first - 5f) <= 0.05f && rose >= 0.7f * expected && rose <= 1.3f * expected,
                        $"{rose:0.00} m up (expected {expected:0.00}), the toolkit fed {fed:0.00} m, first {first:0.00} m/s, pilot within {_p6Gap:0.0} m");
                }

                // P13b
                using (var log = new LogCapture(true))
                {
                    var hooks = _p6Hooks.Where(h => h.Error != "disposed").ToList();
                    yield return P6Fly(30f);
                    yield return P5Steps(3);
                    KitProbe.ThrowInPlanePrefixOnce();
                    yield return P5Steps(3);
                    Check("planes P13b: the toolkit's own failure turns the plane hooks off, with one line",
                        !ModVehiclePipeline.Available(ModVehicleKind.Plane) && P5Count(log, "the game flies every plane") == 1
                        && hooks.Count > 0 && hooks.All(h => !h.Active && h.Error != null && h.Error.Contains("plane hooks failed")),
                        $"available {ModVehiclePipeline.Available(ModVehicleKind.Plane)}, lines {P5Count(log, "the game flies every plane")}, {string.Join("; ", hooks)}");
                    yield return P6Fly(30f);
                    float before = _p6Vehicle.ForwardSpeed;
                    string reason = null;
                    bool set = true;
                    for (int i = 0; i < P6N(1f) && set; i++)
                    {
                        _p5Fixed = () => set = KitProbe.SetPlaneInput(_p6Body, 1f, 0f, _p6Yaw, out reason);
                        yield return wait;
                    }
                    _p5Fixed = null;
                    float rise = _p6Vehicle.ForwardSpeed - before;
                    if (!set) Skip("planes P13b: the game still flies the plane", reason);
                    else Check("planes P13b: the game still flies the plane", rise >= 8f && rise <= 12f, $"speed +{rise:0.00}");
                }
            }
            finally
            {
                _p5Fixed = null;
                _p6Override = false;
                _p6Throttle = 0f;
                ModVehiclePipeline.OwnerChanged -= onOwner;
                KitProbe.PipelineTiming(false);
                P5Exec("pipeline hooks off");
                P6DisposeAll();
            }
            yield return P6Cleanup();
            new Harmony(P6OutsideId).UnpatchSelf();
        }

        // ================================================================== helicopters

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void P6HeliInput(PlayerHelicopterInput input, float yaw, float height)
        {
            var i = new HelicopterInput { yRotationAngle = yaw, heightInput = height };
            input.SetLatestInput(i);
        }

        private IEnumerator HeliChecks060p()
        {
            if (_p6InstalledAtStart == null) _p6InstalledAtStart = KitProbe.PlaneHooksInstalled();
            var prefab = P5Prefab(P6Heli);
            if (prefab == null) { Skip("helis", "no helicopter prefab on this version"); yield break; }
            HawkNetworkBehaviour nb = null;
            yield return P5Spawn(prefab, LocalPcs().First().GetPlayerTransform().position + new Vector3(-15f, 3f, 15f), x => nb = x);
            yield return Wait(2f);
            var move = nb ? nb.GetComponentInChildren<PlayerHelicopterMovement>(true) : null;
            if (!move) { Check("helis: the helicopter spawns", false); P5Remove(nb); yield break; }
            try { yield return HeliFlights060p(nb, move); }
            finally { _p5Fixed = null; KitProbe.PipelineTiming(false); P6DisposeAll(); }
            yield return P6Exit();
            P5Remove(nb);
        }

        private IEnumerator HeliFlights060p(HawkNetworkBehaviour nb, PlayerHelicopterMovement move)
        {
            var body = move.GetRigidbody();
            bool seated = false;
            yield return P6Enter(nb, ok => seated = ok);
            Check("helis: the player sits in the helicopter", seated);
            if (!seated) yield break;
            int ran = 0;
            var read = P6On("heli read", ModVehicleStage.Read, (ref ModVehicleContext s) => { if (s.Vehicle.Body == body) ran++; }, 0, ModVehicleKind.Helicopter);
            Check("helis H1: the helicopter hooks are installed", KitProbe.HeliHooksInstalled() && read.Active, read.ToString());
            KitProbe.HeliEngineOn(body);
            var heli = body.GetComponent<PlayerHelicopter>();
            var heliVeh = nb.GetComponentInChildren<PlayerVehicle>(true);
            float t0 = Time.time, peak = 0f, leftAt = -1f, offAt = -1f;
            while (Time.time - t0 < 10f && move && move.GetCurrentPropellerSpeed() < 1999f)
            {
                peak = Mathf.Max(peak, move.GetCurrentPropellerSpeed());
                if (leftAt < 0f && P5Seat() != heliVeh) leftAt = Time.time - t0;
                if (offAt < 0f && heli && !heli.IsEngineOn()) offAt = Time.time - t0;
                yield return null;
            }
            if (!move || move.GetCurrentPropellerSpeed() < 1999f)
            {
                var seatNow = P5Seat();
                Info($"helis: propeller {(move ? move.GetCurrentPropellerSpeed() : -1f):0}, peak {peak:0}, helicopter {(move ? "there" : "gone")}, engine on {(heli ? heli.IsEngineOn().ToString() : "?")}, enabled {(heliVeh ? heliVeh.IsVehicleEnabled().ToString() : "?")}, player left the seat at {leftAt:0.0} s, engine off at {offAt:0.0} s (-1 never), seat now {(seatNow ? seatNow.name : "none")}, at {P6V(body ? body.position : Vector3.zero)}, velocity {P6V(body ? body.velocity : Vector3.zero)}");
                Skip("helis", $"the propeller only reached {(move ? move.GetCurrentPropellerSpeed() : -1f):0} in {Time.time - t0:0} s");
                yield break;
            }
            var input = nb.GetComponentInChildren<PlayerHelicopterInput>(true);
            float yaw = move.transform.eulerAngles.y, height = 1f;
            string inputError = null;
            _p5Fixed = () =>
            {
                try { P6HeliInput(input, yaw, height); }
                catch (Exception e) { inputError = e.GetType().Name; _p5Fixed = null; }
            };
            yield return P5Steps(P6N(2f));   // climb clear of the ground
            height = 0f;
            ran = 0;
            yield return P5Steps(P6N(5f));
            if (inputError != null) Info("helis: the input couldn't be written (" + inputError + "); the camera steers");
            Check("helis H1: the Read handler ran every step", ran >= P6N(5f) - 2, $"{ran} of {P6N(5f)}");

            float y = body.position.y;
            ModVehiclePipeline.Push(this, body, Vector3.up * 5f, ForceMode.VelocityChange);
            yield return P5Steps(P6N(2f));
            Check("helis H2: a one-step push is pulled back", Mathf.Abs(body.position.y - y) <= 0.5f, $"{body.position.y - y:0.00} m");

            y = body.position.y;
            ModVehiclePipeline.Push(this, body, Vector3.up * 5f, ForceMode.VelocityChange, true);
            yield return P5Steps(P6N(2f));
            float rose = body.position.y - y;
            yield return P5Steps(P6N(3f));
            float held = body.position.y - y - rose;
            var state = KitProbe.HeliState(body);
            Check("helis H3: a lasting push up raises the hover height, and it stays",
                rose >= 1.05f && rose <= 2.45f && Mathf.Abs(held) <= 0.5f && state != null && state.Value.VerticalResidual == 0f,
                $"+{rose:0.00} m, then {held:0.00} m, residual {state?.VerticalResidual:0.00}");

            ModVehiclePipeline.Push(this, body, move.transform.forward * 5f, ForceMode.VelocityChange, true);
            yield return P5Steps(P6N(1f));
            float speed = new Vector2(body.velocity.x, body.velocity.z).magnitude;
            Check("helis H4: a push forward fades by the game's own damping", speed >= 1f && speed <= 3f, $"{speed:0.00} m/s after 1 s");

            yield return P5Steps(P6N(3f));
            read.Dispose();
            P5Exec("pipeline hooks off");
            yield return P5Steps(10);   // passes missed: the push's first pass is a new life
            y = body.position.y;
            ModVehiclePipeline.Push(this, body, Vector3.up * 5f, ForceMode.VelocityChange, true);
            yield return P5Steps(P6N(2f));
            rose = body.position.y - y;
            Check("helis H6: with no registrations a lasting push still raises it", rose >= 1.05f && rose <= 2.45f, $"+{rose:0.00} m");

            P6On("heli cost", ModVehicleStage.Read, (ref ModVehicleContext s) => { }, 0, ModVehicleKind.Helicopter);
            yield return P5Steps(10);
            KitProbe.PipelineTiming(true);
            yield return P5Steps(100);
            double ms = KitProbe.HeliPassMeanMs();
            KitProbe.PipelineTiming(false);
            if (StGame.GamePass) Info($"helis H5: a pass {ms:0.00000} ms");
            else Check("helis H5: a pass costs little", ms > 0 && ms <= 0.03, $"{ms:0.00000} ms");
        }
    }
}
