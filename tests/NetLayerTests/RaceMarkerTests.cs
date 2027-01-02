// ModRaceMarkers.cs against the stand-ins (RaceMarkerStubs.cs): who is sent what, what ends a marker, and what it costs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using ModdingToolkit;
using UnityEngine;
using Xunit;

namespace NetLayerTests
{
    [Collection("race markers")]
    public class RaceMarkerTests : IDisposable
    {
        private readonly List<string> warnings = new List<string>(), errors = new List<string>();
        private readonly StubPlugin mod = new StubPlugin("Map Overlay"), second = new StubPlugin("Race pack");
        private readonly ModPlayer host = new ModPlayer { NetworkId = 1, Position = Vector3.zero, GameController = new object() };
        private static readonly Vector3 At = new Vector3(10f, 0f, 20f);

        public RaceMarkerTests()
        {
            Time.realtimeSinceStartup = (float)Math.Ceiling(Time.realtimeSinceStartup) + 100f;
            ModWorld.Unload();
            ModWorld.Kind = WorldKind.Island;
            Net.IsAuthority = true;
            Net.LocalPlayers.Clear();
            Net.Guests.Clear();
            Net.LocalPlayers.Add(host);
            Net.Reads = 0;
            TestArea.Reset();
            RaceMarkerGame.Reset();
            ModRaceMarkers.Init(TestArea.At, m => m.Name, warnings.Add, errors.Add);
        }

        public void Dispose()
        {
            ModWorld.Unload();
            Net.IsAuthority = true;
            Net.Guests.Clear();
            ModWorld.Kind = WorldKind.Island;
            TestArea.Reset();
            RaceMarkerRules.NeedsArea = false;
        }

        private static ModPlayer Guest(uint id, uint connection = 5) =>
            new ModPlayer { NetworkId = id, ConnectionId = connection, IsLocal = false, Position = Vector3.zero, GameController = new object() };

        private static void Run(float seconds, float step = 0.1f)
        {
            for (int i = (int)Math.Round(seconds / step); i > 0; i--)
            {
                Time.realtimeSinceStartup += step;
                ModRaceMarkers.Tick();
            }
        }

        private ModRaceMarker Add(ModRaceMarkerKind kind = ModRaceMarkerKind.Column, ModRaceMarkerLook look = ModRaceMarkerLook.Green) =>
            ModRaceMarkers.Add(mod, kind, At, out _, look: look);

        private static List<(uint, short[])> Messages() => RaceMarkerGame.Messages.Select(m => (m.Player.NetworkId, m.Nodes)).ToList();

        private static short[] Nodes(ModRaceMarkerLook look) => RaceMarkerRules.Nodes(look);

        // What each player was sent last since the messages were cleared.
        private static short[] Last(ModPlayer player) => RaceMarkerGame.Messages.Last(m => m.Player.NetworkId == player.NetworkId).Nodes;

        [Fact]
        public void A_column_is_made_and_shown_and_a_ring_is_only_made()
        {
            var column = Add();
            var turn = new Quaternion(0f, 1f, 0f, 0f);
            var ring = ModRaceMarkers.Add(mod, ModRaceMarkerKind.Ring, At, out var why, turn, ModRaceMarkerLook.Red);
            Assert.Equal(ModRaceMarkerResult.Done, why);
            Assert.Equal(2, ModRaceMarkers.Count);
            Assert.False(column.IsReady);
            Run(1f);
            Assert.True(column.IsReady && ring.IsReady);
            Assert.Equal(new[] { At, At }, RaceMarkerGame.Spawns.Select(s => s.Place));
            Assert.Equal(new[] { Quaternion.identity, turn }, RaceMarkerGame.Spawns.Select(s => s.Turn));
            Assert.Equal(ModRaceMarkerLook.Green, ring.Look);
            Assert.False(ring.SetLook(ModRaceMarkerLook.Red));
            Assert.False(ring.SetLook(host, ModRaceMarkerLook.Red));
            Assert.Equal(new[] { Nodes(ModRaceMarkerLook.Green) }, Messages().Select(m => m.Item2));
            column.Remove();
            Assert.False(column.IsValid);
            Assert.Equal(ModRaceMarkerResult.Done, column.Why);
            Assert.Equal(new[] { RaceMarkerGame.Spawns[0].Made }, RaceMarkerGame.Removed);
            Assert.Equal(1, ModRaceMarkers.Count);
        }

        [Fact]
        public void A_player_back_under_a_new_id_gets_everything_again()
        {
            Net.Guests.Add(Guest(2));
            Add();
            Run(15f);
            RaceMarkerGame.Messages.Clear();
            Net.Guests[0] = Guest(3);
            Run(0.5f);
            Assert.Equal(new uint[] { 3 }, Messages().Select(m => m.Item1));
        }

        [Fact]
        public void Two_players_on_one_connection_each_get_their_own_look()
        {
            ModPlayer a = Guest(2), b = Guest(3);
            Net.Guests.AddRange(new[] { a, b });
            var column = Add();
            column.SetLook(a, ModRaceMarkerLook.Yellow);
            column.SetLook(b, ModRaceMarkerLook.Finish);
            Run(1f);
            Assert.Equal(Nodes(ModRaceMarkerLook.Yellow), Last(a));
            Assert.Equal(Nodes(ModRaceMarkerLook.Finish), Last(b));
            Assert.Equal(1, RaceMarkerGame.Messages.Count(m => m.Player == a));
            Assert.Equal(1, RaceMarkerGame.Messages.Count(m => m.Player == b));
        }

        [Fact]
        public void A_players_own_look_stays_until_taken_back_or_the_player_leaves()
        {
            var guest = Guest(2);
            Net.Guests.Add(guest);
            var column = Add();
            Assert.True(column.SetLook(guest, ModRaceMarkerLook.Red));
            Assert.True(column.SetLook(ModRaceMarkerLook.Yellow));
            Assert.Equal(ModRaceMarkerLook.Red, column.LookFor(guest));
            Assert.Equal(ModRaceMarkerLook.Yellow, column.LookFor(host));
            // The list is empty for a moment.
            Net.Guests.Clear();
            Run(0.2f);
            Net.Guests.Add(guest);
            Assert.Equal(ModRaceMarkerLook.Red, column.LookFor(guest));
            Assert.True(column.SetLook(guest, null));
            Assert.Equal(ModRaceMarkerLook.Yellow, column.LookFor(guest));
            column.SetLook(guest, ModRaceMarkerLook.Red);
            guest.IsValid = false;
            Net.Guests.Clear();
            Run(0.2f);
            Assert.Equal(ModRaceMarkerLook.Yellow, column.LookFor(guest));
            Assert.False(column.SetLook(guest, ModRaceMarkerLook.Red));
        }

        [Fact]
        public void A_joined_player_who_cannot_be_sent_to_is_warned_about_once()
        {
            Net.Guests.Add(Guest(2));
            RaceMarkerGame.Shows = false;
            Add();
            Add();
            Run(15f);
            Assert.Single(warnings);
            Assert.Equal(6, RaceMarkerGame.Messages.Count(m => !m.Player.IsLocal));
        }

        [Fact]
        public void Check_gives_the_first_reason_that_fits_and_Add_the_same()
        {
            void Is(ModRaceMarkerResult expected)
            {
                Assert.Equal(expected, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
                Assert.Null(ModRaceMarkers.Add(mod, ModRaceMarkerKind.Column, At, out var why));
                Assert.Equal(expected, why);
            }
            for (int i = 0; i < 32; i++) Assert.NotNull(Add(look: ModRaceMarkerLook.Hidden));
            Assert.Equal(32, ModRaceMarkers.Most);
            RaceMarkerRules.NeedsArea = true;
            TestArea.Loaded = false;
            RaceMarkerGame.IsKnown = false;
            ModWorld.Kind = WorldKind.None;
            Net.IsAuthority = false;
            Is(ModRaceMarkerResult.NotAuthority);
            Net.IsAuthority = true;
            Is(ModRaceMarkerResult.NoWorld);
            ModWorld.Kind = WorldKind.MainMenu;
            Is(ModRaceMarkerResult.NoWorld);
            ModWorld.Kind = WorldKind.ArcadeLobby;   // T3
            Is(ModRaceMarkerResult.NoWorld);
            ModWorld.Kind = WorldKind.Arcade;
            Is(ModRaceMarkerResult.NoWorld);
            ModWorld.Kind = WorldKind.Island;
            WorldEvents.Unloading = true;
            Is(ModRaceMarkerResult.NoWorld);
            WorldEvents.Unloading = false;
            ModWorld.Kind = WorldKind.Island;
            Is(ModRaceMarkerResult.Unavailable);
            RaceMarkerGame.IsKnown = true;
            Is(ModRaceMarkerResult.TooMany);
            Assert.Equal(32, ModRaceMarkers.Count);
        }

        [Fact]
        public void Each_reason_is_warned_about_once_in_a_world()
        {
            for (int i = 0; i < 32; i++) Add();
            Assert.Null(Add());
            Assert.Null(Add());
            Assert.Equal(new[] { "A light column for Map Overlay wasn't made: too many at once (Map Overlay 32 of 32)" }, warnings);
            Net.IsAuthority = false;
            Add();
            Assert.Equal(2, warnings.Count);
        }

        [Fact]
        public void A_column_in_a_part_that_is_not_loaded_is_refused_only_when_an_area_is_needed()
        {
            TestArea.Loaded = false;
            Assert.Equal(ModRaceMarkerResult.Done, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
            RaceMarkerRules.NeedsArea = true;
            Assert.Equal(ModRaceMarkerResult.AreaNotLoaded, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
        }

        [Fact]
        public void A_column_removed_or_a_world_closed_before_the_game_answers_leaves_nothing()
        {
            RaceMarkerGame.Answers = false;
            var first = Add();
            Run(0.2f);
            first.Remove();
            var late = RaceMarkerGame.Spawns[0].Answer();
            Assert.Equal(new[] { late }, RaceMarkerGame.Removed);
            var second = Add();
            Run(0.2f);
            ModWorld.Unload();
            late = RaceMarkerGame.Spawns[1].Answer();
            Assert.Equal(late, RaceMarkerGame.Removed.Last());
            Assert.Equal(2, RaceMarkerGame.Removed.Count);
            Assert.False(second.IsReady);
            Assert.Empty(RaceMarkerGame.Messages);
        }

        [Fact]
        public void A_game_that_never_answers_fails_that_marker_and_the_next_is_made()
        {
            RaceMarkerGame.Answers = false;
            var first = Add();
            var second = Add();
            int gone = 0;
            first.Gone += _ => gone++;
            Run(29f);
            Assert.True(first.IsValid);
            Assert.Single(RaceMarkerGame.Spawns);
            Run(5f);
            Assert.False(first.IsValid);
            Assert.Equal(ModRaceMarkerResult.Failed, first.Why);
            Assert.Equal(1, gone);
            Assert.Equal(2, RaceMarkerGame.Spawns.Count);
            RaceMarkerGame.Spawns[1].Answer();
            Assert.True(second.IsReady);
        }

        [Fact]
        public void A_slow_answer_is_waited_for_without_a_second_object()
        {
            RaceMarkerGame.Answers = false;
            var column = Add();
            Run(5f);
            RaceMarkerGame.Spawns.Single().Answer();
            Run(5f);
            Assert.Single(RaceMarkerGame.Spawns);
            Assert.True(column.IsReady);
        }

        [Fact]
        public void A_kind_whose_prefab_cannot_be_read_is_unavailable_until_the_next_world()
        {
            RaceMarkerGame.Box = null;
            var first = Add();
            var second = Add();
            Run(1f);
            Assert.True(first.IsValid);
            Assert.Empty(RaceMarkerGame.Spawns);
            RaceMarkerGame.Box = false;
            Run(1f);
            Assert.Equal(ModRaceMarkerResult.Failed, first.Why);
            Assert.Equal(ModRaceMarkerResult.Failed, second.Why);
            Assert.Equal(ModRaceMarkerResult.Unavailable, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
            Assert.Equal(ModRaceMarkerResult.Done, ModRaceMarkers.Check(ModRaceMarkerKind.Ring, At));
            ModWorld.Unload();
            Assert.Equal(ModRaceMarkerResult.Done, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
        }

        [Theory]
        [InlineData(WorldKind.Island)]
        [InlineData(WorldKind.Space)]
        [InlineData(WorldKind.Other)]
        [InlineData(WorldKind.Empty)]
        public void A_column_can_be_made_in_every_kind_of_world(WorldKind kind)
        {
            ModWorld.Kind = kind;
            Assert.Equal(ModRaceMarkerResult.Done, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
        }

        [Fact]
        public void A_column_taken_away_with_its_square_is_made_again_with_every_look()
        {
            var guest = Guest(2);
            Net.Guests.Add(guest);
            var column = Add();
            int gone = 0;
            column.Gone += _ => gone++;
            column.SetLook(guest, ModRaceMarkerLook.Yellow);
            Run(15f);
            TestArea.Loaded = false;
            RaceMarkerGame.Kill(RaceMarkerGame.Spawns[0].Made);
            Assert.False(column.IsReady);
            Run(2f);
            Assert.True(column.SetLook(ModRaceMarkerLook.Finish));
            Run(18f);
            Assert.False(column.IsReady);
            Assert.True(column.IsValid);
            Assert.Single(RaceMarkerGame.Spawns);
            RaceMarkerGame.Messages.Clear();
            TestArea.Loaded = true;
            Run(15f);
            Assert.Equal(2, RaceMarkerGame.Spawns.Count);
            Assert.True(column.IsReady);
            Assert.Equal(3, RaceMarkerGame.Messages.Count(m => m.Player == guest));
            Assert.Equal(Nodes(ModRaceMarkerLook.Yellow), Last(guest));
            Assert.Equal(Nodes(ModRaceMarkerLook.Finish), Last(host));
            Assert.Equal(0, gone);
        }

        [Fact]
        public void Nothing_is_made_again_while_the_old_scene_is_still_going()
        {
            var column = Add();
            Run(1f);
            bool going = true;
            TestArea.Leaving = () => going;
            RaceMarkerGame.Kill(RaceMarkerGame.Spawns[0].Made);
            Run(10f);
            Assert.Single(RaceMarkerGame.Spawns);
            going = false;
            Run(2f);
            Assert.Equal(2, RaceMarkerGame.Spawns.Count);
            Assert.True(column.IsReady);
        }

        [Fact]
        public void A_column_taken_three_times_in_a_minute_is_given_up()
        {
            var column = Add();
            int gone = 0;
            column.Gone += _ => gone++;
            for (int i = 0; i < 3; i++)
            {
                Run(3f);
                Assert.True(column.IsValid);
                RaceMarkerGame.Kill(RaceMarkerGame.Spawns.Last().Made);
            }
            Run(3f);
            Assert.Equal(ModRaceMarkerResult.Failed, column.Why);
            Assert.Equal(1, gone);
            Assert.Equal(3, RaceMarkerGame.Spawns.Count);
            Assert.Single(errors);
        }

        [Fact]
        public void Losses_more_than_a_minute_apart_are_forgiven()
        {
            var column = Add();
            for (int i = 0; i < 5; i++)
            {
                Run(40f);
                RaceMarkerGame.Kill(RaceMarkerGame.Spawns.Last().Made);
            }
            Run(3f);
            Assert.True(column.IsReady);
        }

        [Fact]
        public void An_object_with_a_job_started_on_it_is_removed()
        {
            var column = Add();
            Run(1f);
            RaceMarkerGame.Started.Add(RaceMarkerGame.Spawns[0].Made);
            Run(2f);
            Assert.Equal(ModRaceMarkerResult.Failed, column.Why);
            Assert.Equal(new[] { RaceMarkerGame.Spawns[0].Made }, RaceMarkerGame.Removed);
            Assert.Single(errors);
        }

        [Fact]
        public void A_closing_world_ends_all_and_every_listener_hears_it_once()
        {
            var first = Add();
            var second = Add();
            Run(1f);
            var heard = new List<ModRaceMarker>();
            var results = new List<ModRaceMarkerResult>();
            first.Gone += _ => throw new InvalidOperationException("a mod's fault");
            first.Gone += m => { heard.Add(m); results.Add(ModRaceMarkers.Check(ModRaceMarkerKind.Column, At)); };
            second.Gone += heard.Add;
            ModWorld.Unload();
            Assert.Equal(new[] { first, second }, heard);
            Assert.Equal(new[] { ModRaceMarkerResult.NoWorld }, results);
            Assert.All(heard, m => Assert.Equal(ModRaceMarkerResult.NoWorld, m.Why));
            Assert.Equal(2, RaceMarkerGame.Removed.Count);
            Assert.Equal(0, ModRaceMarkers.Count);
            Assert.Single(errors);
        }

        [Fact]
        public void A_PC_that_stops_being_the_host_lets_go_of_all()
        {
            var column = Add();
            Run(1f);
            Net.IsAuthority = false;
            Run(0.1f);
            Assert.Equal(ModRaceMarkerResult.NotAuthority, column.Why);
            Assert.Empty(RaceMarkerGame.Removed);
        }

        [Fact]
        public void An_undefined_kind_or_look_throws_and_nothing_changes()   // T1
        {
            const ModRaceMarkerLook bad = (ModRaceMarkerLook)99;
            var column = Add();
            var ring = Add(ModRaceMarkerKind.Ring);
            Assert.Throws<ArgumentOutOfRangeException>(() => Add((ModRaceMarkerKind)2));
            Assert.Throws<ArgumentOutOfRangeException>(() => Add(look: bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => Add(ModRaceMarkerKind.Ring, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => column.SetLook(bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => column.SetLook(host, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => ring.SetLook(bad));
            Assert.Equal(ModRaceMarkerLook.Green, column.LookFor(host));
            Assert.Equal(2, ModRaceMarkers.Count);
        }

        [Fact]
        public void A_column_in_a_world_without_squares_is_made_again()   // T2
        {
            ModWorld.Kind = WorldKind.Space;
            ModRaceMarkers.Init(_ => RaceMarkerRules.Area(null, false, () => "Space"), m => m.Name, warnings.Add, errors.Add);
            var column = Add();
            Run(1f);
            RaceMarkerGame.Kill(RaceMarkerGame.Spawns[0].Made);
            Run(2f);
            Assert.True(column.IsReady);
            Assert.Equal(2, RaceMarkerGame.Spawns.Count);
        }

        [Fact]
        public void Each_mod_is_warned_for_itself()   // T5
        {
            Net.IsAuthority = false;
            Add();
            Add();
            ModRaceMarkers.Add(second, ModRaceMarkerKind.Column, At, out _);
            Assert.Equal(new[]
            {
                "A light column for Map Overlay wasn't made: not the host",
                "A light column for Race pack wasn't made: not the host",
            }, warnings);
        }

        [Fact]
        public void Three_failed_spawns_in_a_row_give_the_kind_up_until_the_next_world()   // T6
        {
            RaceMarkerGame.Gives = false;
            var again = new List<ModRaceMarkerResult>();
            void Watch(ModRaceMarker marker) => marker.Gone += _ =>
            {
                var next = ModRaceMarkers.Add(mod, ModRaceMarkerKind.Column, At, out var why);
                again.Add(why);
                if (next != null) Watch(next);
            };
            Watch(Add());
            var waiting = Add();
            var waitingToo = Add();
            var last = Add();
            Run(10f);
            Assert.Equal(3, RaceMarkerGame.Spawns.Count);
            Assert.Equal(ModRaceMarkerResult.Unavailable, again.Last());
            Assert.All(new[] { waiting, waitingToo, last }, m => Assert.Equal(ModRaceMarkerResult.Failed, m.Why));
            Assert.Equal(0, ModRaceMarkers.Count);
            Assert.Equal(ModRaceMarkerResult.Done, ModRaceMarkers.Check(ModRaceMarkerKind.Ring, At));
            ModWorld.Unload();
            Assert.Equal(ModRaceMarkerResult.Done, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
        }

        [Fact]
        public void A_spawn_that_works_starts_the_count_anew()   // T6
        {
            foreach (bool gives in new[] { false, false, true, false, false })
            {
                RaceMarkerGame.Gives = gives;
                Add();
                Run(0.3f);
            }
            Assert.Equal(ModRaceMarkerResult.Done, ModRaceMarkers.Check(ModRaceMarkerKind.Column, At));
        }

        [Fact]
        public void Bad_numbers_do_not_reach_the_game()   // T7
        {
            Assert.Throws<ArgumentException>(() => ModRaceMarkers.Add(mod, ModRaceMarkerKind.Column, new Vector3(float.NaN, 0f, 0f), out _));
            Assert.Throws<ArgumentException>(() => ModRaceMarkers.Add(mod, ModRaceMarkerKind.Ring, new Vector3(0f, float.PositiveInfinity, 0f), out _));
            Quaternion Turn(Quaternion given) => ModRaceMarkers.Add(mod, ModRaceMarkerKind.Ring, At, out _, given).Rotation;
            Assert.Equal(Quaternion.identity, Turn(default));
            Assert.Equal(Quaternion.identity, Turn(new Quaternion(float.NaN, 0f, 0f, 1f)));
            Assert.Equal(Quaternion.identity, Turn(new Quaternion(0f, float.PositiveInfinity, 0f, 1f)));
            Assert.Equal(new Quaternion(0f, 1f, 0f, 0f), Turn(new Quaternion(0f, 2f, 0f, 0f)));
            Assert.Equal(Quaternion.identity, ModRaceMarkers.Add(mod, ModRaceMarkerKind.Column, At, out _, new Quaternion(0f, 1f, 0f, 0f)).Rotation);
        }

        [Fact]
        public void A_marker_needs_a_mod()
        {
            Assert.Throws<ArgumentNullException>(() => ModRaceMarkers.Add(null, ModRaceMarkerKind.Column, At, out _));
            Assert.Equal(0, ModRaceMarkers.Count);
        }

        [Fact]
        public void A_mods_own_Unloading_handler_still_finds_its_markers()
        {
            var column = Add();
            Run(1f);
            bool? valid = null;
            var results = new List<ModRaceMarkerResult>();
            column.Gone += m => results.Add(m.Why);
            ModWorld.Closing += () => valid = column.IsValid && results.Count == 0;
            ModWorld.Unload();
            Assert.True(valid);
            Assert.Equal(new[] { ModRaceMarkerResult.NoWorld }, results);
        }

        [Fact]
        public void The_markers_of_a_destroyed_plugin_go_without_a_word()
        {
            var mine = Add();
            var theirs = ModRaceMarkers.Add(second, ModRaceMarkerKind.Column, At, out _);
            Run(1f);
            int gone = 0;
            theirs.Gone += _ => gone++;
            second.Destroyed = true;
            Run(1.5f);
            Assert.False(theirs.IsValid);
            Assert.True(mine.IsReady);
            Assert.Equal(0, gone);
            Assert.Equal(1, ModRaceMarkers.Count);
            Assert.Single(RaceMarkerGame.Removed);
        }

        [Fact]
        public void After_an_inner_error_the_waiting_end_and_Add_says_Unavailable()   // R3
        {
            var standing = Add();
            Run(1f);
            RaceMarkerGame.MeasureThrows = true;
            var waiting = Add();
            var results = new List<ModRaceMarkerResult>();
            waiting.Gone += m => { results.Add(m.Why); results.Add(ModRaceMarkers.Check(ModRaceMarkerKind.Column, At)); };
            Run(1f);
            Assert.Equal(new[] { ModRaceMarkerResult.Failed, ModRaceMarkerResult.Unavailable }, results);
            Assert.Single(errors);
            Assert.Null(ModRaceMarkers.Add(mod, ModRaceMarkerKind.Column, At, out var why));
            Assert.Equal(ModRaceMarkerResult.Unavailable, why);
            Assert.True(standing.IsValid);
            standing.Remove();
            Assert.Single(RaceMarkerGame.Removed);
            ModWorld.Unload();
            var next = Add();
            Run(1f);
            Assert.True(next.IsReady);
        }

        [Fact]
        public void A_removal_that_throws_at_the_worlds_end_carries_nothing_over()   // R4
        {
            var first = Add();
            var second = Add();
            Run(1f);
            RaceMarkerGame.DestroyThrows = true;
            ModWorld.Unload();
            Assert.False(first.IsValid || second.IsValid);
            Assert.Equal(0, ModRaceMarkers.Count);
            Assert.Single(RaceMarkerGame.Removed);
            Assert.Single(errors);
            RaceMarkerGame.Spawns.Clear();
            Run(3f);
            Assert.Empty(RaceMarkerGame.Spawns);
        }

        // ---- cost ----

        private void Columns(int count, int guests)
        {
            for (uint i = 0; i < guests; i++) Net.Guests.Add(Guest(2 + i));
            for (int i = 0; i < count; i++) Add();
        }

        [Fact]
        public void With_nothing_changing_the_players_are_read_ten_times_a_second()
        {
            Columns(32, 3);
            Run(20f);
            Net.Reads = 0;
            Run(10f, 0.01f);
            Assert.InRange(Net.Reads, 80, 101);
        }

        [Fact]
        public void Without_a_column_the_players_are_not_read()
        {
            Add(ModRaceMarkerKind.Ring);
            Run(5f, 0.01f);
            Assert.Equal(0, Net.Reads);
        }

        [Fact]
        public void A_changed_look_is_sent_in_the_next_frame()
        {
            var column = Add();
            Run(1f);
            foreach (var change in new Func<bool>[] { () => column.SetLook(ModRaceMarkerLook.Red), () => column.SetLook(host, ModRaceMarkerLook.Yellow), () => column.SetLook(host, null) })
            {
                Run(0.01f, 0.01f);
                RaceMarkerGame.Messages.Clear();
                Assert.True(change());
                Run(0.01f, 0.01f);
                Assert.Single(RaceMarkerGame.Messages);
            }
        }

        [Fact]
        public void Many_looks_go_out_twenty_a_frame_and_none_is_left_out()
        {
            Net.LocalPlayers.Clear();
            for (int i = 0; i < 32; i++) Add();
            Run(5f);   // one is made a frame
            Assert.Equal(32, RaceMarkerGame.Spawns.Count);
            Assert.Empty(RaceMarkerGame.Messages);
            Columns(0, 4);
            var frames = new List<int>();
            for (int i = 0; i < 30; i++)
            {
                int before = RaceMarkerGame.Messages.Count;
                Run(0.01f, 0.01f);
                frames.Add(RaceMarkerGame.Messages.Count - before);
            }
            Assert.All(frames, n => Assert.InRange(n, 0, 20));
            Assert.Equal(new[] { 20, 20, 20, 20, 20, 20, 8 }, frames.SkipWhile(n => n == 0).Take(7));
            Assert.Equal(128, RaceMarkerGame.Messages.Select(m => (m.Nb, m.Player.NetworkId)).Distinct().Count());
        }

        // ---- the source ----

        private static string Source(string path, [CallerFilePath] string here = "") =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(here), "../../src/ModdingToolkit", path));

        [Fact]
        public void Every_marker_has_its_colliders_off_and_no_race_is_ever_started()
        {
            Assert.Contains("foreach (var c in nb.GetComponentsInChildren<Collider>(true)) c.enabled = false;", Source("World/RaceMarkers/RaceMarkerGame.cs"));
            foreach (var file in new[] { "ModRaceMarkers", "RaceMarkerGame", "RaceMarkerRules" })
                Assert.DoesNotContain("StartJob(", Source("World/RaceMarkers/" + file + ".cs"));
        }

        [Fact]
        public void A_removal_reaches_a_PC_that_is_still_loading_before_the_object_goes()   // R2
        {
            var game = Source("World/RaceMarkers/RaceMarkerGame.cs");
            int told = game.IndexOf("TellLoading(nb.networkObject)", StringComparison.Ordinal);
            Assert.True(told >= 0 && told < game.IndexOf("nb.networkObject.Destroy()", StringComparison.Ordinal));
            Assert.Contains("DestroyNetworkObjectBatch(GameList.One(o))", game);
        }

        [Fact]
        public void The_world_ends_the_markers_when_it_closes_and_at_quit_after_the_mods_handlers()
        {
            var events = Source("World/WorldEvents.cs");
            Assert.Equal(2, events.Split(new[] { "                EndMarkers();" }, StringSplitOptions.None).Length - 1);
            Assert.True(events.LastIndexOf("                EndMarkers();", StringComparison.Ordinal) > events.IndexOf("Raise(UnloadingHandlers", StringComparison.Ordinal));
        }
    }
}
