using System;

namespace ModdingToolkit
{
    /// <summary>
    /// The order of the toolkit's Awake: the save redirect first, the rest of the startup only once it's in place, and a quit if
    /// it isn't. BepInEx on Game Pass only logs what Awake throws, so nothing may skip the redirect and leave the game running.
    /// No Unity or game types here: NetLayerTests compiles this file.
    /// </summary>
    internal static class SaveGate
    {
        /// <summary>
        /// Calls <paramref name="rest"/> if <paramref name="apply"/> returned true. If it returned false or threw: tells the player,
        /// quits, and kills the process if quitting throws.
        /// </summary>
        internal static void Run(Func<bool> apply, Func<string> failReason, Action<string> tell, Action quit, Action kill, Action rest)
        {
            bool safe = false;
            string reason = null;
            try
            {
                safe = apply();
                if (!safe) reason = failReason();
            }
            catch (Exception e) { reason = "Could not redirect saves: " + e; }
            if (safe)
            {
                rest();
                return;
            }
            try { tell(reason); }
            catch (Exception) { }   // no message must never mean no quit
            try { quit(); }
            catch (Exception) { kill(); }
        }
    }
}
