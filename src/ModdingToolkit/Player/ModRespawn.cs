using System;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>A place to come back at.</summary>
    public struct ModRespawnPlace
    {
        /// <summary>Where the feet go.</summary>
        public Vector3 Position;
        /// <summary>The way the character looks, in degrees.</summary>
        public float Yaw;
    }

    /// <summary>
    /// Where a local player who died comes back. It counts only for a death in free play, on the machine that owns the
    /// world: not for the pause menu's Respawn, missions, races or jobs. Whatever goes wrong, the game's own place stays.
    /// </summary>
    public static class ModRespawn
    {
        /// <summary>The game's choice of a place can be changed. False before the first <see cref="Offer"/>, and on a game version it doesn't fit.</summary>
        public static bool Available => RespawnFeature.Available;

        /// <summary>
        /// Offers places until the result is disposed. <paramref name="soon"/> (may be null) is asked once when a local
        /// player dies, with the player and where the body is: the place they'll probably come back at, or null; the game is
        /// asked to load it. <paramref name="place"/> is asked when they come back, with the player, where the body is and
        /// where the game would put them (null: nowhere): their place, or null to leave it. Of several offers the first
        /// answer wins. The position is checked by nobody but the mod: it must be on a floor, clear of walls and water.
        /// Both run on the main thread; one that throws is logged and counts as null.
        /// </summary>
        public static IDisposable Offer(PluginBase mod, Func<ModPlayer, Vector3, Vector3?> soon,
            Func<ModPlayer, Vector3, Vector3?, ModRespawnPlace?> place) => RespawnFeature.Offer(mod, soon, place);
    }
}
