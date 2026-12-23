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
        Change,
        /// <summary>Y, or C.</summary>
        Catalog,
        /// <summary>D-pad left, or the mouse wheel down.</summary>
        TurnLeft,
        /// <summary>D-pad right, or the mouse wheel up.</summary>
        TurnRight,
        /// <summary>D-pad up, or Shift and the mouse wheel up.</summary>
        Raise,
        /// <summary>D-pad down, or Shift and the mouse wheel down.</summary>
        Lower,
    }

    /// <summary>
    /// One player's presses. A button counts only once it has been seen up after <see cref="Disarm"/> (and at the start), so
    /// the press that opened something doesn't also act in it. Turning and raising repeat while held. No game types: the
    /// offline tests compile it.
    /// </summary>
    internal sealed class FlyButtonState
    {
        internal const int Count = (int)ModFlyButton.Lower + 1;
        internal const float RepeatAfter = 0.4f, RepeatEvery = 0.12f;

        private readonly bool[] armed = new bool[Count], held = new bool[Count];
        private readonly float[] next = new float[Count];

        internal static bool Repeats(ModFlyButton b) => b >= ModFlyButton.TurnLeft;

        /// <summary>A frame without input: every button has to be seen up again.</summary>
        internal void Disarm()
        {
            for (int i = 0; i < Count; i++) armed[i] = held[i] = false;
        }

        /// <summary>
        /// One frame with input: <paramref name="down"/> while the button is held, <paramref name="impulse"/> for something
        /// that has no up and down (a notch of the wheel). True when it counts as pressed in this frame.
        /// </summary>
        internal bool Step(ModFlyButton b, bool down, bool impulse, float now)
        {
            int i = (int)b;
            bool notch = impulse && armed[i];
            if (!down)
            {
                armed[i] = true;
                held[i] = false;
                return notch;
            }
            if (!armed[i]) return false;
            if (!held[i])
            {
                held[i] = true;
                next[i] = now + RepeatAfter;
                return true;
            }
            if (!Repeats(b) || now < next[i]) return notch;
            next[i] += RepeatEvery;
            if (next[i] <= now) next[i] = now + RepeatEvery;   // a long frame gives one press, not a burst
            return true;
        }
    }
}
