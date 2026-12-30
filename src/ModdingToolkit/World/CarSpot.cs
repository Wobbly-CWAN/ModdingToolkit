using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Where a vehicle that's in the way of something put back can go: which places are tried, and what makes one good ground.
    /// Plain numbers, so it's tested offline.
    /// </summary>
    internal static class CarSpot
    {
        private const float NearStep = 0.5f, NearTo = 6f, FarStep = 1f, FarTo = 20f, Clear = 0.3f;
        private const float Below = 1.5f, Above = 1f, Uneven = 0.6f, Puddle = 0.3f, Afloat = 0.5f;
        private const int Ways = 16;

        /// <summary>Offsets on the ground to try, nearest first.</summary>
        internal static IEnumerable<Vector2> Steps()
        {
            for (float r = NearStep; r <= FarTo + 0.01f; r += r < NearTo - 0.01f ? NearStep : FarStep)
                for (int i = 0; i < Ways; i++)
                {
                    double a = i * 2.0 * Math.PI / Ways;
                    yield return new Vector2((float)Math.Sin(a) * r, (float)Math.Cos(a) * r);
                }
        }

        /// <summary>Whether a flat box is clear of another, given by its two corners, by 0.3 m.</summary>
        internal static bool Outside(Vector2 centre, Vector2 half, Vector2 min, Vector2 max) =>
            centre.x + half.x <= min.x - Clear || centre.x - half.x >= max.x + Clear
            || centre.y + half.y <= min.y - Clear || centre.y - half.y >= max.y + Clear;

        /// <summary>
        /// Whether a vehicle whose lowest point is at <paramref name="from"/> can stand on these points: the ground under each
        /// (null: none) and how deep the water is there. <paramref name="floats"/>: a boat that's in water now, which needs
        /// water and keeps its height. <paramref name="top"/> is what its lowest point goes on.
        /// </summary>
        internal static bool Stands(float?[] ground, float[] water, float from, bool floats, out float top)
        {
            top = from;
            if (floats)
            {
                foreach (var depth in water)
                    if (depth < Afloat) return false;
                return true;
            }
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < ground.Length; i++)
            {
                if (!(ground[i] is float y) || y < from - Below || y > from + Above || water[i] > Puddle) return false;
                low = Math.Min(low, y);
                high = Math.Max(high, y);
            }
            if (ground.Length == 0 || high - low > Uneven) return false;
            top = high;
            return true;
        }
    }
}
