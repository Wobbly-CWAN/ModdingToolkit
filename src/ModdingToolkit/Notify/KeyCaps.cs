using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>What a key is called on a drawn key square, and which of the game's pictures is its own. Only
    /// <see cref="KeyCode"/>: the offline tests compile it.</summary>
    internal static class KeyCaps
    {
        /// <summary>The key's name; null for the three mouse buttons, which have the game's pictures.</summary>
        internal static string Text(KeyCode k)
        {
            if (k >= KeyCode.A && k <= KeyCode.Z) return k.ToString();
            if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) return ((int)k - (int)KeyCode.Alpha0).ToString();
            if (k >= KeyCode.Keypad0 && k <= KeyCode.Keypad9) return "Num " + ((int)k - (int)KeyCode.Keypad0);
            switch (k)
            {
                case KeyCode.Return:
                case KeyCode.KeypadEnter: return "Enter";
                case KeyCode.Escape: return "Esc";
                case KeyCode.LeftControl:
                case KeyCode.RightControl: return "Ctrl";
                case KeyCode.LeftShift:
                case KeyCode.RightShift: return "Shift";
                case KeyCode.LeftAlt:
                case KeyCode.RightAlt: return "Alt";
                case KeyCode.UpArrow: return "Up";
                case KeyCode.DownArrow: return "Down";
                case KeyCode.LeftArrow: return "Left";
                case KeyCode.RightArrow: return "Right";
                case KeyCode.PageUp: return "PgUp";
                case KeyCode.PageDown: return "PgDn";
                case KeyCode.Delete: return "Del";
                case KeyCode.Insert: return "Ins";
                case KeyCode.BackQuote: return "`";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
                case KeyCode.Backslash: return "\\";
                case KeyCode.Semicolon: return ";";
                case KeyCode.Quote: return "'";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.Mouse0:
                case KeyCode.Mouse1:
                case KeyCode.Mouse2: return null;
                default: return k.ToString();   // Backspace, Space and Tab read as they are
            }
        }

        /// <summary>The name of the game's picture of the key, or null. The game may still have none by that name.</summary>
        internal static string Picture(KeyCode k)
        {
            if (k >= KeyCode.A && k <= KeyCode.Z || k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) return Text(k);
            switch (k)
            {
                case KeyCode.Mouse0: return "Mouse_Left";
                case KeyCode.Mouse1: return "Mouse_Right";
                case KeyCode.Mouse2: return "Mouse_Middle";
                case KeyCode.UpArrow:
                case KeyCode.DownArrow:
                case KeyCode.LeftArrow:
                case KeyCode.RightArrow: return "Arrow_" + Text(k);
                case KeyCode.Return:
                case KeyCode.Escape:
                case KeyCode.LeftControl:
                case KeyCode.RightControl:
                case KeyCode.LeftShift:
                case KeyCode.RightShift:
                case KeyCode.LeftAlt:
                case KeyCode.RightAlt:
                case KeyCode.Tab:
                case KeyCode.Space: return Text(k);
                default: return null;
            }
        }
    }
}
