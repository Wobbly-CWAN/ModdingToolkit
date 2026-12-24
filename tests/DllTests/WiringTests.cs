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
}
