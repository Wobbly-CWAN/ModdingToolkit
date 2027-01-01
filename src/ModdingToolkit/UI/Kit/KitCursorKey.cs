namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    /// <summary>
    /// The key the cursor is kept by: the row's drawer, a line break and its label or marked key; for a control inside a block
    /// of the kit's own, its number after that.
    /// </summary>
    internal static class KitCursorKey
    {
        /// <summary>Before a list item's or cell's key, before a custom block's key, before a control's number. Never the same one.</summary>
        internal const char Item = '\u0001', Custom = '\u0002', Control = '\u0003';
        /// <summary>Before the whole key of a side panel's row: it may have the label of a row beside it.</summary>
        internal const char Side = '\u0004';

        internal static string With(string row, int control) => control < 0 ? row : row + Control + control;

        /// <summary>The row's own key and the control's number, or -1. Without a number after the mark it's all the row's.</summary>
        internal static string Split(string key, out int control)
        {
            control = -1;
            int mark = key == null ? -1 : key.LastIndexOf(Control);
            if (mark < 0) return key;
            if (!int.TryParse(key.Substring(mark + 1), out int number) || number < 0) return key;
            control = number;
            return key.Substring(0, mark);
        }
    }
}
