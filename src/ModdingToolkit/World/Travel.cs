using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>What <see cref="ModWorld.Travel"/> did. This enum may gain values.</summary>
    public enum ModTravelResult
    {
        /// <summary>Something in the toolkit or the game failed; it's in the log. Also what a variable holds before it's set.</summary>
        Failed = 0,
        /// <summary>The game's trip started: the player sees the game's Yes/No, then everyone else votes, as when the NPC by the rocket starts it.</summary>
        Started,
        /// <summary>This game version has no trips between worlds (before 1.0).</summary>
        NotAvailable,
        /// <summary>No trip goes from this world to that one: only the island and Space connect, each to the other.</summary>
        NoRoute,
        /// <summary>The player isn't one of this machine's players, or has gone.</summary>
        NotLocal,
        /// <summary>The player hasn't done what the game asks first (astronaut training, for Space). The game shows its own reason.</summary>
        RequirementsNotMet,
        /// <summary>The player is on a job: the game asked whether to quit it, as the NPC does. Ask again once they have.</summary>
        QuitJobFirst,
        /// <summary>
        /// Not from where the player is now: dead, in a cutscene, asleep in bed, in a minigame or seat that holds respawns, at
        /// work where jobs can't be quit, the game's UI for the player isn't up yet, or the call came off the main thread.
        /// On the host or offline also when knocked out (a client can't see that, so there the game's own prompt decides).
        /// </summary>
        NotNow,
        /// <summary>Someone in the session has no character (joining, or between death and respawn). The game's vote can't run until everyone has one.</summary>
        WaitForEveryone,
        /// <summary>
        /// The player already has one of the game's prompts open, such as another player's travel vote, which a new prompt
        /// would replace (that vote would then count as No). Try again once it's closed.
        /// </summary>
        PromptOpen,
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
                // The game's request returns without a word when any of these is missing, so they're checked first.
                var ready = GameTravel.Ready(pc);
                if (ready != ModTravelResult.Started) return ready;
                // Every prompt below replaces an open one (the game shows one basic prompt at a time and deletes the old
                // one's buttons), which would turn another player's travel vote into a No.
                if (GameTravel.PromptShowing(pc)) return ModTravelResult.PromptOpen;

                // Unmet requirements first, so a player isn't asked to quit their job for a trip they can't take. The game's
                // request shows its own reason, and nothing loads.
                if (!GameTravel.RequirementsMet())
                {
                    MenuFeature.Close(player);
                    GameTravel.Request(pc);
                    return ModTravelResult.RequirementsNotMet;
                }

                // As the NPC does: on a job, the game asks whether to quit it first; the player asks again after.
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
                GameTravel.Request(pc);
                return ModTravelResult.Started;
            }
            catch (Exception e) { Failed(e); return ModTravelResult.Failed; }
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

        // The world's transition, looked up once per world (CanTravel may be polled every frame); a world without one is
        // remembered as such until the next. Typed as Object: a field of a type 0.9.6.5 lacks would fail the whole class.
        private static UnityEngine.Object cached;
        private static bool cachedNone;
        private static int cachedAt = -1;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WobblySceneTransition Find()
        {
            if (cachedAt == WorldEvents.LoadCount && (cachedNone || cached)) return cachedNone ? null : (WobblySceneTransition)cached;
            var t = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            cached = t; cachedNone = !t; cachedAt = WorldEvents.LoadCount;
            return t;
        }

        /// <summary>One transition per main scene: the island's goes to Space, Space's to the island.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Exists() => Find() != null;

        /// <summary>
        /// What the game's request needs before it does anything: the transition on the network, the player's UI, the
        /// game's error texts (the Yes/No labels). Started when all are there.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ModTravelResult Ready(PlayerController pc)
        {
            var t = Find();
            if (t == null || t.networkObject == null || !pc.GetPlayerBasedUI() || !pc.GetPlayerBasedUI().GetUIPromptCanvas()) return ModTravelResult.NotNow;
            var content = UnitySingleton<PersistentContentManager>.GetRawInstance();
            if (!content || !content.GetErrorData())
            {
                ModdingToolkitPlugin.LogSource?.LogOnce("travel:errordata", "[world] a trip between worlds can't start: the game's prompt texts (PersistentContentManager error data) are missing (logged once)");
                return ModTravelResult.Failed;
            }
            return ModTravelResult.Started;
        }

        /// <summary>The player has the game's basic prompt, the wait-for-everyone prompt or the trip's vote panel open.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool PromptShowing(PlayerController pc)
        {
            var canvas = pc.GetPlayerBasedUI()?.GetUIPromptCanvas();
            if (!canvas) return false;
            var basic = canvas.GetComponentInChildren<UIPlayerBasedPromptBasicPrompt>(true);
            if (basic && basic.IsShowing()) return true;
            var wait = canvas.GetComponentInChildren<UIPlayerBasedPromptWaitForOtherPlayers>(true);
            if (wait && wait.IsShowing()) return true;
            var vote = canvas.GetSceneTransition();
            return vote && vote.IsShowing();
        }

        /// <summary>This machine's save has what the trip needs (astronaut training for Space; nothing for the way back).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool RequirementsMet()
        {
            var t = Find();
            return t != null && t.IsRequirementsMet();
        }

        /// <summary>The game checks the requirement (showing its reason), shows the player's Yes/No, then the server runs the vote.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Request(PlayerController pc)
        {
            var t = Find();
            if (t != null) t.ClientRequestTransition(pc);
        }
    }
}
