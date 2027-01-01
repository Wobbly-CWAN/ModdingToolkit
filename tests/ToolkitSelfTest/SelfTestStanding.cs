// ModWorldObjects.SpawnStanding (--only standing): a lamp post that works and the mall's lift as a copy of its looks. Held,
// put down, picked up, cancelled, deleted; no script on what's in the hand; a Prepare that throws leaves nothing.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string StLampPost = "b61a5ed89b48be84b8f9615f9ef243ed";   // Lamp Post
        private const string StLift = "c858ae6c5507f8143911e1bcc182fcb2";   // MallElevator: it throws in Awake outside the mall

        private IEnumerator StandingChecks()
        {
            var from = LocalPc().GetPlayerTransform().position;
            var at = StGround(from + new Vector3(6f, 0f, 6f));
            var other = StGround(from + new Vector3(-6f, 0f, 6f));
            if (ModWorld.AreaAt(at) == null || ModWorld.AreaAt(other) == null) { Check("standing: loaded squares beside the player", false, at.ToString()); yield break; }
            // A car left here is "in the way" of a piece that's put down: remove the spawned ones with nobody in them.
            foreach (var v in UnityEngine.Object.FindObjectsOfType<PlayerVehicle>())
            {
                if (!v || v.IsSceneObject() || Vector3.Distance(v.transform.position, at) > 45f) continue;
                var seats = v.GetActionEnterExitInteract();
                if ((seats && seats.GetControllersInVehicleCount() > 0) || v.GetDriverPlayerController()) continue;
                Info($"standing: removing {v.name} at {v.transform.position:F2}, road AI {(bool)v.GetComponentInChildren<PlayerVehicleRoadAI>(true)}");
                v.DestroyGameObject();
            }
            yield return Wait(1f);

            // ---- a working one ----
            int prepared = 0;
            bool fail = false;
            var options = new ModStandingOptions
            {
                Works = true,
                Prepare = go =>
                {
                    prepared++;
                    if (fail) throw new InvalidOperationException("the self-test's prepare throws on purpose");
                },
            };
            ModWorldObject o = null;
            ModRespawnResult? result = null;
            bool early = true;
            ModWorldObjects.SpawnStanding(StLampPost, at, Quaternion.identity, options, (r, x) => { result = r; o = x; });
            early = result != null;
            yield return WaitFor(() => result != null, 25f);
            Check("standing: the lamp post arrives after the call, held",
                !early && result == ModRespawnResult.Done && o != null && o.IsValid && o.IsHeld && o.IsStanding && o.IsSpawned && !o.IsPlain && !o.IsInUse,
                $"early {early}, result {result}");
            if (o == null) yield break;
            string left = StNotKept(o.GameObject);
            Check("standing: in the hand only looks are on it, and Prepare hasn't run", left == "" && prepared == 0, $"left: {left}; prepared {prepared}");
            Check("standing: held, it has no solid collider and a measured box",
                o.GameObject.GetComponentsInChildren<Collider>().All(c => !c.enabled) && o.LocalBox.size.y > 1f, o.LocalBox.ToString());
            Check("standing: Loosen is false, and Fix while held", !o.Loosen() && !o.Fix());

            ModRespawnResult? put = null;
            o.PutDown(at, Quaternion.identity, r => put = r);
            var real = o.GameObject;
            Check("standing: PutDown answers within the call with the game's own object",
                put == ModRespawnResult.Done && prepared == 1 && real != null && real.GetComponent<HawkNetworkBehaviour>() != null && !o.IsHeld && o.IsFixed,
                $"result {put}, prepared {prepared}");
            var middle = real.GetComponentsInChildren<Collider>().First(c => c.enabled && !c.isTrigger).bounds.center;
            Check("standing: At finds it, and Fix takes no place",
                ModWorldObjects.At(new Ray(middle + Vector3.back * 3f, Vector3.forward), 6f) == o && o.Fix() && !o.Fix(at), middle.ToString("F2"));
            string name = real.name;
            yield return Wait(1f);

            Check("standing: it's picked up again", o.Hold() && o.IsHeld && o.IsValid);
            yield return Wait(0.5f);
            left = StNotKept(o.GameObject);
            Check("standing: the game's object is gone and a copy is in the hand", real == null && left == "", $"left: {left}");
            o.MoveHeld(other, Quaternion.Euler(0f, 90f, 0f));
            o.CancelHold();
            yield return WaitFor(() => !o.IsHeld, 10f);
            Check("standing: cancelled, it's the game's object at its old place",
                !o.IsHeld && prepared == 2 && o.GameObject.GetComponent<HawkNetworkBehaviour>() != null && Vector3.Distance(o.GameObject.transform.position, at) < 0.1f,
                $"prepared {prepared}, at {(o.IsValid ? o.GameObject.transform.position.ToString("F2") : "gone")}");
            yield return Wait(1f);

            // ---- a Prepare that throws ----
            Check("standing: picked up for the prepare that throws", o.Hold() && o.IsHeld, $"valid {o.IsValid}");
            o.MoveHeld(other, Quaternion.identity);
            yield return Wait(0.5f);
            int before = StNamed(name);   // the game's own lamp posts
            fail = true;
            put = null;
            o.PutDown(other, Quaternion.identity, r => put = r);
            yield return Wait(0.5f);
            Check("standing: a Prepare that throws answers Failed, and the copy stays in the hand",
                put == ModRespawnResult.Failed && o.IsHeld && o.IsValid && StNotKept(o.GameObject) == "" && StNamed(name) == before,
                $"result {put}, {before} then {StNamed(name)} of {name}");
            fail = false;
            var held = o.GameObject;
            Check("standing: deleted while held", o.Delete() && !o.IsValid);
            yield return Wait(0.5f);
            Check("standing: nothing of it is left", held == null && StNamed(name) == before);

            // ---- looks only ----
            o = null;
            result = null;
            ModWorldObjects.SpawnStanding(StLift, at, Quaternion.identity, new ModStandingOptions(), (r, x) => { result = r; o = x; });
            yield return WaitFor(() => result != null, 25f);
            Check("standing: the lift arrives held", result == ModRespawnResult.Done && o != null && o.IsHeld && o.IsStanding, $"result {result}");
            if (o == null) yield break;
            var copy = o.GameObject;
            left = StNotKept(copy);
            Check("standing: only the kept kinds are on the lift's copy", left == "", left);
            put = null;
            o.PutDown(at, Quaternion.identity, r => put = r);
            Check("standing: the copy is put down, solid",
                put == ModRespawnResult.Done && o.GameObject == copy && copy.GetComponentsInChildren<Collider>().Any(c => c.enabled), $"result {put}");
            yield return Wait(1f);
            Check("standing: it's picked up and cancelled", o.Hold() && o.MoveHeld(other, Quaternion.identity));
            o.CancelHold();
            yield return WaitFor(() => !o.IsHeld, 10f);
            Check("standing: cancelled, the copy is back", !o.IsHeld && o.GameObject == copy && Vector3.Distance(copy.transform.position, at) < 0.1f);
            Check("standing: deleted", o.Delete() && !o.IsValid);
            yield return Wait(1f);
            Check("standing: the copy is gone", copy == null);

            // ---- switched off by the game and never removed, as a broken traffic light ----
            o = null;
            result = null;
            ModWorldObjects.SpawnStanding(StLampPost, at, Quaternion.identity, options, (r, x) => { result = r; o = x; });
            yield return WaitFor(() => result != null, 25f);
            put = null;
            o?.PutDown(at, Quaternion.identity, r => put = r);
            yield return Wait(1f);
            var off = o != null && put == ModRespawnResult.Done ? o.GameObject : null;
            Check("standing: one more is put down", off != null, $"result {result}, put {put}");
            if (off != null)
            {
                off.SetActive(false);
                Check("standing: switched off, it's gone for the mod", !o.IsValid);
                yield return WaitFor(() => off == null, 10f);
                Check("standing: and soon removed, so it can't come back beside a new one", off == null);
            }

            // ---- two scripts on one object that require each other: the object is replaced ----
            yield return StPair("Double Bed Blue", "43d3e1d834d795d489416970bcad7944", at, true, false);
            yield return StPair("Windmill", "e86c97944c0fdb047a70e0911b5060ee", at, true, true);
            yield return StPair("Caterpillar", "fec8d475006b2f146946204af8893ca7", at, false, false);

            var count = typeof(ModWorldObjects).Assembly.GetType("ModdingToolkit.WorldObjectsFeature")
                .GetProperty("StandPrefabCount", BindingFlags.Static | BindingFlags.NonPublic);
            Check("standing: no prefab is kept loaded", count != null && (int)count.GetValue(null) == 0, count?.GetValue(null)?.ToString() ?? "no property");
        }

        private IEnumerator StPair(string name, string id, Vector3 at, bool works, bool lods)
        {
            ModWorldObject o = null;
            ModRespawnResult? result = null;
            ModWorldObjects.SpawnStanding(id, at, Quaternion.identity, new ModStandingOptions { Works = works }, (r, x) => { result = r; o = x; });
            yield return WaitFor(() => result != null, 25f);
            Check($"standing: {name} arrives held", result == ModRespawnResult.Done && o != null && o.IsHeld && o.IsStanding, $"result {result}");
            if (o == null) yield break;
            var copy = o.GameObject;
            string left = StNotKept(copy);
            var size = o.LocalBox.size;
            Check($"standing: {name}: only the kept kinds, something to see, over 1 m",
                left == "" && copy.GetComponentsInChildren<Renderer>().Any(r => r.enabled) && Mathf.Max(size.x, Mathf.Max(size.y, size.z)) > 1f,
                $"left: {left}; box {o.LocalBox}");
            if (works)
            {
                var made = lods ? StLods(copy) : "";
                ModRespawnResult? put = null;
                o.PutDown(at, Quaternion.identity, r => put = r);
                Check($"standing: {name} is put down", put == ModRespawnResult.Done && o.GameObject != copy, $"result {put}");
                // The game's object is made from the prefab, so its groups are the prefab's.
                if (lods)
                {
                    var own = put == ModRespawnResult.Done ? StLods(o.GameObject) : "";
                    Check($"standing: {name}'s copy has its LODGroup with as many LODs as the prefab's", made != "" && made == own, $"copy {made}, the prefab's {own}");
                }
            }
            yield return Wait(1f);
            o.Delete();
            yield return Wait(1f);
        }

        private static string StLods(GameObject go) =>
            go == null ? "" : string.Join(" ", ModInterop.Components(go, typeof(LODGroup), true)
                .Select(c => ModInterop.As<LODGroup>(c).GetLODs().Length.ToString()).ToArray());

        private static int StNamed(string name) => UnityEngine.Object.FindObjectsOfType<HawkNetworkBehaviour>().Count(b => b.name == name);

        private static Vector3 StGround(Vector3 near) =>
            ModWorldObjects.Surface(new Ray(near + Vector3.up * 20f, Vector3.down), 60f, out var point, out _) ? point : near;

        /// <summary>The classes on it that a looks-only copy mustn't have, or a collider that's off or a trigger; "" when none.</summary>
        private static string StNotKept(GameObject go) =>
            string.Join(", ", ModInterop.Components(go, typeof(Component), true).Where(c => !StKept(c)).Select(c => c.GetType().Name + " on " + c.name).ToArray());

        private static bool StKept(Component c)
        {
            if (ModInterop.As<Transform>(c) != null || ModInterop.As<MeshFilter>(c) != null || ModInterop.As<MeshRenderer>(c) != null
                || ModInterop.As<SkinnedMeshRenderer>(c) != null || ModInterop.As<LODGroup>(c) != null || ModInterop.As<Light>(c) != null
                || ModInterop.As<TMPro.TextMeshPro>(c) != null) return true;
            var box = ModInterop.As<Collider>(c);
            return box != null && !box.isTrigger && (ModInterop.As<BoxCollider>(c) != null || ModInterop.As<SphereCollider>(c) != null
                || ModInterop.As<CapsuleCollider>(c) != null || ModInterop.As<MeshCollider>(c) != null);
        }
    }
}
