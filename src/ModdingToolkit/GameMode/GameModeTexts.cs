using System.Collections.Generic;

namespace ModdingToolkit
{
    // Every text about game modes. No game types: tests/NetLayerTests compiles this file.
    internal static class GameModeTexts
    {
        internal static string CheatsOff(string mode) => "Cheats are off while " + mode + " is running.";

        internal static string Off(string mode) => "Off while " + mode + " is running.";

        // " (Mod)", left out where the mode is named after its mod or the mod isn't known.
        private static string By(string mode, string mod) => string.IsNullOrEmpty(mod) || mod == mode ? "" : " (" + mod + ")";

        private static string Running(string mode, string mod) => mode + " is running" + By(mode, mod);

        /// <summary>The Mods menu on the host with cheats off, and after the console's line about that.</summary>
        internal static string RunningLine(string mode, string mod) => Running(mode, mod) + ".";

        // The cheats command.
        internal static string CheatsOnHost(string mode, string mod) => "Cheats are on in this world. " + Running(mode, mod) + ": players' cheats are off until it ends.";

        internal static string CheatsOnLater(string mode) => "Cheats are on in this world. Players can use them when " + mode + " is over.";

        // The Mods menu's top line.
        internal static string MenuHostCheatsOn(string mode, string mod) => Running(mode, mod) + ". Cheats are off until it ends.";

        internal static string MenuJoined(string mode) => mode + " is running. Cheats are off.";

        /// <summary>The host's feed line: what went off when the mode started.</summary>
        internal static string Started(string mode, string mod, IReadOnlyList<string> off) =>
            mode + " started" + By(mode, mod) + ". Off until it ends: " + string.Join(", ", off) + ".";

        internal static string Debug(ModGameModeInfo mode)
        {
            if (mode == null) return "game mode: none";
            var line = "game mode: " + mode.Name + " (" + mode.Pack + ":" + mode.Mode + "), " + (mode.OwnerName.Length > 0 ? mode.OwnerName : mode.Owner);
            return mode.LeaveOn.Count > 0 ? line + ", leaves on: " + string.Join(", ", mode.LeaveOn) : line;
        }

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
