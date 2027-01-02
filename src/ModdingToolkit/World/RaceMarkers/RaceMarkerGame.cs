// Every line of the race markers that touches the game. The column is one node of the game's own race, the ring its ring:
// both are made outside the map's squares, so no square takes them along, and with their colliders off nothing runs.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HawkNetworking;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    internal static class RaceMarkerGame
    {
        private const float LoadLimit = 30f;

        private sealed class Prefab
        {
            internal AsyncOperationHandle<GameObject> Handle;
            internal bool Loading;
            internal float From;        // negative: waited long enough once
            internal Vector3? Offset;   // from the object's root to the place a mod names, unturned
        }

        private static readonly Dictionary<ModRaceMarkerKind, Prefab> Prefabs = new Dictionary<ModRaceMarkerKind, Prefab>();

        private static string Id(ModRaceMarkerKind kind) =>
            kind == ModRaceMarkerKind.Ring ? "4ccdc5799eda20a4182e49681b94b6a9" : "5a05feef14c5ac9488c0eacbb3c1c8fa";

        private static bool? has;   // the game's types and spawn method, looked up once
        private static System.Reflection.MethodInfo spawnMethod;

        /// <summary>This game version has what a marker needs, and the prefab.</summary>
        internal static bool Known(ModRaceMarkerKind kind)
        {
            if (has == null)
            {
                try { has = Probe(); }
                catch (Exception) { has = false; }
            }
            return has.Value && ModWorldObjects.IsKnown(Id(kind));
        }

        // Its own method: a game without one of these types fails here, inside the caller's try.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Probe()
        {
            spawnMethod = ModInterop.Method(typeof(NetworkPrefab), "SpawnNetworkPrefab",
                typeof(string), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
            return spawnMethod != null && typeof(RaceJobTrack) != null && typeof(RaceJobMission) != null && typeof(RaceJobMarkerNode) != null;
        }

        /// <summary>The loaded square's name at a place; where the world has no square there, the scene's; else null.</summary>
        internal static string AreaAt(Vector3 position)
        {
            var loaded = WorldObjectsFeature.AreaAt(position);
            return loaded ?? RaceMarkerRules.Area(null, HasSquare(position), SceneName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasSquare(Vector3 position) => UnitySingleton<WorldManager>.InstanceExists
            && UnitySingleton<WorldManager>.Instance.IsChunkValid(WorldManager.WorldToChunkSpace(position));

        private static string SceneName()
        {
            var scene = SceneManager.GetActiveScene();
            return scene.IsValid() && scene.isLoaded ? scene.name : null;
        }

        /// <summary>The prefab's box is read. Null: still loading; false: it can't be had.</summary>
        internal static bool? Measured(ModRaceMarkerKind kind)
        {
            if (!Prefabs.TryGetValue(kind, out var prefab)) Prefabs[kind] = prefab = new Prefab();
            if (prefab.Offset != null) return true;
            float now = Time.realtimeSinceStartup;
            try
            {
                if (!prefab.Loading)
                {
                    prefab.Handle = Addressables.LoadAssetAsync<GameObject>(Id(kind));
                    prefab.Loading = true;
                    prefab.From = now;
                }
                if (!prefab.Handle.IsDone)
                {
                    // A load that still runs is kept, and asked again in the next world.
                    if (prefab.From < 0f) prefab.From = now;
                    if (now - prefab.From <= LoadLimit) return null;
                    prefab.From = -1f;
                    return false;
                }
                var loaded = prefab.Handle.Status == AsyncOperationStatus.Succeeded ? prefab.Handle.Result : null;
                if (loaded != null) prefab.Offset = Offset(kind, loaded);
                prefab.Loading = false;
                Addressables.Release(prefab.Handle);
            }
            catch (Exception)
            {
                return false;   // the caller says that it can't be read
            }
            return prefab.Offset != null;
        }

        // The box of the meshes round the prefab's root, unturned: a column's node only (the race prefab's start line is
        // hidden), all of a ring. A column is placed by its bottom middle, a ring by its middle.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3? Offset(ModRaceMarkerKind kind, GameObject prefab)
        {
            var node = kind == ModRaceMarkerKind.Column ? prefab.GetComponentInChildren<RaceJobMarkerNode>(true) : null;
            if (kind == ModRaceMarkerKind.Column && node == null) return null;
            var root = prefab.transform;
            var toRoot = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
            var box = new Bounds();
            bool any = false;
            foreach (var r in (node != null ? node.gameObject : prefab).GetComponentsInChildren<Renderer>(true))
            {
                var skin = r.GetComponent<SkinnedMeshRenderer>();
                var filter = r.GetComponent<MeshFilter>();
                var mesh = skin != null ? skin.sharedMesh : filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;
                var m = toRoot * r.transform.localToWorldMatrix;
                var b = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { box = new Bounds(corner, Vector3.zero); any = true; }
                    else box.Encapsulate(corner);
                }
            }
            if (!any) return null;
            return kind == ModRaceMarkerKind.Column ? new Vector3(box.center.x, box.min.y, box.center.z) : box.center;
        }

        /// <summary>Makes the object, for the host only; done gets it, or null. Measured has to have said yes.</summary>
        internal static void Spawn(ModRaceMarkerKind kind, Vector3 place, Quaternion turn, Action<HawkNetworkBehaviour> done)
        {
            if (spawnMethod == null)
            {
                done(null);
                return;
            }
            var root = place - turn * Prefabs[kind].Offset.Value;
            Action<HawkNetworkBehaviour> made = nb =>
            {
                // No collider: nobody bumps into it, and neither the race nor the ring's boost hears of anyone.
                if (nb != null)
                    foreach (var c in nb.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                done(nb);
            };
            // No owner, not in the chunk system, the place sent (else a friend's PC makes it at 0, 0, 0).
            ModInterop.Call(spawnMethod, null, Id(kind), made, (Vector3?)root, (Quaternion?)turn, null, false, true);
        }

        internal static bool Alive(HawkNetworkBehaviour nb) => nb != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool JobStarted(HawkNetworkBehaviour nb)
        {
            var mission = nb != null ? nb.GetComponent<RaceJobMission>() : null;
            return mission != null && mission.IsJobStarted();
        }

        internal static void Destroy(HawkNetworkBehaviour nb)
        {
            if (nb == null || nb.networkObject == null) return;
            try { TellLoading(nb.networkObject); }
            catch (Exception) { }   // the plain removal below still goes out
            nb.networkObject.Destroy();
        }

        // A PC that's still loading forgets a plain removal after 15 s and then makes the object. This one it remembers.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TellLoading(HawkNetworkObject o)
        {
            if (HawkNetworkManager.InstanceExists) HawkNetworkManager.DefaultInstance.DestroyNetworkObjectBatch(GameList.One(o));
        }

        /// <summary>Shows a column to one player with those node numbers. False: it couldn't be sent.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Show(HawkNetworkBehaviour nb, ModPlayer player, short[] nodes)
        {
            if (nb == null || player == null) return false;
            try
            {
                if (player.IsLocal)
                {
                    var track = nb.GetComponentInChildren<RaceJobTrack>(true);
                    var controller = player.GameController as PlayerController;
                    if (track == null || controller == null) return false;
                    track.DisplayNode(controller, nodes[0], nodes[1], nodes[2], nodes[3]);
                    return true;
                }
                var mission = nb.GetComponent<RaceJobMission>();
                if (mission == null) return false;
                // The message a race sends its own racers. The four stay short: the friend reads two bytes each.
                int number = ModRpc.NumberOf(mission, "ClientDisplayNode");
                return number >= 0 && ModRpc.SendTo(mission, (byte)number, player.ConnectionId,
                    nodes[0], nodes[1], nodes[2], nodes[3], player.NetworkId, true);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
