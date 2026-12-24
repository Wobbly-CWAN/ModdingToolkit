using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ModdingToolkit.Testing
{
    /// <summary>A copy of what the plane pipeline holds about one plane.</summary>
    public sealed class KitPlaneState
    {
        /// <summary>The flying mod's name, "game" or "outside".</summary>
        public string Owner;
        /// <summary>An outside mod patches the plane's flight.</summary>
        public bool Unknown;
        /// <summary>The eased residual after an outside mod, and the nose-wise one under the game's flight.</summary>
        public Vector3 Residual;
        public float ForwardResidual;
        public Vector3 LastingQueued, OneStepQueued;
        /// <summary>The step of the last pass.</summary>
        public int PassStep;
        /// <summary>Input put-backs after a pass: restored, or left alone because another writer changed it.</summary>
        public int InputRestores, InputKept;
        /// <summary>Why the last pass's owner step ran or didn't (the StepWhy name).</summary>
        public string Why;
        /// <summary>The game's forward speed before and after its code in the last pass.</summary>
        public float SpeedIn, SpeedOut;
        /// <summary>What the toolkit set as the owner's velocity, and the body's velocity at the end of the last pass.</summary>
        public Vector3 WrittenVelocity, VelocityAfterPass;
        /// <summary>By ModVehicleValue: what the last pass wrote (NaN: not written).</summary>
        public float[] Written;
        /// <summary>No written value is still waiting to be put back.</summary>
        public bool PutBack;
        public bool PendingPutBack;
        /// <summary>The names of the hooks skipped for this plane.</summary>
        public string[] Failed;
        public bool InActive, Available;
    }

    /// <summary>A copy of what the pipeline holds about one helicopter.</summary>
    public struct KitHeliState
    {
        public float TargetHeight, VerticalResidual;
    }

    // The vehicle pipeline (0.6.0).
    public static partial class KitProbe
    {
        public static bool PlaneHooksInstalled() => PipelineEngine.IsInstalled(ModVehicleKind.Plane);
        public static bool HeliHooksInstalled() => PipelineEngine.IsInstalled(ModVehicleKind.Helicopter);

        /// <summary>Null when the pipeline holds nothing about the body.</summary>
        public static KitPlaneState PlaneState(Rigidbody body)
        {
            if (body == null || !PlanePipeline.ByBody.TryGetValue(body.GetInstanceID(), out var e)) return null;
            var written = new float[ValueKeeper.Count];
            for (int i = 0; i < written.Length; i++)
                written[i] = (e.Keeper.PassWrittenMask & (1 << i)) != 0 ? e.Keeper.Written[i] : float.NaN;
            return new KitPlaneState
            {
                Owner = e.Owner != null ? Callbacks.Name(e.Owner.Mod) : PipelineEngine.PlaneUnknown ? "outside" : "game",
                Unknown = PipelineEngine.PlaneUnknown,
                Residual = e.Residual, ForwardResidual = e.ForwardResidual,
                LastingQueued = e.LastingQueued, OneStepQueued = e.OneStepQueued,
                PassStep = e.LastPassStep, Why = e.Why.ToString(),
                InputRestores = e.InputRestores, InputKept = e.InputKept,
                SpeedIn = e.SpeedIn, SpeedOut = e.SpeedOut,
                WrittenVelocity = e.WrittenVelocity, VelocityAfterPass = e.VelocityAfterPass,
                Written = written, PutBack = e.Keeper.WrittenMask == 0, PendingPutBack = e.PendingPutBack,
                Failed = e.Failed == null ? new string[0] : e.Failed.Select(r => r.Hook.Name).ToArray(),
                InActive = e.InActive, Available = ModVehiclePipeline.Available(ModVehicleKind.Plane)
            };
        }

        /// <summary>Null when the pipeline holds nothing about the body.</summary>
        public static KitHeliState? HeliState(Rigidbody body)
        {
            if (body == null || !HeliPipeline.ByBody.TryGetValue(body.GetInstanceID(), out var e)) return null;
            return new KitHeliState { TargetHeight = HeliPipeline.TargetHeight(e), VerticalResidual = e.VerticalResidual };
        }

        /// <summary>Times the passes (hooks on or off) and starts new means.</summary>
        public static void PipelineTiming(bool on)
        {
            PipelineEngine.TestTiming = on;
            PlanePipeline.PassTicks = PlanePipeline.PassCount = PlanePipeline.IdleTicks = PlanePipeline.IdleCount = 0;
            HeliPipeline.PassTicks = HeliPipeline.PassCount = 0;
        }

        private static double Ms(long ticks, long count) => count == 0 ? 0 : ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / count;

        /// <summary>Mean prefix + postfix, ms a pass.</summary>
        public static double PlanePassMeanMs() => Ms(PlanePipeline.PassTicks, PlanePipeline.PassCount);
        /// <summary>Mean cost of a pass with nothing to do, ms.</summary>
        public static double PlanePassIdleMeanMs() => Ms(PlanePipeline.IdleTicks, PlanePipeline.IdleCount);
        public static double HeliPassMeanMs() => Ms(HeliPipeline.PassTicks, HeliPipeline.PassCount);
        /// <summary>Passes counted since <see cref="PipelineTiming"/>.</summary>
        public static long PlanePassCount() => PlanePipeline.PassCount;
        public static long PlanePassIdleCount() => PlanePipeline.IdleCount;
        public static long HeliPassCount() => HeliPipeline.PassCount;

        /// <summary>Looks again for outside patches on the plane's flight.</summary>
        public static void RescanOutside() => PipelineEngine.OutsideScan();

        /// <summary>Starts recording the run order (stage * 100 + rank; 900 the owner decision, 400 the owner step).</summary>
        public static void StageOrderStart()
        {
            PipelineEngine.OrderCount = 0;
            PipelineEngine.LogOrder = true;
        }

        /// <summary>Stops recording and returns what was recorded.</summary>
        public static int[] StageOrderLog()
        {
            PipelineEngine.LogOrder = false;
            return PipelineEngine.OrderLog.Take(PipelineEngine.OrderCount).ToArray();
        }

        /// <summary>Every write to a game object the pipeline has made this session.</summary>
        public static long PipelineWrites() => PlanePipeline.Writes;

        /// <summary>Writes the game's currentSpeed.</summary>
        public static bool SetPlaneSpeed(Rigidbody body, float speed)
        {
            var movement = body ? body.GetComponent<PlayerPlaneMovement>() : null;
            return movement && PlanePipeline.SetSpeed(movement, speed);
        }

        /// <summary>The pilot's input read through the field and through the game's method.</summary>
        public static string PlaneInputReads(Rigidbody body)
        {
            var plane = body ? body.GetComponent<PlayerPlane>() : null;
            var input = plane ? plane.GetPlayerPlaneInput() : null;
            if (!input) return "no input";
            var f = PlanePipeline.FieldInput(input);
            var m = input.GetLatestInput();
            return $"field ({f.acceleration:0.###}, {f.xRotationAngle:0.###}, {f.yRotationAngle:0.###}), method ({m.acceleration:0.###}, {m.xRotationAngle:0.###}, {m.yRotationAngle:0.###})";
        }

        /// <summary>Turns a helicopter's engine on (which also enables it).</summary>
        public static bool HeliEngineOn(Rigidbody body)
        {
            var heli = body ? body.GetComponent<PlayerHelicopter>() : null;
            if (!heli) return false;
            heli.TurnEngineOn();
            return true;
        }

        /// <summary>Writes the game's latest plane input, outside any pass. False with the reason when it can't.</summary>
        public static bool SetPlaneInput(Rigidbody body, float throttle, float pitch, float yaw, out string reason)
        {
            var plane = body ? body.GetComponent<PlayerPlane>() : null;
            if (!plane) { reason = "not a plane"; return false; }
            if (!PlanePipeline.InputReachable) { reason = "the game's plane input isn't reachable on this build"; return false; }
            reason = PlanePipeline.SetInput(plane.GetPlayerPlaneInput(), throttle, pitch, yaw) ? null : "the plane has no input component";
            return reason == null;
        }

        /// <summary>The next plane prefix throws inside its guarded body.</summary>
        public static void ThrowInPlanePrefixOnce() => PlanePipeline.ThrowInPrefixOnce = true;
    }
}
