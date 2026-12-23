using BepInEx;

namespace ModdingToolkit
{
    /// <summary>The game's own banner. Not built yet (step S8).</summary>
    internal static class NotifyBanner
    {
        private static bool logged;

        internal static ModSendResult Banner(PluginBase mod, ModPlayer player, string text) => NotYet();
        internal static ModSendResult BannerToAll(PluginBase mod, string text) => NotYet();

        private static ModSendResult NotYet()
        {
            if (!logged) { logged = true; ModdingToolkitPlugin.LogSource?.LogWarning("[notify] banners aren't built yet"); }
            return ModSendResult.Failed;
        }
    }
}
