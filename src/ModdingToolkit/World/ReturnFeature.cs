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
        private const float GroundReach = 100f, KeptMost = 120f, KeptAlive = 5f, KeepAround = 4f;

        private struct Spot
        {
            internal Vector3 At;     // on the ground: where the player is put back
            internal Vector3 Feet;   // where they stood, also on a mod's floor: LeftFrom's answer
            internal float Yaw;
        }

        private static readonly ReturnRules.Book<Spot> Book = new ReturnRules.Book<Spot>();
        private static readonly Dictionary<(bool, uint, int), Vector3> Given = new Dictionary<(bool, uint, int), Vector3>();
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
            return new ModPlayerPlace { Position = spot.Feet, Yaw = spot.Yaw };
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
            var feet = character.GetCenterFeetPosition();
            bool found = WorldObjectsFeature.Ground(hips + Vector3.up * 0.5f, GroundReach, out float height);
            var ground = new Vector3(hips.x, found ? height : feet.y, hips.z);
            // The water's surface over the ground. The sea's trigger ends above the sea floor, so both are asked.
            float here = DeepWater.Over(feet);
            float water = found ? Mathf.Max(DeepWater.Over(ground), here > 0f ? feet.y + here - height : 0f)
                : here > 0f ? float.MaxValue : 0f;
            bool dead = player.IsDead == true, cutscene = player.InCutscene == true, race = controller.GetRespawnSystem() != null;
            bool inside = Inside(hips + Vector3.up * 0.6f), swimming = ReturnRules.Swimming(here, water);
            if (!ReturnRules.Kept(dead, cutscene, race, inside, swimming))
            {
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + "'s place isn't remembered"
                    + (dead ? ": dead" : cutscene ? ": in a cutscene" : race ? ": in a race" : inside ? ": inside" : ": swimming"));
                return;
            }
            bool back = ReturnRules.PutBack(found, water);
            float yaw = character.GetPlayerRotation().eulerAngles.y;
            Book.Add(Of(player), new Spot { At = ground, Feet = feet, Yaw = yaw }, back);
            ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + " (" + player.Id + ") leaves from " + feet.ToString("F1")
                + (back ? ", ground at " + height.ToString("F1") : ", not put back there: " + (found ? "deep water below" : "no ground below")));
        }

        // A house, a cave or a sewer: the game's own volume for their light is at the head. Its floor is often not loaded
        // when the player spawns, and the walls then load around them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Inside(Vector3 head)
        {
            foreach (var c in Physics.OverlapSphere(head, 0.2f, ~0, QueryTriggerInteraction.Collide))
                if (c && c.GetComponent<AmbientTrigger>()) return true;
            return false;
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
            // The places up to 3 m aside can lie in the next square: a wall there has to be in before the spawn too.
            for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 1; z++)
                {
                    var square = WorldManager.WorldToChunkSpace(place + new Vector3(x * KeepAround, 0f, z * KeepAround));
                    if (Squares.Contains(square) || !world.IsChunkValid(square)) continue;
                    // Noted first: the add is the call's first step, so it needs its remove even if the loading throws.
                    Squares.Add(square);
                    world.AddKeepChunkLoaded(square);
                }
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
                if (!Free(who, spot.At, out var at))
                {
                    if (Told.Add(who))
                        ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + " (" + player.Id + "): nothing free at " + spot.At.ToString("F1")
                            + " yet; the game's own place unless a later ask finds room (logged once)");
                    return;
                }
                var point = Point(who, at, spot.Yaw);
                if (point == null) return;
                __result = point;
                Given[who] = at;
                ModdingToolkitPlugin.LogSource?.LogInfo(Log + player.Name + " (" + player.Id + ") comes back at " + at.ToString("F1"));
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("return:postfix", Log + "the game's own place stays (logged once): " + e); }
        }

        // Ground at the remembered height with room to stand, at the place itself or up to 3 m aside with no wall between.
        private static bool Free((bool, uint, int) who, Vector3 left, out Vector3 at)
        {
            left.y += TestLift;
            foreach (var (x, z) in ReturnRules.Offsets())
            {
                var spot = new Vector3(left.x + x, left.y, left.z + z);
                bool found = WorldObjectsFeature.Ground(spot + Vector3.up * 0.6f, 1.2f, out float height);
                if (!ReturnRules.SameHeight(found, height, left.y)) continue;
                spot.y = height;
                // The game spawns everybody in one frame, so the check for room doesn't see the player before.
                if (Given.Any(g => !g.Key.Equals(who) && ReturnRules.SameSpot(g.Value.x - spot.x, g.Value.y - spot.y, g.Value.z - spot.z))) continue;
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
            Given.Clear();
            Unload();
        }
    }
}
