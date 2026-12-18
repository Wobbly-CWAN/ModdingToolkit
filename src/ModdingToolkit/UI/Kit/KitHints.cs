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
        private const string PadText = "<action=UISubmit> Select   <action=UICancel> Back   <action=SandboxMenu> Close";
        private const string PadPlain = "A Select   B Back   R3 Close";

        internal static string Line(PlayerController pc, bool pad, bool arrows, out TMP_SpriteAsset asset)
        {
            asset = null;
            if (!pad)
                return (arrows ? "\u2039 \u203a Change   " : "") + "Enter Select   Esc Back   " + MenuCanvases.CloseKeyName() + " Close";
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
