using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Maps a game PlayerController to its ModPlayer, cached per controller. No game types here; GameNet reads the
    /// controller. Other features call <see cref="For"/>, which never throws.
    /// </summary>
    internal static class Players
    {
        private static readonly Dictionary<int, ModPlayer> Cache = new Dictionary<int, ModPlayer>();
        private static float nextPrune;
        private static bool warned;

        /// <summary>
        /// The ModPlayer of a PlayerController (passed as object). Null for null, a destroyed controller, one the game
        /// hasn't put on the network yet (it has no network id, so nothing is cached and the next call tries again),
        /// and on any failure. Never throws.
        /// </summary>
        internal static ModPlayer For(object controller)
        {
            try
            {
                var uo = controller as UnityEngine.Object;
                if (controller == null || uo == null) return null;
                var d = GameNet.Describe(controller);
                if (!d.HasNetworkId) return null;
                int index = d.IsLocal ? GameNet.LocalIndexOf(controller) : -1;
                int key = uo.GetInstanceID();
                ModPlayer p;
                lock (Cache)
                {
                    bool same = Cache.TryGetValue(key, out p) && p.NetworkId == d.NetworkId && p.ConnectionId == d.ConnectionId && p.HasConnection == d.HasConnection && p.LocalPlayerId == d.LocalPlayerId
                        && p.IsLocal == d.IsLocal && p.LocalIndex == index && p.Name == (d.Name ?? "");
                    if (!same)
                    {
                        p = new ModPlayer(controller, d.NetworkId, index, d.IsLocal, d.ConnectionId, d.LocalPlayerId, d.Name, d.HasConnection);
                        Cache[key] = p;
                    }
                }
                PlayerReads.Watch(controller);   // outside the lock: it subscribes to game events, once per controller
                return p;
            }
            catch (Exception e)
            {
                if (!warned) { warned = true; NetFeature.LogError("reading a player failed (logged once): " + e); }
                return null;
            }
        }

        /// <summary>The player whose PlayerController has that network id (see <see cref="ModPlayer.NetworkId"/>), or null. Never throws.</summary>
        internal static ModPlayer ByNetworkId(uint networkId)
        {
            if (!NetFeature.Ready) return null;
            try { return For(GameNet.FindController(networkId)); }
            catch (Exception) { return null; }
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
