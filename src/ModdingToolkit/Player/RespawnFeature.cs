using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Behind <see cref="ModPlayerRespawns"/>: the postfix on the game's choice of a respawn place, and loading it ahead.</summary>
    internal static class RespawnFeature
    {
        private const string Log = "[respawn] ";
        private const float KeptAlive = 5f, KeptMost = 20f;

        private sealed class Offered : IDisposable
        {
            internal PluginBase Mod;
            internal Func<ModPlayerRespawn, Vector3?> Soon;
            internal Func<ModPlayerRespawn, ModPlayerPlace?> Place;
            public void Dispose() => Offers.Remove(this);
        }

        private sealed class Kept
        {
            internal uint Player;
            internal Vector2Int Square;
            internal float Until;
            internal bool Alive;
        }

        private static readonly List<Offered> Offers = new List<Offered>();
        private static readonly List<Kept> Squares = new List<Kept>();
        private static readonly HashSet<uint> Dead = new HashSet<uint>();
        private static readonly Dictionary<uint, Vector3> LastAt = new Dictionary<uint, Vector3>();
        private static readonly Dictionary<int, PlayerCharacterSpawnPoint> Points = new Dictionary<int, PlayerCharacterSpawnPoint>();
        private static readonly HashSet<PluginBase> Told = new HashSet<PluginBase>();
        private static PluginBase toolkit;
        private static PatchGroup group;
        private static bool failed;

        internal static bool Available => group != null && group.Active;

        internal static void Init(PluginBase plugin)
        {
            toolkit = plugin;
            ModWorld.Unloading += _ => Forget();
        }

        internal static IDisposable Offer(PluginBase mod, ModPlayerRespawnOffer what)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (what == null) throw new ArgumentNullException(nameof(what));
            if (what.Place == null) throw new ArgumentException("Place is required.", nameof(what));
            if (group == null && toolkit != null)
                group = ModPatches.Group(toolkit, "respawn places", g =>
                    g.Patch(g.Method(typeof(FreemodeGamemode), "GetPlayerRespawnPoint", typeof(PlayerController)),
                        postfix: new HarmonyMethod(typeof(RespawnFeature), nameof(Postfix))));
            var offer = new Offered { Mod = mod, Soon = what.Soon, Place = what.Place };
            Offers.Add(offer);
            return offer;
        }

        // A throw here would mean the player never comes back: everything is inside the try, and __result is set last.
        private static void Postfix(PlayerController __0, ref PlayerCharacterSpawnPoint __result)
        {
            try
            {
                if (Offers.Count == 0 || !NetFeature.IsAuthority() || __0 == null) return;
                var player = Players.For(__0);
                if (player == null || !player.IsLocal || !Died(__0, out var body)) return;
                var game = GamePlace(__result);
                var death = new ModPlayerRespawn(player, body, game);
                foreach (var offer in Offers.ToList())
                {
                    ModPlayerPlace? answer;
                    try { answer = offer.Place(death); }
                    catch (Exception e) { Blame(offer.Mod, e); continue; }
                    if (!(answer is ModPlayerPlace at) || !Finite(at.Position) || !Finite(at.Yaw)) continue;
                    var point = Point(player.LocalIndex, at);
                    if (point == null) return;
                    __result = point;
                    string theirs = game is Vector3 g ? g.ToString("F1") : "none";
                    ModdingToolkitPlugin.LogSource?.LogInfo(Log + player + ": body at " + body.ToString("F1") + ", the game's place " + theirs
                        + ", " + Callbacks.Name(offer.Mod) + "'s " + at.Position.ToString("F1"));
                    return;
                }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("respawn:postfix", Log + "the game's own place stays (logged once): " + e); }
        }

        // Dead, with a body, and nothing else that has its own place for them: a mission's restart, a job.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Died(PlayerController controller, out Vector3 body)
        {
            body = default;
            var character = controller.GetPlayerCharacter();
            if (!character || !character.IsDead()) return false;
            if (controller.GetRespawnSystem() != null) return false;
            var job = controller.GetPlayerControllerEmployment();
            if (job != null && job.IsAlreadyOnAJob()) return false;
            body = character.GetPlayerPosition();
            return Finite(body);
        }

        // Never spawnPoint.transform: the class hides it with a private field that's null at first.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3? GamePlace(PlayerCharacterSpawnPoint point) =>
            point != null ? point.GetSpawnTransform().position : (Vector3?)null;

        // Kept until the world unloads: the game calls it again after the spawn.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlayerCharacterSpawnPoint Point(int localIndex, ModPlayerPlace at)
        {
            var turned = Quaternion.Euler(0f, at.Yaw, 0f);
            if (Points.TryGetValue(localIndex, out var point) && point != null)
            {
                point.gameObject.transform.SetPositionAndRotation(at.Position, turned);
                return point;
            }
            var go = new GameObject("ModRespawn");
            go.transform.SetPositionAndRotation(at.Position, turned);
            point = ModInterop.AddComponent<PlayerCharacterSpawnPoint>(go);
            if (point != null) Points[localIndex] = point;
            return point;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);

        private static void Blame(PluginBase mod, Exception e)
        {
            if (Told.Add(mod)) ModdingToolkitPlugin.LogSource?.LogError($"{Log}{Callbacks.Name(mod)}'s respawn place failed (logged once): {e}");
        }

        // ------------------------------------------------------------------ loading ahead

        internal static void Tick()
        {
            if (Offers.Count == 0 && Squares.Count == 0) return;
            try { Step(); }
            catch (Exception e)
            {
                if (!failed) ModdingToolkitPlugin.LogSource?.LogWarning(Log + "loading a place ahead failed (logged once): " + e);
                failed = true;
            }
        }

        private static void Step()
        {
            float now = Time.realtimeSinceStartup;
            foreach (var player in Net.LocalPlayers)
            {
                uint id = player.NetworkId;
                var dead = player.IsDead;
                if (dead == false)
                {
                    Dead.Remove(id);
                    if (player.Position is Vector3 here) LastAt[id] = here;
                    foreach (var kept in Squares)
                    {
                        if (kept.Player != id || kept.Alive) continue;
                        kept.Alive = true;
                        kept.Until = Mathf.Min(kept.Until, now + KeptAlive);
                    }
                }
                else if (dead == true && Dead.Add(id) && NetFeature.IsAuthority())
                {
                    // A death that removes the body at once leaves only where they were last.
                    if (player.Position is Vector3 body || LastAt.TryGetValue(id, out body)) Ahead(player, body, now);
                }
            }
            for (int i = Squares.Count - 1; i >= 0; i--)
                if (now >= Squares[i].Until) Release(i);
        }

        private static void Ahead(ModPlayer player, Vector3 body, float now)
        {
            foreach (var offer in Offers.ToList())
            {
                if (offer.Soon == null) continue;
                Vector3? at;
                try { at = offer.Soon(new ModPlayerRespawn(player, body, null)); }
                catch (Exception e) { Blame(offer.Mod, e); continue; }
                if (!(at is Vector3 place) || !Finite(place)) continue;
                Keep(player.NetworkId, place, now);
                return;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Keep(uint player, Vector3 place, float now)
        {
            if (!UnitySingleton<WorldManager>.InstanceExists) return;
            var world = UnitySingleton<WorldManager>.Instance;
            var square = WorldManager.WorldToChunkSpace(place);
            if (!world.IsChunkValid(square)) return;
            // Noted first: the add is the call's first step, so it needs its remove even if the loading throws.
            Squares.Add(new Kept { Player = player, Square = square, Until = now + KeptMost });
            world.AddKeepChunkLoaded(square);
        }

        private static void Release(int i)
        {
            var square = Squares[i].Square;
            Squares.RemoveAt(i);   // exactly one remove for each add, also when it fails
            Unkeep(square);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Unkeep(Vector2Int square)
        {
            if (UnitySingleton<WorldManager>.InstanceExists) UnitySingleton<WorldManager>.Instance.RemoveKeepChunkLoaded(square);
        }

        private static void Forget()
        {
            try
            {
                while (Squares.Count > 0) Release(Squares.Count - 1);
                foreach (var point in Points.Values)
                    if (point != null) UnityEngine.Object.Destroy(point.gameObject);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(Log + "cleaning up at the world's end failed: " + e); }
            Points.Clear();
            Dead.Clear();
            LastAt.Clear();
        }
    }
}
