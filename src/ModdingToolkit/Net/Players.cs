using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Maps a game PlayerController to its ModPlayer, cached per controller. No game types here; GameNet reads the
    /// controller. Other features call <see cref="For"/>.
    /// </summary>
    internal static class Players
    {
        private static readonly Dictionary<int, ModPlayer> Cache = new Dictionary<int, ModPlayer>();
        private static float nextPrune;

        /// <summary>The ModPlayer of a PlayerController (passed as object), or null for null or a destroyed controller.</summary>
        internal static ModPlayer For(object controller)
        {
            var uo = controller as UnityEngine.Object;
            if (controller == null || uo == null) return null;
            var d = GameNet.Describe(controller);
            int index = d.IsLocal ? GameNet.LocalIndexOf(controller) : -1;
            int key = uo.GetInstanceID();
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var p) && p.ConnectionId == d.ConnectionId && p.LocalPlayerId == d.LocalPlayerId
                    && p.IsLocal == d.IsLocal && p.LocalIndex == index && p.Name == (d.Name ?? ""))
                    return p;
                p = new ModPlayer(controller, index, d.IsLocal, d.ConnectionId, d.LocalPlayerId, d.Name);
                Cache[key] = p;
                return p;
            }
        }

        /// <summary>Drops entries of destroyed controllers. Cheap; called from the network poll.</summary>
        internal static void Prune()
        {
            if (Time.realtimeSinceStartup < nextPrune) return;
            nextPrune = Time.realtimeSinceStartup + 10f;
            lock (Cache)
            {
                List<int> dead = null;
                foreach (var kv in Cache) if (!kv.Value.IsValid) (dead ?? (dead = new List<int>())).Add(kv.Key);
                if (dead != null) foreach (var k in dead) Cache.Remove(k);
            }
        }

        internal static IReadOnlyList<ModPlayer> Read(bool localOnly)
        {
            var data = GameNet.ReadPlayers(localOnly);
            var list = new List<ModPlayer>(data.Count);
            foreach (var d in data) { var p = For(d.Controller); if (p != null) list.Add(p); }
            if (localOnly) list.Sort((a, b) => a.LocalIndex.CompareTo(b.LocalIndex));
            return list.ToArray();
        }
    }
}
