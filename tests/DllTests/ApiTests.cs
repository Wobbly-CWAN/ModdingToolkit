using System.Linq;
using Xunit;

/// <summary>The shape of public members, settled before 0.7.0 releases them.</summary>
public class ApiTests
{
    [Theory]
    [InlineData("net472", "ModFlyOptions", "Range", "Ended")]
    [InlineData("net6.0", "ModFlyOptions", "Range", "Ended")]
    [InlineData("net472", "ModPlayerRespawnOffer", "Place", "Soon")]
    [InlineData("net6.0", "ModPlayerRespawnOffer", "Place", "Soon")]
    public void OptionsAreProperties(string edition, string type, string first, string second)
    {
        var t = Toolkit.Type(edition, type);
        Assert.DoesNotContain(t.Fields, f => f.IsPublic);
        foreach (var name in new[] { first, second })
            Assert.Contains(t.Properties, p => p.Name == name && p.GetMethod.IsPublic && p.SetMethod.IsPublic);
    }
}
