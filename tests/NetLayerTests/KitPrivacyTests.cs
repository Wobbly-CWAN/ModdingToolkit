using ModdingToolkit.Testing;
using Xunit;
using static ModdingToolkit.Testing.KitPrivacy;

// One class on purpose: the remembered option is static, and xunit runs separate classes in parallel.
public class KitPrivacyTests
{
    public KitPrivacyTests() => Reset();

    [Theory]
    [InlineData("FriendsOnly", (int)Lookup.FriendsOnly)]
    [InlineData("FriendsOnly", (int)Lookup.NotFound)]
    [InlineData("FriendsOnly", (int)Lookup.NotRun)]
    [InlineData(null, (int)Lookup.NotRun)]
    public void AFriendsOnlyHostPasses(string last, int lookup) => Assert.Null(HostRefusal(true, true, last, (Lookup)lookup));

    [Fact]
    public void TheSavedOptionOffIsRefused() => Assert.Contains("saved option bOnlyFriends is False", HostRefusal(false, true, "FriendsOnly", Lookup.FriendsOnly));

    [Fact]
    public void AnUnreadableOptionIsRefused() => Assert.Contains("can't be read", HostRefusal(null, true, "FriendsOnly", Lookup.FriendsOnly));

    [Fact]
    public void TheManagerNotFriendsOnlyIsRefused()
    {
        Assert.Contains("manager", HostRefusal(true, false, "Public", Lookup.NotRun));
        Assert.Contains("can't be read", HostRefusal(true, null, "FriendsOnly", Lookup.NotRun));
    }

    [Fact]
    public void ALaterPublicLogLineIsRefused() => Assert.Contains("PublicType changed", HostRefusal(true, true, "Public", Lookup.NotRun));

    [Fact]
    public void APublicAnswerFromEosIsRefused() => Assert.Contains("EOS", HostRefusal(true, true, "FriendsOnly", Lookup.Public));

    [Fact]
    public void TheClientRefusesOnlyAReadPublicSession()
    {
        Assert.NotNull(ClientRefusal(true, true, false));
        Assert.Null(ClientRefusal(true, true, true));
        Assert.Null(ClientRefusal(false, true, false));
        Assert.Null(ClientRefusal(true, false, false));
    }

    [Fact]
    public void TheFirstValueIsPutBackOnce()
    {
        Assert.True(Remember(false));
        Assert.False(Remember(true));
        Assert.True(TakeRestore(out bool was));
        Assert.False(was);
        Assert.False(TakeRestore(out _));
    }

    [Fact]
    public void NothingRememberedPutsNothingBack() => Assert.False(TakeRestore(out _));
}
