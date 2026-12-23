using System;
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

        private sealed class Face
        {
            internal string Name, Missing;
            internal string[] Elements;
            internal readonly Dictionary<int, int> Ids = new Dictionary<int, int>();   // joystick id → the button's element id, or -1
        }

        private static readonly Face top = new Face { Name = "Y", Elements = new[] { "Y", "Triangle", "Y Button" }, Missing = "Y won't open a list's search on it (the search row still takes A)" };
        private static readonly Face leftFace = new Face { Name = "X", Elements = new[] { "X", "Square", "X Button" }, Missing = "X won't open a cell's options on it" };

        /// <summary>
        /// The pad's top face button (Y on an Xbox pad, Triangle on a PlayStation one) pressed this frame on <paramref name="pc"/>'s
        /// pads (null: any player's). Read from the pad itself: the game's UI maps have no action of their own for it.
        /// </summary>
        internal static bool PadY(PlayerController pc) => Pressed(pc, top);

        /// <summary>The pad's left face button (X on an Xbox pad, Square on a PlayStation one), as <see cref="PadY"/>.</summary>
        internal static bool PadX(PlayerController pc) => Pressed(pc, leftFace);

        private static bool Pressed(PlayerController pc, Face face)
        {
            if (PadFed(pc, face.Name)) return true;
            try
            {
                if (!Rewired.ReInput.isReady) return false;
                if (pc)
                {
                    var rp = pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    return rp != null && Down(rp, face);
                }
                var players = GameList.Items(Rewired.ReInput.players.Players);
                for (int i = 0; i < players.Count; i++) if (players[i] != null && Down(players[i], face)) return true;
            }
            catch { }
            return false;
        }

        private static bool Down(Rewired.Player p, Face face)
        {
            var pads = GameList.Items(p.controllers.Joysticks);
            for (int k = 0; k < pads.Count; k++)
            {
                var j = pads[k];
                if (j == null) continue;
                if (!face.Ids.TryGetValue(j.id, out int id))
                {
                    // By the element's name: the game's Rewired has no gamepad template (IGamepadTemplate) to ask for a face button.
                    id = -1;
                    var els = GameList.Items(j.ButtonElementIdentifiers);
                    for (int e = 0; e < els.Count; e++)
                        if (els[e] != null && Array.IndexOf(face.Elements, els[e].name) >= 0) { id = els[e].id; break; }
                    face.Ids[j.id] = id;
                    if (id < 0) KitPrefabs.Once("kit pad " + face.Name + " " + j.hardwareName, $"Kit: no {face.Name} button found on the pad '{j.hardwareName}'; {face.Missing}.");
                }
                if (id >= 0 && j.GetButtonDownById(id)) return true;
            }
            return false;
        }
    }
}
