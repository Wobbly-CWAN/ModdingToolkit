using BepInEx;

namespace ModdingToolkit
{
    /// <summary>May gain values.</summary>
    public enum ModDisconnectResult { Done = 0, AlreadyLeaving, NotAuthority, ThisMachine, NoPlayer, Unavailable, Failed }

    /// <summary>Sending a player's PC (or a split-screen guest) out of the session. Not built yet (step S8).</summary>
    internal static class SessionExit
    {
        private static bool logged;

        internal static ModDisconnectResult Disconnect(ModPlayer player, PluginBase mod, string message, bool onlyThisPlayer)
        {
            if (!logged) { logged = true; ModdingToolkitPlugin.LogSource?.LogWarning("[session] Disconnect isn't built yet"); }
            return ModDisconnectResult.Unavailable;
        }
    }
}
