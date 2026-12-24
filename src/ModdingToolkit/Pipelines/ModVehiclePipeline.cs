using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The toolkit's names for the game's vehicle kinds. 0.6.0 names planes (sea planes included), helicopters and boats;
    /// every other vehicle is <see cref="Other"/> until a later pipeline names it.
    /// </summary>
    public enum ModVehicleKind
    {
        /// <summary>Any vehicle without a name yet.</summary>
        Other = 0,
        /// <summary>Planes, sea planes included.</summary>
        Plane = 4,
        /// <summary>Helicopters.</summary>
        Helicopter = 5,
        /// <summary>Boats.</summary>
        Boat = 6
    }

    /// <summary>
    /// Stages a mod can join with <see cref="ModVehiclePipeline.On"/>. Main movement is <c>OwnMovement</c>; pushes are
    /// <c>Push</c>. The numbers name the stages; they are not the run order.
    /// </summary>
    public enum ModVehicleStage
    {
        /// <summary>Reads only, for every enabled vehicle, host or guest.</summary>
        Read = 1,
        /// <summary>Changes the input the game uses for one step (host).</summary>
        HostControls = 2,
        /// <summary>Modifies the values the game reads for one step (host).</summary>
        ValuesBefore = 3
    }

    /// <summary>Plane values the game reads each step. Helicopters have none in 0.6.0.</summary>
    public enum ModVehicleValue
    {
        /// <summary>The top forward speed.</summary>
        TopSpeed = 0,
        /// <summary>The top speed backwards (negative).</summary>
        ReverseTopSpeed = 1,
        /// <summary>The speed from which the plane lifts.</summary>
        LiftSpeed = 2,
        /// <summary>The lift added from <see cref="LiftSpeed"/> up.</summary>
        LiftForce = 3,
        /// <summary>The acceleration.</summary>
        Acceleration = 4,
        /// <summary>How fast it turns.</summary>
        TurnRate = 5
    }

    /// <summary>
    /// Plane: <see cref="Throttle"/> is the game's acceleration input (-1..1); <see cref="Pitch"/> and <see cref="Yaw"/> are
    /// the target angles in degrees the game steers to (normally the camera's). Helicopters (read only in 0.6.0) also fill
    /// <see cref="Side"/> and <see cref="Height"/>.
    /// </summary>
    public struct ModVehicleInput
    {
        /// <summary>The acceleration input, -1..1.</summary>
        public float Throttle;
        /// <summary>Target pitch in degrees.</summary>
        public float Pitch;
        /// <summary>Target yaw in degrees.</summary>
        public float Yaw;
        /// <summary>Helicopters: the side input.</summary>
        public float Side;
        /// <summary>Helicopters: the height input.</summary>
        public float Height;
    }

    /// <summary>A pipeline stage handler.</summary>
    public delegate void ModVehicleHandler(ref ModVehicleContext s);

    /// <summary>One per vehicle per step, reused; no allocation. Read handlers get a copy.</summary>
    public struct ModVehicleContext
    {
        internal const int ReadStage = 1, HostStage = 2, ValuesStage = 3, OwnerStage = 4;

        internal ModVehicle vehicle;
        internal float dt, speed;
        internal Vector3 velocity, angularVelocity, pushes, pushesUsed, newVelocity, torque;
        internal PluginBase owner;
        internal bool velocitySet, torqueSet;
        internal int stage, rank, hookId;
        internal PlaneEntry plane;

        /// <summary>The vehicle.</summary>
        public ModVehicle Vehicle => vehicle;
        /// <summary>The step's length in seconds.</summary>
        public float Dt => dt;
        /// <summary>Measured at the start of this vehicle's pass (what the engine step left, with last step's one-step pushes in it).</summary>
        public Vector3 Velocity => velocity;
        /// <summary>The angular velocity at the start of the pass.</summary>
        public Vector3 AngularVelocity => angularVelocity;
        /// <summary>
        /// Who flies this step, decided before HostControls: the owner mod when its wants said yes; null when the normal game or
        /// an outside mod flies it, the vehicle is held, or the owner declined this step (on the ground, say). Whether your mod
        /// holds the role is your owner hook's <c>Active &amp;&amp; LostTo == null</c>, not this.
        /// </summary>
        public PluginBase Owner => owner;
        /// <summary>HostControls may change it; the game then uses it for this step only.</summary>
        public ModVehicleInput Input;
        /// <summary>
        /// Plane: the game's forward speed. Owner stage: as the game's code left it; set it to the speed the game's sound,
        /// propellers and network visuals should show (the toolkit leaves it in the game's field).
        /// </summary>
        public float Speed { get => speed; set => speed = value; }
        /// <summary>
        /// Owner stage only (zero in other stages): this step's lasting pushes, as a velocity change in m/s. Take them into your
        /// own state once; the toolkit doesn't add them again. Several pushes in a step are summed, with no cap.
        /// </summary>
        public Vector3 Pushes => pushes;
        /// <summary>Owner stage: what you took in, for the debug page. Left at zero it shows "not reported".</summary>
        public Vector3 PushesUsed { get => pushesUsed; set => pushesUsed = value; }

        /// <summary>Owner stage: the velocity the toolkit writes. Not calling it leaves the measured velocity.</summary>
        public void SetVelocity(Vector3 velocity)
        {
            velocitySet = true;
            newVelocity = velocity;
        }

        /// <summary>Owner stage: a torque added once (ForceMode.Force).</summary>
        public void AddTorque(Vector3 torque)
        {
            torqueSet = true;
            this.torque += torque;
        }

        /// <summary>ValuesBefore stage only (ignored elsewhere, logged once).</summary>
        public void Modify(ModVehicleValue value, ModModifier modifier)
        {
            if (stage != ValuesStage || plane == null)
            {
                PipelineEngine.LogOnce("pipeline-modify", "Modify works in the ValuesBefore stage only; ignored");
                return;
            }
            PlanePipeline.Modify(plane, (int)value, modifier, rank, hookId);
        }

        /// <summary>After ValuesBefore: the value with every modifier; before it: the game's own value. NaN if the kind has none.</summary>
        public float Value(ModVehicleValue value) => plane == null ? float.NaN : PlanePipeline.ValueOf(plane, (int)value);
    }

    /// <summary>Returned by every registration. Dispose is safe to call more than once; tie it to a scope with <c>scope.OnEnd(hook.Dispose)</c>.</summary>
    public sealed class ModPipelineHook : IDisposable
    {
        internal PipelineReg Reg;   // null for a refused registration

        internal ModPipelineHook(PluginBase mod, string name, string error)
        {
            Mod = mod;
            Name = name ?? "";
            Error = error;
            Active = error == null;
        }

        /// <summary>The mod that registered it.</summary>
        public PluginBase Mod { get; }
        /// <summary>The name given at registration.</summary>
        public string Name { get; }
        /// <summary>False: this kind or stage isn't available on this game version or edition, or the registration was refused.</summary>
        public bool Active { get; internal set; }
        /// <summary>Why it isn't active.</summary>
        public string Error { get; internal set; }
        /// <summary>
        /// OwnMovement only: who flies instead ("Vehicle Handling", "the normal game", or an outside mod's name); null while this
        /// hook is the owner, or for other stages.
        /// </summary>
        public string LostTo { get; internal set; }

        /// <inheritdoc/>
        public void Dispose() => PipelineEngine.Dispose(this);

        /// <inheritdoc/>
        public override string ToString() => $"{Callbacks.Name(Mod)} '{Name}'" + (Active ? "" : " (off: " + Error + ")");
    }

    /// <summary>The vehicle pipeline: stages mods join, one owner per role, and pushes. Main thread only.</summary>
    public static class ModVehiclePipeline
    {
        /// <summary>
        /// True for Plane and Helicopter in 0.6.0 unless that kind's hooks failed to install, or failed later (then false for the
        /// rest of the session). Before the first install it is true; installing may still turn it false.
        /// </summary>
        public static bool Available(ModVehicleKind kind) => PipelineEngine.Available(kind);

        /// <summary>Joins a stage of a vehicle kind.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static ModPipelineHook On(PluginBase mod, string name, ModVehicleKind kind, ModVehicleStage stage,
                                         ModVehicleHandler handler, ModOrder order = default)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            return PipelineEngine.Register(mod, name, kind, (int)stage, handler, null, order);
        }

        /// <summary>
        /// One owner flies a vehicle (Plane only in 0.6.0). <paramref name="wants"/> is asked once per step for each driven
        /// vehicle of the kind; false lets the game fly that step. Host only; never while the vehicle is held
        /// (<see cref="ModVehicle.IsHeld"/>).
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static ModPipelineHook OwnMovement(PluginBase mod, string name, ModVehicleKind kind,
                                                  Func<ModVehicle, bool> wants, ModVehicleHandler step)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            return PipelineEngine.Register(mod, name, kind, ModVehicleContext.OwnerStage, step, wants, default);
        }

        /// <summary>The vehicle a body belongs to; null if the body isn't a vehicle.</summary>
        public static ModVehicle Find(Rigidbody body) => VehicleIndex.Find(body);

        /// <summary>
        /// The mod flying it now; null when the game does, an outside mod does (see <see cref="IsOwnerUnknown"/>), or the
        /// vehicle didn't step in the last physics step (controls off, no driver).
        /// </summary>
        public static PluginBase OwnerOf(ModVehicle vehicle) => PlanePipeline.OwnerOf(vehicle);

        /// <summary>As <see cref="OwnerOf(ModVehicle)"/>, from the body.</summary>
        public static PluginBase OwnerOf(Rigidbody body) => PlanePipeline.OwnerOf(Find(body));

        /// <summary>True when a mod outside the pipeline patches this kind's movement (released Vehicle Handling 1.0.x).</summary>
        public static bool IsOwnerUnknown(ModVehicle vehicle, out string patchedBy)
        {
            bool unknown = vehicle != null && vehicle.Kind == ModVehicleKind.Plane && PipelineEngine.PlaneUnknown;
            patchedBy = unknown ? PipelineEngine.PlaneUnknownBy : null;
            return unknown;
        }

        /// <summary>The owner of a vehicle changed (null: the game). Raised at the end of that vehicle's pass. Subscribe once, at load.</summary>
        public static event Action<ModVehicle, PluginBase> OwnerChanged;

        internal static void RaiseOwnerChanged(ModVehicle vehicle, PluginBase owner)
        {
            var handlers = OwnerChanged;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<ModVehicle, PluginBase>)d)(vehicle, owner); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{WorldEvents.Owner(d)}] ModVehiclePipeline.OwnerChanged handler failed: {e}"); }
            }
        }

        /// <summary>
        /// Adds a push to a body, any body. <paramref name="value"/> is in the units of <paramref name="mode"/> (Force: N for
        /// this step; Acceleration: m/s² for this step; Impulse: N·s; VelocityChange: m/s). <paramref name="lasting"/>: on a
        /// flown plane or helicopter the vehicle keeps the extra speed and eases back over about a second (95 % gone after about
        /// 1 s), whoever flies it; under the normal game's plane flight only the part along the nose lasts; a helicopter's
        /// sideways part fades by the game's own, slower rule. Lasting pushes inside one second add up, with no cap (a limit is
        /// the caller's). On a vehicle that isn't stepping (controls off, no driver, movement locked) and on any other body it is
        /// a plain velocity change now, which physics keeps and nothing eases. Host only: on a vehicle this PC doesn't simulate,
        /// or a body when this PC isn't the host, it does nothing (logged once).
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static void Push(PluginBase mod, Rigidbody body, Vector3 value, ForceMode mode, bool lasting = false)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            PushRouter.Push(mod, body, value, mode, lasting);
        }
    }
}
