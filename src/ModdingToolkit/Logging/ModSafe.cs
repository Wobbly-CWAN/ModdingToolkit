using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;

namespace ModdingToolkit
{
    /// <summary>
    /// Runs mod code that must never throw into the game: Harmony prefix and postfix bodies, per-frame updates, event handlers.
    /// The first failure of each <c>what</c> is logged as an error with the exception; later ones are counted silently, so a
    /// patch that fails every frame logs one line. The game's own code then runs as if the mod weren't there.
    /// </summary>
    /// <example><code>
    /// static void Postfix(PlayerController __instance) => ModSafe.Run(Plugin.Instance, "Money postfix", () => Refresh(__instance));
    ///
    /// // A lambda can't capture a ref parameter (most prefixes have one): catch, and report it.
    /// static bool Prefix(ref int amount)
    /// {
    ///     try { amount *= 2; }
    ///     catch (Exception e) { ModSafe.Report(Plugin.Instance, "Money prefix", e); }
    ///     return true;
    /// }
    /// </code></example>
    public static class ModSafe
    {
        private static readonly Dictionary<string, int> Failures = new Dictionary<string, int>();

        /// <summary>Runs <paramref name="action"/> and catches anything it throws, so an error in your code doesn't reach the game.</summary>
        /// <remarks>
        /// Use it around the body of a patch, a per-frame method or an event handler. It runs at once, on the calling thread.
        /// The first failure for a <paramref name="what"/> is logged with the exception; later ones are only counted.
        /// </remarks>
        /// <param name="mod">Your plugin, named in the log.</param>
        /// <param name="what">A short fixed name for this piece of code, such as "Money postfix". Don't put changing values in it, or each one is logged.</param>
        /// <param name="action">The code to run. Null does nothing and returns true.</param>
        /// <returns>False if it threw.</returns>
        /// <example><code>
        /// private void Update() =&gt; ModSafe.Run(this, "update", Tick);
        ///
        /// private void Tick() { }
        /// </code></example>
        public static bool Run(PluginBase mod, string what, Action action)
        {
            if (action == null) return true;
            try { action(); return true; }
            catch (Exception e) { Failed(mod, what, e); return false; }
        }

        /// <summary>Returns what <paramref name="f"/> returns, or <paramref name="fallback"/> if it threw (logged the first time).</summary>
        public static T Get<T>(PluginBase mod, string what, Func<T> f, T fallback = default(T))
        {
            if (f == null) return fallback;
            try { return f(); }
            catch (Exception e) { Failed(mod, what, e); return fallback; }
        }

        /// <summary>
        /// Reports a failure your own catch block caught, the same way <see cref="Run"/> does: logged the first time for this
        /// <paramref name="what"/>, counted every time. Never throws.
        /// </summary>
        public static void Report(PluginBase mod, string what, Exception e) => Failed(mod, what, e);

        /// <summary>How many times <paramref name="what"/> has failed for this mod since the game started. For tests and debug lines.</summary>
        public static int FailureCount(PluginBase mod, string what)
        {
            lock (Failures) return Failures.TryGetValue(Key(mod, what), out var n) ? n : 0;
        }

        private static void Failed(PluginBase mod, string what, Exception e)
        {
            int n;
            if (e == null) e = new Exception("(no exception given)");
            lock (Failures)
            {
                var k = Key(mod, what);
                Failures.TryGetValue(k, out n);
                Failures[k] = ++n;
            }
            if (n != 1) return;
            try
            {
                var msg = $"[{Callbacks.Name(mod)}] {what} failed; the game carries on without it (later failures aren't logged): {e}";
                if (ModdingToolkitPlugin.LogSource != null) ModdingToolkitPlugin.LogSource.LogError(msg);
                else UnityEngine.Debug.LogError(msg);
            }
            catch (Exception) { }
        }

        private static string Key(PluginBase mod, string what)
        {
            string guid;
            try { guid = mod?.Info?.Metadata?.GUID ?? "?"; } catch { guid = "?"; }
            return guid + "\u0001" + (what ?? "");
        }
    }

    /// <summary>Logging helpers for any BepInEx log source.</summary>
    public static class ModLog
    {
        private static readonly Dictionary<ManualLogSource, HashSet<string>> Seen = new Dictionary<ManualLogSource, HashSet<string>>();

        /// <summary>
        /// Logs <paramref name="message"/> the first time this log source sees <paramref name="key"/>; later calls with the same key
        /// do nothing. Returns true when it logged. For "this happens every frame, say it once" warnings.
        /// </summary>
        public static bool LogOnce(this ManualLogSource log, string key, string message, LogLevel level = LogLevel.Warning)
        {
            if (log == null) return false;
            lock (Seen)
            {
                if (!Seen.TryGetValue(log, out var set)) Seen[log] = set = new HashSet<string>();
                if (!set.Add(key ?? "")) return false;
            }
            log.Log(level, message);
            return true;
        }

        /// <summary>Forgets <paramref name="key"/>, so the next <see cref="LogOnce"/> with it logs again (for example after the thing worked).</summary>
        public static void ResetOnce(this ManualLogSource log, string key)
        {
            if (log == null) return;
            lock (Seen) { if (Seen.TryGetValue(log, out var set)) set.Remove(key ?? ""); }
        }
    }
}
