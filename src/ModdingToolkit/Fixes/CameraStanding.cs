// The D116 camera fix's rules, without Unity: the offline tests compile this file. VehicleCameraFix feeds it.
using System;

namespace ModdingToolkit
{
    internal struct V3
    {
        internal float X, Y, Z;
        internal V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        internal static V3 Sub(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        internal static V3 Add(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        internal V3 Scale(float s) => new V3(X * s, Y * s, Z * s);
        public static V3 operator +(V3 a, V3 b) => Add(a, b);
        public static V3 operator -(V3 a, V3 b) => Sub(a, b);
        public static V3 operator *(V3 a, float s) => a.Scale(s);
        internal static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        internal float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        internal float SqrLength => X * X + Y * Y + Z * Z;
        internal V3 Normalized { get { float l = Length; return l > 1e-5f ? Scale(1f / l) : default; } }
        public override string ToString() => FormattableString.Invariant($"({X:0.00}, {Y:0.00}, {Z:0.00})");
    }

    /// <summary>Whether a vehicle counts as standing this frame: by its smoothed speed, not by how far it moved in one frame.</summary>
    internal static class CameraStanding
    {
        internal struct State
        {
            internal float Speed;
            internal V3 LastPos, LastDir;
            internal bool HasDir;
            internal float LastTime;
            internal int LastFrame;
            internal bool ForceReset, Started;
        }

        internal struct Verdict
        {
            internal bool Standing, Jumped, Reset;
            internal V3 Dir;
            internal float Length, Speed;
        }

        // ReverseMargin: 0.01 over the game's -0.7, so the game's own dot, after two float roundings, can't land on the other side.
        internal const float StandingSpeed = 6f, Smoothing = 0.1f, MinDir = 0.001f, MinLength = 0.11f, Reverse = -0.7f, ReverseMargin = -0.69f;

        internal static Verdict Step(ref State s, V3 pos, V3 forward, float turnedDeg, float now, int frame, float seedSpeed)
        {
            bool running = s.Started && s.LastFrame == frame - 1 && !s.ForceReset;
            float dt = now - s.LastTime;
            V3 stepV = V3.Sub(pos, s.LastPos);
            float moved = stepV.Length;
            bool jumped = running && (moved > 5f + 2f * s.Speed * Math.Max(dt, 0f) || turnedDeg > 30f + 360f * Math.Max(dt, 0f));
            V3 fwd = forward.Normalized;
            bool noForward = fwd.SqrLength < 0.5f;

            if (!running || jumped)
            {
                // A new or interrupted state, or a jump: the speed comes from the body, so a teleport doesn't cost a second.
                s.Speed = seedSpeed;
                s.HasDir = false;
                var r = new Verdict { Reset = !running, Jumped = jumped, Speed = seedSpeed, Standing = seedSpeed <= StandingSpeed || noForward };
                if (!r.Standing) { r.Dir = fwd; r.Length = MinLength; }
                s.LastPos = pos; s.LastTime = now; s.LastFrame = frame; s.Started = true; s.ForceReset = false;
                return r;
            }
            if (dt <= 0f)
            {
                s.LastPos = pos; s.LastFrame = frame;
                return new Verdict { Standing = true, Speed = s.Speed };
            }
            s.Speed += (moved / dt - s.Speed) * (1f - (float)Math.Exp(-dt / Smoothing));
            V3 dir;
            if (moved > MinDir) { dir = stepV.Scale(1f / moved); s.LastDir = dir; s.HasDir = true; }
            else dir = s.HasDir ? s.LastDir : fwd;
            s.LastPos = pos; s.LastTime = now; s.LastFrame = frame;
            var v = new Verdict { Speed = s.Speed, Dir = dir, Length = Math.Max(MinLength, moved) };
            v.Standing = s.Speed <= StandingSpeed || noForward || dir.SqrLength < 0.5f || V3.Dot(fwd, dir) <= ReverseMargin;
            return v;
        }
    }

    /// <summary>The behaviour check after the game's camera update: did the game read "moving" when the fix said so?</summary>
    internal static class CameraProbe
    {
        internal struct State
        {
            internal int NoStore, Checked, DisagreeCount;
            internal float NoStoreSince;
            internal int At0, At1, At2;   // the last three disagreements, as Checked values
        }

        internal struct Result
        {
            internal bool ForceReset, SelfOff;
            internal string Disagreement;   // null when this frame agrees
        }

        internal const string TimerReset = "the game reset the camera's timer on a frame the fix said moving";
        internal const string NotStored = "the game no longer stores previousPosition";
        internal const string Neither = "previousPosition held neither the fix's value nor the vehicle's position";

        internal static Result Judge(ref State s, V3 prev, V3 wrote, V3 pos, bool moving, float timerBefore, float timerAfter,
                                     float now, float ageS, bool hasBoolPrefix)
        {
            var r = new Result();
            if (!moving || V3.Sub(wrote, pos).SqrLength <= 1e-8f) return r;
            s.Checked++;
            if (V3.Sub(prev, pos).SqrLength < 1e-8f)   // the game's line that stores the position ran
            {
                s.NoStore = 0;
                // Exact: the timer is either untouched or set to Time.time.
                if (timerAfter != timerBefore) Disagree(ref s, TimerReset, ref r);
            }
            else if (V3.Sub(prev, wrote).SqrLength < 1e-8f)
            {
                r.ForceReset = true;
                if (s.NoStore++ == 0) s.NoStoreSince = now;
                // The game's focus guard skips the store for at most 0.1 s; a mod that skips the original isn't a game change.
                if (s.NoStore >= 30 && now - s.NoStoreSince > 0.25f && ageS > 0.5f && !hasBoolPrefix)
                {
                    Disagree(ref s, NotStored, ref r);
                    s.NoStore = 0;
                }
            }
            else Disagree(ref s, Neither, ref r);
            return r;
        }

        /// <summary>Counts a disagreement: three within 120 checked frames switch the fix off.</summary>
        internal static void Disagree(ref State s, string reason, ref Result r)
        {
            r.Disagreement = reason;
            int slot = s.DisagreeCount % 3;
            if (slot == 0) s.At0 = s.Checked; else if (slot == 1) s.At1 = s.Checked; else s.At2 = s.Checked;
            s.DisagreeCount++;
            if (s.DisagreeCount < 3) return;
            int next = s.DisagreeCount % 3;   // the oldest of the three
            int oldest = next == 0 ? s.At0 : next == 1 ? s.At1 : s.At2;
            if (s.Checked - oldest < 120) r.SelfOff = true;
        }
    }
}
