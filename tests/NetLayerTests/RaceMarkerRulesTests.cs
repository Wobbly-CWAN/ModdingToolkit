using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    [Collection("race markers")]
    public class RaceMarkerRulesTests
    {
        private readonly RaceMarkerRules.Sends sends = new RaceMarkerRules.Sends();
        private readonly List<RaceMarkerRules.Wanted> wanted = new List<RaceMarkerRules.Wanted>();

        private static RaceMarkerRules.Wanted One(ModRaceMarkerLook look, uint player = 7, bool local = false, int marker = 1, int @object = 1) =>
            new RaceMarkerRules.Wanted(marker, @object, player, local, look);

        private List<RaceMarkerRules.Wanted> Due(float now, params RaceMarkerRules.Wanted[] these)
        {
            var into = new List<RaceMarkerRules.Wanted>();
            sends.Due(now, these, into);
            return into;
        }

        // The times something is sent, asked ten times a second.
        private List<float> Times(Func<float, RaceMarkerRules.Wanted> at, float until)
        {
            var times = new List<float>();
            for (int i = 0; i <= until * 10f; i++)
                if (Due(i / 10f, at(i / 10f)).Count > 0) times.Add(i / 10f);
            return times;
        }

        [Fact]
        public void A_look_is_four_node_numbers_with_one_of_them_chosen()
        {
            Assert.IsType<short[]>(RaceMarkerRules.Nodes(ModRaceMarkerLook.Green));
            Assert.Equal(new short[] { -1, -1, -1, -1 }, RaceMarkerRules.Nodes(ModRaceMarkerLook.Hidden));
            Assert.Equal(new short[] { 0, -1, -1, -1 }, RaceMarkerRules.Nodes(ModRaceMarkerLook.Green));
            Assert.Equal(new short[] { -1, 0, -1, -1 }, RaceMarkerRules.Nodes(ModRaceMarkerLook.Yellow));
            Assert.Equal(new short[] { -1, -1, 0, -1 }, RaceMarkerRules.Nodes(ModRaceMarkerLook.Red));
            Assert.Equal(new short[] { -1, -1, -1, 0 }, RaceMarkerRules.Nodes(ModRaceMarkerLook.Finish));
        }

        [Fact]
        public void A_joined_player_is_sent_to_at_once_and_twice_more()
        {
            Assert.Empty(Due(0f));   // no character yet
            var times = new List<float>();
            for (int i = 10; i <= 700; i++)
                if (Due(i / 10f, One(ModRaceMarkerLook.Green)).Count > 0) times.Add(i / 10f);
            Assert.Equal(new[] { 1f, 4f, 11f }, times);
        }

        [Fact]
        public void A_player_of_this_PC_is_sent_to_once() =>
            Assert.Equal(new[] { 0f }, Times(_ => One(ModRaceMarkerLook.Green, local: true), 60f));

        [Fact]
        public void A_repeat_carries_the_look_wanted_then()
        {
            Assert.Equal(ModRaceMarkerLook.Green, Due(0f, One(ModRaceMarkerLook.Green)).Single().Look);
            Assert.Equal(ModRaceMarkerLook.Red, Due(1f, One(ModRaceMarkerLook.Red)).Single().Look);
            Assert.Empty(Due(2f, One(ModRaceMarkerLook.Red)));
            Assert.Empty(Due(3f, One(ModRaceMarkerLook.Red)));
            Assert.Equal(ModRaceMarkerLook.Red, Due(4f, One(ModRaceMarkerLook.Red)).Single().Look);
            Assert.Equal(ModRaceMarkerLook.Red, Due(11f, One(ModRaceMarkerLook.Red)).Single().Look);
            Assert.Empty(Due(60f, One(ModRaceMarkerLook.Red)));
        }

        [Fact]
        public void A_changed_look_gets_its_own_repeats()
        {
            Assert.Equal(new[] { 0f, 3f, 10f, 40f, 43f, 50f },
                Times(now => One(now < 40f ? ModRaceMarkerLook.Green : ModRaceMarkerLook.Red), 100f));
        }

        [Fact]
        public void A_new_object_gets_everything_anew()
        {
            Assert.Single(Due(0f, One(ModRaceMarkerLook.Green)));
            Assert.Single(Due(3f, One(ModRaceMarkerLook.Green)));
            Assert.Single(Due(10f, One(ModRaceMarkerLook.Green)));
            Assert.Empty(Due(40f, One(ModRaceMarkerLook.Green)));
            Assert.Single(Due(41f, One(ModRaceMarkerLook.Green, @object: 2)));
            Assert.Single(Due(44f, One(ModRaceMarkerLook.Green, @object: 2)));
        }

        [Fact]
        public void No_more_than_twenty_a_frame_and_nobody_is_left_out()
        {
            var all = new List<RaceMarkerRules.Wanted>();
            for (int marker = 1; marker <= 32; marker++)
                for (uint player = 1; player <= 4; player++)
                    all.Add(One(ModRaceMarkerLook.Green, player, marker: marker, @object: marker));
            var seen = new HashSet<(int, uint)>();
            for (int frame = 0; frame < 7; frame++)
            {
                var due = Due(frame * 0.02f, all.ToArray());
                Assert.True(due.Count <= 20, due.Count.ToString());
                foreach (var one in due) Assert.True(seen.Add((one.Marker, one.Player)), "twice");
            }
            Assert.Equal(128, seen.Count);
        }

        [Fact]
        public void Those_waiting_longest_come_first()
        {
            var first = Enumerable.Range(1, 30).Select(n => One(ModRaceMarkerLook.Green, marker: n, local: true)).ToArray();
            Assert.Equal(20, Due(0f, first).Count);
            var more = Enumerable.Range(31, 30).Select(n => One(ModRaceMarkerLook.Green, marker: n, local: true)).ToArray();
            var due = Due(1f, more.Concat(first).ToArray());
            Assert.Equal(Enumerable.Range(21, 10), due.Take(10).Select(d => d.Marker));
        }

        [Fact]
        public void Nothing_is_sent_for_what_stays_hidden_or_unchanged()
        {
            Assert.Empty(Times(_ => One(ModRaceMarkerLook.Hidden), 20f));
            Assert.Single(Due(21f, One(ModRaceMarkerLook.Green, local: true, player: 8)));
            for (int i = 0; i < 200; i++) Assert.Empty(Due(22f + i, One(ModRaceMarkerLook.Green, local: true, player: 8)));
            Assert.Equal(ModRaceMarkerLook.Hidden, Due(300f, One(ModRaceMarkerLook.Hidden, local: true, player: 8)).Single().Look);
        }

        [Fact]
        public void Hidden_is_sent_to_who_was_not_there_when_the_object_was_new()
        {
            Assert.Single(Due(0f, One(ModRaceMarkerLook.Green)));
            Assert.Empty(Due(1f));
            Assert.Equal(ModRaceMarkerLook.Hidden, Due(2f, One(ModRaceMarkerLook.Hidden)).Single().Look);
        }

        [Fact]
        public void Who_comes_to_a_shown_object_is_told_that_it_is_hidden()
        {
            Assert.Single(Due(0f, One(ModRaceMarkerLook.Green)));
            var due = Due(1f, One(ModRaceMarkerLook.Green), One(ModRaceMarkerLook.Hidden, player: 8));
            Assert.Equal(8u, due.Single().Player);
            Assert.Equal(ModRaceMarkerLook.Hidden, due.Single().Look);
        }

        [Fact]
        public void Every_reason_has_words_of_its_own()
        {
            var words = Enum.GetValues(typeof(ModRaceMarkerResult)).Cast<ModRaceMarkerResult>().Where(r => r != ModRaceMarkerResult.Done)
                .Select(RaceMarkerRules.Words).ToList();
            Assert.Equal(new[] { "not the host", "no world is loaded", "not in this game version", "too many at once", "that part of the map isn't loaded",
                "the game couldn't make it" }, words);
            Assert.Null(RaceMarkerRules.Words(ModRaceMarkerResult.Done));
        }

        [Fact]
        public void The_warning_names_who_holds_them_only_when_there_are_too_many()
        {
            var holders = new[] { new KeyValuePair<string, int>("Map Overlay", 32) };
            Assert.Equal("A light column for Map Overlay wasn't made: too many at once (Map Overlay 32 of 32)",
                RaceMarkerRules.Refusal(ModRaceMarkerKind.Column, "Map Overlay", ModRaceMarkerResult.TooMany, holders));
            Assert.Equal("A race ring for Map Overlay wasn't made: not the host",
                RaceMarkerRules.Refusal(ModRaceMarkerKind.Ring, "Map Overlay", ModRaceMarkerResult.NotAuthority, holders));
        }

        [Fact]
        public void A_look_nobody_knows_is_hidden()   // T1
        {
            Assert.Equal(new short[] { -1, -1, -1, -1 }, RaceMarkerRules.Nodes((ModRaceMarkerLook)99));
            Assert.Equal(new short[] { -1, -1, -1, -1 }, RaceMarkerRules.Nodes((ModRaceMarkerLook)(-1)));
        }

        [Fact]
        public void A_place_without_a_square_has_the_scenes_name()   // T2
        {
            Assert.Equal("square", RaceMarkerRules.Area("square", true, () => "scene"));
            Assert.Null(RaceMarkerRules.Area(null, true, () => "scene"));
            Assert.Equal("scene", RaceMarkerRules.Area(null, false, () => "scene"));
            Assert.Null(RaceMarkerRules.Area(null, false, () => null));
        }

        [Fact]
        public void The_numbers_of_the_enums_stay()
        {
            Assert.Equal(new[] { 0, 1 }, Enum.GetValues(typeof(ModRaceMarkerKind)).Cast<object>().Select(Convert.ToInt32));
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Enum.GetValues(typeof(ModRaceMarkerLook)).Cast<object>().Select(Convert.ToInt32));
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6 }, Enum.GetValues(typeof(ModRaceMarkerResult)).Cast<object>().Select(Convert.ToInt32));
        }
    }
}
