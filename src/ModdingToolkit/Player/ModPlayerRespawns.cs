using System;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>A local player who died, as an offer's callbacks see them.</summary>
    public sealed class ModPlayerRespawn
    {
        internal ModPlayerRespawn(ModPlayer player, Vector3 body, Vector3? gamePlace)
        {
            Player = player;
            Body = body;
            GamePlace = gamePlace;
        }

        /// <summary>Who comes back.</summary>
        public ModPlayer Player { get; }
        /// <summary>Where the body is.</summary>
        public Vector3 Body { get; }
        /// <summary>Where the game would put them. Null: nowhere, or not known yet (in <see cref="ModPlayerRespawnOffer.Soon"/>).</summary>
        public Vector3? GamePlace { get; }
    }

    /// <summary>
    /// What a mod fills in for <see cref="ModPlayerRespawns.Offer"/>, which reads it once: later changes don't count.
    /// Both run on the main thread; one that throws is logged and counts as null.
    /// </summary>
    public sealed class ModPlayerRespawnOffer
    {
        /// <summary>
        /// Required. Asked when a player comes back: their place, or null to leave the game's. The position is checked by
        /// nobody but the mod: it must be on a floor, clear of walls and water.
        /// </summary>
        public Func<ModPlayerRespawn, ModPlayerPlace?> Place { get; set; }
        /// <summary>
        /// May be null. Asked once when a local player dies: the place they'll probably come back at, or null. The game is
        /// asked to load it.
        /// </summary>
        public Func<ModPlayerRespawn, Vector3?> Soon { get; set; }
    }

    /// <summary>A place to come back at.</summary>
    public struct ModPlayerPlace
    {
        /// <summary>Where the feet go.</summary>
        public Vector3 Position;
        /// <summary>The way the character looks, in degrees.</summary>
        public float Yaw;
    }

    /// <summary>
    /// Where a local player who died comes back. It counts only for a death in free play, on the machine that owns the
    /// world: not for the pause menu's Respawn, missions, races or jobs. Whatever goes wrong, the game's own place stays.
    /// In the empty world it isn't asked: see <see cref="ModEmptyWorld.OfferStart"/>.
    /// This only answers where someone who died comes back. To respawn a player now, use <see cref="ModPlayer.Respawn(PluginBase, UnityEngine.Vector3, UnityEngine.Quaternion?, System.Action{ModMoveResult})"/>.
    /// </summary>
    public static class ModPlayerRespawns
    {
        /// <summary>The game's choice of a place can be changed. False before the first <see cref="Offer"/>, and on a game version it doesn't fit.</summary>
        public static bool Available => RespawnFeature.Available;

        /// <summary>Offers places until the result is disposed. Of several offers the first answer wins.</summary>
        public static IDisposable Offer(PluginBase mod, ModPlayerRespawnOffer offer) => RespawnFeature.Offer(mod, offer);
    }
}
