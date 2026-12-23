// The claim registry, without Unity or game types: the offline tests compile this file. PhysicsFeature is its Unity side.
using System.Collections.Generic;
using System.Linq;

namespace ModdingToolkit
{
    internal sealed class ClaimBook<TBody> where TBody : class
    {
        internal struct Pose { internal float px, py, pz, qx, qy, qz, qw, vx, vy, vz, ax, ay, az; }

        internal sealed class Entry
        {
            internal int Key;
            internal TBody Body;
            internal object Player;
            internal readonly List<Claim> Open = new List<Claim>();   // oldest first; an ended entry keeps them, closed
            internal Pose Last;
            internal float OpenedAt;
        }

        internal sealed class Claim
        {
            internal Entry Entry;
            internal object Mod;
            internal string Reason;
            internal long Seq;
            internal bool Open;
        }

        private readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        private long seq;

        internal int Count { get; private set; }
        internal int BodyCount => entries.Count;

        internal Claim Open(int key, TBody body, object player, object mod, string reason, Pose now, out bool first)
        {
            first = !entries.TryGetValue(key, out var e);
            if (first) entries[key] = e = new Entry { Key = key, Body = body, Last = now };
            if (player != null) e.Player = player;
            var c = new Claim { Entry = e, Mod = mod, Reason = reason, Seq = ++seq, Open = true };
            e.Open.Add(c);
            Count++;
            return c;
        }

        /// <summary>False if already closed; <paramref name="emptied"/> is the entry when this was its last claim.</summary>
        internal bool Close(Claim c, out Entry emptied)
        {
            emptied = null;
            if (c == null || !c.Open) return false;
            c.Open = false;
            Count--;
            c.Entry.Open.Remove(c);
            if (c.Entry.Open.Count == 0) { entries.Remove(c.Entry.Key); emptied = c.Entry; }
            return true;
        }

        /// <summary>The oldest open claim on the body, or null.</summary>
        internal Claim Oldest(int key) => entries.TryGetValue(key, out var e) ? e.Open[0] : null;

        /// <summary>Closes every claim of one body (destroyed, or its player left); null if it has none.</summary>
        internal Entry End(int key)
        {
            if (!entries.TryGetValue(key, out var e)) return null;
            entries.Remove(key);
            CloseAll(e);
            return e;
        }

        /// <summary>World unload: every entry, oldest first, all claims closed.</summary>
        internal List<Entry> EndAll()
        {
            var all = Entries.ToList();
            entries.Clear();
            foreach (var e in all) CloseAll(e);
            return all;
        }

        /// <summary>Oldest first.</summary>
        internal IEnumerable<Entry> Entries => entries.Values.OrderBy(e => e.Open[0].Seq);

        /// <summary>Unordered and allocation-free, for the per-step check; don't change the book while iterating.</summary>
        internal Dictionary<int, Entry>.ValueCollection Values => entries.Values;

        private void CloseAll(Entry e)
        {
            foreach (var c in e.Open) { c.Open = false; Count--; }
        }
    }
}
