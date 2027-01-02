using System;
using TMPro;

namespace ModdingToolkit
{
    /// <summary>
    /// The hints line at the bottom of the Tab menu: the player's pad glyphs through the game's InputGlyphs (they exist for
    /// pads only), or key names for the keyboard. The toolkit's own words are English (D85 rule 6).
    /// </summary>
    internal static class KitHints
    {
        // One gap between groups, pad and keyboard alike; a key name sits on a small faint cap in the page's ink, its action plain after it.
        private const string Gap = "\u00A0\u00A0";
        private const string PadText = "<action=UISubmit> Select" + Gap + "<action=UICancel> Back" + Gap + "<action=SandboxMenu> Close";

        private static string Key(string name) => "<mark=" + KitLayout.KeyCapFill + "><b><color=" + KitLayout.KeyCapInk + ">\u00A0" + name + "\u00A0</color></b></mark>";
        private static string PadPlain => Key("A") + " Select" + Gap + Key("B") + " Back" + Gap + Key("R3") + " Close";

        /// <summary>A window's line: Back or Close for B, and the tab keys when it has tabs.</summary>
        internal static string WindowLine(PlayerController pc, bool pad, bool arrows, bool tabs, bool deeper, out TMP_SpriteAsset asset)
        {
            asset = null;
            string back = deeper ? " Back" : " Close";
            if (!pad)
                return (arrows ? Key("\u2039\u203a") + " Change" + Gap : "") + Key("Enter") + " Select" + Gap + Key("Esc") + back
                    + (tabs ? Gap + Key("Q") + Key("E") + " Tabs" : "");
            string padText = "<action=UISubmit> Select" + Gap + "<action=UICancel>" + back;
            string plain = Key("A") + " Select" + Gap + Key("B") + back + (tabs ? Gap + Key("LB") + Key("RB") + " Tabs" : "");
            try
            {
                var rp = pc ? pc.GetPlayerControllerInputManager()?.GetRewiredPlayer() : null;
                if (rp == null && Rewired.ReInput.isReady)
                    foreach (var p in GameList.Items(Rewired.ReInput.players.Players))
                    {
                        var c = GameInput.LastActive(p);
                        if (c != null && c.type == Rewired.ControllerType.Joystick) { rp = p; break; }
                    }
                if (rp == null) return plain;
                string s = InputGlyphs.ReplaceActionTextWithGlypths(padText, rp, out asset);
                if (string.IsNullOrEmpty(s) || !asset || s.Contains("<sprite=-1>") || s.Contains("<action=")) { asset = null; return plain; }
                return s + (tabs ? Gap + Key("LB") + Key("RB") + " Tabs" : "");
            }
            catch (Exception) { asset = null; return plain; }
        }

        /// <summary>The line while the colour wheel holds the input.</summary>
        internal static string WheelLine(bool pad, bool lastColours = false) => pad
            ? Key("Stick") + " Colour" + Gap + Key("LT") + Key("RT") + " Light" + (lastColours ? Gap + Key("Y") + " Last colours" : "") + Gap + Key("A") + " Use" + Gap + Key("B") + " Back"
            : Key("Arrows") + " Colour" + Gap + Key("Q") + Key("E") + " Light" + (lastColours ? Gap + Key("Tab") + " Last colours" : "") + Gap + Key("Enter") + " Use" + Gap + Key("Esc") + " Back";

        /// <summary>One more group for the end of a line: a key cap and what it does (a list's search: "Y Search").</summary>
        internal static string More(string key, string what) => Gap + Key(key) + " " + what;

        /// <summary>
        /// A window's tab key beside the strip (<paramref name="dir"/> &lt; 0: the left one): the pad's LB/RB glyph, or an
        /// "LB"/"RB" cap when the pad has no glyph; Q/E caps on the keyboard.
        /// </summary>
        internal static string TabKey(PlayerController pc, bool pad, int dir, out TMP_SpriteAsset asset)
        {
            asset = null;
            if (!pad) return Key(dir < 0 ? "Q" : "E");
            string plain = Key(dir < 0 ? "LB" : "RB");
            try
            {
                var rp = pc ? pc.GetPlayerControllerInputManager()?.GetRewiredPlayer() : null;
                if (rp == null && Rewired.ReInput.isReady)
                    foreach (var p in GameList.Items(Rewired.ReInput.players.Players))
                    {
                        var c = GameInput.LastActive(p);
                        if (c != null && c.type == Rewired.ControllerType.Joystick) { rp = p; break; }
                    }
                if (rp == null) return plain;
                string s = InputGlyphs.ReplaceActionTextWithGlypths(dir < 0 ? "<action=UILB>" : "<action=UIRB>", rp, out asset);
                if (string.IsNullOrEmpty(s) || !asset || s.Contains("<sprite=-1>") || s.Contains("<action=")) { asset = null; return plain; }
                return s;
            }
            catch (Exception) { asset = null; return plain; }
        }

        internal static string Line(PlayerController pc, bool pad, bool arrows, out TMP_SpriteAsset asset)
        {
            asset = null;
            if (!pad)
                return (arrows ? Key("\u2039\u203a") + " Change" + Gap : "") + Key("Enter") + " Select" + Gap + Key("Esc") + " Back" + Gap
                    + Key(MenuCanvases.CloseKeyName()) + " Close";
            try
            {
                var rp = pc ? pc.GetPlayerControllerInputManager()?.GetRewiredPlayer() : null;
                if (rp == null) return PadPlain;
                string s = InputGlyphs.ReplaceActionTextWithGlypths(PadText, rp, out asset);
                if (string.IsNullOrEmpty(s) || !asset || s.Contains("<sprite=-1>") || s.Contains("<action=")) { asset = null; return PadPlain; }
                return s;
            }
            catch (Exception) { asset = null; return PadPlain; }
        }
    }
}
