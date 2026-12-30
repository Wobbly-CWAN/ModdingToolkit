using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using UnityEngine;
using Xunit;

public class CarSpotTests
{
    private static float Far(Vector2 v) => (float)Math.Sqrt(v.x * v.x + v.y * v.y);

    [Fact]
    public void NearestFirstAndNoPlaceTwice()
    {
        var steps = CarSpot.Steps().ToList();
        Assert.Equal(16 * 26, steps.Count);   // 0.5 to 6 m every 0.5, then to 20 m every 1
        for (int i = 1; i < steps.Count; i++) Assert.True(Far(steps[i]) >= Far(steps[i - 1]) - 0.001f);
        Assert.Equal(steps.Count, steps.Select(s => ((int)Math.Round(s.x * 100f), (int)Math.Round(s.y * 100f))).Distinct().Count());
        Assert.Equal(0.5f, Far(steps[0]), 3);
        Assert.Equal(20f, Far(steps[steps.Count - 1]), 3);
    }

    [Fact]
    public void ACarAcrossAWallGetsAPlaceBesideIt()
    {
        // A wall 4 m long and 0.3 m thick, a car 2 x 4 m across its middle.
        Vector2 min = new Vector2(-2f, -0.15f), max = new Vector2(2f, 0.15f), half = new Vector2(1f, 2f);
        Assert.False(CarSpot.Outside(new Vector2(0f, 0f), half, min, max));
        var first = CarSpot.Steps().First(s => CarSpot.Outside(s, half, min, max));
        Assert.InRange(Far(first), 2.4f, 3.5f);
    }

    private static float?[] Ground(params float?[] y) => y;
    private static readonly float[] Dry = new float[5];

    [Fact]
    public void ACornerWithoutGroundIsRefused() =>
        Assert.False(CarSpot.Stands(Ground(8f, 8f, 8f, null, 8f), Dry, 8f, false, out _));

    [Fact]
    public void GroundFarBelowOrAboveIsRefused()
    {
        Assert.False(CarSpot.Stands(Ground(6f, 6f, 6f, 6f, 6f), Dry, 8f, false, out _));
        Assert.False(CarSpot.Stands(Ground(9.2f, 9.2f, 9.2f, 9.2f, 9.2f), Dry, 8f, false, out _));
        Assert.True(CarSpot.Stands(Ground(8f, 8f, 8f, 8f, 8f), Dry, 7.35f, false, out float top));
        Assert.Equal(8f, top, 3);
    }

    [Fact]
    public void ASlopeUpToSixtyCentimetresHoldsItByItsHighestPoint()
    {
        Assert.True(CarSpot.Stands(Ground(8f, 8.2f, 8.5f, 8.3f, 8f), Dry, 8f, false, out float top));
        Assert.Equal(8.5f, top, 3);
        Assert.False(CarSpot.Stands(Ground(8f, 8.2f, 8.7f, 8.3f, 8f), Dry, 8f, false, out _));
    }

    [Fact]
    public void ACarStaysOutOfWaterAndABoatStaysInIt()
    {
        var level = Ground(8f, 8f, 8f, 8f, 8f);
        Assert.False(CarSpot.Stands(level, new[] { 0f, 0f, 0.4f, 0f, 0f }, 8f, false, out _));
        Assert.True(CarSpot.Stands(level, new[] { 0.2f, 0.2f, 0.2f, 0.2f, 0.2f }, 8f, false, out _));
        Assert.True(CarSpot.Stands(level, new[] { 0.6f, 0.6f, 0.6f, 0.6f, 0.6f }, 8.4f, true, out float top));
        Assert.Equal(8.4f, top, 3);
        Assert.False(CarSpot.Stands(level, new[] { 0.6f, 0.6f, 0.4f, 0.6f, 0.6f }, 8.4f, true, out _));
    }
}
