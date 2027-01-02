using System;

namespace ModdingToolkit
{
    /// <summary>
    /// What <see cref="ModHud"/> shows and, between PCs, the rules that keep it there. No game types: the clock and the send
    /// function are passed in, and the offline tests run two of these against each other.
    /// </summary>
    internal static partial class HudBook
    {
        internal const int MaxText = 200, MaxDetails = 80;
        internal const float MaxSeconds = 24f * 3600f;
        internal const double SameMoment = 0.25;

        internal enum Clock : byte { None, Left, Passed }

        /// <summary>One display, cleaned and cut. <see cref="Moment"/> is on this PC's stopwatch: the end or the start.</summary>
        internal sealed class Card
        {
            internal string Text, Details = "";
            internal Clock Kind;
            internal double Moment;

            internal static Card Of(string text, string details, Clock kind, double seconds, double now) => new Card
            {
                Text = text,
                Details = details ?? "",
                Kind = kind,
                Moment = kind == Clock.Left ? now + seconds : kind == Clock.Passed ? now - seconds : 0d,
            };

            /// <summary>What the clock says at <paramref name="now"/>: seconds left or passed, never under 0.</summary>
            internal double Seconds(double now) =>
                Kind == Clock.Left ? Math.Max(0d, Moment - now) : Kind == Clock.Passed ? Math.Max(0d, now - Moment) : 0d;

            /// <summary>Showing this again would change nothing.</summary>
            internal bool Same(Card other) =>
                other != null && Text == other.Text && Details == other.Details && Kind == other.Kind
                && Math.Abs(Moment - other.Moment) < SameMoment;
        }
    }
}
