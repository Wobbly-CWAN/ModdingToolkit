using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Behind <see cref="ModWorld.WaterDepth"/>.</summary>
    internal static class DeepWater
    {
        // A capsule, not a point: the sea's trigger ends above the sea floor.
        private const float Up = 3f, Radius = 0.1f;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float Over(Vector3 feet)
        {
            float depth = 0f;
            foreach (var hit in Physics.OverlapCapsule(feet, feet + Vector3.up * Up, Radius, ~0, QueryTriggerInteraction.Collide))
            {
                var water = hit == null ? null : hit.GetComponentInParent<Water>();
                if (water == null || !water.IsDeep()) continue;
                var anchor = water.GetWaterAnchorTransform();
                if (anchor != null) depth = Mathf.Max(depth, anchor.position.y - feet.y);
            }
            return depth;
        }
    }
}
