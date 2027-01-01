using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>Which scenes the game has queued to remove, by scene handle. No Unity types: tested offline.</summary>
    internal sealed class SquareRules
    {
        private readonly Dictionary<int, int> going = new Dictionary<int, int>();   // scene handle -> frame of the last look (-1: none)

        internal int Count => going.Count;
        internal void Note(int handle) => going[handle] = -1;
        internal void Clear() => going.Clear();

        // stillGoing is asked once per frame and handle at most. False: the removal never came (it failed), the scene is good again.
        internal bool Leaving(int handle, int frame, Func<bool> stillGoing, out bool healed)
        {
            healed = false;
            if (!going.TryGetValue(handle, out int asked)) return false;
            if (asked == frame) return true;
            if (stillGoing()) { going[handle] = frame; return true; }
            going.Remove(handle);
            healed = true;
            return false;
        }
    }
}
