using System;
using System.Collections.Generic;
using System.Globalization;

namespace ModdingToolkit
{
    /// <summary>
    /// The arguments of the direct-IP console commands (connect, host, transport). Plain C#, no Unity and no game:
    /// tests/NetLayerTests links this file and checks every rule offline.
    /// </summary>
    internal static class DirectIpArgs
    {
        /// <summary>UDP port when none is given: the one the two-PC runs used, and the desktop's firewall rule covers it.</summary>
        internal const int DefaultPort = 27015;
        /// <summary>Lowest port <c>host</c> accepts. Lower ones are reserved, and on Linux need root to bind.</summary>
        internal const int MinHostPort = 1024;
        internal const int MaxSlot = 5;

        internal const string ConnectUsage = "Use: connect <hostname or IP>[:port] [save slot 1-5]   (port 27015 when left out)";
        internal const string HostUsage = "Use: host [port] [save slot 1-5]   (port 27015 and the current save when left out)";
        internal const string TransportUsage = "Use: transport, transport steam or transport directip";

        /// <summary>
        /// connect's arguments: an endpoint ("10.0.0.45:27015", "myhost.duckdns.org:27015", "10.0.0.45"), then an optional save
        /// slot. "10.0.0.45 27015" (a space for the colon) is read as host and port when the second number can't be a slot.
        /// Null when they're fine, else what's wrong (one line, for the console).
        /// </summary>
        internal static string ParseConnect(IReadOnlyList<string> args, out string host, out bool isIp, out int port, out int? slot)
        {
            host = null; isIp = false; port = DefaultPort; slot = null;
            if (args == null || args.Count == 0) return "Give the host's address.";
            string err = ParseEndpoint(args[0], out host, out isIp, out int p, out bool portGiven);
            if (err != null) return err;
            if (portGiven) port = p;
            int next = 1;
            if (!portGiven && args.Count > 1 && IsNumber(args[1]) && !(args.Count == 2 && SlotLike(args[1])))
            {
                err = ParsePort(args[1], 1, out p);
                if (err != null) return err;
                port = p;
                next = 2;
            }
            if (args.Count > next)
            {
                err = ParseSlot(args[next], out int s);
                if (err != null) return err;
                slot = s;
                next++;
            }
            if (args.Count > next) return $"Too many arguments ('{args[next]}').";
            return null;
        }

        /// <summary>host's arguments: an optional port (1024-65535), then an optional save slot.</summary>
        internal static string ParseHost(IReadOnlyList<string> args, out int port, out int? slot)
        {
            port = DefaultPort; slot = null;
            int n = args?.Count ?? 0;
            if (n == 0) return null;
            string err = ParsePort(args[0], MinHostPort, out port);
            if (err != null) { port = DefaultPort; return err; }
            if (n > 1)
            {
                err = ParseSlot(args[1], out int s);
                if (err != null) return err;
                slot = s;
            }
            if (n > 2) return $"Too many arguments ('{args[2]}').";
            return null;
        }

        internal enum TransportWish { Show, Steam, Direct }

        internal static string ParseTransport(IReadOnlyList<string> args, out TransportWish wish)
        {
            wish = TransportWish.Show;
            int n = args?.Count ?? 0;
            if (n == 0) return null;
            if (n > 1) return $"Too many arguments ('{args[1]}').";
            switch (args[0].Trim().ToLowerInvariant())
            {
                case "steam": case "lobby": case "lobbies": wish = TransportWish.Steam; return null;
                case "directip": case "direct": case "ip": case "lite": wish = TransportWish.Direct; return null;
                default: return $"Unknown transport '{args[0]}'.";
            }
        }

        /// <summary>
        /// "host", "host:port", "a.b.c.d", "a.b.c.d:port". IPv6 is refused: the game's direct-IP path is only tried with IPv4,
        /// and an IPv6 literal needs brackets the console splits awkwardly.
        /// </summary>
        internal static string ParseEndpoint(string text, out string host, out bool isIp, out int port, out bool portGiven)
        {
            host = null; isIp = false; port = DefaultPort; portGiven = false;
            string s = (text ?? "").Trim();
            if (s.Length == 0) return "Give the host's address.";
            if (s.IndexOf("://", StringComparison.Ordinal) >= 0) return $"'{s}' looks like a web address; give just the hostname or IP and the port.";
            int colons = 0;
            foreach (char ch in s) if (ch == ':') colons++;
            if (s[0] == '[' || colons > 1)
                return "IPv6 addresses aren't supported: use an IPv4 address (like 192.168.1.20) or a hostname with an IPv4 address.";
            string h = s, p = null;
            if (colons == 1)
            {
                int i = s.IndexOf(':');
                h = s.Substring(0, i);
                p = s.Substring(i + 1);
                if (h.Length == 0) return "The address before ':' is missing.";
                if (p.Length == 0) return "The port after ':' is missing.";
            }
            if (p != null)
            {
                string err = ParsePort(p, 1, out port);
                if (err != null) return err;
                portGiven = true;
            }
            if (LooksNumeric(h))
            {
                if (!TryIPv4(h, out string ip)) return $"'{h}' isn't a valid IPv4 address (four numbers from 0 to 255, like 192.168.1.20).";
                string bad = UnusableIPv4(ip);
                if (bad != null) return bad;
                host = ip; isIp = true;
                return null;
            }
            if (h.EndsWith(".", StringComparison.Ordinal)) h = h.Substring(0, h.Length - 1);
            if (!IsHostname(h)) return $"'{h}' isn't a valid hostname (letters, digits, '-' and '.').";
            host = h.ToLowerInvariant();
            return null;
        }

        internal static string ParsePort(string text, int min, out int port)
        {
            port = 0;
            string s = (text ?? "").Trim();
            if (!IsNumber(s) || !int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
            {
                port = 0;
                return $"'{s}' isn't a port (a number from {min} to 65535).";
            }
            if (port < min)
            {
                string err = $"Port {port} is reserved: use one from {min} to 65535 ({DefaultPort} is the usual one).";
                port = 0;
                return err;
            }
            return null;
        }

        internal static string ParseSlot(string text, out int slot)
        {
            slot = 0;
            string s = (text ?? "").Trim();
            if (!IsNumber(s) || !int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out slot) || slot < 1 || slot > MaxSlot)
            {
                slot = 0;
                return $"'{s}' isn't a save slot (1 to {MaxSlot}).";
            }
            return null;
        }

        /// <summary>Four dot-separated numbers 0-255, written back without leading zeros ("010.0.0.1" is 10.0.0.1).</summary>
        internal static bool TryIPv4(string s, out string normalized)
        {
            normalized = null;
            var parts = (s ?? "").Split('.');
            if (parts.Length != 4) return false;
            var nums = new int[4];
            for (int i = 0; i < 4; i++)
            {
                if (parts[i].Length == 0 || parts[i].Length > 3 || !IsNumber(parts[i])) return false;
                nums[i] = int.Parse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture);
                if (nums[i] > 255) return false;
            }
            normalized = string.Join(".", nums[0], nums[1], nums[2], nums[3]);
            return true;
        }

        /// <summary>Why an IPv4 address can't be a game host (0.0.0.0, broadcast, multicast), or null.</summary>
        internal static string UnusableIPv4(string ip)
        {
            var parts = ip.Split('.');
            int a = int.Parse(parts[0], CultureInfo.InvariantCulture);
            if (ip == "0.0.0.0") return "0.0.0.0 means 'any address' and can't be joined: give the host PC's address.";
            if (ip == "255.255.255.255") return "255.255.255.255 is the broadcast address: give the host PC's address.";
            if (a >= 224 && a <= 239) return $"{ip} is a multicast address: give the host PC's address.";
            return null;
        }

        /// <summary>RFC 1123: labels of 1-63 letters, digits and '-', not starting or ending with '-'; 253 characters at most.</summary>
        internal static bool IsHostname(string h)
        {
            if (string.IsNullOrEmpty(h) || h.Length > 253) return false;
            foreach (var label in h.Split('.'))
            {
                if (label.Length == 0 || label.Length > 63 || label[0] == '-' || label[label.Length - 1] == '-') return false;
                foreach (char c in label)
                    if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-')) return false;
            }
            return true;
        }

        private static bool LooksNumeric(string h)
        {
            foreach (char c in h) if (!(c == '.' || (c >= '0' && c <= '9'))) return false;
            return h.Length > 0;
        }

        private static bool IsNumber(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return s.Length <= 9;
        }

        private static bool SlotLike(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v >= 1 && v <= MaxSlot;
    }
}
