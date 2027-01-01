// One PC's test of squares whose old scene is still going (0.9.0): from the square at C to a far place and back, with a
// mod that keeps a chair at C whenever AreaAt answers there. Linked into ToolkitSelfTest and TwoPcTest.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CwanTestShared
{
    internal sealed class SquareTrips
    {
        internal const string Chair = "5503a82a781bf4a418e9412b2ed7b202";   // Prop_Chair_02
        private static readonly Vector2Int Square = new Vector2Int(-12, 7);   // C's

        internal Vector3 C = new Vector3(-1114f, 0f, 703f), F = new Vector3(233f, 0f, 237f), Spot;

        private readonly ModPlayer player;
        private readonly Action<Vector3, Action<ModMoveResult>> teleport;

        // The trip under way, or the last one.
        internal readonly List<ModWorldObject> Made = new List<ModWorldObject>();
        internal ModWorldObject Held;   // the mod's chair
        internal bool Left, Bounced, OldScene, ChunkLoaded, SameSceneLater;
        internal bool GapMet;   // the square was on the game's list while its old scene was still loaded
        internal int NotPut;    // chairs whose PutDown didn't answer Done
        internal float BackAfter, MoveSeconds;
        internal int LoadBefore, LoadAfter;
        internal ModMoveResult Back;
        private string scene;
        private int before;
        private bool ticking, returning, pending;
        private float returned;

        internal SquareTrips(ModPlayer player, Action<Vector3, Action<ModMoveResult>> teleport)
        {
            this.player = player;
            this.teleport = teleport;
        }

        internal int Lost => Made.Count(o => !o.IsValid);
        internal string Show => $"left {Left}, made {Made.Count}, lost {Lost}, not put down {NotPut}, gap met {GapMet}, old scene {OldScene}, back after {BackAfter:F1} s, "
            + $"scene load {LoadBefore} -> {LoadAfter}, move {Back} in {MoveSeconds:F1} s, chunk loaded {ChunkLoaded}, same scene 5 s later {SameSceneLater}";

        private static bool Listed(bool kept)
        {
            var set = new HashSet<Vector2Int>();
            if (kept) ModWorld.KeptSquares(set); else ModWorld.LoadedSquares(set);
            return set.Contains(Square);
        }

        private static int Handle(string name) => name == null ? 0 : SceneManager.GetSceneByName(name).handle;

        private IEnumerator Until(Func<bool> done, float limit)
        {
            float t0 = Time.realtimeSinceStartup;
            while (true)
            {
                if (ticking) Tick();
                if (done() || Time.realtimeSinceStartup - t0 > limit) yield break;
                yield return null;
            }
        }

        private IEnumerator Go(Vector3 to)
        {
            bool answered = false;
            teleport(to, r => answered = true);
            yield return Until(() => answered, 30f);
        }

        // There from high up, then onto the ground found once the place is loaded.
        internal IEnumerator Find(Vector3 column, Action<Vector3?> got)
        {
            yield return Go(column + Vector3.up * 150f);
            yield return Until(() => false, 3f);
            if (!ModWorldObjects.Ground(column + Vector3.up * 300f, 400f, out float height)) { got(null); yield break; }
            var at = new Vector3(column.x, height, column.z);
            yield return Go(at + Vector3.up * 0.1f);
            yield return Until(() => false, 3f);
            got(at);
        }

        /// <summary>Finds the ground at both places and ends at C. False to <paramref name="got"/>: no ground.</summary>
        internal IEnumerator Prepare(Action<bool> got)
        {
            Vector3? c = null, f = null;
            yield return Find(F, x => f = x);
            yield return Find(C, x => c = x);
            if (!c.HasValue || !f.HasValue) { got(false); yield break; }
            C = c.Value;
            F = f.Value;
            var beside = C + new Vector3(3f, 0f, 0f);
            Spot = beside + Vector3.up * ((ModWorldObjects.Ground(beside + Vector3.up * 3f, 10f, out float h) ? h - C.y : 0f) + 0.6f);
            got(true);
        }

        private void Tick()
        {
            if (!GapMet && before != 0 && Listed(false))
            {
                var old = SceneManager.GetSceneByName(scene);
                GapMet = old.isLoaded && old.handle == before;
            }
            var name = ModWorld.AreaAt(C);
            if (name == null) return;
            if (returning && BackAfter < 0f) BackAfter = Time.realtimeSinceStartup - returned;
            if (before != 0 && Handle(name) == before) OldScene = true;
            Keep();
        }

        /// <summary>As a mod does: no living chair and a square there, so one is spawned and put down.</summary>
        internal void Keep()
        {
            if (pending || (Held != null && Held.IsValid) || ModWorld.AreaAt(C) == null) return;
            pending = true;
            ModWorldObjects.Spawn(Chair, Spot, Quaternion.identity, (r, o) =>
            {
                pending = false;
                if (r != ModRespawnResult.Done || o == null) return;
                Held = o;
                Made.Add(o);
                o.PutDown(Spot, Quaternion.identity, x => { if (x != ModRespawnResult.Done) NotPut++; });
            });
        }

        // Straight there, without a move's wait for the square.
        private void Jump(Vector3 to)
        {
            var pc = player.GameController as PlayerController;
            var ch = pc ? pc.GetPlayerCharacter() : null;
            if (ch) ch.SetPlayerPositionAndRotation(to + Vector3.up, Quaternion.identity, true);
        }

        /// <summary>
        /// Starts and ends at C. <paramref name="wait"/>: seconds between the square leaving the game's list and the way back.
        /// <paramref name="bounces"/>: times the player is at C and away again before its scene is there.
        /// </summary>
        internal IEnumerator Trip(float wait, int bounces)
        {
            ticking = returning = false;
            Made.Clear();
            Held = null;
            Left = OldScene = ChunkLoaded = SameSceneLater = GapMet = false;
            NotPut = 0;
            Bounced = true;
            BackAfter = -1f;
            Back = null;
            yield return Until(() => !Listed(true), 20f);
            scene = ModWorld.AreaAt(C);
            before = Handle(scene);
            LoadBefore = scene == null ? 0 : ModWorldObjects.SceneLoad(scene);
            yield return Go(F);
            yield return Until(() => !Listed(false), 60f);
            Left = !Listed(false);
            ticking = true;
            yield return Until(() => false, wait);
            for (int i = 0; i < bounces; i++)
            {
                Jump(C);
                yield return Until(() => Listed(false), 10f);
                Bounced &= Listed(false);
                Jump(F);
                yield return Until(() => !Listed(false), 30f);
                Bounced &= !Listed(false);
            }
            returning = true;
            returned = Time.realtimeSinceStartup;
            int under = 0;
            teleport(C, r =>
            {
                Back = r;
                MoveSeconds = Time.realtimeSinceStartup - returned;
                ChunkLoaded = KitProbe.MoveLastChunkLoaded();
                under = Handle(ModWorld.AreaAt(C));
            });
            yield return Until(() => Back != null, 30f);
            yield return Until(() => false, 5f);
            SameSceneLater = under != 0 && Handle(ModWorld.AreaAt(C)) == under;
            yield return Until(() => false, 5f);
            // Left before it had loaded: a slow queue may not have brought the square yet.
            yield return Until(() => Made.Count > 0, 30f);
            LoadAfter = scene == null ? 0 : ModWorldObjects.SceneLoad(scene);
            ticking = false;
        }
    }
}
