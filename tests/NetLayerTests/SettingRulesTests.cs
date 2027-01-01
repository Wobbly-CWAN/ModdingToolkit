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
}
