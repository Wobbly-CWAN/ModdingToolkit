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
        private static bool cutsceneMissing, warned;
        // Players a read saw dead whose character has gone since: dead until a live character shows up. Per session.
        private static readonly HashSet<uint> SeenDead = new HashSet<uint>();
        private static bool hooked;

        private static bool Usable(ModPlayer p)
        {
            if (p == null || !NetFeature.OnMain || !p.IsValid) return false;
            if (!hooked) { hooked = true; NetFeature.SessionChanged += () => SeenDead.Clear(); }
            return true;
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

        internal static bool? Dead(ModPlayer p)
        {
            var d = Read(p, GameDead);
            if (!Usable(p)) return null;
            if (d == true) { SeenDead.Add(p.NetworkId); return true; }
            if (d == false) { SeenDead.Remove(p.NetworkId); return false; }
            // No character: dead and waiting to respawn if a read saw this player dead, else unknown (not spawned yet,
            // an arcade game, or a death nobody read in the seconds before the game removed the character).
            return SeenDead.Contains(p.NetworkId) ? true : (bool?)null;
        }

        internal static bool? KnockedOut(ModPlayer p)
        {
            // The game sets the flag on the host only; a client reads false for everyone, its own players included.
            if (!NetFeature.IsAuthority()) return null;
            return Read(p, GameKnockedOut);
        }

        internal static bool? InVehicle(ModPlayer p) => Read(p, GameInVehicle);

        internal static bool? InWater(ModPlayer p) => Read(p, GameInWater);

        internal static bool? InCutscene(ModPlayer p)
        {
            // The owner sets it and tells the host; nobody tells other clients.
            if (cutsceneMissing || !p.IsLocal && !NetFeature.IsAuthority()) return null;
            if (!Usable(p)) return null;
            try { return GameInCutscene(p.GameController); }
            catch (MissingMethodException) { cutsceneMissing = true; return null; }   // 0.9.6.5 doesn't track it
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
        private static bool? GameInVehicle(object controller)
        {
            var pc = (PlayerController)controller;
            var ch = Character(controller);
            if (ch == null) return null;
            var follows = pc.GetPlayerTransform();
            var body = ch.GetPlayerTransform();
            if (!follows || !body) return null;
            return follows != body;   // seated, the controller follows the vehicle's root (synced to every machine)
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
