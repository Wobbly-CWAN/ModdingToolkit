using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Facts about the running game. Nothing here exposes a game type.</summary>
    public static class GameInfo
    {
        // version.txt looks like: STANDALONEWINDOWS64_1.2.0.0-e212af2372d
        private static readonly Regex VersionLine =
            new Regex(@"^\s*(?<platform>[A-Za-z0-9]+)_(?<ver>\d+(?:\.\d+){1,3})-(?<hash>[0-9A-Fa-f]+)\s*$", RegexOptions.Compiled);

        private static bool _loaded;
        private static Version _version;
        private static string _hash;
        private static string _platform;
        private static BuildFlavour _flavour;

        /// <summary>
        /// Four-part game version (for example 1.2.0.0), or null when it can't be read. Steam builds have it in version.txt;
        /// Game Pass has no such file, so there it's the game's own version string (Application.version).
        /// </summary>
        public static Version Version { get { Load(); return _version; } }

        /// <summary>Build hash from version.txt (for example e212af2372d), or null (always on Game Pass).</summary>
        public static string BuildHash { get { Load(); return _hash; } }

        /// <summary>Platform prefix of version.txt (for example STANDALONEWINDOWS64), or null (always on Game Pass).</summary>
        public static string Platform { get { Load(); return _platform; } }

        /// <summary>Steam or EOS build, detected from the executable and data folder name; Game Pass from the toolkit's own build.</summary>
        public static BuildFlavour Flavour { get { Load(); return _flavour; } }

        public static bool IsEos => Flavour == BuildFlavour.Eos;

        /// <summary>
        /// True when this build plays over Epic Online Services: the EOS exe and Game Pass. <see cref="IsEos"/> stays true only
        /// for the EOS exe.
        /// </summary>
        public static bool UsesEosTransport => Flavour == BuildFlavour.Eos || Flavour == BuildFlavour.GamePass;

        /// <summary>
        /// Id of the CWAN modded instance this game runs from (from <c>CWAN/instance.json</c>), or null when
        /// the game isn't running from a CWAN copy. Saves of a copy live in their own folder, keyed by this id.
        /// On Game Pass saves are always kept apart: in <c>CWAN/&lt;id&gt;/Save/</c> with this id, else in
        /// <c>CWAN/GamePass/Save/</c>, and this is null.
        /// </summary>
        public static string InstanceId => SaveIsolation.InstanceId;

        /// <summary>True once the game's network manager exists, so <see cref="IsHost"/> is meaningful.</summary>
        public static bool NetworkingAvailable
        {
            get
            {
                try { return NetworkingAvailableCore(); }
                catch (Exception) { return false; }
            }
        }

        /// <summary>
        /// True when this instance is the server/host of the current session.
        /// Returns false when the network manager does not exist yet (check <see cref="NetworkingAvailable"/>);
        /// it never creates the manager.
        /// </summary>
        public static bool IsHost
        {
            get
            {
                try { return IsHostCore(); }
                catch (Exception) { return false; }
            }
        }

        // Kept in separate non-inlined methods so a failure to resolve the game assembly stays inside the try/catch above.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NetworkingAvailableCore() => HawkNetworking.HawkNetworkManager.InstanceExists;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsHostCore()
        {
            if (!HawkNetworking.HawkNetworkManager.InstanceExists) return false;
            var manager = HawkNetworking.HawkNetworkManager.DefaultInstance;
            return manager != null && manager.IsServer();
        }

        /// <summary>Parses a version.txt line. Exposed for tests.</summary>
        public static bool TryParse(string text, out string platform, out Version version, out string hash)
        {
            platform = null; version = null; hash = null;
            if (text == null) return false;
            var m = VersionLine.Match(text);
            if (!m.Success) return false;
            var nums = m.Groups["ver"].Value.Split('.');
            int Part(int i) => i < nums.Length ? int.Parse(nums[i]) : 0;
            version = new Version(Part(0), Part(1), Part(2), Part(3));
            platform = m.Groups["platform"].Value;
            hash = m.Groups["hash"].Value;
            return true;
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var path = Path.Combine(Paths.GameRootPath, "version.txt");
                if (File.Exists(path)
                    && TryParse(File.ReadAllText(path), out _platform, out _version, out _hash)) { }
            }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogWarning("Could not read version.txt: " + e.Message);
            }
            if (_version == null && Edition.VersionFromApplication)
                try { _version = ParseVersion(Application.version); } catch (Exception) { }
            _flavour = DetectFlavour();
        }

        /// <summary>"1.2.0.0" (two to four numbers) as a four-part version, or null.</summary>
        private static Version ParseVersion(string text)
        {
            var m = text == null ? null : Regex.Match(text.Trim(), @"^\d+(?:\.\d+){1,3}$");
            if (m == null || !m.Success) return null;
            var nums = m.Value.Split('.');
            int Part(int i) => i < nums.Length ? int.Parse(nums[i]) : 0;
            return new Version(Part(0), Part(1), Part(2), Part(3));
        }

        private static BuildFlavour DetectFlavour()
        {
            if (Edition.GamePass) return BuildFlavour.GamePass;   // the toolkit's Game Pass build runs only there
            try
            {
                var dataFolder = Path.GetFileName(Application.dataPath.TrimEnd('/', '\\')) ?? "";
                if (dataFolder.IndexOf("_EOS", StringComparison.OrdinalIgnoreCase) >= 0) return BuildFlavour.Eos;
                var process = Paths.ProcessName ?? "";
                if (process.IndexOf("_EOS", StringComparison.OrdinalIgnoreCase) >= 0) return BuildFlavour.Eos;
                if (dataFolder.StartsWith("Wobbly Life", StringComparison.OrdinalIgnoreCase)
                    || process.StartsWith("Wobbly Life", StringComparison.OrdinalIgnoreCase)) return BuildFlavour.Steam;
            }
            catch (Exception) { }
            return BuildFlavour.Unknown;
        }
    }
}
