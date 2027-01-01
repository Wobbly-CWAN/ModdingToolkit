using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HawkNetworking;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace ModdingToolkit
{
    /// <summary>
    /// Standing things (<see cref="ModWorldObjects.SpawnStanding"/>): a fourth kind of <see cref="Handle"/>. In the hand it's
    /// always a looks-only copy. Put down, a working one is the game's own object, made at once from the loaded prefab; any
    /// other stays the copy. Like a mod's own objects they aren't in <see cref="Handles"/>.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        internal sealed class Standing
        {
            internal string PrefabId;
            internal LoadedPrefab Loaded;
            internal GameObject Copy;   // while held, and for good when it doesn't work
            internal HawkNetworkBehaviour Real;   // a working one that's put down
            internal bool Works, FailureSaid;
            internal Action<GameObject> Prepare;
            internal int Key;   // the instance id it's under in Stands
            internal float OffSince = -1f;   // since when the real one is switched off
            internal bool Drives;   // a working vehicle
            internal Color? Tint, OwnTint;   // the vehicle paint; no OwnTint: it can't be painted
            internal PlayerSeat[] Seats;   // the real vehicle's, read when it was made
            internal Component Balloon;   // it has a lever and no seat
            internal PlayerVehicle Settling;   // holds our handle against being optimized
            internal int SettleFrame;
            internal float SettleBy, StillSince;
            internal Renderer[] Shown;   // put down with nothing solid: pointed at by the box round these
        }

        /// <summary>One handle for each prefab id, with a count of the things and requests that need it.</summary>
        internal sealed class LoadedPrefab
        {
            internal string Id;
            internal AsyncOperationHandle<GameObject> Handle;
            internal bool Have;
            internal int Uses;

            internal bool Done => !Have || Handle.IsDone;
            internal GameObject Prefab => Have && Handle.IsDone && Handle.Status == AsyncOperationStatus.Succeeded ? Handle.Result : null;
        }

        private sealed class StandRequest
        {
            internal ModWorldOrigin Origin;
            internal LoadedPrefab Loaded;
            internal bool Works, Drives;
            internal Action<GameObject> Prepare;
            internal Action<ModRespawnResult, ModWorldObject> Done;
            internal int Frame;
            internal float Deadline;
        }

        private static readonly Dictionary<int, Handle> Stands = new Dictionary<int, Handle>();   // by the object's instance id
        private static readonly HashSet<Handle> HeldStands = new HashSet<Handle>();
        private static readonly List<Handle> Boxed = new List<Handle>();   // the placed ones with Shown, for At
        private static readonly Dictionary<string, LoadedPrefab> Prefabs = new Dictionary<string, LoadedPrefab>(StringComparer.Ordinal);
        private static readonly List<LoadedPrefab> Leaving = new List<LoadedPrefab>();   // nobody needs them, still loading
        private static readonly List<StandRequest> StandRequests = new List<StandRequest>();
        private static MethodInfo spawnNow;
        private const float StandOffWait = 5f;

        /// <summary>For the self-test: how many prefabs are kept loaded.</summary>
        internal static int StandPrefabCount => Prefabs.Count + Leaving.Count;

        // ------------------------------------------------------------------ the prefabs

        private static LoadedPrefab Take(string id)
        {
            if (!Prefabs.TryGetValue(id, out var p))
            {
                p = new LoadedPrefab { Id = id };
                try { p.Handle = Addressables.LoadAssetAsync<GameObject>(id); p.Have = true; }
                catch (Exception e) { Error($"the prefab {id} can't be loaded: {e.Message}"); }
                Prefabs[id] = p;
            }
            p.Uses++;
            return p;
        }

        private static void Return(LoadedPrefab p)
        {
            if (p == null || --p.Uses > 0) return;
            if (Prefabs.TryGetValue(p.Id, out var now) && now == p) Prefabs.Remove(p.Id);
            Leaving.Add(p);
            Unload();
        }

        private static void Unload()
        {
            for (int i = Leaving.Count - 1; i >= 0; i--)
            {
                var p = Leaving[i];
                if (!p.Done) continue;
                Leaving.RemoveAt(i);
                try { if (p.Have) Addressables.Release(p.Handle); }
                catch (Exception e) { Warn($"releasing the prefab {p.Id} failed: {e.Message}"); }
            }
        }

        // ------------------------------------------------------------------ spawning

        internal static void SpawnStanding(string prefabId, Vector3 position, Quaternion rotation, ModStandingOptions options,
            Action<ModRespawnResult, ModWorldObject> done)
        {
            var id = Normalize(prefabId);
            if (!Active || !Net.IsAuthority || id.Length != 32 || !id.All(Uri.IsHexDigit) || AreaAt(position) == null) { ReportFailedLater(done); return; }
            try
            {
                StandRequests.Add(new StandRequest
                {
                    Origin = new ModWorldOrigin { Scene = "", PrefabId = id, Position = position, Rotation = rotation },
                    Loaded = Take(id), Works = options?.Works ?? false, Drives = (options?.Works ?? false) && options.Drives, Prepare = options?.Prepare, Done = done,
                    Frame = Time.frameCount, Deadline = Time.realtimeSinceStartup + RespawnWait,
                });
            }
            catch (Exception e)
            {
                Error($"spawning the standing {id} failed: {e}");
                ReportFailedLater(done);
            }
        }

        private static void PumpStands()
        {
            Unload();
            if (StandRequests.Count == 0) return;
            foreach (var r in StandRequests.ToList())   // the callbacks may ask for more, or unload the world
            {
                if (r.Frame >= Time.frameCount || !r.Loaded.Done && Time.realtimeSinceStartup < r.Deadline) continue;
                if (!StandRequests.Remove(r)) continue;
                var made = Arrive(r);
                if (made == null) Return(r.Loaded);
                Report(r.Done, made == null ? ModRespawnResult.Failed : ModRespawnResult.Done, made);
            }
        }

        private static ModWorldObject Arrive(StandRequest r)
        {
            GameObject copy = null;
            try
            {
                var prefab = r.Loaded.Prefab;
                if (prefab == null || !Net.IsAuthority || AreaAt(r.Origin.Position) == null) return null;
                var stand = new Standing
                {
                    PrefabId = r.Origin.PrefabId, Loaded = r.Loaded, Works = r.Works, Drives = r.Drives, Prepare = r.Prepare,
                    OwnTint = ReadOwnTint(prefab),
                };
                copy = stand.Copy = CopyFor(stand, prefab, r.Origin.Position, r.Origin.Rotation);
                var h = new Handle
                {
                    Stand = stand,
                    Origin = r.Origin,
                    Spawned = true,
                    Announced = true,
                    RegisteredFrame = Time.frameCount,
                };
                h.Object = new ModWorldObject(h);
                HoldCopy(h);
                Key(h, copy);
                return h.Object;
            }
            catch (Exception e)
            {
                Error($"no copy of {r.Origin.PrefabId}: {e.Message}");
                if (copy != null)
                {
                    copy.SetActive(false);
                    UnityEngine.Object.Destroy(copy);
                }
                return null;
            }
        }

        // ------------------------------------------------------------------ the handle

        private static GameObject StandObject(Handle h)
        {
            var s = h.Stand;
            if (s.Copy != null) return s.Copy;
            return s.Real != null ? s.Real.gameObject : null;
        }

        // Switched off counts as gone: a broken lamp post is off for a while before the game removes it.
        private static bool StandAlive(Handle h)
        {
            var go = StandObject(h);
            return go != null && go.activeInHierarchy;
        }

        private static void Key(Handle h, GameObject go)
        {
            Unkey(h);
            h.Stand.Key = go.GetInstanceID();
            Stands[h.Stand.Key] = h;
        }

        private static void Unkey(Handle h)
        {
            if (Stands.TryGetValue(h.Stand.Key, out var there) && there == h) Stands.Remove(h.Stand.Key);
        }

        internal static bool IsInUse(ModWorldObject o)
        {
            if (!o.IsValid) return false;
            var s = o.H.Stand;
            // A vehicle without seats has an empty list: it isn't searched again at every look.
            var read = s?.Seats ?? o.H.GameObject().GetComponentsInChildren<PlayerSeat>(true);
            foreach (var seat in read)
                if (seat != null && seat.GetOccupier() != null) return true;
            return s != null && s.Balloon != null && (LeverHeld(s.Balloon) || InBasket(s.Balloon));
        }

        private static bool OwnStand(ModWorldObject o) => Net.IsAuthority && o.IsValid;

        // The copy is in the hand: measured, then without colliders.
        private static void HoldCopy(Handle h)
        {
            var t = h.Stand.Copy.transform;
            h.HeldFrom = t.position;
            h.HeldFromRotation = t.rotation;
            var solid = Solid(h.Stand.Copy);
            h.LocalBox = Rested(t, Measure(t, null, solid), h.Stand.Drives);
            h.HeldColliders = solid;
            h.Held = true;
            HeldStands.Add(h);
            SetColliders(h, false);
        }

        // The box with its bottom raised to what it rests on (ShownBox.RestingBottom). Only what's carried reads it: a thing
        // that's already placed keeps its place.
        private static Bounds Rested(Transform t, Bounds box, bool drives)
        {
            var position = t.position;
            var rotation = t.rotation;
            Place(t, null, position, Quaternion.identity);
            float? shown = null;
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || r.bounds.size == Vector3.zero
                    || ModInterop.As<MeshRenderer>(r) == null && ModInterop.As<SkinnedMeshRenderer>(r) == null) continue;
                float low = r.bounds.min.y - position.y;
                if (shown == null || low < shown) shown = low;
            }
            Place(t, null, position, rotation);
            var min = box.min;
            var max = box.max;
            min.y = ShownBox.RestingBottom(min.y, shown, drives);
            max.y = Mathf.Max(max.y, min.y);
            box.SetMinMax(min, max);
            return box;
        }

        private static bool HoldStand(ModWorldObject o)
        {
            var h = o.H;
            var s = h.Stand;
            if (h.Held || !OwnStand(o) || Time.frameCount <= h.RegisteredFrame || IsInUse(o)) return false;
            if (s.Real == null) { HoldCopy(h); return true; }
            var real = s.Real;
            var prefab = s.Loaded.Prefab;
            if (prefab == null) return false;
            var t = real.transform;
            // A working door swings or turns as a whole: picked up open, it goes into the hand (and back) shut.
            bool shut = h.Hung || h.Turns;
            s.Copy = CopyFor(s, prefab, shut ? h.ShutAt : t.position, shut ? h.ShutTurn : t.rotation);   // throws: the real one stays as it was
            StopSettling(h);
            s.Real = null;
            s.Seats = null;
            s.Balloon = null;
            HoldCopy(h);
            Key(h, s.Copy);
            ThrowAwayStand(real);
            return true;
        }

        private static bool MoveHeldStand(ModWorldObject o, Vector3 position, Quaternion rotation)
        {
            if (!o.H.Held || o.H.Cancelling || !OwnStand(o) || !InHomeArea(o, position)) return false;
            Place(o.H.Stand.Copy.transform, null, position, rotation);
            return true;
        }

        private static ModRespawnResult PutDownStand(ModWorldObject o, Vector3 position, Quaternion rotation, Func<ModPlayer, bool> mayStepAside)
        {
            var h = o.H;
            h.BlockedBy = null;
            if (!h.Held || h.Cancelling || !OwnStand(o)) return ModRespawnResult.Failed;
            if (!InHomeArea(o, position)) return ModRespawnResult.Blocked;
            var copy = h.Stand.Copy;
            var t = copy.transform;
            var from = t.position;
            var fromRotation = t.rotation;
            var moved = new List<Moved>();
            bool done = false;
            // As for a mod's own object: colliders on, room made, and settled within this call.
            try
            {
                Place(t, null, position, rotation);
                SetColliders(h, true);
                moved = StepAside(copy, h, mayStepAside);
                if (!MakeRoom(copy, h, ignoreFixed: true, maxLift: PlainLift)) return ModRespawnResult.Blocked;
                if (h.Stand.Works)
                {
                    SetColliders(h, false);   // the real one comes into the same place
                    if (!MakeReal(h, position, rotation)) return ModRespawnResult.Failed;
                }
                done = true;
                return ModRespawnResult.Done;
            }
            finally
            {
                if (done)
                {
                    Settle(h);
                    h.Fixed = h.PutOnce = true;
                }
                else
                {
                    StepBack(moved);
                    SetColliders(h, false);
                    Place(t, null, from, fromRotation);
                }
            }
        }

        private static void Settle(Handle h)
        {
            h.Held = h.Cancelling = false;
            h.HeldColliders = null;
            h.Stand.FailureSaid = false;
            HeldStands.Remove(h);
            LookForSolid(h);
        }

        // Once for each object that's put down. One whose solid colliders are all on layers that pointing skips (a present is on
        // the characters' layer) counts as having none. No collider is added: it could trip players or set off a ride's triggers.
        private static void LookForSolid(Handle h)
        {
            var go = StandObject(h);
            Boxed.Remove(h);
            h.Stand.Shown = null;
            if (go == null || ShownBox.PointedAt(Solid(go).Select(c => c.gameObject.layer), PointMask())) return;
            h.Stand.Shown = go.GetComponentsInChildren<Renderer>(true);
            Boxed.Add(h);
        }

        /// <summary>
        /// The game's own object in place of the held copy, made and prepared within this call, before any Start. False, with
        /// nothing of it left and the copy as it was, when it can't be had.
        /// </summary>
        private static bool MakeReal(Handle h, Vector3 position, Quaternion rotation)
        {
            var s = h.Stand;
            HawkNetworkBehaviour made = null;
            bool done = false;
            try
            {
                var prefab = s.Loaded.Prefab;
                if (spawnNow == null)
                    spawnNow = ModInterop.Method(typeof(NetworkPrefab), "SpawnNetworkPrefab", typeof(GameObject), typeof(Vector3?), typeof(Quaternion?));
                if (prefab == null || spawnNow == null) return false;
                // No owner, in the chunk system (the default), and the transform sent: else a guest's game makes it at (0, 0, 0).
                made = ModInterop.As<HawkNetworkBehaviour>(ModInterop.Call(spawnNow, null, prefab, position, rotation, null, true, true));
                if (made == null) return false;
                if (!s.Drives) HoldStill(made.gameObject);
                s.Prepare?.Invoke(made.gameObject);
                if (made == null) return false;
                DressReal(s, made.gameObject);
                var body = made.gameObject.GetComponent<Rigidbody>();
                h.Hung = body != null && HingeOf(body) != null;
                h.Turns = made.gameObject.GetComponent<ToggleDoor>() != null;
                h.ShutAt = position;
                h.ShutTurn = rotation;
                var copy = s.Copy;
                s.Real = made;
                s.Copy = null;
                h.RegisteredFrame = Time.frameCount;
                Key(h, made.gameObject);
                done = true;
                copy.SetActive(false);
                UnityEngine.Object.Destroy(copy);
                return true;
            }
            catch (Exception e)
            {
                if (!s.FailureSaid) Error($"making the standing {s.PrefabId} failed (said once until it works): {e}");
                s.FailureSaid = true;
                return false;
            }
            finally
            {
                if (!done)
                {
                    ThrowAwayStand(made);
                    s.Seats = null;
                    s.Balloon = null;
                }
            }
        }

        // A script may already have told a part to move, in its network start and from fields its Start hasn't filled yet (the
        // Ferris wheel turns its spokes to the world's north). The last target before the physics step counts: where it is.
        private static void HoldStill(GameObject real)
        {
            foreach (var body in real.GetComponentsInChildren<Rigidbody>())
            {
                if (body == null || !body.isKinematic) continue;
                var t = body.transform;
                body.MovePosition(t.position);
                body.MoveRotation(t.rotation);
            }
        }

        // Off first, as ThrowAway; one the network never took in is destroyed all the same.
        private static void ThrowAwayStand(HawkNetworkBehaviour real)
        {
            if (real == null) return;
            // The game lets no pet go when its bed is destroyed: it would sit there for good.
            foreach (var bed in real.gameObject.GetComponentsInChildren<PetBedActionInteract>(true))
                if (bed != null && bed.networkObject != null) bed.EvaculateAllPets();
            Unhitch(real.gameObject);
            real.gameObject.SetActive(false);
            if (real.networkObject != null) real.networkObject.Destroy();
            else UnityEngine.Object.Destroy(real.gameObject);
        }

        private static void CancelStand(ModWorldObject o, Func<ModPlayer, bool> mayStepAside, bool force)
        {
            var h = o.H;
            if (!h.PutOnce) return;   // it has no place to go back to: the caller deletes it
            if (!OwnStand(o))
            {
                if (!o.IsValid) { h.Held = h.Cancelling = false; HeldStands.Remove(h); }
                return;
            }
            var copy = h.Stand.Copy;
            Place(copy.transform, null, h.HeldFrom, h.HeldFromRotation);
            // The real thing isn't made in a scene on its way out: the pump tries again.
            if (h.Stand.Works && SquareWatch.Leaving(SquareAt(h.HeldFrom))) { h.Cancelling = true; return; }
            SetColliders(h, true);
            StepAside(copy, h, mayStepAside);
            // Someone may stand there now. Wait without colliders (the pump retries).
            bool room = MakeRoom(copy, h, ignoreFixed: true, quiet: h.Cancelling, maxLift: PlainLift, mustLift: false, force: force);
            if (room && h.Stand.Works)
            {
                SetColliders(h, false);
                room = MakeReal(h, h.HeldFrom, h.HeldFromRotation);
            }
            if (!room)
            {
                SetColliders(h, false);
                h.Cancelling = true;
                return;
            }
            Settle(h);
        }

        private static bool FixStand(ModWorldObject o, Vector3? position, Quaternion? rotation)
        {
            var h = o.H;
            if (position != null || rotation != null || h.Held || !OwnStand(o)) return false;
            h.Fixed = h.PutOnce = true;
            return true;
        }

        private static bool DeleteStand(ModWorldObject o)
        {
            var h = o.H;
            var real = h.Stand.Real;
            // As for a loose piece: a destroy in the frame it was made never reaches players who join later.
            if (!OwnStand(o) || real != null && Time.frameCount <= h.RegisteredFrame) return false;
            if (h.Stand.Drives && IsInUse(o)) return false;   // nobody is put out of a vehicle
            StopSettling(h);
            if (real != null)
                foreach (var seats in real.gameObject.GetComponentsInChildren<ActionEnterExitInteract>(true))
                    if (seats != null) seats.EvacuateAll(false);
            var copy = h.Stand.Copy;
            if (copy != null)
            {
                copy.SetActive(false);   // gone from physics now, not at the frame's end
                UnityEngine.Object.Destroy(copy);
            }
            ThrowAwayStand(real);
            Forget(h);   // last: it may let the prefab go
            return true;
        }

        private static void Forget(Handle h)
        {
            h.Gone = true;
            HeldStands.Remove(h);
            Settling.Remove(h);   // the object is gone or going: nothing to hand back
            Boxed.Remove(h);
            Unkey(h);
            Return(h.Stand.Loaded);
            h.Stand.Loaded = null;
        }

        /// <summary>
        /// Destroyed by the game: forgotten. Switched off: the game removes a broken one within 2 s, but a broken traffic light
        /// never, and a traffic light and a pet bed only go off with their square and come back on with it. The mod has made
        /// another by then, so one that's off for good, or whose square is gone, is removed here.
        /// </summary>
        private static void SecondStands()
        {
            float now = Time.realtimeSinceStartup;
            foreach (var h in Stands.Values.ToList())
            {
                var go = StandObject(h);
                if (go == null) { Forget(h); continue; }
                if (h.Stand.Real == null || go.activeInHierarchy) { h.Stand.OffSince = -1f; continue; }
                if (h.Stand.OffSince < 0f) h.Stand.OffSince = now;
                if (now - h.Stand.OffSince < StandOffWait && AreaAt(go.transform.position) != null) continue;
                ThrowAwayStand(h.Stand.Real);
                Forget(h);
            }
        }

        /// <summary>Everything goes with the world. Returns the callbacks still owed an answer.</summary>
        private static List<Action<ModRespawnResult, ModWorldObject>> UnloadStands()
        {
            var owed = new List<Action<ModRespawnResult, ModWorldObject>>();
            foreach (var r in StandRequests)
            {
                owed.Add(r.Done);
                Return(r.Loaded);
            }
            StandRequests.Clear();
            foreach (var h in Stands.Values.ToList())
            {
                var copy = h.Stand.Copy;
                if (copy != null) UnityEngine.Object.Destroy(copy);
                Forget(h);
            }
            Stands.Clear();
            HeldStands.Clear();
            Settling.Clear();
            return owed;
        }
    }
}
