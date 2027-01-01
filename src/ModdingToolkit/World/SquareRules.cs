using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>Which scenes the game has queued to remove, by scene handle. No Unity types: tested offline.</summary>
    internal sealed class SquareRules
    {
        private readonly Dictionary<int, int> going = new Dictionary<int, int>();   // scene handle -> frame of the last look (-1: none)

        internal int Count => going.Count;
        // Games before 1.0 keep waiting removals in a Queue, later ones in a List. The first kind cancels a removal.
        internal static bool CancelsRemovals(Type queue) => queue.Name.StartsWith("Queue", StringComparison.Ordinal);

        internal bool Has(int handle) => going.ContainsKey(handle);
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
