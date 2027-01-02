// 0.5.0: physics claims, the push meter, the vehicle camera fix and the Pipelines page. One source for both editions.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string P5Fix = "vehiclecamera";
        private const string P5Plane = "ab33c653-8d08-4312-a45a-8a22316662cf";   // YellowPlane

        private Action _p5Fixed;   // run once per FixedUpdate while set
        private HawkNetworkBehaviour _p5Car;

        private static IEnumerator P5Steps(int n)
        {
            var wait = new WaitForFixedUpdate();
            for (int i = 0; i < n; i++) yield return wait;
        }

        private static int P5Count(LogCapture log, string part) => log.Lines.Count(l => l.Contains(part));

        private static Rigidbody P5Box(string name, bool gravity, float side = 0f)
        {
            var at = LocalPcs().First().GetPlayerCharacter().GetPlayerPosition() + new Vector3(side, 30f, 0f);
            var go = new GameObject("selftest " + name);
            go.transform.position = at;
            var rb = go.AddComponent<Rigidbody>();
            rb.useGravity = gravity;
            return rb;
        }

        private static void P5Destroy(params Rigidbody[] bodies)
        {
            foreach (var b in bodies) if (b) UnityEngine.Object.Destroy(b.gameObject);
        }

        private void P5Exec(string line)
        {
            ModConsole.Execute(this, Net.LocalPlayers.FirstOrDefault(), line, (text, error) => Info("Execute '" + line + "': " + text.Replace("\n", " / ")));
        }

        // ================================================================== claims

        private IEnumerator ClaimsChecks050p()
        {
            var claimed = new List<ModClaimEvent>();
            var released = new List<ModClaimEvent>();
            Action<ModClaimEvent> onClaimed = claimed.Add, onReleased = released.Add;
            var boxes = new List<Rigidbody>();
            ModPhysics.Claimed += onClaimed;
            ModPhysics.Released += onReleased;
            try
            {
                var box = P5Box("claim box", false);
                boxes.Add(box);
                var first = ModPhysics.Claim(this, box, "first");
                Check("claims C1: a claim opens, IsClaimed is true and Claimed is raised once with the body, mod, reason and position",
                    first.Open && ModPhysics.IsClaimed(box) && claimed.Count == 1 && claimed[0].Body == box && ReferenceEquals(claimed[0].Mod, this)
                    && claimed[0].Reason == "first" && (claimed[0].Position - box.position).magnitude < 0.01f, $"{claimed.Count} events, {first}");

                var second = ModPhysics.Claim(this, box, "second");
                bool is2 = ModPhysics.IsClaimed(box, out var by, out var why);
                Check("claims C2: a second claim raises nothing, and IsClaimed names the oldest", claimed.Count == 1 && is2 && ReferenceEquals(by, this) && why == "first", $"{claimed.Count} events, {why}");
                first.Dispose();
                Check("claims C2: after the first is disposed the body stays claimed", ModPhysics.IsClaimed(box) && released.Count == 0 && !first.Open);
                second.Dispose();
                Check("claims C2: after the second, Released is raised once", !ModPhysics.IsClaimed(box) && released.Count == 1, $"{released.Count}");
                second.Dispose();
                first.Dispose();
                Check("claims C2: disposing again does nothing", released.Count == 1);

                var scope = ModScope.Begin(this, "selftest claim");
                var scoped = ModPhysics.Claim(this, box, "scoped");
                scope.OnEnd(scoped.Dispose);
                scope.End();
                Check("claims C3: a claim ends with its scope", !scoped.Open && released.Count == 2, $"{released.Count}");

                var doomed = P5Box("doomed box", false, 3f);
                var lastAt = doomed.position;
                var held = ModPhysics.Claim(this, doomed, "doomed");
                yield return P5Steps(2);
                UnityEngine.Object.Destroy(doomed.gameObject);
                yield return P5Steps(3);
                Check("claims C4: a destroyed body's claim is released within 3 steps, with the last pose",
                    released.Count == 3 && released[2].Body == null && !held.Open && (released[2].Position - lastAt).magnitude < 0.1f, $"{released.Count} events, open {held.Open}");

                yield return P5PlayerClaim(claimed, released);

                int counted = 0;
                Action<ModClaimEvent> thrower = e => throw new InvalidOperationException("selftest: a throwing Claimed handler");
                Action<ModClaimEvent> counter = e => counted++;
                using (var log = new LogCapture(true))
                {
                    ModPhysics.Claimed += thrower;
                    ModPhysics.Claimed += counter;
                    try
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            var b = P5Box("handler box " + i, false, i * 2f);
                            boxes.Add(b);
                            ModPhysics.Claim(this, b, "handlers").Dispose();
                        }
                    }
                    finally { ModPhysics.Claimed -= thrower; ModPhysics.Claimed -= counter; }
                    int lines = P5Count(log, "ModPhysics.Claimed handler failed");
                    Check("claims C6: a throwing handler doesn't stop the others, and logs once", counted == 3 && lines == 1, $"counted {counted}, log lines {lines}");
                }

                int before = claimed.Count;
                ModClaim offThread = null;
                StGame.OnWorkerThread(() => offThread = ModPhysics.Claim(this, box, "worker"));
                Check("claims C7: a claim from a worker thread is closed and raises nothing", offThread != null && !offThread.Open && claimed.Count == before && !ModPhysics.IsClaimed(box));

                var many = new List<ModClaim>();
                int releasedBefore = released.Count;
                for (int i = 0; i < 100; i++)
                {
                    var b = P5Box("crowd box " + i, false, i % 10);
                    b.position = b.transform.position = b.position + new Vector3(0f, i / 10 * 2f, 0f);
                    boxes.Add(b);
                    many.Add(ModPhysics.Claim(this, b, "crowd"));
                }
                yield return P5Steps(10);
                var means = new double[3];
                for (int i = 0; i < means.Length; i++)
                {
                    KitProbe.ClaimsStepReset();
                    yield return P5Steps(100);
                    means[i] = KitProbe.ClaimsStepMeanMs();
                }
                double ms = means.Min();
                Check("claims C8: 100 claimed bodies cost little per step", ms <= (StGame.GamePass ? 1.0 : 0.15), string.Join(", ", means.Select(m => m.ToString("0.0000"))) + " ms/step");
                foreach (var c in many) c.Dispose();
                Check("claims C8: disposing all raises 100 Released", released.Count - releasedBefore == 100, $"{released.Count - releasedBefore}");
            }
            finally
            {
                ModPhysics.Claimed -= onClaimed;
                ModPhysics.Released -= onReleased;
                P5Destroy(boxes.ToArray());
            }
        }

        private IEnumerator P5PlayerClaim(List<ModClaimEvent> claimed, List<ModClaimEvent> released)
        {
            var pc = LocalPcs().First();
            var player = Net.LocalPlayers.First();
            var hip = pc.GetPlayerCharacter().GetHipRigidbody();
            int c0 = claimed.Count, r0 = released.Count;
            var claim = ModPhysics.Claim(this, player, "player");
            Check("claims C5: a player claim is one on the hip body, and the event names the player",
                claim.Open && ModPhysics.IsClaimed(player) && ModPhysics.IsClaimed(hip) && claimed.Count == c0 + 1 && player.Equals(claimed[c0].Player), claim.ToString());
            claim.Dispose();
            Check("claims C5: its Released names the player too", released.Count == r0 + 1 && player.Equals(released[r0].Player));

            var again = ModPhysics.Claim(this, player, "respawn");
            int r1 = released.Count, late = 0;
            pc.ClientRequestRespawn();
            float t0 = Time.realtimeSinceStartup;
            bool asked = false;
            var wait = new WaitForFixedUpdate();
            // Count the steps from the one where the player's hip is no longer the claimed body.
            while (released.Count == r1 && late <= 3 && Time.realtimeSinceStartup - t0 < 30f)
            {
                yield return wait;
                var ch = pc.GetPlayerCharacter();
                if (!ch || ch.GetHipRigidbody() != hip) late++;
                if (!ch && !asked && Time.realtimeSinceStartup - t0 > 10f) { asked = true; pc.ClientRequestRespawn(0); }
            }
            yield return WaitFor(() => pc.GetPlayerCharacter(), 15f);
            Check("claims C5: a respawn releases the player's claim within 3 steps", released.Count == r1 + 1 && late <= 3 && !again.Open, $"{released.Count - r1} events after {late} steps");
            Check("claims C5: the new character isn't claimed", !ModPhysics.IsClaimed(player));
            yield return Wait(2f);
        }

        // ---- C9: claims over a world load ----

        private readonly List<string> _p5Order = new List<string>();
        private Action<ModClaimEvent> _p5Unload;
        private Action<WorldKind> _p5Unloading;
        private ModClaim _p5Scoped, _p5Loose;
        private bool _p5Unloaded;

        // ---- achievements over a load: the same reload ----

        private Action<WorldKind> _p5AchUnloading, _p5AchLoaded;
        private int _p5AchAllowed, _p5AchSuppressed;
        private bool _p5AchMarked;
        private bool? _p5AchPendingInMenu, _p5AchHeld, _p5AchPendingOnIsland;
        private int _p5AchPendingBlocks;

        private static Type P5AchType => typeof(Achievements).Assembly.GetType("ModdingToolkit.AchievementsFeature");
        private static T P5AchGet<T>(string field) => (T)AccessTools.Field(P5AchType, field).GetValue(null);
        private static void P5AchSet(string field, object value) => AccessTools.Field(P5AchType, field).SetValue(null, value);
        private static bool P5AchAllow(string name) => (bool)AccessTools.Method(P5AchType, "Allow", new[] { typeof(string) }).Invoke(null, new object[] { name });
        private static bool P5AchPending() => (bool)AccessTools.Property(P5AchType, "LoadPending").GetValue(null, null);

        private void AchievementsBeforeLoad050p()
        {
            _p5AchAllowed = P5AchGet<int>("Allowed");
            _p5AchSuppressed = P5AchGet<int>("Suppressed");
            _p5AchMarked = Achievements.OffInThisWorld;
            _p5AchPendingInMenu = _p5AchHeld = _p5AchPendingOnIsland = null;
            _p5AchUnloading = kind =>
            {
                if (kind != WorldKind.MainMenu) return;   // leaving the menu: the menu-to-island load's pre-load
                _p5AchPendingInMenu = P5AchPending();
                int blocks = P5AchGet<int>("PendingBlocks");
                _p5AchHeld = !P5AchAllow("COMPLETE_JOB_JELLY");
                _p5AchPendingBlocks = P5AchGet<int>("PendingBlocks") - blocks;
            };
            _p5AchLoaded = kind => { if (kind == WorldKind.Island) _p5AchPendingOnIsland = P5AchPending(); };
            ModWorld.Unloading += _p5AchUnloading;
            ModWorld.Loaded += _p5AchLoaded;
        }

        private void AchievementsAfterLoad050p()
        {
            ModWorld.Unloading -= _p5AchUnloading;
            ModWorld.Loaded -= _p5AchLoaded;
            if (!_p5Unloaded)
            {
                Skip("achievements over a load", "no world load in this run");
                return;
            }
            Check("achievements over a load: from the pre-load until the scene loads, the check holds achievements back, then lets the mark decide",
                _p5AchPendingInMenu == true && _p5AchHeld == true && _p5AchPendingBlocks == 1 && _p5AchPendingOnIsland == false,
                $"in the menu's Unloading: pending {_p5AchPendingInMenu}, held {_p5AchHeld}, pending blocks +{_p5AchPendingBlocks}; at Loaded(Island): pending {_p5AchPendingOnIsland}");

            int errors = P5AchGet<int>("ErrorBlocks");
            using (var log = new LogCapture(true))
            {
                bool first, second;
                P5AchSet("TestThrow", true);
                try { first = P5AchAllow("COMPLETE_JOB_JELLY"); second = P5AchAllow("COMPLETE_JOB_JELLY"); }
                finally { P5AchSet("TestThrow", false); }
                int added = P5AchGet<int>("ErrorBlocks") - errors, lines = P5Count(log, "[achievements] the achievement check failed");
                Check("achievements: a check that throws blocks the achievement (fails closed) and warns once",
                    !first && !second && added == 2 && lines == 1, $"allowed {first}, {second}; error blocks +{added}; lines {lines}");
            }

            // Before the two checks below, which add their own Suppressed counts.
            const string nothing = "achievements over a load: nothing let through in the marked world from leaving it to 5 s after it loaded again";
            if (!_p5AchMarked) Skip(nothing, "the world isn't marked in this run");
            else
            {
                int allowed = P5AchGet<int>("Allowed") - _p5AchAllowed;
                Check(nothing, allowed == 0, $"{allowed} let through");
                int calls = _p5AchHeld.HasValue ? 1 : 0;   // the self-test's own, in the menu
                Info($"achievements: the game's own grants held back over the load: {P5AchGet<int>("Suppressed") - _p5AchSuppressed - calls}");
            }

            int quits = P5AchGet<int>("QuitBlocks");
            bool quitAllowed;
            try
            {
                P5AchSet("quitting", true);
                quitAllowed = P5AchAllow("COLLECT_ALL_FISH_ON_WOBBLY_ISLAND");
            }
            finally { P5AchSet("quitting", false); }
            int quitAdded = P5AchGet<int>("QuitBlocks") - quits;
            Check("achievements: once the game is closing, every achievement is held back", !quitAllowed && quitAdded == 1, $"allowed {quitAllowed}, quit blocks +{quitAdded}");

            var ownMark = AccessTools.Method(P5AchType, "OwnMarkAllows");
            Func<bool?, bool> mine = m => (bool)ownMark.Invoke(null, new object[] { m, "COMPLETE_JOB_JELLY" });
            int suppressed = P5AchGet<int>("Suppressed");
            bool marked = mine(true), unreadable = mine(null), clear = mine(false);
            int suppressedAdded = P5AchGet<int>("Suppressed") - suppressed;
            Check("achievements: a player's own marked world blocks, an unreadable one too",
                !marked && !unreadable && clear && suppressedAdded == 2, $"marked {marked}, unreadable {unreadable}, clear {clear}, suppressed +{suppressedAdded}");
        }

        private IEnumerator ClaimsBeforeLoad050p()
        {
            AchievementsBeforeLoad050p();
            var scoped = P5Box("scoped box", false);
            var loose = P5Box("loose box", false, 3f);
            var scope = ModScope.Begin(this, "selftest claim over a load");
            _p5Scoped = ModPhysics.Claim(this, scoped, "scoped");
            _p5Loose = ModPhysics.Claim(this, loose, "loose");
            scope.OnEnd(_p5Scoped.Dispose);
            scope.OnEnd(() => _p5Order.Add("undo"));
            _p5Unload = e => _p5Order.Add(e.Reason == "scoped" ? "released" : "released " + e.Reason);
            _p5Unloading = k => _p5Unloaded = true;
            ModPhysics.Released += _p5Unload;
            ModWorld.Unloading += _p5Unloading;
            yield break;
        }

        private IEnumerator ClaimsAfterLoad050p()
        {
            ModPhysics.Released -= _p5Unload;
            ModWorld.Unloading -= _p5Unloading;
            AchievementsAfterLoad050p();
            if (!_p5Unloaded)
            {
                Skip("claims C9: order at a world unload", "no world load in this run");
                _p5Loose?.Dispose();
                _p5Scoped?.Dispose();
                yield break;
            }
            Check("claims C9: at a world unload a scoped claim closes through its scope, then the toolkit releases the rest",
                _p5Order.SequenceEqual(new[] { "undo", "released", "released loose" }) && !_p5Loose.Open && !_p5Scoped.Open, string.Join(", ", _p5Order));
        }

        // ================================================================== the car

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object P5Prefab(string guid)
        {
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            if (!vm) return null;
            return ModInterop.Items<AllVehiclesAssetReferences>(vm.allVehiclesAssetReferences).Where(x => x)
                .SelectMany(x => ModInterop.Items<VehicleAssetReference>(x.vehicleAssetReferences))
                .FirstOrDefault(x => x != null && x.prefab != null && x.guidStr == guid)?.prefab;
        }

        private IEnumerator P5Spawn(object prefab, Vector3 at, Action<HawkNetworkBehaviour> got, float yaw = 0f)
        {
            var spawn = ModInterop.Method(typeof(NetworkPrefab), nameof(NetworkPrefab.SpawnNetworkPrefab),
                typeof(AssetReference), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            bool done = false;
            ModInterop.Call(spawn, null, prefab, (Action<HawkNetworkBehaviour>)(nb => { done = true; got(nb); }), at, Quaternion.Euler(0f, yaw, 0f), null, false);
            yield return WaitFor(() => done, 20f);
        }

        private static void P5Remove(HawkNetworkBehaviour nb)
        {
            if (!nb) return;
            var veh = nb.GetComponentInChildren<PlayerVehicle>(true);
            try { if (veh) veh.DestroyGameObject(); else UnityEngine.Object.Destroy(nb.gameObject); }
            catch (Exception) { UnityEngine.Object.Destroy(nb.gameObject); }
        }

        private static PlayerVehicle P5Seat()
        {
            var pc = LocalPcs().FirstOrDefault();
            var ch = pc ? pc.GetPlayerCharacter() : null;
            var follows = pc ? pc.GetPlayerTransform() : null;
            return ch && follows && follows != ch.GetPlayerTransform() ? follows.GetComponentInParent<PlayerVehicle>() : null;
        }

        private bool P5Seated => _p5Car && P5Seat() != null;

        private IEnumerator EnsureCar()
        {
            if (P5Seated) yield break;
            var pc = LocalPcs().First();
            if (!_p5Car)
            {
                var prefab = St5Cars.Select(P5Prefab).FirstOrDefault(p => p != null);
                if (prefab == null) { Skip("camera/meter: the test car", "no car prefab"); yield break; }
                yield return P5Spawn(prefab, pc.GetPlayerCharacter().GetPlayerPosition() + new Vector3(0f, 2f, 5f), nb => _p5Car = nb);
                yield return Wait(3f);
            }
            if (!_p5Car) { Check("camera/meter: the test car spawns", false); yield break; }
            var action = _p5Car.GetComponentInChildren<ActionEnterExitInteract>(true);
            for (int tries = 0; tries < 3 && !P5Seated; tries++)
            {
                StGame.RequestEnter(pc.GetPlayerControllerInteractor(), action);
                yield return WaitFor(() => P5Seated, 5f);
            }
            Check("camera/meter: the player sits in the test car", P5Seated);
            yield return Wait(2f);
        }

        private IEnumerator RemoveCar050p()
        {
            if (!_p5Car) yield break;
            var pc = LocalPcs().FirstOrDefault();
            if (pc && P5Seat() != null) pc.GetPlayerControllerInteractor()?.ForceRequestExit();
            yield return Wait(1f);
            P5Remove(_p5Car);
            _p5Car = null;
        }

        private Rigidbody P5CarBody() => _p5Car ? _p5Car.GetComponentInChildren<PlayerVehicleMovement>(true)?.GetRigidbody() : null;

        // ================================================================== meter

        private IEnumerator P5Windows(Rigidbody rb, int count, List<KitMotion> into)
        {
            var wait = new WaitForFixedUpdate();
            float last = -1f;
            for (int i = 0; i < count * 3 && into.Count < count; i++)
            {
                yield return wait;
                var w = KitProbe.MeterLast(rb);
                if (w.Dt > 0f && w.At != last) { into.Add(w); last = w.At; }
            }
        }

        // The window of the step in which `act` ran (in this component's FixedUpdate).
        private IEnumerator P5Act(Rigidbody rb, Action act, Action<KitMotion?> got)
        {
            float at = -1f;
            _p5Fixed = () => { _p5Fixed = null; at = Time.fixedTime; act(); };
            var wait = new WaitForFixedUpdate();
            KitMotion? found = null;
            for (int i = 0; i < 10 && found == null; i++)
            {
                yield return wait;
                var w = KitProbe.MeterLast(rb);
                if (at >= 0f && w.At == at) found = w;
            }
            _p5Fixed = null;
            got(found);
        }

        private IEnumerator MeterChecks050p()
        {
            var boxes = new List<Rigidbody>();
            try
            {
                var box = P5Box("meter box", true);
                boxes.Add(box);
                KitProbe.MeterTrack(box);
                var windows = new List<KitMotion>();
                yield return P5Windows(box, 10, windows);
                Check("meter M1: a free-falling box has nothing from outside",
                    windows.Count == 10 && windows.All(w => w.Outside.magnitude < 0.05f && Mathf.Abs(w.Dt - Time.fixedDeltaTime) < 1e-5f && !w.FromVehiclePass),
                    $"{windows.Count} windows, largest {(windows.Count > 0 ? windows.Max(w => w.Outside.magnitude) : -1f):0.0000}");

                box.velocity = Vector3.zero;
                box.drag = 0.5f;
                yield return P5Steps(2);
                windows.Clear();
                yield return P5Windows(box, 20, windows);
                Check("meter M1b: the drag model fits PhysX (drag 0.5)", windows.Count == 20 && windows.All(w => w.Outside.magnitude < 0.005f),
                    $"{windows.Count} windows, largest {(windows.Count > 0 ? windows.Max(w => w.Outside.magnitude) : -1f):0.00000} m/s, speed {box.velocity.magnitude:0.00}, dt {Time.fixedDeltaTime:0.0000}");
                box.drag = 0f;

                KitMotion? got = null;
                yield return P5Act(box, () => box.AddForce(Vector3.up * 3f, ForceMode.VelocityChange), w => got = w);
                Check("meter M2: a 3 m/s push shows as outside", got != null && (got.Value.Outside - Vector3.up * 3f).magnitude < 0.05f, got == null ? "no window" : got.Value.Outside.ToString("F3"));

                var still = P5Box("teleport box", false, 3f);
                boxes.Add(still);
                KitProbe.MeterTrack(still);
                yield return P5Steps(3);
                got = null;
                yield return P5Act(still, () => { KitProbe.PhysicsTickNow(); still.position += Vector3.up * 20f; }, w => got = w);
                Check("meter M3: a 20 m jump reads as teleported", got != null && got.Value.Teleported, got == null ? "no window" : "not teleported");

                still.isKinematic = true;
                for (int i = 0; i < 4; i++) { KitProbe.MeterTrack(still); yield return P5Steps(1); }
                var kin = KitProbe.MeterLast(still);
                Check("meter M4: a kinematic body is not simulated", kin.Kinematic && kin.Dt == 0f, $"kinematic {kin.Kinematic}, dt {kin.Dt}");

                yield return EnsureCar();
                if (!P5Seated) yield break;
                var car = P5CarBody();
                using (var log = new LogCapture(true))
                {
                    yield return P5PassCheck("the seated car", car, log);

                    var prefab = P5Prefab(P5Plane);
                    if (prefab == null) Skip("meter M5: the vehicle pass of a plane", "no YellowPlane on this version");
                    else
                    {
                        HawkNetworkBehaviour plane = null;
                        try
                        {
                            yield return P5Spawn(prefab, LocalPcs().First().GetPlayerTransform().position + new Vector3(15f, 3f, 15f), nb => plane = nb);
                            yield return Wait(2f);
                            var veh = plane ? plane.GetComponentInChildren<PlayerVehicle>(true) : null;
                            if (!veh) Check("meter M5: the YellowPlane spawns", false);
                            else
                            {
                                veh.SetVehicleEnabled(true);
                                yield return P5PassCheck("an unboarded plane", plane.GetComponentInChildren<PlayerVehicleMovement>(true).GetRigidbody(), log);
                                veh.SetVehicleEnabled(false);
                            }
                        }
                        finally { P5Remove(plane); }
                    }
                }

                double prefix = KitProbe.MeterPrefixMeanMs();
                if (StGame.GamePass) Info($"meter M6: prefix {prefix:0.00000} ms/call, tick {KitProbe.MeterTickMeanMs():0.0000} ms/step");
                else Check("meter M6: the vehicle-pass prefix is cheap", prefix <= 0.002, $"{prefix:0.00000} ms/call, tick {KitProbe.MeterTickMeanMs():0.0000} ms/step");
                P5Exec("pipeline meter off");
                yield return Wait(2f);
                double empty = KitProbe.MeterEmptyPrefixMs();
                if (StGame.GamePass) Info($"meter M6: prefix with nothing tracked {empty:0.000000} ms/call");
                else Check("meter M6: the prefix costs next to nothing while nothing is tracked", empty <= 0.0005, $"{empty:0.000000} ms/call");
            }
            finally { _p5Fixed = null; P5Destroy(boxes.ToArray()); }
        }

        private IEnumerator P5PassCheck(string what, Rigidbody body, LogCapture log)
        {
            var wait = new WaitForFixedUpdate();
            for (int i = 0; i < 3; i++) { KitProbe.MeterTrack(body); yield return wait; }
            int one = 0, none = 0, raw = 0, pass = 0, seen = 0;
            for (int i = 0; i < 50; i++)
            {
                var w = KitProbe.MeterLast(body);
                yield return wait;
                int calls = KitProbe.MeterPrefixCallsLastStep(body);
                if (calls == 1) one++; else if (calls == 0) none++;
                raw += KitProbe.MeterRawCallsLastStep();
                if (w.Dt > 0f) { seen++; if (w.FromVehiclePass) pass++; }
            }
            string detail = $"1 call on {one} steps, none on {none}, raw calls {raw}, windows {seen}, from the pass {pass}";
            if (StGame.GamePass && none == 50)
            {
                Info($"meter M5 FINDING: {what}: no matched vehicle-pass call on Game Pass: {detail}");
                Check($"meter M5: {what}: the pass isn't reached, the log says so and the windows come from after physics",
                    raw == 0 && seen > 0 && P5Count(log, "[pipeline] the vehicle pass isn't reached") > 0, detail);
            }
            else Check($"meter M5: {what}: one vehicle-pass call every step, and the windows come from it", one == 50 && pass >= 48, detail);
        }

        // ================================================================== camerafix

        private struct P5Frame { internal float T; internal bool Reset; internal float Moved; }

        private Rigidbody _p5Drive;
        private Vector3 _p5Dir;
        private float _p5Speed, _p5Jump, _p5Turn;
        private bool _p5Dynamic;

        private void P5DriveStep()
        {
            if (!_p5Drive) return;
            float jump = _p5Jump;
            _p5Jump = 0f;
            if (!_p5Dynamic)
            {
                _p5Drive.MovePosition(_p5Drive.position + _p5Dir * (_p5Speed * Time.fixedDeltaTime + jump));
                return;
            }
            // Before 1.0: the car stays dynamic, as a car somebody drives is, and gets its speed set every step.
            if (_p5Turn != 0f)
            {
                var fwd = _p5Drive.transform.forward;
                fwd.y = 0f;
                _p5Dir = fwd.normalized;
            }
            _p5Drive.velocity = _p5Dir * _p5Speed;
            _p5Drive.angularVelocity = new Vector3(0f, _p5Turn, 0f);
            if (jump != 0f) P5MoveAll(_p5Drive, _p5Dir * jump);
        }

        // The car's bodies and the seated player's, all by the same step, so no joint is stretched.
        private void P5MoveAll(Rigidbody car, Vector3 delta)
        {
            var targets = P5Bodies(car).Select(b => (body: b, to: b.position + delta)).OrderBy(t => P5Depth(t.body.transform)).ToList();
            foreach (var t in targets)
            {
                t.body.transform.position = t.to;
                t.body.position = t.to;
            }
        }

        private List<Rigidbody> P5Bodies(Rigidbody car)
        {
            var list = new List<Rigidbody> { car };
            if (_p5Car) list.AddRange(_p5Car.GetComponentsInChildren<Rigidbody>());
            var pc = LocalPcs().FirstOrDefault();
            var ch = pc ? pc.GetPlayerCharacter() : null;
            if (ch)
            {
                list.AddRange(ch.GetComponentsInChildren<Rigidbody>());
                var hip = ch.GetHipRigidbody();
                if (hip) list.Add(hip);
            }
            return list.Where(b => b).GroupBy(b => b.GetInstanceID()).Select(g => g.First()).ToList();
        }

        private static int P5Depth(Transform t)
        {
            int depth = 0;
            for (; t.parent; t = t.parent) depth++;
            return depth;
        }

        private IEnumerator P5Drive(Component focus, float speed, float seconds, List<P5Frame> into, float jumpAt = -1f)
        {
            _p5Speed = speed;
            var end = new WaitForEndOfFrame();   // after LateUpdate, where the camera updates
            float start = Time.time;
            var last = _p5Drive.transform.position;
            bool jumped = false;
            while (Time.time - start < seconds)
            {
                yield return end;
                if (jumpAt >= 0f && !jumped && Time.time - start >= jumpAt) { jumped = true; _p5Jump = 50f; }
                var pos = _p5Drive.transform.position;
                into.Add(new P5Frame { T = Time.time - start, Reset = KitProbe.CameraTimer(focus) == Time.time, Moved = (pos - last).magnitude });
                last = pos;
            }
        }

        private static float P5Share(List<P5Frame> frames, float from) =>
            frames.Where(f => f.T >= from).Select(f => f.Reset ? 1f : 0f).DefaultIfEmpty(-1f).Average();

        private static string P5Show(List<P5Frame> frames, float from) =>
            $"resets on {P5Share(frames, from) * 100f:0.0}% of {frames.Count(f => f.T >= from)} frames, fps {frames.Count / Mathf.Max(0.001f, frames.Count > 0 ? frames[frames.Count - 1].T : 1f):0}";

        private IEnumerator CameraChecks050p()
        {
            yield return EnsureCar();
            if (!P5Seated) { Skip("camerafix: every check", "no seated car"); yield break; }
            var focus = _p5Car.GetComponentInChildren<CameraFocusVehicle>(true);
            var rb = P5CarBody();
            if (!focus || !rb) { Check("camerafix: the car has a camera focus and a body", false); yield break; }

            string state = KitProbe.GameFixState(P5Fix);
            Check("camerafix F1: the fix is on", state == "on", state);
            string logLine = StGame.GamePass ? "[game fixes] vehicle camera: no IL on Game Pass" : "[game fixes] vehicle camera: body check passed";
            string found = null;
            try
            {
                using (var file = new FileStream(Path.Combine(Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(file))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null) if (line.Contains(logLine)) found = line;
                }
            }
            catch (Exception e) { Info("camerafix F1: reading the log failed: " + e.Message); }
            Check("camerafix F1: the body check's log line is there", found != null, found ?? logLine);
            if (state != "on") yield break;

            var interpolation = rb.interpolation;
            bool kinematic = rb.isKinematic, gravity = rb.useGravity, old = Old;
            var start = rb.position;
            int fps = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            var fwd = rb.transform.forward;
            fwd.y = 0f;
            _p5Dir = fwd.normalized;
            try
            {
                Application.targetFrameRate = 144;
                QualitySettings.vSyncCount = 0;
                NanStart("start");
                if (old)
                {
                    rb.useGravity = false;
                    rb.interpolation = RigidbodyInterpolation.None;
                    P5MoveAll(rb, Vector3.up * 60f);
                    _p5Speed = 0f;
                    _p5Turn = 0f;
                    _p5Dynamic = true;
                }
                else
                {
                    rb.isKinematic = true;
                    rb.interpolation = RigidbodyInterpolation.None;
                    rb.position = rb.transform.position = rb.position + Vector3.up * 30f;
                }
                _p5Drive = rb;
                _p5Fixed = P5DriveStep;
                yield return Wait(1f);

                var frames = new List<P5Frame>();
                _nanStep = "F2";
                KitProbe.GameFixCostReset(P5Fix);
                yield return P5Drive(focus, 10f, 3f, frames);
                Check("camerafix F2: at 10 m/s the camera never counts the car as standing", frames.Count > 10 && P5Share(frames, 1f) == 0f, P5Show(frames, 1f));
                float measured = frames.Count / 3f;

                bool seen = measured > 2f / Time.fixedDeltaTime;
                if (!seen) Skip("camerafix F3: without the fix the game counts it as standing", $"fps too low to show the game's bug (fps {measured:0})");
                else
                {
                    _nanStep = "F3";
                    P5Exec("fixes vehiclecamera off");
                    frames.Clear();
                    yield return P5Drive(focus, 10f, 3f, frames);
                    Check("camerafix F3: without the fix the game counts it as standing (the bug is there)", P5Share(frames, 1f) > 0.3f, P5Show(frames, 1f));
                    P5Exec("fixes vehiclecamera on");
                }

                frames.Clear();
                _nanStep = "F4";
                yield return P5Drive(focus, 4f, 3f, frames);
                Check("camerafix F4: at 4 m/s it counts as standing", P5Share(frames, 1f) >= 0.9f, P5Show(frames, 1f));
                frames.Clear();
                _nanStep = "F5";
                yield return P5Drive(focus, -10f, 3f, frames);
                Check("camerafix F5: reversing counts as standing", P5Share(frames, 1f) >= 0.9f, P5Show(frames, 1f));

                frames.Clear();
                _nanStep = "F6";
                yield return P5Drive(focus, 10f, 3f, frames, 1.5f);
                int j = frames.FindIndex(f => f.Moved > 40f);
                // After a jump the fix takes the speed from the body. The kinematic car reads as standing: a reset on that frame.
                // Before 1.0 the car stays dynamic and keeps its 10 m/s, so it still counts as moving: no reset, then or later.
                if (old)
                    Check("camerafix F6: a 50 m jump of a moving car resets neither on that frame nor later",
                        j >= 0 && frames.Skip(j).All(f => !f.Reset),
                        j < 0 ? "no jump seen" : $"jump frame reset {frames[j].Reset}, resets from there {frames.Skip(j).Count(f => f.Reset)}");
                else
                    Check("camerafix F6: a 50 m jump resets on that frame and not from 0.5 s later",
                        j >= 0 && frames[j].Reset && frames.Where(f => f.T > frames[j].T + 0.5f).All(f => !f.Reset),
                        j < 0 ? "no jump seen" : $"jump frame reset {frames[j].Reset}, later resets {frames.Count(f => f.T > frames[j].T + 0.5f && f.Reset)}");

                _nanStep = "F7";
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                frames.Clear();
                yield return P5Drive(focus, 10f, 3f, frames);
                Check("camerafix F7: with interpolation, no resets at 10 m/s", P5Share(frames, 1f) == 0f, P5Show(frames, 1f));
                rb.interpolation = RigidbodyInterpolation.None;

                double ms = KitProbe.GameFixMeanMs(P5Fix);
                Check("camerafix F8: the fix is cheap", ms <= (StGame.GamePass ? 0.1 : 0.03), $"{ms:0.0000} ms per camera update");

                P5PatchOrder();

                // F11: the real probe path, through the game's own test.
                _nanStep = "F11";
                frames.Clear();
                yield return P5Drive(focus, 10f, 1f, frames);
                int before = KitProbe.GameFixDisagreements(P5Fix);
                KitProbe.GameFixTestShort(P5Fix, 2);
                for (int i = 0; i < 5; i++) yield return new WaitForEndOfFrame();
                int rose = KitProbe.GameFixDisagreements(P5Fix) - before;
                Check("camerafix F11: two short steps are two disagreements, and the fix stays on", rose == 2 && KitProbe.GameFixState(P5Fix) == "on", $"{rose}, {KitProbe.GameFixState(P5Fix)}");
                KitProbe.GameFixResetForTest(P5Fix);

                // F10: the self-off.
                _nanStep = "F10";
                using (var log = new LogCapture(true))
                {
                    KitProbe.GameFixTestDisagree(P5Fix, 3);
                    for (int i = 0; i < 5; i++) yield return new WaitForEndOfFrame();
                    string off = KitProbe.GameFixState(P5Fix);
                    int warnings = P5Count(log, "[game fixes] vehicle camera: off, ");
                    Check("camerafix F10: three disagreements switch the fix off, with one warning and the row saying so",
                        off.StartsWith("off:") && warnings == 1 && KitProbe.GameFixLabel(P5Fix).Contains("(off:"), $"{off}; {warnings} warnings; {KitProbe.GameFixLabel(P5Fix)}");
                }
                frames.Clear();
                yield return P5Drive(focus, 10f, 3f, frames);
                float f10Fps = frames.Count(f => f.T >= 1f) / 2f;                 // fps of F10's own judged window
                float f10Expect = 1f - (1f / Time.fixedDeltaTime) / Mathf.Max(1f, f10Fps); // floor of no-step frames
                if (f10Expect < 0.05f) Skip("camerafix F10: switched off, the game's own behaviour shows", $"fps too low to show the game's bug (fps {f10Fps:0})");
                else Check("camerafix F10: switched off, the game's own behaviour shows",
                    P5Share(frames, 1f) >= 0.5f * f10Expect, P5Show(frames, 1f) + $", at least {50f * f10Expect:0.0}% expected (no-step frames {100f * f10Expect:0.0}%)");
                KitProbe.GameFixResetForTest(P5Fix);
                Check("camerafix F10: the reset switches it back on", KitProbe.GameFixState(P5Fix) == "on", KitProbe.GameFixState(P5Fix));
            }
            finally
            {
                _p5Fixed = null;
                _p5Drive = null;
                _p5Dynamic = false;
                KitProbe.GameFixResetForTest(P5Fix);
                if (rb)
                {
                    if (old) P5PutBack(rb, start, gravity);
                    else rb.isKinematic = kinematic;
                    rb.interpolation = interpolation;
                }
                Application.targetFrameRate = fps;
                QualitySettings.vSyncCount = vsync;
                NanStop();
                Check("camerafix: no body's position or speed stopped being a number", _nanFound == 0, NanSummary());
            }
        }

        // After a dynamic drive: gravity again, and the car with its player back where it started, standing still.
        private void P5PutBack(Rigidbody car, Vector3 start, bool gravity)
        {
            car.useGravity = gravity;
            if (!NanFinite(car.position)) return;
            P5MoveAll(car, start - car.position);
            foreach (var b in P5Bodies(car))
            {
                if (b.isKinematic) continue;
                b.velocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
            }
        }

        // F9: the toolkit's patches run first; nothing else sits above them.
        private void P5PatchOrder()
        {
            var method = AccessTools.Method(GameTypes050p("CameraFocusVehicle"), "UpdateCamera");
            var info = Harmony.GetPatchInfo(method);
            var all = info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers).ToList();
            foreach (var p in all) Info($"camerafix F9: {p.owner} priority {p.priority} index {p.index} ({p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name})");
            bool ok = true;
            string why = "";
            foreach (var list in new[] { info.Prefixes, info.Postfixes })
            {
                var ours = list.FirstOrDefault(p => p.owner.StartsWith("cwan.moddingtoolkit.game-fix"));
                if (ours == null || ours.priority != Priority.First) { ok = false; why += " the toolkit's patch is missing or not at First;"; continue; }
                foreach (var p in list)
                    if (p != ours && p.priority >= Priority.First && !(p.priority == Priority.First && p.index > ours.index)) { ok = false; why += " " + p.owner + " at " + p.priority + " runs before it;"; }
            }
            Check("camerafix F9: the toolkit's prefix and postfix on the camera run first", ok, why);
        }

        private static Type GameTypes050p(string name) => AccessTools.TypeByName(name);

        // ================================================================== pipelinepage

        private IEnumerator PipelinePageChecks050p()
        {
            var box = P5Box("page box", false);
            var claim = ModPhysics.Claim(this, box, "selftest page");
            bool visible = DebugScreen.Visible;
            try
            {
                DebugScreen.Visible = true;
                KitProbe.DebugPipelinesPage(true);
                yield return Wait(1f);
                var lines = KitProbe.PipelinePageLines();
                foreach (var l in lines) Info("page: " + l);
                string[] parts = { "claims:", "push meter:", "game fixes:", "outside patches:" };
                Check("pipelinepage P1: the page has its four parts", parts.All(p => lines.Any(l => l.StartsWith(p))), string.Join(" | ", lines));
                Check("pipelinepage P1: a claim's line names the mod and the reason", lines.Any(l => l.Contains("Toolkit SelfTest") && l.Contains("selftest page")));
                KitProbe.DebugPipelinesPage(false);

                using (var log = new LogCapture(true))
                {
                    var printed = new List<string>();
                    ModConsole.Execute(this, Net.LocalPlayers.FirstOrDefault(), "pipeline", (text, error) => printed.Add(text));
                    Check("pipelinepage P2: the pipeline command prints the page", parts.All(p => printed.Any(l => l.StartsWith(p))), string.Join(" | ", printed));
                    P5Exec("pipeline meter on");
                    _p5Fixed = () => box.AddForce(Vector3.up * 0.1f, ForceMode.VelocityChange);
                    yield return Wait(1.5f);
                    _p5Fixed = null;
                    box.velocity = Vector3.zero;
                    yield return Wait(0.3f);
                    Check("pipelinepage P2: the meter log names the pushed box", log.Lines.Any(l => l.Contains("[pipeline] meter selftest page box")), "");
                    P5Exec("pipeline meter off");
                    yield return Wait(0.2f);
                    int before = P5Count(log, "[pipeline] meter ");
                    yield return Wait(2f);
                    Check("pipelinepage P2: meter off stops the lines", P5Count(log, "[pipeline] meter ") == before, "");
                }

                var patches = KitProbe.OutsidePatchLines();
                foreach (var l in patches) Info("page: patches: " + l);
                Check("pipelinepage P3: the toolkit's camera patch is listed as its own",
                    patches.Any(l => l.StartsWith("CameraFocusVehicle.UpdateCamera:") && l.Contains("toolkit ")), string.Join(" | ", patches));
            }
            finally
            {
                _p5Fixed = null;
                KitProbe.DebugPipelinesPage(false);
                DebugScreen.Visible = visible;
                claim.Dispose();
                P5Destroy(box);
            }
        }
    }
}
