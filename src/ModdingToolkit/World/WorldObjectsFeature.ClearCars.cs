using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// A vehicle in the way of something put back is moved to the nearest free ground (<see cref="CarSpot"/>), with its driver,
    /// passengers and trailer. Physics can't do it: the car is pushed down and both ways at once, or shot off.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        private const float Lift = 0.05f, Further = 0.5f, RayOver = 1f, RayLong = 3f, Taken = 0.01f;
        private const float Unpinned = 3f, Retry = 1f;
        private const double Budget = 25.0;   // ms a frame

        /// <summary>A vehicle that was in the way, with what moves along, until it has a place or is out on its own.</summary>
        private sealed class CarJob
        {
            internal PlayerVehicle Vehicle;
            internal List<PlayerVehicle> Vehicles;
            internal List<PlayerCharacter> Riders;
            internal Vector3 BackMin, BackMax;
            internal int Pass, Step;   // where the search goes on
            internal float Next;       // not before this time
            internal bool Stuck, Told;
        }

        private static readonly List<CarJob> Cars = new List<CarJob>();
        private static readonly List<(PlayerVehicle vehicle, float until)> Loose = new List<(PlayerVehicle, float)>();
        private static Vector2[] carSteps;
        private static bool noVehicleList;

        private static void ClearCars(List<Collider> back)
        {
            if (back.Count == 0 || Pushed.Count == 0) return;
            var box = Around(back);
            var watch = Stopwatch.StartNew();
            var found = new List<PlayerVehicle>();
            foreach (var body in Pushed)
            {
                var vehicle = body == null ? null : body.GetComponentInParent<PlayerVehicle>();
                if (vehicle != null && !found.Any(v => v == vehicle)) found.Add(vehicle);
            }
            foreach (var vehicle in found)
            {
                try
                {
                    // One that was itself put back, or already went with another.
                    if (back.Any(c => c != null && c.transform.IsChildOf(vehicle.transform))) continue;
                    if (!Pushed.Any(b => b != null && b.transform.IsChildOf(vehicle.transform))) continue;
                    var job = new CarJob { Vehicle = vehicle, BackMin = box.min, BackMax = box.max };
                    Gather(job);
                    var bodies = BodiesOf(job);
                    foreach (var b in bodies) Pushed.Remove(b);
                    if (Claimed(job, bodies)) continue;
                    Cars.RemoveAll(j => j.Vehicles.Any(v => job.Vehicles.Any(x => x == v)));
                    Cars.Add(job);
                    TryPlace(job, watch);
                }
                catch (Exception e)
                {
                    Error("moving a vehicle clear failed: " + e);
                    Cars.RemoveAll(j => j.Vehicle == vehicle);
                    foreach (var b in vehicle.GetComponentsInChildren<Rigidbody>()) Pushed.Add(b);
                }
            }
        }

        private static void PumpCars()
        {
            float now = Time.realtimeSinceStartup;
            for (int i = Loose.Count - 1; i >= 0; i--)
            {
                var (vehicle, until) = Loose[i];
                if (vehicle != null && now < until) continue;
                Loose.RemoveAt(i);
                if (vehicle != null) vehicle.RemoveNotAllowedOptimizationHandle(vehicle.gameObject);
            }
            if (Cars.Count == 0) return;
            var watch = Stopwatch.StartNew();
            foreach (var job in Cars.ToList())
            {
                if (watch.Elapsed.TotalMilliseconds >= Budget) break;
                if (now < job.Next) continue;
                try
                {
                    if (job.Vehicle == null) { Cars.Remove(job); continue; }
                    job.Vehicles.RemoveAll(v => v == null);
                    job.Riders.RemoveAll(c => c == null);
                    if (job.Stuck && job.Step == 0 && job.Pass == 0)
                    {
                        Gather(job);
                        // Driven or pushed out by now: nothing to do.
                        if (!InSomething(job)) { Cars.Remove(job); continue; }
                    }
                    if (Claimed(job, BodiesOf(job))) { Cars.Remove(job); continue; }
                    TryPlace(job, watch);
                }
                catch (Exception e)
                {
                    Error("moving a vehicle clear failed: " + e);
                    Cars.Remove(job);
                }
            }
        }

        private static bool Waits(Rigidbody body) =>
            body != null && Cars.Any(j => j.Vehicles.Any(v => v != null && body.transform.IsChildOf(v.transform))
                || j.Riders.Any(c => c != null && body.transform.IsChildOf(c.transform)));

        /// <summary>The vehicle, whatever hangs on it both ways, and everyone sitting in any of them.</summary>
        private static void Gather(CarJob job)
        {
            job.Vehicles = new List<PlayerVehicle> { job.Vehicle };
            var all = AllVehicles();
            for (int i = 0; i < job.Vehicles.Count; i++)
            {
                var vehicle = job.Vehicles[i];
                foreach (var other in Pulled(vehicle).Concat(all.Where(v => v != null && Pulled(v).Any(x => x == vehicle))))
                    if (!job.Vehicles.Any(v => v == other)) job.Vehicles.Add(other);
            }
            job.Riders = new List<PlayerCharacter>();
            foreach (var seat in job.Vehicles.SelectMany(v => v.GetComponentsInChildren<PlayerSeat>(true)))
            {
                var sitter = seat == null ? null : seat.GetOccupier();
                var character = sitter == null ? null : sitter.GetPlayerCharacter();
                if (character != null && !job.Riders.Any(c => c == character)) job.Riders.Add(character);
            }
        }

        private static IEnumerable<PlayerVehicle> Pulled(PlayerVehicle vehicle)
        {
            foreach (var connector in vehicle.GetComponentsInChildren<PlayerVehicleTrailerConnector>(true))
            {
                var other = connector == null ? null : connector.GetConnectedVehicle();
                if (other != null) yield return other;
            }
        }

        private static List<PlayerVehicle> AllVehicles()
        {
            var all = new List<PlayerVehicle>();
            if (noVehicleList) return all;
            try { ReadVehicles(all); }
            catch (Exception e) { noVehicleList = true; Warn("the game's list of vehicles can't be read: " + e.Message); }
            return all;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadVehicles(List<PlayerVehicle> into)
        {
            if (!UnitySingleton<VehicleManager>.InstanceExists) return;
            var list = UnitySingleton<VehicleManager>.Instance.GetVehicles();
            for (int i = 0; list != null && i < list.Count; i++) into.Add(list[i]);
        }

        private static List<Rigidbody> BodiesOf(CarJob job) =>
            job.Vehicles.SelectMany(v => v.GetComponentsInChildren<Rigidbody>(true))
                .Concat(job.Riders.SelectMany(c => c.GetComponentsInChildren<Rigidbody>(true))).Where(b => b != null).Distinct().ToList();

        // Another mod's (ModPhysics): the car, its driver and trailer all stay.
        private static bool Claimed(CarJob job, List<Rigidbody> bodies)
        {
            foreach (var body in bodies)
                if (PhysicsFeature.IsClaimed(body, out var holder, out var reason))
                {
                    ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}{job.Vehicle.name} in what came back stays: {Callbacks.Name(holder)} holds it ('{reason}')");
                    return true;
                }
            return false;
        }

        private static Bounds Around(IReadOnlyList<Collider> colliders)
        {
            var box = colliders[0].bounds;
            foreach (var c in colliders) box.Encapsulate(c.bounds);
            return box;
        }

        /// <summary>The bottom of the solid colliders, or of the wheels, which aren't among them.</summary>
        private static float Lowest(PlayerVehicle vehicle, List<Collider> solid)
        {
            float low = Around(solid).min.y;
            foreach (var w in vehicle.GetComponentsInChildren<WheelCollider>())
                if (w != null) low = Mathf.Min(low, w.transform.TransformPoint(w.center).y - w.radius * Mathf.Abs(w.transform.lossyScale.y));
            return low;
        }

        // Alone and empty, a vehicle is set upright; a group keeps its shape.
        private static Quaternion Turn(CarJob job) =>
            job.Vehicles.Count == 1 && job.Riders.Count == 0
                ? Quaternion.Euler(0f, job.Vehicle.transform.rotation.eulerAngles.y, 0f) * Quaternion.Inverse(job.Vehicle.transform.rotation)
                : Quaternion.identity;

        private static void Place(List<Rigidbody> bodies, List<(Vector3 at, Quaternion rotation)> from, Vector3 pivot, Quaternion turn, Vector3 shift)
        {
            // Parents come first in the list, and each gets its own place, so nothing is moved twice.
            for (int i = 0; i < bodies.Count; i++)
            {
                var at = turn * (from[i].at - pivot) + pivot + shift;
                var rotation = turn * from[i].rotation;
                bodies[i].transform.SetPositionAndRotation(at, rotation);
                bodies[i].position = at;
                bodies[i].rotation = rotation;
            }
            Physics.SyncTransforms();
        }

        /// <summary>Goes on with the search until it has a place, has tried them all, or the frame's time is up.</summary>
        private static void TryPlace(CarJob job, Stopwatch watch)
        {
            var bodies = BodiesOf(job);
            var from = bodies.Select(b => (b.transform.position, b.transform.rotation)).ToList();
            var pivot = job.Vehicle.transform.position;
            var turn = Turn(job);
            var shift = default(Vector3);
            bool found = false, late = false;
            if (turn != Quaternion.identity) Place(bodies, from, pivot, turn, Vector3.zero);
            try
            {
                var solid = job.Vehicles.Select(v => Solid(v.gameObject)).ToList();
                var own = solid.SelectMany(s => s).Concat(job.Riders.SelectMany(c => Solid(c.gameObject))).ToList();
                if (solid.All(s => s.Count > 0))
                {
                    var lowest = job.Vehicles.Select((v, i) => Lowest(v, solid[i])).ToList();
                    var floats = job.Vehicles.Select((v, i) => Floats(v, lowest[i])).ToList();
                    var all = Around(solid.SelectMany(s => s).ToList());
                    var half = new Vector2(all.extents.x, all.extents.z);
                    var steps = carSteps ?? (carSteps = CarSpot.Steps().ToArray());
                    for (; job.Pass < 2 && !found; job.Pass++, job.Step = 0)
                    {
                        for (; job.Step < steps.Length; job.Step++)
                        {
                            if (watch.Elapsed.TotalMilliseconds >= Budget) { late = true; break; }
                            var step = steps[job.Step];
                            bool outside = CarSpot.Outside(new Vector2(all.center.x + step.x, all.center.z + step.y), half,
                                new Vector2(job.BackMin.x, job.BackMin.z), new Vector2(job.BackMax.x, job.BackMax.z));
                            if (outside != (job.Pass == 0)) continue;   // the second pass has the rest
                            if (!Good(job, solid, own, lowest, floats, step, out shift)) continue;
                            found = true;
                            break;
                        }
                        if (found || late) break;
                    }
                }
            }
            finally
            {
                if (turn != Quaternion.identity) Place(bodies, from, pivot, Quaternion.identity, Vector3.zero);
            }

            if (found)
            {
                var was = job.Vehicle.transform.position;
                Place(bodies, from, pivot, turn, shift);
                Halt(bodies);
                foreach (var vehicle in job.Vehicles)
                {
                    // Its game object as the handle: settling uses the vehicle itself, and one mustn't take off the other's.
                    vehicle.AddNotAllowedOptimizationHandle(vehicle.gameObject);
                    Loose.RemoveAll(l => l.vehicle == vehicle);
                    Loose.Add((vehicle, Time.realtimeSinceStartup + Unpinned));
                }
                Cars.Remove(job);
                ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}moved {job.Vehicle.name} clear of what came back: {was.ToString("F2")} to {job.Vehicle.transform.position.ToString("F2")}");
                return;
            }
            // Slow for as long as it has no place.
            foreach (var b in bodies) Slow(b);
            if (late) return;
            if (!job.Stuck) Halt(bodies);
            job.Stuck = true;
            job.Pass = job.Step = 0;
            job.Next = Time.realtimeSinceStartup + Retry;
            if (job.Told) return;
            job.Told = true;
            ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}no free ground for {job.Vehicle.name} in what came back: it stays at {job.Vehicle.transform.position.ToString("F2")}");
        }

        private static void Halt(List<Rigidbody> bodies)
        {
            foreach (var b in bodies)
            {
                if (!b.isKinematic)
                {
                    b.velocity = Vector3.zero;
                    b.angularVelocity = Vector3.zero;
                }
                b.WakeUp();
            }
        }

        private static bool Floats(PlayerVehicle vehicle, float lowest)
        {
            if (vehicle.GetComponentInChildren<PlayerVehicleSeaMovement>(true) == null) return false;
            var at = vehicle.transform.position;
            return DeepWater.Over(new Vector3(at.x, lowest, at.z)) > 0f;
        }

        /// <summary>Whether the group stands at this step: ground or water under each vehicle, a loaded square, nothing there.</summary>
        private static bool Good(CarJob job, List<List<Collider>> solid, List<Collider> own, List<float> lowest, List<bool> floats,
            Vector2 step, out Vector3 shift)
        {
            var along = new Vector3(step.x, 0f, step.y);
            shift = default;
            if (AreaAt(job.Vehicle.transform.position + along) == null) return false;
            float up = float.MinValue;
            for (int i = 0; i < job.Vehicles.Count; i++)
            {
                var box = Around(solid[i]);
                float x = box.extents.x + Further, z = box.extents.z + Further;
                var ground = new float?[5];
                var water = new float[5];
                for (int p = 0; p < 5; p++)
                {
                    var at = box.center + along + (p == 0 ? Vector3.zero : new Vector3(p <= 2 ? x : -x, 0f, p % 2 == 1 ? z : -z));
                    at.y = lowest[i] + RayOver;
                    ground[p] = GroundAt(at, own);
                    at.y = ground[p] ?? at.y - RayLong;
                    water[p] = DeepWater.Over(at);
                }
                if (!CarSpot.Stands(ground, water, lowest[i], floats[i], out float top)) return false;
                up = Mathf.Max(up, top + Lift - lowest[i]);
            }
            shift = along + Vector3.up * up;
            foreach (var mine in solid.SelectMany(s => s))
                if (Overlaps(mine, shift, own, Taken)) return false;
            return true;
        }

        // What holds a car: nothing that moves, nobody, no other car.
        private static float? GroundAt(Vector3 from, List<Collider> own)
        {
            ReadScanMask();
            int n = GameArrays.RaycastNonAlloc(new Ray(from, Vector3.down), Hits, RayLong, scanMask & ~(1 << 2), QueryTriggerInteraction.Ignore);
            float? highest = null;
            for (int i = 0; i < n; i++)
            {
                var c = Hits[i].collider;
                if (c == null || own.Any(o => o == c) || c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                if (c.GetComponentInParent<PlayerCharacter>() != null || c.GetComponentInParent<PlayerVehicle>() != null) continue;
                if (highest == null || Hits[i].point.y > highest.Value) highest = Hits[i].point.y;
            }
            return highest;
        }

        private static bool Overlaps(Collider mine, Vector3 shift, List<Collider> own, float more)
        {
            var box = mine.bounds;
            foreach (var c in Physics.OverlapBox(box.center + shift, box.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            {
                if (c == null || own.Any(o => o == c)) continue;
                if (Physics.ComputePenetration(mine, mine.transform.position + shift, mine.transform.rotation,
                        c, c.transform.position, c.transform.rotation, out _, out float depth) && depth > more) return true;
            }
            return false;
        }

        private static bool InSomething(CarJob job)
        {
            var own = job.Vehicles.SelectMany(v => Solid(v.gameObject)).Concat(job.Riders.SelectMany(c => Solid(c.gameObject))).ToList();
            return job.Vehicles.SelectMany(v => Solid(v.gameObject)).Any(mine => Overlaps(mine, Vector3.zero, own, Touching));
        }
    }
}
