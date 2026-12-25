// Game Pass: the same patches without a finalizer (the detour catches exceptions), and no warm-up (AOT).
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace ModdingToolkit
{
    internal static class PipelinePatches
    {
        internal static void Plane(PatchGroup g)
        {
            g.Patch(g.Method(typeof(PlayerPlaneMovement), "FixedUpdate_Special"),
                prefix: new HarmonyMethod(typeof(PlanePipeline), nameof(PlanePipeline.Prefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PlanePipeline), nameof(PlanePipeline.Postfix)) { priority = Priority.Last });
            PlanePipeline.Setup(g);
        }

        internal static void Helicopter(PatchGroup g)
        {
            g.Patch(g.Method(typeof(PlayerHelicopterMovement), "FixedUpdate_Special"),
                prefix: new HarmonyMethod(typeof(HeliPipeline), nameof(HeliPipeline.Prefix)) { priority = Priority.First });
            HeliPipeline.Setup(g);
        }

        internal static void WarmUp(List<MethodInfo> methods) { }
    }
}
