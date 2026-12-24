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

        /// <summary>A copy at that place, switched on, its colliders on. Throws, leaving nothing behind, when it can't be made harmless.</summary>
        private static GameObject MakeCopy(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            var holder = new GameObject("ModdingToolkit copy holder");
            GameObject copy = null;
            bool made = false;
            try
            {
                holder.SetActive(false);   // before the copy is in it: nothing on the copy wakes
                copy = UnityEngine.Object.Instantiate(prefab, holder.transform);
                Strip(copy);
                DimLights(copy);
                var t = copy.transform;
                t.SetPositionAndRotation(position, Quaternion.identity);
                t.SetParent(null, true);   // nothing but the kept kinds is on it now
                var active = SceneManager.GetActiveScene();
                if (active.IsValid() && active.isLoaded && copy.scene.name != active.name) SceneManager.MoveGameObjectToScene(copy, active);
                copy.SetActive(true);
                if (Solid(copy).Count == 0) BoxRound(copy);   // unrotated here, so the renderers' boxes are tight
                t.rotation = rotation;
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

        private static void Strip(GameObject copy)
        {
            var doomed = Unwanted(copy);
            // In passes: Unity refuses to destroy a component another one requires, until that one is gone.
            for (int pass = 0; pass < StripPasses && doomed.Count > 0; pass++)
            {
                doomed.Reverse();
                // Joints need their bodies, so they go first and the bodies last.
                foreach (var c in doomed.OrderBy(StripOrder).ToList())
                    if (c != null) UnityEngine.Object.DestroyImmediate(c);
                doomed = Unwanted(copy);
            }
            if (doomed.Count > 0)
                throw new InvalidOperationException("can't be removed: " + string.Join(", ", doomed.Select(c => GameCasts.ClassName(c)).Distinct().ToArray()));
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

        // Without one nobody could point at it: one box round what's seen.
        private static void BoxRound(GameObject copy)
        {
            Bounds? all = null;
            foreach (var r in copy.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || r.bounds.size == Vector3.zero) continue;
                if (all == null) { all = r.bounds; continue; }
                var box = all.Value;
                box.Encapsulate(r.bounds);
                all = box;
            }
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
