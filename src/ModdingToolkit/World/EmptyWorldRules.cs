using System;

namespace ModdingToolkit
{
    /// <summary>The empty world's rules without game or Unity types: the offline tests compile this file.</summary>
    internal static class EmptyWorldRules
    {
        /// <summary>How far from the middle, along X and along Z, things count as in the empty world. The lawn is 3 x 3 km.</summary>
        internal const float HalfSide = 1490f;

        internal static bool InArea(float x, float z) => Math.Abs(x) <= HalfSide && Math.Abs(z) <= HalfSide;
    }
}
