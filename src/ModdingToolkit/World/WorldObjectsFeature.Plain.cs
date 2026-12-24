using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// A mod's own solid objects (<see cref="ModWorldObjects.Adopt"/>): a third kind of <see cref="Handle"/>, beside a loose
    /// object and a tree. A town may be made of them, so they aren't in <see cref="Handles"/>, which is walked every second,
    /// except while held.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        // A wall or a floor goes up over a loose thing by at most this: else a couch in its way ends up on top of the wall.
        private const float PlainLift = 1f;

        private static readonly Dictionary<int, Handle> Plains = new Dictionary<int, Handle>();   // by the object's instance id
        private static readonly HashSet<Handle> HeldPlains = new HashSet<Handle>();

        internal static ModWorldObject Adopt(PluginBase mod, string id, GameObject go, Bounds localBox)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (!Active || !Net.IsAuthority || go == null) return null;
            if (go.transform.parent != null || go.GetComponentInChildren<Rigidbody>(true) != null)
            {
                Warn($"{Callbacks.Name(mod)} asked to adopt {go.name}, which isn't a root without a rigidbody");
                return null;
            }
            int key = go.GetInstanceID();
            if (Plains.TryGetValue(key, out var old) && old.Alive()) return old.Object;
            var active = SceneManager.GetActiveScene();
            if (active.IsValid() && active.isLoaded && go.scene.name != active.name) SceneManager.MoveGameObjectToScene(go, active);
            var t = go.transform;
            var h = new Handle
            {
                Plain = go,
                Origin = new ModWorldOrigin { Scene = "", PrefabId = id, Position = t.position, Rotation = t.rotation },
                Spawned = true,
                Announced = true,
                LocalBox = localBox,
                RegisteredFrame = Time.frameCount,
            };
            h.Object = new ModWorldObject(h);
            Plains[key] = h;
            return h.Object;
        }

        private static bool OwnPlain(ModWorldObject o) => Net.IsAuthority && o.IsValid;

        private static bool HoldPlain(ModWorldObject o)
        {
            var h = o.H;
            if (h.Held || !OwnPlain(o)) return false;
            var t = h.Plain.transform;
            h.HeldFrom = t.position;
            h.HeldFromRotation = t.rotation;
            h.HeldColliders = Solid(h.Plain);
            h.Held = true;
            HeldPlains.Add(h);
            SetColliders(h, false);
            return true;
        }

        private static bool MoveHeldPlain(ModWorldObject o, Vector3 position, Quaternion rotation)
        {
            if (!o.H.Held || o.H.Cancelling || !OwnPlain(o) || !InHomeArea(o, position)) return false;
            Place(o.H.Plain.transform, null, position, rotation);
            return true;
        }

        private static ModRespawnResult PutDownPlain(ModWorldObject o, Vector3 position, Quaternion rotation, Func<ModPlayer, bool> mayStepAside)
        {
            var h = o.H;
            h.BlockedBy = null;
            if (!h.Held || h.Cancelling || !OwnPlain(o)) return ModRespawnResult.Failed;
            if (!InHomeArea(o, position)) return ModRespawnResult.Blocked;
            var t = h.Plain.transform;
            var from = t.position;
            var fromRotation = t.rotation;
            bool done = false;
            // As for a loose piece: colliders on, room made and colliders off again within this call.
            try
            {
                Place(t, null, position, rotation);
                SetColliders(h, true);
                var moved = StepAside(h.Plain, h, mayStepAside);
                if (!MakeRoom(h.Plain, h, ignoreFixed: true, maxLift: PlainLift))
                {
                    StepBack(moved);
                    return ModRespawnResult.Blocked;
                }
                done = true;
                return ModRespawnResult.Done;
            }
            finally
            {
                if (done)
                {
                    Release(h);
                    h.Fixed = h.PutOnce = true;
                }
                else
                {
                    SetColliders(h, false);
                    Place(t, null, from, fromRotation);
                }
            }
        }

        private static void CancelPlain(ModWorldObject o, Func<ModPlayer, bool> mayStepAside, bool force)
        {
            var h = o.H;
            if (!h.PutOnce) return;   // it has no place to go back to: the caller deletes it
            if (!OwnPlain(o))
            {
                if (!o.IsValid) { h.Held = h.Cancelling = false; HeldPlains.Remove(h); }
                return;
            }
            Place(h.Plain.transform, null, h.HeldFrom, h.HeldFromRotation);
            SetColliders(h, true);
            StepAside(h.Plain, h, mayStepAside);
            // Someone may stand there now. Wait without colliders (the pump retries).
            if (!MakeRoom(h.Plain, h, ignoreFixed: true, quiet: h.Cancelling, maxLift: PlainLift, mustLift: false, force: force))
            {
                SetColliders(h, false);
                h.Cancelling = true;
                return;
            }
            Release(h);
        }

        private static void Release(Handle h)
        {
            h.Held = h.Cancelling = false;
            h.HeldColliders = null;
            HeldPlains.Remove(h);
        }

        // For loading what was saved: no room is made, and no square has to be loaded.
        private static bool FixPlain(ModWorldObject o, Vector3? position, Quaternion? rotation)
        {
            var h = o.H;
            if (h.Held || !OwnPlain(o)) return false;
            var t = h.Plain.transform;
            Place(t, null, position ?? t.position, rotation ?? t.rotation);
            h.Fixed = h.PutOnce = true;
            return true;
        }

        private static bool DeletePlain(ModWorldObject o)
        {
            var h = o.H;
            if (!OwnPlain(o)) return false;
            h.Gone = true;
            HeldPlains.Remove(h);
            var go = h.Plain;
            Plains.Remove(go.GetInstanceID());
            go.SetActive(false);   // gone from physics now, not at the frame's end
            UnityEngine.Object.Destroy(go);
            return true;
        }

        private static void SecondPlains()
        {
            foreach (var kv in Plains.Where(kv => kv.Value.Plain == null).ToList())
            {
                kv.Value.Gone = true;
                HeldPlains.Remove(kv.Value);
                Plains.Remove(kv.Key);
            }
        }

        private static void UnloadPlains()
        {
            foreach (var h in Plains.Values) h.Gone = true;
            Plains.Clear();
            HeldPlains.Clear();
        }

        // ------------------------------------------------------------------ the game's loading

        private static bool hasLoadDelay, loadDelayAsked;

        internal static bool LoadsAtOnce()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return false;
            if (!loadDelayAsked)
            {
                loadDelayAsked = true;
                hasLoadDelay = ModInterop.Method(typeof(GameInstance), "ShouldSceneUseLoadDelay") != null;
            }
            return hasLoadDelay && !UsesLoadDelay(UnitySingleton<GameInstance>.Instance);
        }

        // A direct call, callers may ask every frame. 1.0 and later, so in a method of its own.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool UsesLoadDelay(GameInstance game) => game.ShouldSceneUseLoadDelay();
    }
}
