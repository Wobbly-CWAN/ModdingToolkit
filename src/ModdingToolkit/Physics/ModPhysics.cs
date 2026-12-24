using System;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Counted "I'm holding this" claims on bodies, so other mods (a vehicle camera, a balance help) can leave a held body
    /// alone. Claims are known on this PC only: a claim made on the host isn't seen on a guest. Main thread only.
    /// </summary>
    public static class ModPhysics
    {
        /// <summary>
        /// Opens a claim on <paramref name="body"/>. It ends on Dispose, the body destroyed, the world unloading, or (player
        /// claims) the player leaving or the character being replaced. A body that is only switched off (unloaded with its
        /// chunk) keeps its claim. To tie claims to a scope, register one undo that lets go of everything your mod holds (see
        /// <see cref="Released"/> for the order).
        /// Each call is its own claim: dispose each one. A mod whose own code throws keeps its claims until its catch disposes
        /// them or ends their scope. Never throws for a null or destroyed body, or off the main thread: it returns a claim that
        /// is already closed (<see cref="ModClaim.Open"/> false) and logs once.
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static ModClaim Claim(PluginBase mod, Rigidbody body, string reason)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            return PhysicsFeature.Claim(mod, body, reason);
        }

        /// <summary>
        /// Claims the player's current hip body. The same claim as one on that body; the events' <see cref="ModClaimEvent.Player"/>
        /// is set. No character: a closed claim.
        /// </summary>
        /// <exception cref="ArgumentNullException"><paramref name="mod"/> is null.</exception>
        public static ModClaim Claim(PluginBase mod, ModPlayer player, string reason)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            return PhysicsFeature.Claim(mod, player, reason);
        }

        /// <summary>Whether any mod holds the body. False off the main thread (logged once).</summary>
        public static bool IsClaimed(Rigidbody body) => PhysicsFeature.IsClaimed(body, out _, out _);

        /// <summary>As <see cref="IsClaimed(Rigidbody)"/>; <paramref name="byMod"/> and <paramref name="reason"/> are the oldest open claim's, null when not claimed.</summary>
        public static bool IsClaimed(Rigidbody body, out PluginBase byMod, out string reason) => PhysicsFeature.IsClaimed(body, out byMod, out reason);

        /// <summary>Whether the player's current hip body is claimed.</summary>
        public static bool IsClaimed(ModPlayer player) => PhysicsFeature.IsClaimed(player);

        /// <summary>The first claim on a body opened. A plain event; each handler is guarded on its own. Subscribe once, at load.</summary>
        public static event Action<ModClaimEvent> Claimed
        {
            add => PhysicsFeature.Claimed += value;
            remove => PhysicsFeature.Claimed -= value;
        }

        /// <summary>
        /// The last claim on a body closed (Dispose, scope end, body destroyed, world unload, player left or respawned). Raised
        /// inside Dispose, so it runs before Dispose returns. At world unload, claims tied to a scope close through that scope
        /// (after the mod's later-registered undos); the toolkit ends the rest after every scope, oldest first.
        /// <para>Letting go of a vehicle, in one FixedUpdate: switch the game's state back first
        /// (<c>vehicle.SetVehicleEnabled(true)</c>), then <c>claim.Dispose()</c>, so a reader starts from the state the game has
        /// just set. Through a scope, register one undo that lets go of everything your mod holds, in that order for each body:</para>
        /// <code>
        /// storm.OnEnd(() =>   // once, when the storm starts
        /// {
        ///     foreach (var h in holding)   // your own list of what you hold now
        ///     {
        ///         if (h.Vehicle != null) h.Vehicle.SetVehicleEnabled(true);   // first, for a vehicle you switched off
        ///         h.Claim.Dispose();
        ///     }
        ///     holding.Clear();
        /// });
        /// </code>
        /// <para>An undo per claim doesn't suit many short claims: the list keeps growing, and a give-back you registered
        /// earlier would run after the disposes, because scope undos run newest first.</para>
        /// </summary>
        public static event Action<ModClaimEvent> Released
        {
            add => PhysicsFeature.Released += value;
            remove => PhysicsFeature.Released -= value;
        }

        /// <summary>True once the toolkit's physics feature started.</summary>
        public static bool Available => PhysicsFeature.Started;

        /// <summary>
        /// What changed the body's motion in its last complete window that nobody explained (gravity and damping taken out).
        /// Called inside a vehicle's pass (a <see cref="ModVehicleStage.Read"/> handler), it is this step's window. Asking keeps
        /// the body tracked for 1 s; the first call returns <see cref="ModMotion.Dt"/> 0. Pushes routed through
        /// <c>ModVehiclePipeline.Push</c> show in <see cref="ModMotion.Outside"/> too. Nothing for a null or destroyed body, or
        /// off the main thread.
        /// </summary>
        public static ModMotion Since(Rigidbody body) => PhysicsFeature.Since(body);
    }

    /// <summary>One body's window, from <see cref="ModPhysics.Since"/>.</summary>
    public struct ModMotion
    {
        /// <summary>The velocity change nobody explained, in m/s.</summary>
        public Vector3 Outside;
        /// <summary>The body moved further than its velocity explains.</summary>
        public bool Teleported;
        /// <summary>The window's length in seconds; 0 when there is none yet.</summary>
        public float Dt;
        /// <summary>The window's <c>Time.fixedTime</c>.</summary>
        public float At;
    }

    /// <summary>One claim. Dispose is safe to call more than once: the mod and its scope may both call it.</summary>
    public sealed class ModClaim : IDisposable
    {
        internal readonly ClaimBook<Rigidbody>.Claim Inner;   // null for a claim that never opened
        private readonly string mod, reason, body;

        internal ModClaim(ClaimBook<Rigidbody>.Claim inner, string mod, string reason, string body)
        { Inner = inner; this.mod = mod; this.reason = reason; this.body = body; }

        /// <summary>False once disposed or ended by the toolkit.</summary>
        public bool Open => Inner != null && Inner.Open;

        /// <summary>Lets go. From another thread the close is queued and happens at the next physics step.</summary>
        public void Dispose() => PhysicsFeature.Dispose(this);

        /// <inheritdoc/>
        public override string ToString() => $"{mod} '{reason}' on {body} ({(Open ? "open" : "closed")})";
    }

    /// <summary>What <see cref="ModPhysics.Claimed"/> and <see cref="ModPhysics.Released"/> tell.</summary>
    public struct ModClaimEvent
    {
        /// <summary>Null if the body was destroyed; the pose fields are then the last state seen.</summary>
        public Rigidbody Body;
        /// <summary>Set once any claim on the body came through <c>Claim(mod, player)</c>; else null.</summary>
        public ModPlayer Player;
        /// <summary>Claimed: the mod whose claim opened; Released: whose closed last.</summary>
        public PluginBase Mod;
        /// <summary>That claim's reason.</summary>
        public string Reason;
        /// <summary>The body's position.</summary>
        public Vector3 Position;
        /// <summary>The body's rotation.</summary>
        public Quaternion Rotation;
        /// <summary>The body's velocity.</summary>
        public Vector3 Velocity;
        /// <summary>The body's angular velocity.</summary>
        public Vector3 AngularVelocity;
    }
}
