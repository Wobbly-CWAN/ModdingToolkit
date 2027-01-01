using System.Linq;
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
    public void AMoveIsToldWhenItsPlayerIsMovedClear(string edition)
    {
        foreach (var method in new[] { "StepAside", "StepBack", "ClearPlayers" })
            Assert.Contains("PlayerMoves::Shifted", Toolkit.Uses(edition, "WorldObjectsFeature", method));
        Assert.Contains("MoveRules::Shifted", Toolkit.Uses(edition, "PlayerMoves", "Shifted"));
        Assert.Contains("Move::Expected", Toolkit.Uses(edition, "PlayerMoves", "Verify"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TheCursorsKeyIsMadeAndReadInOnePlace(string edition)
    {
        Assert.Contains("KitCursorKey::Split", Toolkit.Uses(edition, "KitHost", "PlaceCursor"));
        Assert.Contains("KitCursorKey::With", Toolkit.Uses(edition, "KitHost", "OpenFrom"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void LandingWakesStraightensAndTurns(string edition)
    {
        var uses = Toolkit.Uses(edition, "PlayerMovesGame", "MoveAndLand");
        foreach (var call in new[] { "Wakeup", "ResetBodyPose", "SetRotation" })
            Assert.Contains(uses, u => u.EndsWith("::" + call));
        Assert.Contains("PlayerMovesGame::MoveAndLand", Toolkit.Uses(edition, "PlayerMoves", "Act"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void ASeatIsToldToTheOtherPcsAgain(string edition)
    {
        Assert.Contains("PlayerMovesGame::TellTransform", Toolkit.Uses(edition, "PlayerMoves", "Sat"));
        Assert.Contains("PlayerMoves::Sat", Toolkit.Uses(edition, "PlayerMoves", "VerifySeat"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void ATakeNeverGoesThroughTheHostsCopy(string edition)
    {
        foreach (var method in new[] { "TakeMoney", "Take", "TakeHere" })
            Assert.DoesNotContain("PlayerMoney::GamePath", Toolkit.Uses(edition, "PlayerMoney", method));
        Assert.Contains("MoneyNet::SendTake", Toolkit.Uses(edition, "PlayerMoney", "Take"));
        Assert.Contains("PlayerMoney::TakeHere", Toolkit.Uses(edition, "MoneyNet", "OnTake"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TheMoneyStatusesKeepTheirNumbers(string edition)
    {
        var values = Toolkit.Type(edition, "ModMoneyStatus").Fields.Where(f => f.IsStatic).Select(f => f.Name + "=" + (int)f.Constant);
        Assert.Equal("Done=0 Unchanged=1 NotAuthority=2 NotInWorld=3 NoSave=4 Unavailable=5 Failed=6 NotEnough=7", string.Join(" ", values));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AVehicleChangeAsksForClaimsAndLetsTheExtrasOutFirst(string edition)
    {
        var uses = Toolkit.Uses(edition, "VehicleMoves", "Move");
        Assert.Contains("ModPhysics::IsClaimed", Toolkit.Uses(edition, "VehicleMoves", "ClaimedBy"));
        Assert.Contains("VehicleMoves::ClaimedBy", uses);
        Assert.Contains("VehicleRules::Fit", uses);
        Assert.InRange(uses.IndexOf("PlayerMovesGame::ExitSeat"), 0, uses.IndexOf("PlayerMovesGame::Transfer") - 1);
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AVehicleThatGoesOnGetsItsSpeedBeforeItIsSwitchedOffAndOn(string edition)
    {
        var push = Toolkit.Uses(edition, "PlayerMovesGame", "Push");
        Assert.InRange(push.IndexOf("Rigidbody::set_velocity"), 0, push.IndexOf("PlayerVehicle::SetVehicleEnabled") - 1);
        var hold = Toolkit.Uses(edition, "PlayerMovesGame", "Hold");
        Assert.Single(hold, "PlayerVehicle::AddNotAllowedOptimizationHandle");
        Assert.Single(hold, "PlayerVehicle::SetLockMovement");
        Assert.DoesNotContain("PlayerVehicle::IsLockedMovement", Toolkit.Uses(edition, "VehicleMoves", "Move"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void BothRespawnsMakeTheirSpawnPointInOnePlace(string edition)
    {
        Assert.Contains("SpawnPoints::Make", Toolkit.Uses(edition, "RespawnFeature", "Point"));
        Assert.Contains("SpawnPoints::Make", Toolkit.Uses(edition, "PlayerMovesGame", "SpawnPoint"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void ABoundKeyWaitsForTheFlyCameraAndMenus(string edition)
    {
        Assert.Contains("BindsFeature::Pressed", Toolkit.Uses(edition, "BindsFeature", "Tick"));
        Assert.Contains("BindsFeature::KeysTaken", Toolkit.Uses(edition, "BindsFeature", "Pressed"));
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

    // A loose door is its own leaf: frozen it never opens, so for a hinge on the world the hinge holds it instead.
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AFixedThingOnAHingeIsHeldByTheHinge(string edition)
    {
        var fix = Toolkit.Uses(edition, "WorldObjectsFeature", "Fix");
        Assert.Contains("WorldObjectsFeature::Hang", fix);
        var hang = Toolkit.Uses(edition, "WorldObjectsFeature", "Hang");
        var order = new[] { "Joint::set_breakForce", "Joint::set_axis", "Joint::set_connectedAnchor", "Rigidbody::set_isKinematic" }
            .Select(m => hang.IndexOf(m)).ToList();
        Assert.True(order[0] >= 0, "no breakForce");
        Assert.Equal(order.OrderBy(i => i), order);
        foreach (var method in new[] { "Second", "HoldCore" }) Assert.Contains("Handle::Hung", Toolkit.Uses(edition, "WorldObjectsFeature", method));
        Assert.Contains("WorldObjectsFeature::Hang", Toolkit.Uses(edition, "WorldObjectsFeature", "CancelHold"));
        var keep = Toolkit.Uses(edition, "WorldObjectsFeature", "KeepHung");
        Assert.Contains("WorldObjectsFeature::Hang", keep);
        Assert.Contains("Vector3::Distance", keep);
    }

    // Without a hinge on the world nothing changes: frozen first as before, and only then the question about a hinge.
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AThingWithoutAHingeIsStillFrozen(string edition)
    {
        var fix = Toolkit.Uses(edition, "WorldObjectsFeature", "Fix");
        int frozen = fix.IndexOf("Rigidbody::set_isKinematic"), asked = fix.IndexOf("WorldObjectsFeature::HingeOf");
        Assert.InRange(frozen, 0, asked - 1);
        Assert.InRange(asked, 0, fix.IndexOf("WorldObjectsFeature::Hang") - 1);
        Assert.Contains("Joint::get_connectedBody", Toolkit.Uses(edition, "WorldObjectsFeature", "HingeOf"));
    }

    // A working door (a standing thing) turns as a whole: its place is the one it was made at, not how it stands now.
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AnOpenWorkingDoorIsPickedUpShut(string edition)
    {
        var made = Toolkit.Uses(edition, "WorldObjectsFeature", "MakeReal");
        foreach (var member in new[] { "WorldObjectsFeature::HingeOf", "Handle::Hung", "Handle::ShutAt", "Handle::ShutTurn" })
            Assert.Contains(member, made);
        var held = Toolkit.Uses(edition, "WorldObjectsFeature", "HoldStand");
        Assert.Contains("Handle::ShutAt", held);
        Assert.Contains("Handle::ShutTurn", held);
    }

    // The Fire Station Door has no hinge: its script turns the whole thing, so it too goes into the hand as it was made.
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void ADoorThatTurnsAsAWholeIsPickedUpShut(string edition)
    {
        Assert.Contains("Handle::Turns", Toolkit.Uses(edition, "WorldObjectsFeature", "MakeReal"));
        Assert.Contains("Handle::Turns", Toolkit.Uses(edition, "WorldObjectsFeature", "HoldStand"));
        Assert.Contains("GetComponent<ToggleDoor>()",
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(Source()), "../../src/ModdingToolkit/World/WorldObjectsFeature.Standing.cs")));
    }

    // The arguments aren't members, so they're read from the source: no owner, in the chunk system, the transform sent.
    [Fact]
    public void AStandingThingsSpawnSendsItsPlace() =>
        Assert.Contains("ModInterop.Call(spawnNow, null, prefab, position, rotation, null, true, true)",
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(Source()), "../../src/ModdingToolkit/World/WorldObjectsFeature.Standing.cs")));

    private static string Source([CallerFilePath] string path = null) => path;

    // The unscaled clock is read for the late line only (SessionExit.GameClock), never to decide when someone leaves.
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void AKickedPlayersSecondsAreRealOnes(string edition)
    {
        foreach (var method in new[] { "Disconnect", "Tick" })
        {
            var uses = Toolkit.Uses(edition, "SessionExit", method);
            Assert.Contains("Time::get_realtimeSinceStartup", uses);
            Assert.DoesNotContain("Time::get_unscaledTime", uses);
        }
        Assert.DoesNotContain("SessionExit::GameClock", Toolkit.Uses(edition, "SessionExit", "Tick"));
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void CooldownsAreKeptByTheBook(string edition) =>
        Assert.Contains("CooldownBook::Take", Toolkit.Uses(edition, "ConsoleFeature", "CooldownOk"));

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void LoadsAtOnceCallsTheGameDirectly(string edition) =>
        Assert.Contains("GameInstance::ShouldSceneUseLoadDelay", Toolkit.Uses(edition, "WorldObjectsFeature", "UsesLoadDelay"));
}
