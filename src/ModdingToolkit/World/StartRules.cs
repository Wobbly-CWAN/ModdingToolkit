using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>The rules of <see cref="ModEmptyWorld.OfferStart"/> without game or Unity types: the offline tests compile this file.</summary>
    internal static class StartRules
    {
        /// <summary>After the toolkit has brought a player back, it leaves them alone this long.</summary>
        internal const float RestSeconds = 5f;

        /// <summary>
        /// Whether a fallen player can be brought to a place at this height. One less than 1 m above
        /// <paramref name="below"/> would count as fallen again, over and over.
        /// </summary>
        internal static bool Usable(float placeY, float below) => placeY >= below + 1f;

        /// <summary>The offers, in the order they were made.</summary>
        internal sealed class Book<T>
        {
            private readonly List<T> offers = new List<T>();
            internal int Count => offers.Count;
            internal void Add(T offer) => offers.Add(offer);
            internal void Remove(T offer) => offers.Remove(offer);
            /// <summary>A copy: a callback may offer or dispose while it's walked.</summary>
            internal T[] All() => offers.ToArray();
        }

        /// <summary>
        /// Of several offers the first answer wins, as with <see cref="ModPlayerRespawns.Offer"/>. One that throws is reported
        /// and counts as no answer.
        /// </summary>
        internal static bool First<TOffer, TPlace>(TOffer[] offers, Func<TOffer, TPlace?> ask, Action<TOffer, Exception> threw,
            out TOffer who, out TPlace place) where TPlace : struct
        {
            foreach (var offer in offers)
            {
                TPlace? answer;
                try { answer = ask(offer); }
                catch (Exception e) { threw(offer, e); continue; }
                if (!answer.HasValue) continue;
                who = offer;
                place = answer.Value;
                return true;
            }
            who = default;
            place = default;
            return false;
        }

        /// <summary>The index of the highest height that is a number, the first of equals; -1 when there's none.</summary>
        internal static int Highest(IReadOnlyList<float?> heights)
        {
            int best = -1;
            for (int i = 0; i < heights.Count; i++)
            {
                if (!(heights[i] is float h) || float.IsNaN(h) || float.IsInfinity(h)) continue;
                if (best < 0 || h > heights[best].Value) best = i;
            }
            return best;
        }

        /// <summary>
        /// Whether a player has fallen off: alive, with a character (<paramref name="height"/> is known), not being moved, lower
        /// than <paramref name="below"/> and past the rest after the last time. Sitting in a vehicle doesn't matter.
        /// </summary>
        internal static bool Fallen(bool? dead, float? height, bool beingMoved, float below, float now, float restUntil) =>
            dead == false && height is float h && h < below && !beingMoved && now >= restUntil;
    }
}
