using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit.Testing
{
    /// <summary>
    /// Reads and drives a local player's open Tab menu (the mods menu) the way a player would: the rows as drawn, and
    /// presses, left/right and Back through the same objects the pad, the keys and the mouse reach. Tests use it instead
    /// of reading the game's menu buttons, which kit pages don't make. Every call is for an open menu: open it with
    /// ModMenu.Open and wait for the open animation (about 0.3 s) first. Main thread.
    /// </summary>
    public static class KitProbe
    {
        /// <summary>
        /// The page on screen, top to bottom: one "info" entry per text-area line (Info, and Text lines before the first row),
        /// then the rows (kinds: header, note, separator, textview, button, submenu, gamepage, toggle, choice, stepper, root),
        /// then "back". Empty while the menu is closed or shows one of the game's own menus.
        /// </summary>
        public static IReadOnlyList<KitProbeRow> Rows(ModPlayer player)
        {
            var list = new List<KitProbeRow>();
            foreach (var r in MenuFeature.ProbeRows(player))
                list.Add(new KitProbeRow
                {
                    Index = r.Index, Kind = r.Kind, Label = r.Label ?? "", Value = r.Value ?? "", Help = r.Help, Badge = r.Badge,
                    Enabled = r.Enabled, Focused = r.Focused, Checked = r.Checked, Greyed = r.Greyed, HasIcon = r.HasIcon,
                    LabelLeft = r.LabelLeft, IconLeft = r.IconLeft, LabelFits = r.LabelFits, LabelWidth = r.LabelWidth, LabelRoom = r.LabelRoom, BadgeColor = r.BadgeColor, Object = r.Object as GameObject,
                });
            return list;
        }

        /// <summary>The labels of <see cref="Rows"/>, for checks that only read text.</summary>
        public static List<string> Labels(ModPlayer player)
        {
            var list = new List<string>();
            foreach (var r in Rows(player)) list.Add(r.Label);
            return list;
        }

        /// <summary>Goes to the root list and presses the entry titled <paramref name="title"/>. False when the menu isn't open or has no such entry.</summary>
        public static bool OpenEntry(ModPlayer player, string title) => MenuFeature.Probe(player, "open", title, 0);

        /// <summary>Presses the first row labelled <paramref name="label"/> (pad A, Enter or a click: the same path). False when there's none.</summary>
        public static bool Press(ModPlayer player, string label) => MenuFeature.Probe(player, "press", label, 0);

        /// <summary>Left (<paramref name="dir"/> &lt; 0) or right on the first row labelled <paramref name="label"/>, as the pad's stick sends it.</summary>
        public static bool Move(ModPlayer player, string label, int dir) => MenuFeature.Probe(player, "move", label, dir);

        /// <summary>The Back button: up a page, or closes the menu at the root.</summary>
        public static bool Back(ModPlayer player) => MenuFeature.Probe(player, "back", null, 0);

        /// <summary>Puts the cursor on the first row labelled <paramref name="label"/>. False when there's none or it can't take the cursor.</summary>
        public static bool Focus(ModPlayer player, string label) => MenuFeature.Probe(player, "focus", label, 0);

        /// <summary>Tabs come with windows (0.4.7); the Tab menu has none, so this is always false.</summary>
        public static bool SwitchTab(ModPlayer player, int dir) => false;

        /// <summary>The page's title as shown, or null when the menu isn't showing a kit page.</summary>
        public static string Title(ModPlayer player) => MenuFeature.ProbeText(player, "title");

        /// <summary>The help line under the rows (the hovered or selected row's help), or null.</summary>
        public static string Help(ModPlayer player) => MenuFeature.ProbeText(player, "help");

        /// <summary>The hints line at the bottom, or null.</summary>
        public static string Hints(ModPlayer player) => MenuFeature.ProbeText(player, "hints");

        /// <summary>True when the hints line shows whole in its band (no ellipsis).</summary>
        public static bool HintsFit(ModPlayer player) => MenuFeature.ProbeText(player, "hintsfit") == "true";

        /// <summary>
        /// The gap between the text area and the first row as drawn, in the menu's units, and that row's kind ("header" measures
        /// to its letters' top): e.g. "33 button". "-1" when the page has no text area.
        /// </summary>
        public static string InfoGap(ModPlayer player) => MenuFeature.ProbeText(player, "infogap");

        /// <summary>True when nothing (a prompt, the pause menu, the Mods window, typing) is over the player's open menu.</summary>
        public static bool OnTop(ModPlayer player) => MenuFeature.ProbeText(player, "ontop") == "true";

        /// <summary>The toggle value strings the menu shows: On (the game's localized "On") and Off.</summary>
        public static string On => MenuFeature.ProbeText(null, "on");
        public static string Off => MenuFeature.ProbeText(null, "off");

        /// <summary>The title of the page showing, a kit page or one of the game's own (null when the menu is shut).</summary>
        public static string Page(ModPlayer player) => MenuFeature.ProbeText(player, "page");

        /// <summary>
        /// Esc as the menu reads it while it holds the keyboard: Back, on kit pages and the game's own pages. False when the
        /// menu isn't holding the keyboard (a real Esc would then reach the game).
        /// </summary>
        public static bool KeyEscape(ModPlayer player) => MenuFeature.Probe(player, "key", "escape", 0);

        /// <summary>The Sandbox key (Tab) as the menu reads it while it holds the keyboard: closes the menu.</summary>
        public static bool KeyClose(ModPlayer player) => MenuFeature.Probe(player, "key", "close", 0);

        /// <summary>True while the menu holds Rewired's keyboard (its keys are read by the menu, not the game).</summary>
        public static bool KeyboardHeld => MenuFeature.ProbeText(null, "held") == "true";
    }

    /// <summary>One row of <see cref="KitProbe.Rows"/>.</summary>
    public sealed class KitProbeRow
    {
        public int Index;
        /// <summary>info, header, note, separator, textview, button, submenu, gamepage, toggle, choice, stepper, root, back.</summary>
        public string Kind;
        public string Label, Value, Help, Badge;
        /// <summary>False for a read-only row (drawn greyed, still takes the cursor).</summary>
        public bool Enabled;
        public bool Focused;
        public bool Greyed;
        public bool HasIcon;
        /// <summary>False when the row's label is cut short (drawn with an ellipsis).</summary>
        public bool LabelFits;
        /// <summary>The label's text width and the room the row gives it, in the row's units (-1 when unknown).</summary>
        public float LabelWidth, LabelRoom;
        /// <summary>A toggle's state; null for other rows.</summary>
        public bool? Checked;
        /// <summary>The badge's colour as the mod set it (null for the default).</summary>
        public Color? BadgeColor;
        /// <summary>Where the label's text starts and where the icon starts, from the row's left edge (-1 when unknown or no icon).</summary>
        public float LabelLeft, IconLeft;
        /// <summary>The row's game object (for screenshots and layout checks).</summary>
        public GameObject Object;

        public override string ToString() => $"{Index} {Kind} '{Label}'" + (string.IsNullOrEmpty(Value) ? "" : $" = '{Value}'") + (Enabled ? "" : " (read-only)") + (Focused ? " *" : "");
    }
}
