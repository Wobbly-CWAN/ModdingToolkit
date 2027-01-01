using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// Behind <see cref="ModWorldObjects"/>. Origins are read when a scene loads, before physics runs (the furniture is still
    /// switched off then); objects are picked up when the game registers them (WorldDynamicObject.NetworkPost) and carried
    /// over when the game replaces them (OnReplacement, on a first grab). A WorldDynamicObject's place is always read from
    /// gameObject.transform: its own field of that name is null until it has started.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        private const string Log = "[world objects] ";
        private const float RespawnWait = 20f;
        // Near: the measure of InteractFeature.Distance, and the choice among what's in reach.
        private const float BandBelow = 0.6f, BandAbove = 1.2f, EyeAbove = 0.4f;
        private const float MaxAngle = 60f, InsideAngle = 30f, PerMetre = 8f, Stickiness = 10f, FarSlack = 6f;
        private const float ShownMinSide = 0.3f;
        private const float HungSlack = 0.3f;   // further from where it was hung and it's put back (KeepHung)

        /// <summary>One object's record; <see cref="Object"/> is what mods see.</summary>
        internal sealed class Handle
        {
            internal WorldDynamicObject Wdo;   // null for a tree and a mod's own object
            internal TreeRecord Tree;
            internal GameObject Plain;   // a mod's own solid object (Adopt)
            internal Standing Stand;   // a standing thing (SpawnStanding)
            internal ModWorldOrigin Origin;
            internal ModWorldObject Object;
            internal int RegisteredFrame;
            internal bool Announced, Gone, Fixed, MovedBefore, Refixed, DeleteWhenSeen, FixWhenSeen, Blocked;
            internal bool Spawned;   // from Spawn: no scene's file has it
            internal bool PutOnce;   // a spawned piece that has been put down, so a cancel has a place to go back to
            internal bool Moved;     // given another place since its joints on the world were anchored (Loosen)
            internal bool Hung;      // fixed by its hinge on the world, or a standing thing with one: it swings from ShutAt
            internal Vector3 ShutAt;
            internal Quaternion ShutTurn;
            internal bool Turns;     // a standing thing whose script turns it as a whole: it was made shut at ShutAt
            internal float DeleteBy;
            // Held (Hold to PutDown or CancelHold): where it was, and the colliders switched off for it. Cancelling: the cancel
            // waits for its old place to be clear.
            internal bool Held { get => held; set { held = value; if (!value) Force = false; } }
            private bool held;
            internal bool Cancelling;
            internal bool Force;   // PutBackAll: comes back whatever stands there, until the hold ends
            internal ModPlayer BlockedBy;   // who stood in the way at the last refusal
            internal Vector3 HeldFrom;
            internal Quaternion HeldFromRotation;
            internal List<Collider> HeldColliders;
            internal Bounds LocalBox;

            // Not Unity's null test: a destroyed object is still a mod's own.
            internal bool IsPlain => (object)Plain != null;
            internal bool Alive() => Stand != null ? StandAlive(this) : IsPlain ? Plain != null : Tree != null ? Tree.Root != null : Wdo != null;
            internal GameObject GameObject() => Stand != null ? StandObject(this) : IsPlain ? Plain : Tree != null ? Tree.Root.gameObject : Wdo.gameObject;
        }

        private struct Scanned { internal WorldDynamicObject Wdo; internal ModWorldOrigin Origin; }
        private sealed class SceneData { internal int Load; internal readonly List<ModWorldOrigin> Origins = new List<ModWorldOrigin>(); }
        private struct Queued { internal Handle H; internal int Frame; internal Action<ModRespawnResult, ModWorldObject> Done; }
        private sealed class Respawning
        {
            internal ModWorldOrigin Origin;
            internal Action<ModRespawnResult, ModWorldObject> Done;
            internal float Deadline;
            internal int Load;
            internal bool Over;
            internal bool Fresh;   // Spawn: a new piece, not a scene file's
            internal Action<GameObject> Prepare;   // Spawn's own, run in the callback before the piece is taken over
        }
        private struct Answer { internal Action<ModRespawnResult, ModWorldObject> Done; internal int Frame; internal ModRespawnResult Result; internal ModWorldObject Object; }
        private struct Candidate { internal Handle H; internal float Score; }

        internal static bool Active => group != null && group.Active;
        internal static Action<ModWorldObject> AppearedHandlers;

        private static PatchGroup group;
        private static PluginBase toolkit;
        private static readonly HashSet<string> Tracked = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<int, Scanned> ByScan = new Dictionary<int, Scanned>();
        private static readonly Dictionary<int, Handle> Live = new Dictionary<int, Handle>();
        private static readonly Dictionary<string, SceneData> Scenes = new Dictionary<string, SceneData>(StringComparer.Ordinal);
        private static readonly List<Queued> Queue = new List<Queued>();
        private static readonly List<Respawning> Spawns = new List<Respawning>();
        private static readonly List<Answer> Answers = new List<Answer>();   // Failed, told from the next frame on
        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        // For At: the announced objects by their GameObject's instance id, built at most once per frame.
        private static readonly Dictionary<int, Handle> ByObject = new Dictionary<int, Handle>();
        private static int byObjectFrame = -1;
        private static int loads, scanMask;
        private static bool noOriginLogged;
        private static MethodInfo spawn;

        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning(Log + s);
        private static void Error(string s) => ModdingToolkitPlugin.LogSource?.LogError(Log + s);

        /// <summary>For the calls mods make: a game exception is logged, never thrown into the mod.</summary>
        internal static T Safe<T>(string what, Func<T> f, T fallback) => Callbacks.Guard(toolkit, what, f, fallback);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            toolkit = plugin;
            // Before the check below: with the feature off, Respawn still owes every caller its answer.
            plugin.StartCoroutine(Pump());
            group = ModPatches.Group(plugin, "world objects", g =>
            {
                g.Patch(g.Method(typeof(WorldDynamicObject), "NetworkPost", typeof(HawkNetworkObject)),
                    postfix: new HarmonyMethod(typeof(WorldObjectsFeature), nameof(NetworkPostPostfix)));
                g.Patch(g.Method(typeof(WorldDynamicObject), "OnReplacement", typeof(HawkNetworkObject)),
                    postfix: new HarmonyMethod(typeof(WorldObjectsFeature), nameof(OnReplacementPostfix)));
            });
            if (!group.Active) return;
            SceneManager.sceneLoaded += GameDelegate.Keep<UnityAction<Scene, LoadSceneMode>>((Action<Scene, LoadSceneMode>)OnSceneLoaded);
            ModWorld.Unloading += OnWorldUnloading;
        }

        // ------------------------------------------------------------------ what's tracked

        internal static void Track(PluginBase mod, IEnumerable<string> prefabIds)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (prefabIds == null) throw new ArgumentNullException(nameof(prefabIds));
            foreach (var id in prefabIds)
            {
                if (id == ModWorldObjects.ChristmasTree) { Tracked.Add(id); continue; }   // Normalize would take its dash
                var n = Normalize(id);
                if (n.Length == 32 && n.All(Uri.IsHexDigit)) Tracked.Add(n);
                else Warn($"{Callbacks.Name(mod)} asked to track '{id}', which isn't a 32 hex digit asset id");
            }
        }

        private static string Normalize(string id) => (id ?? "").Replace("-", "").ToLowerInvariant();

        private static string PrefabIdOf(Component on)
        {
            var nb = on.GetComponent<HawkNetworkBehaviour>();
            return nb == null ? "" : Normalize(nb.GetAssetIdRaw());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Tracked.Count == 0) return;
            try
            {
                foreach (var dead in ByScan.Where(kv => kv.Value.Wdo == null).Select(kv => kv.Key).ToList()) ByScan.Remove(dead);
                var data = new SceneData { Load = ++loads };
                Scenes[scene.name] = data;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var w in root.GetComponentsInChildren<WorldDynamicObject>(true))
                    {
                        var id = PrefabIdOf(w);
                        if (!Tracked.Contains(id)) continue;
                        var t = w.gameObject.transform;
                        var origin = new ModWorldOrigin { Scene = scene.name, PrefabId = id, Position = t.position, Rotation = t.rotation };
                        data.Origins.Add(origin);
                        ByScan[w.GetInstanceID()] = new Scanned { Wdo = w, Origin = origin };
                    }
                FindTrees(scene, data);
            }
            catch (Exception e) { Error($"reading scene {scene.name} failed: {e}"); }
        }

        private static bool SceneIsLoaded(string name)
        {
            var s = SceneManager.GetSceneByName(name);
            return s.IsValid() && s.isLoaded && !SquareWatch.Leaving(s);
        }

        internal static int SceneLoad(string scene) =>
            scene != null && Scenes.TryGetValue(scene, out var d) && SceneIsLoaded(scene) ? d.Load : 0;

        internal static IReadOnlyList<ModWorldOrigin> Origins(string scene) =>
            SceneLoad(scene) == 0 ? new List<ModWorldOrigin>() : new List<ModWorldOrigin>(Scenes[scene].Origins);

        internal static IReadOnlyList<ModWorldObject> All()
        {
            var r = new List<ModWorldObject>();
            foreach (var h in Handles())
                if (h.Announced && h.Object.IsValid) r.Add(h.Object);
            return r;
        }

        // ------------------------------------------------------------------ the game's side

        private static void NetworkPostPostfix(WorldDynamicObject __instance, HawkNetworkObject __0)
        {
            try
            {
                if (Tracked.Count == 0 || !Net.IsAuthority || __0 == null || !__0.IsSceneNetworkObject()) return;
                if (!Tracked.Contains(PrefabIdOf(__instance))) return;
                var go = __instance.gameObject;
                var d = go.GetComponent<DynamicObject>();
                if (d == null || d.GetRigidbody() == null || go.GetComponentsInChildren<Rigidbody>(true).Length != 1) return;
                if (go.GetComponentInChildren<Umbrella>(true) != null || go.GetComponentInChildren<TurnOffKinematicWhenGrabbed>(true) != null
                    || go.GetComponentInChildren<Door>(true) != null) return;
                int key = __instance.GetInstanceID();
                if (!ByScan.TryGetValue(key, out var scanned) || scanned.Wdo != __instance)
                {
                    if (!noOriginLogged) Warn($"{go.name} has no recorded origin, so it isn't tracked (only the first is logged)");
                    noOriginLogged = true;
                    return;
                }
                scanned.Origin.Code = go.GetComponent<HawkNetworkBehaviour>().GetUniqueSceneCode();
                Add(__instance, scanned.Origin, null);
            }
            catch (Exception e) { Error("picking up an object failed: " + e); }
        }

        private static void OnReplacementPostfix(WorldDynamicObject __instance, HawkNetworkObject __0)
        {
            // Every replaced object, tracked here or not: someone may be waiting to get into it.
            try
            {
                var copy = __0 == null ? null : __0.GetNetworkBehaviour();
                if (copy != null && copy.gameObject != __instance.gameObject) PlayerMoves.VehicleReplaced(__instance.gameObject, copy.gameObject);
            }
            catch (Exception e) { Error("following a replaced vehicle failed: " + e); }
            try
            {
                int key = __instance.GetInstanceID();
                if (!Live.TryGetValue(key, out var old)) return;
                var nb = __0 == null ? null : __0.GetNetworkBehaviour();
                var w = nb == null ? null : nb.GetComponent<WorldDynamicObject>();
                if (w == null) { Warn("an object was replaced by one that isn't a world object; it's no longer tracked"); return; }
                if (w.GetInstanceID() == key) return;
                old.Gone = true;
                Live.Remove(key);
                var h = Add(w, old.Origin, null);
                h.DeleteWhenSeen = old.DeleteWhenSeen;
                h.FixWhenSeen = old.Fixed;
                h.Hung = old.Hung;
                h.ShutAt = old.ShutAt;
                h.ShutTurn = old.ShutTurn;
                h.Turns = old.Turns;
            }
            catch (Exception e) { Error("following a replaced object failed: " + e); }
        }

        private static Handle Add(WorldDynamicObject w, ModWorldOrigin origin, Action<ModRespawnResult, ModWorldObject> done)
        {
            var h = new Handle { Wdo = w, Origin = origin, RegisteredFrame = Time.frameCount };
            h.Object = new ModWorldObject(h);
            Live[w.GetInstanceID()] = h;
            Queue.Add(new Queued { H = h, Frame = Time.frameCount, Done = done });
            return h;
        }

        private static void OnWorldUnloading(WorldKind kind)
        {
            var waiting = Spawns.Where(s => !s.Over).ToList();
            var queued = Queue.Where(q => q.Done != null).ToList();
            var answers = Answers.ToList();
            foreach (var h in Live.Values) h.Gone = true;
            UnloadTrees();
            UnloadPlains();
            var standing = UnloadStands();
            Live.Clear(); ByScan.Clear(); Scenes.Clear(); Queue.Clear(); Spawns.Clear(); Answers.Clear();
            ByObject.Clear(); byObjectFrame = -1;
            foreach (var s in waiting) { s.Over = true; Report(s.Done, ModRespawnResult.Failed, null); }
            foreach (var q in queued) Report(q.Done, ModRespawnResult.Failed, null);
            foreach (var a in answers) Report(a.Done, ModRespawnResult.Failed, null);
            foreach (var done in standing) Report(done, ModRespawnResult.Failed, null);
        }

        // ------------------------------------------------------------------ each frame

        private static IEnumerator Pump()
        {
            float nextSecond = 0f, nextCancel = 0f;
            bool failed = false;
            while (true)
            {
                yield return null;
                try
                {
                    if (!Active) { TellFailed(); continue; }
                    Drain();
                    TellFailed();
                    PumpStands();
                    PumpSettling();
                    PumpCars();
                    for (int i = Spawns.Count - 1; i >= 0; i--)
                    {
                        var s = Spawns[i];
                        if (!s.Over && Time.realtimeSinceStartup < s.Deadline) continue;
                        Spawns.RemoveAt(i);
                        if (!s.Over) { s.Over = true; Report(s.Done, ModRespawnResult.Failed, null); }
                    }
                    if (Time.realtimeSinceStartup >= nextCancel)
                    {
                        nextCancel = Time.realtimeSinceStartup + 0.25f;
                        var waiting = Handles().Concat(HeldStands).Where(h => h.Cancelling).ToList();
                        foreach (var h in waiting.Where(h => !h.Force)) h.Object.CancelHold();
                        var forced = waiting.Where(h => h.Force).Select(h => h.Object).ToList();
                        if (forced.Count > 0) PutBackAll(forced);
                    }
                    Harden();
                    if (Time.realtimeSinceStartup >= nextSecond)
                    {
                        nextSecond = Time.realtimeSinceStartup + 1f;
                        Second();
                    }
                }
                catch (Exception e)
                {
                    if (!failed) Error("update failed (later failures aren't logged): " + e);
                    failed = true;
                }
            }
        }

        private static void Drain()
        {
            if (Queue.Count == 0) return;
            int now = Time.frameCount;
            var due = Queue.Where(q => q.Frame < now).ToList();
            if (due.Count == 0) return;
            Queue.RemoveAll(q => q.Frame < now);
            foreach (var q in due)
            {
                // Delete and Fix through the object: they never throw, so every callback that's due is still answered.
                if (q.H.Blocked) { q.H.Object.Delete(); Report(q.Done, ModRespawnResult.Blocked, null); continue; }
                if (!q.H.Object.IsValid) { Report(q.Done, ModRespawnResult.Failed, null); continue; }
                if (q.H.DeleteWhenSeen) { q.H.Object.Delete(); Report(q.Done, ModRespawnResult.Failed, null); continue; }
                if (q.H.FixWhenSeen) q.H.Object.Fix();
                q.H.Announced = true;
                // A spawned piece is only its caller's news.
                if (!q.H.Spawned) Appear(q.H.Object);
                Report(q.Done, ModRespawnResult.Done, q.H.Object);
            }
        }

        private static void Appear(ModWorldObject o)
        {
            var handlers = AppearedHandlers;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<ModWorldObject>)d)(o); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{WorldEvents.Owner(d)}] ModWorldObjects.Appeared handler failed: {e}"); }
            }
        }

        private static void Report(Action<ModRespawnResult, ModWorldObject> done, ModRespawnResult result, ModWorldObject o)
        {
            if (done != null) Callbacks.Guard(toolkit, $"a ModWorldObjects.Respawn callback of {WorldEvents.Owner(done)}", () => done(result, o));
        }

        internal static void Tell(Action<ModRespawnResult> done, ModRespawnResult result)
        {
            if (done != null) Callbacks.Guard(toolkit, $"a ModWorldObject.PutDown callback of {WorldEvents.Owner(done)}", () => done(result));
        }

        /// <summary>Answers Failed from the pump, a frame later at the earliest: the caller of Respawn has returned by then.</summary>
        private static void ReportFailedLater(Action<ModRespawnResult, ModWorldObject> done) => ReportLater(done, ModRespawnResult.Failed, null);

        private static void ReportLater(Action<ModRespawnResult, ModWorldObject> done, ModRespawnResult result, ModWorldObject o)
        {
            if (done != null) Answers.Add(new Answer { Done = done, Frame = Time.frameCount, Result = result, Object = o });
        }

        private static void TellFailed()
        {
            if (Answers.Count == 0) return;
            int now = Time.frameCount;
            var due = Answers.Where(a => a.Frame < now).ToList();
            Answers.RemoveAll(a => a.Frame < now);
            foreach (var a in due) Report(a.Done, a.Result, a.Object);
        }

        private static void Second()
        {
            foreach (var kv in Live.Where(kv => kv.Value.Wdo == null).ToList()) { kv.Value.Gone = true; Live.Remove(kv.Key); }
            // Deleted while its replacement was loading, and the replacement never came: this one is still standing there.
            foreach (var kv in Live.Where(kv => kv.Value.DeleteBy > 0f && Time.realtimeSinceStartup >= kv.Value.DeleteBy).ToList())
            {
                Live.Remove(kv.Key);
                var net = kv.Value.Wdo.networkObject;
                if (net != null) net.Destroy();
                Warn($"the game never replaced {kv.Value.Wdo.name}; deleted the old one");
            }
            // The game sets isKinematic itself while it unloads a scene, so a fixed object is only ever made kinematic again.
            // One on a hinge is the other way round: its hinge holds it (KeepHung).
            foreach (var h in Live.Values)
            {
                if (!h.Fixed || h.Held || !h.Wdo.gameObject.scene.isLoaded) continue;
                var d = h.Wdo.GetComponent<DynamicObject>();
                var body = d == null ? null : d.GetRigidbody();
                if (body == null) continue;
                if (h.Hung) { KeepHung(h, body); continue; }
                if (body.isKinematic) continue;
                body.isKinematic = true;
                if (!h.Refixed) Warn($"something let the fixed {h.Wdo.name} loose; held again (only the first time is logged per object)");
                h.Refixed = true;
            }
            SecondTrees();
            SecondPlains();
            SecondStands();
        }

        // ------------------------------------------------------------------ fix, loosen, delete

        // A spawned piece is at home in every square that's loaded: PutDown moves it to that one's scene.
        internal static bool InHomeArea(ModWorldObject o, Vector3 position) =>
            o.H.Spawned ? AreaAt(position) != null
                : WorldManager.WorldToChunkSpace(position) == WorldManager.WorldToChunkSpace(o.H.Origin.Position);

        /// <summary>The name of the loaded square there, or null.</summary>
        internal static string AreaAt(Vector3 position)
        {
            // The empty world has no squares and no WorldManager: its one scene is home for the whole lawn.
            if (ModWorld.Kind == WorldKind.Empty)
            {
                if (!EmptyWorldRules.InArea(position.x, position.z)) return null;
                var scene0 = SceneManager.GetActiveScene();
                return scene0.IsValid() && scene0.isLoaded ? scene0.name : null;
            }
            if (!UnitySingleton<WorldManager>.InstanceExists) return null;
            var world = UnitySingleton<WorldManager>.Instance;
            var chunk = WorldManager.WorldToChunkSpace(position);
            // Outside the grid no square ever loads, and the island's own scene is what's there.
            if (!world.IsChunkValid(chunk))
            {
                if (ModWorld.Kind != WorldKind.Island) return null;
                var active = SceneManager.GetActiveScene();
                return active.IsValid() && active.isLoaded ? active.name : null;
            }
            // Loaded says yes before the scene is there; the scene stays loaded while the square unloads. Both can be true
            // together, for a scene on its way out when somebody is back at once: SquareWatch knows those.
            if (!world.IsChunkLoaded(chunk)) return null;
            var scene = world.GetSceneByChunk(chunk);
            return scene.IsValid() && scene.isLoaded && !SquareWatch.Leaving(scene) ? scene.name : null;
        }

        // The scene of the grid square there; none in the empty world, without a WorldManager and outside the grid.
        private static Scene SquareAt(Vector3 position)
        {
            if (ModWorld.Kind == WorldKind.Empty || !UnitySingleton<WorldManager>.InstanceExists) return default;
            var world = UnitySingleton<WorldManager>.Instance;
            var chunk = WorldManager.WorldToChunkSpace(position);
            return world.IsChunkValid(chunk) ? world.GetSceneByChunk(chunk) : default;
        }

        /// <summary>The loaded squares of the grid, added to <paramref name="into"/>.</summary>
        internal static void LoadedSquares(ICollection<Vector2Int> into)
        {
            if (!UnitySingleton<WorldManager>.InstanceExists) return;
            var world = UnitySingleton<WorldManager>.Instance;
            // Asked square by square: the game's own set is another type on each edition.
            int extent = world.GetWorldExtents();
            for (int x = -extent; x < extent; x++)
                for (int y = -extent; y < extent; y++)
                {
                    var chunk = new Vector2Int(x, y);
                    if (world.IsChunkLoaded(chunk)) into.Add(chunk);
                }
        }

        internal static void KeptSquares(ICollection<Vector2Int> into)
        {
            if (!UnitySingleton<WorldManager>.InstanceExists) return;
            var kept = UnitySingleton<WorldManager>.Instance.GetKeepChunksLoaded();
            if (kept == null) return;
            for (int i = 0; i < kept.Count; i++) into.Add(kept[i]);
        }

        // A spawned piece outside the grid would otherwise be removed with whatever square the game thinks it's in.
        private static void KeepOutsideGrid(Handle h, Vector3 position)
        {
            if (!UnitySingleton<WorldManager>.InstanceExists) return;
            bool square = UnitySingleton<WorldManager>.Instance.IsChunkValid(WorldManager.WorldToChunkSpace(position));
            if (h.Wdo.IsAllowedSceneChange() != square) h.Wdo.SetAllowedSceneChanged(square);
        }

        internal static bool IsGrabbed(ModWorldObject o)
        {
            if (o.H.Stand != null || o.H.IsPlain || o.H.Tree != null || !o.IsValid) return false;
            var d = o.H.Wdo.GetComponent<DynamicObject>();
            return d != null && d.HasGrabbers();
        }

        internal static string SceneBelow(Vector3 position)
        {
            ReadScanMask();
            var from = new Ray(position + Vector3.up * 0.5f, Vector3.down);
            int n = GameArrays.RaycastNonAlloc(from, Hits, 20.5f, scanMask & ~(1 << 2), QueryTriggerInteraction.Ignore);
            Collider nearest = null;
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var c = Hits[i].collider;
                // A loose piece or a vehicle is in another scene than the floor it stands on.
                if (c == null || c.attachedRigidbody != null || c.GetComponentInParent<PlayerCharacter>() != null || Hits[i].distance >= best) continue;
                nearest = c;
                best = Hits[i].distance;
            }
            return nearest == null ? null : nearest.gameObject.scene.name;
        }

        private static bool CanChange(ModWorldObject o, out DynamicObject d, out Rigidbody body)
        {
            d = null; body = null;
            if (!Net.IsAuthority || !o.IsValid) return false;
            d = o.H.Wdo.GetComponent<DynamicObject>();
            body = d == null ? null : d.GetRigidbody();
            return body != null;
        }

        internal static bool Fix(ModWorldObject o, Vector3? position, Quaternion? rotation)
        {
            if (o.H.Stand != null) return FixStand(o, position, rotation);
            if (o.H.IsPlain) return FixPlain(o, position, rotation);
            if (o.H.Tree != null) return FixTree(o, position, rotation);
            if (o.H.Held || !CanChange(o, out var d, out var body)) return false;
            var t = o.H.Wdo.gameObject.transform;
            if (!InHomeArea(o, t.position) || position.HasValue && !InHomeArea(o, position.Value)) return false;
            d.ForceUngrabAll();
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            // One on a hinge may stand open: without a place of its own it's fixed where it's shut.
            var p = position ?? (o.H.Hung ? o.H.ShutAt : t.position);
            var r = rotation ?? (o.H.Hung ? o.H.ShutTurn : t.rotation);
            if (p != t.position || r != t.rotation) o.H.Moved = true;
            t.SetPositionAndRotation(p, r);
            if (body.transform == t) { body.position = p; body.rotation = r; }
            body.isKinematic = true;
            d.SetOverrideDestroyInWater(true);
            if (!o.H.Fixed) o.H.MovedBefore = o.H.Wdo.IsMoveSceneOnChunkChanged();
            o.H.Wdo.SetMoveSceneOnChunkChanged(false);
            o.H.Fixed = true;
            var hinge = HingeOf(body);
            if (hinge != null) Hang(o.H, body, hinge, p, r);
            return true;
        }

        // The loose doors: the root is the leaf, hung on the world. A frozen body ignores its hinge, its spring and every push,
        // so for these "stays put" means the hinge holds them.
        private static HingeJoint HingeOf(Rigidbody body)
        {
            foreach (var hinge in body.GetComponents<HingeJoint>())
                if (hinge != null && hinge.connectedBody == null) return hinge;
            return null;
        }

        // The body is at p, r and still kinematic.
        private static void Hang(Handle h, Rigidbody body, HingeJoint hinge, Vector3 p, Quaternion r)
        {
            // As the game's doors that work: nobody can tear it off.
            hinge.breakForce = float.PositiveInfinity;
            hinge.breakTorque = float.PositiveInfinity;
            // Anchored where it is now, as Reanchor does, also when an earlier put-down has switched the automatic anchor off.
            hinge.autoConfigureConnectedAnchor = false;
            hinge.axis = hinge.axis;
            hinge.connectedAnchor = hinge.transform.TransformPoint(hinge.anchor);
            h.Hung = true;
            h.ShutAt = p;
            h.ShutTurn = r;
            h.Moved = false;
            body.isKinematic = false;
            body.WakeUp();
        }

        // Once a second. Open is fine: only the place is checked, which also covers the game's Door.OnDisable putting the leaf
        // back where it was first made.
        private static void KeepHung(Handle h, Rigidbody body)
        {
            var t = h.Wdo.gameObject.transform;
            var hinge = HingeOf(body);
            if (hinge == null)
            {
                body.isKinematic = true;
                Place(t, body, h.ShutAt, h.ShutTurn);
                h.Hung = false;   // from here it's held as any fixed object
                Warn($"the fixed {h.Wdo.name} lost its hinge; held shut");
                return;
            }
            if (!body.isKinematic && Vector3.Distance(t.position, h.ShutAt) <= HungSlack) return;
            body.isKinematic = true;
            Place(t, body, h.ShutAt, h.ShutTurn);
            Hang(h, body, hinge, h.ShutAt, h.ShutTurn);
        }

        internal static bool Loosen(ModWorldObject o)
        {
            if (o.H.Stand != null) return LoosenStand(o);
            if (o.H.IsPlain || o.H.Tree != null || o.H.Held || !o.H.Fixed || !CanChange(o, out var d, out var body)) return false;
            o.H.Fixed = false;
            o.H.Wdo.SetMoveSceneOnChunkChanged(o.H.MovedBefore);
            d.SetOverrideDestroyInWater(false);
            if (o.H.Moved && !o.H.Hung) Reanchor(body);   // a hung one is anchored already, and may be open
            o.H.Moved = o.H.Hung = false;
            body.isKinematic = false;
            body.WakeUp();
            return true;
        }

        // A joint on the world (the loose doors, the Moving Block) holds its body where the object was first made: taken to
        // where it is now. Writing the axis again makes the present turn the joint's zero.
        private static void Reanchor(Rigidbody body)
        {
            foreach (var joint in body.GetComponents<Joint>())
            {
                if (joint == null || joint.connectedBody != null || !joint.autoConfigureConnectedAnchor) continue;
                joint.autoConfigureConnectedAnchor = false;
                joint.axis = joint.axis;
                joint.connectedAnchor = joint.transform.TransformPoint(joint.anchor);
            }
        }

        internal static bool Delete(ModWorldObject o)
        {
            if (o.H.Stand != null) return DeleteStand(o);
            if (o.H.IsPlain) return DeletePlain(o);
            if (o.H.Tree != null) return DeleteTree(o);
            // A destroy inside the frame the object registered never reaches players who join later.
            if (!CanChange(o, out var d, out _) || Time.frameCount <= o.H.RegisteredFrame) return false;
            var net = d.networkObject;
            if (net == null) return false;
            // A held piece goes back first (without colliders if someone stands there; it's destroyed either way).
            if (o.H.Held) CancelHold(o);
            d.ForceUngrabAll();
            if (o.H.Wdo.IsReplaced())
            {
                // Its replacement is still loading; destroying this one now would break the hand-over. The new one goes instead.
                o.H.DeleteWhenSeen = true;
                o.H.DeleteBy = Time.realtimeSinceStartup + RespawnWait;
                o.H.Gone = true;
                return true;
            }
            int key = o.H.Wdo.GetInstanceID();
            o.H.Gone = true;
            Live.Remove(key);
            net.Destroy();
            return true;
        }

        // ------------------------------------------------------------------ hold

        internal static bool Hold(ModWorldObject o)
        {
            var h = o.H;
            if (h.Stand != null) return HoldStand(o);
            if (h.IsPlain) return HoldPlain(o);
            if (h.Tree != null) return HoldTree(o);
            if (h.Held || !CanChange(o, out var d, out var body) || Time.frameCount <= h.RegisteredFrame || h.Wdo.IsReplaced()) return false;
            HoldCore(h, d, body);
            return true;
        }

        private static void HoldCore(Handle h, DynamicObject d, Rigidbody body)
        {
            d.ForceUngrabAll();
            var t = h.Wdo.gameObject.transform;
            if (h.Hung) Place(t, body, h.ShutAt, h.ShutTurn);   // picked up open, it goes back shut
            h.HeldFrom = t.position;
            h.HeldFromRotation = t.rotation;
            if (!body.isKinematic)
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            var solid = Solid(h.Wdo.gameObject);
            h.LocalBox = Measure(t, body, solid);   // before they're switched off: a disabled collider's bounds are empty
            h.HeldColliders = solid;
            h.Held = true;
            SetColliders(h, false);
            if (!h.Fixed) h.MovedBefore = h.Wdo.IsMoveSceneOnChunkChanged();
            h.Wdo.SetMoveSceneOnChunkChanged(false);
            d.SetOverrideDestroyInWater(true);
        }

        /// <summary>The colliders' box with the rotation taken out, relative to the pivot.</summary>
        private static Bounds Measure(Transform t, Rigidbody body, List<Collider> solid)
        {
            if (solid.Count == 0) return new Bounds();
            var position = t.position;
            var rotation = t.rotation;
            Place(t, body, position, Quaternion.identity);
            Physics.SyncTransforms();
            var box = solid[0].bounds;
            foreach (var c in solid) box.Encapsulate(c.bounds);
            Place(t, body, position, rotation);
            Physics.SyncTransforms();
            box.center -= position;
            return box;
        }

        private static void Place(Transform t, Rigidbody body, Vector3 position, Quaternion rotation)
        {
            t.SetPositionAndRotation(position, rotation);
            if (body == null || body.transform != t) return;
            body.position = position;
            body.rotation = rotation;
        }

        private static void SetColliders(Handle h, bool on)
        {
            if (h.HeldColliders == null) return;
            foreach (var c in h.HeldColliders)
                if (c != null) c.enabled = on;
        }

        internal static bool MoveHeld(ModWorldObject o, Vector3 position, Quaternion rotation)
        {
            if (o.H.Stand != null) return MoveHeldStand(o, position, rotation);
            if (o.H.IsPlain) return MoveHeldPlain(o, position, rotation);
            if (o.H.Tree != null) return MoveHeldTree(o, position, rotation);
            // Never out of its home square: in one that isn't loaded the game destroys it.
            if (!o.H.Held || o.H.Cancelling || !CanChange(o, out _, out var body) || !InHomeArea(o, position)) return false;
            Place(o.H.Wdo.gameObject.transform, body, position, rotation);
            return true;
        }

        internal static ModRespawnResult PutDown(ModWorldObject o, Vector3 position, Quaternion rotation, Func<ModPlayer, bool> mayStepAside)
        {
            var h = o.H;
            if (h.Stand != null) return PutDownStand(o, position, rotation, mayStepAside);
            if (h.IsPlain) return PutDownPlain(o, position, rotation, mayStepAside);
            if (h.Tree != null) return PutDownTree(o, position, rotation, mayStepAside);
            h.BlockedBy = null;
            if (!h.Held || h.Cancelling || !CanChange(o, out var d, out var body)) return ModRespawnResult.Failed;
            if (!InHomeArea(o, position)) return ModRespawnResult.Blocked;
            // A tracked piece would be moved into its own square's scene while that one is still being removed.
            if (!h.Spawned && SquareWatch.Leaving(SceneManager.GetSceneByName(h.Origin.Scene))) return ModRespawnResult.Blocked;
            var t = h.Wdo.gameObject.transform;
            var from = t.position;
            var fromRotation = t.rotation;
            bool done = false;
            // Colliders on, room made and colliders off again all happen in this call, so physics never sees the overlap.
            try
            {
                Place(t, body, position, rotation);
                SetColliders(h, true);
                var moved = StepAside(h.Wdo.gameObject, h, mayStepAside);
                if (!MakeRoom(h.Wdo.gameObject, h, ignoreFixed: true))
                {
                    StepBack(moved);
                    return ModRespawnResult.Blocked;
                }
                if (h.Spawned) KeepOutsideGrid(h, position);
                // Carried back from another square it still belongs to that one's scene, and would go when that unloads.
                // A spawned piece belongs to the square it's put down in.
                var home = SceneManager.GetSceneByName(h.Spawned ? AreaAt(position) : h.Origin.Scene);
                if (home.IsValid() && home.isLoaded && t.parent == null && !h.Wdo.IsOrignalObject() && h.Wdo.gameObject.scene.name != home.name)
                    SceneManager.MoveGameObjectToScene(h.Wdo.gameObject, home);
                h.Held = false;
                if (!h.Fixed) h.Wdo.SetMoveSceneOnChunkChanged(h.MovedBefore);   // Fix saves what it finds here
                done = Fix(o, position, rotation);
                return done ? ModRespawnResult.Done : ModRespawnResult.Failed;
            }
            finally
            {
                if (done)
                {
                    h.HeldColliders = null;
                    h.PutOnce = true;
                    if (!h.Hung) h.Moved = true;   // a hung one has its anchor where it now is
                }
                else
                {
                    h.Held = true;
                    SetColliders(h, false);
                    h.Wdo.SetMoveSceneOnChunkChanged(false);
                    d.SetOverrideDestroyInWater(true);
                    Place(t, body, from, fromRotation);
                }
            }
        }

        /// <summary>
        /// Every held object back to where it was, in this call, whatever stands there. Then, before any physics step, the local
        /// characters in them are moved clear, a vehicle in the way goes to the nearest free ground (<see cref="ClearCars"/>),
        /// and what else was in the way is pushed out slowly.
        /// </summary>
        internal static void PutBackAll(IReadOnlyList<ModWorldObject> held)
        {
            if (held == null) return;
            var back = new List<Collider>();
            foreach (var o in held)
            {
                try
                {
                    if (o == null || !o.IsValid || !o.H.Held) continue;
                    o.H.Force = true;
                    CancelHold(o, null, true);
                    if (!o.H.Held && o.IsValid) back.AddRange(Solid(o.H.GameObject()));
                }
                catch (Exception e) { Error("putting a held object back failed: " + e); }
            }
            Physics.SyncTransforms();
            ClearPlayers(back);
            ClearCars(back);
            Soften();
        }

        private const float SoftSpeed = 3f, SoftFor = 3f;   // the game's default is 10 m/s: a car would be shot out
        private static readonly HashSet<Rigidbody> Pushed = new HashSet<Rigidbody>();   // in the way of something forced back
        private static readonly Dictionary<Rigidbody, (float was, float until)> Softened = new Dictionary<Rigidbody, (float, float)>();

        // Only MakeRoom fills Pushed, and it leaves claimed bodies out. Anything else that moves what's in the way (a car, its
        // driver, a trailer) has to skip them too: PhysicsFeature.IsClaimed.
        private static void Soften()
        {
            foreach (var body in Pushed) Slow(body);
            Pushed.Clear();
        }

        private static void Slow(Rigidbody body)
        {
            if (body == null || body.isKinematic) return;
            float was = Softened.TryGetValue(body, out var s) ? s.was : body.maxDepenetrationVelocity;
            Softened[body] = (was, Time.realtimeSinceStartup + SoftFor);
            body.maxDepenetrationVelocity = Mathf.Min(was, SoftSpeed);
        }

        private static void Harden()
        {
            if (Softened.Count == 0) return;
            // A vehicle still waiting for a place keeps its limit.
            foreach (var kv in Softened.Where(kv => Time.realtimeSinceStartup >= kv.Value.until && !Waits(kv.Key)).ToList())
            {
                if (kv.Key != null) kv.Key.maxDepenetrationVelocity = kv.Value.was;
                Softened.Remove(kv.Key);
            }
        }

        internal static void CancelHold(ModWorldObject o, Func<ModPlayer, bool> mayStepAside = null, bool force = false)
        {
            var h = o.H;
            if (!h.Held) return;
            force |= h.Force;
            if (force) mayStepAside = null;
            if (h.Stand != null) { CancelStand(o, mayStepAside, force); return; }
            if (h.IsPlain) { CancelPlain(o, mayStepAside, force); return; }
            if (h.Tree != null) { CancelTree(o, mayStepAside, force); return; }
            if (h.Spawned && !h.PutOnce) return;   // it has no place to go back to: the caller deletes it
            if (!CanChange(o, out var d, out var body))
            {
                if (!o.IsValid) h.Held = h.Cancelling = false;   // gone: nothing to put back
                return;
            }
            Place(h.Wdo.gameObject.transform, body, h.HeldFrom, h.HeldFromRotation);
            SetColliders(h, true);
            StepAside(h.Wdo.gameObject, h, mayStepAside);
            // Someone may stand there now: switching the colliders on would fling them. Wait without them (the pump retries).
            if (!MakeRoom(h.Wdo.gameObject, h, ignoreFixed: true, quiet: h.Cancelling, force: force))
            {
                SetColliders(h, false);
                h.Cancelling = true;
                return;
            }
            h.Held = h.Cancelling = false;
            h.HeldColliders = null;
            if (h.Fixed)
            {
                // Still kinematic unless it has a hinge, and kept in its square and out of the water as a fixed piece is.
                var hinge = HingeOf(body);
                if (hinge != null) Hang(h, body, hinge, h.HeldFrom, h.HeldFromRotation);
                return;
            }
            h.Wdo.SetMoveSceneOnChunkChanged(h.MovedBefore);
            d.SetOverrideDestroyInWater(false);
            body.isKinematic = false;
            body.WakeUp();
        }

        // ------------------------------------------------------------------ respawn

        internal static void Respawn(ModWorldOrigin origin, Action<ModRespawnResult, ModWorldObject> done)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (!Active || !Net.IsAuthority || !SceneIsLoaded(origin.Scene)) { ReportFailedLater(done); return; }
            if (origin.PrefabId == ModWorldObjects.ChristmasTree) { RespawnTree(origin, done); return; }
            Request(new Respawning
            {
                Origin = origin, Done = done, Load = SceneLoad(origin.Scene), Deadline = Time.realtimeSinceStartup + RespawnWait,
            });
        }

        internal static bool IsKnown(string prefabId)
        {
            if (!Guid.TryParse(prefabId, out var id) || !HawkNetworkManager.InstanceExists) return false;
            var manager = HawkNetworkManager.DefaultInstance;
            return manager != null && manager.GetNetworkAssetReference(GameGuids.ToGame(id)) != null;   // what the game's spawn asks
        }

        internal static void Spawn(string prefabId, Vector3 position, Quaternion rotation, Action<ModRespawnResult, ModWorldObject> done,
            Action<GameObject> prepare = null)
        {
            var id = Normalize(prefabId);
            if (!Active || !Net.IsAuthority || id.Length != 32 || AreaAt(position) == null) { ReportFailedLater(done); return; }
            var origin = new ModWorldOrigin { Scene = "", PrefabId = id, Position = position, Rotation = rotation };
            Request(new Respawning { Origin = origin, Done = done, Prepare = prepare, Fresh = true, Deadline = Time.realtimeSinceStartup + RespawnWait });
        }

        private static void Request(Respawning s)
        {
            var origin = s.Origin;
            var done = s.Done;
            try
            {
                if (spawn == null)
                    spawn = ModInterop.Method(typeof(NetworkPrefab), "SpawnNetworkPrefab",
                        typeof(string), typeof(Action<HawkNetworkBehaviour>), typeof(Vector3?), typeof(Quaternion?));
                if (spawn == null) { ReportFailedLater(done); return; }
                Spawns.Add(s);
                // No owner, in the chunk system (the default), and the transform sent: else a guest's game makes it at (0, 0, 0).
                ModInterop.Call(spawn, null, origin.PrefabId, (Action<HawkNetworkBehaviour>)(nb => Spawned(s, nb)), origin.Position, origin.Rotation,
                    null, true, true);
            }
            catch (Exception e)
            {
                Error($"spawning {origin.PrefabId} failed: {e}");
                if (!s.Over) { s.Over = true; Spawns.Remove(s); ReportFailedLater(done); }
            }
        }

        private static void Spawned(Respawning s, HawkNetworkBehaviour nb)
        {
            bool late = s.Over, owed = !late;   // owed: nothing has answered or queued done yet
            s.Over = true;
            try
            {
                var w = nb == null ? null : nb.GetComponent<WorldDynamicObject>();
                bool unloaded = s.Fresh ? AreaAt(s.Origin.Position) == null
                    : !SceneIsLoaded(s.Origin.Scene) || SceneLoad(s.Origin.Scene) != s.Load;
                if (late || unloaded || w == null)
                {
                    // Already answered with null, or about to be: nobody knows about this one, so it goes.
                    ThrowAway(nb);
                    if (owed) { owed = false; ReportFailedLater(s.Done); }
                    return;
                }
                if (s.Fresh)
                {
                    var d = w.GetComponent<DynamicObject>();
                    var body = d == null ? null : d.GetRigidbody();
                    if (body != null && s.Prepare != null)
                    {
                        try
                        {
                            s.Prepare(w.gameObject);
                            // It may have changed or removed components.
                            d = w == null ? null : w.GetComponent<DynamicObject>();
                            body = d == null ? null : d.GetRigidbody();
                        }
                        catch (Exception e)
                        {
                            Error($"the prepare of a spawn of {s.Origin.PrefabId} by {WorldEvents.Owner(s.Prepare)} failed: {e}");
                            body = null;
                        }
                    }
                    if (body == null)
                    {
                        ThrowAway(nb);
                        owed = false;
                        ReportFailedLater(s.Done);
                        return;
                    }
                    var piece = Add(w, s.Origin, s.Done);
                    owed = false;
                    piece.Spawned = true;
                    HoldCore(piece, d, body);   // in the air without colliders, so it can't push anyone
                    KeepOutsideGrid(piece, s.Origin.Position);
                    return;
                }
                bool room = MakeRoom(w.gameObject, null);
                var h = Add(w, s.Origin, s.Done);
                owed = false;
                if (room) return;
                // Gone again next frame, answered with Blocked; until then it touches nothing.
                h.Blocked = true;
                foreach (var c in Solid(w.gameObject)) c.enabled = false;
            }
            catch (Exception e)
            {
                Error("taking over a spawned object failed: " + e);
                if (owed) ReportFailedLater(s.Done);
            }
        }

        // Off first: destroyed objects live to the end of the frame, and nothing on this one may start or touch anything.
        private static void ThrowAway(HawkNetworkBehaviour nb)
        {
            if (nb == null || nb.networkObject == null) return;
            nb.gameObject.SetActive(false);
            nb.networkObject.Destroy();
        }

        // Less than this counts as touching: the scene files' own furniture overlaps by up to 0.044 m.
        private const float Touching = 0.05f, LiftStep = 0.05f;

        /// <summary>
        /// Before a respawned piece meets physics: loose things in its place are lifted straight up, together, until they're
        /// clear of it. False when something there can't be lifted (a player, a vehicle, a fixed piece) or has no room above;
        /// then nothing has moved. <paramref name="ignoreFixed"/>: fixed pieces don't count (a chair may touch a fixed table).
        /// <paramref name="mustLift"/> false: loose things that can't be lifted out of the way don't block, physics pushes them out.
        /// A body another mod has claimed (ModPhysics) is never lifted or pushed: it counts as one that can't be lifted.
        /// <paramref name="force"/>: nothing blocks. What can't be lifted goes to <see cref="Pushed"/>, players are the caller's
        /// (ClearPlayers), and loose things are lifted 1 m at most.
        /// </summary>
        private static bool MakeRoom(GameObject piece, Handle handle, bool ignoreFixed = false, bool quiet = false, float maxLift = float.MaxValue,
            bool mustLift = true, bool force = false)
        {
            if (force) { mustLift = false; maxLift = PlainLift; }
            try
            {
                Physics.SyncTransforms();
                var own = Solid(piece);
                if (own.Count == 0) return true;
                var box = own[0].bounds;
                foreach (var c in own) box.Encapsulate(c.bounds);

                var bodies = new List<Rigidbody>();
                var parts = new List<Collider>();
                foreach (var c in Physics.OverlapBox(box.center, box.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (c == null || own.Any(o => o == c) || parts.Any(p => p == c) || !own.Any(o => Depth(o, c, 0f) > Touching)) continue;
                    var body = c.attachedRigidbody;
                    bool player = c.GetComponentInParent<PlayerCharacter>() != null;
                    // Walls, floors, doors: they were there with the original too.
                    if (!player && (body == null || body.isKinematic && !IsFixedPiece(body))) continue;
                    if (!player && ignoreFixed && IsFixedPiece(body)) continue;
                    bool claimed = !player && PhysicsFeature.IsClaimed(body, out _, out _);   // another mod's: never touched
                    if (player || claimed || !CanLift(body))
                    {
                        if (!force) return Blocked(piece, handle, c, quiet);
                        if (!player && !claimed) Pushed.Add(body);
                        continue;
                    }
                    bodies.Add(body);
                    parts.AddRange(Solid(body.gameObject));
                }
                if (bodies.Count == 0) return true;

                float up = LiftStep;
                while (true)
                {
                    if (up > maxLift || up > box.max.y - parts.Min(p => p.bounds.min.y) + 2f * LiftStep) return !mustLift || Blocked(piece, handle, parts[0], quiet);
                    if (parts.Any(p => own.Any(o => Depth(o, p, up) > 0f))) { up += LiftStep; continue; }
                    // The first height clear of the piece. What lies on top of the lifted things goes up with them.
                    Rigidbody more = null;
                    foreach (var p in parts)
                    {
                        foreach (var c in Physics.OverlapBox(p.bounds.center + Vector3.up * up, p.bounds.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                        {
                            if (c == null || own.Any(o => o == c) || parts.Any(x => x == c) || Depth(c, p, up) <= Touching) continue;
                            var body = c.attachedRigidbody;
                            if (ignoreFixed && body != null && IsFixedPiece(body)) continue;
                            if (body == null || c.GetComponentInParent<PlayerCharacter>() != null || !CanLift(body) || PhysicsFeature.IsClaimed(body, out _, out _)) return !mustLift || Blocked(piece, handle, c, quiet);
                            more = body;
                            break;
                        }
                        if (more != null) break;
                    }
                    if (more == null) break;
                    bodies.Add(more);
                    parts.AddRange(Solid(more.gameObject));
                }
                foreach (var body in bodies)
                {
                    var to = body.position + Vector3.up * up;
                    body.velocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                    body.transform.position = to;
                    body.position = to;
                    body.WakeUp();
                    ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}{body.name} was in the place of {piece.name}: lifted {up:F2} m");
                }
                Physics.SyncTransforms();
                return true;
            }
            catch (Exception e) { Error("making room for a respawned object failed: " + e); return true; }
        }

        private static bool Blocked(GameObject piece, Handle handle, Collider by, bool quiet)
        {
            var body = by.attachedRigidbody;
            var character = by.GetComponentInParent<PlayerCharacter>();
            if (character != null && handle != null) handle.BlockedBy = Players.For(character.GetPlayerController());
            if (!quiet) ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}{piece.name} can't come back: {(body != null ? body.name : by.name)} is in the way "
                + $"(it spans {by.bounds.min.ToString("F2")} to {by.bounds.max.ToString("F2")}; the piece's place is {piece.transform.position.ToString("F2")})");
            return false;
        }

        private static List<Collider> Solid(GameObject go) =>
            go.GetComponentsInChildren<Collider>().Where(c => c != null && c.enabled && !c.isTrigger).ToList();

        /// <summary>How deep b, moved up, would be in a; 0 when they don't overlap.</summary>
        private static float Depth(Collider a, Collider b, float up) =>
            Physics.ComputePenetration(a, a.transform.position, a.transform.rotation,
                b, b.transform.position + Vector3.up * up, b.transform.rotation, out _, out float depth) ? depth : 0f;

        private static bool IsFixedPiece(Rigidbody body) =>
            Live.Values.Any(h => h.Fixed && h.Wdo != null && body.transform.IsChildOf(h.Wdo.gameObject.transform));

        /// <summary>A plain loose object that nobody holds.</summary>
        private static bool CanLift(Rigidbody body)
        {
            if (body.isKinematic || body.GetComponent<Joint>() != null) return false;
            var d = body.GetComponentInParent<DynamicObject>();
            return d != null && d.GetComponent<WorldDynamicObject>() != null && !d.HasGrabbers() && d.GetComponentsInChildren<Rigidbody>().Length == 1;
        }

        // ------------------------------------------------------------------ pointing

        internal static ModWorldObject Near(ModPlayer player, float range, ModWorldObject current, Func<ModWorldObject, bool> accept)
        {
            if (player == null || !player.IsLocal || !player.IsValid) return null;
            var controller = player.GameController as PlayerController ?? ModInterop.As<PlayerController>(player.GameController);
            if (controller == null) return null;
            var character = controller.GetPlayerTransform();
            if (character == null) return null;
            var hips = character.position;

            Vector3? forward = null;
            foreach (var cam in ModCameras.All)
                if (cam.IsValid && player.Equals(cam.Player)) { forward = cam.Camera.transform.forward; break; }
            if (forward == null) return null;
            var look = new Vector3(forward.Value.x, 0f, forward.Value.z);
            ReadScanMask();

            Candidate? best = null, kept = null;
            foreach (var h in accept == null ? Handles() : Handles().ToList())   // accept is the mod's code
            {
                if (!h.Announced || !h.Object.IsValid) continue;
                var go = h.GameObject();
                if ((go.transform.position - hips).sqrMagnitude > (range + FarSlack) * (range + FarSlack)) continue;
                if (accept != null && !accept(h.Object)) continue;
                if (!Score(go, hips, look, range, out float score)) continue;
                var c = new Candidate { H = h, Score = score };
                if (best == null || score < best.Value.Score) best = c;
                if (current != null && h.Object == current) kept = c;
            }
            if (best == null) return null;
            if (kept != null && best.Value.Score > kept.Value.Score - Stickiness) return kept.Value.H.Object;
            return best.Value.H.Object;
        }

        private static void ReadScanMask()
        {
            if (scanMask == 0) scanMask = ~LayerMask.GetMask("Audio", "Ragdoll", "OnlyRagdoll", "Tunnel");
        }

        /// <summary>The layers pointing finds: also without Ignore Raycast.</summary>
        private static int PointMask()
        {
            ReadScanMask();
            return scanMask & ~(1 << 2);
        }

        /// <summary>The nearest solid thing along the ray that isn't a player's character.</summary>
        private static bool Cast(Ray ray, float range, out RaycastHit nearest)
        {
            nearest = default;
            bool any = false;
            int n = GameArrays.RaycastNonAlloc(ray, Hits, range, PointMask(), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = Hits[i].collider;
                if (c == null || c.GetComponentInParent<PlayerCharacter>() != null || any && Hits[i].distance >= nearest.distance) continue;
                nearest = Hits[i];
                any = true;
            }
            return any;
        }

        internal static ModWorldObject At(Ray ray, float range, Func<ModWorldObject, bool> accept)
        {
            bool solid = Cast(ray, range, out var hit);
            // A standing thing with nothing solid that the ray can hit is found by the box round what it shows, when that's nearer.
            var h = Boxed.Count > 0 ? BoxedAt(ray, solid ? hit.distance : range) : null;
            if (h == null)
            {
                if (!solid) return null;
                var t = hit.collider.transform;
                // A mod's own object is looked up by its root first: a town of them mustn't cost a walk through the others.
                int root = t.root.gameObject.GetInstanceID();
                if ((!Plains.TryGetValue(root, out h) && !Stands.TryGetValue(root, out h)) || !h.Object.IsValid)
                    h = Holder(t);
            }
            return h == null || accept != null && !accept(h.Object) ? null : h.Object;
        }

        /// <summary>The nearest of <see cref="Boxed"/> whose box the ray goes into before <paramref name="limit"/>, or null.</summary>
        private static Handle BoxedAt(Ray ray, float limit)
        {
            Handle found = null;
            for (int i = 0; i < Boxed.Count; i++)
            {
                var h = Boxed[i];
                if (h.Held || !h.Announced || !h.Object.IsValid) continue;
                Bounds? shown = null;
                foreach (var r in h.Stand.Shown)
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var b = r.bounds;
                    if (b.size != Vector3.zero) shown = With(shown, b);
                }
                // Nothing to see at the moment: a small box at its pivot.
                var box = shown ?? new Bounds(h.GameObject().transform.position, Vector3.zero);
                if (!ShownBox.Entry(ray.origin, ray.direction, box.min, box.max, ShownMinSide, limit, out float d)) continue;
                found = h;
                limit = d;
            }
            return found;
        }

        /// <summary>The object <paramref name="t"/> is part of, or null: the nearest of its parents that's one.</summary>
        private static Handle Holder(Transform t)
        {
            if (byObjectFrame != Time.frameCount)
            {
                byObjectFrame = Time.frameCount;
                ByObject.Clear();
                foreach (var x in Handles())
                {
                    if (!x.Announced || !x.Object.IsValid) continue;
                    int id = x.GameObject().GetInstanceID();
                    if (!ByObject.ContainsKey(id)) ByObject[id] = x;
                }
            }
            for (; t != null; t = t.parent)
            {
                int id = t.gameObject.GetInstanceID();
                if ((Stands.TryGetValue(id, out var h) || ByObject.TryGetValue(id, out h)) && h.Object.IsValid) return h;
            }
            return null;
        }

        internal static bool Surface(Ray ray, float range, out Vector3 point, out Vector3 normal)
        {
            bool any = Cast(ray, range, out var hit);
            point = any ? hit.point : Vector3.zero;
            normal = any ? hit.normal : Vector3.zero;
            return any;
        }

        internal static bool Ground(Vector3 from, float down, out float height)
        {
            height = 0f;
            bool any = false;
            float best = 0f;
            var hits = Physics.RaycastAll(from, Vector3.down, down, PointMask(), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                var c = hit.collider;
                if (c == null || any && hit.distance >= best || c.attachedRigidbody != null || c.GetComponentInParent<PlayerCharacter>() != null || Placed(c.transform)) continue;
                best = hit.distance;
                height = hit.point.y;
                any = true;
            }
            return any;
        }

        /// <summary><paramref name="t"/> is part of a tracked object.</summary>
        private static bool Placed(Transform t)
        {
            if (Holder(t) != null) return true;
            for (; t != null; t = t.parent)
                if (Plains.ContainsKey(t.gameObject.GetInstanceID())) return true;
            return false;
        }

        private static bool Score(GameObject go, Vector3 hips, Vector3 look, float range, out float score)
        {
            score = 0f;
            float d = float.MaxValue;
            var nearest = Vector3.zero;
            Bounds? box = null;
            foreach (var c in go.GetComponentsInChildren<Collider>())
            {
                if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                var b = c.bounds;
                if (!c.isTrigger)
                {
                    if (box == null) box = b;
                    else { var all = box.Value; all.Encapsulate(b); box = all; }
                }
                if ((scanMask & (1 << c.gameObject.layer)) == 0) continue;
                if (b.max.y < hips.y - BandBelow || b.min.y > hips.y + BandAbove) continue;
                var probe = new Vector3(hips.x, Mathf.Clamp(hips.y, b.min.y, b.max.y), hips.z);
                Vector3 q;
                var mesh = ModInterop.As<MeshCollider>(c);
                try { q = mesh != null && !mesh.convex ? b.ClosestPoint(probe) : c.ClosestPoint(probe); }
                catch { q = b.ClosestPoint(probe); }
                float dx = q.x - hips.x, dz = q.z - hips.z;
                float away = Mathf.Sqrt(dx * dx + dz * dz);
                if (away < d) { d = away; nearest = q; }
            }
            if (d > range) return false;

            var centre = box?.center ?? go.transform.position;
            float angle;
            bool over = box != null && hips.x >= box.Value.min.x && hips.x <= box.Value.max.x
                        && hips.z >= box.Value.min.z && hips.z <= box.Value.max.z && hips.y >= box.Value.min.y;
            if (over) angle = InsideAngle;
            else angle = Vector3.Angle(look, new Vector3(centre.x - hips.x, 0f, centre.z - hips.z));
            if (angle > MaxAngle) return false;

            var eye = hips + Vector3.up * EyeAbove;
            if (!Clear(eye, centre, go.transform) && !Clear(eye, nearest, go.transform)) return false;
            score = angle + PerMetre * d;
            return true;
        }

        private static bool Clear(Vector3 from, Vector3 to, Transform own)
        {
            var way = to - from;
            float length = way.magnitude;
            if (length < 0.01f) return true;
            int n = GameArrays.RaycastNonAlloc(new Ray(from, way / length), Hits, length, scanMask & ~(1 << 2), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = Hits[i].collider;
                if (c == null || c.transform.IsChildOf(own) || c.GetComponentInParent<PlayerCharacter>() != null) continue;
                return false;
            }
            return true;
        }
    }
}
