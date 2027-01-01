using ModdingToolkit;
using Xunit;

public class SettingRulesTests
{
    [Fact]
    public void AllSixteenInputs()
    {
        for (int i = 0; i < 16; i++)
        {
            bool guarded = (i & 1) != 0, closed = (i & 2) != 0, events = (i & 4) != 0, allowed = (i & 8) != 0;
            var got = SettingRules.Target(guarded, closed, events, allowed);
            var want = closed ? SettingTarget.Refused
                : !guarded ? SettingTarget.File
                : events && allowed ? SettingTarget.Memory : SettingTarget.Refused;
            Assert.True(want == got, $"guarded {guarded}, closed {closed}, events {events}, allowed {allowed}: {got}");
            if (closed) Assert.Equal(SettingTarget.Refused, got);
            if (guarded) Assert.NotEqual(SettingTarget.File, got);
        }
    }

    [Fact]
    public void PutBack_puts_the_value_back_and_tells_only_of_a_change()
    {
        int current = 5;
        Assert.True(SettingRules.PutBack(ref current, 1));
        Assert.Equal(1, current);
        Assert.False(SettingRules.PutBack(ref current, 1));
    }

    private sealed class Throws
    {
        public override bool Equals(object obj) => throw new System.InvalidOperationException();
        public override int GetHashCode() => 0;
    }

    [Fact]
    public void PutBack_puts_the_value_back_when_Equals_throws()
    {
        var island = new Throws();
        var current = new Throws();
        Assert.True(SettingRules.PutBack(ref current, island));
        Assert.Same(island, current);
    }

    [Theory]
    [InlineData(false, true, false, "[this world]")]
    [InlineData(false, false, false, "[this world, no world loaded]")]
    [InlineData(false, true, true, "[this world, read-only]")]
    [InlineData(true, true, false, "[until you leave the empty world]")]
    public void Tag_says_how_long_a_value_lasts(bool inMemory, bool loaded, bool readOnly, string expected) =>
        Assert.Equal(expected, SettingRules.Tag(inMemory, loaded, readOnly));
}
