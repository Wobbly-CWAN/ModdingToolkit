using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// The Christmas trees: scenery that's part of their square's mesh <c>Props</c>. A tree's object has only its collider,
    /// so its picture is cut out of the mesh (read back from the graphics card) once per square: a mesh without any tree,
    /// and one per tree, drawn as a child of the tree's object. After that, moving a tree only moves that object.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        private const string TreeLog = Log + "[tree] ";
        private const string PropsName = "Props", StarName = "YellowLight";
        private const int SmallTree = 1445, LargeTree = 1543, StarTriangles = 20;

        /// <summary>One tree of a loaded square. It outlives its handles: a deleted tree's object stays.</summary>
        internal sealed class TreeRecord
        {
            internal Transform Root;
            internal Collider Capsule;
            internal float Scale;
            internal ModWorldOrigin Origin;
            internal Handle Handle;
            internal GameObject Visual, Star;   // set once the square is cut
            internal bool Cant;
        }

        // A mesh without the trees. Mesh null: nothing is left of it. Vertices, Indices and At name the renderer it replaces.
        private sealed class CutRest { internal string Name; internal int Vertices; internal long Indices; internal Vector3 At; internal Mesh Mesh; }
        private sealed class CutTree { internal Mesh Tree, Star; internal int From, StarFrom = -1; }
        private sealed class CutScene
        {
            internal Scene Scene;
            internal readonly List<CutRest> Rests = new List<CutRest>();
            internal readonly Dictionary<string, CutTree> Trees = new Dictionary<string, CutTree>(StringComparer.Ordinal);
            internal readonly List<Mesh> Made = new List<Mesh>();
        }
        private sealed class CutJob
        {
            internal string Scene;
            internal int Load;
            internal List<TreeRecord> Trees;
            internal readonly List<Renderer> Uses = new List<Renderer>();
            internal readonly CutScene Cut = new CutScene();
            internal IEnumerator Steps;
        }

        private static readonly List<TreeRecord> Trees = new List<TreeRecord>();
        private static readonly List<CutJob> Jobs = new List<CutJob>();
        private static readonly Dictionary<string, CutScene> Cuts = new Dictionary<string, CutScene>(StringComparer.Ordinal);
        private static readonly List<CutScene> Dead = new List<CutScene>();   // freed once their scenes are gone
        private static bool cutting;

        // For tests: pretend a guest is there; make the next cut fail (1: reading, 2: drawing it).
        internal static bool PretendGuest;
        internal static int PrepareFault;

        // HasGuests covers a guest who has connected but has no character yet, so isn't in Players.
        internal static bool CanChangeScenery => Net.IsAuthority && !PretendGuest && !Net.HasGuests && Net.Players.All(p => p.IsLocal);

        private static IEnumerable<Handle> Handles() => Live.Values.Concat(Trees.Select(t => t.Handle)).Concat(HeldPlains);

        private static void FindTrees(Scene scene, SceneData data)
        {
            if (!Tracked.Contains(ModWorldObjects.ChristmasTree)) return;
            if (!scene.name.StartsWith("WobblyIsland_", StringComparison.Ordinal) || scene.name.StartsWith("WobblyIsland_Special_", StringComparison.Ordinal)) return;
            Trees.RemoveAll(t => { bool old = t.Origin.Scene == scene.name; if (old) t.Handle.Gone = true; return old; });
            foreach (var root in scene.GetRootGameObjects())
                foreach (var c in root.GetComponentsInChildren<CapsuleCollider>(true))
                {
                    var go = c.gameObject;
                    if (!go.name.StartsWith("ChristmasTree", StringComparison.Ordinal) && !go.name.StartsWith("Christmas_Tree", StringComparison.Ordinal)) continue;
                    if (go.GetComponent<Renderer>() != null || go.GetComponent<MonoBehaviour>() != null) continue;
                    var t = go.transform;
                    var origin = new ModWorldOrigin { Scene = scene.name, PrefabId = ModWorldObjects.ChristmasTree, Position = t.position, Rotation = t.rotation };
                    data.Origins.Add(origin);
                    var tree = new TreeRecord { Root = t, Capsule = c, Scale = t.lossyScale.y, Origin = origin };
                    tree.Handle = NewHandle(tree);
                    Trees.Add(tree);
                }
        }

        private static Handle NewHandle(TreeRecord tree)
        {
            var h = new Handle { Tree = tree, Origin = tree.Origin };
            h.Object = new ModWorldObject(h);
            return h;
        }

        /// <summary>Once a second: trees appear once their object is on, dead ones go, and a guest sends them all home.</summary>
        private static void SecondTrees()
        {
            foreach (var cut in Dead.Where(c => !c.Scene.isLoaded).ToList())
            {
                Dead.Remove(cut);
                Free(cut.Made);
            }
            Trees.RemoveAll(t => { bool dead = t.Root == null; if (dead) t.Handle.Gone = true; return dead; });
            if (!Net.IsAuthority) return;
            bool home = !CanChangeScenery;
            foreach (var t in Trees.ToList())
            {
                if (home) SendHome(t);
                var h = t.Handle;
                if (h.Gone || h.Announced || !t.Root.gameObject.activeInHierarchy || Queue.Any(q => q.H == h)) continue;
                h.Announced = true;
                Appear(h.Object);
            }
        }

        // Never waits for a clear place: the other player's game draws the tree there anyway.
        private static void SendHome(TreeRecord t)
        {
            var h = t.Handle;
            if (h.Gone)
            {
                t.Handle = h = NewHandle(t);
                if (t.Capsule != null) t.Capsule.enabled = true;
                Show(t, true);
            }
            if (h.Held)
            {
                SetColliders(h, true);
                h.Held = h.Cancelling = false;
                h.HeldColliders = null;
            }
            if (!AtOrigin(t)) t.Root.SetPositionAndRotation(t.Origin.Position, t.Origin.Rotation);
            h.Fixed = false;
        }

        private static bool AtOrigin(TreeRecord t) =>
            (t.Root.position - t.Origin.Position).sqrMagnitude < 0.0001f && Quaternion.Angle(t.Root.rotation, t.Origin.Rotation) < 0.5f;

        private static void Show(TreeRecord t, bool on)
        {
            if (t.Visual != null) t.Visual.SetActive(on);
            if (t.Star != null) t.Star.SetActive(on);
        }

        private static void UnloadTrees()
        {
            foreach (var t in Trees) t.Handle.Gone = true;
            Trees.Clear();
            foreach (var j in Jobs) Free(j.Cut.Made);
            Jobs.Clear();
            Dead.AddRange(Cuts.Values);
            Cuts.Clear();
        }

        private static void Free(List<Mesh> meshes)
        {
            foreach (var m in meshes)
                if (m != null) UnityEngine.Object.Destroy(m);
            meshes.Clear();
        }

        // ------------------------------------------------------------------ fix, hold, delete: a tree's short branches

        private static bool FixTree(ModWorldObject o, Vector3? position, Quaternion? rotation)
        {
            var h = o.H;
            if (h.Held || !Net.IsAuthority || !o.IsValid || !o.IsReady) return false;
            var t = h.Tree.Root;
            if (!InHomeArea(o, t.position) || position.HasValue && !InHomeArea(o, position.Value)) return false;
            t.SetPositionAndRotation(position ?? t.position, rotation ?? t.rotation);
            h.Fixed = true;
            return true;
        }

        private static bool HoldTree(ModWorldObject o)
        {
            var h = o.H;
            if (h.Held || !o.IsValid || !o.IsReady || !CanChangeScenery) return false;
            var t = h.Tree.Root;
            h.HeldFrom = t.position;
            h.HeldFromRotation = t.rotation;
            var solid = Solid(t.gameObject);
            h.LocalBox = Measure(t, null, solid);
            h.HeldColliders = solid;
            h.Held = true;
            SetColliders(h, false);
            return true;
        }

        private static bool MoveHeldTree(ModWorldObject o, Vector3 position, Quaternion rotation)
        {
            var h = o.H;
            if (!h.Held || h.Cancelling || !o.IsValid || !CanChangeScenery || !InHomeArea(o, position)) return false;
            h.Tree.Root.SetPositionAndRotation(position, rotation);
            return true;
        }

        private static ModRespawnResult PutDownTree(ModWorldObject o, Vector3 position, Quaternion rotation, Func<ModPlayer, bool> mayStepAside)
        {
            var h = o.H;
            h.BlockedBy = null;
            if (!h.Held || h.Cancelling || !o.IsValid || !CanChangeScenery) return ModRespawnResult.Failed;
            if (!InHomeArea(o, position)) return ModRespawnResult.Blocked;
            var t = h.Tree.Root;
            var from = t.position;
            var fromRotation = t.rotation;
            bool done = false;
            try
            {
                t.SetPositionAndRotation(position, rotation);
                SetColliders(h, true);
                var moved = StepAside(t.gameObject, h, mayStepAside);
                if (!MakeRoom(t.gameObject, h, ignoreFixed: true))
                {
                    StepBack(moved);
                    return ModRespawnResult.Blocked;
                }
                h.Held = false;
                h.Fixed = done = true;
                return ModRespawnResult.Done;
            }
            finally
            {
                if (done) h.HeldColliders = null;
                else
                {
                    h.Held = true;
                    SetColliders(h, false);
                    t.SetPositionAndRotation(from, fromRotation);
                }
            }
        }

        private static void CancelTree(ModWorldObject o, Func<ModPlayer, bool> mayStepAside, bool force)
        {
            var h = o.H;
            if (!o.IsValid) { h.Held = h.Cancelling = false; return; }
            if (!Net.IsAuthority) return;
            var t = h.Tree.Root;
            t.SetPositionAndRotation(h.HeldFrom, h.HeldFromRotation);
            SetColliders(h, true);
            StepAside(t.gameObject, h, mayStepAside);
            if (!MakeRoom(t.gameObject, h, ignoreFixed: true, quiet: h.Cancelling, force: force))
            {
                SetColliders(h, false);
                h.Cancelling = true;
                return;
            }
            h.Held = h.Cancelling = false;
            h.HeldColliders = null;
        }

        internal static ModRespawnResult PutBack(ModWorldObject o, Func<ModPlayer, bool> mayStepAside)
        {
            var h = o.H;
            h.BlockedBy = null;
            if (h.Tree == null || h.Held || !Net.IsAuthority || !o.IsValid) return ModRespawnResult.Failed;
            var tree = h.Tree;
            if (AtOrigin(tree)) { h.Fixed = false; return ModRespawnResult.Done; }
            var t = tree.Root;
            var from = t.position;
            var fromRotation = t.rotation;
            t.SetPositionAndRotation(tree.Origin.Position, tree.Origin.Rotation);
            var moved = StepAside(t.gameObject, h, mayStepAside);
            if (!MakeRoom(t.gameObject, h, ignoreFixed: true))
            {
                StepBack(moved);
                t.SetPositionAndRotation(from, fromRotation);
                return ModRespawnResult.Blocked;
            }
            h.Fixed = false;
            return ModRespawnResult.Done;
        }

        private static bool DeleteTree(ModWorldObject o)
        {
            var h = o.H;
            if (!o.IsValid || !o.IsReady || !CanChangeScenery) return false;
            if (h.Held) CancelTree(o, null, false);
            h.Held = h.Cancelling = false;
            h.HeldColliders = null;
            h.Gone = true;
            if (h.Tree.Capsule != null) h.Tree.Capsule.enabled = false;
            Show(h.Tree, false);
            return true;
        }

        private static void RespawnTree(ModWorldOrigin origin, Action<ModRespawnResult, ModWorldObject> done)
        {
            var tree = Trees.FirstOrDefault(t => t.Root != null && t.Origin.Scene == origin.Scene && (t.Origin.Position - origin.Position).sqrMagnitude < 0.0025f);
            if (tree == null) { ReportFailedLater(done); return; }
            if (!tree.Handle.Gone) { ReportLater(done, ModRespawnResult.Done, tree.Handle.Object); return; }
            try
            {
                tree.Root.SetPositionAndRotation(tree.Origin.Position, tree.Origin.Rotation);
                tree.Capsule.enabled = true;
                if (!MakeRoom(tree.Root.gameObject, null))
                {
                    tree.Capsule.enabled = false;
                    ReportLater(done, ModRespawnResult.Blocked, null);
                    return;
                }
                Show(tree, true);
                tree.Handle = NewHandle(tree);
                Queue.Add(new Queued { H = tree.Handle, Frame = Time.frameCount, Done = done });
            }
            catch (Exception e)
            {
                Error($"putting a tree back failed: {e}");
                ReportFailedLater(done);
            }
        }

        // ------------------------------------------------------------------ the cut

        internal static void Prepare(ModWorldObject o)
        {
            var tree = o.H.Tree;
            if (tree == null || !o.IsValid || tree.Visual != null || tree.Cant) return;
            if (!CanReadMeshes) { NoTreeCuts(); return; }
            string scene = tree.Origin.Scene;
            int load = SceneLoad(scene);
            if (load == 0 || Jobs.Any(j => j.Scene == scene && j.Load == load)) return;
            var trees = Trees.Where(t => t.Origin.Scene == scene && t.Root != null && t.Visual == null && !t.Cant).ToList();
            if (PrepareFault != 1 && Cuts.TryGetValue(scene, out var cut) && FromCache(scene, cut, trees)) return;
            var job = new CutJob { Scene = scene, Load = load, Trees = trees };
            job.Steps = Stages(job);
            Jobs.Add(job);
            if (cutting) return;
            cutting = true;
            toolkit.StartCoroutine(RunCuts());
        }

        // SceneryMesh reads a mesh back from the graphics card, which needs Unity 2021.2: game 1.1 or later.
        private static readonly bool CanReadMeshes = typeof(Mesh).GetMethod("GetVertexBuffer", new[] { typeof(int) }) != null;

        private static void NoTreeCuts()
        {
            foreach (var t in Trees) t.Cant = true;
            if (toldNoTreeCuts) return;
            toldNoTreeCuts = true;
            Warn("[tree] trees can't be cut loose on this game version (needs 1.1)");
        }

        private static bool toldNoTreeCuts;

        /// <summary>One stage per frame, one job at a time: several squares at once would stack the hitches.</summary>
        private const double ScanSliceMs = 6;

        private static IEnumerator RunCuts()
        {
            while (Jobs.Count > 0)
            {
                yield return null;
                if (Jobs.Count == 0) break;
                var job = Jobs[0];
                bool more = false;
                try
                {
                    // The square may have gone while we waited: end quietly.
                    if (SceneLoad(job.Scene) == job.Load && job.Trees.All(t => t.Root != null) && job.Uses.All(r => r != null))
                        more = job.Steps.MoveNext();
                    else Free(job.Cut.Made);
                }
                catch (Exception e)
                {
                    Free(job.Cut.Made);
                    Failed(job.Scene, job.Trees, e);
                }
                if (!more) Jobs.Remove(job);
            }
            cutting = false;
        }

        private static void Failed(string scene, List<TreeRecord> trees, Exception e)
        {
            foreach (var t in trees) t.Cant = true;
            Warn($"[tree] the trees of {scene} can't be cut loose: {e}");
        }

        private static List<MeshRenderer> Meshes(string scene, string name)
        {
            var found = new List<MeshRenderer>();
            foreach (var root in SceneManager.GetSceneByName(scene).GetRootGameObjects())
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (IsNamed(r, name)) found.Add(r);
                }
            return found;
        }

        private static bool IsNamed(MeshRenderer r, string name)
        {
            var f = r.GetComponent<MeshFilter>();
            var mesh = f == null ? null : f.sharedMesh;
            return mesh != null && mesh.name == name && mesh.subMeshCount == 1;
        }

        private static Mesh MeshOf(Renderer r) => r.GetComponent<MeshFilter>().sharedMesh;

        private static CutRest Describe(MeshRenderer r)
        {
            var mesh = MeshOf(r);
            return new CutRest { Name = mesh.name, Vertices = mesh.vertexCount, Indices = mesh.GetIndexCount(0), At = r.bounds.center };
        }

        private static string Key(TreeRecord t)
        {
            var p = t.Origin.Position * 100f;
            return $"{Mathf.RoundToInt(p.x)},{Mathf.RoundToInt(p.y)},{Mathf.RoundToInt(p.z)}";
        }

        private static bool FromCache(string scene, CutScene cut, List<TreeRecord> trees)
        {
            try
            {
                var renderers = new List<MeshRenderer>();
                var here = new Dictionary<string, List<MeshRenderer>>(StringComparer.Ordinal);
                foreach (var rest in cut.Rests)
                {
                    if (!here.TryGetValue(rest.Name, out var list)) here[rest.Name] = list = Meshes(scene, rest.Name);
                    var r = list.FirstOrDefault(x => MeshOf(x).vertexCount == rest.Vertices && MeshOf(x).GetIndexCount(0) == rest.Indices
                        && (x.bounds.center - rest.At).sqrMagnitude < 0.01f);
                    if (r == null) return false;
                    renderers.Add(r);
                }
                var watch = Stopwatch.StartNew();
                Draw(scene, cut, renderers, trees);
                ModdingToolkitPlugin.LogSource?.LogInfo($"{TreeLog}{scene}: from the cache in {watch.Elapsed.TotalMilliseconds:F1} ms");
            }
            catch (Exception e)
            {
                Cuts.Remove(scene);
                Free(cut.Made);
                Failed(scene, trees, e);
            }
            return true;
        }

        private sealed class Read
        {
            internal MeshRenderer Renderer;
            internal SceneryMesh Data;
            internal float[] World;
        }

        private static void Timed(CutJob job, string stage, Stopwatch watch) =>
            ModdingToolkitPlugin.LogSource?.LogInfo($"{TreeLog}{job.Scene}: {stage} {watch.Elapsed.TotalMilliseconds:F1} ms");

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static SceneryMesh ReadVertices(MeshRenderer r)
        {
            if (PrepareFault == 1) { PrepareFault = 0; throw new InvalidOperationException("forced for a test: the read"); }
            return SceneryMesh.ReadVertices(MeshOf(r));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadIndices(Read read)
        {
            read.Data.ReadIndices(MeshOf(read.Renderer));
            read.World = read.Data.World(read.Renderer.localToWorldMatrix);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Mesh Build(CutScene cut, SceneryMesh data, string name, HashSet<int> triangles, bool keep)
        {
            var mesh = data.Build(name, t => triangles.Contains(t) == keep);
            if (mesh != null) cut.Made.Add(mesh);
            return mesh;
        }

        private static IEnumerator Stages(CutJob job)
        {
            var watch = Stopwatch.StartNew();
            var feet = job.Trees.Select(t => t.Origin.Position + Vector3.up).ToList();
            // Over as many frames as it takes: in one it took 145 ms on Game Pass in a square full of objects.
            var meshes = new List<MeshRenderer>();
            var left = new Stack<Transform>(SceneManager.GetSceneByName(job.Scene).GetRootGameObjects().Select(g => g.transform).Reverse());
            int frames = 1;
            double longest = 0, total = 0;
            while (left.Count > 0)
            {
                var at = left.Pop();
                if (at == null) continue;
                for (int i = at.childCount - 1; i >= 0; i--) left.Push(at.GetChild(i));
                var renderer = at.GetComponent<MeshRenderer>();
                if (renderer != null && IsNamed(renderer, PropsName) && MeshOf(renderer).GetIndexCount(0) / 3 >= SmallTree
                    && feet.Any(f => renderer.bounds.Contains(f))) meshes.Add(renderer);
                double slice = watch.Elapsed.TotalMilliseconds;
                if (slice < ScanSliceMs || left.Count == 0) continue;
                longest = Math.Max(longest, slice);
                total += slice;
                frames++;
                yield return null;
                watch.Restart();
            }
            // Fewest triangles first: the right one at once in every square.
            var candidates = meshes.Where(r => r != null).OrderBy(r => MeshOf(r).GetIndexCount(0)).ToList();
            double last = watch.Elapsed.TotalMilliseconds;
            ModdingToolkitPlugin.LogSource?.LogInfo(
                $"{TreeLog}{job.Scene}: candidates {Math.Max(longest, last):F1} ms (the longest of {frames} frame(s), {total + last:F1} ms in all)");

            var found = new Dictionary<TreeRecord, int[]>();
            var from = new Dictionary<TreeRecord, int>();
            var parts = new List<Read>();
            foreach (var r in candidates)
            {
                if (found.Count == job.Trees.Count) break;
                if (!job.Trees.Any(t => !found.ContainsKey(t) && r.bounds.Contains(t.Origin.Position + Vector3.up))) continue;
                job.Uses.Add(r);
                yield return null;
                watch.Restart();
                var read = new Read { Renderer = r, Data = ReadVertices(r) };
                Timed(job, "vertices", watch);
                yield return null;
                watch.Restart();
                ReadIndices(read);
                Timed(job, "indices", watch);
                yield return null;
                watch.Restart();
                bool any = false;
                foreach (var t in job.Trees.Where(t => !found.ContainsKey(t)))
                {
                    var foot = t.Origin.Position;
                    var runs = MeshCut.ExactRuns(read.World, read.Data.Indices, foot.x, foot.y, foot.z, 1.2f * t.Scale, 0.3f, 4f * t.Scale,
                        new[] { SmallTree, LargeTree });
                    if (runs.Count != 1) continue;
                    // As tall as the game's tree of that size: a changed game can't hand over something else.
                    float top = float.MinValue;
                    foreach (var triangle in runs[0])
                        for (int i = triangle * 3; i < triangle * 3 + 3; i++) top = Mathf.Max(top, read.World[read.Data.Indices[i] * 3 + 1]);
                    float tall = (runs[0].Length == SmallTree ? 3.41f : 3.73f) * t.Scale;
                    if (Mathf.Abs(top - foot.y - tall) > 0.05f * t.Scale) continue;
                    found[t] = runs[0];
                    from[t] = parts.Count;
                    any = true;
                }
                if (any) parts.Add(read);
                Timed(job, "search", watch);
            }

            // The stars, each a part of a mesh of its own; a tree without its star stays whole, or the star would hang in the air.
            var starParts = new List<Read>();
            var stars = new Dictionary<TreeRecord, int[]>();
            var starFrom = new Dictionary<TreeRecord, int>();
            var small = found.Keys.Where(t => found[t].Length == SmallTree).ToList();
            if (small.Count > 0)
            {
                yield return null;
                watch.Restart();
                var lights = Meshes(job.Scene, StarName);
                var reads = new Dictionary<MeshRenderer, Read>();
                foreach (var t in small)
                {
                    var at = t.Origin.Position + Vector3.up * (3.53f * t.Scale);
                    foreach (var r in lights)
                    {
                        var box = r.bounds;
                        box.Expand(0.8f);
                        if (!box.Contains(at)) continue;
                        if (!reads.TryGetValue(r, out var read))
                        {
                            job.Uses.Add(r);
                            reads[r] = read = new Read { Renderer = r, Data = ReadVertices(r) };
                            ReadIndices(read);
                        }
                        var runs = MeshCut.ExactRuns(read.World, read.Data.Indices, at.x, at.y - 0.6f * t.Scale, at.z, 0.6f * t.Scale, 0f, 1.2f * t.Scale,
                            new[] { StarTriangles });
                        if (runs.Count != 1) continue;
                        if (!starParts.Contains(read)) starParts.Add(read);
                        stars[t] = runs[0];
                        starFrom[t] = starParts.IndexOf(read);
                        break;
                    }
                    if (!stars.ContainsKey(t)) found.Remove(t);
                }
                Timed(job, "stars", watch);
            }

            yield return null;
            watch.Restart();
            for (int i = 0; i < parts.Count; i++)
            {
                var rest = Describe(parts[i].Renderer);
                var gone = new HashSet<int>(found.Where(kv => from[kv.Key] == i).SelectMany(kv => kv.Value));
                rest.Mesh = Build(job.Cut, parts[i].Data, "Props without trees", gone, false);
                job.Cut.Rests.Add(rest);
            }
            for (int i = 0; i < starParts.Count; i++)
            {
                var rest = Describe(starParts[i].Renderer);
                var gone = new HashSet<int>(stars.Where(kv => found.ContainsKey(kv.Key) && starFrom[kv.Key] == i).SelectMany(kv => kv.Value));
                rest.Mesh = Build(job.Cut, starParts[i].Data, "star rest", gone, false);
                job.Cut.Rests.Add(rest);
            }
            Timed(job, "rest", watch);

            foreach (var t in found.Keys.ToList())
            {
                yield return null;
                watch.Restart();
                var cut = new CutTree { From = from[t], Tree = Build(job.Cut, parts[from[t]].Data, "tree", new HashSet<int>(found[t]), true) };
                if (stars.TryGetValue(t, out var star))
                {
                    cut.StarFrom = parts.Count + starFrom[t];
                    cut.Star = Build(job.Cut, starParts[starFrom[t]].Data, "star", new HashSet<int>(star), true);
                }
                job.Cut.Trees[Key(t)] = cut;
                Timed(job, $"tree ({found[t].Length} triangles)", watch);
            }

            yield return null;
            watch.Restart();
            var renderers = parts.Concat(starParts).Select(p => p.Renderer).ToList();
            Draw(job.Scene, job.Cut, renderers, job.Trees);
            if (Cuts.TryGetValue(job.Scene, out var old)) Free(old.Made);
            Cuts[job.Scene] = job.Cut;
            Timed(job, "draw", watch);
        }

        /// <summary>All in one frame: the trees' own objects, then the meshes without them. Undone as a whole when it throws.</summary>
        private static void Draw(string scene, CutScene cut, List<MeshRenderer> renderers, List<TreeRecord> trees)
        {
            var undo = new List<Action>();
            var made = new List<(TreeRecord Tree, GameObject Visual, GameObject Star)>();
            try
            {
                cut.Scene = SceneManager.GetSceneByName(scene);
                foreach (var t in trees)
                {
                    if (!cut.Trees.TryGetValue(Key(t), out var c)) continue;
                    GameObject Child(Mesh mesh, int from)
                    {
                        var go = Copy(renderers[from], mesh, "ModdingToolkit " + mesh.name);
                        undo.Add(() => UnityEngine.Object.Destroy(go));
                        go.SetActive(false);
                        // The mesh was cut where the file has the tree.
                        go.transform.SetParent(t.Root, true);
                        return go;
                    }
                    made.Add((t, Child(c.Tree, c.From), c.Star == null ? null : Child(c.Star, c.StarFrom)));
                }
                if (PrepareFault == 2) { PrepareFault = 0; throw new InvalidOperationException("forced for a test: the drawing"); }
                for (int i = 0; i < renderers.Count; i++) Swap(renderers[i], cut.Rests[i].Mesh, undo);
            }
            catch
            {
                for (int i = undo.Count - 1; i >= 0; i--) undo[i]();
                throw;
            }
            foreach (var (t, visual, star) in made)
            {
                t.Visual = visual;
                t.Star = star;
                Show(t, !t.Handle.Gone);
            }
            foreach (var t in trees.Where(t => t.Visual == null)) t.Cant = true;
        }

        /// <summary>A new object that draws the mesh as the renderer drew its own.</summary>
        private static GameObject Copy(MeshRenderer like, Mesh mesh, string name)
        {
            var go = new GameObject(name) { layer = like.gameObject.layer };
            SceneManager.MoveGameObjectToScene(go, like.gameObject.scene);   // a new object lands in the active scene
            go.transform.SetPositionAndRotation(like.transform.position, like.transform.rotation);
            go.transform.localScale = like.transform.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = like.sharedMaterials;
            r.shadowCastingMode = like.shadowCastingMode;
            r.receiveShadows = like.receiveShadows;
            r.lightProbeUsage = like.lightProbeUsage;
            r.reflectionProbeUsage = like.reflectionProbeUsage;
            r.renderingLayerMask = like.renderingLayerMask;
            r.lightmapIndex = like.lightmapIndex;
            r.lightmapScaleOffset = like.lightmapScaleOffset;
            return go;
        }

        /// <summary>
        /// Draws <paramref name="rest"/> (null: nothing) in place of the renderer's mesh. A statically batched renderer draws
        /// its batch whatever its filter says, so it goes off and a new object draws the rest.
        /// </summary>
        private static void Swap(MeshRenderer r, Mesh rest, List<Action> undo)
        {
            bool batched = r.isPartOfStaticBatch;
            if (rest != null && !batched)
            {
                var filter = r.GetComponent<MeshFilter>();
                var old = filter.sharedMesh;
                filter.sharedMesh = rest;
                undo.Add(() => filter.sharedMesh = old);
                return;
            }
            bool was = r.enabled;
            r.enabled = false;
            undo.Add(() => r.enabled = was);
            if (rest == null) return;
            var go = Copy(r, rest, "ModdingToolkit " + rest.name);
            undo.Add(() => UnityEngine.Object.Destroy(go));
        }
    }
}
