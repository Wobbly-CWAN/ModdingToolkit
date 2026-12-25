// One stage's registrations in run order. No Unity types: the offline tests compile this file.
using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    internal sealed class StageEntry
    {
        internal object Hook;
        internal string Guid;
        internal string[] Before, After;
        internal int Order;
        internal long Seq;
    }

    internal static class StageList
    {
        /// <summary>The entries in run order; <paramref name="cycle"/> is the GUIDs left in a cycle (empty if none).</summary>
        internal static StageEntry[] Sort(IReadOnlyList<StageEntry> entries, ICollection<string> installedGuids, out string[] cycle)
        {
            int n = entries.Count;
            var installed = new HashSet<string>(installedGuids ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var next = new List<int>[n];
            var waiting = new int[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++) next[i] = new List<int>();
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                {
                    var ea = entries[a];
                    var eb = entries[b];
                    if (a == b || string.Equals(ea.Guid, eb.Guid, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Names(ea.Before, eb.Guid, installed) || Names(eb.After, ea.Guid, installed))
                    {
                        next[a].Add(b);
                        waiting[b]++;
                    }
                }

            var result = new StageEntry[n];
            var inCycle = new List<string>();
            bool broken = false;
            for (int count = 0; count < n; count++)
            {
                int best = -1;
                for (int i = 0; i < n; i++)
                    if (!done[i] && (broken || waiting[i] == 0) && (best < 0 || Earlier(entries[i], entries[best]))) best = i;
                if (best < 0)
                {
                    // A loop: drop the edges among what is left and go on by Order.
                    broken = true;
                    for (int i = 0; i < n; i++)
                        if (!done[i] && !inCycle.Contains(entries[i].Guid)) inCycle.Add(entries[i].Guid);
                    count--;
                    continue;
                }
                done[best] = true;
                result[count] = entries[best];
                foreach (var i in next[best]) waiting[i]--;
            }
            cycle = inCycle.ToArray();
            return result;
        }

        private static bool Names(string[] list, string guid, HashSet<string> installed)
        {
            if (list == null || guid == null || !installed.Contains(guid)) return false;
            foreach (var g in list)
                if (string.Equals(g, guid, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool Earlier(StageEntry a, StageEntry b) => a.Order != b.Order ? a.Order < b.Order : a.Seq < b.Seq;
    }
}
