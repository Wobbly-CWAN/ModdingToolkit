using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

public class CutTests
{
    // Each triangle has three vertices of its own, all at (x, 1, 0).
    private static void Mesh(float[] xs, out float[] world, out int[] indices)
    {
        world = xs.SelectMany(x => new[] { x, 1f, 0f, x, 1f, 0.1f, x, 1.1f, 0f }).ToArray();
        indices = Enumerable.Range(0, xs.Length * 3).ToArray();
    }

    private static List<int[]> Runs(float[] xs, int size)
    {
        Mesh(xs, out var w, out var i);
        return MeshCut.ExactRuns(w, i, 0f, 0f, 0f, 1f, 0.3f, 4f, new[] { size });
    }

    [Fact]
    public void RunFound() => Assert.Equal(new[] { 1, 2, 3 }, Assert.Single(Runs(new[] { 9f, 0f, 0f, 0f, 9f }, 3)));

    [Fact]
    public void RunAtTheEndFound() => Assert.Equal(new[] { 1, 2 }, Assert.Single(Runs(new[] { 9f, 0f, 0f }, 2)));

    [Fact]
    public void TooLongOrTooShortGivesNone()
    {
        Assert.Empty(Runs(new[] { 0f, 0f, 0f, 0f, 9f }, 3));
        Assert.Empty(Runs(new[] { 0f, 0f, 9f, 9f }, 3));
    }

    [Fact]
    public void TwoTreesGiveTwoRuns() => Assert.Equal(2, Runs(new[] { 0f, 0f, 9f, 0f, 0f }, 2).Count);

    [Fact]
    public void AStrayTriangleElsewhereDoesntMatter() => Assert.Single(Runs(new[] { 0f, 9f, 0f, 0f, 9f, 9f, 0f }, 2));

    [Fact]
    public void RestAndTreeHaveEveryTriangleOnce()
    {
        var indices = new[] { 0, 1, 2, 2, 1, 3, 3, 4, 5, 5, 4, 0 };
        var rest = MeshCut.Keep(indices, 6, t => t != 1 && t != 2, out var restOrder);
        var tree = MeshCut.Keep(indices, 6, t => t == 1 || t == 2, out var treeOrder);
        var all = Old(rest, restOrder).Concat(Old(tree, treeOrder)).OrderBy(s => s).ToArray();
        Assert.Equal(Old(indices, Enumerable.Range(0, 6).ToArray()).OrderBy(s => s).ToArray(), all);
        Assert.Equal(restOrder.Length, restOrder.Distinct().Count());
        Assert.Equal(rest.Distinct().Count(), restOrder.Length);
        Assert.Equal(tree.Distinct().Count(), treeOrder.Length);
    }

    private static IEnumerable<string> Old(int[] made, int[] order) =>
        Enumerable.Range(0, made.Length / 3).Select(t => $"{order[made[t * 3]]},{order[made[t * 3 + 1]]},{order[made[t * 3 + 2]]}");
}
