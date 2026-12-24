// The plane adapter: one entry per plane, the prefix and postfix around the game's step, the hand-back, pushes, the keeper.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    internal sealed class PlaneEntry : VehicleEntry
    {
        internal PlayerPlaneMovement Movement;
        internal PlayerPlane Plane;
        internal PlayerPlaneInput InputComp;
        internal Rigidbody Body;
        internal ValueKeeper Keeper;
        internal int QueuedStep, LastKind;   // LastKind: 0 game, 1 mod, 2 unknown
        internal int InputRestores, InputKept;   // input put-backs: restored, or left because someone else changed it
        internal bool InPass, Driven, Locked, Host, ValuesRan, PendingPutBack, InputWritten, SeenDeep;
        internal bool InputChanged;                                             // the last pass changed the input (page)
        internal readonly uint[] ModifiedBy = new uint[ValueKeeper.Count];       // ValuesBefore ranks per value (page)
        internal PlaneInput InputOriginal, InputModified;
        internal PipelineReg Owner, OwnerLastStep;
        internal StepWhy Why;
        internal float OwnerSpeed, SpeedIn, SpeedOut, SeenTop, SeenReverse, SeenAccel, ForwardResidual;
        internal Vector3 Measured, LastPosition, WrittenVelocity, VelocityAfterPass;
        internal Vector3 LastingQueued, OneStepQueued, LastOneStep, Residual;
        internal long PrefixTicks;
    }

    internal static class PlanePipeline
    {
        private sealed class Slots : IValueSlots
        {
            internal PlayerPlaneMovement Movement;
            public float Get(int i) => Field(i)[Movement];
            public void Set(int i, float value) => Field(i)[Movement] = value;
        }

        internal static readonly string[] ValueNames = { "top speed", "reverse top speed", "lift speed", "lift force", "acceleration", "turn rate" };

        private static GameField<PlayerPlaneMovement, float> speed, top, reverse, lift, liftForce, acceleration, turnRate;
        // Written through the field, read through GetLatestInput: on Game Pass the interop getter of a struct field typed T boxes twice and returns garbage (IL2CPP.cs PointerToValueGeneric).
        private static GameField<InputBufferMonoBehaviour<PlaneInput>, PlaneInput> latestInput;
        internal static bool InputReachable => latestInput != null;
        internal static PlaneInput FieldInput(PlayerPlaneInput c) => latestInput != null ? latestInput[c] : default;

        internal static readonly Dictionary<object, PlaneEntry> ByKey = new Dictionary<object, PlaneEntry>(ReferenceComparer.Instance);
        internal static readonly Dictionary<int, PlaneEntry> ByBody = new Dictionary<int, PlaneEntry>();
        private static readonly List<object> Gone = new List<object>();
        private static readonly HashSet<object> Refused = new HashSet<object>(ReferenceComparer.Instance);   // Create failed: not tried again

        /// <summary>Whether the passes have anything to do.</summary>
        internal static bool Live;

        /// <summary>Every write to a game object the pipeline actually makes (planes, helicopters and pushes).</summary>
        internal static long Writes;

        internal static bool ThrowInPrefixOnce;   // KitProbe (P13b)
        internal static long PassTicks, PassCount, IdleTicks, IdleCount;

        private static GameField<PlayerPlaneMovement, float> Field(int i)
        {
            switch ((ModVehicleValue)i)
            {
                case ModVehicleValue.TopSpeed: return top;
                case ModVehicleValue.ReverseTopSpeed: return reverse;
                case ModVehicleValue.LiftSpeed: return lift;
                case ModVehicleValue.LiftForce: return liftForce;
                case ModVehicleValue.Acceleration: return acceleration;
                default: return turnRate;
            }
        }

        /// <summary>The group's setup: throws when a field is gone, so the group is off. The input field is optional.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Setup(PatchGroup g)
        {
            Fields();
            g.Optional("host controls", _ => latestInput = new GameField<InputBufferMonoBehaviour<PlaneInput>, PlaneInput>("latestInput"));
        }

        // Also for ModVehicle's reads before any hook is installed.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Fields()
        {
            if (turnRate != null) return;
            speed = new GameField<PlayerPlaneMovement, float>("currentSpeed");
            top = new GameField<PlayerPlaneMovement, float>("forwardMaxSpeed");
            reverse = new GameField<PlayerPlaneMovement, float>("reverseMaxSpeed");
            lift = new GameField<PlayerPlaneMovement, float>("liftSpeed");
            acceleration = new GameField<PlayerPlaneMovement, float>("accerationSpeed");
            liftForce = new GameField<PlayerPlaneMovement, float>("liftForce");
            turnRate = new GameField<PlayerPlaneMovement, float>("rotationSpeed");
        }

        internal static void RecomputeLive() =>
            Live = PipelineEngine.IsInstalled(ModVehicleKind.Plane) && !PipelineEngine.KindOff[(int)ModVehicleKind.Plane]
                && (PipelineEngine.Count(ModVehicleKind.Plane) > 0 || PushRouter.ActivePlanes.Count > 0);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlaneEntry Create(object movement)
        {
            if (Refused.Contains(movement)) return null;
            var m = ModInterop.As<PlayerPlaneMovement>(movement);
            var plane = m != null ? m.GetComponent<PlayerPlane>() : null;
            var input = plane != null ? plane.GetPlayerPlaneInput() : null;
            var body = m != null ? m.GetRigidbody() : null;
            var vehicle = body != null ? VehicleIndex.Of(body) : null;
            if (plane == null || input == null || vehicle == null)
            {
                Refused.Add(movement);
                PipelineEngine.LogOnce("pipeline-create-plane", "a plane without its parts isn't handled: " + (m != null ? m.name : "?"));
                return null;
            }
            var e = new PlaneEntry { Movement = m, Plane = plane, InputComp = input, Body = body, Vehicle = vehicle };
            e.Keeper = new ValueKeeper(new Slots { Movement = m });
            ByKey[movement] = e;
            ByBody[body.GetInstanceID()] = e;
            return e;
        }

        internal static bool Dead(PlaneEntry e) => !e.Body || !e.Plane || !e.Movement;

        /// <summary>Whether the plane's game code writes its velocity now. Read live, never cached.</summary>
        internal static bool Stepping(PlaneEntry e) =>
            !Dead(e) && e.InputComp && !e.Body.isKinematic && e.Movement.GetNetworkObject()?.IsServer() == true
            && e.Plane.IsVehicleEnabled() && e.Plane.GetDriverPlayerController() != null && !e.Movement.IsLockedMovement();

        // ---- the pass ----

        internal static void Prefix(object __instance)
        {
            PlaneEntry e = null;
            try
            {
                long idle = PipelineEngine.TestTiming ? Stopwatch.GetTimestamp() : 0;
                if (!Live)
                {
                    if (idle != 0)
                    {
                        IdleTicks += Stopwatch.GetTimestamp() - idle;
                        IdleCount++;
                    }
                    return;
                }
                long start = PipelineEngine.Timing ? Stopwatch.GetTimestamp() : 0;
                if (!ByKey.TryGetValue(__instance, out e)) e = Create(__instance);
                if (e == null) return;
                e.PrefixTicks = 0;
                Before(__instance, e);
                if (start != 0) e.PrefixTicks = Stopwatch.GetTimestamp() - start;
            }
            catch (Exception ex) { PipelineEngine.KindFailed(ModVehicleKind.Plane, e, ex); }
        }

        private static void Before(object instance, PlaneEntry e)
        {
            if (e.PendingPutBack) Pending(e);
            if (Dead(e)) return;
            int step = PhysicsTick.Step;
            bool gap = e.LastPassStep != step - 1;
            e.LastPassStep = step;
            e.InPass = true;
            e.PendingPutBack = true;
            if (ThrowInPrefixOnce)
            {
                ThrowInPrefixOnce = false;
                throw new InvalidOperationException("test: thrown in the plane prefix");
            }

            var movement = e.Movement;
            e.Host = movement.GetNetworkObject()?.IsServer() == true;
            var driver = e.Plane.GetDriverPlayerController();
            int driverId = driver ? driver.GetInstanceID() : 0;
            var body = e.Body;
            e.Locked = movement.IsLockedMovement();
            e.Driven = e.Host && driver && !body.isKinematic && e.InputComp;
            var position = body.position;
            e.Measured = body.velocity;

            PushMeter.SampleInPass(instance);

            float dt = Time.fixedDeltaTime;
            // A new driver, a gap in the passes or a teleport: a new life for the failures and residuals.
            if (gap || driverId != e.DriverId || (position - e.LastPosition).magnitude > 5f + 2f * e.Measured.magnitude * dt)
            {
                e.Failed?.Clear();
                e.Residual = default;
                e.ForwardResidual = 0f;
                e.OwnerSpeed = speed[movement];
                e.DriverId = driverId;
            }
            e.LastPosition = position;

            e.Ctx = default;
            e.Ctx.vehicle = e.Vehicle;
            e.Ctx.plane = e;
            e.Ctx.dt = dt;
            e.Ctx.velocity = e.Measured;
            e.Ctx.angularVelocity = body.angularVelocity;
            var input = e.InputComp.GetLatestInput();
            e.Ctx.Input = new ModVehicleInput { Throttle = input.acceleration, Pitch = input.xRotationAngle, Yaw = input.yRotationAngle };
            e.Ctx.speed = e.SpeedIn = speed[movement];
            for (int i = 0; i < ValueKeeper.Count; i++) { e.Acc[i].Clear(); e.ModifiedBy[i] = 0; }
            e.ValuesRan = false;
            e.InputChanged = false;
            e.Keeper.StartPass();

            PipelineEngine.Run(PipelineEngine.PlaneRead, e, ModVehicleContext.ReadStage, true);

            if (!e.Driven || e.Locked)
            {
                // Nothing is written; a mod that flew it is handed back without a write.
                // The game doesn't write the velocity here, physics keeps what is in it: nothing is left to ease.
                e.Residual = default;
                e.ForwardResidual = 0f;
                e.Owner = null;
                e.Why = e.Locked ? StepWhy.Locked : StepWhy.NoRole;
                return;
            }

            Decide(e);

            if (latestInput != null && PipelineEngine.PlaneHostControls.Length > 0)
            {
                var was = e.Ctx.Input;
                PipelineEngine.Run(PipelineEngine.PlaneHostControls, e, ModVehicleContext.HostStage, false);
                var now = e.Ctx.Input;
                if (now.Throttle != was.Throttle || now.Pitch != was.Pitch || now.Yaw != was.Yaw)
                {
                    var changed = input;
                    changed.acceleration = now.Throttle;
                    changed.xRotationAngle = now.Pitch;
                    changed.yRotationAngle = now.Yaw;
                    latestInput[e.InputComp] = changed;
                    Writes++;
                    e.InputWritten = true;
                    e.InputChanged = true;
                    e.InputOriginal = input;
                    e.InputModified = changed;
                }
            }

            PipelineEngine.Run(PipelineEngine.PlaneValues, e, ModVehicleContext.ValuesStage, false);
            e.ValuesRan = true;
            // wants and the handlers may have written the speed: the residual mirror starts from what the game's code will read.
            e.SpeedIn = speed[movement];
            e.Ctx.stage = ModVehicleContext.ValuesStage;

            if (e.Owner != null)
            {
                // The game's own model off for this step. currentSpeed isn't written here.
                Write(e, ModVehicleValue.Acceleration, 0f);
                Write(e, ModVehicleValue.TurnRate, 0f);
                Write(e, ModVehicleValue.LiftSpeed, -1e6f);
                Write(e, ModVehicleValue.TopSpeed, 1e6f);
                Write(e, ModVehicleValue.ReverseTopSpeed, -1e6f);
            }
            else
            {
                for (int i = 0; i < ValueKeeper.Count; i++)
                    if (e.Acc[i].Touched > 0) Write(e, (ModVehicleValue)i, e.Acc[i].Result(e.Keeper.Load(i)));
            }
            for (int i = 0; i < ValueKeeper.Count; i++)
                if (e.Acc[i].Touched > 0 && e.Acc[i].HasLo && e.Acc[i].HasHi && e.Acc[i].Lo > e.Acc[i].Hi) LimitMark(e, i);

            if (e.ForwardResidual != 0f)
            {
                e.SeenTop = top[movement];
                e.SeenReverse = reverse[movement];
                e.SeenAccel = acceleration[movement];
                e.SeenDeep = movement.GetDeepInWater() >= 0.5f;
            }
        }

        // The owner decision, before HostControls, so every later handler knows who flies.
        private static void Decide(PlaneEntry e)
        {
            var role = PipelineEngine.PlaneRole;
            if (role != null && role.Disposed) role = null;
            bool unknown = PipelineEngine.PlaneUnknown;
            bool held = e.Vehicle.Held();
            bool failed = role != null && e.Failed != null && e.Failed.Contains(role);
            bool wants = false;
            if (role != null && !unknown && !held && !failed)
            {
                if (PipelineEngine.LogOrder) PipelineEngine.Note(9, 0);
                try { wants = role.Wants(e.Vehicle); }
                catch (Exception ex)
                {
                    PipelineEngine.Fail(role, e, ex);
                    failed = true;
                }
            }
            e.Owner = (PipelineReg)OwnerPick.Step(role, unknown, held, false, failed, wants, out e.Why);
            e.Ctx.owner = e.Owner?.Mod;

            var last = e.OwnerLastStep;
            // The owner declining a step leaves the speed; anything else is a cut-off: the speed from the measured motion.
            // Another mod taking the role and declining isn't the owner declining.
            bool declined = role != null && last != null && role.Mod == last.Mod && e.Why == StepWhy.NotWanted;
            if (last != null && e.Owner?.Mod != last.Mod && !declined)
            {
                SetSpeedFromMotion(e);
                e.SpeedIn = speed[e.Movement];
                e.Ctx.speed = e.SpeedIn;
            }
            if (e.Owner != null && (last == null || last.Mod != e.Owner.Mod)) e.OwnerSpeed = speed[e.Movement];

            int kind = e.Owner != null ? 1 : unknown ? 2 : 0;
            if (kind != e.LastKind)
            {
                e.Residual = default;
                e.ForwardResidual = 0f;
                e.LastKind = kind;
            }
        }

        private static void SetSpeedFromMotion(PlaneEntry e)
        {
            speed[e.Movement] = e.Movement.transform.InverseTransformDirection(e.Measured).z;
            Writes++;
        }

        internal static void Postfix(object __instance)
        {
            PlaneEntry e = null;
            try
            {
                long idle = PipelineEngine.TestTiming ? Stopwatch.GetTimestamp() : 0;
                if (!ByKey.TryGetValue(__instance, out e) || !e.InPass)
                {
                    // The prefix counted the idle pass; this adds the postfix's share of it.
                    if (idle != 0 && !Live) IdleTicks += Stopwatch.GetTimestamp() - idle;
                    return;
                }
                long start = e.PrefixTicks != 0 ? Stopwatch.GetTimestamp() : 0;
                e.InPass = false;
                After(e);
                if (start != 0)
                {
                    PassTicks += e.PrefixTicks + Stopwatch.GetTimestamp() - start;
                    PassCount++;
                }
            }
            catch (Exception ex) { PipelineEngine.KindFailed(ModVehicleKind.Plane, e, ex); }
        }

        /// <summary>Steam only: the game's code threw and skipped the postfix.</summary>
        internal static void Finalizer(object __instance)
        {
            try
            {
                if (ByKey.TryGetValue(__instance, out var e) && e.PendingPutBack) PutBack(e);
            }
            catch (Exception ex) { PipelineEngine.LogOnce("pipeline-finalizer", "a plane's put-back failed: " + ex); }
        }

        private static void After(PlaneEntry e)
        {
            var movement = e.Movement;
            var body = e.Body;
            float dt = Time.fixedDeltaTime;
            e.SpeedOut = speed[movement];
            var after = body.velocity;
            PutBack(e);

            var owner = e.Owner;
            if (owner != null)
            {
                if (owner.Disposed) CutOff(e, StepWhy.NoRole);
                else
                {
                    e.Ctx.speed = e.SpeedOut;
                    e.Ctx.pushes = e.LastingQueued;
                    e.Ctx.pushesUsed = default;
                    e.Ctx.velocitySet = e.Ctx.torqueSet = false;
                    e.Ctx.torque = default;
                    e.Ctx.stage = ModVehicleContext.OwnerStage;
                    e.Ctx.rank = 0;
                    e.Ctx.hookId = owner.Id;
                    if (PipelineEngine.LogOrder) PipelineEngine.Note(ModVehicleContext.OwnerStage, 0);
                    bool timing = PipelineEngine.Timing;
                    long start = timing ? Stopwatch.GetTimestamp() : 0;
                    bool returned = false;
                    try
                    {
                        var work = e.Ctx;
                        owner.Handler(ref work);
                        e.Ctx = work;
                        returned = true;
                    }
                    catch (Exception ex) { PipelineEngine.Fail(owner, e, ex); }
                    if (timing) { owner.Ticks += Stopwatch.GetTimestamp() - start; owner.Calls++; }

                    if (!returned) CutOff(e, StepWhy.Failed);
                    else
                    {
                        if (!e.Ctx.velocitySet && !owner.NoVelocityLogged)
                        {
                            owner.NoVelocityLogged = true;
                            PipelineEngine.LogOnce("pipeline-novelocity:" + owner.Id, $"{Callbacks.Name(owner.Mod)} '{owner.Hook.Name}' didn't set a velocity; the measured one stays");
                        }
                        var velocity = e.Ctx.velocitySet ? e.Ctx.newVelocity : e.Measured;
                        body.velocity = velocity;
                        Writes++;
                        e.WrittenVelocity = velocity;
                        if (e.Ctx.torqueSet) { body.AddTorque(e.Ctx.torque); Writes++; }
                        speed[movement] = e.Ctx.speed;
                        Writes++;
                        e.OwnerSpeed = e.Ctx.speed;
                        e.Sums.AddHanded(e.Ctx.pushes, e.Ctx.pushesUsed);
                    }
                }
            }

            Pushes(e, after, dt);

            if (e.OneStepQueued == Vector3.zero && e.LastingQueued == Vector3.zero && e.Residual == Vector3.zero && e.ForwardResidual == 0f)
                PushRouter.Deactivate(e);
            e.VelocityAfterPass = body.velocity;

            var last = e.OwnerLastStep?.Mod;
            var current = e.Owner?.Mod;
            e.OwnerLastStep = e.Owner;
            if (last != current) ModVehiclePipeline.RaiseOwnerChanged(e.Vehicle, current);
        }

        // A hand-back inside the pass: the game's switched-off write would otherwise stand.
        private static void CutOff(PlaneEntry e, StepWhy why)
        {
            SetSpeedFromMotion(e);
            e.Body.velocity = e.Measured;
            Writes++;
            e.Owner = null;
            e.Why = why;
            e.LastKind = 0;   // this pass's push follows the game's rule: the next Decide mustn't clear its residual
        }

        // Zero amounts are never written: parked planes and planes nobody pushes stay untouched.
        private static void Pushes(PlaneEntry e, Vector3 after, float dt)
        {
            var body = e.Body;
            var movement = e.Movement;
            if (!e.Driven || e.Locked)
            {
                // The game's code didn't write the velocity: physics keeps them, nothing eases them.
                var sum = e.OneStepQueued + e.LastingQueued;
                if (sum != Vector3.zero) { body.velocity += sum; Writes++; }
            }
            else
            {
                if (e.OneStepQueued != Vector3.zero) { body.velocity += e.OneStepQueued; Writes++; }
                e.LastOneStep = e.OneStepQueued;
                var lasting = e.LastingQueued;
                if (e.Owner != null) { }   // handed to the owner's step
                else if (PipelineEngine.PlaneUnknown)
                {
                    if (lasting != Vector3.zero || e.Residual != Vector3.zero)
                    {
                        PushMath.Written(V(e.Measured), V(after), out bool xz, out bool y);
                        var residual = V(e.Residual);
                        var add = U(PushMath.Refeed(ref residual, V(lasting), xz, y, dt));
                        e.Residual = U(residual);
                        if (add != Vector3.zero) { body.velocity += add; Writes++; }
                    }
                }
                else
                {
                    if (e.ForwardResidual != 0f)
                    {
                        e.ForwardResidual = PushMath.ForwardStep(e.ForwardResidual, e.SpeedIn, e.SpeedOut, e.Ctx.Input.Throttle, e.SeenAccel,
                                                                 e.SeenTop, e.SeenReverse, e.SeenDeep, dt, out float next, out bool write);
                        if (write) { speed[movement] = next; Writes++; }
                    }
                    if (lasting != Vector3.zero)
                    {
                        float forward = PushMath.Forward(V(lasting), V(movement.transform.forward));
                        body.velocity += lasting;
                        Writes++;
                        if (forward != 0f)
                        {
                            speed[movement] += forward;
                            Writes++;
                            e.ForwardResidual += forward;
                        }
                    }
                }
            }
            e.OneStepQueued = e.LastingQueued = default;
            e.QueuedStep = 0;
        }

        private static V3 V(Vector3 v) => new V3(v.x, v.y, v.z);
        private static Vector3 U(V3 v) => new Vector3(v.X, v.Y, v.Z);

        // ---- the keeper ----

        private static void Write(PlaneEntry e, ModVehicleValue value, float v)
        {
            e.Keeper.Write((int)value, v);
            Writes++;
        }

        internal static void PutBack(PlaneEntry e)
        {
            int restored = e.Keeper.PutBack(out int adopted);
            Writes += restored;
            if (adopted != 0)
                for (int i = 0; i < ValueKeeper.Count; i++)
                    if ((adopted & (1 << i)) != 0)
                        PipelineEngine.LogOnce("pipeline-adopt:" + i, $"planes: {ValueNames[i]} changed inside the pass by another writer; keeping its value");
            if (e.InputWritten)
            {
                var now = e.InputComp.GetLatestInput();
                var mine = e.InputModified;
                if (now.acceleration == mine.acceleration && now.xRotationAngle == mine.xRotationAngle && now.yRotationAngle == mine.yRotationAngle)
                {
                    latestInput[e.InputComp] = e.InputOriginal;
                    Writes++;
                    e.InputRestores++;
                }
                else e.InputKept++;
                e.InputWritten = false;
            }
            e.PendingPutBack = false;
        }

        // The last pass's postfix never ran (the game's code threw).
        private static void Pending(PlaneEntry e)
        {
            if (Dead(e)) { e.PendingPutBack = false; return; }
            PipelineEngine.LogOnce("pipeline-pending:" + e.Body.GetInstanceID(), $"planes: a pass of {e.Vehicle} didn't finish; its values are put back now");
            PutBack(e);
        }

        internal static void PendingPutBacks()
        {
            foreach (var e in ByKey.Values)
            {
                if (!e.PendingPutBack) continue;
                try { Pending(e); }
                catch (Exception ex) { e.PendingPutBack = false; PipelineEngine.LogOnce("pipeline-entry", "a plane's put-back failed: " + ex); }
            }
        }

        /// <summary>The toolkit's own code threw: puts this plane back and closes the pass, so its postfix does nothing.</summary>
        internal static void Abandon(PlaneEntry e)
        {
            if (e.InPass || e.PendingPutBack)
            {
                try { PutBack(e); } catch (Exception ex) { PipelineEngine.LogOnce("pipeline-abandon", "a plane's put-back failed: " + ex); }
                if (e.Owner != null)
                {
                    try { e.Body.velocity = e.Measured; Writes++; } catch { }
                    try { SetSpeedFromMotion(e); } catch { }
                }
            }
            e.InPass = false;
            e.PendingPutBack = false;
        }

        // ---- values ----

        internal static void Modify(PlaneEntry e, int value, ModModifier modifier, int rank, int hook)
        {
            if (value < 0 || value >= ValueKeeper.Count) return;
            if (float.IsNaN(modifier.Value) || float.IsInfinity(modifier.Value))
            {
                PipelineEngine.LogOnce("pipeline-nan:" + hook, "a modifier that isn't a number is ignored");
                return;
            }
            e.Keeper.Load(value);
            bool clashed = e.Acc[value].SetClash;
            int other = e.Acc[value].SetFrom, otherRank = e.Acc[value].SetRank;
            e.Acc[value].Apply(modifier.Kind, modifier.Value, rank, hook);
            if (rank < 32) e.ModifiedBy[value] |= 1u << rank;
            if (!clashed && e.Acc[value].SetClash)
                PipelineEngine.Mark(value, rank >= otherRank ? other : hook, rank >= otherRank ? hook : other, true);
        }

        private static void LimitMark(PlaneEntry e, int value)
        {
            var regs = PipelineEngine.PlaneValues;
            int lo = e.Acc[value].LoRank, hi = e.Acc[value].HiRank;
            if (lo == hi || lo >= regs.Length || hi >= regs.Length) return;
            PipelineEngine.Mark(value, regs[Math.Min(lo, hi)].Id, regs[Math.Max(lo, hi)].Id, false);
        }

        internal static float ValueOf(PlaneEntry e, int value)
        {
            if (value < 0 || value >= ValueKeeper.Count) return float.NaN;
            if (e.Acc[value].Touched > 0) return e.Acc[value].Result(e.Keeper.Base[value]);
            // An untouched value is the game's own, never the owner's switch-off.
            if ((e.Keeper.WrittenMask & (1 << value)) != 0) return e.Keeper.Base[value];
            return Field(value)[e.Movement];
        }

        internal static float GameValue(ModVehicle v, int value)
        {
            if (v.Kind != ModVehicleKind.Plane || value < 0 || value >= ValueKeeper.Count) return float.NaN;
            var movement = EntryOf(v, out var e) ? e.Movement : ModInterop.As<PlayerPlaneMovement>(v.Movement);
            if (e != null && (e.Keeper.WrittenMask & (1 << value)) != 0) return e.Keeper.Base[value];
            if (!movement) return float.NaN;
            Fields();
            return Field(value)[movement];
        }

        internal static float ForwardSpeed(ModVehicle v)
        {
            if (v.Kind != ModVehicleKind.Plane || !v.Movement) return 0f;
            Fields();
            return speed[ModInterop.As<PlayerPlaneMovement>(v.Movement)];
        }

        internal static bool EntryOf(ModVehicle v, out PlaneEntry e)
        {
            e = null;
            return v != null && v.Body != null && ByBody.TryGetValue(v.Body.GetInstanceID(), out e);
        }

        internal static PluginBase OwnerOf(ModVehicle vehicle) => PipelineEngine.Safe("OwnerOf", vehicle, v =>
            EntryOf(v, out var e) && e.LastPassStep >= PhysicsTick.Step - 1 ? e.Owner?.Mod : null, (PluginBase)null);

        // ---- pushes ----

        internal static void Push(PluginBase mod, ModVehicle vehicle, Vector3 dv, bool lasting)
        {
            if (PipelineEngine.KindOff[(int)ModVehicleKind.Plane]) { PushRouter.Apply(vehicle.Body, dv); return; }
            if (!ByBody.TryGetValue(vehicle.Body.GetInstanceID(), out var e)) e = Create(vehicle.Movement);
            if (e == null) { PushRouter.Apply(vehicle.Body, dv); return; }
            e.PushStep = PhysicsTick.Step;
            e.Sums.Add(mod, dv, lasting);
            if (!Stepping(e)) { PushRouter.Apply(e.Body, dv); return; }
            if (lasting) e.LastingQueued += dv;
            else e.OneStepQueued += dv;
            if (e.QueuedStep == 0) e.QueuedStep = PhysicsTick.Step;
            PushRouter.Activate(e);
        }

        // ---- the test kit's writes ----

        internal static bool SetSpeed(PlayerPlaneMovement movement, float value)
        {
            Fields();
            speed[movement] = value;
            return true;
        }

        internal static bool SetInput(PlayerPlaneInput component, float throttle, float pitch, float yaw)
        {
            if (latestInput == null || !component) return false;
            var input = component.GetLatestInput();
            input.acceleration = throttle;
            input.xRotationAngle = pitch;
            input.yRotationAngle = yaw;
            latestInput[component] = input;
            return true;
        }

        // ---- cleanup ----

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
                if (e.OwnerLastStep != null) ModVehiclePipeline.RaiseOwnerChanged(e.Vehicle, null);
            }
        }

        internal static void Clear()
        {
            ByKey.Clear();
            ByBody.Clear();
            Refused.Clear();
            foreach (var e in PushRouter.ActivePlanes) e.InActive = false;
            PushRouter.ActivePlanes.Clear();
            RecomputeLive();
        }
    }
}
