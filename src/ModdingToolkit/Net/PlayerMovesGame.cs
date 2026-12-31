using System;
using System.Runtime.CompilerServices;
using HawkNetworking;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The game calls behind <see cref="PlayerMoves"/> and <see cref="ModPlayer.Yaw"/>. Each is its own method, so one a game
    /// version lacks fails alone. Main thread.
    /// </summary>
    internal static class PlayerMovesGame
    {
        private static bool noLoadingDelayMissing, knockoutGuardMissing, stateLockMissing;
        private static GameField<ActionEnterExitInteract, bool> knockout;

        // ---- the probe ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Probe()
        {
            bool move = ModInterop.Method(typeof(PlayerCharacter), "SetPlayerPositionAndRotation", typeof(Vector3), typeof(Quaternion), typeof(bool)) != null;
            bool respawn = ModInterop.Method(typeof(BaseGamemode), "RespawnPlayerCharacter", typeof(PlayerController), typeof(int), typeof(Action<PlayerCharacter>)) != null;
            bool respawnAt = ModInterop.Method(typeof(BaseGamemode), "RespawnPlayerCharacter", typeof(PlayerController), typeof(PlayerCharacterSpawnPoint), typeof(bool), typeof(Action<PlayerCharacter>)) != null;
            bool exit = ModInterop.Method(typeof(PlayerControllerInteractor), "ForceRequestExit") != null;
            return move && respawn && respawnAt && exit;
        }

        // ---- reads ----

        private static PlayerCharacter Character(object controller)
        {
            var ch = ((PlayerController)controller).GetPlayerCharacter();
            return ch ? ch : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool HasCharacter(object controller) => Character(controller) != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int CharacterId(object controller)
        {
            var ch = Character(controller);
            return ch == null ? 0 : ch.GetInstanceID();
        }

        /// <summary>The way the body faces around the up axis; null without a character or for a body lying flat.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float? GameYaw(object controller)
        {
            var ch = Character(controller);
            if (ch == null) return null;
            var t = ch.GetPlayerTransform();
            if (!t) return null;
            var flat = t.forward;
            flat.y = 0f;
            return flat.magnitude < 0.01f ? (float?)null : Quaternion.LookRotation(flat).eulerAngles.y;
        }

        private static BaseGamemode Gamemode()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var g = UnitySingleton<GameInstance>.Instance.GetGamemode();
            return g ? g : null;
        }

        /// <summary>The game's own rules for a respawn; <paramref name="byMode"/> when it's the game mode that says no.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool RespawnAllowed(object controller, out bool byMode)
        {
            var gamemode = Gamemode();
            byMode = gamemode == null || !gamemode.IsRespawningAllowed();
            if (byMode) return false;
            var pc = (PlayerController)controller;
            return pc.IsAllowedToRespawn() && pc.IsAllowedPlayerCharacter();
        }

        // ---- the seat ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Seated(object controller)
        {
            var interactor = ((PlayerController)controller).GetPlayerControllerInteractor();
            return interactor != null && interactor.HasEnteredAction();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ActionEnterExitInteract EnteredVehicle(PlayerControllerInteractor interactor) =>
            ModInterop.As<ActionEnterExitInteract>(GameCast.Real(interactor.GetEnteredAction()));

        /// <summary>
        /// Asks the player out of the seat. A vehicle's knockout for leaving at speed is off for that call only; the exit runs
        /// at once on the host. Returns what happened to that guard: "none" (not a vehicle), "off" (no such field), or
        /// "set false, restored true".
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ExitSeat(object controller)
        {
            var interactor = ((PlayerController)controller).GetPlayerControllerInteractor();
            if (interactor == null) return "none";
            var vehicle = EnteredVehicle(interactor);
            var guard = vehicle != null ? Guard() : null;
            if (guard == null)
            {
                interactor.ForceRequestExit();
                return vehicle != null ? "off" : "none";
            }
            bool was = guard[vehicle];
            try
            {
                vehicle.SetShouldKnockoutbPlayerIfGoingFast(false);
                interactor.ForceRequestExit();
            }
            finally { vehicle.SetShouldKnockoutbPlayerIfGoingFast(was); }
            return "set false, restored " + (guard[vehicle] ? "true" : "false");
        }

        private static GameField<ActionEnterExitInteract, bool> Guard()
        {
            if (knockout != null || knockoutGuardMissing) return knockout;
            try { knockout = new GameField<ActionEnterExitInteract, bool>("bKnockoutPlayerIfGoingFast"); }
            catch (Exception)
            {
                knockoutGuardMissing = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("[players] the vehicle-exit knockout guard is off on this game version");
            }
            return knockout;
        }

        // ---- loading the destination ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GameObject HoldChunk(Vector3 position)
        {
            var go = new GameObject("ModdingToolkit move chunk loader");
            go.transform.position = new Vector3(position.x, 0f, position.z);
            ModInterop.AddComponent<WorldKeepChunkLoadedLock>(go);
            return go;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object FindChunks()
        {
            var w = UnityEngine.Object.FindObjectOfType<WorldManager>();
            return w ? w : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object FindTerrain()
        {
            var t = UnityEngine.Object.FindObjectOfType<WobblyTerrainManager>();   // Instance would create one where none exists
            return t ? t : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ChunkValid(object chunks, Vector3 position)
        {
            var w = (WorldManager)chunks;
            return w && w.IsChunkValid(WorldManager.WorldToChunkSpace(new Vector3(position.x, 0f, position.z)));
        }

        /// <summary>True too when the manager has gone: nothing left to wait for.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ChunkLoaded(object chunks, Vector3 position)
        {
            var w = (WorldManager)chunks;
            return !w || w.IsSceneChunkLoaded(WorldManager.WorldToChunkSpace(new Vector3(position.x, 0f, position.z)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void UpdateTerrains(object terrain)
        {
            var t = (WobblyTerrainManager)terrain;
            if (t) t.UpdateTerrains();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TerrainDone(object terrain)
        {
            var t = (WobblyTerrainManager)terrain;
            return !t || t.HasFinishedLoadingTerrain();
        }

        // ---- the move ----

        /// <summary>This machine loads new chunks at once for a few seconds. Games before 1.0 can't.</summary>
        internal static void NoLoadingDelay()
        {
            if (noLoadingDelayMissing) return;
            try { NoLoadingDelayDirect(); }
            catch (MissingMethodException)
            {
                noLoadingDelayMissing = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("[players] this game version can't skip the loading delay (before 1.0).");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NoLoadingDelayDirect()
        {
            if (UnitySingleton<GameInstance>.InstanceExists) UnitySingleton<GameInstance>.Instance.ForceNoLoadingDelay();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Quaternion CurrentRotation(object controller) => Character(controller).GetPlayerTransform().rotation;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Move(object controller, Vector3 position, Quaternion rotation)
        {
            var ch = Character(controller);
            // Noclip drags the hip back to its own body through a joint: off for the move, and on again rebuilds it there.
            var movement = ch.GetPlayerCharacterMovement();
            bool noclip = movement && movement.IsNoClipEnabled();
            if (noclip) movement.SetNoClipEnabled(false);
            try { ch.SetPlayerPositionAndRotation(position, rotation, true); }
            finally { if (noclip) movement.SetNoClipEnabled(true); }
        }

        // ---- landing on the feet ----

        /// <summary>Lying or knocked out: the body's ragdoll is let go.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Limp(object controller)
        {
            var ch = Character(controller);
            if (ch == null) return false;
            var ragdoll = ch.GetRagdollController();
            return ragdoll && !ragdoll.IsActiveRagdoll();
        }

        /// <summary>A mod's (or the game's) lock on the ragdoll. 0.9.6.5 has none to ask.</summary>
        private static bool StateLocked(PlayerCharacter ch)
        {
            if (stateLockMissing) return false;
            try { return StateLockedDirect(ch); }
            catch (MissingMethodException)
            {
                stateLockMissing = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("[players] this game version can't say whether a ragdoll is locked (before 1.0).");
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool StateLockedDirect(PlayerCharacter ch) => ch.GetRagdollController().IsRagdollStateLocked();

        /// <summary>
        /// <see cref="Move"/> for someone who is to stand: woken first, legs put straight under the hip, then moved again, because the
        /// game measures hip to feet before it turns the hip upright.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void MoveAndLand(object controller, Vector3 position, Quaternion rotation)
        {
            var ch = Character(controller);
            var movement = ch.GetPlayerCharacterMovement();
            bool noclip = movement && movement.IsNoClipEnabled();
            if (noclip) movement.SetNoClipEnabled(false);
            try
            {
                var ragdoll = ch.GetRagdollController();
                bool wake = ragdoll && !ragdoll.IsActiveRagdoll() && !StateLocked(ch);
                if (wake) ragdoll.Wakeup(true);
                ch.SetPlayerPositionAndRotation(position, rotation, true);
                if (wake) ch.GetPlayerBody().ResetBodyPose();
                ch.SetPlayerPositionAndRotation(position, rotation, true);
                if (movement) movement.SetRotation(rotation.eulerAngles.y, 0f);
            }
            finally { if (noclip) movement.SetNoClipEnabled(true); }
        }

        // ---- respawns ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Respawn(object controller) => Gamemode().RespawnPlayerCharacter((PlayerController)controller, -1, null);

        /// <summary>A spawn point of our own; the game applies its position and rotation to the new character.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Component SpawnPoint(Vector3 position, Quaternion rotation) =>
            SpawnPoints.Make("ModdingToolkit respawn point", position, rotation);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RespawnAt(object controller, Component spawnPoint) =>
            Gamemode().RespawnPlayerCharacter((PlayerController)controller, (PlayerCharacterSpawnPoint)spawnPoint, true, null);
    }
}
