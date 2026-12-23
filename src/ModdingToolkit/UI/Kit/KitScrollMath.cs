using System;

namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    internal static class KitScrollMath
    {
        /// <summary>Where the page goes to show a row: its middle and half height from the content's top. Returns pos when it stays.</summary>
        internal static float Target(float mid, float half, float pos, float viewH, float contentH, bool centre, bool first)
        {
            if (contentH <= viewH) return pos;
            bool top = first && mid + half <= viewH;   // the first row fits under the page's top: the headings over it show too
            if (centre && top) return 0f;
            if (mid - half >= pos - 0.5f && mid + half <= pos + viewH + 0.5f) return pos;
            if (top) return 0f;
            float target = centre ? mid - viewH / 2f : mid - half < pos ? mid - half : mid + half - viewH;
            return Math.Max(0f, Math.Min(target, contentH - viewH));
        }
    }
}
