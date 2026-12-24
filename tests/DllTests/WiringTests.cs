using System.IO;
using System.Runtime.CompilerServices;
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
    public void APartAScriptHasToldToMoveIsHeldWhereItIs(string edition)
    {
        var made = Toolkit.Uses(edition, "WorldObjectsFeature", "MakeReal");
        Assert.Contains("WorldObjectsFeature::HoldStill", made);
        Assert.InRange(made.IndexOf("WorldObjectsFeature::HoldStill"), 0, made.IndexOf("Standing::Prepare") - 1);
        var held = Toolkit.Uses(edition, "WorldObjectsFeature", "HoldStill");
        Assert.Contains("Rigidbody::MovePosition", held);
        Assert.Contains("Rigidbody::MoveRotation", held);
    }

    // A loose door hangs on the world by a joint anchored where it was made: after a move the anchor moves with it.
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AMovedThingsJointsOnTheWorldAreAnchoredAnewBeforeItIsLetLoose(string edition)
    {
        var loosen = Toolkit.Uses(edition, "WorldObjectsFeature", "Loosen");
        Assert.Contains("WorldObjectsFeature::Reanchor", loosen);
        Assert.InRange(loosen.IndexOf("WorldObjectsFeature::Reanchor"), 0, loosen.IndexOf("Rigidbody::set_isKinematic") - 1);
        var anchor = Toolkit.Uses(edition, "WorldObjectsFeature", "Reanchor");
        foreach (var member in new[] { "Joint::set_autoConfigureConnectedAnchor", "Joint::set_axis", "Joint::set_connectedAnchor", "Transform::TransformPoint" })
            Assert.Contains(member, anchor);
        foreach (var method in new[] { "Fix", "PutDown" }) Assert.Contains("Handle::Moved", Toolkit.Uses(edition, "WorldObjectsFeature", method));
    }

    // The arguments aren't members, so they're read from the source: no owner, in the chunk system, the transform sent.
    [Fact]
    public void AStandingThingsSpawnSendsItsPlace() =>
        Assert.Contains("ModInterop.Call(spawnNow, null, prefab, position, rotation, null, true, true)",
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(Source()), "../../src/ModdingToolkit/World/WorldObjectsFeature.Standing.cs")));

    private static string Source([CallerFilePath] string path = null) => path;

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void LoadsAtOnceCallsTheGameDirectly(string edition) =>
        Assert.Contains("GameInstance::ShouldSceneUseLoadDelay", Toolkit.Uses(edition, "WorldObjectsFeature", "UsesLoadDelay"));
}
