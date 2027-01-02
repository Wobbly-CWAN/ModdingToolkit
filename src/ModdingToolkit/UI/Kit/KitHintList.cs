using System.Collections.Generic;

namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    /// <summary>
    /// What an ExtraWide window's hint pill says: only the keys of the device in use, per page. The pictures' names are the
    /// game's own sprites (without the set); a group without one shows the word on a key cap.
    /// </summary>
    internal static class KitHintList
    {
        internal const string Choose = "Choose", Close = "Close", Back = "Back", Search = "Search", Colour = "Colour", Light = "Light", Use = "Use", LastColours = "Last colours";

        /// <summary>One key of a group: its picture's name (null: always a cap) and the cap's word.</summary>
        internal struct Key
        {
            internal string Picture, Cap;
            internal Key(string picture, string cap) { Picture = picture; Cap = cap; }
        }

        internal sealed class Group
        {
            internal Key[] Keys;
            internal string Text;
            /// <summary>Close or Back: never left out of a pill that is too wide.</summary>
            internal bool Keep;
        }

        private static Group Of(string text, params Key[] keys) => new Group { Text = text, Keys = keys };
        private static Key Pad(string name) => new Key(name, name);

        /// <summary>
        /// The groups for a page. <paramref name="pictures"/>: it has a picture grid (else its press is just "Choose").
        /// <paramref name="options"/>: what the second button on a picture does, or null. <paramref name="tabs"/>: what
        /// Q/E and LB/RB do, or null where the page has none. <paramref name="deeper"/>: B goes back instead of closing.
        /// <paramref name="tabCloses"/>: on the keyboard, Tab closes too (not said on a deeper page, where Esc goes back).
        /// </summary>
        internal static List<Group> Page(bool pad, bool pictures, string pick, string options, string tabs, bool search, bool deeper,
            bool tabCloses = false)
        {
            var list = new List<Group>();
            string press = pictures ? pick : Choose;
            list.Add(pad ? Of(press, Pad("A")) : Of(press, new Key("Mouse_Left", "Click")));
            if (pictures && options != null) list.Add(pad ? Of(options, Pad("X")) : Of(options, new Key("Mouse_Right", "Right click")));
            if (tabs != null) list.Add(pad ? Of(tabs, Pad("LB"), Pad("RB")) : Of(tabs, new Key("Q", "Q"), new Key("E", "E")));
            if (pad && search) list.Add(Of(Search, Pad("Y")));
            var back = pad ? Of(deeper ? Back : Close, Pad("B"))
                : tabCloses && !deeper ? Of(Close, new Key("Tab", "Tab"), new Key("Esc", "Esc"))
                : Of(deeper ? Back : Close, new Key("Esc", "Esc"));
            back.Keep = true;
            list.Add(back);
            return list;
        }

        /// <summary>While the colour wheel has the input: its words, all as caps.</summary>
        internal static List<Group> Wheel(bool pad, bool lastColours = false)
        {
            Key Cap(string word) => new Key(null, word);
            var back = Of(Back, Cap(pad ? "B" : "Esc"));
            back.Keep = true;
            var groups = pad
                ? new List<Group> { Of(Colour, Cap("Stick")), Of(Light, Cap("LT"), Cap("RT")), Of(Use, Cap("A")), back }
                : new List<Group> { Of(Colour, Cap("Arrows")), Of(Light, Cap("Q"), Cap("E")), Of(Use, Cap("Enter")), back };
            if (lastColours) groups.Insert(2, Of(LastColours, Cap(pad ? "Y" : "Tab")));
            return groups;
        }

        /// <summary>
        /// Leaves groups out from the end until the rest fit <paramref name="room"/>, <paramref name="between"/> apart, but
        /// never a kept one. <paramref name="widths"/> goes with <paramref name="groups"/> and is cut alike.
        /// </summary>
        internal static void Cut(List<Group> groups, List<float> widths, float room, float between)
        {
            float total = -between;
            foreach (var w in widths) total += w + between;
            for (int i = groups.Count - 1; i >= 0 && total > room; i--)
            {
                if (groups[i].Keep) continue;
                total -= widths[i] + between;
                groups.RemoveAt(i);
                widths.RemoveAt(i);
            }
        }

        /// <summary>The pill in words ("Click Take it, Esc Close"): for the self-test, and to tell whether it changed.</summary>
        internal static string Words(IEnumerable<Group> groups)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var g in groups)
            {
                if (sb.Length > 0) sb.Append(", ");
                foreach (var k in g.Keys) sb.Append(k.Cap).Append(' ');
                sb.Append(g.Text);
            }
            return sb.ToString();
        }
    }
}
