using System.Linq;
using Xunit;

/// <summary>The shape of public members, settled before 0.7.0 releases them.</summary>
public class ApiTests
{
    [Theory]
    [InlineData("net472", "ModFlyOptions", "Range", "Ended")]
    [InlineData("net6.0", "ModFlyOptions", "Range", "Ended")]
    [InlineData("net472", "ModFlyOptions", "OwnInput", "PassThrough")]
    [InlineData("net6.0", "ModFlyOptions", "OwnInput", "PassThrough")]
    [InlineData("net472", "ModFlyOptions", "HoldBody", "Range")]
    [InlineData("net6.0", "ModFlyOptions", "HoldBody", "Range")]
    [InlineData("net472", "ModPlayerRespawnOffer", "Place", "Soon")]
    [InlineData("net6.0", "ModPlayerRespawnOffer", "Place", "Soon")]
    public void OptionsAreProperties(string edition, string type, string first, string second)
    {
        var t = Toolkit.Type(edition, type);
        Assert.DoesNotContain(t.Fields, f => f.IsPublic);
        foreach (var name in new[] { first, second })
            Assert.Contains(t.Properties, p => p.Name == name && p.GetMethod.IsPublic && p.SetMethod.IsPublic);
    }

    /// <summary>Public names follow Unity's spelling.</summary>
    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void NoPublicNameSaysColour(string edition)
    {
        var bad = Toolkit.Dll(edition).Types.Where(t => t.IsPublic)
            .SelectMany(t => t.Methods.Where(m => m.IsPublic).SelectMany(m => m.Parameters.Select(p => p.Name).Append(m.Name))
                .Concat(t.Properties.Select(p => p.Name)).Append(t.Name).Select(n => t.Name + ": " + n))
            .Where(n => n.IndexOf("colour", System.StringComparison.OrdinalIgnoreCase) >= 0);
        Assert.Empty(bad);
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void TheHeldTimeOfAReleaseIsNotNamedLikeAYesOrNo(string edition)
    {
        var camera = Toolkit.Type(edition, "ModFlyCamera");
        Assert.DoesNotContain(camera.Methods, m => m.IsPublic && m.Name == "Released");
        Assert.Contains(camera.Methods, m => m.IsPublic && m.Name == "ReleasedAfter" && m.ReturnType.Name == "Single");
    }

    [Theory]
    [MemberData(nameof(Toolkit.Editions), MemberType = typeof(Toolkit))]
    public void SquareAndSceneQueriesAreTheWorlds(string edition)
    {
        foreach (var name in new[] { "AreaAt", "LoadedSquares", "KeptSquares", "SceneBelow" })
        {
            Assert.Contains(Toolkit.Type(edition, "ModWorld").Methods, m => m.IsPublic && m.Name == name);
            Assert.DoesNotContain(Toolkit.Type(edition, "ModWorldObjects").Methods, m => m.IsPublic && m.Name == name);
        }
    }
}
