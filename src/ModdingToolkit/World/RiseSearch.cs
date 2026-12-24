using System;

namespace ModdingToolkit
{
    /// <summary>The search straight up for a free spot. No game types: the offline tests compile it.</summary>
    internal static class RiseSearch
    {
        /// <summary>
        /// The lowest free height between <paramref name="from"/> and <paramref name="to"/>, asked every
        /// <paramref name="coarse"/> metres; from the first free one it goes back down in <paramref name="fine"/> steps, not
        /// past the last height that was taken. A gap shorter than <paramref name="coarse"/> can be stepped over: the next
        /// free height above it is found then.
        /// </summary>
        internal static bool Lowest(float from, float to, float fine, float coarse, Func<float, bool> free, out float up)
        {
            float taken = from - fine;
            for (up = from; up <= to; )
            {
                if (free(up))
                {
                    while (up - fine > taken + fine / 2f && free(up - fine)) up -= fine;
                    return true;
                }
                if (up >= to) break;
                taken = up;
                up = Math.Min(up + coarse, to);
            }
            up = 0f;
            return false;
        }
    }
}
