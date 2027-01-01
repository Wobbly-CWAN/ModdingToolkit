using System;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>Runs mod callbacks. No game types here, so it works even when a feature that touches the game is off.</summary>
    internal static class Callbacks
    {
        /// <summary>Runs a mod callback; an exception is logged with the mod's name and swallowed.</summary>
        internal static void Guard(PluginBase owner, string what, Action a)
        {
            try { a(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[{Name(owner)}] {what} failed: {e}")); }
        }

        internal static T Guard<T>(PluginBase owner, string what, Func<T> f, T fallback)
        {
            try { return f(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[{Name(owner)}] {what} failed: {e}")); return fallback; }
        }

        internal static string Name(PluginBase owner)
        {
            try { return owner?.Info?.Metadata?.Name ?? owner?.GetType().Name ?? "?"; } catch { return "?"; }
        }
    }
}
