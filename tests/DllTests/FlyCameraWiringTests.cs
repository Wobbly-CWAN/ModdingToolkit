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
        foreach (var option in new[] { "OwnInput", "PassThrough", "HoldBody" })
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
    public void ACameraWithoutHoldBodyStillEndsAsItDid(string edition)
    {
        var lost = Toolkit.Uses(edition, "FlyCameraFeature", "Lost");
        foreach (var asked in new[] { "ModPlayer::get_IsDead", "ModPlayer::get_IsSeated", "ModPlayer::get_InCutscene",
                     "PlayerController::GetPlayerCharacter", "GameplayCamera::GetCameraFocus", "FlySession::Character" })
            Assert.Contains(asked, lost);
        var tick = Toolkit.Uses(edition, "FlyCameraFeature", "Tick");
        Assert.Contains("ModFlyCamera::HoldBody", tick);
        Assert.Contains("FlyCameraFeature::Lost", tick);
        Assert.Contains("FlyCameraFeature::LostHeld", tick);
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AHeldCameraOutlivesItsCharacter(string edition)
    {
        var held = Toolkit.Uses(edition, "FlyCameraFeature", "LostHeld");
        foreach (var asked in new[] { "ModPlayer::get_IsDead", "ModPlayer::get_IsSeated", "ModPlayer::get_InCutscene",
                     "PlayerController::GetPlayerCharacter" })
            Assert.DoesNotContain(asked, held);
        Assert.Contains("FlyCameraFeature::TakeFocus", held);
        Assert.Contains("Net::get_IsAuthority", Toolkit.Uses(edition, "FlyCameraFeature", "KeepBody"));
        Assert.Contains("PlayerMovesGame::MoveAndLand", Toolkit.Uses(edition, "FlyCameraFeature", "MoveBack"));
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
