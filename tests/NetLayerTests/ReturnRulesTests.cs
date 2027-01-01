using System;
using System.Linq;
using ModdingToolkit;
using Xunit;
using Coming = ModdingToolkit.ReturnRules.Coming;
using Stage = ModdingToolkit.ReturnRules.Stage;

public class ReturnRulesTests
{
    private static readonly (bool, uint, int) Host = (true, 7u, 0), Guest = (false, 3u, 0), Guests2 = (false, 3u, 1), Other = (false, 4u, 0);

    private static ReturnRules.Book<string> Book()
    {
        var book = new ReturnRules.Book<string>();
        book.Add(Host, "host");
        book.Add(Guest, "guest");
        book.Add(Guests2, "guest 2");
        book.Add(Other, "other");
        return book;
    }

    [Theory]
    [InlineData(true, 20.0f, 20.0f, true)]
    [InlineData(true, 20.5f, 20.0f, true)]
    [InlineData(true, 19.5f, 20.0f, true)]
    [InlineData(true, 20.6f, 20.0f, false)]
    [InlineData(true, 19.4f, 20.0f, false)]
    [InlineData(false, 20.0f, 20.0f, false)]
    public void The_ground_has_to_be_at_the_remembered_height(bool found, float ground, float left, bool same)
        => Assert.Equal(same, ReturnRules.SameHeight(found, ground, left));

    [Theory]
    [InlineData(false, false, false, 0f, true)]
    [InlineData(false, false, false, 1.5f, true)]
    [InlineData(false, false, false, 1.6f, false)]
    [InlineData(true, false, false, 0f, false)]
    [InlineData(false, true, false, 0f, false)]
    [InlineData(false, false, true, 0f, false)]
    public void Dead_a_cutscene_a_race_or_deep_water_is_not_remembered(bool dead, bool cutscene, bool race, float water, bool kept)
        => Assert.Equal(kept, ReturnRules.Kept(dead, cutscene, race, water));

    [Fact]
    public void The_place_first_then_eight_directions_at_1_2_and_3_m()
    {
        var spots = ReturnRules.Offsets().ToList();
        Assert.Equal(25, spots.Count);
        Assert.Equal((0f, 0f), spots[0]);
        for (int i = 1; i < spots.Count; i++)
            Assert.Equal((i - 1) / 8 + 1, Math.Sqrt(spots[i].x * spots[i].x + spots[i].z * spots[i].z), 3);
        Assert.Equal(25, spots.Select(s => (Math.Round(s.x, 2), Math.Round(s.z, 2))).Distinct().Count());
    }

    [Theory]
    [InlineData((int)Stage.None, (int)Coming.Empty, (int)Stage.None)]
    [InlineData((int)Stage.None, (int)Coming.Island, (int)Stage.None)]
    [InlineData((int)Stage.Left, (int)Coming.Empty, (int)Stage.There)]
    [InlineData((int)Stage.Left, (int)Coming.Island, (int)Stage.None)]
    [InlineData((int)Stage.Left, (int)Coming.Other, (int)Stage.None)]
    [InlineData((int)Stage.There, (int)Coming.Empty, (int)Stage.There)]
    [InlineData((int)Stage.There, (int)Coming.Island, (int)Stage.Back)]
    [InlineData((int)Stage.There, (int)Coming.Other, (int)Stage.None)]
    [InlineData((int)Stage.Back, (int)Coming.Island, (int)Stage.None)]
    [InlineData((int)Stage.Back, (int)Coming.Empty, (int)Stage.None)]
    [InlineData((int)Stage.Back, (int)Coming.Other, (int)Stage.None)]
    public void Only_the_way_there_and_back_keeps_the_places(int stage, int coming, int next)
        => Assert.Equal((Stage)next, ReturnRules.Loading((Stage)stage, (Coming)coming));

    [Fact]
    public void An_early_ask_does_not_use_the_place_up()
    {
        var book = Book();
        Assert.True(book.TryAsk(Guest, out var first));
        Assert.True(book.TryAsk(Guest, out var again));
        Assert.Equal(("guest", "guest"), (first, again));
        Assert.Equal(4, book.Waiting().Count);
    }

    [Fact]
    public void A_character_uses_the_place_up_once_it_was_asked_for()
    {
        var book = Book();
        Assert.False(book.Spawned(Guest));   // a character before the ask, as the old world's
        Assert.True(book.TryAsk(Guest, out _));
        Assert.True(book.Spawned(Guest));
        Assert.False(book.Spawned(Guest));
        Assert.False(book.TryAsk(Guest, out _));
        Assert.Equal(3, book.Waiting().Count);
        Assert.True(book.TryLeft(Guest, out var left));
        Assert.Equal("guest", left);
    }

    [Fact]
    public void A_leaver_loses_the_places_of_every_player_of_that_connection()
    {
        var book = Book();
        book.Gone(3u);
        Assert.False(book.TryAsk(Guest, out _));
        Assert.False(book.TryLeft(Guests2, out _));
        Assert.True(book.TryAsk(Host, out _));
        Assert.True(book.TryAsk(Other, out _));
        book.Gone(7u);   // the host's own players are local: no connection that leaves
        Assert.True(book.TryLeft(Host, out _));
    }

    [Fact]
    public void After_the_wait_nobody_spawns_there_but_the_places_stay_readable()
    {
        var book = Book();
        book.Expire();
        Assert.False(book.TryAsk(Host, out _));
        Assert.Empty(book.Waiting());
        Assert.True(book.TryLeft(Host, out _));
        book.Clear();
        Assert.False(book.TryLeft(Host, out _));
    }
}
