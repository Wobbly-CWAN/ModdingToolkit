namespace ModdingToolkit
{
    /// <summary>The buttons of <see cref="ModFlyCamera"/>, on a pad or the keyboard and mouse.</summary>
    public enum ModFlyButton
    {
        /// <summary>A, or the left mouse button.</summary>
        Use,
        /// <summary>B, or the right mouse button.</summary>
        Back,
        /// <summary>X, or F.</summary>
        Extra1,
        /// <summary>Y, or C.</summary>
        Extra2,
        /// <summary>LB, or the mouse wheel down.</summary>
        TurnLeft,
        /// <summary>RB, R, or the mouse wheel up.</summary>
        TurnRight,
        /// <summary>D-pad up, or Shift and the mouse wheel up.</summary>
        Raise,
        /// <summary>D-pad down, or Shift and the mouse wheel down.</summary>
        Lower,
        /// <summary>LT, or Q.</summary>
        FlyDown,
        /// <summary>RT, or E.</summary>
        FlyUp,
    }

    /// <summary>
    /// One player's presses. A button counts only once it has been seen up after <see cref="Disarm"/> (and at the start), so
    /// the press that opened something doesn't also act in it. Raising and lowering repeat while held. No game types: the
    /// offline tests compile it.
    /// </summary>
    internal sealed class FlyButtonState
    {
        internal const int Count = (int)ModFlyButton.FlyUp + 1;
        internal const float RepeatAfter = 0.4f, RepeatEvery = 0.08f, TapWithin = 0.25f;

        private readonly bool[] armed = new bool[Count], held = new bool[Count];
        private readonly float[] next = new float[Count], since = new float[Count];

        /// <summary>Let go in this frame, within <see cref="TapWithin"/> of the press.</summary>
        internal readonly bool[] Tapped = new bool[Count];
        /// <summary>A notch of the wheel in this frame.</summary>
        internal readonly bool[] Notched = new bool[Count];
        /// <summary>Seconds it has been held; 0 when up.</summary>
        internal readonly float[] HeldFor = new float[Count];
        /// <summary>The click of the left stick: fly faster until the stick is let go.</summary>
        internal bool Fast;

        internal static bool Repeats(ModFlyButton b) => b == ModFlyButton.Raise || b == ModFlyButton.Lower;

        /// <summary>A frame without input: every button has to be seen up again.</summary>
        internal void Disarm()
        {
            for (int i = 0; i < Count; i++)
            {
                armed[i] = held[i] = Tapped[i] = Notched[i] = false;
                HeldFor[i] = 0f;
            }
            Fast = false;
        }

        /// <summary>
        /// One frame with input: <paramref name="down"/> while the button is held, <paramref name="impulse"/> for something
        /// that has no up and down (a notch of the wheel). True when it counts as pressed in this frame.
        /// </summary>
        internal bool Step(ModFlyButton b, bool down, bool impulse, float now)
        {
            int i = (int)b;
            Tapped[i] = !down && held[i] && now - since[i] < TapWithin;
            bool notch = Notched[i] = impulse && armed[i];
            if (!down)
            {
                armed[i] = true;
                held[i] = false;
                HeldFor[i] = 0f;
                return notch;
            }
            if (!armed[i]) return false;
            if (!held[i])
            {
                held[i] = true;
                since[i] = now;
                HeldFor[i] = 0f;
                next[i] = now + RepeatAfter;
                return true;
            }
            HeldFor[i] = now - since[i];
            if (!Repeats(b) || now < next[i]) return notch;
            next[i] += RepeatEvery;
            if (next[i] <= now) next[i] = now + RepeatEvery;   // a long frame gives one press, not a burst
            return true;
        }
    }
}
