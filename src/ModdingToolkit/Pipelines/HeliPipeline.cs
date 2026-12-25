// The helicopter adapter: Read, and the one rule that needs a stage (a lasting vertical push moves the hover target).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    internal sealed class HeliEntry : VehicleEntry
    {
        internal PlayerHelicopterMovement Movement;
        internal PlayerHelicopter Heli;
        internal PlayerHelicopterInput InputComp;
        internal Rigidbody Body;
        internal Vector3 LastPosition;
        internal float VerticalResidual;
        internal float VerticalQueued;   // pushed since the last pass: joins the residual after the pass's life event
        internal float Raised;   // how far lasting pushes moved the hover target in this life (page)
    }

    internal static class HeliPipeline
    {
        private static GameField<PlayerHelicopterMovement, float> targetHeight;

        internal static readonly Dictionary<object, HeliEntry> ByKey = new Dictionary<object, HeliEntry>(ReferenceComparer.Instance);
        internal static readonly Dictionary<int, HeliEntry> ByBody = new Dictionary<int, HeliEntry>();
        private static readonly List<object> Gone = new List<object>();
        private static readonly HashSet<object> Refused = new HashSet<object>(ReferenceComparer.Instance);   // Create failed: not tried again

        internal static bool Live;
        internal static long PassTicks, PassCount;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Setup(PatchGroup g) => targetHeight = new GameField<PlayerHelicopterMovement, float>("targetHeight");

        internal static void RecomputeLive() =>
            Live = PipelineEngine.IsInstalled(ModVehicleKind.Helicopter) && !PipelineEngine.KindOff[(int)ModVehicleKind.Helicopter]
                && (PipelineEngine.Count(ModVehicleKind.Helicopter) > 0 || PushRouter.ActiveHelis.Count > 0);

        internal static float TargetHeight(HeliEntry e) => targetHeight[e.Movement];

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static HeliEntry Create(object movement)
        {
            if (Refused.Contains(movement)) return null;
            var m = ModInterop.As<PlayerHelicopterMovement>(movement);
            var heli = m != null ? m.GetComponent<PlayerHelicopter>() : null;
            var input = heli != null ? heli.GetPlayerHelicopterInput() : null;
            var body = m != null ? m.GetRigidbody() : null;
            var vehicle = body != null ? VehicleIndex.Of(body) : null;
            if (heli == null || input == null || vehicle == null)
            {
                Refused.Add(movement);
                PipelineEngine.LogOnce("pipeline-create-heli", "a helicopter without its parts isn't handled: " + (m != null ? m.name : "?"));
                return null;
            }
            var e = new HeliEntry { Movement = m, Heli = heli, InputComp = input, Body = body, Vehicle = vehicle };
            ByKey[movement] = e;
            ByBody[body.GetInstanceID()] = e;
            return e;
        }

        internal static bool Dead(HeliEntry e) => !e.Body || !e.Heli || !e.Movement;

        internal static bool Stepping(HeliEntry e) =>
            !Dead(e) && e.InputComp && !e.Body.isKinematic && e.Movement.GetNetworkObject()?.IsServer() == true
            && e.Heli.IsVehicleEnabled() && e.Heli.GetDriverPlayerController() != null;

        internal static void Prefix(object __instance)
        {
            HeliEntry e = null;
            try
            {
                if (!Live) return;
                long start = PipelineEngine.Timing ? Stopwatch.GetTimestamp() : 0;
                if (!ByKey.TryGetValue(__instance, out e)) e = Create(__instance);
                if (e == null || Dead(e)) return;
                Pass(__instance, e);
                if (start != 0)
                {
                    PassTicks += Stopwatch.GetTimestamp() - start;
                    PassCount++;
                }
            }
            catch (Exception ex) { PipelineEngine.KindFailed(ModVehicleKind.Helicopter, e, ex); }
        }

        private static void Pass(object instance, HeliEntry e)
        {
            int step = PhysicsTick.Step;
            bool gap = e.LastPassStep != step - 1;
            e.LastPassStep = step;
            var driver = e.Heli.GetDriverPlayerController();
            int driverId = driver ? driver.GetInstanceID() : 0;
            var body = e.Body;
            var position = body.position;
            var velocity = body.velocity;
            float dt = Time.fixedDeltaTime;
            if (gap || driverId != e.DriverId || (position - e.LastPosition).magnitude > 5f + 2f * velocity.magnitude * dt)
            {
                e.Failed?.Clear();
                e.VerticalResidual = e.Raised = 0f;
                e.DriverId = driverId;
            }
            e.LastPosition = position;
            e.VerticalResidual += e.VerticalQueued;
            e.VerticalQueued = 0f;

            PushMeter.SampleInPass(instance);

            e.Ctx = default;
            e.Ctx.vehicle = e.Vehicle;
            e.Ctx.dt = dt;
            e.Ctx.velocity = velocity;
            e.Ctx.angularVelocity = body.angularVelocity;
            var input = e.InputComp.GetLatestInput();
            e.Ctx.Input = new ModVehicleInput
            {
                Throttle = input.acceleration, Pitch = input.xRotationAngle, Yaw = input.yRotationAngle,
                Side = input.sideInput, Height = input.heightInput
            };
            PipelineEngine.Run(PipelineEngine.HeliRead, e, ModVehicleContext.ReadStage, true);

            // The hover target: the game's own balance in this pass then pulls toward the moved target.
            if (e.VerticalResidual != 0f && e.Movement.GetNetworkObject()?.IsServer() == true && driver && !body.isKinematic)
            {
                float keep = PushMath.Keep(dt);
                targetHeight[e.Movement] += e.VerticalResidual * dt;
                e.Raised += e.VerticalResidual * dt;
                PlanePipeline.Writes++;
                e.VerticalResidual *= keep;
                if (Math.Abs(e.VerticalResidual) < PushMath.Cutoff) e.VerticalResidual = 0f;
                if (e.VerticalResidual == 0f && e.VerticalQueued == 0f) PushRouter.Deactivate(e);
            }
            else if (e.VerticalResidual != 0f)
            {
                // Not host, no driver or kinematic: no hover target to move, so the push mustn't keep the hooks on.
                e.VerticalResidual = e.VerticalQueued = 0f;
                PushRouter.Deactivate(e);
            }
        }

        // Forces add up, so the push is applied now; only the hover target needs the pass.
        internal static void Push(PluginBase mod, ModVehicle vehicle, Vector3 dv, bool lasting)
        {
            PushRouter.Apply(vehicle.Body, dv);
            if (PipelineEngine.KindOff[(int)ModVehicleKind.Helicopter]) return;
            if (!ByBody.TryGetValue(vehicle.Body.GetInstanceID(), out var e)) e = Create(vehicle.Movement);
            if (e == null) return;
            e.PushStep = PhysicsTick.Step;
            e.Sums.Add(mod, dv, lasting);
            if (!lasting || dv.y == 0f || !Stepping(e)) return;
            e.VerticalQueued += dv.y;
            PushRouter.Activate(e);
        }

        internal static void Sweep()
        {
            Gone.Clear();
            foreach (var kv in ByKey)
                if (Dead(kv.Value)) Gone.Add(kv.Key);
            foreach (var key in Gone)
            {
                var e = ByKey[key];
                ByKey.Remove(key);
                PushRouter.Deactivate(e);
                int body = 0;
                foreach (var kv in ByBody)
                    if (kv.Value == e) { body = kv.Key; break; }
                ByBody.Remove(body);
            }
        }

        internal static void Clear()
        {
            ByKey.Clear();
            ByBody.Clear();
            Refused.Clear();
            foreach (var e in PushRouter.ActiveHelis) e.InActive = false;
            PushRouter.ActiveHelis.Clear();
            RecomputeLive();
        }
    }
}
