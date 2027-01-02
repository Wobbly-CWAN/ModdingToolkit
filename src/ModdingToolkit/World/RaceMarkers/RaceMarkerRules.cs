// The numbers, words and rules of the game's race markers (ModRaceMarkers.cs). No game and no Unity types.
using System;
using System.Collections.Generic;
using System.Linq;

namespace ModdingToolkit
{
    /// <summary>Which of the game's race markers. (0.10.0)</summary>
    public enum ModRaceMarkerKind { Column = 0, Ring = 1 }

    /// <summary>How a light column looks to a player: not there, one of the game's three colours, or the chequered finish. (0.10.0)</summary>
    public enum ModRaceMarkerLook { Hidden = 0, Green = 1, Yellow = 2, Red = 3, Finish = 4 }

    /// <summary>Why there's no marker. Done: there is one. (0.10.0)</summary>
    public enum ModRaceMarkerResult
    {
        /// <summary>There is a marker. (0.10.0)</summary>
        Done = 0,
        /// <summary>Only the host can, and a player alone. (0.10.0)</summary>
        NotAuthority = 1,
        /// <summary>No free roam or empty world is loaded, or it's closing. (0.10.0)</summary>
        NoWorld = 2,
        /// <summary>This game version hasn't got it, or the markers stopped after an error; the log says more. (0.10.0)</summary>
        Unavailable = 3,
        /// <summary>There are <see cref="ModRaceMarkers.Most"/> already, all mods together. (0.10.0)</summary>
        TooMany = 4,
        /// <summary>Not given by this version; treat it as: try again later. (0.10.0)</summary>
        AreaNotLoaded = 5,
        /// <summary>The game didn't make it; the log says more. (0.10.0)</summary>
        Failed = 6,
    }

    internal static class RaceMarkerRules
    {
        /// <summary>How many markers there can be at once.</summary>
        internal static int Most = 32;

        /// <summary>A marker is only made where the map is loaded.</summary>
        internal static bool NeedsArea = false;

        /// <summary>How many looks are sent in one frame.</summary>
        internal const int MostSends = 20;

        /// <summary>A joined player gets a new or changed look again this long after it, in seconds.</summary>
        internal static readonly float[] Again = { 3f, 10f };

        /// <summary>How long the game may take to make an object, in seconds.</summary>
        internal const float MakeWait = 30f;

        /// <summary>How long between two passes over the markers when nothing changed, in seconds.</summary>
        internal const float Pass = 0.1f;

        /// <summary>After this many failed spawns of a kind in a row the kind is given up until the next world.</summary>
        internal const int MostFailed = 3;

        /// <summary>The four node numbers the game reads: next, second, third, finish. The chosen one is 0, the others -1.</summary>
        internal static short[] Nodes(ModRaceMarkerLook look)
        {
            var nodes = new short[] { -1, -1, -1, -1 };
            int at = (int)look - (int)ModRaceMarkerLook.Green;
            if (at >= 0 && at < nodes.Length) nodes[at] = 0;   // Hidden, and a look nobody knows
            return nodes;
        }

        internal static bool Defined(ModRaceMarkerKind kind) => kind == ModRaceMarkerKind.Column || kind == ModRaceMarkerKind.Ring;

        internal static bool Defined(ModRaceMarkerLook look) => look >= ModRaceMarkerLook.Hidden && look <= ModRaceMarkerLook.Finish;

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        internal static bool Finite(float x, float y, float z) => Finite(x) && Finite(y) && Finite(z);

        /// <summary>A turn made one long. False: there's none, as it's all zero or not numbers.</summary>
        internal static bool Normalise(ref float x, ref float y, ref float z, ref float w)
        {
            double length = Math.Sqrt((double)x * x + (double)y * y + (double)z * z + (double)w * w);
            if (!(length > 1e-6) || double.IsInfinity(length)) return false;
            x = (float)(x / length);
            y = (float)(y / length);
            z = (float)(z / length);
            w = (float)(w / length);
            return true;
        }

        /// <summary>
        /// The area of a place: the loaded square's name. Where the world has no square (no grid, or off it), the scene
        /// is what's there. A square that isn't loaded stays null.
        /// </summary>
        internal static string Area(string loaded, bool hasSquare, Func<string> scene) => loaded ?? (hasSquare ? null : scene());

        internal static string Words(ModRaceMarkerResult why)
        {
            switch (why)
            {
                case ModRaceMarkerResult.NotAuthority: return "not the host";
                case ModRaceMarkerResult.NoWorld: return "no world is loaded";
                case ModRaceMarkerResult.Unavailable: return "not in this game version";
                case ModRaceMarkerResult.TooMany: return "too many at once";
                case ModRaceMarkerResult.AreaNotLoaded: return "that part of the map isn't loaded";
                case ModRaceMarkerResult.Failed: return "the game couldn't make it";
                default: return null;
            }
        }

        /// <summary>One player's look of one object.</summary>
        internal readonly struct Wanted
        {
            internal readonly int Marker, Object;
            internal readonly uint Player;
            internal readonly bool Local;
            internal readonly ModRaceMarkerLook Look;

            internal Wanted(int marker, int @object, uint player, bool local, ModRaceMarkerLook look)
            {
                Marker = marker;
                Object = @object;
                Player = player;
                Local = local;
                Look = look;
            }
        }

        /// <summary>
        /// When a look is sent. A new or changed one at once; to a joined player again after <see cref="Again"/>, as their PC
        /// may still be loading the object, and the game plays waiting messages backwards, so the newest has to come once more.
        /// Nothing for an object that's hidden from the start, to those who were there then.
        /// </summary>
        internal sealed class Sends
        {
            private sealed class Sent
            {
                internal int Object, Repeats, Seen;
                internal ModRaceMarkerLook? Look;   // null: nothing yet
                internal bool New;                  // there when the object was new
                internal float First, Waits;        // Waits: since when a new or changed look waits; negative: none does
            }

            private readonly Dictionary<(int, uint), Sent> sent = new Dictionary<(int, uint), Sent>();
            private readonly List<(float Since, Wanted Wanted, Sent Sent)> due = new List<(float, Wanted, Sent)>();
            private readonly List<(int, uint)> gone = new List<(int, uint)>();
            private readonly Dictionary<int, int> born = new Dictionary<int, int>();   // object number: the pass it was first seen in
            private int pass;

            internal void Clear()
            {
                sent.Clear();
                born.Clear();   // nowhere else: a frame without players mustn't make an object new again
            }

            /// <summary>What to send now: at most <see cref="MostSends"/>, those waiting longest first. It counts as sent.</summary>
            internal void Due(float now, IReadOnlyList<Wanted> wanted, List<Wanted> into)
            {
                into.Clear();
                due.Clear();
                pass++;
                foreach (var one in wanted)
                {
                    if (!born.TryGetValue(one.Object, out int first)) born[one.Object] = first = pass;
                    var key = (one.Marker, one.Player);
                    if (!sent.TryGetValue(key, out var at) || at.Object != one.Object)
                        sent[key] = at = new Sent { Object = one.Object, Waits = -1f, New = first == pass };
                    at.Seen = pass;
                    bool changed = at.Look == null ? one.Look != ModRaceMarkerLook.Hidden || !at.New : at.Look != one.Look;
                    if (!changed) at.Waits = -1f;
                    else if (at.Waits < 0f) at.Waits = now;
                    float since = at.Waits;
                    if (!one.Local && at.Look != null && at.Repeats < Again.Length)
                    {
                        float repeat = at.First + Again[at.Repeats];
                        if (now >= repeat && (since < 0f || repeat < since)) since = repeat;
                    }
                    if (since >= 0f) due.Add((since, one, at));
                }
                // The sort has to keep the list's order among equals.
                if (due.Count > 0)
                    foreach (var (_, one, at) in due.OrderBy(d => d.Since).Take(MostSends))
                    {
                        if (at.Look != one.Look) { at.First = now; at.Repeats = 0; }   // a new or changed look: its own repeats
                        else
                            while (at.Repeats < Again.Length && now >= at.First + Again[at.Repeats]) at.Repeats++;
                        at.Look = one.Look;
                        at.Waits = -1f;
                        into.Add(one);
                    }
                gone.Clear();
                foreach (var pair in sent)
                    if (pair.Value.Seen != pass) gone.Add(pair.Key);
                foreach (var key in gone) sent.Remove(key);
            }
        }

        internal static string Name(ModRaceMarkerKind kind) => kind == ModRaceMarkerKind.Ring ? "race ring" : "light column";

        /// <summary>The warning for a marker that wasn't made. holders: each mod with its number, most first.</summary>
        internal static string Refusal(ModRaceMarkerKind kind, string modName, ModRaceMarkerResult why, IReadOnlyList<KeyValuePair<string, int>> holders)
        {
            var text = $"A {Name(kind)} for {modName} wasn't made: {Words(why)}";
            if (why != ModRaceMarkerResult.TooMany) return text;
            return text + " (" + string.Join(", ", holders.Select(h => h.Key + " " + h.Value)) + " of " + Most + ")";
        }
    }
}
