using System;
using System.Collections.Generic;
using System.Globalization;

namespace ModdingToolkit
{
    /// <summary>
    /// Texts, sizes and places of <see cref="ModHud"/>. Every size is in 1080ths of the screen's height, as
    /// <see cref="HintLayout"/>; y is measured down from the view's top edge. No game types: the offline tests compile it.
    /// </summary>
    internal static class HudLayout
    {
        internal const float TopEdge = 16f, Side = 20f, Gap = 14f, RowDistance = 1.15f;
        internal const float BesideBanner = 464f;   // the game's banner, top left of the screen
        internal const float BelowObstacle = 8f;
        internal const float FreeBeforeUp = 1f;     // seconds
        private const int Moves = 3;

        // By how a player's view is cut: 1 the whole screen, 2 a half, 4 a quarter.
        internal static float Text(int views) => views >= 4 ? 40f : 38f;
        internal static float Details(int views) => views >= 4 ? 30f : views >= 2 ? 28f : 26f;

        /// <summary>1, 2 or 4, from the view's size as a part of the screen's.</summary>
        internal static int Views(float width, float height)
        {
            bool narrow = width < 0.75f, low = height < 0.75f;
            return narrow && low ? 4 : narrow || low ? 2 : 1;
        }

        /// <summary>A box in the view: x from the left edge, y down from the top edge.</summary>
        internal struct Box
        {
            internal float Left, Top, Right, Bottom;
            internal Box(float left, float top, float right, float bottom) { Left = left; Top = top; Right = right; Bottom = bottom; }
        }

        // ---- the clock ----

        /// <summary>The whole seconds shown: counting down rounds up, counting up rounds down.</summary>
        internal static long Shown(double seconds, bool down)
        {
            if (!(seconds > 0d)) return 0;
            return (long)(down ? Math.Ceiling(seconds) : Math.Floor(seconds));
        }

        /// <summary>"m:ss", from an hour "h:mm:ss"; a countdown says "left".</summary>
        internal static string Clock(double seconds, bool down)
        {
            long s = Shown(seconds, down);
            long h = s / 3600, m = s / 60 % 60;
            var c = CultureInfo.InvariantCulture;
            string time = h > 0
                ? h.ToString(c) + ":" + m.ToString("00", c) + ":" + (s % 60).ToString("00", c)
                : m.ToString(c) + ":" + (s % 60).ToString("00", c);
            return down ? time + " left" : time;
        }

        /// <summary>The clock's shape with every digit as "0": the drawer puts its widest digit in and keeps that room.</summary>
        internal static string Slot(double seconds, bool down)
        {
            var text = Clock(seconds, down).ToCharArray();
            for (int i = 0; i < text.Length; i++) if (text[i] >= '0' && text[i] <= '9') text[i] = '0';
            return new string(text);
        }

        /// <summary>
        /// Seconds from now until the clock's text changes, for a countdown with <paramref name="seconds"/> left or a clock
        /// with that many passed. Infinity at the end of a countdown.
        /// </summary>
        internal static double NextChange(double seconds, bool down)
        {
            if (down) return seconds > 0d ? seconds - (Math.Ceiling(seconds) - 1d) : double.PositiveInfinity;
            if (seconds < 0d) return 1d - seconds;
            return Math.Floor(seconds) + 1d - seconds;
        }

        // ---- the place ----

        /// <summary>The ends of the room for the display in a view that wide.</summary>
        internal static void Room(float view, bool topLeft, out float from, out float to)
        {
            to = view - Side;
            from = Math.Min(topLeft ? BesideBanner : Side, to);
        }

        /// <summary>
        /// Where the display's top goes: <see cref="TopEdge"/>, or below whatever of the game's is there (moved at most 3 times).
        /// </summary>
        internal static float Top(float left, float width, float height, IList<Box> obstacles)
        {
            float top = TopEdge;
            for (int move = 0; move < Moves; move++)
            {
                float below = top;
                for (int i = 0; obstacles != null && i < obstacles.Count; i++)
                {
                    var o = obstacles[i];
                    if (o.Right > left && o.Left < left + width && o.Bottom > top && o.Top < top + height)
                        below = Math.Max(below, o.Bottom + BelowObstacle);
                }
                if (below <= top) break;
                top = below;
            }
            return top;
        }

        /// <summary>
        /// Down at once, up only after the higher place has been free for <see cref="FreeBeforeUp"/> seconds.
        /// <paramref name="since"/> keeps since when; start it at a negative number.
        /// </summary>
        internal static float Settle(float now, float wanted, double time, ref double since)
        {
            if (wanted >= now) { since = -1d; return wanted; }
            if (since < 0d) since = time;
            if (time - since < FreeBeforeUp) return now;
            since = -1d;
            return wanted;
        }
    }
}
