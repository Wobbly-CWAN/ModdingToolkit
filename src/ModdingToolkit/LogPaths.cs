// What a log line may say about a save path: players post their logs, and a save path holds the account's folder (on Steam the Steam ID)
// and, on Windows, the user's name. No Unity or game types: the offline tests compile this file.
using System.Text.RegularExpressions;

namespace ModdingToolkit
{
    internal static class LogPaths
    {
        // Anywhere in the text, so also in an exception's message: the name of the user's own folder.
        private static readonly Regex User = new Regex(@"(?<=[\\/](?:Users|home)[\\/])[^\\/\r\n""]+?(?=[\\/]|""|'(?![A-Za-z])|$)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);

        // An absolute path (drive, share or /) up to its "Save" folder, then the account folder under it. Beside the accounts the
        // toolkit keeps its backups (CWAN-backups) and temp files (.cwan-...), which stay. A game's own account folder for backups
        // ends in _Backups, which stays as "Backups".
        private static readonly Regex SavePath = new Regex(
            @"(?:(?<![A-Za-z])[A-Za-z]:[\\/]|\\\\|(?<![^\s""'(=\[])/)[^\r\n"":*?<>|]*?(?<=[\\/])Save(?![\w.-])"
            + @"(?:[\\/]+(?:(?!CWAN-)[A-Za-z0-9-]+?(?<backups>_Backups)?(?![\w.-]))?)?"
            + @"(?<more>[\\/]+(?=[\w.]))?(?<beside>(?=CWAN-|\.cwan-))?");

        // A Steam ID as the account folder.
        private static readonly Regex Account = new Regex(@"(?<=[\\/]Save[\\/]{1,4})[0-9]{17}(?!\w)", RegexOptions.IgnoreCase);

        /// <summary>
        /// The text with the user name and a Steam ID's folder replaced, the rest of every path kept: for the "saves go to" line,
        /// which other tools and people read to see where the saves are. Never throws.
        /// </summary>
        internal static string NoUser(string text) =>
            string.IsNullOrEmpty(text) ? text : Account.Replace(User.Replace(text, "..."), "...");

        /// <summary>
        /// The text with every save path in it cut to the part after the account folder ("GameSaves/SaveSlot_1/..."), and any other
        /// path's user name left out. Takes a whole log line or exception text. Never throws.
        /// </summary>
        internal static string Short(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return SavePath.Replace(User.Replace(text, "..."), m =>
            {
                if (m.Groups["backups"].Success) return "Backups" + (m.Groups["more"].Success ? "/" : "");
                // Something of it follows: the match ends before that. Nothing does: say what the path was.
                if (m.Groups["more"].Success || m.Groups["beside"].Success) return "";
                return "(save folder)";
            });
        }
    }
}
