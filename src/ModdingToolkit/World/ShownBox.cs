using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The ray against the box round what a thing shows, for one with nothing solid to hit. Plain numbers, so it's tested
    /// offline.
    /// </summary>
    internal static class ShownBox
    {
        private const float Under = 0.5f;

        /// <summary>
        /// The bottom a standing thing rests on: that of what's shown when its solid colliders reach more than 0.5 m below it
        /// (a windmill's tower would hang in the air), else that of the colliders. It only ever raises it, so a blade that's low
        /// for the moment changes nothing. <paramref name="shown"/> is null when nothing is shown. One that drives has physics, which
        /// would throw it out of the ground again, so it always rests on its colliders.
        /// </summary>
        internal static float RestingBottom(float solid, float? shown, bool drives = false) => !drives && shown is float seen && seen - solid > Under ? seen : solid;

        /// <summary>Whether a solid collider on one of these layers is on a layer the ray hits; without one the box is needed.</summary>
        internal static bool PointedAt(IEnumerable<int> solidLayers, int mask)
        {
            foreach (int layer in solidLayers)
                if ((mask & (1 << layer)) != 0) return true;
            return false;
        }

        /// <summary>
        /// Where the ray goes into the box, each side of it at least <paramref name="minSide"/> long. False when it misses,
        /// goes in no nearer than <paramref name="limit"/>, or starts inside (as a ray does with a collider round it).
        /// <paramref name="direction"/> has length 1.
        /// </summary>
        internal static bool Entry(Vector3 origin, Vector3 direction, Vector3 min, Vector3 max, float minSide, float limit, out float distance)
        {
            float enter = float.NegativeInfinity, leave = float.PositiveInfinity;
            distance = 0f;
            if (!Slab(origin.x, direction.x, min.x, max.x, minSide, ref enter, ref leave)
                || !Slab(origin.y, direction.y, min.y, max.y, minSide, ref enter, ref leave)
                || !Slab(origin.z, direction.z, min.z, max.z, minSide, ref enter, ref leave)) return false;
            if (enter > leave || enter < 0f || enter >= limit) return false;
            distance = enter;
            return true;
        }

        // Narrows the stretch of the ray to where it's between these two faces.
        private static bool Slab(float from, float way, float min, float max, float minSide, ref float enter, ref float leave)
        {
            float centre = (min + max) * 0.5f, half = Math.Max(max - min, minSide) * 0.5f;
            float low = centre - half - from, high = centre + half - from;
            if (way == 0f) return low <= 0f && high >= 0f;
            float a = low / way, b = high / way;
            enter = Math.Max(enter, Math.Min(a, b));
            leave = Math.Min(leave, Math.Max(a, b));
            return true;
        }
    }
}
