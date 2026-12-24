// Steam: the pipeline's patches, with a finalizer, and the JIT warm-up.
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace ModdingToolkit
{
    internal static class PipelinePatches
    {
        internal static void Plane(PatchGroup g)
        {
            g.Patch(g.Method(typeof(PlayerPlaneMovement), "FixedUpdate_Special"),
                prefix: new HarmonyMethod(typeof(PlanePipeline), nameof(PlanePipeline.Prefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PlanePipeline), nameof(PlanePipeline.Postfix)) { priority = Priority.Last },
                finalizer: new HarmonyMethod(typeof(PlanePipeline), nameof(PlanePipeline.Finalizer)));
            PlanePipeline.Setup(g);
        }

        internal static void Helicopter(PatchGroup g)
        {
            g.Patch(g.Method(typeof(PlayerHelicopterMovement), "FixedUpdate_Special"),
                prefix: new HarmonyMethod(typeof(HeliPipeline), nameof(HeliPipeline.Prefix)) { priority = Priority.First });
            HeliPipeline.Setup(g);
        }

        internal static void WarmUp(List<MethodInfo> methods)
        {
            foreach (var m in methods)
            {
                if (m == null || m.IsGenericMethod || m.DeclaringType?.IsGenericType == true) continue;
                try { RuntimeHelpers.PrepareMethod(m.MethodHandle); }
                catch (System.Exception e) { PipelineEngine.LogOnce("pipeline-warmup", "warm-up failed: " + e.Message); }
            }
        }
    }
}
