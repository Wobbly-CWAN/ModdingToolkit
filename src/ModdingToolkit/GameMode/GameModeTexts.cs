namespace ModdingToolkit
{
    // Every text about game modes. No game types: tests/NetLayerTests compiles this file.
    internal static class GameModeTexts
    {
        internal static string CheatsOff(string mode) => "Cheats are off while " + mode + " is running.";

        internal static string Off(string mode) => "Off while " + mode + " is running.";

        // Why Begin refused, for the mod that asked.
        internal static string HasControl(string mod, string mode) => mod + " already has control (" + mode + ").";
        internal const string OnlyHost = "Only the host can start a game mode.";
        internal const string NoWorld = "No world is loaded.";
        internal const string InChanged = "Not from inside a Changed handler: try again in the next update.";
        internal const string InLoaded = "Not from inside a Loaded handler: try again in the next update.";
        internal const string NotMain = "Only on the main thread.";
        internal const string Unavailable = "Game modes can't take control on this game version (see the log).";
    }
}
