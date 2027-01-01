// 0.8.0, players (--only landing,seats,take): Teleport with landOnFeet, EnterVehicle and MovePlayers, TakeMoney. One source for
// both editions; this PC is the host or plays alone.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        // ================================================================== landing

        // The game's cars push a player who stands in a lane and break a lamp post: none while these sections run.
        private IEnumerator Traffic080(bool on)
        {
            if (!Net.IsAuthority || !UnitySingleton<TrafficManager>.InstanceExists) yield break;
            var t = UnitySingleton<TrafficManager>.Instance;
            t.SetTrafficEnabled(on);
            if (on) yield break;
            yield return Wait(2f);          // one may still have been loading
            t.SetTrafficEnabled(false);
            yield return Wait(0.5f);
            Info($"traffic off, {t.GetTrafficCount()} cars left");
        }

        // The yaw the toolkit set them down with, once it has moved them; null until then.
        private static float? Lt8UsedYaw(ModPlayer p)
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var pending = typeof(ModPlayer).Assembly.GetType("ModdingToolkit.PlayerMoves")?.GetField("Pending", any)?.GetValue(null) as IDictionary;
            var move = pending?[p.NetworkId];
            if (move == null || !(move.GetType().GetField("Acted", any)?.GetValue(move) is bool acted) || !acted) return null;
            return move.GetType().GetField("Landing", any)?.GetValue(move) is Quaternion landing ? landing.eulerAngles.y : (float?)null;
        }

        private IEnumerator LandingChecks080()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || !p.Position.HasValue) { Check("landing: a local player on the authority", false); yield break; }
            yield return Pm6Ready(p);
            var before = p.Position.Value;
            // A place where a full run had spot B in a traffic lane, so that every run tests it.
            yield return Pm6Answer(Pm6Teleport(p, new Vector3(333f, 24f, 199.7f)), 8f);
            yield return Wait(1f);
            var start = p.Position.Value;
            var ground = Lt8Spots(start);
            if (ground == null)
            {
                yield return Pm6Ready(p);
                yield return Pm6Answer(Pm6Teleport(p, before), 8f);
                yield return Wait(1f);
                start = p.Position.Value;
                ground = Lt8Spots(start);
            }
            if (ground == null) { Check("landing: two flat spots near the start", false); yield break; }
            HawkNetworking.HawkNetworkBehaviour car = null;
            try
            {
                foreach (var state in new[] { "standing", "limp", "knocked out" })
                    foreach (var rotated in new[] { true, false })
                    for (int spot = 0; spot < ground.Length; spot++)
                    {
                        yield return Pm6Ready(p);
                        var ragdoll = Pm6Character(p).GetRagdollController();
                        if (state == "limp") ragdoll.Ragdoll();
                        else if (state == "knocked out") ragdoll.Knockout();
                        yield return Wait(1.5f);
                        if (state != "standing") Check("landing: " + state + " before the move", !ragdoll.IsActiveRagdoll());
                        var at = ground[spot] + Vector3.up * 0.05f;
                        // As they face: the yaw the call promises to keep. None when lying exactly upright or head down.
                        float? facing = rotated ? 90f : p.Yaw;
                        var move = Lt8Land(p, at, rotated ? Quaternion.Euler(0f, 90f, 0f) : (Quaternion?)null);
                        float? asked = facing;
                        // A lying body can roll while the area loads, up to the move itself: take the yaw the toolkit used.
                        bool lies = !rotated && state != "standing";
                        float? used = null;
                        for (float t0 = Time.realtimeSinceStartup; move.Result == null && Time.realtimeSinceStartup - t0 < 8f; )
                        {
                            if (lies && !used.HasValue) used = Lt8UsedYaw(p);
                            yield return null;
                        }
                        if (lies)
                        {
                            if (!used.HasValue) Check("landing: " + state + ", spot " + (spot == 0 ? "A" : "B") + ": the toolkit's yaw", false, "the toolkit's yaw wasn't read");
                            facing = used;
                            Info($"landing: yaw {asked:0} when asked, {used:0} used by the toolkit");
                        }
                        yield return Wait(1f);
                        Lt8Stands(p, "landing: " + state + (rotated ? ", rotated" : ", as they face") + ", spot " + (spot == 0 ? "A" : "B")
                            + (facing.HasValue ? "" : " (no yaw before, facing not checked)"),
                            move, at, facing);
                    }

                // ---- the place that was off on Game Pass: said, not judged ----
                {
                    var why = Lt8Flat(new Vector3(308.7f, 32f, 2.6f), out var there);
                    bool hit = Lt8Ground(new Vector3(308.7f, 92f, 2.6f), 200f, out var under);
                    Info($"landing: (308.7, 2.6): {why ?? "flat"}; under it {(hit ? under.collider.name : "nothing")}");
                    if (hit)
                    {
                        yield return Pm6Ready(p);
                        Pm6Character(p).GetRagdollController().Ragdoll();
                        yield return Wait(1.5f);
                        var at = under.point + Vector3.up * 0.05f;
                        float facing = p.Yaw ?? Pm6Yaw(p);
                        var move = Lt8Land(p, at, null);
                        yield return Pm6Answer(move, 8f);
                        yield return Wait(1f);
                        var feet = Pm6Character(p).GetPlayerCharacterMovement().GetCenterFeetPosition();
                        Info($"landing: (308.7, 2.6) limp, as they face: {move.Show}, feet {Lt8Offset(feet, at, facing)}, "
                            + $"{feet.y - under.point.y:0.00} m over the ground");
                    }
                }

                // ---- out of a seat ----
                var prefab = St5Cars.Select(P5Prefab).FirstOrDefault(x => x != null);
                if (prefab == null) Skip("landing: seated", "no car prefab");
                else
                {
                    yield return Pm6Ready(p);
                    yield return P5Spawn(prefab, p.Position.Value + new Vector3(0f, 2f, 5f), nb => car = nb);
                    yield return Wait(3f);
                    var pc = (PlayerController)p.GameController;
                    var action = car ? car.GetComponentInChildren<ActionEnterExitInteract>(true) : null;
                    if (action) StGame.RequestEnter(pc.GetPlayerControllerInteractor(), action);
                    yield return WaitFor(() => p.IsSeated == true, 5f);
                    Check("landing: seated before the move", p.IsSeated == true);
                    var at = ground[0] + Vector3.up * 0.05f;
                    var move = Lt8Land(p, at, Quaternion.Euler(0f, 180f, 0f));
                    yield return Pm6Answer(move, 8f);
                    yield return Wait(1f);
                    Lt8Stands(p, "landing: seated", move, at, 180f, 0.1f);

                    // ---- held right after ----
                    yield return Pm6Ready(p);
                    if (action) StGame.RequestEnter(pc.GetPlayerControllerInteractor(), action);
                    yield return WaitFor(() => p.IsSeated == true, 5f);
                    Check("landing: seated before the held move", p.IsSeated == true);
                    var body = Pm6Character(p).GetRagdollController();
                    var keys = pc.GetPlayerControllerInputManager();
                    var spot = ground[1] + Vector3.up * 0.05f;
                    var holding = new Pm6Move();
                    bool locked = false;
                    try
                    {
                        // Taken in done, the same frame as the answer, as a mod that holds someone does.
                        p.Teleport(this, spot, Quaternion.Euler(0f, 180f, 0f), true, r =>
                        {
                            holding.Done(r);
                            keys.DisablePlayerTransformInput(gameObject);
                            body.LockRagdollState();
                            locked = true;
                        });
                        yield return Pm6Answer(holding, 8f);
                        yield return Wait(1f);
                        Lt8Stands(p, "landing: seated, held right after", holding, spot, 180f, 0.1f);
                    }
                    finally
                    {
                        if (locked) body.UnlockRagdollState();
                        keys.EnablePlayerTransformInput(gameObject);
                    }
                }

                // ---- held down ----
                yield return Pm6Ready(p);
                var held = Pm6Character(p).GetRagdollController();
                held.Ragdoll();
                held.LockRagdollState();
                try
                {
                    yield return Wait(1f);
                    var move = Lt8Land(p, ground[1] + Vector3.up * 0.3f, null);
                    yield return Pm6Answer(move, 8f);
                    Check("landing: held and lying answers StillLying, at the place",
                        move.Is(ModMoveStatus.StillLying) && move.Calls == 1 && move.Result.Reason != null && Pm6Near(p, ground[1] + Vector3.up * 0.3f), move.Show);
                }
                finally { held.UnlockRagdollState(); }

                // ---- the old Teleport ----
                yield return Pm6Ready(p);
                var lying = Pm6Character(p).GetRagdollController();
                lying.Ragdoll();
                yield return Wait(1f);
                var old = Pm6Teleport(p, ground[0] + Vector3.up * 0.3f);
                yield return Pm6Answer(old, 8f);
                yield return Wait(0.5f);
                Check("landing: the old Teleport leaves a limp player lying", old.Is(ModMoveStatus.Done) && !lying.IsActiveRagdoll(), old.Show);
            }
            finally
            {
                if (car) P5Remove(car);
            }
            yield return Pm6Ready(p);
            yield return Pm6Answer(Pm6Teleport(p, start), 8f);
        }

        private Pm6Move Lt8Land(ModPlayer p, Vector3 at, Quaternion? rotation)
        {
            var m = new Pm6Move();
            p.Teleport(this, at, rotation, true, m.Done);
            return m;
        }

        private static string Lt8Offset(Vector3 feet, Vector3 at, float yaw)
        {
            var turn = Quaternion.Euler(0f, yaw, 0f);
            var d = feet - at;
            return $"along {Vector3.Dot(d, turn * Vector3.forward):0.00} across {Vector3.Dot(d, turn * Vector3.right):0.00} m";
        }

        // Two flat spots at least 6 m apart, along +x then +z from the start, 6 to 30 m out. Null when there aren't two.
        private Vector3[] Lt8Spots(Vector3 start)
        {
            var found = new List<Vector3>();
            var reasons = new List<string>();
            int refused = 0;
            foreach (var way in new[] { Vector3.right, Vector3.forward })
                for (int d = 6; d <= 30 && found.Count < 2; d++)
                {
                    var why = Lt8Flat(start + way * d, out var ground);
                    if (why != null)
                    {
                        refused++;
                        if (reasons.Count < 3) reasons.Add($"{d} m {(way == Vector3.right ? "+x" : "+z")}: {why}");
                    }
                    else if (found.Count == 0 || Vector3.Distance(found[0], ground) >= 6f) found.Add(ground);
                }
            Info($"landing: spots {string.Join(", ", found.Select(v => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})").ToArray())}; "
                + $"{refused} places refused{(refused > 0 ? ": " + string.Join("; ", reasons.ToArray()) : "")}");
            return found.Count == 2 ? found.ToArray() : null;
        }

        // Null when the ground under "at" is level 1 m around and nothing stands on it; else why not.
        private static string Lt8Flat(Vector3 at, out Vector3 ground)
        {
            ground = default;
            if (!Lt8Ground(at + Vector3.up * 60f, 200f, out var centre)) return "no ground";
            if (centre.normal.y < 0.95f) return $"slope at the middle ({centre.collider.name}, normal {centre.normal.y:0.00})";
            foreach (var r in new[] { 0.5f, 1f })
                for (int a = 0; a < 360; a += 45)
                {
                    var p = centre.point + Quaternion.Euler(0f, a, 0f) * Vector3.forward * r;
                    if (!Lt8Ground(new Vector3(p.x, at.y + 60f, p.z), 200f, out var hit)) return $"no ground {r} m at {a} degrees";
                    float d = hit.point.y - centre.point.y;
                    if (Mathf.Abs(d) > 0.1f || hit.normal.y < 0.95f)
                        return $"uneven {r} m at {a} degrees ({hit.collider.name}, {d:0.00} m, normal {hit.normal.y:0.00})";
                }
            foreach (var c in Physics.OverlapCapsule(centre.point + Vector3.up * 0.65f, centre.point + Vector3.up * 1.6f, 0.5f, ~0, QueryTriggerInteraction.Ignore))
                if (!c.GetComponentInParent<PlayerCharacter>())
                    return $"in the way: {c.name} (top {c.bounds.max.y - centre.point.y:0.00} m over the ground, normal {centre.normal.y:0.00})";
            ground = centre.point;
            return null;
        }

        // Hip over the feet, feet on the ground, within "within" metres of the spot, and facing that way.
        private static void Lt8Stands(ModPlayer p, string what, Pm6Move move, Vector3 at, float? yaw, float within = 0.3f)
        {
            var ch = Pm6Character(p);
            var feet = ch.GetPlayerCharacterMovement().GetCenterFeetPosition();
            float hip = ch.GetHipRigidbody().position.y - feet.y;
            float off = new Vector2(feet.x - at.x, feet.z - at.z).magnitude;
            bool turned = !yaw.HasValue || Mathf.Abs(Mathf.DeltaAngle(Pm6Yaw(p), yaw.Value)) <= 10f;
            bool ok = move.Is(ModMoveStatus.Done) && move.Calls == 1 && ch.GetRagdollController().IsActiveRagdoll() && hip >= 0.35f
                && feet.y >= at.y - 0.1f && feet.y <= at.y + 0.1f && off <= within && turned;
            Check(what, ok,
                $"{move.Show}, hip {hip:0.00} m over the feet, feet {feet.y - at.y + 0.05f:0.00} m over the ground, {off:0.00} m off ({Lt8Offset(feet, at, yaw ?? Pm6Yaw(p))}), yaw {Pm6Yaw(p):0} want {yaw:0}");
            if (ok) return;
            foreach (var v in UnityEngine.Object.FindObjectsOfType<PlayerVehicle>().Where(v => Vector3.Distance(v.transform.position, feet) <= 8f))
            {
                var drive = v.GetComponentInChildren<PlayerVehicleMovement>(true);
                var body = drive ? drive.GetRigidbody() : null;
                Info($"{what}: vehicle near: {v.name} at {v.transform.position.ToString("F2")}, {(body ? body.velocity.magnitude.ToString("0.0") : "?")} m/s");
            }
        }

        // ================================================================== seats

        private sealed class Lt8Swap
        {
            internal ModVehicleMoveResult Result;
            internal int Calls;
            internal Action<ModVehicleMoveResult> Done => r => { Result = r; Calls++; };
            internal string Show => Result == null ? "no answer" : Result.ToString();
        }

        private Pm6Move Lt8Enter(ModPlayer p, GameObject vehicle, ModVehicleSeat seat)
        {
            var m = new Pm6Move();
            p.EnterVehicle(this, vehicle, seat, m.Done);
            return m;
        }

        private static ActionEnterExitInteract Lt8Door(GameObject v) =>
            v ? v.GetComponentInChildren<PlayerVehicle>(true)?.GetActionEnterExitInteract() : null;

        private static void Lt8Remove(GameObject go)
        {
            if (!go) return;
            var veh = go.GetComponentInChildren<PlayerVehicle>(true);
            if (veh) veh.DestroyGameObject();
            else UnityEngine.Object.Destroy(go);
        }

        private IEnumerator Lt8Spawn(object prefab, Vector3 at, List<GameObject> spawned, Action<GameObject> got, float yaw = 0f)
        {
            HawkNetworking.HawkNetworkBehaviour nb = null;
            yield return P5Spawn(prefab, at, x => nb = x, yaw);
            yield return Wait(2f);
            if (nb) { spawned.Add(nb.gameObject); got(nb.gameObject); }
        }

        private IEnumerator SeatChecks080()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || !p.Position.HasValue) { Check("seats: a local player on the authority", false); yield break; }
            Check("seats: ModVehicles is available", ModVehicles.Available);
            Check("seats: the game's ServerInformPlayerTransform is found",
                ModInterop.Method(typeof(PlayerController), "ServerInformPlayerTransform") != null);
            yield return Pm6Ready(p);
            var joined = new Outcome();
            yield return JoinLocalPlayer(joined);
            var spawned = new List<GameObject>();
            if (!joined.Ok) Skip("seats: every check", "no second local player");
            else yield return Lt8Seats(p, Net.LocalPlayers.First(x => !x.Equals(p)), spawned);
            foreach (var x in Net.LocalPlayers)
            {
                var pc = (PlayerController)x.GameController;
                LeaveSeat(pc);
            }
            yield return Wait(1f);
            foreach (var go in spawned) Lt8Remove(go);
            yield return DropJoinedPlayers();
        }

        private IEnumerator Lt8Seats(ModPlayer one, ModPlayer two, List<GameObject> spawned)
        {
            yield return Pm6Ready(two);
            var prefab = St5Cars.Select(P5Prefab).FirstOrDefault(x => x != null);
            if (prefab == null) { Skip("seats: every check", "no car prefab"); yield break; }
            var home = one.Position.Value;
            GameObject a = null, b = null, single = null;
            yield return Lt8Spawn(prefab, home + new Vector3(0f, 2f, 7f), spawned, x => a = x);
            yield return Lt8Spawn(prefab, home + new Vector3(7f, 2f, 7f), spawned, x => b = x);
            if (!a || !b || !Lt8Door(a)) { Check("seats: two cars spawn", false); yield break; }

            // ---- bad arguments ----
            Check("seats: EnterVehicle without a mod throws", Lt8Throws(() => one.EnterVehicle(null, a, ModVehicleSeat.Any)));
            Check("seats: EnterVehicle without a vehicle throws", Lt8Throws(() => one.EnterVehicle(this, null, ModVehicleSeat.Any)));
            Check("seats: MovePlayers without a mod throws", Lt8Throws(() => ModVehicles.MovePlayers(null, a, b)));
            Check("seats: MovePlayers without a vehicle throws",
                Lt8Throws(() => ModVehicles.MovePlayers(this, a, null)) && Lt8Throws(() => ModVehicles.MovePlayers(this, null, b)));
            Check("seats: MovePlayers into itself throws", Lt8Throws(() => ModVehicles.MovePlayers(this, a, a)));
            Check("seats: an unknown seat throws", Lt8Throws(() => one.EnterVehicle(this, a, (ModVehicleSeat)7)));

            // ---- refusals, answered before the call returns ----
            var cube = new GameObject("selftest not a vehicle");
            var none = Lt8Enter(one, cube, ModVehicleSeat.Any);
            Check("seats: not a vehicle is NotAVehicle", none.Is(ModMoveStatus.NotAVehicle) && none.Calls == 1, none.Show);
            UnityEngine.Object.Destroy(cube);
            yield return Frames(2);
            var gone = Lt8Enter(one, cube, ModVehicleSeat.Any);
            Check("seats: a destroyed object is VehicleGone", gone.Is(ModMoveStatus.VehicleGone), gone.Show);
            var first = Lt8Enter(one, a, ModVehicleSeat.Passenger);
            Check("seats: passenger with nobody driving is SeatRefused", first.Is(ModMoveStatus.SeatRefused) && one.IsSeated == false, first.Show);
            Lt8Door(a).SetLocked(true);
            var locked = Lt8Enter(one, a, ModVehicleSeat.Any);
            Lt8Door(a).SetLocked(false);
            Check("seats: a locked vehicle is SeatRefused", locked.Is(ModMoveStatus.SeatRefused) && one.IsSeated == false, locked.Show);

            // ---- driver, taken, passenger, already in it ----
            var drive = Lt8Enter(one, a, ModVehicleSeat.Driver);
            yield return Pm6Answer(drive, 10f);
            Check("seats: the driver's seat is Done, with the vehicle", drive.Is(ModMoveStatus.Done) && drive.Calls == 1 && drive.Result.Vehicle
                && one.IsSeated == true, drive.Show);
            if (!drive.Is(ModMoveStatus.Done)) yield break;
            a = drive.Result.Vehicle;   // the game may have made a copy
            if (!spawned.Contains(a)) spawned.Add(a);
            yield return Wait(1f);
            var taken = Lt8Enter(two, a, ModVehicleSeat.Driver);
            Check("seats: the driver's seat again is SeatTaken", taken.Is(ModMoveStatus.SeatTaken), taken.Show);
            var ride = Lt8Enter(two, a, ModVehicleSeat.Passenger);
            var busy = Pm6Teleport(two, home);
            Check("seats: a Teleport meanwhile is Busy", ride.Result == null && busy.Is(ModMoveStatus.Busy), busy.Show + "; " + ride.Show);
            yield return Pm6Answer(ride, 10f);
            Check("seats: a passenger is Done", ride.Is(ModMoveStatus.Done) && two.IsSeated == true && ride.Result.Vehicle == a, ride.Show);
            var again = Lt8Enter(one, a, ModVehicleSeat.Any);
            Check("seats: already in it is Done at once", again.Is(ModMoveStatus.Done) && again.Calls == 1 && again.Result.Vehicle == a, again.Show);
            yield return Wait(1f);

            // ---- both across ----
            var swap = new Lt8Swap();
            var old = a;
            ModVehicles.MovePlayers(this, a, b, swap.Done);
            yield return WaitFor(() => swap.Result != null, 10f);
            var now = swap.Result?.Vehicle;
            Check("seats: a swap takes both along", swap.Result?.Status == ModMoveStatus.Done && swap.Calls == 1 && swap.Result.Moved.Count == 2
                && swap.Result.LeftOut.Count == 0 && now && one.IsSeated == true && two.IsSeated == true, swap.Show);
            if (!now) yield break;
            if (!spawned.Contains(now)) spawned.Add(now);
            Check("seats: the driver still drives", Lt8Door(now).GetDriverController() == (PlayerController)one.GameController);
            Check("seats: the old vehicle is hidden", !old || !old.activeInHierarchy);
            yield return Wait(1.5f);
            Lt8Remove(old);
            yield return WaitFor(() => !old, 8f);   // the game hides it and destroys it 5 s later
            yield return Wait(0.5f);
            Check("seats: they still sit after the old one is deleted", !old && one.IsSeated == true && two.IsSeated == true, $"old gone {!old}");

            // ---- into a one-seater ----
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            var all = ModInterop.Items<AllVehiclesAssetReferences>(vm.allVehiclesAssetReferences).Where(x => x)
                .SelectMany(x => ModInterop.Items<VehicleAssetReference>(x.vehicleAssetReferences)).Where(x => x != null && x.prefab != null).ToList();
            for (int i = 0; i < all.Count && i < 25 && !single; i++)
            {
                GameObject made = null;
                yield return Lt8Spawn(all[i].prefab, home + new Vector3(-10f, 3f, 10f), spawned, x => made = x);
                if (Lt8Door(made) && Lt8Door(made).GetSeatCount() == 1) single = made;
                else { Lt8Remove(made); yield return Wait(0.5f); }
            }
            if (!single) Skip("seats: into a one-seater", "no vehicle with one seat found");
            else
            {
                var few = new Lt8Swap();
                var from = now;
                ModVehicles.MovePlayers(this, from, single, few.Done);
                yield return WaitFor(() => few.Result != null, 10f);
                now = few.Result?.Vehicle;
                if (now && !spawned.Contains(now)) spawned.Add(now);
                Check("seats: into a one-seater the other gets out", few.Result?.Status == ModMoveStatus.Done && few.Result.Moved.Count == 1
                    && few.Result.Moved[0].Equals(one) && few.Result.LeftOut.Count == 1 && few.Result.LeftOut[0].Equals(two)
                    && two.IsSeated == false && two.IsKnockedOut == false && one.IsSeated == true, few.Show);
            }

            LeaveSeat((PlayerController)one.GameController);
            yield return WaitFor(() => one.IsSeated == false, 5f);
            Check("seats: getting out works after a swap", one.IsSeated == false);

            yield return Lt8Map(one, two, spawned, prefab, home);
            yield return Lt8Fly(one, two, spawned, prefab, home);
        }

        // ---- a vehicle that goes on: MovePlayers with a speed, no key pressed ----

        private const string Lt8Plane = "401b180b1fd5d2244816f8c7f9c14c78";   // yellow_plane

        private IEnumerator Lt8SpawnPlane(Vector3 at, float yaw, List<GameObject> spawned, Action<GameObject> got)
        {
            var spawn = ModInterop.Method(typeof(NetworkPrefab), nameof(NetworkPrefab.SpawnNetworkPrefab),
                typeof(string), typeof(Action<HawkNetworking.HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            HawkNetworking.HawkNetworkBehaviour made = null;
            ModInterop.Call(spawn, null, Lt8Plane, (Action<HawkNetworking.HawkNetworkBehaviour>)(nb => made = nb), at, Quaternion.Euler(0f, yaw, 0f), null, false);
            yield return WaitFor(() => made, 20f);
            if (made) { spawned.Add(made.gameObject); got(made.gameObject); }
            yield return Wait(0.6f);   // as the call's text asks
        }

        // Entries in a vehicle's lock and keep-awake lists that are the toolkit's own (Mono: the key is its own object).
        private static int Lt8Ours(System.Collections.IEnumerable handles) =>
            handles.Cast<object>().Count(h => h != null && h.GetType().Assembly == typeof(ModVehicles).Assembly);

        private static int Lt8Locks(GameObject v) => Lt8Ours(StGame.Items(v.GetComponentInChildren<PlayerVehicleMovement>(true).lockMovementHandles));
        private static int Lt8Awake(GameObject v) => Lt8Ours(StGame.Items(v.GetComponentInChildren<PlayerVehicle>(true).isNotAllowedOptimizationHandles));
        private static Vector3 Lt8Velocity(GameObject v) => v.GetComponentInChildren<PlayerVehicleMovement>(true).GetRigidbody().velocity;
        private static bool Lt8Awoke(ModPlayer p) => p.IsSeated == true && p.IsKnockedOut == false;

        private static int Lt8AllLocks(GameObject v) =>
            StGame.Items(v.GetComponentInChildren<PlayerVehicleMovement>(true).lockMovementHandles).Count(h => h != null);

        private sealed class Lt8Found
        {
            internal bool Ok;
            internal Vector3 Back;
            internal float Yaw;
        }

        // A flat, clear lane: 60 m long and 14 m wide, from Back towards Yaw. Cars spawned at a fixed place may stand before something.
        // Probe V2's site first, then round home. A lane over 100 m away is only taken after a look with the player there.
        private IEnumerator Lt8Lane(ModPlayer p, Vector3 home, Lt8Found found)
        {
            var proven = new Vector3(588.858f, 6.995f, 135.149f);
            yield return Lt8Look(p, home, proven, 67.5f, "V2's site", found);
            if (found.Ok) yield break;
            int noGround = 0, uneven = 0, blocked = 0;
            for (int distance = 0; distance <= 400; distance += 20)
            {
                yield return null;
                for (int i = 0; i < 16; i++)
                {
                    float yaw = i * 22.5f;
                    var place = home + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * distance;
                    var why = Lt8LaneAt(new Vector3(place.x, home.y, place.z), yaw, out var back);
                    if (why == null)
                    {
                        yield return Lt8Look(p, home, back, yaw, $"{distance} m round home", found);
                        if (found.Ok) yield break;
                    }
                    else if (why == "no ground") noGround++;
                    else if (why.StartsWith("uneven")) uneven++;
                    else blocked++;
                }
            }
            Info($"speed: no lane round home: {noGround} without ground, {uneven} uneven, {blocked} blocked");
        }

        private IEnumerator Lt8Look(ModPlayer p, Vector3 home, Vector3 at, float yaw, string what, Lt8Found found)
        {
            bool far = Vector3.Distance(home, at) > 100f;
            var turn = Quaternion.Euler(0f, yaw, 0f);
            if (far)
            {
                // The player goes first, so that the area is loaded; beside the lane's start.
                yield return Pm6Answer(Pm6Teleport(p, at - turn * Vector3.right * 6f + Vector3.up * 0.3f), 20f);
                yield return Wait(4f);
            }
            var why = Lt8LaneAt(at, yaw, out var back);
            if (why == null) { found.Ok = true; found.Back = back; found.Yaw = yaw; yield break; }
            Info($"speed: {what} ({at.x:0.0}, {at.y:0.0}, {at.z:0.0}), yaw {yaw:0.0}: {why}");
            if (far)
            {
                yield return Pm6Answer(Pm6Teleport(p, home), 20f);
                yield return Wait(3f);
            }
        }

        // Null when the lane whose back middle is under "at" is flat (within 0.6 m) and nothing stands at a car's height on it.
        private static string Lt8LaneAt(Vector3 at, float yaw, out Vector3 back)
        {
            back = default;
            var turn = Quaternion.Euler(0f, yaw, 0f);
            Vector3 f = turn * Vector3.forward, right = turn * Vector3.right;
            if (!Lt8Ground(at + Vector3.up * 60f, 200f, out var b)) return "no ground";
            for (int along = 0; along <= 60; along += 2)
                for (int across = -7; across <= 7; across += 2)
                {
                    var p = b.point + f * along + right * across;
                    if (!Lt8Ground(new Vector3(p.x, b.point.y + 40f, p.z), 60f, out var hit)
                        || Mathf.Abs(hit.point.y - b.point.y) > 0.6f || hit.normal.y < 0.95f)
                        return $"uneven at {along} m, {across} m across ({(hit.collider ? hit.collider.name : "nothing")}, "
                            + $"{(hit.collider ? hit.point.y - b.point.y : 0f):0.00} m, normal {hit.normal.y:0.00})";
                }
            var there = Lt8InWay(b.point + f * 30f + Vector3.up * 2.6f, turn);
            if (there != null) return "blocked by " + there;
            back = b.point;
            return null;
        }

        // The first thing under a point that isn't a trigger or a player.
        private static bool Lt8Ground(Vector3 from, float length, out RaycastHit first)
        {
            first = default;
            float near = float.MaxValue;
            foreach (var h in Physics.RaycastAll(from, Vector3.down, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (h.distance < near && !h.collider.GetComponentInParent<PlayerCharacter>()) { near = h.distance; first = h; }
            return near < float.MaxValue;
        }

        private static string Lt8InWay(Vector3 centre, Quaternion turn)
        {
            foreach (var c in Physics.OverlapBox(centre, new Vector3(7f, 2f, 30f), turn, ~0, QueryTriggerInteraction.Collide))
                if (c.isTrigger ? c.GetComponentInParent<Water>() : !c.GetComponentInParent<PlayerCharacter>()) return c.name;
            return null;
        }

        private sealed class Lt8Rolled
        {
            internal float Speed0, Speed01, Speed05, Speed1, Half, Full, Brake, PedalLow, PedalHigh;
            internal bool Pedal, Handbrake;
            internal int Locks;
            internal string Near = "";
            internal string Show => $"speed {Speed0:0.0} at first, {Speed01:0.0} at 0.1 s, {Speed05:0.0} at 0.5 s, {Speed1:0.0} at 1 s; "
                + $"{Half:0.0} m at 0.5 s, {Full:0.0} m at 1 s; highest brake {Brake:0}, pedal "
                + (Pedal ? $"{PedalLow:0.00} to {PedalHigh:0.00}" : "not read") + $", hand brake {Handbrake}, most locks {Locks}{Near}";
        }

        // Watches a car roll every frame: what tells a wall, a lock, a brake and a pedal apart.
        private IEnumerator Lt8Roll(GameObject v, float seconds, Lt8Rolled r)
        {
            var from = v.transform.position;
            var input = v.GetComponentInChildren<PlayerVehicleRoadInput>(true);
            float began = Time.time;
            bool first = true, at01 = false, at05 = false;
            while (true)
            {
                float t = Time.time - began, metres = Vector3.Distance(v.transform.position, from), speed = Lt8Velocity(v).magnitude;
                if (first) { r.Speed0 = speed; first = false; }
                if (!at01 && t >= 0.1f) { r.Speed01 = speed; at01 = true; }
                if (!at05 && t >= 0.5f) { r.Speed05 = speed; r.Half = metres; at05 = true; }
                if (t > 0.1f && speed > 1f)
                    foreach (var wheel in v.GetComponentsInChildren<WheelCollider>()) r.Brake = Mathf.Max(r.Brake, wheel.brakeTorque);
                if (input)
                {
                    var latest = input.GetLatestInput();
                    r.PedalLow = r.Pedal ? Mathf.Min(r.PedalLow, latest.acceleration) : latest.acceleration;
                    r.PedalHigh = r.Pedal ? Mathf.Max(r.PedalHigh, latest.acceleration) : latest.acceleration;
                    r.Pedal = true;
                    r.Handbrake |= latest.bHandbrake;
                }
                r.Locks = Mathf.Max(r.Locks, Lt8AllLocks(v));
                if (t >= seconds) { r.Speed1 = speed; r.Full = metres; break; }
                yield return null;
            }
            if (r.Speed1 >= 1f) yield break;
            var names = new List<string>();
            foreach (var c in Physics.OverlapBox(v.transform.position + Vector3.up, new Vector3(1.8f, 1f, 3.2f), v.transform.rotation, ~0,
                QueryTriggerInteraction.Ignore))
                if (names.Count < 5 && !c.transform.IsChildOf(v.transform) && !c.GetComponentInParent<PlayerCharacter>()) names.Add(c.name);
            r.Near = "; stopped, next to it: " + (names.Count == 0 ? "nothing" : string.Join(", ", names.ToArray()));
        }

        private IEnumerator Lt8Fly(ModPlayer one, ModPlayer two, List<GameObject> spawned, object prefab, Vector3 home)
        {
            foreach (var x in new[] { one, two }) LeaveSeat((PlayerController)x.GameController);
            yield return Wait(1f);
            yield return Pm6Ready(one);
            GameObject start = null, car = null, landing = null, plane = null;
            var found = new Lt8Found();
            yield return Lt8Lane(one, home, found);
            if (!found.Ok) { Check("speed: a flat, clear lane near the start", false); yield break; }
            var back = found.Back;
            float lane = found.Yaw;
            // With a lane far off, the planes go over it, where the area is loaded.
            var over = Vector3.Distance(home, back) > 100f ? back : home;
            var turn = Quaternion.Euler(0f, lane, 0f);
            var middle = back + turn * Vector3.forward * 6f + Vector3.up;
            var right = turn * Vector3.right * 4f;
            Info($"speed: lane from ({back.x:0.0}, {back.y:0.0}, {back.z:0.0}), yaw {lane:0.0}, {Vector3.Distance(home, back):0} m from the start");
            yield return Lt8Spawn(prefab, middle - right, spawned, x => start = x, lane);
            yield return Lt8Spawn(prefab, middle, spawned, x => car = x, lane);
            yield return Lt8Spawn(prefab, middle + right, spawned, x => landing = x, lane);
            if (!start || !car || !landing) { Check("speed: three cars spawn", false); yield break; }
            var inside = Lt8Enter(one, start, ModVehicleSeat.Driver);
            yield return Pm6Answer(inside, 10f);
            if (!inside.Is(ModMoveStatus.Done)) { Check("speed: the driver gets in first", false, inside.Show); yield break; }
            yield return Wait(1f);

            var bad = new Lt8Swap();
            Check("speed: a negative speed throws", Lt8Throws(() => ModVehicles.MovePlayers(this, start, car, -1f, bad.Done)));
            Check("speed: a speed that isn't a number throws", Lt8Throws(() => ModVehicles.MovePlayers(this, start, car, float.NaN, bad.Done)));
            Check("speed: the refused calls changed nothing", bad.Calls == 0 && one.IsSeated == true && Lt8Drives(start, one));

            float want = Mathf.Repeat(car.transform.eulerAngles.y + 180f, 360f);
            yield return Lt8SpawnPlane(over + Vector3.up * 200f, want, spawned, x => plane = x);
            if (!plane) { Check("speed: the plane spawns", false); yield break; }

            // ---- a car at 25 m/s ----
            var drive = new Lt8Swap();
            ModVehicles.MovePlayers(this, start, car, 25f, drive.Done);
            yield return WaitFor(() => drive.Result != null, 5f);
            var rolled = new Lt8Rolled();
            yield return Lt8Roll(car, 1f, rolled);
            Info("speed: car at 25 m/s: " + rolled.Show);
            Check("speed: a car given 25 m/s goes on with the driver in it",
                drive.Result?.Status == ModMoveStatus.Done && drive.Calls == 1 && rolled.Half > 8f && rolled.Brake == 0f && Lt8Awoke(one)
                && Lt8Drives(car, one), $"{drive.Show}, {rolled.Half:0.0} m in 0.5 s, highest brake {rolled.Brake:0}");

            // ---- into a plane, its nose turned round ----
            bool mono = Type.GetType("Mono.Runtime") != null;
            var fly = new Lt8Swap();
            float called = Time.unscaledTime, answered = 0f, nose = plane.transform.eulerAngles.y;
            ModVehicles.MovePlayers(this, car, plane, 50f, r => { answered = Time.unscaledTime; fly.Done(r); });
            if (mono) Check("speed: the plane is held once and kept awake once", Lt8Locks(plane) == 1 && Lt8Awake(plane) == 1,
                $"locks {Lt8Locks(plane)}, awake {Lt8Awake(plane)}");
            yield return WaitFor(() => fly.Result != null, 5f);
            var at = plane.transform.position;
            yield return Wait(3f);
            var went = plane.transform.position - at;
            float flown = went.magnitude, lost = -went.y, speed = Lt8Velocity(plane).magnitude;
            float off = Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(went.x, went.z) * Mathf.Rad2Deg, nose));
            string numbers = $"answer after {answered - called:0.00} s, {flown:0} m in 3 s, {off:0.0} degrees off the nose, {lost:0} m lower, {speed:0.0} m/s";
            Info("speed: plane: " + numbers);
            Check("speed: the plane flies on with no key pressed", fly.Result?.Status == ModMoveStatus.Done && fly.Calls == 1 && answered - called <= 1.2f
                && flown > 100f && off <= 15f && Lt8Awoke(one) && Lt8Drives(plane, one), fly.Show + ", " + numbers);
            Check("speed: nothing of the toolkit's is left on the plane", Lt8Locks(plane) == 0 && Lt8Awake(plane) == 0,
                $"locks {Lt8Locks(plane)}, awake {Lt8Awake(plane)}, all locks {Lt8AllLocks(plane)}");

            // ---- out of the flying plane into a car ----
            var land = new Lt8Swap();
            ModVehicles.MovePlayers(this, plane, landing, 15f, land.Done);
            yield return WaitFor(() => land.Result != null, 5f);
            var drove = new Lt8Rolled();
            yield return Lt8Roll(landing, 1f, drove);
            Info("speed: car at 15 m/s after the plane: " + drove.Show);
            Check("speed: from the flying plane into a car at 15 m/s",
                land.Result?.Status == ModMoveStatus.Done && land.Calls == 1 && drove.Full > 10f && drove.Brake == 0f && Lt8Awoke(one)
                && Lt8Drives(landing, one), $"{land.Show}, {drove.Full:0.0} m in 1 s, highest brake {drove.Brake:0}");

            // ---- a vehicle deleted while it is held ----
            GameObject doomed = null;
            yield return Lt8SpawnPlane(over + new Vector3(30f, 200f, 0f), 0f, spawned, x => doomed = x);
            if (!doomed) { Check("speed: a second plane spawns", false); yield break; }
            var gone = new Lt8Swap();
            var again = false;
            var busyThen = false;
            ModVehicles.MovePlayers(this, landing, doomed, 50f, r =>
            {
                gone.Done(r);
                busyThen = Pm6Teleport(one, home).Is(ModMoveStatus.Busy);   // Busy answers at once
                again = true;
            });
            yield return null;
            Lt8Remove(doomed);
            yield return Wait(4f);
            Check("speed: a plane deleted right after the change answers once, not Done",
                gone.Calls == 1 && gone.Result.Status != ModMoveStatus.Done, $"{gone.Show}, {gone.Calls} answers");
            Check("speed: a Teleport asked from that answer isn't Busy", again && !busyThen, $"answered {again}, Busy {busyThen}");
            LeaveSeat((PlayerController)one.GameController);
            yield return Wait(1f);
            yield return Pm6Ready(one);
            yield return Pm6Answer(Pm6Teleport(one, home), 10f);
        }

        // Vehicles of the map that the game replaces with a copy when someone gets in. Without one the run proves nothing here.
        private IEnumerator Lt8Map(ModPlayer one, ModPlayer two, List<GameObject> spawned, object prefab, Vector3 home)
        {
            var parked = UnityEngine.Object.FindObjectsOfType<PlayerVehicle>()
                .Where(v => !spawned.Contains(v.gameObject) && v.GetWorldDynamicObject() && v.GetWorldDynamicObject().IsAllowedToBeReplaced()
                    && v.GetActionEnterExitInteract() && v.GetActionEnterExitInteract().GetControllersInVehicleCount() == 0
                    && v.GetActionEnterExitInteract().GetSeatCount() > 0)
                .OrderBy(v => Vector3.Distance(v.transform.position, home)).ToList();
            var first = parked.FirstOrDefault();
            var second = parked.Skip(1).FirstOrDefault(v => v.GetActionEnterExitInteract().GetSeatCount() >= 2);
            Check("seats: two parked vehicles of the map the game will replace are loaded", first && second,
                parked.Count + " found: " + string.Join(", ", parked.Take(6).Select(v =>
                    v.name + " " + Vector3.Distance(v.transform.position, home).ToString("0") + " m " + v.GetActionEnterExitInteract().GetSeatCount() + " seats").ToArray()));
            if (!first) yield break;

            yield return Pm6Ready(one);
            var asked = first.gameObject;
            var map = Lt8Enter(one, asked, ModVehicleSeat.Any);
            yield return Pm6Answer(map, 25f);
            var copy = map.Result?.Vehicle;
            if (copy && !spawned.Contains(copy)) spawned.Add(copy);
            Check("seats: a parked vehicle of the map is Done, with the game's copy of it",
                map.Is(ModMoveStatus.Done) && copy && copy != asked && !Lt8Original(copy), $"{map.Show}; copy {(copy ? copy.name : "none")}, same object {copy == asked}");
            yield return WaitFor(() => !asked || !asked.activeInHierarchy, 8f);
            Check("seats: the vehicle that was asked for is gone or hidden", !asked || !asked.activeInHierarchy);
            yield return Wait(2f);
            Check("seats: they still drive the copy 2 s later", Lt8Drives(copy, one) && one.IsSeated == true, $"seated {one.IsSeated}");
            LeaveSeat((PlayerController)one.GameController);
            yield return WaitFor(() => one.IsSeated == false, 5f);

            if (!second) yield break;
            yield return Pm6Ready(one);
            yield return Pm6Ready(two);
            var both = second.gameObject;
            var driver = Lt8Enter(one, both, ModVehicleSeat.Driver);
            var rider = Lt8Enter(two, both, ModVehicleSeat.Any);
            yield return Pm6Answer(driver, 25f);
            yield return Pm6Answer(rider, 25f);
            var shared = driver.Result?.Vehicle;
            if (shared && !spawned.Contains(shared)) spawned.Add(shared);
            yield return Wait(2f);
            Check("seats: two into one parked vehicle in one frame are both in the copy, the first driving",
                driver.Is(ModMoveStatus.Done) && rider.Is(ModMoveStatus.Done) && shared && shared != both && rider.Result.Vehicle == shared
                && Lt8Drives(shared, one) && one.IsSeated == true && two.IsSeated == true, driver.Show + "; " + rider.Show);
            if (!shared) yield break;

            GameObject own = null;
            yield return Lt8Spawn(prefab, home + new Vector3(14f, 2f, 7f), spawned, x => own = x);
            if (!own) { Check("seats: a car of our own spawns", false); yield break; }
            var away = new Lt8Swap();
            ModVehicles.MovePlayers(this, shared, own, away.Done);
            yield return WaitFor(() => away.Result != null, 10f);
            yield return Wait(1f);
            Check("seats: from the map's copy into a car of our own", away.Result?.Status == ModMoveStatus.Done && away.Result.Moved.Count == 2
                && away.Result.Vehicle == own && Lt8Drives(own, one) && one.IsSeated == true && two.IsSeated == true, away.Show);
        }

        private static bool Lt8Original(GameObject v)
        {
            var dynamic = v.GetComponentInChildren<PlayerVehicle>(true)?.GetWorldDynamicObject();
            return dynamic && dynamic.IsOrignalObject();
        }

        private static bool Lt8Drives(GameObject v, ModPlayer p) =>
            Lt8Door(v) && Lt8Door(v).GetDriverController() == (PlayerController)p.GameController;

        // ================================================================== take

        private IEnumerator TakeChecks080()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !p.Money.HasValue) { Check("take: a local player with a balance", false); yield break; }
            int was = p.Money.Value;
            try
            {
                p.SetMoney(this, 50);
                yield return Frames(2);
                ModMoneyResult r = null;
                int calls = 0;
                Action<ModMoneyResult> done = x => { r = x; calls++; };

                KitProbe.MoneyForceNoTake(true);   // that switch is about other PCs' players only
                bool can = p.CanTakeMoney;
                KitProbe.MoneyForceNoTake(false);
                Check("take: CanTakeMoney is true for this PC's player", can && p.CanTakeMoney);

                p.TakeMoney(this, 51, done);
                Check("take: one too many takes nothing, answered before the call returns",
                    calls == 1 && r.Status == ModMoneyStatus.NotEnough && r.Before == 50 && r.After == 50 && r.Reason != null && p.Money == 50,
                    $"{r}, {p.Money}, {calls} calls");

                p.TakeMoney(this, 50, done);
                Check("take: the exact balance is taken", calls == 2 && r.Status == ModMoneyStatus.Done && r.Before == 50 && r.After == 0
                    && r.Outcome == ModMoneyOutcome.Applied && r.Reason == null && p.Money == 0, $"{r}, {p.Money}");

                p.SetMoney(this, 50);
                ModMoneyResult first = null, second = null;
                p.TakeMoney(this, 50, x => first = x);
                p.TakeMoney(this, 50, x => second = x);
                Check("take: of two at once on money for one, the second gets NotEnough",
                    first?.Status == ModMoneyStatus.Done && second?.Status == ModMoneyStatus.NotEnough && p.Money == 0, $"{first}; {second}, {p.Money}");

                Check("take: 0 throws", Lt8Throws(() => p.TakeMoney(this, 0, done)));
                Check("take: a negative amount throws", Lt8Throws(() => p.TakeMoney(this, -5, done)));
                Check("take: no mod throws", Lt8Throws(() => p.TakeMoney(null, 5, done)));
                Check("take: no done throws", Lt8Throws(() => p.TakeMoney(this, 5, null)));
                Check("take: the refused calls didn't answer", calls == 2, calls + " calls");
            }
            finally { p.SetMoney(this, was); }
        }

        private static bool Lt8Throws(Action call)
        {
            try { call(); return false; }
            catch (ArgumentException) { return true; }
        }
    }
}
