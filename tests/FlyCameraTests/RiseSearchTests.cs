using System;
using ModdingToolkit;
using Xunit;

public class RiseSearchTests
{
    [Fact]
    public void TheFirstFreeStepLowDown()
    {
        Assert.True(RiseSearch.Lowest(0.05f, 2.5f, 0.05f, 0.05f, up => up > 0.98f, out float up));
        Assert.Equal(1f, up, 3);
    }

    [Fact]
    public void HighUpIsFoundInFewTriesAndAsLowAsInSmallSteps()
    {
        int asked = 0;
        Assert.True(RiseSearch.Lowest(2.55f, 100f, 0.05f, 0.5f, up => { asked++; return up > 80.18f; }, out float up));
        Assert.InRange(up, 80.18f, 80.2301f);
        Assert.True(asked < 180, asked + " tries");   // 1554 in 0.05 m steps
    }

    [Fact]
    public void NothingFreeIsAskedUpToTheTop()
    {
        float highest = 0f;
        int asked = 0;
        Assert.False(RiseSearch.Lowest(2.55f, 100f, 0.05f, 0.5f, up => { asked++; highest = Math.Max(highest, up); return false; }, out _));
        Assert.Equal(100f, highest, 3);
        Assert.True(asked < 200, asked + " tries");
    }

    [Fact]
    public void GoingBackDownStopsAtWhatWasTaken()
    {
        // Free below the start too: it's never asked there.
        float lowest = 100f;
        Assert.True(RiseSearch.Lowest(3f, 10f, 0.05f, 0.5f, up => { lowest = Math.Min(lowest, up); return true; }, out float first));
        Assert.Equal(3f, first, 3);
        Assert.Equal(3f, lowest, 3);
    }
}
