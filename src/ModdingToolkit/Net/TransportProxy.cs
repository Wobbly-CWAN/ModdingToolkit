using System;
using BepInEx.Configuration;

namespace ModdingToolkit
{
    /// <summary>
    /// The toolkit's own network manager (D97, design B in the net-proxy design): CwanNetworkManager subclasses the game's
    /// transport and becomes the game's HawkNetworkManager. In native mode every call goes to the game's transport code
    /// (Steam lobbies), so a vanilla session runs vanilla code; in direct mode the same object carries the game over the
    /// toolkit's own LiteNetLib transport (direct IP). Off by default ([Network] TransportProxy) until it has run in real
    /// games. The Steam exe only for now: the Crossplay exe and Game Pass keep the game's manager and log why.
    /// This class holds no game types: TransportProxyGame (Net/Mono, Net/Il2Cpp) does.
    /// </summary>
    internal static class TransportProxy
    {
        internal enum Mode { Native, Direct }

        /// <summary>Why the proxy isn't the game's manager, or null when it is (installed at start).</summary>
        internal static string Off { get; private set; } = "not started";

        private static ConfigEntry<bool> option;

        /// <summary>
        /// Runs first among the features, in the plugin's Awake: the game makes its network manager the first time anything
        /// reads HawkNetworkManager.DefaultInstance, and the type has to be ours before that.
        /// </summary>
        internal static void Init(ModdingToolkitPlugin plugin)
        {
            option = plugin.Config.Bind("Network", "TransportProxy", false, new ConfigDescription(
                "Use the toolkit's own network manager, which plays both over Steam lobbies (the game's own code) and over direct IP. " +
                "Off until it has run in real games; read at start. Steam exe (Wobbly Life.exe) only for now.", null, new HiddenOption()));
            if (!option.Value) { Off = "off ([Network] TransportProxy = false)"; return; }
            try { Off = InstallGame(); }
            catch (Exception e) { Off = "failed: " + e.GetType().Name + ": " + e.Message; }
            Log(Off == null
                ? "the toolkit's network manager is the game's (native mode: Steam lobbies)"
                : "the toolkit's network manager is off: " + Off);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string InstallGame() => TransportProxyGame.Install();

        /// <summary>ConfigurationManager's convention (the Mods window follows it): not shown on the settings page.</summary>
        private sealed class HiddenOption { public bool? Browsable = false; }

        /// <summary>True once the game's manager is ours (it's made the first time the game asks for it).</summary>
        internal static bool Active => Off == null && Safe(TransportProxyGame.IsOurs);

        /// <summary>The mode now (Native when the proxy is off or not made yet).</summary>
        internal static Mode Current => Off == null ? TransportProxyGame.CurrentMode() : Mode.Native;

        /// <summary>Switches the mode. Null when done (or already so), else why not: only outside a game, while nothing is
        /// connected or connecting.</summary>
        internal static string SetMode(Mode mode, string why)
        {
            if (Off != null) return "the toolkit's network manager is off: " + Off;
            try { return TransportProxyGame.SetMode(mode, why); }
            catch (Exception e) { return e.GetType().Name + ": " + e.Message; }
        }

        /// <summary>The manager and its counters as "key=value" words (type=, mode=, servers=, connects=...), for the self-test.</summary>
        internal static string Describe()
        {
            try { return TransportProxyGame.Describe(); }
            catch (Exception e) { return "error=" + e.GetType().Name; }
        }

        private static bool Safe(Func<bool> f)
        {
            try { return f(); }
            catch { return false; }
        }

        internal static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[net proxy] " + s);
        internal static void LogWarn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[net proxy] " + s);
        internal static void LogError(string s) => ModdingToolkitPlugin.LogSource?.LogError("[net proxy] " + s);
    }
}
