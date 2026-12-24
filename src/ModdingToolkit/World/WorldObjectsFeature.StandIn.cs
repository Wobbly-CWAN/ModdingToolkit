using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// The looks-only copy of a game prefab. No script of the game may ever start on it: it's made under a switched-off
    /// holder, where Unity calls nothing, everything that isn't on the list is destroyed there, and only a copy with nothing
    /// else left is switched on. The prefab itself is only read.
    /// </summary>
    internal static partial class WorldObjectsFeature
    {
        private const int StripPasses = 10, CopyLights = 4;
        // A few prefabs have a collider left a kilometre away, or their pivot that far from everything they show.
        private const float StrayGap = 50f, PivotGap = 20f;

        // By the class's full name, not by "is a": a game class derived from one of these doesn't pass.
        private static readonly HashSet<string> KeptAlways = new HashSet<string>(StringComparer.Ordinal)
        {
            "UnityEngine.Transform", "UnityEngine.RectTransform", "UnityEngine.MeshFilter", "UnityEngine.MeshRenderer",
            "UnityEngine.SkinnedMeshRenderer", "UnityEngine.LODGroup", "UnityEngine.Light", "TMPro.TextMeshPro",
        };
        private static readonly HashSet<string> KeptSolid = new HashSet<string>(StringComparer.Ordinal)
        {
            "UnityEngine.BoxCollider", "UnityEngine.SphereCollider", "UnityEngine.CapsuleCollider", "UnityEngine.MeshCollider",
        };

        /// <summary>
        /// A copy at that place, switched on, its colliders on. Throws, leaving nothing behind, when it can't be made harmless.
        /// <paramref name="works"/>: the game's own object takes its place, so its pivot and colliders stay the prefab's.
        /// </summary>
        private static GameObject MakeCopy(GameObject prefab, Vector3 position, Quaternion rotation, bool works, bool drives = false)
        {
            var holder = new GameObject("ModdingToolkit copy holder");
            GameObject copy = null;
            bool made = false;
            try
            {
                holder.SetActive(false);   // before the copy is in it: nothing on the copy wakes
                copy = UnityEngine.Object.Instantiate(prefab, holder.transform);
                var wheels = drives ? NoteWheels(copy) : null;
                copy = Strip(copy);
                DimLights(copy);
                var t = copy.transform;
                t.SetPositionAndRotation(position, Quaternion.identity);
                t.SetParent(null, true);   // nothing but the kept kinds is on it now
                var active = SceneManager.GetActiveScene();
                if (active.IsValid() && active.isLoaded && copy.scene.name != active.name) SceneManager.MoveGameObjectToScene(copy, active);
                copy.SetActive(true);
                // Unrotated here, so the renderers' boxes are tight.
                if (!works) DropStrays(copy);
                if (Solid(copy).Count == 0) BoxRound(copy);
                if (wheels != null) WheelBoxes(copy, wheels);
                if (!works) copy = NearPivot(copy);
                copy.transform.rotation = rotation;
                made = true;
                return copy;
            }
            finally
            {
                if (!made && copy != null)
                {
                    copy.SetActive(false);
                    UnityEngine.Object.Destroy(copy);
                }
                UnityEngine.Object.DestroyImmediate(holder);
            }
        }

        /// <summary>The copy with nothing but the kept kinds on it; another object than <paramref name="copy"/> when its root had to be replaced.</summary>
        private static GameObject Strip(GameObject copy)
        {
            var doomed = Unwanted(copy);
            // In passes: Unity refuses to destroy a component another one requires, until that one is gone.
            for (int pass = 0; pass < StripPasses && doomed.Count > 0; pass++)
            {
                int before = doomed.Count;
                doomed.Reverse();
                // Joints need their bodies, so they go first and the bodies last.
                foreach (var c in doomed.OrderBy(StripOrder).ToList())
                    if (c != null) UnityEngine.Object.DestroyImmediate(c);
                doomed = Unwanted(copy);
                if (doomed.Count >= before) break;   // what's left won't go by another pass
            }
            if (doomed.Count > 0)
            {
                // Two scripts that require each other can't be removed, but their whole object can be destroyed.
                foreach (var old in doomed.GroupBy(c => c.gameObject.GetInstanceID()).Select(g => g.First().gameObject).ToList())
                {
                    bool isRoot = old == copy;
                    var fresh = Replace(old, copy);
                    if (isRoot) copy = fresh;
                }
                doomed = Unwanted(copy);
            }
            if (doomed.Count > 0)
                throw new InvalidOperationException("can't be removed: " + string.Join(", ", doomed.Select(c => GameCasts.ClassName(c)).Distinct().ToArray()));
            return copy;
        }

        /// <summary>
        /// A new object in <paramref name="old"/>'s place with its children, its LODGroup and its colliders; <paramref name="old"/>
        /// is destroyed with its scripts. Only under the switched-off holder, so nothing wakes.
        /// </summary>
        private static GameObject Replace(GameObject old, GameObject root)
        {
            var was = old.transform;
            var kept = new List<Component>();
            foreach (var c in old.GetComponents<Component>())
            {
                if (c == null || !MayStay(c)) continue;
                var name = GameCasts.ClassName(c);
                if (name == "UnityEngine.Transform") continue;
                if (name != "UnityEngine.LODGroup" && !KeptSolid.Contains(name))
                    throw new InvalidOperationException("can't be taken over: " + name);
                kept.Add(c);
            }
            if (ModInterop.As<RectTransform>(was) != null) throw new InvalidOperationException("can't be taken over: UnityEngine.RectTransform");

            var fresh = new GameObject(old.name) { layer = old.layer };
            var t = fresh.transform;
            t.SetParent(was.parent, false);
            t.localPosition = was.localPosition;
            t.localRotation = was.localRotation;
            t.localScale = was.localScale;
            t.SetSiblingIndex(was.GetSiblingIndex());
            fresh.SetActive(old.activeSelf);
            if (fresh.activeInHierarchy) throw new InvalidOperationException("the new object isn't under the switched-off holder");

            foreach (var c in kept) TakeOver(c, fresh);
            while (was.childCount > 0) was.GetChild(0).SetParent(t, false);
            foreach (var r in (old == root ? fresh : root).GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.rootBone == was) r.rootBone = t;
                var bones = r.bones;
                bool changed = false;
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] == was) { bones[i] = t; changed = true; }
                if (changed) r.bones = bones;
            }
            UnityEngine.Object.DestroyImmediate(old);
            return fresh;
        }

        // Only what MayStay let through: an LODGroup, or an enabled, solid collider.
        private static void TakeOver(Component from, GameObject to)
        {
            var lod = ModInterop.As<LODGroup>(from);
            if (lod != null)
            {
                var group = to.AddComponent<LODGroup>();
                group.SetLODs(lod.GetLODs());   // the array as it came, for IL2CPP
                group.size = lod.size;
                group.localReferencePoint = lod.localReferencePoint;
                group.fadeMode = lod.fadeMode;
                group.animateCrossFading = lod.animateCrossFading;
                group.enabled = lod.enabled;
                return;
            }
            var box = ModInterop.As<BoxCollider>(from);
            if (box != null)
            {
                var added = to.AddComponent<BoxCollider>();
                added.center = box.center;
                added.size = box.size;
                added.sharedMaterial = box.sharedMaterial;
                return;
            }
            var sphere = ModInterop.As<SphereCollider>(from);
            if (sphere != null)
            {
                var added = to.AddComponent<SphereCollider>();
                added.center = sphere.center;
                added.radius = sphere.radius;
                added.sharedMaterial = sphere.sharedMaterial;
                return;
            }
            var capsule = ModInterop.As<CapsuleCollider>(from);
            if (capsule != null)
            {
                var added = to.AddComponent<CapsuleCollider>();
                added.center = capsule.center;
                added.radius = capsule.radius;
                added.height = capsule.height;
                added.direction = capsule.direction;
                added.sharedMaterial = capsule.sharedMaterial;
                return;
            }
            var mesh = ModInterop.As<MeshCollider>(from);
            if (mesh == null) throw new InvalidOperationException("can't be taken over: " + GameCasts.ClassName(from));
            var shaped = to.AddComponent<MeshCollider>();
            shaped.cookingOptions = mesh.cookingOptions;
            shaped.convex = mesh.convex;
            shaped.sharedMesh = mesh.sharedMesh;
            shaped.sharedMaterial = mesh.sharedMaterial;
        }

        private static int StripOrder(Component c) =>
            ModInterop.As<Joint>(c) != null ? 0 : ModInterop.As<Rigidbody>(c) != null ? 2 : 1;

        /// <summary>Everything on the copy that may not stay. A missing script reads as null: there's nothing there to run.</summary>
        private static List<Component> Unwanted(GameObject copy)
        {
            var found = new List<Component>();
            foreach (var c in copy.GetComponentsInChildren<Component>(true))
                if (c != null && !MayStay(c)) found.Add(c);
            return found;
        }

        private static bool MayStay(Component c)
        {
            var name = GameCasts.ClassName(c);
            if (KeptAlways.Contains(name)) return true;
            if (!KeptSolid.Contains(name)) return false;
            var collider = ModInterop.As<Collider>(c);
            return collider != null && collider.enabled && !collider.isTrigger;
        }

        // The strongest few stay, without shadows: some sewer rooms have 35.
        private static void DimLights(GameObject copy)
        {
            var lit = copy.GetComponentsInChildren<Light>(true)
                .Where(l => l != null && l.enabled && OnInCopy(l.transform, copy.transform))
                .OrderByDescending(l => l.range * l.intensity).ToList();
            foreach (var l in copy.GetComponentsInChildren<Light>(true))
            {
                if (l == null) continue;
                l.shadows = LightShadows.None;
                l.enabled = false;
            }
            foreach (var l in lit.Take(CopyLights)) l.enabled = true;
        }

        private static bool OnInCopy(Transform t, Transform copy)
        {
            for (; t != null && t != copy; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        // Colliders far from all that's seen would make its box a kilometre long, and no place would take it.
        private static void DropStrays(GameObject copy)
        {
            if (!(Seen(copy) is Bounds seen)) return;
            Physics.SyncTransforms();
            foreach (var c in Solid(copy))
                if (Apart(seen, c.bounds) > StrayGap) UnityEngine.Object.DestroyImmediate(c);
        }

        /// <summary>
        /// The copy itself, or, when its pivot is far from all of it, a new object in its place with the copy below it, moved so
        /// that the pivot is under its middle. The same prefab always gives the same, so a saved place stays right.
        /// </summary>
        private static GameObject NearPivot(GameObject copy)
        {
            var t = copy.transform;
            var pivot = t.position;
            Physics.SyncTransforms();
            var box = Seen(copy);
            foreach (var c in Solid(copy)) box = With(box, c.bounds);
            if (!(box is Bounds all) || Apart(all, new Bounds(pivot, Vector3.zero)) <= PivotGap) return copy;
            var root = new GameObject(copy.name) { layer = copy.layer };
            if (root.scene.name != copy.scene.name) SceneManager.MoveGameObjectToScene(root, copy.scene);
            root.transform.position = pivot;
            t.SetParent(root.transform, true);
            t.position = pivot + pivot - new Vector3(all.center.x, all.min.y, all.center.z);
            return root;
        }

        /// <summary>The gap between two boxes along the axis where it's widest; 0 or less when they touch.</summary>
        private static float Apart(Bounds a, Bounds b)
        {
            Vector3 one = a.min - b.max, other = b.min - a.max;
            return Mathf.Max(Mathf.Max(one.x, one.y, one.z), Mathf.Max(other.x, other.y, other.z));
        }

        private static Bounds With(Bounds? all, Bounds more)
        {
            if (all == null) return more;
            var box = all.Value;
            box.Encapsulate(more);
            return box;
        }

        private static Bounds? Seen(GameObject copy)
        {
            Bounds? all = null;
            foreach (var r in copy.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || r.bounds.size == Vector3.zero) continue;
                all = With(all, r.bounds);
            }
            return all;
        }

        // Without one nobody could point at it: one box round what's seen.
        private static void BoxRound(GameObject copy)
        {
            var all = Seen(copy);
            if (all == null) throw new InvalidOperationException("there's nothing to see or to touch on it");
            var t = copy.transform;
            var scale = t.lossyScale;
            var added = copy.AddComponent<BoxCollider>();
            added.center = t.InverseTransformPoint(all.Value.center);
            added.size = new Vector3(all.Value.size.x / Mathf.Max(Mathf.Abs(scale.x), 1e-4f),
                all.Value.size.y / Mathf.Max(Mathf.Abs(scale.y), 1e-4f), all.Value.size.z / Mathf.Max(Mathf.Abs(scale.z), 1e-4f));
        }
    }
}
