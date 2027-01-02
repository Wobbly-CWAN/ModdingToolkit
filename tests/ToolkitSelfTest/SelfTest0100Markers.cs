// 0.10.0: ModRaceMarkers. --only "0.10.0 markers": the looks and the ring on this PC's player (read from the node list, with
// a picture of each), removal, beside Map Overlay's own copy of the code (with Map Overlay 0.5.0 loaded), a world change,
// the limit, what 32 columns cost, and one of each in Space and the empty world.
// One source for both editions; run it as the host, on foot.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using BepInEx;
using CwanTestShared;
using HarmonyLib;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static long _mkTickFrom, _mkTickTotal;
        private static int _mkTicks;

        private static void MkTickFrom() => _mkTickFrom = Stopwatch.GetTimestamp();

        private static void MkTickTo()
        {
            _mkTickTotal += Stopwatch.GetTimestamp() - _mkTickFrom;
            _mkTicks++;
        }

        private static HashSet<int> Ids0100<T>(List<T> objects) where T : Component => new HashSet<int>(objects.Select(o => o.GetInstanceID()));

        private static List<T> New0100<T>(List<T> now, HashSet<int> before) where T : Component =>
            now.Where(o => !before.Contains(o.GetInstanceID())).ToList();

        // The camera's view, flat: where a marker is seen in the picture.
        private static void Ahead0100(out Vector3 forward, out Vector3 right)
        {
            var camera = Camera.main;
            foreach (var c in LocalCameras()) { var own = c ? c.GetComponentInChildren<Camera>() : null; if (own) { camera = own; break; } }
            forward = camera ? camera.transform.forward : Vector3.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
            right = new Vector3(forward.z, 0f, -forward.x);
        }

        private IEnumerator MarkerChecks0100()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null || !me.Position.HasValue) { Check("markers: a local player with a character", false); yield break; }
            Check("markers: 32 at once, none yet", ModRaceMarkers.Most == 32 && ModRaceMarkers.Count == 0, $"{ModRaceMarkers.Count} of {ModRaceMarkers.Most}");
            var answer = ModRaceMarkers.Check(ModRaceMarkerKind.Column, me.Position.Value);
            Check("markers: a column can be made here", answer == ModRaceMarkerResult.Done, $"{answer}");
            if (answer != ModRaceMarkerResult.Done) yield break;
            Neutral090();
            try
            {
                yield return MarkerLooks0100(me);
                yield return MarkerBesideMapOverlay0100(me);
                yield return MarkerCost0100(me);
                yield return MarkerReload0100();
                yield return MarkerWorlds0100();
            }
            finally { RemoveMarkers0100(); }
        }

        private readonly List<ModRaceMarker> _mkMade = new List<ModRaceMarker>();

        private ModRaceMarker Marker0100(ModRaceMarkerKind kind, Vector3 at, ModRaceMarkerLook look = ModRaceMarkerLook.Green)
        {
            var marker = ModRaceMarkers.Add(this, kind, at, out var why, Quaternion.identity, look);
            if (marker == null) Check($"markers: a {kind} is added", false, $"{why}");
            else _mkMade.Add(marker);
            return marker;
        }

        private void RemoveMarkers0100()
        {
            foreach (var marker in _mkMade) marker.Remove();
            _mkMade.Clear();
        }

        // ---- the five looks and the ring ----

        private IEnumerator MarkerLooks0100(ModPlayer me)
        {
            var pc = (PlayerController)me.GameController;
            Ahead0100(out var forward, out _);
            var at = me.Position.Value + forward * 45f;
            var before = Ids0100(RaceNodes.Columns());
            var column = Marker0100(ModRaceMarkerKind.Column, at);
            if (column == null) yield break;
            yield return WaitFor(() => column.IsReady, 20f);
            Check("markers: the column stands", column.IsReady, $"{column.Why}");
            yield return Wait(1f);
            var made = New0100(RaceNodes.Columns(), before);
            Check("markers: one object of the game was made", made.Count == 1, $"{made.Count}");
            if (made.Count != 1) yield break;
            foreach (var look in new[] { ModRaceMarkerLook.Green, ModRaceMarkerLook.Yellow, ModRaceMarkerLook.Red, ModRaceMarkerLook.Finish, ModRaceMarkerLook.Hidden })
            {
                column.SetLook(look);
                yield return Wait(1f);
                var seen = RaceNodes.Look(made[0], pc);
                Check($"markers: the node list says {look}", seen == look.ToString(), seen);
                yield return Shot("markers-column-" + look.ToString().ToLowerInvariant());
            }
            column.SetLook(ModRaceMarkerLook.Green);
            column.SetLook(me, ModRaceMarkerLook.Red);
            yield return Wait(0.5f);
            Check("markers: the player's own look wins", RaceNodes.Look(made[0], pc) == "Red", RaceNodes.Look(made[0], pc));
            column.SetLook(me, null);
            yield return Wait(0.5f);
            Check("markers: and taken back, the column's look is there again", RaceNodes.Look(made[0], pc) == "Green", RaceNodes.Look(made[0], pc));
            column.Remove();
            yield return Wait(1.5f);
            Check("markers: removal leaves no object", New0100(RaceNodes.Columns(), before).Count == 0 && !column.IsValid && ModRaceMarkers.Count == 0,
                $"{New0100(RaceNodes.Columns(), before).Count} objects, {ModRaceMarkers.Count} markers");

            var rings = Ids0100(RaceNodes.Rings());
            var ring = Marker0100(ModRaceMarkerKind.Ring, at + Vector3.up * 14f);
            if (ring == null) yield break;
            yield return WaitFor(() => ring.IsReady, 20f);
            yield return Wait(1f);
            Check("markers: the ring stands, one object", ring.IsReady && New0100(RaceNodes.Rings(), rings).Count == 1,
                $"{ring.Why}, {New0100(RaceNodes.Rings(), rings).Count} objects");
            yield return Shot("markers-ring");
            ring.Remove();
            yield return Wait(1.5f);
            Check("markers: removing the ring leaves no object", New0100(RaceNodes.Rings(), rings).Count == 0, $"{New0100(RaceNodes.Rings(), rings).Count}");
        }

        // ---- beside Map Overlay ----

        // Map Overlay 0.5.0 makes columns with its own copy of this code. Reached by name: it's all internal there.
        private IEnumerator MarkerBesideMapOverlay0100(ModPlayer me)
        {
            const string Row = "markers beside Map Overlay";
            var overlay = PluginInstance("cwan.mapoverlay");
            if (overlay == null) { Skip(Row, "Map Overlay isn't loaded"); yield break; }
            var type = AccessTools.TypeByName("MapOverlay.ModRaceMarkers");
            if (type == null) { Skip(Row, "the loaded Map Overlay has no light columns of its own (before 0.5.0)"); yield break; }
            var add = AccessTools.Method(type, "Add");
            var count = AccessTools.Property(type, "Count");
            var check = AccessTools.Method(type, "Check");
            if (add == null || count == null || check == null) { Check(Row + ": its Add, Count and Check are found", false); yield break; }
            var pars = add.GetParameters();
            var pc = (PlayerController)me.GameController;
            Ahead0100(out var forward, out var right);
            var at = me.Position.Value + forward * 45f;
            int theirsBefore = (int)count.GetValue(null, null);

            var before = Ids0100(RaceNodes.Columns());
            var ours = Marker0100(ModRaceMarkerKind.Column, at - right * 16f);
            if (ours == null) yield break;
            yield return WaitFor(() => ours.IsReady, 20f);
            yield return Wait(1f);
            var oursMade = New0100(RaceNodes.Columns(), before);

            var both = Ids0100(RaceNodes.Columns());
            var args = new object[] { overlay, Enum.ToObject(pars[1].ParameterType, 0), at + right * 16f, null, null, Enum.ToObject(pars[5].ParameterType, 1) };
            var theirs = add.Invoke(null, args);
            Check(Row + ": it adds a column", theirs != null, $"{args[3]}");
            if (theirs == null) { ours.Remove(); yield break; }
            var ready = AccessTools.Property(theirs.GetType(), "IsReady");
            var remove = AccessTools.Method(theirs.GetType(), "Remove");
            Func<bool> theirsReady = () => (bool)ready.GetValue(theirs, null);
            try
            {
                yield return WaitFor(theirsReady, 20f);
                yield return Wait(1f);
                var theirsMade = New0100(RaceNodes.Columns(), both);
                int mine = ModRaceMarkers.Count, its = (int)count.GetValue(null, null) - theirsBefore;
                Check(Row + ": both stand, an object and a count of one each",
                    ours.IsReady && theirsReady() && oursMade.Count == 1 && theirsMade.Count == 1 && mine == 1 && its == 1,
                    $"{oursMade.Count} and {theirsMade.Count} objects, counts {mine} and {its}");
                if (oursMade.Count != 1 || theirsMade.Count != 1) yield break;
                ours.SetLook(ModRaceMarkerLook.Yellow);
                yield return Wait(1f);
                Check(Row + ": a look of ours doesn't change its column",
                    RaceNodes.Look(oursMade[0], pc) == "Yellow" && RaceNodes.Look(theirsMade[0], pc) == "Green",
                    $"ours {RaceNodes.Look(oursMade[0], pc)}, its {RaceNodes.Look(theirsMade[0], pc)}");
                yield return Shot("markers-beside-map-overlay");

                // Ours up to the limit: its own limit doesn't count them.
                for (int i = 1; i < ModRaceMarkers.Most; i++) Marker0100(ModRaceMarkerKind.Column, at + forward * (10f + i), ModRaceMarkerLook.Hidden);
                var full = ModRaceMarkers.Check(ModRaceMarkerKind.Column, at);
                var its32 = check.Invoke(null, new object[] { args[1], at }).ToString();
                Check(Row + ": with 32 of ours its limit is still free", full == ModRaceMarkerResult.TooMany && its32 == "Done", $"ours {full}, its {its32}");
                RemoveMarkers0100();
                yield return Wait(3f);
                Check(Row + ": removing ours leaves its column", theirsReady() && New0100(RaceNodes.Columns(), before).Count == 1
                    && RaceNodes.Look(theirsMade[0], pc) == "Green", $"{theirsReady()}, {New0100(RaceNodes.Columns(), before).Count} objects");

                var again = Marker0100(ModRaceMarkerKind.Column, at - right * 16f);
                if (again == null) yield break;
                yield return WaitFor(() => again.IsReady, 20f);
                remove.Invoke(theirs, null);
                yield return Wait(2f);
                Check(Row + ": removing its column leaves ours", again.IsReady && New0100(RaceNodes.Columns(), before).Count == 1,
                    $"{again.IsReady}, {New0100(RaceNodes.Columns(), before).Count} objects");
            }
            finally
            {
                remove.Invoke(theirs, null);
                RemoveMarkers0100();
            }
            yield return Wait(1.5f);
        }

        // ---- the limit and the cost ----

        private sealed class Cost0100
        {
            internal double TickMs, FrameMs;
            internal readonly List<double> Frames = new List<double>();
        }

        private static double Median0100(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            if (sorted.Count == 0) return -1;
            return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2d;
        }

        // 300 frames: the mean time in ModRaceMarkers.Tick and the median frame time.
        private IEnumerator Measure0100(Cost0100 into)
        {
            _mkTickTotal = 0;
            _mkTicks = 0;
            for (int i = 0; i < 300; i++)
            {
                yield return null;
                into.Frames.Add(Time.unscaledDeltaTime * 1000d);
            }
            into.TickMs = _mkTicks == 0 ? -1 : _mkTickTotal * 1000d / Stopwatch.Frequency / _mkTicks;
            into.FrameMs = Median0100(into.Frames);
        }

        // 32 columns in front of the player, standing when this ends (or after a minute).
        private IEnumerator Columns0100(Vector3 start, Vector3 forward, Vector3 right, List<ModRaceMarker> into)
        {
            for (int i = 0; i < 32; i++)
            {
                var column = Marker0100(ModRaceMarkerKind.Column, start + forward * (i / 8 * 30f) + right * ((i % 8 - 3.5f) * 26f));
                if (column != null) into.Add(column);
            }
            yield return WaitFor(() => into.All(c => c.IsReady), 60f);
        }

        // Frame times drift by milliseconds within a run, so the blocks take turns: without, with, without, with, without.
        private IEnumerator MarkerCost0100(ModPlayer me)
        {
            var tick = typeof(ModRaceMarkers).GetMethod("Tick", BindingFlags.Static | BindingFlags.NonPublic);
            Check("markers cost: Tick is found", tick != null);
            if (tick == null) yield break;
            var harmony = new Harmony("cwan.toolkitselftest.markers");
            int vsync = QualitySettings.vSyncCount, rate = Application.targetFrameRate;
            var blocks = new[] { new Cost0100(), new Cost0100(), new Cost0100(), new Cost0100(), new Cost0100() };
            Ahead0100(out var forward, out var right);
            var start = me.Position.Value + forward * 40f;
            try
            {
                harmony.Patch(tick, new HarmonyMethod(typeof(SelfTest), nameof(MkTickFrom)), new HarmonyMethod(typeof(SelfTest), nameof(MkTickTo)));
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;

                // Warm-up: what the first columns load is not part of a block.
                yield return Columns0100(start, forward, right, new List<ModRaceMarker>());
                yield return Wait(3f);
                RemoveMarkers0100();
                yield return Wait(5f);

                for (int block = 0; block < blocks.Length; block++)
                {
                    if (block % 2 == 0)
                    {
                        if (block > 0) { RemoveMarkers0100(); yield return Wait(5f); }
                        yield return Measure0100(blocks[block]);
                        continue;
                    }
                    var before = Ids0100(RaceNodes.Columns());
                    var columns = new List<ModRaceMarker>();
                    yield return Columns0100(start, forward, right, columns);
                    if (block == 1)
                    {
                        var over = ModRaceMarkers.Check(ModRaceMarkerKind.Column, start);
                        var extra = ModRaceMarkers.Add(this, ModRaceMarkerKind.Column, start, out var why);
                        Check("markers: number 33 is TooMany", columns.Count == 32 && over == ModRaceMarkerResult.TooMany && extra == null && why == ModRaceMarkerResult.TooMany,
                            $"{columns.Count} made, {over}, {why}");
                        extra?.Remove();
                    }
                    Check($"markers: 32 columns stand (block {block + 1})", columns.Count == 32 && columns.All(c => c.IsReady) && New0100(RaceNodes.Columns(), before).Count == 32,
                        $"{columns.Count(c => c.IsReady)} ready, {New0100(RaceNodes.Columns(), before).Count} objects");
                    yield return Wait(5f);
                    yield return Measure0100(blocks[block]);
                    if (block == 1) yield return Shot("markers-32");
                }
            }
            finally
            {
                harmony.Unpatch(tick, HarmonyPatchType.All, "cwan.toolkitselftest.markers");
                QualitySettings.vSyncCount = vsync;
                Application.targetFrameRate = rate;
                RemoveMarkers0100();
            }
            double limit = StGame.GamePass ? 0.10 : 0.05;
            double full = Median0100(new[] { blocks[1].TickMs, blocks[3].TickMs });
            Info($"markers cost: Tick in the blocks {string.Join(", ", blocks.Select(b => b.TickMs.ToString("F4")))} ms (without, with 32, ...)");
            Check($"markers cost: Tick with 32 columns takes at most {limit} ms a frame", blocks[1].TickMs >= 0 && blocks[3].TickMs >= 0 && full <= limit, $"{full:F4} ms");
            double without = Median0100(blocks.Where((_, i) => i % 2 == 0).SelectMany(b => b.Frames));
            double drawn = Median0100(blocks.Where((_, i) => i % 2 == 1).SelectMany(b => b.Frames));
            Info($"markers cost: median frame in the blocks {string.Join(", ", blocks.Select(b => b.FrameMs.ToString("F2")))} ms");
            Info($"markers cost: median frame {without:F2} ms without, {drawn:F2} ms with 32 drawn, difference {drawn - without:F2} ms (logged only, no limit)");
        }

        // ---- a world change ----

        private IEnumerator MarkerReload0100()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me?.Position == null) { Check("markers: a player before the reload", false); yield break; }
            var column = Marker0100(ModRaceMarkerKind.Column, me.Position.Value + Vector3.forward * 20f);
            if (column == null) yield break;
            yield return WaitFor(() => column.IsReady, 20f);
            int gone = 0;
            var why = ModRaceMarkerResult.Done;
            bool? validInHandler = null;
            column.Gone += m => { gone++; why = m.Why; };
            // Leaving goes through the main menu, whose own Unloading comes after the marker has ended.
            Action<WorldKind> unloading = kind => { if (kind == WorldKind.Island) validInHandler = column.IsValid; };
            ModWorld.Unloading += unloading;
            var again = new Outcome();
            try { yield return ReloadWorld(again); }
            finally { ModWorld.Unloading -= unloading; }
            Check("markers: the world loads again", again.Ok);
            Check("markers: a mod's Unloading handler still finds its marker", validInHandler == true, $"{validInHandler}");
            Check("markers: a world change gives Gone NoWorld once", gone == 1 && why == ModRaceMarkerResult.NoWorld && !column.IsValid && ModRaceMarkers.Count == 0,
                $"{gone}x, {why}, {ModRaceMarkers.Count} left");
            _mkMade.Clear();
            yield return Wait(2f);
        }

        // ---- Space and the empty world ----

        private IEnumerator MarkerHere0100(string where)
        {
            yield return WaitFor(() => Net.LocalPlayers.FirstOrDefault()?.Position.HasValue == true, 30f);
            yield return Wait(5f);
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me?.Position == null) { Check($"markers: a player in {where}", false); yield break; }
            var columns = Ids0100(RaceNodes.Columns());
            var rings = Ids0100(RaceNodes.Rings());
            Ahead0100(out var forward, out var right);
            var at = me.Position.Value + forward * 45f;
            var column = Marker0100(ModRaceMarkerKind.Column, at - right * 16f);
            var ring = Marker0100(ModRaceMarkerKind.Ring, at + right * 18f + Vector3.up * 14f);
            if (column == null || ring == null) yield break;
            yield return WaitFor(() => column.IsReady && ring.IsReady, 30f);
            yield return Wait(3f);
            var made = New0100(RaceNodes.Columns(), columns);
            var seen = made.Count == 1 ? RaceNodes.Look(made[0], (PlayerController)me.GameController) : $"{made.Count} columns";
            Check($"markers: a column and a ring stand in {where}", column.IsReady && ring.IsReady && seen == "Green" && New0100(RaceNodes.Rings(), rings).Count == 1,
                $"{column.Why}, {ring.Why}, {seen}, {New0100(RaceNodes.Rings(), rings).Count} rings");
            yield return Shot("markers-" + where.Replace(' ', '-'));
            RemoveMarkers0100();
            yield return Wait(1.5f);
            Check($"markers: and go again in {where}", New0100(RaceNodes.Columns(), columns).Count == 0 && New0100(RaceNodes.Rings(), rings).Count == 0);
        }

        private IEnumerator MarkerWorlds0100()
        {
            if (AccessTools.TypeByName("WobblySceneTransition") == null) Skip("markers: in Space", "this game has no Space");
            else
            {
                var there = new Outcome();
                yield return TravelAll(WorldKind.Space, there);
                if (!there.Ok) Skip("markers: in Space", "the trip didn't work (needs a save with the astronaut training: Steam slot 5): " + there.Detail);
                else
                {
                    yield return MarkerHere0100("Space");
                    var back = new Outcome();
                    yield return TravelAll(WorldKind.Island, back);
                    Check("markers: back on the island from Space", back.Ok, back.Detail ?? "");
                    if (!back.Ok) yield break;
                }
            }
            if (!ModEmptyWorld.Available) { Skip("markers: in the empty world", "this game has no empty world"); yield break; }
            yield return WaitFor(() => HawkSceneManager.HasFinishedAllSceneAsyncLoading(), 30f);
            var trip = ModEmptyWorld.Go(this);
            if (!trip.Started) { Check("markers: the trip to the empty world starts", false, $"{trip.Status}, {trip.Reason}"); yield break; }
            yield return WaitFor(() => ModWorld.Kind == WorldKind.Empty, 120f);
            yield return MarkerHere0100("the empty world");
            yield return WaitFor(() => HawkSceneManager.HasFinishedAllSceneAsyncLoading(), 30f);
            var home = ModEmptyWorld.Leave(this);
            yield return WaitFor(() => ModWorld.Kind == WorldKind.Island, 120f);
            Check("markers: back on the island from the empty world", home.Started && ModWorld.Kind == WorldKind.Island, $"{home.Status}, {ModWorld.Kind}");
            // The island is in before the player's character is: the sections after this one need it.
            yield return WaitFor(() => Net.LocalPlayers.FirstOrDefault()?.Position.HasValue == true, 30f);
            yield return Wait(3f);
        }
    }
}
