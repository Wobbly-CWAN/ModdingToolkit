using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The buttons of <see cref="ModFlyCamera"/>, on a pad or the keyboard and mouse. Their names are those of an editing
    /// layout; a mod may give each another use. <see cref="Move"/> and <see cref="Arrows"/> are for <see cref="ModHint"/>
    /// only.
    /// </summary>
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
        /// <summary>LB, or the mouse wheel down; with Shift, <see cref="ModFlyCamera.WheelFine"/> is true.</summary>
        TurnLeft,
        /// <summary>RB, R, or the mouse wheel up; with Shift, <see cref="ModFlyCamera.WheelFine"/> is true.</summary>
        TurnRight,
        /// <summary>D-pad up, or Ctrl and the mouse wheel up.</summary>
        Raise,
        /// <summary>D-pad down, or Ctrl and the mouse wheel down.</summary>
        Lower,
        /// <summary>LT, or Q.</summary>
        FlyDown,
        /// <summary>RT, or E.</summary>
        FlyUp,
        /// <summary>D-pad left, or Ctrl+Z.</summary>
        Undo,
        /// <summary>D-pad right, or Ctrl+Y.</summary>
        Redo,
        /// <summary>The right stick's click, or X and Delete. (0.7.0)</summary>
        Delete,
        /// <summary>Y, or Tab. While a player flies, Tab and the right stick's click don't open the mods menu. (0.7.0)</summary>
        Menu,
        /// <summary>Not a button, never pressed: a hint's picture of the left stick, or WASD. (0.7.0)</summary>
        Move,
        /// <summary>Not a button, never pressed: a hint's picture of the D-pad, or the arrow keys, which
        /// <see cref="ModFlyCamera.Arrow"/> reads. (0.7.0)</summary>
        Arrows,
        /// <summary>Not a button, never pressed: a hint's picture of Shift and the wheel; left out on a pad. (0.7.0)</summary>
        TurnFine,
    }

    /// <summary>The fly camera's keyboard rules. No game types: the offline tests compile it.</summary>
    internal static class FlyKeys
    {
        /// <summary>
        /// Whether to fly down on the keys. The game's action is Q and Ctrl; Ctrl is undo and redo's, so with Ctrl held only Q
        /// counts.
        /// </summary>
        internal static bool Down(bool action, bool ctrl, bool q) => action && (!ctrl || q);

        /// <summary>A movement axis with the arrow key that's down (-1 or 1; 0: none) taken out of it.</summary>
        internal static float Without(float axis, int arrow) => axis * arrow > 0f ? 0f : axis;

        /// <summary>
        /// The movement the camera counts. While orbiting, the arrow keys that are down belong to <c>Arrow</c> and are taken
        /// out of it; while flying they move as the game has them bound.
        /// </summary>
        internal static Vector3 Movement(Vector3 move, bool orbiting, int keyArrowX, int keyArrowY) =>
            orbiting ? new Vector3(Without(move.x, keyArrowX), move.y, Without(move.z, keyArrowY)) : move;

        /// <summary>Which button a notch of the wheel is; null: none. Ctrl wins over Shift.</summary>
        internal static ModFlyButton? Notch(float wheel, bool ctrl) =>
            wheel == 0f ? (ModFlyButton?)null : ctrl ? wheel > 0f ? ModFlyButton.Raise : ModFlyButton.Lower
            : wheel > 0f ? ModFlyButton.TurnRight : ModFlyButton.TurnLeft;

        /// <summary>The US key ('Z', 'Y' or 'W') at a scan code; '\0' for any other.</summary>
        internal static char PlaceOf(uint scan)
        {
            switch (scan)
            {
                case 0x2C: return 'Z';
                case 0x15: return 'Y';
                case 0x11: return 'W';
                default: return '\0';
            }
        }
    }

    /// <summary>
    /// The wheel's amounts as notches. A mouse gives whole numbers, one notch each; a touchpad small ones, which are added up.
    /// Leftovers go after a pause, with another direction and with another modifier.
    /// </summary>
    internal sealed class WheelNotches
    {
        internal const float Pause = 0.25f, Full = 0.999f, Between = 0.06f;
        private float sum, last, notched = float.MinValue;
        private int modifier;

        internal void Reset() => sum = 0f;

        /// <summary>One frame. modifier: 0 none, 1 Shift, 2 Ctrl (also with Shift). -1, 0 or 1.</summary>
        internal int Step(float wheel, int modifier, float now)
        {
            if (wheel == 0f) return 0;
            if (now - last > Pause || modifier != this.modifier || sum * wheel < 0f) sum = 0f;
            last = now;
            this.modifier = modifier;
            int way = wheel > 0f ? 1 : -1;
            float size = Math.Abs(wheel);
            if (size >= Full && Math.Abs(size - (float)Math.Round(size)) < 0.001f) { sum = 0f; return way; }   // a mouse
            sum += wheel;
            if (Math.Abs(sum) < Full) return 0;
            if (now - notched < Between) { sum = way * Full; return 0; }   // a fast swipe: not one in every frame
            notched = now;
            sum -= way;
            if (Math.Abs(sum) >= Full || sum * way < 0f) sum = 0f;
            return way;
        }
    }

    /// <summary>What the first swipes of a session were made of, for the log: a swipe ends after a pause without scrolling.</summary>
    internal sealed class WheelSwipes
    {
        internal const int Told = 5;
        private int told, frames, notches;
        private float smallest, largest, last;

        /// <summary>Call in every frame. The line of a swipe that has ended, or null.</summary>
        internal string Step(float wheel, int notch, float now)
        {
            if (told >= Told) return null;
            string line = null;
            if (frames > 0 && now - last > WheelNotches.Pause)
            {
                line = FormattableString.Invariant($"Wheel swipe {++told}: {frames} frames, amounts {smallest:0.###} to {largest:0.###}, {notches} notches");
                frames = notches = 0;
            }
            if (wheel == 0f || told >= Told) return line;
            float size = Math.Abs(wheel);
            smallest = frames == 0 ? size : Math.Min(smallest, size);
            largest = frames == 0 ? size : Math.Max(largest, size);
            frames++;
            notches += Math.Abs(notch);
            last = now;
            return line;
        }
    }

    /// <summary>What the buttons are on a pad, in <see cref="ModFlyButton"/>'s order. No game types: the offline tests compile it.</summary>
    internal static class FlyPad
    {
        /// <summary>
        /// The Rewired actions the buttons are read from. UISubmit is A on every pad, a Nintendo one too (Jump is its B, the
        /// same as Back). Raise is UIVertical's first button, D-pad up (Map is a PlayStation pad's touchpad).
        /// </summary>
        internal static readonly string[] Actions =
            { "UISubmit", "UICancel", "Ragdoll", "ActionEnterExitInteract", "UILB", "UIRB", "UIVertical", "EmoteWheel",
              "FreeCameraBoost", "FreeCameraScreenshot", "UIHorizontal", "UIHorizontal", "SandboxMenu", "ActionEnterExitInteract" };

        /// <summary>What the game's InputGlyphs is asked for their pictures.</summary>
        internal static readonly string[] Glyphs =
            { "UISubmit", "UICancel", "Ragdoll", "ActionEnterExitInteract", "UILB", "UIRB", "UIVertical:P", "EmoteWheel",
              "VehicleHeight:N", "VehicleHeight:P", "UIHorizontal:N", "UIHorizontal:P", "SandboxMenu", "ActionEnterExitInteract" };

        /// <summary>The pad sets with a picture of the left stick and of the whole D-pad; Xbox One's stands in for the rest.</summary>
        internal static readonly string[] StickSets = { "XboxOne_", "360_", "PS4_", "PS5_" };

        /// <summary>The set a pad's picture of a button comes from, by the sprite's name ("PS5_Cross"): for the hints that
        /// are no action of the game, so InputGlyphs can't be asked for them.</summary>
        internal static string StickSet(string glyph)
        {
            foreach (var set in StickSets)
                if (glyph != null && glyph.StartsWith(set, System.StringComparison.Ordinal)) return set;
            return StickSets[0];
        }

        // The pad types the game has pictures of its own for: Xbox One and 360, PS4, PS5, the Steam Controller.
        private static readonly string[] Pictured =
        {
            "d74a350e-fe8b-4e9e-bbcd-efff16d34115", "19002688-7406-4f4a-8340-8d25335406c8", "cd9718bf-a87a-44bc-8716-60a0def28a9f",
            "5286706d-19b4-4a45-b635-207ce78d8394", "2694f4b9-9d84-4f55-9ee8-78fbba744b7d",
        };

        /// <summary>For any other pad InputGlyphs takes its button number from another pad's set: a wrong picture.</summary>
        internal static bool HasPictures(string hardwareType) =>
            System.Array.Exists(Pictured, g => string.Equals(g, hardwareType, System.StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// One player's presses. A button counts only once it has been seen up after <see cref="Disarm"/> (and at the start), so
    /// the press that opened something doesn't also act in it. Raising and lowering repeat while held. No game types: the
    /// offline tests compile it.
    /// </summary>
    internal sealed class FlyButtonState
    {
        internal const int Count = (int)ModFlyButton.Menu + 1;
        internal const float RepeatAfter = 0.4f, RepeatEvery = 0.08f, TapWithin = 0.25f;

        private readonly bool[] armed = new bool[Count], held = new bool[Count];
        private readonly float[] next = new float[Count], since = new float[Count];

        /// <summary>Let go in this frame, within <see cref="TapWithin"/> of the press.</summary>
        internal readonly bool[] Tapped = new bool[Count];
        /// <summary>A notch of the wheel in this frame.</summary>
        internal readonly bool[] Notched = new bool[Count];
        /// <summary>Seconds it has been held; 0 when up.</summary>
        internal readonly float[] HeldFor = new float[Count];
        /// <summary>Let go in this frame after this many seconds; 0 in every other frame.</summary>
        internal readonly float[] Released = new float[Count];
        /// <summary>The click of the left stick: fly faster until the stick is let go.</summary>
        internal bool Fast;
        /// <summary>The player's buttons are read from the pad. <see cref="Disarm"/> leaves it.</summary>
        internal bool Pad { get; private set; }

        /// <summary>
        /// Whether to read the pad in this frame. It stays read while one of its buttons is still down, so a bumped mouse
        /// doesn't count as letting go and pressing again.
        /// </summary>
        internal bool ReadPad(bool usedLast, bool buttonDown) => Pad = usedLast || Pad && buttonDown;

        internal static bool Repeats(ModFlyButton b) => b == ModFlyButton.Raise || b == ModFlyButton.Lower;

        internal readonly WheelNotches Wheel = new WheelNotches();

        /// <summary>A frame without input: every button has to be seen up again.</summary>
        internal void Disarm()
        {
            for (int i = 0; i < Count; i++)
            {
                armed[i] = held[i] = Tapped[i] = Notched[i] = false;
                HeldFor[i] = Released[i] = 0f;
            }
            Fast = false;
            Wheel.Reset();
        }

        /// <summary>
        /// One frame with input: <paramref name="down"/> while the button is held, <paramref name="impulse"/> for something
        /// that has no up and down (a notch of the wheel). True when it counts as pressed in this frame.
        /// </summary>
        internal bool Step(ModFlyButton b, bool down, bool impulse, float now)
        {
            int i = (int)b;
            Tapped[i] = !down && held[i] && now - since[i] < TapWithin;
            Released[i] = !down && held[i] ? now - since[i] : 0f;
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

        /// <summary>As Step, for a button let go and pressed again within one frame: the old press ends, then a new one starts.</summary>
        internal bool StepAgain(ModFlyButton b, bool impulse, float now)
        {
            int i = (int)b;
            if (!held[i]) return Step(b, true, impulse, now);
            Step(b, false, false, now);
            bool tapped = Tapped[i]; float released = Released[i];
            bool pressed = Step(b, true, impulse, now);
            Tapped[i] = tapped; Released[i] = released;
            return pressed;
        }
    }

    /// <summary>One player's button for the mods menu: not theirs while they fly, and after that only once it has been seen up.</summary>
    internal sealed class MenuButtonWait
    {
        private bool waits;
        internal bool Blocks(bool flies, bool down)
        {
            if (flies) waits = true;
            else if (waits && !down) waits = false;
            return waits;
        }
    }

    /// <summary>
    /// One player's arrows (D-pad or arrow keys): a press gives one step, and holding repeats it after 0.4 s, ten times a
    /// second. Like a button, a direction counts only once it has been seen up after <see cref="Disarm"/>.
    /// </summary>
    internal sealed class FlyArrowState
    {
        internal const float RepeatAfter = 0.4f, RepeatEvery = 0.1f;

        private Axis x, y;

        private struct Axis
        {
            private bool armed;
            private int held;
            private float next;

            internal int Step(int down, float now)
            {
                if (down == 0)
                {
                    armed = true;
                    held = 0;
                    return 0;
                }
                if (!armed) return 0;
                if (down != held)
                {
                    held = down;
                    next = now + RepeatAfter;
                    return down;
                }
                if (now < next) return 0;
                next += RepeatEvery;
                if (next <= now) next = now + RepeatEvery;   // a long frame gives one step, not a burst
                return down;
            }
        }

        internal void Disarm() => x = y = default(Axis);

        /// <summary>One frame: what is down on each axis, -1 to 1. The result is the steps of this frame.</summary>
        internal Vector2Int Step(int right, int up, float now) => new Vector2Int(x.Step(right, now), y.Step(up, now));
    }
}
