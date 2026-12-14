using System;
using System.Runtime.CompilerServices;

namespace ModdingToolkit
{
    /// <summary>Per-player actions behind <see cref="ModPlayer"/>'s methods. Each game call is its own method, so one a game version lacks fails alone.</summary>
    internal static class PlayerActions
    {
        private static bool warnedShake;

        internal static bool Shake(ModPlayer p, float seconds, float strength, float buildUp)
        {
            if (p == null || !p.IsValid || seconds <= 0f) return false;
            if (!p.IsLocal && !NetFeature.IsAuthority()) return false;   // the game sends a remote player's shake from the host only
            try { return ShakeGame(p.GameController, p.IsLocal, seconds, strength, Math.Max(0f, buildUp)); }
            catch (Exception e)
            {
                if (!warnedShake) { warnedShake = true; ModdingToolkitPlugin.LogSource?.LogWarning("[players] ShakeCamera failed (later failures aren't logged): " + e.Message); }
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ShakeGame(object controller, bool local, float seconds, float strength, float buildUp)
        {
            var pc = (PlayerController)controller;
            if (local && !pc.GetGameplayCamera()) return false;   // the game does nothing for a local player without a camera
            pc.ShakeCamera(new CameraShakeSettings { duration = seconds, pow = strength, buildUpTime = buildUp });
            return true;
        }
    }
}
