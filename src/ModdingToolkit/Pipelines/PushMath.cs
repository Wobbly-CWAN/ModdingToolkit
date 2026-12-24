// Pushes: units, the ease, the game's speed rule and the re-feed. No Unity types: the offline tests compile this file.
using System;

namespace ModdingToolkit
{
    internal static class PushMath
    {
        /// <summary>Seconds. After 1 s about 6 % is left: "eases back over about a second".</summary>
        internal const float EaseTime = 0.35f;
        /// <summary>m/s; a residual below this is dropped.</summary>
        internal const float Cutoff = 0.05f;

        /// <summary><paramref name="forceMode"/> is Unity's ForceMode as int: Force 0, Impulse 1, VelocityChange 2, Acceleration 5.</summary>
        internal static V3 ToVelocityChange(V3 value, int forceMode, float mass, float dt)
        {
            if (!(mass > 0f)) mass = 1f;
            switch (forceMode)
            {
                case 0: return value * (dt / mass);
                case 5: return value * dt;
                case 1: return value * (1f / mass);
                default: return value;
            }
        }

        internal static float Keep(float dt) => (float)Math.Exp(-dt / EaseTime);

        internal static V3 Ease(V3 residual, float dt)
        {
            var r = residual * Keep(dt);
            return r.Length < Cutoff ? default : r;
        }

        /// <summary>The part of the push along <paramref name="forward"/> (normalised by the caller).</summary>
        internal static float Forward(V3 push, V3 forward) => V3.Dot(push, forward);

        // PlayerPlaneMovement.SimulateVehicleInput's speed rule, with Unity's Approximately, MoveTowards and Lerp.
        internal static float GameSpeed(float speed, float throttle, float acceleration, float top, float reverse, bool deep, float dt)
        {
            float input = throttle;
            if (Approximately(throttle, 0f) && !Approximately(speed, 0f)) input = -(speed >= 0f ? 1f : -1f) * 0.2f;
            if (deep) return speed + (0f - speed) * Math.Max(0f, Math.Min(1f, dt));
            if (speed < reverse) return MoveTowards(speed, reverse, dt * 10f);
            if (speed > top) return MoveTowards(speed, top, dt * 10f);
            return speed + input * acceleration * dt;
        }

        private static bool Approximately(float a, float b) =>
            Math.Abs(b - a) < Math.Max(1e-6f * Math.Max(Math.Abs(a), Math.Abs(b)), float.Epsilon * 8f);

        private static float MoveTowards(float current, float target, float maxDelta) =>
            Math.Abs(target - current) <= maxDelta ? target : current + Math.Sign(target - current) * maxDelta;

        /// <summary>
        /// Which axes the flier wrote. y: it changed. x and z: any of the three changed, because the game and Vehicle Handling
        /// always write x and z, and a plane flying exactly along a world axis has x written as the 0 it already was.
        /// </summary>
        internal static void Written(V3 before, V3 after, out bool writtenXZ, out bool writtenY)
        {
            writtenY = after.Y != before.Y;
            writtenXZ = writtenY || after.X != before.X || after.Z != before.Z;
        }

        /// <summary>An outside flier, one pass: what to add to the velocity.</summary>
        internal static V3 Refeed(ref V3 residual, V3 lasting, bool writtenXZ, bool writtenY, float dt)
        {
            residual = Ease(residual, dt);
            var add = lasting;
            if (writtenXZ)
            {
                residual.X += lasting.X;
                residual.Z += lasting.Z;
                add.X = residual.X;
                add.Z = residual.Z;
            }
            else { residual.X = 0f; residual.Z = 0f; }
            if (writtenY)
            {
                residual.Y += lasting.Y;
                add.Y = residual.Y;
            }
            else residual.Y = 0f;
            return add;
        }

        /// <summary>
        /// The game flies: one pass of the forward residual <paramref name="fr"/> already in the plane's speed. Returns the
        /// residual left; <paramref name="write"/> says the speed should become <paramref name="newSpeed"/>.
        /// </summary>
        internal static float ForwardStep(float fr, float speedIn, float speedOut, float throttle, float acceleration,
                                          float top, float reverse, bool deep, float dt, out float newSpeed, out bool write)
        {
            newSpeed = speedOut;
            write = false;
            if (fr == 0f) return 0f;
            float u = GameSpeed(speedIn - fr, throttle, acceleration, top, reverse, deep, dt);
            float d = speedOut - u;
            // The game took more than the residual (its own rules): keep its speed.
            if (d == 0f || (d > 0f) != (fr > 0f)) return 0f;
            float keep = Keep(dt);
            float limit = Math.Abs(fr) * keep;
            float r = Math.Max(-limit, Math.Min(limit, d * keep));
            if (Math.Abs(r) < Cutoff) r = 0f;
            newSpeed = u + r;
            write = true;
            return r;
        }
    }
}
