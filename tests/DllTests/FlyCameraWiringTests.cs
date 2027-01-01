using System.Linq;
using Xunit;

/// <summary>
/// The fly camera's 0.9.0 options need the game to run; what can be seen in the DLL is that they are wired, and that a camera
/// without them takes the same way as before.
/// </summary>
public class FlyCameraWiringTests
{
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TheNewOptionsAreOffUnlessSet(string edition)
    {
        var made = Toolkit.Uses(edition, "ModFlyOptions", ".ctor");
        foreach (var option in new[] { "OwnInput", "PassThrough" })
            Assert.DoesNotContain(made, use => use.Contains(option));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void ASteeredCameraReadsNoKeys(string edition)
    {
        Assert.Contains("FlyInput::Read", Toolkit.Uses(edition, "FlyCameraFeature", "Move"));
        Assert.Contains("ModFlyCamera::OwnInput", Toolkit.Uses(edition, "FlyCameraFeature", "Move"));
        var steered = Toolkit.Uses(edition, "FlyCameraFeature", "MoveDriven");
        Assert.Contains("FlyDrive::Take", steered);
        Assert.DoesNotContain(steered, use => use.StartsWith("FlyInput::"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void PassingThroughGetsTheGround(string edition)
    {
        var begin = Toolkit.Uses(edition, "FlyCameraFeature", "TryBegin");
        Assert.Contains("ModFlyCamera::PassThrough", begin);
        Assert.Contains("FlyMotion::Floor", begin);
        Assert.Contains("GameArrays::RaycastNonAlloc", Toolkit.Uses(edition, "FlyCameraFeature", "Floor"));
    }
}
