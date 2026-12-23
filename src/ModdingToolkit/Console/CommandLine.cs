using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ModdingToolkit
{
    /// <summary>One word of a command line: its text without quotes, and whether any of it was quoted.</summary>
    internal struct Word
    {
        internal string Text;
        internal bool Quoted;
        internal Word(string text, bool quoted = false) { Text = text; Quoted = quoted; }
    }

    /// <summary>The toolkit's own command line parser. No game or Unity types, so the offline tests compile it.</summary>
    internal static class CommandLine
    {
        internal const string UnclosedQuote = "A quote isn't closed.";
        private static readonly Regex PlayerOption = new Regex("^[pP][1-4]$", RegexOptions.Compiled);

        /// <summary>
        /// Outside quotes, space and tab end a word; a quote toggles quoted mode anywhere. Inside quotes \" and \\ are a quote
        /// and a backslash. Commas and parentheses are kept. Clears <paramref name="into"/> first.
        /// </summary>
        internal static bool Split(string line, List<Word> into, out string error)
        {
            into.Clear();
            error = null;
            var text = new StringBuilder();
            bool inWord = false, quoted = false, inQuotes = false;
            for (int i = 0; i < (line?.Length ?? 0); i++)
            {
                char c = line[i];
                if (c == '"') { inQuotes = !inQuotes; inWord = quoted = true; continue; }
                if (inQuotes)
                {
                    if (c == '\\' && i + 1 < line.Length && (line[i + 1] == '"' || line[i + 1] == '\\')) c = line[++i];
                    text.Append(c);
                    continue;
                }
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                {
                    if (inWord) into.Add(new Word(text.ToString(), quoted));
                    text.Length = 0;
                    inWord = quoted = false;
                    continue;
                }
                text.Append(c);
                inWord = true;
            }
            if (inQuotes) { into.Clear(); error = UnclosedQuote; return false; }
            if (inWord) into.Add(new Word(text.ToString(), quoted));
            return true;
        }

        /// <summary>True for a trailing word that picks a player or confirms, when it isn't quoted.</summary>
        internal static bool IsPlayerOption(string s) => PlayerOption.IsMatch(s);
        internal static bool IsConfirm(string s) => string.Equals(s, "confirm", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>A line that splits back into these words.</summary>
        internal static string Join(IEnumerable<Word> words)
        {
            var line = new StringBuilder();
            bool first = true;
            foreach (var w in words)
            {
                if (!first) line.Append(' ');
                first = false;
                Append(line, w);
            }
            return line.ToString();
        }

        private static void Append(StringBuilder line, Word w)
        {
            var s = w.Text ?? "";
            bool quote = s.Length == 0 || s.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '"' }) >= 0 || (w.Quoted && (IsPlayerOption(s) || IsConfirm(s)));
            if (!quote) { line.Append(s); return; }
            line.Append('"');
            foreach (var c in s)
            {
                if (c == '"' || c == '\\') line.Append('\\');
                line.Append(c);
            }
            line.Append('"');
        }
    }
}
