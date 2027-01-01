using System;
using System.Collections.Generic;
using System.Reflection;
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
        // protected on 0.9.6.5, public from 1.0.0.3
        private static MethodInfo availableNoInteract;
        private static MethodInfo informTransform;   // private on every version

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

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ProbeSeats()
        {
            availableNoInteract = ModInterop.Method(typeof(ActionEnterExitInteract), "IsAvaliableToEnter_NoInteract", typeof(PlayerController));
            informTransform = ModInterop.Method(typeof(PlayerController), "ServerInformPlayerTransform");
            if (informTransform == null)
                ModdingToolkitPlugin.LogSource?.LogWarning("[players] PlayerController.ServerInformPlayerTransform is missing: seats work, but after a swap a joined PC may think the rider is on foot");
            return ModInterop.Method(typeof(PlayerVehicle), "GetActionEnterExitInteract") != null
                && ModInterop.Method(typeof(PlayerVehicle), "ServerSetGameObjectActive", typeof(bool)) != null
                && ModInterop.Method(typeof(ActionEnterExitInteract), "Transfer", typeof(ActionEnterExitInteract), typeof(ActionEnterExitInteract)) != null
                && ModInterop.Method(typeof(ActionEnterExitInteract), "GetSeats") != null;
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

        // ---- vehicles ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Component VehicleOf(GameObject go)
        {
            var v = go.GetComponentInParent<PlayerVehicle>();
            if (!v) v = go.GetComponentInChildren<PlayerVehicle>(true);
            return v ? v : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ActionEnterExitInteract Door(Component vehicle)
        {
            var door = ((PlayerVehicle)vehicle).GetActionEnterExitInteract();
            return door ? door : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool OnNetwork(Component vehicle)
        {
            var door = Door(vehicle);
            return ((PlayerVehicle)vehicle).networkObject != null && (door == null || door.networkObject != null);
        }

        /// <summary>The game is making a copy of it, and will destroy this one.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Replaced(Component vehicle)
        {
            var dynamic = ((PlayerVehicle)vehicle).GetWorldDynamicObject();
            return dynamic && dynamic.IsReplaced();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsOriginal(Component vehicle)
        {
            var dynamic = ((PlayerVehicle)vehicle).GetWorldDynamicObject();
            return dynamic && dynamic.IsOrignalObject();
        }

        /// <summary>VehicleGone or NotAVehicle; null for a vehicle with seats that's there for everyone.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ModMoveStatus? VehicleProblem(Component vehicle)
        {
            var door = Door(vehicle);
            if (door == null || door.GetSeatCount() == 0) return ModMoveStatus.NotAVehicle;
            if (!OnNetwork(vehicle) || Replaced(vehicle)) return ModMoveStatus.VehicleGone;
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int FreeSeats(Component vehicle)
        {
            var door = Door(vehicle);
            return door.GetSeatCount() - door.GetControllersInVehicleCount();
        }

        /// <summary>Why this player doesn't get that seat now; null when they do.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ModMoveStatus? SeatProblem(object controller, Component vehicle, ModVehicleSeat seat)
        {
            var problem = VehicleProblem(vehicle);
            if (problem.HasValue) return problem;
            var door = Door(vehicle);
            bool driven = door.GetDriverController();
            if (seat == ModVehicleSeat.Driver && driven) return ModMoveStatus.SeatTaken;
            if (door.GetControllersInVehicleCount() >= door.GetSeatCount()) return ModMoveStatus.SeatTaken;
            if (seat == ModVehicleSeat.Passenger && !driven) return ModMoveStatus.SeatRefused;
            var pc = (PlayerController)controller;
            if (door.IsLocked(pc) || !LetsIn(door, pc)) return ModMoveStatus.SeatRefused;
            return null;
        }

        /// <summary>
        /// Tells every joined PC once more what this player's controller follows. Out of one seat and into the next in the same
        /// millisecond: their game drops the second message (equal timestep) and thinks they're on foot. Sends the state of now.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void TellTransform(object controller) => ModInterop.Call(informTransform, (PlayerController)controller);

        private static bool LetsIn(ActionEnterExitInteract door, PlayerController pc) => availableNoInteract != null
            ? (bool)ModInterop.Call(availableNoInteract, door, pc)
            : door.IsAvaliableToEnter(pc);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Locked(object controller, Component vehicle) => Door(vehicle).IsLocked((PlayerController)controller);

        /// <summary>The controllers in the vehicle's seats, in seat order.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<object> Riders(Component vehicle)
        {
            var riders = new List<object>();
            var seats = Door(vehicle).GetSeats();
            for (int i = 0; i < seats.Length; i++)
            {
                var occupier = seats[i].GetOccupier();
                if (occupier) riders.Add(occupier);
            }
            return riders;
        }

        /// <summary>Whether one of the vehicle's seats holds this player.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SitsAmong(object controller, Component vehicle)
        {
            int id = ((PlayerController)controller).GetInstanceID();
            foreach (var rider in Riders(vehicle))
                if (((PlayerController)rider).GetInstanceID() == id) return true;
            return false;
        }

        /// <summary>The vehicle the host's copy of this player's interactor says they're in; null on foot or in something else.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Component SitsIn(object controller)
        {
            var interactor = ((PlayerController)controller).GetPlayerControllerInteractor();
            if (interactor == null || !interactor.HasEnteredAction()) return null;
            var door = EnteredVehicle(interactor);
            if (door == null) return null;
            var v = door.GetComponentInParent<PlayerVehicle>();
            return v ? v : null;
        }

        /// <summary>The game's own request; on the host it runs at once.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Enter(object controller, Component vehicle) => Door(vehicle).RequestEnter((PlayerController)controller);

        /// <summary>Everyone across, seat order kept. A vehicle's knockout for leaving at speed is off for the call.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Transfer(Component from, Component to)
        {
            var old = Door(from);
            var guard = Guard();
            if (guard == null) { ActionEnterExitInteract.Transfer(old, Door(to)); return; }
            bool was = guard[old];
            try
            {
                old.SetShouldKnockoutbPlayerIfGoingFast(false);
                ActionEnterExitInteract.Transfer(old, Door(to));
            }
            finally { old.SetShouldKnockoutbPlayerIfGoingFast(was); }
        }

        /// <summary>Gives a player's keys back when the game moved them out without saying so.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void TellExited(object controller, Component vehicle) => Door(vehicle).ServerSuccessfullyExited((PlayerController)controller);

        /// <summary>Unhitched, switched off and hidden on every PC.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void PutAway(Component vehicle)
        {
            WorldObjectsFeature.Unhitch(vehicle.gameObject);
            ((PlayerVehicle)vehicle).ServerSetGameObjectActive(false);
        }

        // ---- a vehicle that goes on (MovePlayers with a speed) ----

        // The game keeps both in lists: every call here is made once, under the owner's own key.

        /// <summary>Kept awake and still until <see cref="LetGo"/>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Hold(Component vehicle, object owner)
        {
            var v = (PlayerVehicle)vehicle;
            var key = GameTypes.Key(owner);
            v.AddNotAllowedOptimizationHandle(key);
            v.SetLockMovement(key, true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LetGo(Component vehicle, object owner) => ((PlayerVehicle)vehicle).SetLockMovement(GameTypes.Key(owner), false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AllowOptimization(Component vehicle, object owner) =>
            ((PlayerVehicle)vehicle).RemoveNotAllowedOptimizationHandle(GameTypes.Key(owner));

        /// <summary>Where the pilot's input points; null when it isn't a plane.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float? PilotYaw(Component vehicle)
        {
            var input = vehicle.GetComponentInChildren<PlayerPlaneInput>();
            return input ? input.GetLatestInput().yRotationAngle : (float?)null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool HasDriver(Component vehicle) => Door(vehicle).GetDriverController();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Rigidbody MainBody(Component vehicle)
        {
            var movement = vehicle.GetComponentInChildren<PlayerVehicleMovement>();
            var body = movement ? movement.GetRigidbody() : null;
            return body ? body : vehicle.GetComponentInChildren<Rigidbody>();
        }

        /// <summary>The way the nose points, around the up axis.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float Heading(Component vehicle) => MainBody(vehicle).rotation.eulerAngles.y;

        /// <summary>
        /// The speed, the way the nose points. A plane takes its speed from the body only when it is switched on, so it is switched
        /// off and on afterwards. Nothing else is: that turns a car's engine off.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Push(Component vehicle, float speed)
        {
            var main = MainBody(vehicle);
            bool plane = PilotYaw(vehicle).HasValue;
            var velocity = main.rotation * Vector3.forward * speed;
            if (!plane) velocity.y = 0f;
            foreach (var body in vehicle.GetComponentsInChildren<Rigidbody>())
                if (!body.isKinematic) body.velocity = velocity;
            main.velocity = velocity;
            if (!plane) return;
            var v = (PlayerVehicle)vehicle;
            v.SetVehicleEnabled(false);
            v.SetVehicleEnabled(true);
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
            if (!w) return true;
            var chunk = WorldManager.WorldToChunkSpace(new Vector3(position.x, 0f, position.z));
            return w.IsSceneChunkLoaded(chunk) && !SquareWatch.Leaving(w.GetSceneByChunk(chunk));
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
        /// game measures hip to feet before it turns the hip upright. Out of a seat the legs are still stretched as in the seat: they're
        /// put straight too, or the player ends up beside the place.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void MoveAndLand(object controller, Vector3 position, Quaternion rotation, bool fromSeat)
        {
            var ch = Character(controller);
            var movement = ch.GetPlayerCharacterMovement();
            bool noclip = movement && movement.IsNoClipEnabled();
            if (noclip) movement.SetNoClipEnabled(false);
            try
            {
                var ragdoll = ch.GetRagdollController();
                bool wake = ragdoll && !ragdoll.IsActiveRagdoll() && !StateLocked(ch);
                bool straighten = wake || (fromSeat && ragdoll && ragdoll.IsActiveRagdoll());
                if (wake) ragdoll.Wakeup(true);
                ch.SetPlayerPositionAndRotation(position, rotation, true);
                if (straighten) ch.GetPlayerBody().ResetBodyPose();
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
