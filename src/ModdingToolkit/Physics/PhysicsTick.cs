using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>The toolkit's once-per-physics-step entry, before the physics runs.</summary>
    internal static class PhysicsTick
    {
        private static float lastFixedTime = -1f;
        internal static int Step;

        internal static void Before()
        {
            // Game Pass calls this twice a step: from the plugin host and from the plugin's own forwarded FixedUpdate.
            if (Time.fixedTime == lastFixedTime) return;
            lastFixedTime = Time.fixedTime;
            Step++;
            try { PhysicsFeature.Step(); }
            catch (Exception e) { PhysicsFeature.LogOnce("physics-tick", "the claims step failed: " + e); }
            try { PushMeter.Before(); }
            catch (Exception e) { PhysicsFeature.LogOnce("meter-tick", "the push meter step failed: " + e); }
            try { PushRouter.Before(); }
            catch (Exception e) { PhysicsFeature.LogOnce("pipeline-tick", "the pipeline step failed: " + e); }
        }
    }
}
