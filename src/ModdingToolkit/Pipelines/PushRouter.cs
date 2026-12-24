// Push routing: queue for the vehicle's pass or apply now, the per-step flush of queues a pass missed, the page's sums.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>The pushes on one vehicle in the last second, per mod, for the debug page.</summary>
    internal sealed class PushSums
    {
        internal struct Slot
        {
            internal PluginBase Mod;
            internal Vector3 Lasting, OneStep;
            internal float Start, Last;
        }

        internal readonly Slot[] Slots = new Slot[5];   // four mods, then "others"

        /// <summary>The lasting pushes handed to a plane's owner and what it reported as used, in the last second.</summary>
        internal Vector3 Handed, Used;
        internal float HandedStart, HandedLast;

        internal void AddHanded(Vector3 handed, Vector3 used)
        {
            if (handed == Vector3.zero) return;
            float now = Time.fixedTime;
            if (now - HandedStart > 1f) { Handed = Used = default; HandedStart = now; }
            Handed += handed;
            Used += used;
            HandedLast = now;
        }

        internal void Add(PluginBase mod, Vector3 v, bool lasting)
        {
            int at = 4;
            float now = Time.fixedTime;
            for (int i = 0; i < 4; i++)
                if (ReferenceEquals(Slots[i].Mod, mod) || ReferenceEquals(Slots[i].Mod, null)) { at = i; break; }
            if (at == 4)
                for (int i = 0; i < 4; i++)
                    if (now - Slots[i].Last > 1f) { at = i; Slots[i] = default; break; }
            if (now - Slots[at].Start > 1f) { Slots[at] = default; Slots[at].Start = now; }
            if (at < 4) Slots[at].Mod = mod;
            if (lasting) Slots[at].Lasting += v;
            else Slots[at].OneStep += v;
            Slots[at].Last = now;
        }
    }

    internal static class PushRouter
    {
        internal static readonly List<PlaneEntry> ActivePlanes = new List<PlaneEntry>();
        internal static readonly List<HeliEntry> ActiveHelis = new List<HeliEntry>();
        private static int sinceSweep;

        internal static void Push(PluginBase mod, Rigidbody body, Vector3 value, ForceMode mode, bool lasting)
        {
            try
            {
                if (!NetFeature.OnMain) { Drop(mod, "thread", "off the main thread"); return; }
                if (body == null) { Drop(mod, "body", "on no body"); return; }
                if (!Finite(value)) { Drop(mod, "value", "that isn't a number"); return; }
                var v3 = PushMath.ToVelocityChange(new V3(value.x, value.y, value.z), (int)mode, body.mass, Time.fixedDeltaTime);
                var dv = new Vector3(v3.X, v3.Y, v3.Z);
                var vehicle = VehicleIndex.Of(body);
                var kind = vehicle != null ? vehicle.Kind : ModVehicleKind.Other;
                bool flies = kind == ModVehicleKind.Plane || kind == ModVehicleKind.Helicopter;
                if (flies ? vehicle.Movement.GetNetworkObject()?.IsServer() != true : !Net.IsAuthority)
                {
                    Drop(mod, "host", "on a vehicle or body not simulated on this PC");
                    return;
                }
                if (body.isKinematic) { Drop(mod, "kinematic", "on a kinematic body"); return; }

                if (flies)
                {
                    PipelineEngine.NotePush(kind);
                    PipelineEngine.Install(kind);
                }
                if (kind == ModVehicleKind.Plane) PlanePipeline.Push(mod, vehicle, dv, lasting);
                else if (kind == ModVehicleKind.Helicopter) HeliPipeline.Push(mod, vehicle, dv, lasting);
                else Apply(body, dv);
            }
            catch (Exception e) { PipelineEngine.LogOnce("pipeline-api:Push", "Push failed: " + e); }
        }

        private static bool Finite(Vector3 v) =>
            !float.IsNaN(v.x + v.y + v.z) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

        private static readonly HashSet<(PluginBase, string)> Dropped = new HashSet<(PluginBase, string)>();

        // A mod may push every step: the line is built once.
        private static void Drop(PluginBase mod, string reason, string what)
        {
            if (!Dropped.Add((mod, reason))) return;
            PipelineEngine.LogOnce("pipeline-push:" + reason + ":" + mod.Info.Metadata.GUID, $"{Callbacks.Name(mod)} pushed {what}: ignored");
        }

        /// <summary>A velocity change now, outside any pass.</summary>
        internal static void Apply(Rigidbody body, Vector3 dv)
        {
            if (dv == Vector3.zero) return;
            body.AddForce(dv, ForceMode.VelocityChange);
            PlanePipeline.Writes++;
        }

        internal static void Activate(PlaneEntry e)
        {
            if (e.InActive) return;
            e.InActive = true;
            ActivePlanes.Add(e);
            PlanePipeline.RecomputeLive();
        }

        internal static void Deactivate(PlaneEntry e)
        {
            if (!e.InActive) return;
            e.InActive = false;
            ActivePlanes.Remove(e);
            PlanePipeline.RecomputeLive();
        }

        internal static void Activate(HeliEntry e)
        {
            if (e.InActive) return;
            e.InActive = true;
            ActiveHelis.Add(e);
            HeliPipeline.RecomputeLive();
        }

        internal static void Deactivate(HeliEntry e)
        {
            if (!e.InActive) return;
            e.InActive = false;
            ActiveHelis.Remove(e);
            HeliPipeline.RecomputeLive();
        }

        /// <summary>Planes turned off: what was queued goes on as plain velocity changes.</summary>
        internal static void FlushPlanes()
        {
            for (int i = ActivePlanes.Count - 1; i >= 0; i--)
            {
                var e = ActivePlanes[i];
                try { if (!PlanePipeline.Dead(e)) Flush(e); }
                catch (Exception ex) { PipelineEngine.LogOnce("pipeline-entry", "a plane's pushes were dropped: " + ex); }
                Drop(e);
            }
        }

        private static void Flush(PlaneEntry e)
        {
            Apply(e.Body, e.OneStepQueued + e.LastingQueued);
            e.OneStepQueued = e.LastingQueued = default;
            e.QueuedStep = 0;
        }

        private static void Drop(PlaneEntry e)
        {
            e.OneStepQueued = e.LastingQueued = e.Residual = default;
            e.ForwardResidual = 0f;
            e.QueuedStep = 0;
            Deactivate(e);
        }

        private static void Drop(HeliEntry e)
        {
            e.VerticalResidual = e.VerticalQueued = 0f;
            Deactivate(e);
        }

        /// <summary>Once per step, before the physics (from <see cref="PhysicsTick"/>).</summary>
        internal static void Before()
        {
            int step = PhysicsTick.Step;
            // Each entry has its own try: one bad entry never stops the others, the put-backs or the sweep.
            for (int i = ActivePlanes.Count - 1; i >= 0; i--)
            {
                var e = ActivePlanes[i];
                try { Plane(e, step); }
                catch (Exception ex)
                {
                    PipelineEngine.LogOnce("pipeline-entry", "a plane's pushes were dropped: " + ex);
                    Drop(e);
                }
            }
            for (int i = ActiveHelis.Count - 1; i >= 0; i--)
            {
                var e = ActiveHelis[i];
                try
                {
                    if (HeliPipeline.Dead(e) || step - Math.Max(e.LastPassStep, e.PushStep) > 3) Drop(e);
                    else if (e.LastPassStep < step - 1 && !HeliPipeline.Stepping(e)) Drop(e);
                    else if (e.VerticalResidual == 0f && e.VerticalQueued == 0f) Deactivate(e);
                }
                catch (Exception ex)
                {
                    PipelineEngine.LogOnce("pipeline-entry", "a helicopter's pushes were dropped: " + ex);
                    Drop(e);
                }
            }
            PlanePipeline.PendingPutBacks();
            if (++sinceSweep < 60) return;
            sinceSweep = 0;
            PlanePipeline.Sweep();
            HeliPipeline.Sweep();
            VehicleIndex.Sweep();
        }

        private static void Plane(PlaneEntry e, int step)
        {
            if (PlanePipeline.Dead(e)) { Drop(e); return; }   // no AddForce on a destroyed body
            bool residual = e.Residual != Vector3.zero || e.ForwardResidual != 0f;
            // A pass that never comes must not keep the hooks on.
            if (residual && step - Math.Max(e.LastPassStep, e.PushStep) > 3) ZeroResiduals(e);
            if (e.OneStepQueued != Vector3.zero || e.LastingQueued != Vector3.zero)
            {
                if (!PlanePipeline.Stepping(e)) Flush(e);
                else if (step - e.QueuedStep > 3)
                {
                    Flush(e);
                    ModdingToolkitPlugin.LogSource?.LogWarning($"[pipeline] a plane's pass wasn't seen for 3 steps ({e.Vehicle}); its push applied at once");
                }
            }
            if (e.LastPassStep < step - 1 && !PlanePipeline.Stepping(e)) ZeroResiduals(e);
            if (e.OneStepQueued == Vector3.zero && e.LastingQueued == Vector3.zero && e.Residual == Vector3.zero && e.ForwardResidual == 0f)
                Deactivate(e);
        }

        private static void ZeroResiduals(PlaneEntry e)
        {
            e.Residual = default;
            e.ForwardResidual = 0f;
        }
    }
}
