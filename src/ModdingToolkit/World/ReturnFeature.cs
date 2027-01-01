using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Back from the empty world, players start where they left the island from: a postfix on the game's choice of the first
    /// spawn place, on the host, so players without mods come along. The places are in memory only. With any doubt the game's
    /// own place stays.
    /// </summary>
    internal static class ReturnFeature
    {
        private const string Log = "[empty world] ";
        private const float GroundReach = 100f, KeptMost = 120f, KeptAlive = 5f;

        private struct Spot
        {
            internal Vector3 At;
            internal float Yaw;
        }

        private static readonly ReturnRules.Book<Spot> Book = new ReturnRules.Book<Spot>();
        private static readonly Dictionary<(bool, uint, int), PlayerCharacterSpawnPoint> Points = new Dictionary<(bool, uint, int), PlayerCharacterSpawnPoint>();
        private static readonly List<Vector2Int> Squares = new List<Vector2Int>();
        private static readonly HashSet<(bool, uint, int)> Told = new HashSet<(bool, uint, int)>();
        private static ReturnRules.Stage stage;
        private static string island;   // the island's scene as it was named when the places were taken
        private static bool sceneIn;
        private static float until, doneAt;
        private static PluginBase toolkit;
        private static PatchGroup group;

        /// <summary>For the self-test: added to every remembered height.</summary>
        internal static float TestLift;

        internal static void Init(PluginBase plugin)
        {
            toolkit = plugin;
            NetFeature.SessionChanged += Drop;
            WorldEvents.UnloadingHandlers += _ => Unload();
        }

        private static (bool, uint, int) Of(ModPlayer p) => (p.IsLocal, p.ConnectionId, p.LocalPlayerId);

        internal static ModPlayerPlace? LeftFrom(ModPlayer player)
        {
            if (player == null) throw new ArgumentNullException(nameof(player));
            if (!NetFeature.OnMain || !Net.IsAuthority || !Book.TryLeft(Of(player), out var spot)) return null;
            return new ModPlayerPlace { Position = spot.At, Yaw = spot.Yaw };
        }

        // ------------------------------------------------------------------ leaving the island

        /// <summary>Right before the host loads the empty world.</summary>
        internal static void Take()
        {
            try
            {
                Drop();
                if (!Net.IsAuthority) return;
                island = IslandPath();
                if (string.IsNullOrEmpty(island))
                {
                    ModdingToolkitPlugin.LogSource?.LogWarning(Log + "the island's scene can't be named: everybody comes back at the game's own place");
                    return;
                }
                Patch();
                foreach (var player in Net.Players)
                {
                    try { Note(player); }
                    catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(Log + player.Name + "'s place isn't remembered: " + e); }
                }
                stage = ReturnRules.Stage.Left;
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(Log + "remembering the places failed: " + e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string IslandPath()
        {
            var data = HawkSceneManager.GetActiveSceneData();
            return data?.GetPathRaw();
        }

        private static void Patch()
        {
            if (group == null)
                group = ModPatches.Group(toolkit, "empty world way back", g =>
                    g.Patch(g.Method(typeof(FreemodeGamemode), "GetPlayerSpawnPoint", typeof(PlayerController)),
                        postfix: new HarmonyMethod(typeof(ReturnFeature), nameof(Postfix))));
            if (!group.Active)
                ModdingToolkitPlugin.LogSource?.LogWarning(Log + "everybody comes back at the game's own place: " + group.Error);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Note(ModPlayer player)
        {
            var controller = ModInterop.As<PlayerController>(player.GameController);
            var character = controller ? controller.GetPlayerCharacter() : null;
            if (!character) return;
            var hips = character.GetPlayerPosition();
            if (!WorldObjectsFeature.Ground(hips + Vector3.up * 0.5f, GroundReach, out float height))
            {
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + "'s place isn't remembered: no ground under " + hips.ToString("F1"));
                return;
            }
            var ground = new Vector3(hips.x, height, hips.z);
            // A swimmer: the water's surface over the ground. The sea's trigger ends above the sea floor, so both are asked.
            var feet = character.GetCenterFeetPosition();
            float here = DeepWater.Over(feet);
            float water = Mathf.Max(DeepWater.Over(ground), here > 0f ? feet.y + here - height : 0f);
            bool dead = player.IsDead == true, cutscene = player.InCutscene == true, race = controller.GetRespawnSystem() != null;
            if (!ReturnRules.Kept(dead, cutscene, race, water))
            {
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + "'s place isn't remembered"
                    + (dead ? ": dead" : cutscene ? ": in a cutscene" : race ? ": in a race" : ": in deep water"));
                return;
            }
            float yaw = character.GetPlayerRotation().eulerAngles.y;
            Book.Add(Of(player), new Spot { At = ground, Yaw = yaw });
            ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + " (" + player.Id + ") leaves from " + ground.ToString("F1"));
        }

        // ------------------------------------------------------------------ loads

        /// <summary>A Single scene starts to load; <paramref name="path"/> names it, null when it couldn't be read.</summary>
        internal static void Loading(string path)
        {
            if (stage == ReturnRules.Stage.None && Book.Count == 0) return;
            var coming = path == null ? ReturnRules.Coming.Other
                : string.Equals(path, EmptyWorldGame.Address, StringComparison.Ordinal) ? ReturnRules.Coming.Empty
                : string.Equals(path, island, StringComparison.Ordinal) ? ReturnRules.Coming.Island : ReturnRules.Coming.Other;
            var next = ReturnRules.Loading(stage, coming);
            if (next == ReturnRules.Stage.None)
            {
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + "the remembered places are dropped: loading '" + path + "' (the island is '" + island + "')");
                Drop();
            }
            else stage = next;
        }

        /// <summary>A Single scene is in.</summary>
        internal static void SceneIn()
        {
            if (stage != ReturnRules.Stage.Back || sceneIn) return;
            sceneIn = true;
            until = Time.realtimeSinceStartup + KeptMost;
            doneAt = -1f;
            // The game waits for these before it spawns anybody.
            foreach (var spot in Book.Waiting())
            {
                try { Keep(spot.At); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(Log + "loading a remembered place ahead failed: " + e); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Keep(Vector3 place)
        {
            if (!UnitySingleton<WorldManager>.InstanceExists)
            {
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + "no world manager yet: the remembered places aren't loaded ahead");
                return;
            }
            var world = UnitySingleton<WorldManager>.Instance;
            var square = WorldManager.WorldToChunkSpace(place);
            if (Squares.Contains(square) || !world.IsChunkValid(square)) return;
            // Noted first: the add is the call's first step, so it needs its remove even if the loading throws.
            Squares.Add(square);
            world.AddKeepChunkLoaded(square);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Unkeep(Vector2Int square)
        {
            if (UnitySingleton<WorldManager>.InstanceExists) UnitySingleton<WorldManager>.Instance.RemoveKeepChunkLoaded(square);
        }

        private static void Release()
        {
            while (Squares.Count > 0)
            {
                var square = Squares[Squares.Count - 1];
                Squares.RemoveAt(Squares.Count - 1);   // exactly one remove for each add, also when it fails
                try { Unkeep(square); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(Log + "releasing a map square failed: " + e); }
            }
        }

        /// <summary>A guest left. Main thread.</summary>
        internal static void Gone(uint connection) => Book.Gone(connection);

        // Called once a second: a place is used up once its player is there.
        internal static void Tick()
        {
            if (stage != ReturnRules.Stage.Back || !sceneIn) return;
            float now = Time.realtimeSinceStartup;
            foreach (var player in Net.Players)
                if (PlayerMovesGame.HasCharacter(player.GameController)) Book.Spawned(Of(player));
            if (now >= until) Book.Expire();
            if (Squares.Count == 0) return;
            if (doneAt < 0f && Book.Waiting().Count == 0) doneAt = now + KeptAlive;
            if (doneAt >= 0f && now >= doneAt || now >= until) Release();
        }

        // ------------------------------------------------------------------ the spawn

        // A throw here would mean the player never comes: everything is inside the try, and __result is set last.
        private static void Postfix(PlayerController __0, ref PlayerCharacterSpawnPoint __result)
        {
            try
            {
                if (stage != ReturnRules.Stage.Back || !NetFeature.IsAuthority() || __0 == null) return;
                var player = Players.For(__0);
                if (player == null) return;
                var who = Of(player);
                if (PlayerMovesGame.HasCharacter(player.GameController) && Book.Spawned(who)) return;
                if (!Book.TryAsk(who, out var spot)) return;
                if (!Free(spot.At, out var at))
                {
                    if (Told.Add(who))
                        ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + " (" + player.Id + "): nothing free at " + spot.At.ToString("F1")
                            + ", so the game's own place (logged once)");
                    return;
                }
                var point = Point(who, at, spot.Yaw);
                if (point == null) return;
                __result = point;
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + " (" + player.Id + ") comes back at " + at.ToString("F1"));
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("return:postfix", Log + "the game's own place stays (logged once): " + e); }
        }

        // Ground at the remembered height with room to stand, at the place itself or up to 3 m aside with no wall between.
        private static bool Free(Vector3 left, out Vector3 at)
        {
            left.y += TestLift;
            foreach (var (x, z) in ReturnRules.Offsets())
            {
                var spot = new Vector3(left.x + x, left.y, left.z + z);
                bool found = WorldObjectsFeature.Ground(spot + Vector3.up * 0.6f, 1.2f, out float height);
                if (!ReturnRules.SameHeight(found, height, left.y)) continue;
                spot.y = height;
                if (!WorldObjectsFeature.StandingRoom(spot)) continue;
                if ((x != 0f || z != 0f) && WorldObjectsFeature.WallBetween(left + Vector3.up, spot + Vector3.up)) continue;
                at = spot + Vector3.up * 0.1f;
                return true;
            }
            at = default;
            return false;
        }

        // Kept until the world unloads: the game calls for it again after the spawn.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlayerCharacterSpawnPoint Point((bool, uint, int) who, Vector3 at, float yaw)
        {
            var turned = Quaternion.Euler(0f, yaw, 0f);
            if (Points.TryGetValue(who, out var point) && point != null)
            {
                point.gameObject.transform.SetPositionAndRotation(at, turned);
                return point;
            }
            point = SpawnPoints.Make("ModReturn", at, turned);
            if (point != null) Points[who] = point;
            return point;
        }

        // ------------------------------------------------------------------ the end

        private static void Unload()
        {
            Release();
            try
            {
                foreach (var point in Points.Values)
                    if (point != null) UnityEngine.Object.Destroy(point.gameObject);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(Log + "cleaning up the way back failed: " + e); }
            Points.Clear();
        }

        private static void Drop()
        {
            stage = ReturnRules.Stage.None;
            sceneIn = false;
            Book.Clear();
            Told.Clear();
            Unload();
        }
    }
}
