// The push meter's window math, without Unity: the offline tests compile this file.
using System;

namespace ModdingToolkit
{
    internal static class MotionMath
    {
        /// <summary>
        /// What one physics step changed beyond gravity and linear damping: <paramref name="outside"/> in m/s, and whether the
        /// body moved further than its velocity explains.
        /// </summary>
        internal static void Window(V3 vBefore, V3 pBefore, V3 vAfter, V3 pAfter, V3 gravity, bool useGravity, float drag, float dt,
                                    out V3 outside, out bool teleported)
        {
            outside = default; teleported = false;
            if (dt <= 0f) return;
            // Gravity, then PhysX linear damping.
            V3 expected = (useGravity ? V3.Add(vBefore, gravity.Scale(dt)) : vBefore).Scale(Math.Max(0f, 1f - drag * dt));
            outside = V3.Sub(vAfter, expected);
            float off = V3.Sub(V3.Sub(pAfter, pBefore), V3.Add(vBefore, vAfter).Scale(0.5f * dt)).Length;
            teleported = off > Math.Max(1f, 0.5f * vAfter.Length * dt + 0.5f);
        }
    }
}
