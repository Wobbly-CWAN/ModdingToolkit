using ModdingToolkit;
using Xunit;

public class BundlePickTests
{
    private const string Exact = "M.shaders.2022.3.62f2.bundle", Minor = "M.shaders.2022.3.bundle", Plain = "M.shaders.bundle",
        Old = "M.shaders.2020.3.bundle";

    [Fact]
    public void TheClosestVersionWins()
    {
        Assert.Equal(Exact, BundlePick.Pick(new[] { Plain, Minor, Exact }, "2022.3.62f2"));
        Assert.Equal(Minor, BundlePick.Pick(new[] { Plain, Minor, Exact }, "2022.3.10f1"));
        Assert.Equal(Plain, BundlePick.Pick(new[] { Plain, Minor }, "2020.3.44f1"));
    }

    [Fact]
    public void AnotherVersionsFileIsNotTaken()
    {
        Assert.Null(BundlePick.Pick(new[] { Minor }, "2020.3.44f1"));
        Assert.Equal(Old, BundlePick.Pick(new[] { Minor, Old }, "2020.3.44f1"));
        Assert.True(BundlePick.Any(new[] { Minor }));
    }

    [Fact]
    public void OtherFilesAreNoShaderFile()
    {
        var files = new[] { "M.icon.png", "M.sounds.bundle" };
        Assert.Null(BundlePick.Pick(files, "2022.3.62f2"));
        Assert.False(BundlePick.Any(files));
        Assert.Equal("2022.3", BundlePick.Short("2022.3.62f2"));
    }
}
