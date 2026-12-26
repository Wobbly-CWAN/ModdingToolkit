using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HawkNetworking;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The reads behind <see cref="ModPlayer.PlatformId"/>, <see cref="ModPlayer.Platform"/>,
    /// <see cref="ModPlayer.ReportedPlatform"/> and <see cref="Net.PlatformIdOf"/>. Every entry point tests
    /// <see cref="NetFeature.OnMain"/> first, before any Unity object: an unattached thread touching one crashes Game Pass.
    /// Nothing here ever logs an ID.
    /// </summary>
    internal static class PlayerIdentity
    {
        private const float OwnRetry = 1f;   // seconds between reads of the own account while it's unknown

        private struct Entry { internal object Connection; internal ModPlatformId Id; }

        private static readonly Dictionary<int, Entry> Cache = new Dictionary<int, Entry>();
        private static readonly HashSet<string> Warned = new HashSet<string>();
        private static ModPlatformId own;
        private static float ownReadAt = -1f;
        private static bool hooked, reportedOff;

        internal static void Warn(string kind, string message)
        {
            if (Warned.Add(kind)) ModdingToolkitPlugin.LogSource?.LogWarning("[players] " + message);
        }

        private static void Hook()
        {
            if (hooked) return;
            hooked = true;
            NetFeature.SessionChanged += () => { Cache.Clear(); own = default; ownReadAt = -1f; };
            NetFeature.PeerLeft += peer => Cache.Remove(unchecked((int)peer.ConnectionId));
        }

        internal static ModPlatformId Of(ModPlayer p)
        {
            if (!NetFeature.OnMain) return default;
            try
            {
                if (p == null || !p.IsValid) return default;
                Hook();
                if (p.IsLocal) return Own();
                if (!Net.IsAuthority || Net.IsOffline) return default;   // an online client can't tell who owns what
                return OfConnection(RpcHook.Connection(p.ConnectionId));
            }
            catch (Exception e)
            {
                Warn("identity", "a player's platform ID couldn't be read (later failures aren't logged): " + e.GetType().Name + ": " + e.Message);
                return default;
            }
        }

        internal static ModPlatformId OfConnection(object connection)
        {
            TryOfConnection(connection, out var id);
            return id;
        }

        /// <summary>False, with Unknown, when the ID couldn't be found out; true with Unknown when this kind of connection has none.</summary>
        internal static bool TryOfConnection(object connection, out ModPlatformId id)
        {
            id = default;
            if (!NetFeature.OnMain) return false;
            try
            {
                var c = ModInterop.As<HawkConnection>(connection);
                if (c == null) return false;
                Hook();
                if (c.Me) { id = Own(); return id.Known; }
                if (Net.IsOnlineClient && !c.IsHost) return false;
                int key = unchecked((int)c.Id);
                if (Cache.TryGetValue(key, out var hit) && ReferenceEquals(hit.Connection, connection)) { id = hit.Id; return true; }
                id = PlatformIdGame.Read(c, out bool none);
                if (id.Known) Cache[key] = new Entry { Connection = connection, Id = id };
                return id.Known || none;
            }
            catch (Exception e)
            {
                // Type and message only: an EOS connection's text holds both IDs.
                Warn("connection", "a connection's platform ID couldn't be read (" + connection?.GetType().Name + "): " + e.GetType().Name + ": " + e.Message);
                id = default;
                return false;
            }
        }

        /// <summary>This machine's own signed-in account.</summary>
        private static ModPlatformId Own()
        {
            if (!NetFeature.OnMain) return default;
            if (own.Known) return own;
            float now = Time.realtimeSinceStartup;
            if (ownReadAt >= 0f && now - ownReadAt < OwnRetry) return default;
            ownReadAt = now;
            try { own = GameInfo.UsesEosTransport ? PlatformIdGame.OwnEpic() : PlatformIdGame.OwnSteam(); }
            catch (Exception e)
            {
                Warn("own", "this PC's account couldn't be read: " + e.GetType().Name + ": " + e.Message);
            }
            return own;
        }

        internal static string Reported(ModPlayer p)
        {
            if (!NetFeature.OnMain) return "";
            if (reportedOff || p == null || !p.IsValid) return "";
            try { return PlayerIdentityGame.PlatformName(p.GameController); }
            catch (Exception e) when (e is TypeLoadException || e is MissingMethodException)
            {
                reportedOff = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("[players] this game version doesn't tell platforms; ReportedPlatform reads \"\".");
                return "";
            }
            catch (Exception e)
            {
                Warn("reported", "a player's reported platform couldn't be read (later failures aren't logged): " + e.GetType().Name + ": " + e.Message);
                return "";
            }
        }
    }
}
