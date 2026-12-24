// The shapes of platform IDs. No Unity or game types: the offline tests compile this file.
using System;
using System.Globalization;
using System.Net;

namespace ModdingToolkit
{
    internal static class IdentityRules
    {
        private const ulong SteamBase = 76561197960265728UL;   // the individual-account base

        internal static bool IsSteamId(string s)
        {
            if (s == null || s.Length != 17) return false;
            foreach (var c in s) if (c < '0' || c > '9') return false;
            return ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v >= SteamBase;
        }

        internal static bool IsEpicId(string s)
        {
            if (s == null || s.Length != 32) return false;
            foreach (var c in s) if (!IsHex(c)) return false;
            return true;
        }

        private static bool IsHex(char c) => c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F';

        /// <summary>An IPv4-mapped IPv6 address as IPv4; no port, no scope.</summary>
        internal static string Address(IPAddress a)
        {
            if (a == null) return null;
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            var s = a.ToString();
            int scope = s.IndexOf('%');
            return scope < 0 ? s : s.Substring(0, scope);
        }

        internal static ModPlatformId From(ModPlatform platform, string id)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(id)) return default;
                var s = id.Trim();
                switch (platform)
                {
                    case ModPlatform.Steam: return IsSteamId(s) ? new ModPlatformId(platform, s) : default;
                    case ModPlatform.Epic: return IsEpicId(s) ? new ModPlatformId(platform, s) : default;
                    case ModPlatform.DirectIp:
                        var ip = ParseIp(s);
                        return ip == null ? default : new ModPlatformId(platform, ip);
                    default: return default;
                }
            }
            catch { return default; }
        }

        // Strict before IPAddress.TryParse, which reads "1" and "10.1" as addresses, takes hex and octal parts, and differs
        // between runtimes.
        private static string ParseIp(string s)
        {
            int scope = s.IndexOf('%');
            if (scope >= 0) s = s.Substring(0, scope);
            if (s.IndexOf(':') < 0)
            {
                if (!IsPlainIPv4(s)) return null;
            }
            else
            {
                int colons = 0;
                foreach (var c in s)
                {
                    if (c == ':') colons++;
                    else if (!IsHex(c) && c != '.') return null;
                }
                if (colons < 2) return null;
            }
            return IPAddress.TryParse(s, out var a) ? Address(a) : null;
        }

        private static bool IsPlainIPv4(string s)
        {
            var parts = s.Split('.');
            if (parts.Length != 4) return false;
            foreach (var p in parts)
            {
                if (p.Length < 1 || p.Length > 3) return false;
                if (p.Length > 1 && p[0] == '0') return false;
                int v = 0;
                foreach (var c in p)
                {
                    if (c < '0' || c > '9') return false;
                    v = v * 10 + (c - '0');
                }
                if (v > 255) return false;
            }
            return true;
        }

        internal static bool TryParseKey(string key, out ModPlatformId id)
        {
            id = default;
            if (key == null) return false;
            int colon = key.IndexOf(':');
            if (colon < 0) return false;
            var name = key.Substring(0, colon);
            ModPlatform p;
            if (string.Equals(name, "Steam", StringComparison.OrdinalIgnoreCase)) p = ModPlatform.Steam;
            else if (string.Equals(name, "Epic", StringComparison.OrdinalIgnoreCase)) p = ModPlatform.Epic;
            else if (string.Equals(name, "DirectIp", StringComparison.OrdinalIgnoreCase)) p = ModPlatform.DirectIp;
            else return false;
            id = From(p, key.Substring(colon + 1));
            return id.Known;
        }

        internal static string Key(ModPlatform platform, string id) => new ModPlatformId(platform, id).Key;

        internal static string Describe(ModPlatform platform)
        {
            switch (platform)
            {
                case ModPlatform.Steam: return "Steam ID";
                case ModPlatform.Epic: return "Epic ID";
                case ModPlatform.DirectIp: return "IP address";
                default: return "unknown";
            }
        }
    }
}
