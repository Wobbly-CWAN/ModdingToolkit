using System;
using System.IO;
using ModdingToolkit;
using Xunit;

public sealed class LeftoverSettingsTests : IDisposable
{
    private readonly string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "leftover-" + Guid.NewGuid().ToString("N"))).FullName;
    private string Cfg => Path.Combine(dir, "test.mod.cfg");

    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void TheFileIsRenamedAndNoEarlierCopyIsWrittenOver()
    {
        Assert.Null(LeftoverSettings.SetAside(Cfg));
        File.WriteAllText(Cfg, "first");
        var first = LeftoverSettings.SetAside(Cfg);
        File.WriteAllText(Cfg, "second");
        var second = LeftoverSettings.SetAside(Cfg);
        Assert.False(File.Exists(Cfg));
        Assert.StartsWith(Cfg + ".old-", first);
        Assert.NotEqual(first, second);
        Assert.Equal("first", File.ReadAllText(first));
        Assert.Equal("second", File.ReadAllText(second));
        Assert.False(LeftoverSettings.Waits(Cfg));
    }

    [Fact]
    public void AFailedRenameIsRememberedUntilOneWorks()
    {
        if (OperatingSystem.IsWindows()) return;
        File.WriteAllText(Cfg, "old");
        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.ThrowsAny<Exception>(() => LeftoverSettings.SetAside(Cfg));
            Assert.True(LeftoverSettings.Waits(Cfg));
            Assert.Equal("old", File.ReadAllText(Cfg));
        }
        finally { File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        var moved = LeftoverSettings.SetAside(Cfg);
        Assert.Equal("old", File.ReadAllText(moved));
        Assert.False(LeftoverSettings.Waits(Cfg));
    }
}
