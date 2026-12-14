using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>What <see cref="ModWorld.Travel"/> did. This enum may gain values.</summary>
    public enum ModTravelResult
    {
        /// <summary>The game's trip started: the player sees the game's Yes/No, then everyone else votes, as when the NPC by the rocket starts it.</summary>
        Started,
        /// <summary>This game version has no trips between worlds (before 1.0), or the toolkit's world feature is off.</summary>
        NotAvailable,
        /// <summary>No trip goes from this world to that one: only the island and Space connect, each to the other.</summary>
        NoRoute,
        /// <summary>The player isn't one of this machine's players, or has gone.</summary>
        NotLocal,
        /// <summary>The player hasn't done what the game asks first (astronaut training, for Space). The game shows its own reason.</summary>
        RequirementsNotMet,
        /// <summary>The player is on a job: the game asked whether to quit it, as the NPC does. Ask again once they have.</summary>
        QuitJobFirst,
        /// <summary>The player is dead, knocked out, in a cutscene or a minigame that holds respawns, or the call came off the main thread.</summary>
        NotNow,
        /// <summary>Someone in the session has no character (joining, or between death and respawn). The game's vote can't run until everyone has one.</summary>
        WaitForEveryone,
    }

    /// <summary>
    /// The trips between worlds behind <see cref="ModWorld.Travel"/> (knowledge/toolkit-0.4.md, "ModWorld.Travel";
    /// research in scratch/cheats-space-research/travel/travel.md). The game has one mechanism, the scene's
    /// WobblySceneTransition, which the NPC by the rocket (and the one by the ship home) starts. Never GameInstance.Load:
    /// that skips the vote, and clients without astronaut training are disconnected when the host loads Space.
    /// </summary>
    internal static class TravelFeature
    {
        private static bool available;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            try { GameTravel.Check(); available = true; }
            catch (TypeLoadException)
            {
                ModdingToolkitPlugin.LogSource?.LogInfo("Trips between worlds: this game has no Space (before 1.0), so ModWorld.Travel reports NotAvailable.");
            }
        }

        private static bool Route(WorldKind to)
        {
            var here = WorldEvents.Current;
            return here == WorldKind.Island && to == WorldKind.Space || here == WorldKind.Space && to == WorldKind.Island;
        }

        private static bool Local(ModPlayer p) => p != null && p.IsLocal && p.IsValid && p.GameController is PlayerController;

        internal static bool Can(ModPlayer player, WorldKind to)
        {
            if (!available || !NetFeature.OnMain || !Local(player) || !Route(to)) return false;
            try { return GameTravel.Exists(); }
            catch (Exception e) { Failed(e); return false; }
        }

        internal static ModTravelResult Go(ModPlayer player, WorldKind to)
        {
            if (!available) return ModTravelResult.NotAvailable;
            if (!NetFeature.OnMain) return ModTravelResult.NotNow;
            if (!Local(player)) return ModTravelResult.NotLocal;
            if (!Route(to)) return ModTravelResult.NoRoute;
            try
            {
                if (!GameTravel.Exists()) return ModTravelResult.NoRoute;
                var pc = (PlayerController)player.GameController;
                var why = Blocked(pc, player);
                if (why != ModTravelResult.Started) return why;

                // As the NPC does: on a job, the game asks whether to quit it first. Both prompts at once can't work (the game
                // shows one basic prompt at a time), so the player asks again after.
                var emp = pc.GetPlayerControllerEmployment();
                if (emp != null && !emp.CanWork())
                {
                    if (!emp.IsAlreadyOnAJob()) return ModTravelResult.NotNow;
                    MenuFeature.Close(player);
                    emp.RequestQuitJob();
                    return ModTravelResult.QuitJobFirst;
                }

                // The game's prompt needs the player's input, which the Mods menu holds while it's open.
                MenuFeature.Close(player);
                // Unmet requirements: the game's own request shows the reason, and nothing loads.
                bool met = GameTravel.RequirementsMet();
                GameTravel.Request(pc);
                return met ? ModTravelResult.Started : ModTravelResult.RequirementsNotMet;
            }
            catch (Exception e) { Failed(e); return ModTravelResult.NotAvailable; }
        }

        /// <summary>
        /// States the trip can't start from. A player with no character anywhere in the session makes the game's vote
        /// throw and leaves the trip stuck (1.2 WobblySceneTransition.cs:271-283), so that's refused too.
        /// </summary>
        private static ModTravelResult Blocked(PlayerController pc, ModPlayer player)
        {
            var ch = pc.GetPlayerCharacter();
            if (!ch || ch.IsDead()) return ModTravelResult.NotNow;
            var rag = ch.GetRagdollController();
            if (rag && rag.IsKnockedout()) return ModTravelResult.NotNow;
            if (PlayerReads.InCutscene(player) == true || !pc.IsAllowedToRespawn()) return ModTravelResult.NotNow;
            var missions = UnitySingleton<WorldMissionManager>.GetRawInstance();
            if (missions && missions.IsPlayingCutscene(pc)) return ModTravelResult.NotNow;
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (gi)
                foreach (var other in gi.GetPlayerControllers())
                    if (other && !other.GetPlayerCharacter()) return ModTravelResult.WaitForEveryone;
            return ModTravelResult.Started;
        }

        private static bool warned;
        private static void Failed(Exception e)
        {
            if (warned) return;
            warned = true;
            ModdingToolkitPlugin.LogSource?.LogWarning("[world] a trip between worlds failed (later failures aren't logged): " + e);
        }
    }

    /// <summary>The game calls, kept apart: only these methods name WobblySceneTransition, which 0.9.6.5 doesn't have.</summary>
    internal static class GameTravel
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Check()
        {
            var t = typeof(WobblySceneTransition);
            if (AccessTools.Method(t, "ClientRequestTransition", new[] { typeof(PlayerController) }) == null || AccessTools.Method(t, "IsRequirementsMet") == null)
                throw new TypeLoadException("WobblySceneTransition.ClientRequestTransition(PlayerController) or IsRequirementsMet()");
        }

        /// <summary>One transition per main scene: the island's goes to Space, Space's to the island.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Exists() => UnityEngine.Object.FindObjectOfType<WobblySceneTransition>() != null;

        /// <summary>This machine's save has what the trip needs (astronaut training for Space; nothing for the way back).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool RequirementsMet()
        {
            var t = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            return t != null && t.IsRequirementsMet();
        }

        /// <summary>The game checks the requirement (showing its reason), shows the player's Yes/No, then the server runs the vote.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Request(PlayerController pc)
        {
            var t = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            if (t != null) t.ClientRequestTransition(pc);
        }
    }
}
