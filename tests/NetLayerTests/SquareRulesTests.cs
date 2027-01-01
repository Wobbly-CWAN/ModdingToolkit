using System.Collections.Generic;
using ModdingToolkit;
using Xunit;

public class SquareRulesTests
{
    private int asked;
    private bool going = true;

    private bool Ask() { asked++; return going; }

    // Told by the game's queue type alone, never by an object's mode: a joined PC passes mode Unload on every version.
    [Fact]
    public void OnlyAQueueCancelsRemovals()
    {
        Assert.True(SquareRules.CancelsRemovals(typeof(Queue<int>)));
        Assert.False(SquareRules.CancelsRemovals(typeof(List<int>)));
    }

    [Fact]
    public void AnUnknownSceneIsNotAskedAbout()
    {
        var r = new SquareRules();
        Assert.False(r.Leaving(1, 10, Ask, out bool healed));
        Assert.False(healed);
        Assert.Equal(0, asked);
    }

    [Fact]
    public void ANotedSceneIsAskedOnceAFrame()
    {
        var r = new SquareRules();
        Assert.False(r.Has(1));
        r.Note(1);
        Assert.True(r.Has(1));
        Assert.True(r.Leaving(1, 10, Ask, out _));
        Assert.True(r.Leaving(1, 10, Ask, out _));
        Assert.Equal(1, asked);
        Assert.True(r.Leaving(1, 11, Ask, out _));
        Assert.Equal(2, asked);
    }

    [Fact]
    public void ARemovalThatNeverCameHeals()
    {
        var r = new SquareRules();
        r.Note(1);
        going = false;
        Assert.False(r.Leaving(1, 10, Ask, out bool healed));
        Assert.True(healed);
        Assert.False(r.Leaving(1, 11, Ask, out healed));
        Assert.False(healed);
        Assert.Equal(1, asked);
        Assert.Equal(0, r.Count);
    }

    [Fact]
    public void NotedAgainAndCleared()
    {
        var r = new SquareRules();
        r.Note(1);
        going = false;
        r.Leaving(1, 10, Ask, out _);
        going = true;
        r.Note(1);
        Assert.True(r.Leaving(1, 10, Ask, out _));
        Assert.False(r.Leaving(2, 10, Ask, out _));
        r.Clear();
        Assert.False(r.Leaving(1, 10, Ask, out _));
        Assert.Equal(0, r.Count);
    }
}
