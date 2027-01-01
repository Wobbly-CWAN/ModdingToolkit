using System;
using System.Collections.Generic;
using System.Text;

namespace ModdingToolkit
{
    /// <summary>
    /// Cuts a banner's text so that colour and other text tags don't count as characters, and closes what a cut leaves
    /// open. No Unity types: the offline tests compile it.
    /// </summary>
    internal static class BannerText
    {
        internal const int Chars = 200, Bytes = 1000;
        private const int LongestTag = 128;

        /// <summary>The text cut to <paramref name="visible"/> characters and <paramref name="bytes"/> bytes of UTF-8; "" when
        /// only tags would be left of a cut text. A text within both limits comes back unchanged.</summary>
        internal static string Fit(string text, int visible = Chars, int bytes = Bytes)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            if (Encoding.UTF8.GetByteCount(text) <= bytes && Visible(text) <= visible) return text;
            var open = new List<string>();
            int shown = 0, size = 0, at = 0;
            while (at < text.Length)
            {
                Next(text, at, open, out int length, out int counts, out string opens, out string closes);
                int closing = 0;
                foreach (var name in open) closing += name.Length + 3;
                if (opens != null) closing += opens.Length + 3;
                if (closes != null && open.Contains(closes)) closing -= closes.Length + 3;
                int more = Encoding.UTF8.GetByteCount(text.Substring(at, length));
                if (shown + counts > visible || size + more + closing > bytes) break;
                shown += counts;
                size += more;
                Apply(open, opens, closes);
                at += length;
            }
            if (shown == 0) return "";
            var cut = new StringBuilder(text, 0, at, at + 64);
            for (int i = open.Count - 1; i >= 0; i--) cut.Append("</").Append(open[i]).Append('>');
            return cut.ToString();
        }

        /// <summary>How many characters of the text show: tags don't, except a line break and a sprite.</summary>
        internal static int Visible(string text)
        {
            var open = new List<string>();
            int shown = 0;
            for (int at = 0; text != null && at < text.Length;)
            {
                Next(text, at, open, out int length, out int counts, out string opens, out string closes);
                shown += counts;
                Apply(open, opens, closes);
                at += length;
            }
            return shown;
        }

        private static void Apply(List<string> open, string opens, string closes)
        {
            if (opens != null) open.Add(opens);
            if (closes == null) return;
            int i = open.LastIndexOf(closes);
            if (i >= 0) open.RemoveAt(i);
        }

        // The tag or character (a surrogate pair is one) at a place: its length, what it shows, and the tag it opens or closes.
        private static void Next(string text, int at, List<string> open, out int length, out int counts, out string opens, out string closes)
        {
            opens = closes = null;
            if (Tag(text, at, out length, out string name, out bool closing)
                && (!open.Contains("noparse") || closing && name == "noparse"))
            {
                counts = !closing && (name == "br" || name == "sprite") ? 1 : 0;
                if (closing) closes = name;
                else if (name != "br" && name != "sprite" && name != "space" && name != "pos" && name != "page") opens = name;
                return;
            }
            length = char.IsHighSurrogate(text[at]) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]) ? 2 : 1;
            counts = 1;
        }

        private static bool Tag(string text, int at, out int length, out string name, out bool closing)
        {
            length = 0;
            name = null;
            closing = false;
            if (text[at] != '<') return false;
            int i = at + 1;
            if (i < text.Length && text[i] == '/') { closing = true; i++; }
            if (i >= text.Length || !(char.IsLetter(text[i]) || text[i] == '#')) return false;
            int end = i;
            while (end < text.Length && text[end] != '>')
            {
                if (text[end] == '<' || text[end] == '\n' || text[end] == '\r' || end - at >= LongestTag - 1) return false;
                end++;
            }
            if (end >= text.Length) return false;
            int stop = i;
            while (stop < end && text[stop] != '=' && text[stop] != ' ' && text[stop] != '/') stop++;
            name = text[i] == '#' ? "color" : text.Substring(i, stop - i).ToLowerInvariant();
            length = end - at + 1;
            return true;
        }
    }
}
