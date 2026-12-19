using System;
using System.Reflection;

namespace ModdingToolkit
{
    /// <summary>
    /// For finalizers that hand the game's own exception on (<c>return __exception;</c>). Harmony throws a returned exception
    /// again with a plain <c>throw</c>, which on Mono resets its stack trace: the log then shows only the patched method's
    /// DMD frame, so a game bug looks like the toolkit's (the shutdown NRE in WobblyTerrain.OnApplySettings, reported through
    /// GameplayCameraManager.UnassignActive). Before handing it on, <see cref="Exception"/>'s own InternalPreserveStackTrace
    /// moves the trace so far into the remote trace, which the next throw keeps and StackTrace prints first. The same object
    /// goes on, type and message unchanged; if that internal isn't there, it goes on as it is. Never throws.
    /// On Game Pass an exception can't leave a patched method (the IL2CPP detour catches it), so there the game's exception
    /// is logged here and the finalizer swallows it.
    /// </summary>
    internal static class PassOn
    {
        private static MethodInfo preserve;
        private static bool looked, warned;

        internal static Exception Keep(Exception e)
        {
            if (e == null) return null;
            if (!Edition.PatchesPassExceptions)
            {
                try { ModdingToolkitPlugin.LogSource?.LogError("[patches] the game threw inside a method a toolkit patch wraps: " + e); } catch { }
                return null;
            }
            try
            {
                if (!looked)
                {
                    looked = true;
                    preserve = typeof(Exception).GetMethod("InternalPreserveStackTrace", BindingFlags.Instance | BindingFlags.NonPublic,
                                                           null, Type.EmptyTypes, null);
                }
                if (preserve != null) preserve.Invoke(e, null);
                else Warn("this runtime has no Exception.InternalPreserveStackTrace");
            }
            catch (Exception x) { Warn(x.GetType().Name + ": " + x.Message); }
            return e;
        }

        private static void Warn(string why)
        {
            if (warned) return;
            warned = true;
            try
            {
                ModdingToolkitPlugin.LogSource?.LogInfo("[patches] a game exception passed on by a toolkit patch keeps only the "
                    + "patched method in its stack trace (" + why + ")");
            }
            catch { }
        }
    }
}
