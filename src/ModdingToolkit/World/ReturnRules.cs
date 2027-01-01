using System;
using System.Collections.Generic;
using System.Linq;

namespace ModdingToolkit
{
    /// <summary>The rules of coming back from the empty world to the place left (ReturnFeature.cs), without the game.</summary>
    internal static class ReturnRules
    {
        /// <summary>The ground found on the way back has to be this near the remembered height, in metres.</summary>
        internal const float HeightSlack = 0.5f;

        /// <summary>With more water than this above the ground, the place isn't remembered.</summary>
        internal const float DeepAbove = 1.5f;

        internal static bool SameHeight(bool found, float ground, float left) => found && Math.Abs(ground - left) <= HeightSlack;

        /// <summary>A player's body needs this much room, flat, from where another one was put.</summary>
        internal const float OwnRoom = 0.95f;

        /// <summary>In water, with more than <see cref="DeepAbove"/> of it above the ground.</summary>
        internal static bool Swimming(float overFeet, float overGround) => overFeet > 0f && overGround > DeepAbove;

        /// <summary>Whether where the player left from is remembered at all, for LeftFrom.</summary>
        internal static bool Kept(bool dead, bool cutscene, bool race, bool inside, bool swimming)
            => !dead && !cutscene && !race && !inside && !swimming;

        /// <summary>Whether a remembered player is put back: there's ground below, and no deep water over it.</summary>
        internal static bool PutBack(bool ground, float water) => ground && !(water > DeepAbove);

        /// <summary>This far from another player's given place, a place isn't free.</summary>
        internal static bool SameSpot(float dx, float dy, float dz) => dx * dx + dz * dz < OwnRoom * OwnRoom && Math.Abs(dy) < 2f;

        /// <summary>The place itself, then 8 directions at 1, 2 and 3 m.</summary>
        internal static IEnumerable<(float x, float z)> Offsets()
        {
            yield return (0f, 0f);
            for (int metres = 1; metres <= 3; metres++)
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    yield return ((float)Math.Sin(a) * metres, (float)Math.Cos(a) * metres);
                }
        }

        /// <summary>The places were taken, the empty world is loading or loaded, the island is coming back.</summary>
        internal enum Stage { None, Left, There, Back }

        internal enum Coming { Empty, Island, Other }

        /// <summary>A Single scene starts to load. None: everything remembered is dropped.</summary>
        internal static Stage Loading(Stage stage, Coming coming)
        {
            if (stage == Stage.Left) return coming == Coming.Empty ? Stage.There : Stage.None;
            if (stage == Stage.There) return coming == Coming.Empty ? Stage.There : coming == Coming.Island ? Stage.Back : Stage.None;
            return Stage.None;
        }

        /// <summary>
        /// The remembered places, one per player: the connection and the player's number on that PC, which both stay over a
        /// load. A place can be asked for any number of times, and is used up once its player has a character.
        /// </summary>
        internal sealed class Book<T>
        {
            private sealed class Entry
            {
                internal T Place;
                internal bool Back, Asked, Used;
            }

            private readonly Dictionary<(bool local, uint connection, int player), Entry> entries =
                new Dictionary<(bool local, uint connection, int player), Entry>();

            internal int Count => entries.Count;

            /// <summary>Without <paramref name="back"/> the place is only readable: the player is never put there.</summary>
            internal void Add((bool local, uint connection, int player) who, T place, bool back = true)
                => entries[who] = new Entry { Place = place, Back = back };

            /// <summary>A guest's connection is gone, and with it every place of its players.</summary>
            internal void Gone(uint connection)
            {
                foreach (var who in entries.Keys.Where(k => !k.local && k.connection == connection).ToList()) entries.Remove(who);
            }

            /// <summary>The place to spawn this player at; false when there's none or it's used up.</summary>
            internal bool TryAsk((bool local, uint connection, int player) who, out T place)
            {
                place = default;
                if (!entries.TryGetValue(who, out var e) || !e.Back || e.Used) return false;
                e.Asked = true;
                place = e.Place;
                return true;
            }

            /// <summary>The player has a character. A place that was asked for is used up by it; true the first time.</summary>
            internal bool Spawned((bool local, uint connection, int player) who)
            {
                if (!entries.TryGetValue(who, out var e) || e.Used || !e.Asked) return false;
                return e.Used = true;
            }

            /// <summary>Where this player left from, used up or not.</summary>
            internal bool TryLeft((bool local, uint connection, int player) who, out T place)
            {
                bool found = entries.TryGetValue(who, out var e);
                place = found ? e.Place : default;
                return found;
            }

            /// <summary>The places still to spawn at.</summary>
            internal List<T> Waiting() => entries.Values.Where(e => e.Back && !e.Used).Select(e => e.Place).ToList();

            /// <summary>Nobody spawns at a place any more; where they left from stays readable.</summary>
            internal void Expire()
            {
                foreach (var e in entries.Values) e.Used = true;
            }

            internal void Clear() => entries.Clear();
        }
    }
}
