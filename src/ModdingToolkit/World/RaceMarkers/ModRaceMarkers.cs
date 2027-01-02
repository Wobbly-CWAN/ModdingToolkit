// The game's race markers for mods: this file keeps them, RaceMarkerRules.cs has the rules and RaceMarkerGame.cs is what
// touches the game.
using System;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The game's own race markers: a column of light (24 m wide, 26 m high) and a green ring (29 m across). Everybody sees
    /// them, players without mods too. Made by the host. No race starts, nothing is paid, nobody bumps into them, and they
    /// don't notice who goes through. They aren't saved, and all are gone when the world closes. Main thread.
    /// <para>
    /// Free roam and the empty world. Only the host can make or change one; on a joined player's PC <see cref="Add"/> gives
    /// null and <see cref="ModRaceMarkerResult.NotAuthority"/>. A marker can't be moved: remove it and add another. Nothing
    /// tells you who goes through; check that yourself. Keep checkpoints at most 150 m apart with columns, 100 m with rings.
    /// (0.10.0)
    /// </para>
    /// </summary>
    public static class ModRaceMarkers
    {
        private static Func<Vector3, string> areaAt;
        private static Func<PluginBase, string> nameOf;
        private static Action<string> warn, error;

        // In the order they were added.
        private static readonly List<ModRaceMarker> All = new List<ModRaceMarker>();
        private static readonly Dictionary<int, ModRaceMarker> ByNumber = new Dictionary<int, ModRaceMarker>();
        private static readonly RaceMarkerRules.Sends Sends = new RaceMarkerRules.Sends();
        private static readonly List<RaceMarkerRules.Wanted> Wanted = new List<RaceMarkerRules.Wanted>(), Due = new List<RaceMarkerRules.Wanted>();
        private static readonly List<ModPlayer> Here = new List<ModPlayer>();
        private static readonly HashSet<ModRaceMarkerKind> NotHere = new HashSet<ModRaceMarkerKind>();
        private static readonly HashSet<(PluginBase, ModRaceMarkerResult)> Warned = new HashSet<(PluginBase, ModRaceMarkerResult)>();
        private static readonly Dictionary<ModRaceMarkerKind, int> FailedSpawns = new Dictionary<ModRaceMarkerKind, int>();

        private static ModRaceMarker making;
        private static float makingSince, nextSecond, nextSend;
        private static int lastNumber, lastObject, world;
        private static int columns;   // columns that have an object
        private static bool dirty, broken, warnedShow;

        /// <summary>How many there can be at once, all mods together. Hidden ones count. Another version may have another number. (0.10.0)</summary>
        public static int Most => RaceMarkerRules.Most;

        /// <summary>How many there are, those that are still being made too. (0.10.0)</summary>
        public static int Count => All.Count;

        /// <summary>Once, at the start. areaAt: the name of the loaded square at a place, or null.</summary>
        internal static void Init(Func<Vector3, string> areaAt, Func<PluginBase, string> nameOf, Action<string> warn, Action<string> error)
        {
            ModRaceMarkers.areaAt = areaAt;
            ModRaceMarkers.nameOf = nameOf;
            ModRaceMarkers.warn = warn;
            ModRaceMarkers.error = error;
            Forget();
            nextSecond = 0f;
        }

        private static void Forget()
        {
            All.Clear();
            ByNumber.Clear();
            Sends.Clear();
            NotHere.Clear();
            Warned.Clear();
            FailedSpawns.Clear();
            making = null;
            columns = 0;
            dirty = broken = warnedShow = false;
            nextSend = 0f;
            world++;
        }

        /// <summary>The world is closing, after the mods' Unloading handlers and scopes: all end.</summary>
        internal static void EndAllForUnload()
        {
            try { foreach (var marker in All.ToArray()) End(marker, ModRaceMarkerResult.NoWorld); }
            finally { Forget(); }
        }

        /// <summary>What <see cref="Add"/> would answer now. Done: it would make one. (0.10.0)</summary>
        public static ModRaceMarkerResult Check(ModRaceMarkerKind kind, Vector3 position)
        {
            if (!Net.IsAuthority) return ModRaceMarkerResult.NotAuthority;
            if (WorldEvents.Unloading || !ModWorld.IsPlayable) return ModRaceMarkerResult.NoWorld;
            if (broken) return ModRaceMarkerResult.Unavailable;
            if (NotHere.Contains(kind) || !RaceMarkerGame.Known(kind)) return ModRaceMarkerResult.Unavailable;
            if (All.Count >= RaceMarkerRules.Most) return ModRaceMarkerResult.TooMany;
            if (RaceMarkerRules.NeedsArea && areaAt(position) == null) return ModRaceMarkerResult.AreaNotLoaded;
            return ModRaceMarkerResult.Done;
        }

        /// <summary>
        /// A marker at position: a column's bottom middle, a ring's middle. rotation counts for a ring only: one goes through it
        /// along its z. look counts for a column only: a ring is always green, and everybody sees it. Null when there's none, and
        /// why says the reason. The game needs a moment to make it: see <see cref="ModRaceMarker.IsReady"/>.
        /// A position that isn't made of numbers throws ArgumentException. (0.10.0)
        /// </summary>
        public static ModRaceMarker Add(PluginBase mod, ModRaceMarkerKind kind, Vector3 position, out ModRaceMarkerResult why,
            Quaternion? rotation = null, ModRaceMarkerLook look = ModRaceMarkerLook.Green)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (!RaceMarkerRules.Defined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (!RaceMarkerRules.Defined(look)) throw new ArgumentOutOfRangeException(nameof(look));
            if (!RaceMarkerRules.Finite(position.x, position.y, position.z)) throw new ArgumentException("The position isn't a place.", nameof(position));
            why = Check(kind, position);
            if (why != ModRaceMarkerResult.Done)
            {
                if (Warned.Add((mod, why))) warn?.Invoke(RaceMarkerRules.Refusal(kind, nameOf(mod), why, Holders()));
                return null;
            }
            var turn = Quaternion.identity;
            if (kind == ModRaceMarkerKind.Ring && rotation is Quaternion given)
            {
                float x = given.x, y = given.y, z = given.z, w = given.w;
                if (RaceMarkerRules.Normalise(ref x, ref y, ref z, ref w)) turn = new Quaternion(x, y, z, w);
            }
            var marker = new ModRaceMarker(mod, ++lastNumber, kind, position, turn,
                kind == ModRaceMarkerKind.Ring ? ModRaceMarkerLook.Green : look);
            All.Add(marker);
            ByNumber.Add(marker.Number, marker);
            dirty = true;
            return marker;
        }

        private static List<KeyValuePair<string, int>> Holders() =>
            All.GroupBy(m => nameOf(m.Mod)).Select(g => new KeyValuePair<string, int>(g.Key, g.Count())).OrderByDescending(p => p.Value).ToList();

        /// <summary>The reason in a few plain words, for a log or a script: "too many at once". Null for Done. (0.10.0)</summary>
        public static string Words(ModRaceMarkerResult why) => RaceMarkerRules.Words(why);

        /// <summary>A look changed.</summary>
        internal static void Changed() => dirty = true;

        /// <summary>Each frame.</summary>
        internal static void Tick()
        {
            if (All.Count == 0 || broken) return;
            try { Work(); }
            catch (Exception e)
            {
                broken = true;
                error?.Invoke("Stopped until the next world after an error: " + e);
                // Those that stand stay, and Remove still works; the waiting ones would never be made.
                foreach (var marker in All.ToArray())
                    if (marker.Object is null) End(marker, ModRaceMarkerResult.Failed);
            }
        }

        private static void Work()
        {
            if (!Net.IsAuthority)
            {
                foreach (var marker in All.ToArray()) End(marker, ModRaceMarkerResult.NotAuthority);
                return;
            }
            float now = Time.realtimeSinceStartup;
            bool second = now >= nextSecond;
            if (second)
            {
                nextSecond = now + 1f;
                Unloaded();
            }
            bool pass = dirty || now >= nextSend;
            if (pass) Lost(now);
            if (second) Again();
            Make(now);
            if (pass || dirty)
            {
                nextSend = now + RaceMarkerRules.Pass;
                dirty = false;
                Send(now);
            }
            if (second) Jobs();
        }

        // The markers of a plugin that's been destroyed (a tool that reloads plugins). Nobody is left to tell.
        private static void Unloaded()
        {
            for (int i = All.Count - 1; i >= 0; i--)
                if ((object)All[i].Mod is UnityEngine.Object o && !o) Take(All[i], ModRaceMarkerResult.Done);
        }

        // An object that has gone by itself.
        private static void Lost(float now)
        {
            // Backwards by index, so nothing is copied each pass. A Gone listener may remove others.
            for (int i = All.Count - 1; i >= 0; i--)
            {
                if (i >= All.Count) continue;
                var marker = All[i];
                if (!marker.IsValid || marker.Object is null || RaceMarkerGame.Alive(marker.Object)) continue;   // "is": a destroyed one is == null
                Drop(marker);
                marker.Queued = false;
                // With its square: the area is gone too. With the area there, something else takes it, again and again perhaps.
                if (areaAt(marker.Position) == null) continue;
                marker.Losses.RemoveAll(at => now - at > 60f);
                marker.Losses.Add(now);
                if (marker.Losses.Count < 3) continue;
                error?.Invoke($"A {RaceMarkerRules.Name(marker.Kind)} for {nameOf(marker.Mod)} was taken away 3 times within a minute; it isn't made again");
                End(marker, ModRaceMarkerResult.Failed);
            }
        }

        // The marker has no object any more.
        private static void Drop(ModRaceMarker marker)
        {
            if (marker.Object is null) return;
            marker.Object = null;
            if (marker.Kind == ModRaceMarkerKind.Column) columns--;
            dirty = true;
        }

        private static void Again()
        {
            // "is": one that's destroyed and not yet seen by Lost isn't queued before Lost has let go of it.
            foreach (var marker in All)
                if (marker != making && marker.Object is null && !marker.Queued && areaAt(marker.Position) != null) marker.Queued = true;
        }

        private static void Make(float now)
        {
            if (making != null)
            {
                if (now - makingSince > RaceMarkerRules.MakeWait) SpawnFailed(making, "the game didn't answer");
                return;
            }
            var next = All.Find(m => m.Queued);
            if (next == null) return;
            bool? box = RaceMarkerGame.Measured(next.Kind);
            if (box == null) return;
            if (box == false)
            {
                error?.Invoke($"This game version's {RaceMarkerRules.Name(next.Kind)} can't be read");
                GiveUp(next.Kind);
                return;
            }
            Spawn(next, now);
        }

        // A kind that can't be made here: no more of it until the next world, and those waiting end.
        private static void GiveUp(ModRaceMarkerKind kind)
        {
            NotHere.Add(kind);
            foreach (var one in All.Where(m => m.Queued && m.Kind == kind).ToArray()) End(one, ModRaceMarkerResult.Failed);
        }

        // Its own method: the closure is only made when there's a marker to make.
        private static void Spawn(ModRaceMarker marker, float now)
        {
            marker.Queued = false;
            making = marker;
            makingSince = now;
            int made = world, attempt = ++marker.Attempt;
            try
            {
                RaceMarkerGame.Spawn(marker.Kind, marker.Position, marker.Rotation, nb => Made(marker, made, attempt, nb));
            }
            catch (Exception e)
            {
                SpawnFailed(marker, e.ToString());
            }
        }

        private static void Made(ModRaceMarker marker, int madeIn, int attempt, HawkNetworkBehaviour nb)
        {
            if (madeIn != world || WorldEvents.Unloading || !marker.IsValid || attempt != marker.Attempt || making != marker)
            {
                RaceMarkerGame.Destroy(nb);
                return;
            }
            if (nb == null)
            {
                SpawnFailed(marker, "the game gave no object");
                return;
            }
            making = null;
            FailedSpawns.Remove(marker.Kind);
            marker.Object = nb;
            marker.ObjectNumber = ++lastObject;
            if (marker.Kind == ModRaceMarkerKind.Column) columns++;
            dirty = true;
        }

        private static void SpawnFailed(ModRaceMarker marker, string what)
        {
            var kind = marker.Kind;
            FailedSpawns.TryGetValue(kind, out int before);
            FailedSpawns[kind] = before + 1;
            bool over = before + 1 >= RaceMarkerRules.MostFailed;
            // Before the listener hears of it: one that adds again gets Unavailable.
            if (over) NotHere.Add(kind);
            Fail(marker, what);
            if (over) GiveUp(kind);
        }

        private static void Fail(ModRaceMarker marker, string what)
        {
            error?.Invoke($"A {RaceMarkerRules.Name(marker.Kind)} for {nameOf(marker.Mod)} couldn't be made: {what}");
            End(marker, ModRaceMarkerResult.Failed);
        }

        private static void Send(float now)
        {
            if (columns == 0) return;
            foreach (var marker in All) marker.ForgetLeft();
            Here.Clear();
            foreach (var player in Net.Players)
                if (player.Position != null) Here.Add(player);
            Wanted.Clear();
            foreach (var marker in All)
            {
                if (marker.Object is null || marker.Kind == ModRaceMarkerKind.Ring) continue;
                foreach (var player in Here)
                    Wanted.Add(new RaceMarkerRules.Wanted(marker.Number, marker.ObjectNumber, player.NetworkId, player.IsLocal, marker.LookFor(player)));
            }
            Sends.Due(now, Wanted, Due);
            if (Due.Count == RaceMarkerRules.MostSends) dirty = true;   // more may be waiting: the next frame
            foreach (var due in Due)
            {
                if (!ByNumber.TryGetValue(due.Marker, out var marker)) continue;
                var player = Here.Find(p => p.NetworkId == due.Player);
                if (RaceMarkerGame.Show(marker.Object, player, RaceMarkerRules.Nodes(due.Look)) || player.IsLocal || warnedShow) continue;
                warnedShow = true;
                warn?.Invoke("A light column couldn't be shown to a player who joined (said once)");
            }
        }

        private static void Jobs()
        {
            foreach (var marker in All.ToArray())
            {
                if (!marker.IsValid || marker.Object == null || !RaceMarkerGame.JobStarted(marker.Object)) continue;
                Fail(marker, "the game started a job on it");
            }
        }

        // It leaves the list, and its object the world when this PC is the host.
        internal static void Take(ModRaceMarker marker, ModRaceMarkerResult why)
        {
            All.Remove(marker);
            ByNumber.Remove(marker.Number);
            marker.Ended(why);
            if (making == marker) making = null;
            var nb = marker.Object;
            Drop(marker);
            marker.Queued = false;
            dirty = true;
            if (nb == null || !Net.IsAuthority) return;
            try { RaceMarkerGame.Destroy(nb); }
            catch (Exception e) { error?.Invoke($"Removing a {RaceMarkerRules.Name(marker.Kind)} for {nameOf(marker.Mod)} failed: {e}"); }
        }

        private static void End(ModRaceMarker marker, ModRaceMarkerResult why)
        {
            if (!marker.IsValid) return;
            Take(marker, why);
            marker.TellGone(e => error?.Invoke($"{nameOf(marker.Mod)}: a listener of a race marker's Gone failed: {e}"));
        }
    }

    /// <summary>One of the game's race markers, from <see cref="ModRaceMarkers.Add"/>. Main thread. (0.10.0)</summary>
    public sealed class ModRaceMarker
    {
        private readonly Dictionary<uint, (ModPlayer Player, ModRaceMarkerLook Look)> own =
            new Dictionary<uint, (ModPlayer, ModRaceMarkerLook)>();
        private bool valid = true;

        internal readonly int Number;
        internal readonly List<float> Losses = new List<float>();
        internal HawkNetworkBehaviour Object;
        internal int ObjectNumber, Attempt;
        internal bool Queued = true;

        internal ModRaceMarker(PluginBase mod, int number, ModRaceMarkerKind kind, Vector3 position, Quaternion rotation, ModRaceMarkerLook look)
        {
            Mod = mod;
            Number = number;
            Kind = kind;
            Position = position;
            Rotation = rotation;
            Look = look;
        }

        /// <summary>The mod that added it. (0.10.0)</summary>
        public PluginBase Mod { get; }

        /// <summary>A column or a ring. (0.10.0)</summary>
        public ModRaceMarkerKind Kind { get; }

        /// <summary>As given to <see cref="ModRaceMarkers.Add"/>: a column's bottom middle, a ring's middle. (0.10.0)</summary>
        public Vector3 Position { get; }

        /// <summary>A ring's turn, made one long; identity for a column. (0.10.0)</summary>
        public Quaternion Rotation { get; }

        /// <summary>False after Remove, when the world closed, and when the game couldn't make it (<see cref="Why"/>). (0.10.0)</summary>
        public bool IsValid => valid;

        /// <summary>
        /// It stands in the world now. False while the game makes it. Should the game take it away together with its part of the
        /// map, it's false until that part is loaded again (ModWorld.AreaAt); then it's made again by itself with every look it
        /// had, also those set meanwhile. Nothing to do for the mod. (0.10.0)
        /// </summary>
        public bool IsReady => valid && Object != null && RaceMarkerGame.Alive(Object);

        /// <summary>Done while it's valid or was removed by the mod. Ended by itself: NoWorld, Failed, or NotAuthority when this PC stopped being the host. (0.10.0)</summary>
        public ModRaceMarkerResult Why { get; private set; }

        /// <summary>What everybody sees who has no look of their own, players who join later too. A ring is always Green. (0.10.0)</summary>
        public ModRaceMarkerLook Look { get; private set; }

        /// <summary>For everybody without a look of their own. False: a ring, or not valid. (0.10.0)</summary>
        public bool SetLook(ModRaceMarkerLook look)
        {
            if (!RaceMarkerRules.Defined(look)) throw new ArgumentOutOfRangeException(nameof(look));
            if (!valid || Kind == ModRaceMarkerKind.Ring) return false;
            if (Look == look) return true;
            Look = look;
            ModRaceMarkers.Changed();
            return true;
        }

        /// <summary>For one player; null: they see <see cref="Look"/> again. Forgotten when they leave. False: a ring, not valid, or the player has left. (0.10.0)</summary>
        public bool SetLook(ModPlayer player, ModRaceMarkerLook? look)
        {
            if (look is ModRaceMarkerLook asked && !RaceMarkerRules.Defined(asked)) throw new ArgumentOutOfRangeException(nameof(look));
            if (!valid || Kind == ModRaceMarkerKind.Ring || player == null || !player.IsValid) return false;
            if (look is ModRaceMarkerLook mine)
            {
                if (own.TryGetValue(player.NetworkId, out var was) && was.Look == mine) return true;
                own[player.NetworkId] = (player, mine);
            }
            else if (!own.Remove(player.NetworkId)) return true;
            ModRaceMarkers.Changed();
            return true;
        }

        /// <summary>What that player sees: their own look, or <see cref="Look"/>. (0.10.0)</summary>
        public ModRaceMarkerLook LookFor(ModPlayer player) =>
            player != null && own.TryGetValue(player.NetworkId, out var mine) ? mine.Look : Look;

        /// <summary>Takes it away. Nothing when it's gone already. (0.10.0)</summary>
        public void Remove()
        {
            if (valid) ModRaceMarkers.Take(this, ModRaceMarkerResult.Done);
        }

        /// <summary>It ended by itself, and <see cref="Why"/> says the reason. Not after Remove, and not while it's made again. (0.10.0)</summary>
        public event Action<ModRaceMarker> Gone;

        internal void Ended(ModRaceMarkerResult why)
        {
            valid = false;
            Why = why;
        }

        internal void ForgetLeft()
        {
            List<uint> left = null;
            foreach (var pair in own)
                if (!pair.Value.Player.IsValid) (left ??= new List<uint>()).Add(pair.Key);
            if (left != null)
                foreach (var id in left) own.Remove(id);
        }

        internal void TellGone(Action<Exception> failed)
        {
            if (Gone == null) return;
            foreach (Action<ModRaceMarker> listener in Gone.GetInvocationList())
                try { listener(this); }
                catch (Exception e) { failed(e); }
        }
    }
}
