// 0.9.0, a square whose old scene is still going: this PC is the host, alone on the island.
using System;
using System.Collections;
using System.Linq;
using CwanTestShared;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private IEnumerator SquareChecks090()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || Net.Players.Count != Net.LocalPlayers.Count || ModWorld.Kind != WorldKind.Island)
            { Skip("squares", "needs the host alone on the island"); yield break; }
            ModWorldObjects.Track(this, new[] { SquareTrips.Chair });
            bool oldGame = GameInfo.Version != null && GameInfo.Version.Major < 1;   // 0.9.6.5 cancels the removal
            var home = p.Position;
            var t = new SquareTrips(p, (at, done) => p.Teleport(this, at, null, true, done));
            bool ready = false;
            yield return t.Prepare(x => ready = x);
            Check("squares: ground at the square and at the far place", ready, $"{t.C}, {t.F}");
            if (!ready) yield break;
            bool wait = KitProbe.SquareWait;
            try
            {
                KitProbe.SquareWait = false;
                int trips = 0, lost = 0;
                bool first = true;
                while (trips < 5 && lost == 0)
                {
                    trips++;
                    yield return t.Trip(0f, 0);
                    Info($"squares: off, trip {trips}: {t.Show}");
                    lost = t.Lost;
                    t.Held?.Delete();
                    if (!first) continue;
                    first = false;
                    Check(oldGame ? "squares: no removal is noted on a game that cancels them" : "squares: removals are seen",
                        oldGame ? KitProbe.SquaresGoing == 0 : KitProbe.SquaresGoing > 0, $"{KitProbe.SquaresGoing} noted");
                }
                if (lost == 0) Skip("squares: without the wait a chair is made and lost", $"the gap wasn't met in {trips} trips");
                else Check("squares: without the wait a chair is made and lost", true, $"trip {trips}, {lost} lost");

                KitProbe.SquareWait = true;
                bool none = true, unseen = true, back = true, loads = true, moves = true;
                string kept = "", times = "", moved = "";
                foreach (float seconds in new[] { 0f, 0.3f, 0.6f, 1f, 2f })
                {
                    yield return t.Trip(seconds, 0);
                    Info($"squares: on, {seconds} s: {t.Show}");
                    none &= t.Left && t.Lost == 0 && t.Made.Count == 1;
                    unseen &= oldGame || !t.OldScene;
                    back &= t.BackAfter >= 0f && t.BackAfter <= 12f;
                    loads &= oldGame || (t.LoadAfter != 0 && t.LoadAfter != t.LoadBefore);
                    moves &= t.Back?.Status == ModMoveStatus.Done && t.ChunkLoaded && t.SameSceneLater;
                    kept += $" {seconds} s: {t.Made.Count} made, {t.Lost} lost, old scene {t.OldScene};";
                    times += $" {t.BackAfter:F1} s, load {t.LoadBefore} -> {t.LoadAfter};";
                    moved += $" {t.Back} in {t.MoveSeconds:F1} s, {t.ChunkLoaded}, {t.SameSceneLater};";
                    t.Held?.Delete();
                }
                Check("squares: one chair is made per trip, none is lost, and AreaAt never answers with the old scene", none && unseen, kept);
                Check("squares: AreaAt is back within 12 s, with the scene loaded anew", back && loads, times);
                Check("squares: the teleport back is done on a loaded square whose scene stays", moves, moved);

                yield return t.Trip(0f, 2);
                Info($"squares: leaving before the square has loaded: {t.Show}");
                if (!t.Left || !t.Bounced) Skip("squares: left twice before it had loaded, no chair is lost", "the square didn't come and go as wanted");
                else Check("squares: left twice before it had loaded, no chair is lost", t.Made.Count > 0 && t.Lost == 0, t.Show);
                t.Held?.Delete();
            }
            finally { KitProbe.SquareWait = wait; }
            if (home.HasValue)
            {
                var m = new Pm6Move();
                p.Teleport(this, home.Value + Vector3.up * 0.1f, null, true, m.Done);
                yield return Pm6Answer(m, 30f);
            }
        }
    }
}
