using ModdingToolkit;
using Xunit;

public class LogPathsTests
{
    // Every name, ID and folder here is made up.
    private const string Win = @"C:\Users\Jane Q. Doe\AppData\LocalLow\RubberBandGames\Wobbly Life";
    private const string Copy = "C:/Users/Jane Q. Doe/AppData/LocalLow/RubberBandGames/Wobbly Life/CWAN/00000000-1111-2222-3333-444444444444/Save/";

    [Theory]
    // Steam: the account folder is the Steam ID.
    [InlineData(Copy + "00000000000000001/GameSaves/SaveSlot_2/Mods/a.mod.cfg", "GameSaves/SaveSlot_2/Mods/a.mod.cfg")]
    // Without CWAN, with the game's own backslashes.
    [InlineData(Win + @"\Save\00000000000000001\GameSaves\SaveSlot_1\SlotInfo.sav", @"GameSaves\SaveSlot_1\SlotInfo.sav")]
    // Proton, and a Linux path.
    [InlineData("C:/users/steamuser/AppData/LocalLow/RubberBandGames/Wobbly Life/Save/00000000000000001/Settings/Graphics.sav", "Settings/Graphics.sav")]
    [InlineData("/home/janedoe/.config/unity3d/RubberBandGames/Wobbly Life/Save/abcdef0123456789/GameSaves/SaveSlot_3", "GameSaves/SaveSlot_3")]
    // Game Pass, its own copy of the saves and the backups of them.
    [InlineData("C:/Users/Jane Q. Doe/AppData/LocalLow/RubberBandGames/Wobbly Life/CWAN/GamePass/Save/DEVELOPER/GameSaves/SaveSlot_1", "GameSaves/SaveSlot_1")]
    [InlineData(Copy + "DEVELOPER_Backups/20270101-000000", "Backups/20270101-000000")]
    // Beside the account folders: slot backups and temp files.
    [InlineData(Copy + "CWAN-backups/SaveSlot_1-20270101-000000", "CWAN-backups/SaveSlot_1-20270101-000000")]
    [InlineData(Copy + ".cwan-toolkit-store-a.txt-slot1.tmp", ".cwan-toolkit-store-a.txt-slot1.tmp")]
    // The save folder itself.
    [InlineData(Copy + "00000000000000001", "(save folder)")]
    [InlineData(Copy, "(save folder)")]
    // The game's user path starts with a slash of its own, so the real paths have two.
    [InlineData(Copy + "/00000000000000001/GameSaves/SaveSlot_1/x", "GameSaves/SaveSlot_1/x")]
    [InlineData(Copy + "/00000000000000001/", "(save folder)/")]
    [InlineData(Copy + "/00000000000000001_Backups/x", "Backups/x")]
    [InlineData("Access to the path '" + Copy + "/00000000000000001/GameSaves/SaveSlot_1/x' is denied.", "Access to the path 'GameSaves/SaveSlot_1/x' is denied.")]
    public void A_save_path_is_cut_to_what_follows_the_account_folder(string path, string want) => Assert.Equal(want, LogPaths.Short(path));

    [Fact]
    public void Paths_inside_a_line_and_in_an_exception_are_cut_too()
    {
        var line = "[world store] " + Copy + "00000000000000001/GameSaves/SaveSlot_1/Mods/a.txt is damaged and can't be moved aside: "
            + "Could not find a part of the path \"" + Win + @"\Save\00000000000000001\GameSaves\SaveSlot_1\Mods\a.txt""."
            + "\nAccess to the path '" + Copy + "00000000000000001/GameSaves/SaveSlot_1/x' is denied.";
        Assert.Equal("[world store] GameSaves/SaveSlot_1/Mods/a.txt is damaged and can't be moved aside: "
            + "Could not find a part of the path \"" + @"GameSaves\SaveSlot_1\Mods\a.txt""."
            + "\nAccess to the path 'GameSaves/SaveSlot_1/x' is denied.", LogPaths.Short(line));
    }

    [Fact]
    public void Two_paths_in_one_line()
    {
        Assert.Equal("copied GameSaves/SaveSlot_1 to CWAN-backups/SaveSlot_1-x",
            LogPaths.Short("copied " + Copy + "00000000000000001/GameSaves/SaveSlot_1 to " + Copy + "CWAN-backups/SaveSlot_1-x"));
    }

    [Fact]
    public void A_user_name_goes_from_any_other_path()
    {
        Assert.Equal(@"Could not read C:\Users\...\Games\CWAN\instance.json", LogPaths.Short(@"Could not read C:\Users\Jane Q. Doe\Games\CWAN\instance.json"));
        Assert.Equal("/home/.../Games/x", LogPaths.Short("/home/janedoe/Games/x"));
        Assert.Equal(@"C:\Users\...", LogPaths.Short(@"C:\Users\Jane Q. Doe"));
    }

    [Fact]
    public void The_saves_line_keeps_the_instance_id_and_the_path_without_the_user_name()
    {
        const string want = "CWAN copy 00000000-1111-2222-3333-444444444444: saves go to C:/Users/.../AppData/LocalLow/RubberBandGames/"
            + "Wobbly Life/CWAN/00000000-1111-2222-3333-444444444444/Save/";
        Assert.Equal(want, LogPaths.NoUser("CWAN copy 00000000-1111-2222-3333-444444444444: saves go to " + Copy));
        Assert.Equal(want + "/.../GameSaves", LogPaths.NoUser("CWAN copy 00000000-1111-2222-3333-444444444444: saves go to " + Copy + "/00000000000000001/GameSaves"));
    }

    [Fact]
    public void A_user_name_with_an_apostrophe_goes_whole() =>
        Assert.Equal(@"'C:\Users\...\Games\x' and 'C:\Users\...'", LogPaths.Short(@"'C:\Users\O'Brien\Games\x' and 'C:\Users\Jane'"));

    [Theory]
    [InlineData("GameSaves/SaveSlot_1/SlotInfo.sav")]
    [InlineData("slot 1 has no SlotInfo.sav, so Save/Load stays off")]
    [InlineData("D:/games/SaveSlot_1/x")]
    [InlineData("")]
    public void Other_text_stays(string text) => Assert.Equal(text, LogPaths.Short(text));
}
