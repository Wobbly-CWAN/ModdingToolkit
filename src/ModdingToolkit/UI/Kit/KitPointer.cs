namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    /// <summary>
    /// Whether the thing under the mouse is what a host shows (name line, help, focus drawing), or the cursor's: the last
    /// input wins. The pointer counts from the tick it moves until the cursor moves without it. One per host.
    /// </summary>
    internal sealed class KitPointer
    {
        private bool seen;
        private float x, y;
        private int cursor;
        private string key;

        internal bool Counts { get; private set; }

        /// <summary>A window or page opened: the pointer has to move again.</summary>
        internal void Reset()
        {
            seen = Counts = false;
        }

        /// <summary>
        /// Once a tick. <paramref name="mouse"/>: this host's player has the mouse, at <paramref name="atX"/>,
        /// <paramref name="atY"/>. <paramref name="selected"/> and <paramref name="selectedKey"/> say which item the cursor
        /// is on (the object's number and the row's key: a list draws other items on the same object).
        /// </summary>
        internal void Tick(bool mouse, float atX, float atY, int selected, string selectedKey)
        {
            if (!mouse) { Reset(); return; }
            if (seen)
            {
                if (atX != x || atY != y) Counts = true;   // also when the cursor moved in the same tick
                else if (selected != cursor || selectedKey != key) Counts = false;
            }
            seen = true;
            x = atX; y = atY;
            cursor = selected;
            key = selectedKey;
        }
    }
}
