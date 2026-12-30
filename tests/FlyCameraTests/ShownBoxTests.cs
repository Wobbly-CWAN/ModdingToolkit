using ModdingToolkit;
using UnityEngine;
using Xunit;

public class ShownBoxTests
{
    private static readonly Vector3 Ahead = new Vector3(0f, 0f, 1f);

    // A ray from the origin along z against a box; NaN when it isn't hit.
    private static float Hit(Vector3 min, Vector3 max, float limit = 100f, Vector3? origin = null, Vector3? direction = null) =>
        ShownBox.Entry(origin ?? default, direction ?? Ahead, min, max, 0.3f, limit, out float d) ? d : float.NaN;

    private static float Box(float z, float limit = 100f) => Hit(new Vector3(-1f, -1f, z), new Vector3(1f, 1f, z + 2f), limit);

    [Fact]
    public void HitWhereItGoesIn() => Assert.Equal(5f, Box(5f), 3);

    [Fact]
    public void BesideItMisses() => Assert.Equal(float.NaN, Hit(new Vector3(2f, -1f, 5f), new Vector3(3f, 1f, 7f)));

    [Fact]
    public void BehindTheRayMisses() => Assert.Equal(float.NaN, Box(-5f));

    [Fact]
    public void FromInsideMisses() => Assert.Equal(float.NaN, Box(-1f));

    // What's in front hides it; something nearer than the limit wins, something beyond doesn't.
    [Fact]
    public void OnlyNearerThanTheLimit()
    {
        Assert.Equal(float.NaN, Box(5f, 4f));
        Assert.Equal(float.NaN, Box(5f, 5f));
        Assert.Equal(5f, Box(5f, 5.5f), 3);
    }

    [Fact]
    public void AFlatOrEmptyBoxIsStillThick()
    {
        var at = new Vector3(0.14f, -0.14f, 4f);
        Assert.Equal(3.85f, Hit(at, at), 3);
        var off = new Vector3(0.16f, 0f, 4f);
        Assert.Equal(float.NaN, Hit(off, off));
    }

    [Fact]
    public void AtAnAngle()
    {
        var way = new Vector3(0.6f, 0f, 0.8f);
        Assert.Equal(10f, Hit(new Vector3(5f, -1f, 8f), new Vector3(7f, 1f, 10f), direction: way), 3);
    }

    [Fact]
    public void GoingBackwardsAlongAnAxis() =>
        Assert.Equal(3f, Hit(new Vector3(-1f, -1f, -5f), new Vector3(1f, 1f, -3f), direction: new Vector3(0f, 0f, -1f)), 3);

    // A present's only collider is on OnlyRagdoll (18), which pointing skips: it has to be found by its box.
    [Fact]
    public void SolidOnlyOnASkippedLayerNeedsTheBox()
    {
        int mask = ~(1 << 2 | 1 << 9 | 1 << 18 | 1 << 20 | 1 << 22);
        Assert.False(ShownBox.PointedAt(new int[0], mask));
        Assert.False(ShownBox.PointedAt(new[] { 18 }, mask));
        Assert.False(ShownBox.PointedAt(new[] { 2, 9, 20, 22 }, mask));
        Assert.True(ShownBox.PointedAt(new[] { 12 }, mask));
        Assert.True(ShownBox.PointedAt(new[] { 18, 15 }, mask));
    }

    [Theory]
    [InlineData(-6.86f, -1.83f, -1.83f)]   // the windmill: colliders far below its tower
    [InlineData(-0.5f, 0f, -0.5f)]         // no more than 0.5 m: as before
    [InlineData(-0.51f, 0f, 0f)]
    [InlineData(0f, -3f, 0f)]              // a blade that's low for the moment: the bottom is never lowered
    public void RestsOnWhatIsShownWhenCollidersReachFarBelow(float solid, float shown, float rests) =>
        Assert.Equal(rests, ShownBox.RestingBottom(solid, shown));
    // The Super Yacht: put 0.52 m into the ground, physics would lift it off its spot.
    [Fact]
    public void OneThatDrivesRestsOnItsColliders() => Assert.Equal(-2.87f, ShownBox.RestingBottom(-2.87f, -2.35f, drives: true));

    [Fact]
    public void NothingShownRestsOnTheColliders() => Assert.Equal(-6f, ShownBox.RestingBottom(-6f, null));
}
