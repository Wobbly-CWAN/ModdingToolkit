using System;
using System.Collections.Generic;
using ModdingToolkit;
using Xunit;

public class StartRulesTests
{
    private sealed class Offer
    {
        internal string Name;
        internal int? Place;
        internal bool Throws;
    }

    private static string Winner(StartRules.Book<Offer> book, List<string> threw = null)
    {
        bool found = StartRules.First<Offer, int>(book.All(), o => o.Throws ? throw new InvalidOperationException() : o.Place,
            (o, e) => threw?.Add(o.Name), out var who, out var place);
        Assert.Equal(found, who != null);
        if (found) Assert.Equal(who.Place.Value, place);
        return who?.Name;
    }

    [Fact]
    public void Of_two_offers_the_first_answer_wins_in_the_order_offered()
    {
        var book = new StartRules.Book<Offer>();
        var map = new Offer { Name = "map", Place = 1 };
        var mode = new Offer { Name = "mode", Place = 2 };
        book.Add(map);
        book.Add(mode);
        Assert.Equal("map", Winner(book));
        map.Place = null;
        Assert.Equal("mode", Winner(book));
        mode.Place = null;
        Assert.Null(Winner(book));
    }

    [Fact]
    public void A_throw_counts_as_no_answer()
    {
        var book = new StartRules.Book<Offer>();
        book.Add(new Offer { Name = "broken", Throws = true });
        var threw = new List<string>();
        Assert.Null(Winner(book, threw));
        book.Add(new Offer { Name = "good", Place = 3 });
        Assert.Equal("good", Winner(book, threw));
        Assert.Equal(new[] { "broken", "broken" }, threw);
    }

    [Fact]
    public void An_offer_taken_back_twice_takes_nothing_else_along()
    {
        var book = new StartRules.Book<Offer>();
        var one = new Offer { Name = "one", Place = 1 };
        book.Add(one);
        book.Add(new Offer { Name = "two", Place = 2 });
        book.Remove(one);
        book.Remove(one);
        Assert.Equal(1, book.Count);
        Assert.Equal("two", Winner(book));
    }

    [Fact]
    public void The_highest_height_counts_and_no_number_is_off()
    {
        Assert.Equal(-1, StartRules.Highest(new float?[0]));
        Assert.Equal(-1, StartRules.Highest(new float?[] { null, float.NaN, float.PositiveInfinity, float.NegativeInfinity }));
        Assert.Equal(1, StartRules.Highest(new float?[] { 100f, 300f }));
        Assert.Equal(0, StartRules.Highest(new float?[] { 300f, null, 100f }));
        Assert.Equal(2, StartRules.Highest(new float?[] { null, float.NaN, -5f }));
        Assert.Equal(0, StartRules.Highest(new float?[] { 100f, 100f }));
    }

    [Theory]
    [InlineData(false, 99f, false, 10f, true)]
    [InlineData(false, 100f, false, 10f, false)]   // at the height isn't below it
    [InlineData(true, 99f, false, 10f, false)]     // dead: the game brings them back
    [InlineData(null, 99f, false, 10f, false)]
    [InlineData(false, null, false, 10f, false)]   // no character
    [InlineData(false, 99f, true, 10f, false)]     // being moved
    [InlineData(false, 99f, false, 9.9f, false)]   // still resting
    public void Who_has_fallen(bool? dead, float? height, bool moved, float now, bool fallen) =>
        Assert.Equal(fallen, StartRules.Fallen(dead, height, moved, 100f, now, 10f));

    [Theory]
    [InlineData(101f, true)]
    [InlineData(200f, true)]
    [InlineData(100.9f, false)]
    [InlineData(100f, false)]
    [InlineData(20f, false)]
    public void A_place_has_to_be_a_metre_above_Below(float place, bool usable) =>
        Assert.Equal(usable, StartRules.Usable(place, 100f));

    [Fact]
    public void The_rest_is_five_seconds() => Assert.Equal(5f, StartRules.RestSeconds);
}
