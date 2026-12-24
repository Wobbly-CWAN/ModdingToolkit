using Xunit;

/// <summary>Rules in code that needs the game to run: that the check is there, not what it does in a world.</summary>
public class WiringTests
{
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void ATreeCutIsOnlyStartedAfterTheMeshCheck(string edition) =>
        Assert.Contains("WorldObjectsFeature::CanReadMeshes", Toolkit.Uses(edition, "WorldObjectsFeature", "Prepare"));

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TheToolkitsOwnMovesAskForClaims(string edition)
    {
        foreach (var method in new[] { "StepAside", "ClearPlayers", "MakeRoom" })
            Assert.Contains("PhysicsFeature::IsClaimed", Toolkit.Uses(edition, "WorldObjectsFeature", method));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void ABoundKeyWaitsForTheFlyCameraAndMenus(string edition)
    {
        Assert.Contains("BindsFeature::KeysTaken", Toolkit.Uses(edition, "BindsFeature", "Tick"));
        var asked = Toolkit.Uses(edition, "BindsFeature", "KeysTaken");
        foreach (var check in new[] { "FlyCameraFeature::Flies", "MenuFeature::IsOpen", "KitWindows::HasWindow", "KitStack::Covered" })
            Assert.Contains(check, asked);
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TreesStayWhileAGuestJoins(string edition) =>
        Assert.Contains("Net::get_HasGuests", Toolkit.Uses(edition, "WorldObjectsFeature", "get_CanChangeScenery"));

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TheSearchUpOverABuildingIsNotInSmallStepsAllTheWay(string edition) =>
        Assert.Contains("RiseSearch::Lowest", Toolkit.Uses(edition, "WorldObjectsFeature", "Above"));

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AnOutlineIsMadeAgainWhenItsRenderersAreGone(string edition) =>
        Assert.Contains("InteractOutline::AllThere", Toolkit.Uses(edition, "InteractOutline", "Highlight"));

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void HintsAreComparedBeforeTheyAreCleaned(string edition)
    {
        var uses = Toolkit.Uses(edition, "HintsFeature", "Set");
        Assert.InRange(uses.IndexOf("HintList::Same"), 0, uses.IndexOf("NotifyFeature::CleanText") - 1);
    }

    [Fact]
    public void GamePassKeepsOneListForThePadsButtonMaps() =>
        Assert.Contains("GameInput::found", Toolkit.Uses("net6.0", "GameInput", "ButtonMaps"));

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AVehicleInTheWayOfSomethingPutBackIsMovedBeforeThePush(string edition)
    {
        var uses = Toolkit.Uses(edition, "WorldObjectsFeature", "PutBackAll");
        Assert.Contains("WorldObjectsFeature::ClearCars", uses);
        Assert.InRange(uses.IndexOf("WorldObjectsFeature::ClearCars"), 0, uses.IndexOf("WorldObjectsFeature::Soften") - 1);
        Assert.Contains("WorldObjectsFeature::Claimed", Toolkit.Uses(edition, "WorldObjectsFeature", "ClearCars"));
        Assert.Contains("PhysicsFeature::IsClaimed", Toolkit.Uses(edition, "WorldObjectsFeature", "Claimed"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void LoadsAtOnceCallsTheGameDirectly(string edition) =>
        Assert.Contains("GameInstance::ShouldSceneUseLoadDelay", Toolkit.Uses(edition, "WorldObjectsFeature", "UsesLoadDelay"));
}
