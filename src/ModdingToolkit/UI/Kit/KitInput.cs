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

        /// <summary>The test seam: every kit host reads "a pad is driving it" as this (null: the players' real last controller).</summary>
        internal static bool? ForcedPad;

        internal static bool PadFed(PlayerController pc, string button) =>
            padFrame == Time.frameCount && padButton == button && (pc == null || !padPc || padPc == pc);

        private static readonly Dictionary<int, int> topButton = new Dictionary<int, int>();   // joystick id → its top face button's element id, or -1

        /// <summary>
        /// The pad's top face button (Y on an Xbox pad, Triangle on a PlayStation one) pressed this frame on <paramref name="pc"/>'s
        /// pads (null: any player's). Read from the pad itself: the game's UI maps have no action of their own for it.
        /// </summary>
        internal static bool PadY(PlayerController pc)
        {
            if (PadFed(pc, "Y")) return true;
            try
            {
                if (!Rewired.ReInput.isReady) return false;
                if (pc)
                {
                    var rp = pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    return rp != null && YDown(rp);
                }
                var players = GameList.Items(Rewired.ReInput.players.Players);
                for (int i = 0; i < players.Count; i++) if (players[i] != null && YDown(players[i])) return true;
            }
            catch { }
            return false;
        }

        private static bool YDown(Rewired.Player p)
        {
            var pads = GameList.Items(p.controllers.Joysticks);
            for (int k = 0; k < pads.Count; k++)
            {
                var j = pads[k];
                if (j == null) continue;
                if (!topButton.TryGetValue(j.id, out int id))
                {
                    // By the element's name: the game's Rewired has no gamepad template (IGamepadTemplate) to ask for the top face button.
                    id = -1;
                    var els = GameList.Items(j.ButtonElementIdentifiers);
                    for (int e = 0; e < els.Count; e++)
                        if (els[e] != null && (els[e].name == "Y" || els[e].name == "Triangle" || els[e].name == "Y Button")) { id = els[e].id; break; }
                    topButton[j.id] = id;
                    if (id < 0) KitPrefabs.Once("kit pad y " + j.hardwareName, $"Kit: no Y button found on the pad '{j.hardwareName}'; Y won't open a list's search on it (the search row still takes A).");
                }
                if (id >= 0 && j.GetButtonDownById(id)) return true;
            }
            return false;
        }
    }
}
