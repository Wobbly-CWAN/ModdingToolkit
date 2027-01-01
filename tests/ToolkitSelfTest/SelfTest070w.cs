// 0.7.0 ModWorldStore and ModWorldObjects (--only worldobjects). Assertions go through the public API. Reflection only sets
// things up: a store's load, unload and paths, and origins built by hand so Respawn can furnish an empty pad for Near.
// Evidence: a grab counts only with both hands holding, and "didn't move" only next to a control that did.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string Wo6CouchW = "0dcc13b89c8c3394796cbfb0ad15b796";   // Prop_Couch_02 in a house, chunk (4,2)
        private const string Wo6Couch1 = "bfdb6623e4d583a4db78a56058d28f58";
        private const string Wo6Table = "f30702e5ce8ac0143bbd28d6805fc39f";    // Prop_Small_Table_01
        private const string Wo6Lamp = "134b035c0e93af843aec7a3c077450dc";     // Prop_Lamp_01
        private const string Wo6Chair = "5503a82a781bf4a418e9412b2ed7b202";    // Prop_Chair_02
        private static readonly Vector3 Wo6At = new Vector3(415.33f, 23.83f, 255.04f);
        private static readonly Vector2Int Wo6Chunk = new Vector2Int(4, 2);
        private static readonly Vector2 Wo6Pad = new Vector2(625f, -1171.9f);   // flat open ground

        private bool _wo6Recording;
        private readonly Dictionary<string, List<(string id, Vector3 p, Quaternion q)>> _wo6Loaded = new Dictionary<string, List<(string, Vector3, Quaternion)>>();
        private readonly List<(ModWorldObject o, GameObject go)> _wo6Appeared = new List<(ModWorldObject, GameObject)>();

        private IEnumerator WorldObjectsChecks070w()
        {
            yield return Guard("0.7.0 worldobjects: store", Wo6Store(), 120f);
            _wo6Recording = true;
            Action<ModWorldObject> seen = o => _wo6Appeared.Add((o, o.GameObject));
            ModWorldObjects.Appeared += seen;
            try
            {
                ModWorldObjects.Track(this, new[] { Wo6CouchW, Wo6Couch1, Wo6Table, Wo6Lamp, Wo6Chair });
                Check("worldobjects: Available on the host", ModWorldObjects.Available);
                Wo6ComputeMask();
                yield return Guard("0.7.0 worldobjects: couches", Wo6Couches(), 420f);
                yield return Guard("0.7.0 worldobjects: pointing", Wo6Pointing(), 240f);
            }
            finally
            {
                _wo6Recording = false;
                ModWorldObjects.Appeared -= seen;
            }
            yield return Guard("0.7.0 worldobjects: store over a world reload", Wo6StoreReload(), 300f);
        }

        /// <summary>The store's own subscriptions: a real unload and load, with a save from a mod's Unloading handler.</summary>
        private IEnumerator Wo6StoreReload()
        {
            const string name = "cwan.toolkitselftest.world.txt";
            var s = ModWorldStore.For(this, name, Wo6Verdict);
            if (!s.IsLoaded) { Check("worldobjects store: loaded before the world reload", false); yield break; }
            string file = Wo6Path(s, "FilePath"), backups = Wo6Path(s, "BackupDir");
            if (!File.Exists(Wo6Info(file))) { Check("worldobjects store: over a world reload", false, "no local SlotInfo.sav"); yield break; }
            bool saved = false;
            // Unloading fires again when the menu is left for the island; by then the store is rightly unloaded.
            Action<WorldKind> leaving = k => { if (k == WorldKind.Island) saved = s.Save("GOOD world"); };
            ModWorld.Unloading += leaving;
            try
            {
                var reached = new Outcome();
                yield return ReloadWorld(reached);
                ModWorld.Unloading -= leaving;
                yield return WaitFor(() => s.IsLoaded, 10f);
                Check("worldobjects store: a save from a ModWorld.Unloading handler is there after a world reload",
                    reached.Ok && saved && s.IsLoaded && s.Text == "GOOD world" && s.State == ModWorldStoreState.Ok && Wo6Read(file) == "GOOD world",
                    $"reloaded {reached.Ok}, saved {saved}, loaded {s.IsLoaded}, {s.State}, text {s.Text}, file {Wo6Read(file)}");
            }
            finally
            {
                ModWorld.Unloading -= leaving;
                Wo6Do(s, "UnloadNow");
                Wo6Clean(file, backups);
            }
        }

        private static bool _wo6CheckThrows;

        private static ModWorldStoreVerdict Wo6Verdict(string t) =>
            _wo6CheckThrows ? throw new InvalidOperationException("the self-test's check throws on purpose") :
            t.StartsWith("GOOD") ? ModWorldStoreVerdict.Good : t.StartsWith("NEW") ? ModWorldStoreVerdict.Newer : ModWorldStoreVerdict.Damaged;

        private static string Wo6Info(string file) => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(file)), "SlotInfo.sav");

        // What each scene's file has, read as the kit sees the scene load: the reference for ModWorldObjects.Origins.
        protected override void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!_wo6Recording) return;
            var list = new List<(string, Vector3, Quaternion)>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var w in root.GetComponentsInChildren<WorldDynamicObject>(true))
                {
                    var nb = w.GetComponent<HawkNetworkBehaviour>();
                    var t = w.gameObject.transform;
                    list.Add((nb != null ? (nb.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() : "", t.position, t.rotation));
                }
            _wo6Loaded[scene.name] = list;
        }

        // ------------------------------------------------------------------ objects

        private static bool Wo6IsW(ModWorldObject o) =>
            o.Origin.PrefabId == Wo6CouchW && Vector3.Distance(o.Origin.Position, Wo6At) <= 0.05f;

        private static ModWorldObject Wo6W() => ModWorldObjects.All.FirstOrDefault(Wo6IsW);

        private IEnumerator Wo6Couches()
        {
            string wScene = null;
            var reached = new Outcome();
            yield return Wo6ToFar(null, reached);
            if (!reached.Ok) { Check("worldobjects: the far place is reached", false, reached.Detail); yield break; }
            yield return Wo6ToW(reached);
            if (!reached.Ok) { Check("worldobjects: the couch's area is reached", false, reached.Detail); yield break; }
            var w = Wo6W();
            Check("worldobjects: the house's couch is tracked", w != null && w.IsValid, $"{ModWorldObjects.All.Count} tracked");
            if (w == null) yield break;
            wScene = w.Origin.Scene;
            yield return Wait(2f);

            // Another mod in the run (MapOverlay) may track more prefabs: only this test's count.
            var tracked = new[] { Wo6CouchW, Wo6Couch1, Wo6Table, Wo6Lamp, Wo6Chair };
            var here = ModWorldObjects.All.Where(o => o.Origin.Scene == wScene && tracked.Contains(o.Origin.PrefabId)).ToList();
            var wrong = here.Where(o => _wo6Appeared.Count(a => a.o == o) != 1).ToList();
            var origins = ModWorldObjects.Origins(wScene).Where(o => tracked.Contains(o.PrefabId)).ToList();
            Check("worldobjects: Appeared fired once for each object", here.Count > 0 && here.Count == origins.Count && wrong.Count == 0,
                $"{here.Count} objects, {origins.Count} origins, {wrong.Count} not once");
            var file = _wo6Loaded.TryGetValue(wScene, out var l) ? l.Where(x => tracked.Contains(x.id)).ToList() : new List<(string id, Vector3 p, Quaternion q)>();
            int matched = origins.Count(o => file.Any(f => f.id == o.PrefabId && Vector3.Distance(f.p, o.Position) <= 0.001f && Quaternion.Angle(f.q, o.Rotation) <= 0.1f));
            Check("worldobjects: the origins are the positions at sceneLoaded", file.Count > 0 && origins.Count == file.Count && matched == origins.Count,
                $"{origins.Count} origins, {file.Count} in the file, {matched} match");
            Check("worldobjects: the scene has a load number and the origin a code", ModWorldObjects.SceneLoad(wScene) > 0 && w.Origin.Code != 0,
                $"load {ModWorldObjects.SceneLoad(wScene)}, code {w.Origin.Code}");

            // ---- fixed, then grabbed ----
            var at = w.GameObject.transform.position;
            bool far = w.Fix(at + new Vector3(150f, 0f, 0f));
            Check("worldobjects: Fix refuses a place outside the home area", !far && !w.IsFixed && w.InHomeArea && Vector3.Distance(w.GameObject.transform.position, at) < 0.05f, "returned " + far);
            bool fixedOk = w.Fix();
            var body = w.GameObject.GetComponent<DynamicObject>().GetRigidbody();
            Check("worldobjects: Fix holds the couch", fixedOk && w.IsFixed && body.isKinematic, $"returned {fixedOk}, kinematic {body.isKinematic}");
            var go = w.GameObject;
            var p0 = go.transform.position;
            var q0 = go.transform.rotation;
            int mark = _wo6Appeared.Count;
            var pull = new Wo6Pull();
            yield return Wo6Grab(w, pull);
            bool alive = w.IsValid && w.GameObject == go;
            float moved = alive ? Vector3.Distance(p0, go.transform.position) : -1f;
            float turned = alive ? Quaternion.Angle(q0, go.transform.rotation) : -1f;
            int again = _wo6Appeared.Skip(mark).Count(a => a.o.Origin == w.Origin);
            Check("worldobjects: a fixed couch is held by both hands and neither moves nor is replaced",
                (Old ? pull.HeldFirst20 : pull.Held) && alive && again == 0 && moved < 0.02f && turned < 0.5f,
                $"{pull.Note}; same object {alive}, moved {moved:F4} m {turned:F2} deg, replacements {again}");

            // ---- the control: loose, then grabbed, and the OnReplacement patch ----
            Check("worldobjects: Loosen lets it go", w.Loosen() && !w.IsFixed && !body.isKinematic);
            mark = _wo6Appeared.Count;
            pull = new Wo6Pull();
            yield return Wo6Grab(w, pull);
            var next = _wo6Appeared.Skip(mark).Select(a => a.o).FirstOrDefault(o => o.Origin == w.Origin);
            moved = next != null && next.IsValid ? Vector3.Distance(p0, next.GameObject.transform.position) : -1f;
            Check("worldobjects: a loose couch is replaced by the first grab and keeps its origin (the OnReplacement patch fired)",
                next != null && next != w && next.IsValid && !next.IsFixed && !w.IsValid && next.GameObject != go,
                $"{pull.Note}; new object {next != null}, old still valid {w.IsValid}");
            Check("worldobjects: the loose couch moved when pulled", moved > 0.10f, $"{moved:F3} m");
            if (next == null || !next.IsValid) yield break;

            // ---- held again if something else lets it loose ----
            if (next.InHomeArea && next.Fix())
            {
                var b = next.GameObject.GetComponent<DynamicObject>().GetRigidbody();
                b.isKinematic = false;
                yield return Wait(1.6f);
                Check("worldobjects: a fixed couch let loose from outside is held again within a second or so", next.IsValid && b.isKinematic);
                next.Loosen();
            }
            else Check("worldobjects: the replaced couch can be fixed", false, "in home area " + next.InHomeArea);

            // ---- delete, then the area again ----
            var origin = next.Origin;
            var lay = next.GameObject.transform.position;
            bool deleted = next.Delete();
            yield return Wait(1f);
            Check("worldobjects: Delete removes it", deleted && !next.IsValid && Wo6W() == null && Wo6CouchesNear(lay) == 0,
                $"returned {deleted}, {Wo6CouchesNear(lay)} couch(es) within 3 m of where it lay");
            int load = ModWorldObjects.SceneLoad(wScene);
            yield return Wo6ToFar(wScene, reached);
            if (!reached.Ok) { Check("worldobjects: the couch's area unloads", false, reached.Detail); yield break; }
            Check("worldobjects: an unloaded scene has no origins and load number 0",
                ModWorldObjects.Origins(wScene).Count == 0 && ModWorldObjects.SceneLoad(wScene) == 0);
            yield return Wo6ToW(reached);
            if (!reached.Ok) { Check("worldobjects: the couch's area is reached again", false, reached.Detail); yield break; }
            var back = Wo6W();
            Check("worldobjects: a deleted couch appears again after an area reload",
                back != null && back != next && back.Origin != origin && Vector3.Distance(back.Origin.Position, origin.Position) <= 0.001f && ModWorldObjects.SceneLoad(wScene) > load,
                $"found {back != null}, load {load} -> {ModWorldObjects.SceneLoad(wScene)}");
            if (back == null) yield break;

            // ---- respawn ----
            origin = back.Origin;
            yield return Wait(1f);
            back.Delete();
            yield return Wait(1f);
            mark = _wo6Appeared.Count;
            ModWorldObject spawned = null;
            bool done = false, seenBefore = false;
            var result = ModRespawnResult.Failed;
            var room = new Bounds(Wo6At + Vector3.up * 0.5f, new Vector3(3f, 2f, 3f));
            var toys = UnityEngine.Object.FindObjectsOfType<DynamicObject>().Where(x => room.Contains(x.gameObject.transform.position))
                .Select(x => (go: x.gameObject, at: x.gameObject.transform.position)).ToList();
            ModWorldObjects.Respawn(origin, (r, o) => { result = r; spawned = o; seenBefore = _wo6Appeared.Skip(mark).Any(a => a.o == o); done = true; });
            yield return WaitFor(() => done, 25f);
            yield return Wait(3f);
            bool there = spawned != null && spawned.IsValid;
            float off = there ? Vector3.Distance(spawned.GameObject.transform.position, origin.Position) : -1f;
            float tilt = there ? Quaternion.Angle(spawned.GameObject.transform.rotation, origin.Rotation) : -1f;
            var toy = "in its place: " + string.Join(", ", toys.Select(x => $"{(x.go != null ? x.go.name : "(gone)")} {x.at:F2} -> {(x.go != null ? x.go.transform.position.ToString("F2") : "-")}").ToArray());
            bool loose = there && !spawned.GameObject.GetComponent<DynamicObject>().GetRigidbody().isKinematic;
            Check("worldobjects: Respawn puts one back at the origin though a toy fell into its place, with the same Origin, and lets it loose",
                done && result == ModRespawnResult.Done && there && spawned.Origin == origin && off <= 0.10f && tilt <= 2f && loose && Wo6CouchesNear(Wo6At) == 1,
                $"done {done}, {result}, off {(there ? (spawned.GameObject.transform.position - origin.Position).ToString("F3") : "-")} = {off:F3} m, {tilt:F1} deg, loose {loose}, {Wo6CouchesNear(Wo6At)} couch(es) within 3 m; {toy}");
            // Its seat is 0.75 m high: the toy goes from the floor onto it, and isn't thrown.
            var heli = toys.FirstOrDefault(x => x.go != null && x.go.name.StartsWith("Toy_Helicopter"));
            var rose = heli.go != null ? heli.go.transform.position - heli.at : Vector3.zero;
            Check("worldobjects: the toy that was in its place now lies on the couch",
                heli.go != null && rose.y >= 0.6f && rose.y <= 1f && new Vector2(rose.x, rose.z).magnitude <= 0.3f, $"moved {rose:F3}; {toy}");
            Check("worldobjects: the respawned one is marked to send its position to joined players", SendsTransform(spawned));
            Check("worldobjects: Appeared fired once for the respawned one, before done", seenBefore && _wo6Appeared.Skip(mark).Count(a => a.o == spawned) == 1);
            done = false;
            var nowhere = Wo6Origin(Wo6Couch1, "NoSuchScene", Wo6At);
            ModWorldObject none = null;
            int answers = 0;
            ModWorldObjects.Respawn(nowhere, (r, o) => { result = r; none = o; done = true; answers++; });
            bool inline = done;
            yield return WaitFor(() => done, 25f);
            yield return Wait(1f);
            Check("worldobjects: Respawn into a scene that isn't loaded answers Failed, once, after the call returned, with no object",
                done && !inline && answers == 1 && result == ModRespawnResult.Failed && none == null, $"{answers}x, {result}, before Respawn returned {inline}");
        }

        private static ModWorldOrigin Wo6Origin(string prefab, string scene, Vector3 at)
        {
            var o = (ModWorldOrigin)Activator.CreateInstance(typeof(ModWorldOrigin), true);
            void Set(string name, object value) => typeof(ModWorldOrigin).GetProperty(name).SetValue(o, value, null);
            Set("PrefabId", prefab); Set("Scene", scene); Set("Position", at); Set("Rotation", Quaternion.identity);
            return o;
        }

        private static int Wo6CouchesNear(Vector3 at) => Wo6Near(Wo6CouchW, at);

        private static int Wo6Near(string prefab, Vector3 at) =>
            UnityEngine.Object.FindObjectsOfType<DynamicObject>()
                .Count(d => (d.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() == prefab && Vector3.Distance(d.gameObject.transform.position, at) <= 3f);

        // ------------------------------------------------------------------ pointing

        private IEnumerator Wo6Pointing()
        {
            var reached = new Outcome();
            yield return Wo6ToFar(null, reached);
            var ground = Wo6Ground(Wo6Pad.x, Wo6Pad.y);
            if (!reached.Ok || ground == null) { Check("worldobjects: the open pad is reached", false, reached.Detail); yield break; }
            var pad = ground.Value;
            var player = ModCameras.All.Select(c => c.Player).FirstOrDefault(p => p != null && p.LocalIndex == 0);
            if (player == null) { Check("worldobjects: player 1 is there", false); yield break; }
            var made = new List<ModWorldObject>();
            _wo6TableMade = null;
            try
            {
                // Each part sets itself up, so one that fails doesn't hide the others.
                yield return Guard("0.7.0 worldobjects: pointing, a lamp on a table", Wo6PointTable(pad, player, made), 100f);
                yield return Guard("0.7.0 worldobjects: pointing, something in the place", Wo6PointBlocked(pad, made), 100f);
                yield return Guard("0.7.0 worldobjects: pointing, two chairs", Wo6PointChairs(pad, player, made), 100f);
            }
            finally
            {
                foreach (var o in made) if (o.IsValid) o.Delete();
            }
        }

        private ModWorldObject _wo6TableMade;
        private const float Wo6TableHalfDepth = 0.573f;   // Prop_Small_Table_01's box is 3.19 x 1.01 x 1.15 m

        private IEnumerator Wo6PointTable(Vector3 pad, ModPlayer player, List<ModWorldObject> made)
        {
            // ---- a lamp on a table ----
            var stand = pad + new Vector3(0f, 0f, 10f);
            yield return Wo6PlaceUp(stand, stand + Vector3.forward);
            ModWorldObject table = null, lamp = null;
            // Its near side 0.9 m in front of where the hips really are: a standing player's head reaches 0.51 m.
            var from = LocalPc().GetPlayerTransform().position;
            var place = new Vector3(from.x, stand.y + 0.1f, from.z + 0.9f + Wo6TableHalfDepth);
            yield return Wo6Spawn(Wo6Table, place, made, o => table = o);
            if (table == null) { Check("worldobjects: the table spawns", false, $"{_wo6Result} at {place:F2}; {Wo6Pose(stand)}"); yield break; }
            _wo6TableMade = table;
            yield return Wait(2f);
            // Both fixed, so this tests the picking and not whether a lamp stays standing.
            bool still = table.Fix();
            var top = Wo6Box(table.GameObject);
            yield return Wo6Spawn(Wo6Lamp, new Vector3(top.center.x + top.extents.x * 0.65f, top.max.y + 0.01f, top.center.z - top.extents.z * 0.3f), made, o => { lamp = o; still &= o != null && o.Fix(o.Origin.Position, o.Origin.Rotation); });
            if (lamp == null) { Check("worldobjects: the lamp spawns", false); yield break; }
            yield return Wait(2f);
            yield return Wo6PlaceUp(stand, table.GameObject.transform.position);
            var atLamp = Wo6Face(player, Wo6Box(lamp.GameObject).center, null);
            var atTable = Wo6Face(player, Wo6Box(table.GameObject).center, null);
            Bounds lb = Wo6Box(lamp.GameObject), tb = Wo6Box(table.GameObject);
            var eye = LocalPc().GetPlayerTransform().position + Vector3.up * 0.4f;
            var between = string.Join(", ", Physics.RaycastAll(eye, lb.center - eye, Vector3.Distance(eye, lb.center), ~0, QueryTriggerInteraction.Ignore)
                .Where(h => !Wo6Ignored(h.collider)).Select(h => h.collider.transform.root.name).ToArray());
            bool onIt = still && Mathf.Abs(lb.min.y - tb.max.y) <= 0.05f && lb.center.x < tb.max.x && lb.center.z > tb.min.z && lb.center.z < tb.max.z;
            Check("worldobjects: facing a lamp on a table picks the lamp", onIt && atLamp == lamp,
                $"picked {Wo6Name(atLamp)}; lamp on the table {onIt}, lamp {lb.center:F2}, table {tb.center:F2}, eye {eye:F2}, on the line: {between}");
            Check("worldobjects: facing the table picks the table", atTable == table, "picked " + Wo6Name(atTable));
            var noLamp = Wo6Face(player, lb.center, null, o => o != lamp);
            Check("worldobjects: with accept refusing the lamp, facing it picks the table", noLamp == table, "picked " + Wo6Name(noLamp));
        }

        private IEnumerator Wo6PointBlocked(Vector3 pad, List<ModWorldObject> made)
        {
            // ---- a fixed piece in the place, then a player: the piece doesn't come, and nothing moves ----
            var stand = pad + new Vector3(-8f, 0f, 0f);
            yield return Wo6PlaceUp(stand, stand + Vector3.forward);
            var table = _wo6TableMade;
            if (table == null || !table.IsValid)
            {
                yield return Wo6Spawn(Wo6Table, pad + new Vector3(0f, 0.1f, 11.5f), made, o => table = o);
                yield return Wait(2f);
            }
            if (table != null && table.IsValid && (table.IsFixed || table.Fix()))
            {
                var tableAt = table.GameObject.transform.position;
                ModWorldObject refused = null;
                float asked = Time.realtimeSinceStartup;
                yield return Wo6Spawn(Wo6Chair, tableAt, made, o => refused = o);
                float answered = Time.realtimeSinceStartup - asked;
                yield return Wait(1f);
                Check("worldobjects: Respawn into a fixed piece answers Blocked at once and moves nothing",
                    _wo6Result == ModRespawnResult.Blocked && refused == null && answered < 10f && table.IsFixed && Vector3.Distance(tableAt, table.GameObject.transform.position) < 0.005f && Wo6Near(Wo6Chair, tableAt) == 0,
                    $"answered {_wo6Result} {Wo6Name(refused)} in {answered:F1} s, {Wo6Near(Wo6Chair, tableAt)} chair(s) there");
            }
            else Check("worldobjects: a fixed table for the next check", false, $"{_wo6Result}, {Wo6Name(table)}");
            var stood = LocalPc().GetPlayerTransform().position;
            ModWorldObject inPlayer = null;
            float asked2 = Time.realtimeSinceStartup;
            yield return Wo6Spawn(Wo6Table, new Vector3(stood.x, stand.y, stood.z), made, o => inPlayer = o);
            float answered2 = Time.realtimeSinceStartup - asked2;
            yield return Wait(1f);
            float shoved = Vector3.Distance(stood, LocalPc().GetPlayerTransform().position);
            Check("worldobjects: Respawn where a player stands answers Blocked at once and doesn't throw them",
                _wo6Result == ModRespawnResult.Blocked && inPlayer == null && answered2 < 10f && shoved < 0.5f && Wo6Near(Wo6Table, stand) == 0,
                $"answered {_wo6Result} {Wo6Name(inPlayer)} in {answered2:F1} s, player moved {shoved:F2} m; {Wo6Pose(stand)}");
        }

        private IEnumerator Wo6PointChairs(Vector3 pad, ModPlayer player, List<ModWorldObject> made)
        {
            GameObject wall = null;
            try
            {
                // ---- two chairs side by side ----
                var stand = pad + new Vector3(8f, 0f, 0f);
                yield return Wo6PlaceUp(stand, stand + Vector3.forward);
                ModWorldObject left = null, right = null;
                yield return Wo6Spawn(Wo6Chair, stand + new Vector3(-0.5f, 0.1f, 1.5f), made, o => left = o);
                yield return Wo6Spawn(Wo6Chair, stand + new Vector3(0.5f, 0.1f, 1.5f), made, o => right = o);
                if (left == null || right == null) { Check("worldobjects: the chairs spawn", false, $"{Wo6Name(left)}, {Wo6Name(right)}; {Wo6Pose(stand)}"); yield break; }
                yield return Wait(2f);
                yield return Wo6PlaceUp(stand, stand + Vector3.forward);
                Vector3 cl = Wo6Box(left.GameObject).center, cr = Wo6Box(right.GameObject).center;
                var pickLeft = Wo6Face(player, cl, null);
                var pickRight = Wo6Face(player, cr, null);
                Check("worldobjects: of two chairs side by side, the one faced", pickLeft == left && pickRight == right,
                    $"facing left: {Wo6Name(pickLeft)}{(pickLeft == left ? " (left)" : "")}, facing right: {(pickRight == right ? "right" : "not right")}");
                var hips = LocalPc().GetPlayerTransform().position;
                var middle = (cl + cr) * 0.5f - hips;
                middle.y = 0f;
                var past = hips + Quaternion.Euler(0f, 2f, 0f) * middle;
                var without = Wo6Face(player, past, null);
                var kept = Wo6Face(player, past, left);
                Check("worldobjects: a small camera turn past the middle keeps the pick", without == right && kept == left,
                    $"with no current: {Wo6Name(without)}{(without == right ? " (right)" : "")}, with the left one current: {(kept == left ? "left" : "not left")}");

                // ---- a wall between ----
                var before = Wo6Face(player, (cl + cr) * 0.5f, null);
                wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "ST worldobjects wall";
                wall.transform.position = stand + new Vector3(0f, 1.5f, 0.7f);
                wall.transform.localScale = new Vector3(5f, 3f, 0.1f);
                yield return Wait(0.3f);
                var behind = Wo6Face(player, (cl + cr) * 0.5f, null);
                Check("worldobjects: a wall between gives null", before != null && behind == null, $"without the wall {Wo6Name(before)}, with it {Wo6Name(behind)}");

                // ---- deleted while a replacement is due that never comes ----
                var stuck = left.GameObject;
                Wo6MarkReplaced(stuck);
                bool said = left.Delete();
                yield return Wait(1f);
                bool stands = stuck != null;
                yield return WaitFor(() => stuck == null, 25f);
                Check("worldobjects: a piece whose replacement never comes is deleted", said && stands && stuck == null, $"returned {said}, there after 1 s {stands}, gone in the end {stuck == null}");
            }
            finally
            {
                if (wall != null) UnityEngine.Object.Destroy(wall);
            }
        }

        /// <summary>As the game leaves a piece whose replacement failed to spawn.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Wo6MarkReplaced(GameObject go) => go.GetComponent<WorldDynamicObject>().bReplaced = true;

        private static string Wo6Name(ModWorldObject o) => o == null || !o.IsValid ? "nothing" : o.GameObject.name;

        private ModRespawnResult? _wo6Result;   // of the last Wo6Spawn; null = not answered

        private IEnumerator Wo6Spawn(string prefab, Vector3 at, List<ModWorldObject> made, Action<ModWorldObject> got)
        {
            bool done = false;
            _wo6Result = null;
            ModWorldObjects.Respawn(Wo6Origin(prefab, "WobblyIsland", at), (r, o) => { _wo6Result = r; if (o != null) made.Add(o); got(o); done = true; });
            yield return WaitFor(() => done, 25f);
        }

        /// <summary>Turns player 1's camera towards a point and asks Near in the same frame, before the game turns it back.</summary>
        private static ModWorldObject Wo6Face(ModPlayer player, Vector3 at, ModWorldObject current, Func<ModWorldObject, bool> accept = null)
        {
            var cam = ModCameras.All.FirstOrDefault(c => player.Equals(c.Player));
            if (cam == null) return null;
            var t = cam.Camera.transform;
            var was = t.rotation;
            // Near flattens the camera's forward, so what counts is the heading from the hips; aim that at the point.
            var hips = LocalPc().GetPlayerTransform().position;
            var heading = at - hips;
            heading.y = 0f;
            t.rotation = Quaternion.LookRotation(heading);
            try { return ModWorldObjects.Near(player, 2.5f, current, accept); }
            finally { t.rotation = was; }
        }

        // ------------------------------------------------------------------ the store

        private static object Wo6Do(ModWorldStore s, string method) =>
            typeof(ModWorldStore).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(s, null);

        private static string Wo6Path(ModWorldStore s, string property) =>
            (string)typeof(ModWorldStore).GetProperty(property, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(s, null);

        private static void Wo6Reload(ModWorldStore s) { Wo6Do(s, "UnloadNow"); Wo6Do(s, "LoadNow"); }

        private static string Wo6Read(string path) => File.Exists(path) ? File.ReadAllText(path) : "(no file)";

        private static List<string> Wo6Beside(string file, string kind) =>
            Directory.Exists(Path.GetDirectoryName(file))
                ? Directory.GetFiles(Path.GetDirectoryName(file)).Where(f => Path.GetFileName(f).StartsWith(Path.GetFileName(file) + kind, StringComparison.Ordinal)).ToList()
                : new List<string>();

        private static List<string> Wo6Backups(string dir, string name) =>
            Directory.Exists(dir)
                ? Directory.GetFiles(dir).Where(f => Path.GetFileName(f).StartsWith(name + ".", StringComparison.Ordinal)
                    && Path.GetFileName(f).Length == name.Length + 16).ToList()
                : new List<string>();

        private static void Wo6Clean(string file, string backupDir)
        {
            var name = Path.GetFileName(file);
            if (File.Exists(file)) File.Delete(file);
            foreach (var f in Wo6Beside(file, ".")) File.Delete(f);
            if (!Directory.Exists(backupDir)) return;
            foreach (var f in Directory.GetFiles(backupDir, name + "*")) File.Delete(f);
            foreach (var d in Directory.GetDirectories(backupDir, "old-*"))
            {
                foreach (var f in Directory.GetFiles(d, name + "*")) File.Delete(f);
                if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d);
            }
        }

        private IEnumerator Wo6Store()
        {
            const string name = "cwan.toolkitselftest.store.txt";
            Func<string, ModWorldStoreVerdict> check = Wo6Verdict;
            var s = ModWorldStore.For(this, name, check);
            int changed = 0;
            s.Changed += () => changed++;
            Check("worldobjects store: For gives the same store again, loaded in a world", ReferenceEquals(s, ModWorldStore.For(this, name, check)) && s.IsLoaded);
            if (!s.IsLoaded) yield break;
            string file = Wo6Path(s, "FilePath"), temp = Wo6Path(s, "TempPath"), backups = Wo6Path(s, "BackupDir");
            string info = Wo6Info(file);
            if (!File.Exists(info)) { Check("worldobjects store: every case", false, "no local SlotInfo.sav"); yield break; }
            try
            {
                bool refusedCheck = false;
                try { ModWorldStore.For(this, name, t => ModWorldStoreVerdict.Good); }
                catch (ArgumentException) { refusedCheck = true; }
                Check("worldobjects store: For with another check for the same file throws", refusedCheck);
                Wo6Do(s, "UnloadNow");
                Check("worldobjects store: unloaded, it holds nothing and refuses to save", !s.IsLoaded && s.Text == null && !s.CanSave && !s.Save("GOOD x"));
                Wo6Clean(file, backups);
                changed = 0;
                Wo6Do(s, "LoadNow");
                Check("worldobjects store: no file yet: loaded, Ok, no text, Changed fired", s.IsLoaded && s.State == ModWorldStoreState.Ok && s.Text == null && s.CanSave && changed > 0, $"{s.State}, {changed}x");

                bool saved = s.Save("GOOD 1");
                s.Flush();
                Check("worldobjects store: Save and Flush write the file", saved && Wo6Read(file) == "GOOD 1", Wo6Read(file));
                Wo6Reload(s);
                Check("worldobjects store: it loads what was written", s.Text == "GOOD 1" && s.State == ModWorldStoreState.Ok, $"{s.State} {s.Text}");
                s.Save("GOOD 2");
                string atOnce = Wo6Read(file);
                yield return Wait(3.5f);
                var made = Wo6Backups(backups, name);
                Check("worldobjects store: a save is written about 2 s later", atOnce == "GOOD 1" && Wo6Read(file) == "GOOD 2", $"at once {atOnce}, later {Wo6Read(file)}");
                Check("worldobjects store: the first write after a load backs the file up", made.Count == 1 && Wo6Read(made[0]) == "GOOD 1", $"{made.Count} backup(s)");

                File.WriteAllText(file, "junk");
                Wo6Reload(s);
                var damaged = Wo6Beside(file, ".damaged-");
                Check("worldobjects store: a damaged file: Recovered from the backup, written back at once",
                    s.State == ModWorldStoreState.Recovered && s.Text == "GOOD 1" && Wo6Read(file) == "GOOD 1" && s.RecoveredFrom != null && name + "." + s.RecoveredFrom.Value.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) == Path.GetFileName(made[0]) && s.KeptAs == null,
                    $"{s.State}, {s.Text}, file {Wo6Read(file)}, from {s.RecoveredFrom:yyyyMMdd-HHmmss}, backup {Path.GetFileName(made[0])}");
                Check("worldobjects store: the damaged file is kept", damaged.Count == 1 && Wo6Read(damaged[0]) == "junk");
                Wo6Reload(s);
                Check("worldobjects store: unloaded without saving and loaded again: same text, Ok", s.State == ModWorldStoreState.Ok && s.Text == "GOOD 1", $"{s.State} {s.Text}");

                File.Delete(file);
                Wo6Reload(s);
                Check("worldobjects store: a missing file with a good backup: Recovered", s.State == ModWorldStoreState.Recovered && s.Text == "GOOD 1" && Wo6Read(file) == "GOOD 1", $"{s.State} {s.Text}");

                Wo6Do(s, "UnloadNow");
                Wo6Clean(file, backups);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, "junk");
                Wo6Do(s, "LoadNow");
                Check("worldobjects store: damaged with no good backup: Damaged, no text, saving allowed, the file kept",
                    s.State == ModWorldStoreState.Damaged && s.Text == null && s.CanSave && Wo6Beside(file, ".damaged-").Count == 1 && s.KeptAs != null && s.KeptAs.StartsWith(name + ".damaged-") && s.RecoveredFrom == null, $"{s.State}, kept as {s.KeptAs}");

                File.WriteAllText(file, "NEW 9");
                Wo6Reload(s);
                bool refused = !s.Save("GOOD no");
                s.Flush();
                Check("worldobjects store: a newer file: Newer, saving refused, the file untouched",
                    s.State == ModWorldStoreState.Newer && !s.CanSave && refused && Wo6Read(file) == "NEW 9", $"{s.State}, file {Wo6Read(file)}");

                // ---- a check that throws says nothing about the file ----
                Wo6Do(s, "UnloadNow");
                File.WriteAllText(file, "GOOD kept");
                int asideBefore = Wo6Beside(file, ".damaged-").Count;
                bool savedThrowing;
                _wo6CheckThrows = true;
                try { Wo6Do(s, "LoadNow"); savedThrowing = s.Save("GOOD no"); }
                finally { _wo6CheckThrows = false; }
                var throwing = s.State;
                Check("worldobjects store: a check that throws: Blocked, saving refused, the file left alone",
                    throwing == ModWorldStoreState.Blocked && !savedThrowing && !s.CanSave && Wo6Read(file) == "GOOD kept" && Wo6Beside(file, ".damaged-").Count == asideBefore,
                    $"{throwing}, saved {savedThrowing}, file {Wo6Read(file)}, set aside {asideBefore} -> {Wo6Beside(file, ".damaged-").Count}");
                Wo6Reload(s);
                Check("worldobjects store: once the check works again the same file loads", s.State == ModWorldStoreState.Ok && s.Text == "GOOD kept", $"{s.State} {s.Text}");

                Wo6Do(s, "UnloadNow");
                File.WriteAllText(file, "GOOD 3");
                float t0 = Time.realtimeSinceStartup;
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Wo6Do(s, "LoadNow");
                    yield return WaitFor(() => s.IsLoaded, 6f);
                }
                float took = Time.realtimeSinceStartup - t0;
                Check("worldobjects store: a locked file: Blocked after about 2 s of tries, no text, saving refused",
                    s.IsLoaded && s.State == ModWorldStoreState.Blocked && s.Text == null && !s.CanSave && took > 1.5f, $"{s.State} after {took:F1} s");
                Check("worldobjects store: the locked file wasn't touched", Wo6Read(file) == "GOOD 3" && Wo6Beside(file, ".damaged-").Count == 1, Wo6Read(file));

                Wo6Do(s, "UnloadNow");
                Directory.CreateDirectory(backups);
                File.WriteAllText(backups + name + ".20200101-000000", "GOOD 0");
                File.Move(info, info + ".sttest");
                bool own;
                try
                {
                    // The same world, not saved by the game yet: its file is its own.
                    Wo6Do(s, "LoadNow");
                    own = s.State == ModWorldStoreState.Ok && s.Text == "GOOD 3" && File.Exists(file);
                    // Another world in the slot: the world it was last loaded in is unknown, which counts as another one.
                    Wo6Do(s, "UnloadNow");
                    typeof(ModWorldStore).GetField("world", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s, null);
                    Wo6Do(s, "LoadNow");
                }
                finally { File.Move(info + ".sttest", info); }
                Check("worldobjects store: no SlotInfo.sav, the same world: its own file is kept", own);
                var oldFiles = Wo6Beside(file, ".old-");
                var oldBackups = Directory.GetDirectories(backups, "old-*").SelectMany(d => Directory.GetFiles(d, name + "*")).ToList();
                Check("worldobjects store: no SlotInfo.sav, another world: file and backups set aside, nothing recovered",
                    s.State == ModWorldStoreState.Ok && s.Text == null && !File.Exists(file) && oldFiles.Count == 1 && Wo6Backups(backups, name).Count == 0 && oldBackups.Count == 1,
                    $"{s.State}, old files {oldFiles.Count}, old backups {oldBackups.Count}");

                File.WriteAllText(file + ".abandoned", "");
                Wo6Reload(s);
                s.Save("GOOD 4");
                s.Flush();
                Wo6Reload(s);
                Check("worldobjects store: a leftover .abandoned marker doesn't cost the next world its file", s.Text == "GOOD 4" && s.State == ModWorldStoreState.Ok && Wo6Read(file) == "GOOD 4", $"{s.State}, text {s.Text}, file {Wo6Read(file)}");
                using (new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    s.Save("GOOD 5");
                    Wo6Do(s, "UnloadNow");
                    string during = Wo6Read(file);
                    Wo6Do(s, "LoadNow");
                    Check("worldobjects store: a write that fails while unloading is kept, and its text is what loads",
                        during == "GOOD 4" && s.Text == "GOOD 5" && s.State == ModWorldStoreState.WriteFailing && s.CanSave, $"file {during}, text {s.Text}, {s.State}");
                    changed = 0;
                }
                yield return WaitFor(() => Wo6Read(file) == "GOOD 5", 25f);
                Check("worldobjects store: the retry writes it, and the state clears", Wo6Read(file) == "GOOD 5" && s.State == ModWorldStoreState.Ok && changed > 0, $"file {Wo6Read(file)}, {s.State}, Changed {changed}x");

                // ---- the world is deleted while a write waits: the next world in the slot must not get it ----
                using (new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    s.Save("GOOD deleted");
                    Wo6Do(s, "UnloadNow");
                    File.Move(info, info + ".sttest");
                    try { yield return Frames(2); }
                    finally { File.Move(info + ".sttest", info); }
                }
                Wo6Do(s, "LoadNow");
                Check("worldobjects store: a write still waiting when its world is deleted is dropped",
                    s.Text == "GOOD 5" && s.State == ModWorldStoreState.Ok && Wo6Read(file) == "GOOD 5", $"{s.State}, text {s.Text}, file {Wo6Read(file)}");

                // ---- SaveLines: the writing thread, on this game's runtime ----
                string[] Pieces(string tag) => new[] { "GOOD lines\n" }.Concat(Enumerable.Range(0, 200000).Select(i => $"{tag} record {i} é漢 😀 {new string('x', 60)}\n")).ToArray();
                byte[] Bytes(string[] pieces) => new System.Text.UTF8Encoding(false).GetBytes(string.Concat(pieces));
                bool Holds(byte[] bytes) => File.Exists(file) && new FileInfo(file).Length == bytes.Length && File.ReadAllBytes(file).SequenceEqual(bytes);
                var running = (IDictionary)typeof(ModWorldStore).GetField("Running", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

                var first = Pieces("a");
                var firstBytes = Bytes(first);
                bool took0 = s.SaveLines(first);
                yield return WaitFor(() => running.Count == 0 && new FileInfo(file).Length == firstBytes.Length, 30f);
                Check("worldobjects store: SaveLines writes the pieces' bytes after the pump's delay",
                    took0 && Holds(firstBytes) && s.State == ModWorldStoreState.Ok, $"saved {took0}, {s.State}, {new FileInfo(file).Length} of {firstBytes.Length} bytes");
                Wo6Reload(s);
                Check("worldobjects store: what SaveLines wrote loads again", s.State == ModWorldStoreState.Ok && s.Text == string.Concat(first), $"{s.State}, {s.Text?.Length} chars");

                var newer = Pieces("c");
                s.SaveLines(Pieces("b"));
                yield return WaitFor(() => running.Count > 0, 10f);
                bool wasRunning = running.Count > 0;
                s.SaveLines(newer);
                s.Flush();
                Check("worldobjects store: Flush while a write runs leaves the newest pieces on disk",
                    wasRunning && Holds(Bytes(newer)) && s.State == ModWorldStoreState.Ok, $"running {wasRunning}, {s.State}");

                // Held without sharing, as another program may: the replace fails.
                bool failing;
                var last = new[] { "GOOD after the lock\n" };
                using (var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    long before = held.Length;
                    s.SaveLines(last);
                    yield return WaitFor(() => s.State == ModWorldStoreState.WriteFailing, 20f);
                    failing = s.State == ModWorldStoreState.WriteFailing && held.Length == before;
                }
                yield return WaitFor(() => s.State == ModWorldStoreState.Ok && running.Count == 0, 30f);
                Check("worldobjects store: a map file held during the replace: WriteFailing, the old file kept, written once it's free",
                    failing && Holds(Bytes(last)) && s.State == ModWorldStoreState.Ok, $"failing {failing}, {s.State}");

                // ---- pruning: two backups on each of the last 10 days, then one more from a write ----
                Wo6Do(s, "UnloadNow");
                Wo6Clean(file, backups);
                Directory.CreateDirectory(backups);
                var fakes = new List<string>();
                for (int day = 0; day < 10; day++)
                    for (int sec = 1; sec <= 2; sec++)
                    {
                        var stamp = DateTime.Today.AddDays(-day).AddSeconds(sec).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                        File.WriteAllText(backups + name + "." + stamp, "GOOD p");
                        fakes.Add(name + "." + stamp);
                    }
                File.WriteAllText(backups + name + ".notastamp", "keep me");
                File.WriteAllText(file, "GOOD 6");
                Wo6Do(s, "LoadNow");
                s.Save("GOOD 7");
                s.Flush();
                var left = Wo6Backups(backups, name).Select(Path.GetFileName).Where(f => !f.EndsWith(".notastamp")).OrderByDescending(f => f, StringComparer.Ordinal).ToList();
                var fresh = left.Except(fakes).ToList();
                var all = fakes.Concat(fresh).OrderByDescending(f => f, StringComparer.Ordinal).ToList();
                var expected = all.Take(5).Union(Enumerable.Range(0, 7)
                    .Select(day => DateTime.Today.AddDays(-day).ToString("yyyyMMdd", CultureInfo.InvariantCulture))
                    .Select(date => all.FirstOrDefault(f => f.Substring(name.Length + 1, 8) == date))
                    .Where(f => f != null)).ToList();
                Check("worldobjects store: pruning keeps the newest 5 and the newest of each of the last 7 days",
                    fresh.Count == 1 && expected.OrderBy(f => f, StringComparer.Ordinal).SequenceEqual(left.OrderBy(f => f, StringComparer.Ordinal)),
                    $"{left.Count} left, {expected.Count} expected, {fresh.Count} new");
                Check("worldobjects store: a file with another name in the backup folder is left alone", File.Exists(backups + name + ".notastamp"));
            }
            finally
            {
                if (File.Exists(info + ".sttest") && !File.Exists(info)) File.Move(info + ".sttest", info);
                Wo6Do(s, "UnloadNow");
                Wo6Clean(file, backups);
            }
        }

        // ------------------------------------------------------------------ hands, places, travel (from probe 1)

        private sealed class Wo6Pull { public bool Held, HeldFirst20; public string Note = "not run"; }

        // Through ModInterop: on Game Pass a direct call throws for the empty Vector3?.
        private static void Wo6ForceGrab(RagdollHandJoint hand, GameObject go)
        {
            var grab = ModInterop.Method(typeof(RagdollHandJoint), "ForceGrab", typeof(GameObject), typeof(Vector3?), typeof(bool));
            if (grab == null) throw new MissingMethodException("RagdollHandJoint.ForceGrab");
            ModInterop.Call(grab, hand, go, null, true);
        }

        private IEnumerator Wo6Grab(ModWorldObject o, Wo6Pull r)
        {
            var go = o.GameObject;
            var origin = o.Origin;
            var at = Wo6Stand(go);
            if (at == null) { r.Note = "no free place beside the couch"; yield break; }
            var centre = Wo6Box(go).center;
            yield return Wo6Place(at.Value, centre);
            var body = LocalPc().GetPlayerCharacter().GetPlayerBody();
            var left = body.GetLeftHand();
            var right = body.GetRightHand();
            var away = Wo6Flat(at.Value - centre);
            Wo6ForceGrab(left, go);
            Wo6ForceGrab(right, go);
            int steps = 0, held = 0, leftGone = 0, rightGone = 0, both20 = 0;
            bool leftHad = false, rightHad = false;
            float t0 = Time.fixedTime;
            while (Time.fixedTime - t0 < 1.5f)
            {
                body.SetRagdollVelocity(away * 6f);
                yield return new WaitForFixedUpdate();
                // After a replacement the hands hold the new object.
                var now = o.IsValid ? o : ModWorldObjects.All.FirstOrDefault(x => x.Origin == origin);
                var cur = now != null ? now.GameObject : null;
                steps++;
                bool l = cur != null && left.IsGrabbingObject(cur), rr = cur != null && right.IsGrabbingObject(cur);
                if (l && rr) { held++; if (steps <= 20) both20++; }
                // The step at which each hand first lets go, after it had hold.
                if (l) leftHad = true; else if (leftHad && leftGone == 0) leftGone = steps;
                if (rr) rightHad = true; else if (rightHad && rightGone == 0) rightGone = steps;
            }
            left.ForceUngrab();
            right.ForceUngrab();
            float share = steps > 0 ? (float)held / steps : 0f;
            // A few steps pass between a replacement and its Appeared, so "held" isn't every step.
            r.Held = share >= 0.9f && !left.IsGrabbing() && !right.IsGrabbing();
            r.HeldFirst20 = both20 == 20 && !left.IsGrabbing() && !right.IsGrabbing();
            r.Note = $"held {share:P0}, {both20} of the first 20 steps with both hands; left {Wo6Gone(leftHad, leftGone)}, right {Wo6Gone(rightHad, rightGone)}, of {steps}";
            yield return Wait(2f);
        }

        private static string Wo6Gone(bool had, int step) => !had ? "never had hold" : step == 0 ? "never let go" : "first let go at step " + step;

        private static int _wo6Mask;
        private Vector3? _wo6Stand;
        private static float _wo6LastAppeared;

        private static void Wo6ComputeMask()
        {
            var layers = new SortedSet<int>();
            foreach (var c in LocalPc().GetPlayerCharacter().GetComponentsInChildren<Collider>()) if (!c.isTrigger) layers.Add(c.gameObject.layer);
            int mask = 0;
            for (int l = 0; l < 32; l++)
                foreach (int pl in layers)
                    if (!Physics.GetIgnoreLayerCollision(pl, l)) { mask |= 1 << l; break; }
            _wo6Mask = mask != 0 ? mask : LayerMask.GetMask("Terrain", "World", "WorldLarge", "Default", "Vehicle", "DynamicObject");
        }

        private static Vector3 Wo6Flat(Vector3 v) { v.y = 0f; return v.normalized; }

        private static List<Collider> Wo6Solid(GameObject go) => go.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger).ToList();

        private static Bounds Wo6Box(GameObject go)
        {
            var cols = Wo6Solid(go);
            if (cols.Count == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = cols[0].bounds;
            foreach (var c in cols.Skip(1)) b.Encapsulate(c.bounds);
            return b;
        }

        private static bool Wo6Ignored(Collider c)
        {
            if (c == null || c.GetComponentInParent<PlayerCharacter>() != null) return true;
            for (var t = c.transform; t != null; t = t.parent) if (t.name == "WorldBounds") return true;
            return false;
        }

        private static Vector3? Wo6Ground(float x, float z)
        {
            foreach (var h in Physics.SphereCastAll(new Vector3(x, 10000f, z), 0.35f, Vector3.down, 20000f, _wo6Mask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                if (!Wo6Ignored(h.collider) && h.distance > 0f && h.normal.y >= 0.3f) return new Vector3(x, h.point.y, z);
            return null;
        }

        /// <summary>A free place on the floor beside an object, with a clear view of it.</summary>
        private static Vector3? Wo6Stand(GameObject go)
        {
            var world = Wo6Box(go);
            var reach = Mathf.Max(world.extents.x, world.extents.z) + 0.5f;
            var dirs = new[] { new Vector2(0, 1), new Vector2(0, -1), new Vector2(1, 0), new Vector2(-1, 0), new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) };
            foreach (var extra in new[] { 0f, -0.4f })
                foreach (var raw in dirs)
                {
                    var dir = Wo6Flat(go.transform.rotation * new Vector3(raw.x, 0f, raw.y));
                    var p = world.center + dir * (reach + extra);
                    var floors = Physics.RaycastAll(new Vector3(p.x, world.max.y + 0.3f, p.z), Vector3.down, 20f, _wo6Mask, QueryTriggerInteraction.Ignore)
                        .Where(h => !Wo6Ignored(h.collider)).OrderBy(h => h.distance).ToList();
                    if (floors.Count == 0) continue;
                    float floor = floors[0].point.y;
                    if (Mathf.Abs(floor - world.min.y) > 0.25f) continue;
                    bool blocked = false;
                    foreach (var c in Physics.OverlapCapsule(new Vector3(p.x, floor + 0.47f, p.z), new Vector3(p.x, floor + 1.45f, p.z), 0.35f, _wo6Mask, QueryTriggerInteraction.Ignore))
                        if (!Wo6Ignored(c)) blocked = true;
                    if (blocked) continue;
                    var from = new Vector3(p.x, floor + 1f, p.z);
                    var to = world.center - from;
                    if (Physics.RaycastAll(from, to.normalized, to.magnitude, _wo6Mask, QueryTriggerInteraction.Ignore)
                            .Any(h => !Wo6Ignored(h.collider) && !h.collider.transform.IsChildOf(go.transform))) continue;
                    return new Vector3(p.x, floor, p.z);
                }
            return null;
        }

        private IEnumerator Wo6Place(Vector3 at, Vector3 lookAt)
        {
            var chr = LocalPc().GetPlayerCharacter();
            var rag = chr.GetRagdollController();
            if (rag.IsKnockedout())
            {
                rag.Wakeup(true);
                yield return WaitFor(() => !rag.IsKnockedout(), 10f);
            }
            var f = Wo6Flat(lookAt - at);
            chr.SetPlayerPositionAndRotation(at + Vector3.up * 0.15f, f == Vector3.zero ? Quaternion.identity : Quaternion.LookRotation(f), true);
            yield return Wait(0.6f);
        }

        /// <summary>
        /// Wo6Place with the player on their feet. The game can leave them limp without a knockout (after a spawn, a two-handed
        /// pull), and moving a limp player puts the feet at the place and the hips and head up to a body length away.
        /// </summary>
        private IEnumerator Wo6PlaceUp(Vector3 at, Vector3 lookAt)
        {
            var settled = new Outcome();
            var before = Wo6Pose(at);
            for (int i = 0; i < 3 && !settled.Ok; i++)
            {
                LocalPc().GetPlayerCharacter().GetRagdollController().Wakeup(true);   // nothing when they're up already
                yield return Wo6Place(at, lookAt);
                Vector3 hips0 = Vector3.zero, head0 = Vector3.zero;
                float since = Time.realtimeSinceStartup;
                yield return Until(() =>
                {
                    Vector3 hips = LocalPc().GetPlayerTransform().position, head = Wo6Head();
                    if (Vector3.Distance(hips, hips0) > 0.1f || Vector3.Distance(head, head0) > 0.15f) { hips0 = hips; head0 = head; since = Time.realtimeSinceStartup; }
                    return Wo6IsUp(at) && Time.realtimeSinceStartup - since >= 0.5f;
                }, 4f, settled);
            }
            Info($"[place] standing {settled.Ok}; before: {before}; now: {Wo6Pose(at)}");
            if (!settled.Ok) Check("worldobjects: player 1 stands still where they were put", false, Wo6Pose(at));
        }

        private static Vector3 Wo6Head() => LocalPc().GetPlayerCharacter().GetPlayerBody().GetHead().transform.position;

        /// <summary>Up, on the ground and at the place. Hips are about 0.45 m up when standing, at most 0.3 m when lying.</summary>
        private static bool Wo6IsUp(Vector3 at)
        {
            var chr = LocalPc().GetPlayerCharacter();
            var rag = chr.GetRagdollController();
            var hips = LocalPc().GetPlayerTransform().position;
            return rag.IsActiveRagdoll() && !rag.IsKnockedout() && chr.GetPlayerCharacterMovement().IsGrounded()
                && hips.y - at.y >= 0.33f && Wo6Head().y - hips.y >= 0.55f && new Vector2(hips.x - at.x, hips.z - at.z).magnitude <= 0.25f;
        }

        private static string Wo6Pose(Vector3 at)
        {
            var chr = LocalPc().GetPlayerCharacter();
            var rag = chr.GetRagdollController();
            var body = Wo6Box(chr.gameObject);
            return $"active {rag.IsActiveRagdoll()}, knocked out {rag.IsKnockedout()}, locked {StFields.Try(() => StFields.RagdollLocked(rag))?.ToString() ?? "?"}, grounded {chr.GetPlayerCharacterMovement().IsGrounded()}, "
                + $"hips {LocalPc().GetPlayerTransform().position:F2}, head {Wo6Head():F2}, body {body.min:F2} to {body.max:F2}, place {at:F2}";
        }

        /// <summary>Loads the area round a point as the game's fast travel does, then lands there.</summary>
        private IEnumerator Wo6Travel(float x, float z, Func<Vector3?> landing, Outcome result)
        {
            result.Ok = false;
            var loader = new GameObject("ST worldobjects chunk loader");
            try
            {
                loader.transform.position = new Vector3(x, 0f, z);
                loader.AddComponent<WorldKeepChunkLoadedLock>();
                var wm = UnityEngine.Object.FindObjectOfType<WorldManager>();
                var chunk = WorldManager.WorldToChunkSpace(new Vector3(x, 0f, z));
                if (wm.IsChunkValid(chunk)) yield return WaitFor(() => wm.IsSceneChunkLoaded(chunk), 30f);
                var tm = UnityEngine.Object.FindObjectOfType<WobblyTerrainManager>();
                if (tm != null)
                {
                    yield return null;
                    tm.UpdateTerrains();
                    yield return null;
                    yield return WaitFor(() => tm.HasFinishedLoadingTerrain(), 20f);
                }
                // Scene objects register one a frame: wait until no new one has appeared for a while.
                int count = -1;
                _wo6LastAppeared = Time.realtimeSinceStartup;
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - _wo6LastAppeared < 4f && Time.realtimeSinceStartup - t0 < 60f)
                {
                    if (_wo6Appeared.Count != count) { count = _wo6Appeared.Count; _wo6LastAppeared = Time.realtimeSinceStartup; }
                    yield return null;
                }
                var p = landing();
                if (p == null) { result.Detail = "no place to land"; yield break; }
                LocalPc().GetPlayerCharacter().SetPlayerPositionAndRotation(p.Value + Vector3.up * 0.15f, Quaternion.identity, true);
                result.Ok = true;
            }
            finally { UnityEngine.Object.Destroy(loader); }
            yield return Wait(1f);
        }

        /// <summary>Goes to the open pad and waits until the couch's square has unloaded (with its scene named, the scene too).</summary>
        private IEnumerator Wo6ToFar(string unloads, Outcome result)
        {
            yield return Wo6Travel(Wo6Pad.x, Wo6Pad.y, () => Wo6Ground(Wo6Pad.x, Wo6Pad.y), result);
            if (!result.Ok) yield break;
            var wm = UnityEngine.Object.FindObjectOfType<WorldManager>();
            var gone = new Outcome();
            yield return Until(() => !wm.IsSceneChunkLoaded(Wo6Chunk) && (unloads == null || ModWorldObjects.SceneLoad(unloads) == 0), 30f, gone);
            if (!gone.Ok) { result.Ok = false; result.Detail = "the couch's square didn't unload in 30 s"; }
        }

        /// <summary>Goes to the house with the couch and lands beside it.</summary>
        private IEnumerator Wo6ToW(Outcome result)
        {
            yield return Wo6Travel(Wo6At.x, Wo6At.z, () =>
            {
                var w = Wo6W();
                var stand = w != null ? Wo6Stand(w.GameObject) : null;
                if (stand != null) _wo6Stand = stand;
                return stand ?? _wo6Stand;
            }, result);
        }
    }
}
