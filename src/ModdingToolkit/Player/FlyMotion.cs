using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>A sphere cast for <see cref="FlyMotion"/>: how far the sphere can go along <paramref name="direction"/> before it hits.</summary>
    internal delegate bool FlySweep(Vector3 from, Vector3 direction, float distance, out float hit, out Vector3 normal);

    /// <summary>
    /// How the fly camera moves: the stick on the horizontal plane by yaw (looking down doesn't dive), up and down on world Y,
    /// eased, sliding along walls, held within a range of the character. Plain vector maths, no game types: the offline tests
    /// compile it.
    /// </summary>
    internal sealed class FlyMotion
    {
        internal const float Speed = 5f, BoostSpeed = 15f, Ease = 0.1f, MaxStep = 0.05f;
        internal const float PitchLimit = 85f, LookScale = 5f, Radius = 0.25f, Skin = 0.01f;
        private const int Slides = 3;

        internal Vector3 Position, Velocity;
        /// <summary>Degrees, as Unity's Euler angles: a positive pitch looks down.</summary>
        internal float Yaw, Pitch;
        /// <summary>The range is holding it.</summary>
        internal bool AtRange;

        internal void Start(Vector3 position, float pitch, float yaw)
        {
            Position = position;
            Velocity = new Vector3(0f, 0f, 0f);
            Yaw = yaw;
            if (pitch > 180f) pitch -= 360f;
            Pitch = Clamp(pitch, -PitchLimit, PitchLimit);
            AtRange = false;
        }

        internal const float StartBack = 3.5f, StartUp = 1.5f, StartPitch = 15f, StartNear = 2f;

        /// <summary>
        /// A start behind the character and above their head, looking slightly down past it along <paramref name="yaw"/>. With
        /// a wall close behind them, from the side with the least turn that has room; else from where there's most.
        /// </summary>
        internal void StartBehind(Vector3 hips, float yaw, FlySweep sweep)
        {
            var over = Reach(hips, new Vector3(0f, 1f, 0f), StartUp, sweep);
            float best = -1f;
            foreach (float turn in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 135f, -135f, 180f })
            {
                double y = (yaw + turn) * Math.PI / 180.0;
                var at = Reach(over, new Vector3((float)-Math.Sin(y), 0f, (float)-Math.Cos(y)), StartBack, sweep);
                float far = (at - over).magnitude;
                if (far <= best + 0.01f) continue;
                best = far;
                Start(at, StartPitch, yaw + turn);
                if (far >= StartNear) return;
            }
        }

        private static Vector3 Reach(Vector3 from, Vector3 way, float length, FlySweep sweep) =>
            from + way * (sweep != null && sweep(from, way, length + Skin, out float hit, out _) ? Clamp(hit - Skin, 0f, length) : length);

        internal Vector3 Forward
        {
            get
            {
                double p = Pitch * Math.PI / 180.0, y = Yaw * Math.PI / 180.0;
                return new Vector3((float)(Math.Cos(p) * Math.Sin(y)), (float)-Math.Sin(p), (float)(Math.Cos(p) * Math.Cos(y)));
            }
        }

        /// <summary>
        /// One frame. <paramref name="move"/> is (sideways, up, forward), each -1 to 1; the look values are the game's look
        /// axes for this frame.
        /// </summary>
        internal void Step(Vector3 move, bool boost, float lookX, float lookY, float dt, FlySweep sweep, Vector3 centre, float range)
        {
            Turn(lookX, lookY);
            dt = Clamp(dt, 0f, MaxStep);

            double y = Yaw * Math.PI / 180.0;
            float sin = (float)Math.Sin(y), cos = (float)Math.Cos(y);
            float side = move.x, ahead = move.z;
            float length = (float)Math.Sqrt(side * side + ahead * ahead);
            if (length > 1f) { side /= length; ahead /= length; }
            float speed = boost ? BoostSpeed : Speed;
            var target = new Vector3(cos * side + sin * ahead, Clamp(move.y, -1f, 1f), cos * ahead - sin * side) * speed;

            var change = target - Velocity;
            float most = Math.Max(Speed, Math.Max(target.magnitude, Velocity.magnitude)) / Ease * dt;
            Velocity = change.magnitude <= most ? target : Velocity + change.normalized * most;

            Travel(Velocity * dt, sweep);

            var out_ = Position - centre;
            if (out_.magnitude > range) Position = centre + out_.normalized * range;
            AtRange = (Position - centre).magnitude >= range - Skin;
        }

        /// <summary>The nearest and furthest the orbit keeps from what it looks at.</summary>
        internal const float OrbitNearest = 2.5f, OrbitFurthest = 14f;

        /// <summary>
        /// Turns to look at <paramref name="centre"/> from where it is, and returns the distance to keep: between
        /// <see cref="OrbitNearest"/> and <see cref="OrbitFurthest"/> it doesn't move.
        /// </summary>
        internal float OrbitStart(Vector3 centre)
        {
            var to = centre - Position;
            float length = to.magnitude;
            if (length > 0.001f)
            {
                Yaw = (float)(Math.Atan2(to.x, to.z) * 180.0 / Math.PI);
                Pitch = Clamp((float)(Math.Asin(Clamp(-to.y / length, -1f, 1f)) * 180.0 / Math.PI), -PitchLimit, PitchLimit);
            }
            Velocity = new Vector3(0f, 0f, 0f);
            AtRange = false;
            return Clamp(length, OrbitNearest, OrbitFurthest);
        }

        /// <summary>
        /// One frame around <paramref name="centre"/>: the look axes go round it, at <paramref name="distance"/>, or nearer
        /// while something is in between.
        /// </summary>
        internal void OrbitStep(Vector3 centre, float distance, float lookX, float lookY, FlySweep sweep)
        {
            Turn(lookX, lookY);
            var back = Forward * -1f;
            if (sweep != null && sweep(centre, back, distance + Skin, out float hit, out _)) distance = Clamp(hit - Skin, 0f, distance);
            Position = centre + back * distance;
            Velocity = new Vector3(0f, 0f, 0f);
            AtRange = false;
        }

        private void Turn(float lookX, float lookY)
        {
            Yaw = (Yaw + lookX * LookScale) % 360f;
            Pitch = Clamp(Pitch - lookY * LookScale, -PitchLimit, PitchLimit);
        }

        // On a hit, stop just short of it and take what's left along the surface.
        private void Travel(Vector3 way, FlySweep sweep)
        {
            for (int i = 0; i <= Slides; i++)
            {
                float length = way.magnitude;
                if (length < 0.00001f) return;
                var direction = way / length;
                if (sweep == null || !sweep(Position, direction, length + Skin, out float hit, out var normal))
                {
                    Position += way;
                    return;
                }
                float go = Clamp(hit - Skin, 0f, length);
                Position += direction * go;
                var rest = direction * (length - go);
                way = rest - normal * Vector3.Dot(rest, normal);
            }
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    }
}
