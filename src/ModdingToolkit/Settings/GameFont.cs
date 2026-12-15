using System.Collections.Generic;
using System.Text;

namespace ModdingToolkit
{
    /// <summary>
    /// The game's UI font (TMP "Lavi SDF") has 208 glyphs and no fallback: ASCII, Latin-1 and a few typographic marks.
    /// Any other character would render blank, so mod text shown in the game's UI goes through <see cref="Clean"/> first.
    /// No game types in here.
    /// </summary>
    internal static class GameFont
    {
        private static readonly HashSet<string> logged = new HashSet<string>();

        internal static bool Has(char c)
        {
            if (c == '\n') return true;
            if (c >= 0x20 && c <= 0x7E) return true;
            if (c >= 0xA0 && c <= 0xFF) return true;
            switch (c)
            {
                case '–': case '—':                     // en and em dash
                case '‘': case '’': case '‚':      // single quotes
                case '“': case '”': case '„':      // double quotes
                case '†': case '‡': case '•':      // dagger, double dagger, bullet
                case '…': case '‰':                     // ellipsis, per mille
                case '‹': case '›':                     // single angle quotes
                case '€': case '™':                     // euro, trade mark
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The text with every character the game's font lacks replaced by '?' (a surrogate pair counts as one). Logged once per text.</summary>
        internal static string Clean(string s, bool log = true)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            int i = 0;
            while (i < s.Length && Has(s[i])) i++;
            if (i == s.Length) return s;
            var sb = new StringBuilder(s.Length);
            sb.Append(s, 0, i);
            for (; i < s.Length; i++)
            {
                char c = s[i];
                if (Has(c)) { sb.Append(c); continue; }
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
                sb.Append('?');
            }
            var cleaned = sb.ToString();
            if (log && logged.Count < 1000 && logged.Add(s))
                ModdingToolkitPlugin.LogSource?.LogWarning($"The text \"{s}\" has characters the game's font can't draw (it has ASCII and Latin-1 only); shown as \"{cleaned}\"");
            return cleaned;
        }
    }
}
