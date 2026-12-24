using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The state reads behind <see cref="ModPlayer"/>'s nullable properties (knowledge/toolkit-0.4.md, "ModPlayer reads";
    /// evidence in scratch/toolkit-work/player-reads-evidence.md). Null always means "this machine can't know": no
    /// character, a flag the game keeps on another machine, a game version without it, or a read off the main thread.
    /// Each game call is its own method, so one a game version lacks fails alone.
    /// </summary>
    internal static class PlayerReads
    {
        private static bool cutsceneMissing, warned, eventsBroken;
        // Players who died and haven't respawned yet, by network id: the game removes a dead character within 0 to 2 s,
        // so after that this is the only record. Set by the game's death event (or a read that sees the dead character),
        // cleared by its spawn event, on every machine; emptied when the session changes.
        private static readonly HashSet<uint> SeenDead = new HashSet<uint>();
        // Controllers whose events are followed, by instance id (Players.For asks on every call; this keeps it one lookup).
        private static readonly HashSet<int> Watched = new HashSet<int>();
        private static bool hooked;

        private static void Hook()
        {
            if (hooked) return;
            hooked = true;
            NetFeature.SessionChanged += () => { SeenDead.Clear(); Watched.Clear(); };
        }

        private static bool Usable(ModPlayer p)
        {
            if (p == null || !NetFeature.OnMain || !p.IsValid) return false;
            Hook();
            return true;
        }

        /// <summary>
        /// Follows one controller's deaths and respawns. <see cref="Players.For"/> calls it every time (a controller first
        /// seen off the main thread is picked up on the next main-thread call), so a death is known even if no mod reads
        /// the player while it happens. Main thread; never throws.
        /// </summary>
        internal static void Watch(object controller)
        {
            if (eventsBroken || !NetFeature.OnMain || !(controller is UnityEngine.Object uo) || !uo) return;
            try
            {
                Hook();
                if (!Watched.Add(uo.GetInstanceID())) return;
                GameWatch(controller);
            }
            catch (Exception e)
            {
                eventsBroken = true;
                ModdingToolkitPlugin.LogSource?.LogWarning("[players] the game's death and spawn events can't be followed; IsDead knows a death only while the character is still there: " + e.Message);
            }
        }

        private static void Remember(object controller, bool dead)
        {
            var d = GameNet.Describe(controller);
            if (!d.HasNetworkId) return;
            if (dead) SeenDead.Add(d.NetworkId); else SeenDead.Remove(d.NetworkId);
        }

        private static T? Read<T>(ModPlayer p, Func<object, T?> read) where T : struct
        {
            if (!Usable(p)) return null;
            try { return read(p.GameController); }
            catch (Exception e)
            {
                if (!warned) { warned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[players] a player state read failed; it reads null (later failures aren't logged): " + e); }
                return null;
            }
        }

        internal static Vector3? Position(ModPlayer p) => Read(p, GamePosition);

        internal static float? Yaw(ModPlayer p) => Read(p, PlayerMovesGame.GameYaw);

        internal static bool? Dead(ModPlayer p)
        {
            var d = Read(p, GameDead);
            if (!Usable(p)) return null;
            if (d == true) { SeenDead.Add(p.NetworkId); return true; }
            if (d == false) { SeenDead.Remove(p.NetworkId); return false; }
            // No character: dead and waiting to respawn if the death was seen, else unknown (not spawned yet, an arcade
            // game, a respawn from the pause menu, or a death before this machine knew the player).
            return SeenDead.Contains(p.NetworkId) ? true : (bool?)null;
        }

        internal static bool? KnockedOut(ModPlayer p)
        {
            // The game sets the flag on the host only; a client reads false for everyone, its own players included.
            if (!Usable(p) || !NetFeature.IsAuthority()) return null;
            return Read(p, GameKnockedOut);
        }

        internal static bool? Seated(ModPlayer p) => Read(p, GameSeated);

        internal static bool? InWater(ModPlayer p) => Read(p, GameInWater);

        internal static bool? InCutscene(ModPlayer p)
        {
            // The owner sets it and tells the host; nobody tells other clients.
            if (cutsceneMissing || !Usable(p) || !p.IsLocal && !NetFeature.IsAuthority()) return null;
            try { return GameInCutscene(p.GameController); }
            catch (MissingMethodException)
            {
                cutsceneMissing = true;   // 0.9.6.5 doesn't track it
                ModdingToolkitPlugin.LogSource?.LogInfo("[players] this game version doesn't track cutscenes per player, so ModPlayer.InCutscene reads null.");
                return null;
            }
            catch (Exception e)
            {
                if (!warned) { warned = true; ModdingToolkitPlugin.LogSource?.LogWarning("[players] a player state read failed; it reads null (later failures aren't logged): " + e); }
                return null;
            }
        }

        // ---- the game calls ----

        private static PlayerCharacter Character(object controller)
        {
            var ch = ((PlayerController)controller).GetPlayerCharacter();
            return ch ? ch : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3? GamePosition(object controller)
        {
            var ch = Character(controller);
            return ch == null ? (Vector3?)null : ch.GetPlayerPosition();   // the body, not the vehicle it sits in
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool? GameDead(object controller)
        {
            var ch = Character(controller);
            return ch == null ? (bool?)null : ch.IsDead();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool? GameKnockedOut(object controller)
        {
            var ch = Character(controller);
            if (ch == null) return null;
            var rc = ch.GetRagdollController();
            return rc ? rc.IsKnockedout() : (bool?)null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void GameWatch(object controller)
        {
            var pc = (PlayerController)controller;
            // The client event comes from an RPC to everyone; the server one from the spawn itself, so the host has it for
            // certain. Both clear the same entry, so either or both firing is fine.
            pc.onPlayerSpawned -= GameDelegate.Keep<GameActionSpawn>((Action<PlayerController, PlayerCharacter>)OnSpawned);
            pc.onPlayerSpawned += GameDelegate.Keep<GameActionSpawn>((Action<PlayerController, PlayerCharacter>)OnSpawned);
            pc.onServerPlayerSpawned -= GameDelegate.Keep<GameActionSpawn>((Action<PlayerController, PlayerCharacter>)OnSpawned);
            pc.onServerPlayerSpawned += GameDelegate.Keep<GameActionSpawn>((Action<PlayerController, PlayerCharacter>)OnSpawned);
            WatchCharacter(pc.GetPlayerCharacter());
            var ch = pc.GetPlayerCharacter();
            if (ch && ch.IsDead()) Remember(pc, true);
        }

        private static void WatchCharacter(PlayerCharacter ch)
        {
            if (!ch) return;
            ch.onPlayerCharacterKilled -= GameDelegate.Keep<GameActionCharacter>((Action<PlayerCharacter>)OnKilled);
            ch.onPlayerCharacterKilled += GameDelegate.Keep<GameActionCharacter>((Action<PlayerCharacter>)OnKilled);
        }

        // The death runs on every machine (RPC_CLIENT_DEAD to all); the spawn on every machine through one event or the other.
        private static void OnSpawned(PlayerController pc, PlayerCharacter ch)
        {
            try { if (pc) Remember(pc, false); WatchCharacter(ch); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("players:spawned", "[players] following a respawn failed (logged once): " + e); }
        }

        private static void OnKilled(PlayerCharacter ch)
        {
            try { var pc = ch ? ch.GetPlayerController() : null; if (pc) Remember(pc, true); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("players:killed", "[players] following a death failed (logged once): " + e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool? GameSeated(object controller)
        {
            var pc = (PlayerController)controller;
            var ch = Character(controller);
            if (ch == null) return null;
            var follows = pc.GetPlayerTransform();
            var body = ch.GetPlayerTransform();
            if (!follows || !body) return null;
            return follows != body;   // seated anywhere (a vehicle, a bed, a swing): the controller follows the seat (synced to every machine)
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool? GameInWater(object controller)
        {
            var ch = Character(controller);
            if (ch == null) return null;
            var mv = ch.GetPlayerCharacterMovement();
            return mv ? mv.IsInWater() : (bool?)null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool? GameInCutscene(object controller)
        {
            var ch = Character(controller);
            return ch == null ? (bool?)null : ch.IsInCutscene();
        }
    }
}
