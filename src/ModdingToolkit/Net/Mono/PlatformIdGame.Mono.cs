// Steam build: the ID a connection carries, and this PC's own account. Net/Il2Cpp/PlatformIdGame.Il2Cpp.cs has the same members.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Reflection;
using HarmonyLib;
using HawkNetworking;

// Steam-only file: real private fields.
#pragma warning disable CWAN005, CWAN006

namespace ModdingToolkit
{
    internal static class PlatformIdGame
    {
        // One reader per connection type.
        private static readonly Dictionary<Type, Func<object, ModPlatformId>> Readers = new Dictionary<Type, Func<object, ModPlatformId>>();
        private static bool steamMissing, epicMissing;

        /// <summary><paramref name="none"/>: this kind of connection carries no platform ID.</summary>
        internal static ModPlatformId Read(object connection, out bool none)
        {
            var type = connection.GetType();
            none = type == typeof(HawkConnection);
            if (!Readers.TryGetValue(type, out var read)) Readers[type] = read = Reader(type);
            return read(connection);
        }

        private static Func<object, ModPlatformId> Reader(Type type)
        {
            var steam = GameMembers.Field(type, "steamId");
            if (steam != null)
                return c =>
                {
                    var id = steam.GetValue(c);
                    var text = Convert.ToString(id?.GetType().GetField("Value")?.GetValue(id), CultureInfo.InvariantCulture);
                    return IdentityRules.From(ModPlatform.Steam, text);
                };
            var epic = GameMembers.Field(type, "remoteUserId");
            if (epic != null) return c => IdentityRules.From(ModPlatform.Epic, epic.GetValue(c)?.ToString());
            var peer = GameMembers.Field(type, "Peer");
            if (peer != null)
                return c =>
                {
                    var p = peer.GetValue(c);
                    var end = p?.GetType().GetProperty("EndPoint")?.GetValue(p, null) as IPEndPoint;
                    return end == null ? default : IdentityRules.From(ModPlatform.DirectIp, IdentityRules.Address(end.Address));
                };
            // A plain HawkConnection is the host's own stand-in.
            if (type != typeof(HawkConnection))
                PlayerIdentity.Warn("type:" + type.Name, "a " + type.Name + " carries no platform ID this toolkit knows; such players read Unknown");
            return c => default;
        }

        internal static ModPlatformId OwnSteam()
        {
            var client = AccessTools.TypeByName("Steamworks.SteamClient");
            var valid = client?.GetProperty("IsValid", BindingFlags.Public | BindingFlags.Static);
            var mine = client?.GetProperty("SteamId", BindingFlags.Public | BindingFlags.Static);
            if (valid == null || mine == null)
            {
                if (!steamMissing) { steamMissing = true; ModdingToolkitPlugin.LogSource?.LogInfo("[players] no Steam client here, so this PC's Steam ID reads unknown."); }
                return default;
            }
            if (!(valid.GetValue(null, null) is bool b && b)) return default;
            var id = mine.GetValue(null, null);
            var text = Convert.ToString(id?.GetType().GetField("Value")?.GetValue(id), CultureInfo.InvariantCulture);
            return IdentityRules.From(ModPlatform.Steam, text);
        }

        internal static ModPlatformId OwnEpic()
        {
            var eos = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "EOS");
            var users = eos?.GetType("EOSUserInterface");
            var local = users?.GetProperty("LocalUser", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (local == null)
            {
                if (!epicMissing) { epicMissing = true; ModdingToolkitPlugin.LogSource?.LogInfo("[players] no EOS user interface here, so this PC's Epic ID reads unknown."); }
                return default;
            }
            var user = local.GetValue(null, null);
            var product = user?.GetType().GetProperty("ProductId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(user, null);
            return IdentityRules.From(ModPlatform.Epic, product?.ToString());
        }
    }
}
