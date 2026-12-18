using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The keys the kit reads (Unity's Input), plus keys and pad buttons a self-test feeds for one frame, so the real paths
    /// (KitField, KitKeys, a window's B and LB/RB) can be driven without a keyboard or pad. Main thread.
    /// </summary>
    internal static class KitInput
    {
        private static int feedFrame = -1;
        private static string feedText = "";
        private static readonly HashSet<KeyCode> feedDown = new HashSet<KeyCode>();
        private static int padFrame = -1;
        private static PlayerController padPc;
        private static string padButton;

        internal static bool Down(KeyCode k) => Input.GetKeyDown(k) || (feedFrame == Time.frameCount && feedDown.Contains(k));
        internal static string Typed => feedFrame == Time.frameCount ? Input.inputString + feedText : Input.inputString;

        /// <summary>The test seam: <paramref name="text"/> typed and <paramref name="keys"/> pressed this frame.</summary>
        internal static void Feed(string text, IEnumerable<KeyCode> keys)
        {
            if (feedFrame != Time.frameCount) { feedDown.Clear(); feedText = ""; }
            feedFrame = Time.frameCount;
            feedText += text ?? "";
            if (keys != null) foreach (var k in keys) feedDown.Add(k);
        }

        /// <summary>The test seam: a pad button ("B", "LB", "RB") pressed this frame by <paramref name="pc"/>'s pad (null: any pad).</summary>
        internal static void FeedPad(PlayerController pc, string button)
        {
            padFrame = Time.frameCount; padPc = pc; padButton = button;
        }

        internal static bool PadFed(PlayerController pc, string button) =>
            padFrame == Time.frameCount && padButton == button && (pc == null || !padPc || padPc == pc);
    }
}
