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
        // One gap between groups, pad and keyboard alike; a key name sits on a small dark cap, its action plain after it.
        private const string Gap = "\u00A0\u00A0";
        private const string PadText = "<action=UISubmit> Select" + Gap + "<action=UICancel> Back" + Gap + "<action=SandboxMenu> Close";

        private static string Key(string name) => "<mark=" + KitLayout.KeyCapFill + "><b><color=#FFFFFF>\u00A0" + name + "\u00A0</color></b></mark>";
        private static string PadPlain => Key("A") + " Select" + Gap + Key("B") + " Back" + Gap + Key("R3") + " Close";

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
