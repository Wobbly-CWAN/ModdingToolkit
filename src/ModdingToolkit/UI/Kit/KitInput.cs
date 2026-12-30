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
        private static readonly Dictionary<int, Fed<string>> fedPads = new Dictionary<int, Fed<string>>();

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
        internal static void FeedPad(PlayerController pc, string button) => Put(fedPads, pc, button);

        /// <summary>The test seam: every kit host reads "a pad is driving it" as this (null: the players' real last controller).</summary>
        internal static bool? ForcedPad;

        internal static bool PadFed(PlayerController pc, string button) => Got(fedPads, pc, v => v == button, out _);

        // What a self-test feeds, one entry for each player (by the controller's instance id, 0 for "anyone"), so that two
        // players fed in one frame don't replace each other.
        private struct Fed<T>
        {
            internal int Frame;
            internal T Value;
        }

        private static void Put<T>(Dictionary<int, Fed<T>> fed, PlayerController pc, T value) =>
            fed[pc ? pc.GetInstanceID() : 0] = new Fed<T> { Frame = Time.frameCount, Value = value };

        /// <summary>This frame's entry for <paramref name="pc"/>, else the one for anyone; with no player, anybody's.</summary>
        private static bool Got<T>(Dictionary<int, Fed<T>> fed, PlayerController pc, Func<T, bool> wanted, out T value)
        {
            int frame = Time.frameCount;
            Fed<T> e;
            if (pc)
            {
                if ((fed.TryGetValue(pc.GetInstanceID(), out e) && e.Frame == frame) || (fed.TryGetValue(0, out e) && e.Frame == frame))
                {
                    value = e.Value;
                    return wanted(value);
                }
            }
            else
                foreach (var any in fed.Values)
                    if (any.Frame == frame && wanted(any.Value)) { value = any.Value; return true; }
            value = default(T);
            return false;
        }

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

        // ---- the colour wheel: the triggers, and what a self-test feeds it ----

        private sealed class Trig
        {
            internal string Name;
            internal string[] Elements;
            internal readonly Dictionary<int, KeyValuePair<int, bool>> Ids = new Dictionary<int, KeyValuePair<int, bool>>();   // joystick id → element id (-1: none), is an axis
        }

        private static readonly Trig leftTrigger = new Trig { Name = "LT", Elements = new[] { "Left Trigger", "L2" } };
        private static readonly Trig rightTrigger = new Trig { Name = "RT", Elements = new[] { "Right Trigger", "R2" } };

        /// <summary>How far a trigger of <paramref name="pc"/>'s pads (null: any player's) is pulled, 0 to 1.</summary>
        internal static float Trigger(PlayerController pc, bool right)
        {
            var t = right ? rightTrigger : leftTrigger;
            float most = 0f;
            try
            {
                if (!Rewired.ReInput.isReady) return 0f;
                if (pc)
                {
                    var rp = pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    if (rp != null) most = Pull(rp, t);
                    return most;
                }
                var players = GameList.Items(Rewired.ReInput.players.Players);
                for (int i = 0; i < players.Count; i++) if (players[i] != null) most = Mathf.Max(most, Pull(players[i], t));
            }
            catch { }
            return most;
        }

        private static float Pull(Rewired.Player p, Trig t)
        {
            float most = 0f;
            var pads = GameList.Items(p.controllers.Joysticks);
            for (int k = 0; k < pads.Count; k++)
            {
                var j = pads[k];
                if (j == null) continue;
                if (!t.Ids.TryGetValue(j.id, out var id))
                {
                    id = new KeyValuePair<int, bool>(-1, false);
                    var axes = GameList.Items(j.AxisElementIdentifiers);
                    for (int e = 0; e < axes.Count; e++)
                        if (axes[e] != null && Array.IndexOf(t.Elements, axes[e].name) >= 0) { id = new KeyValuePair<int, bool>(axes[e].id, true); break; }
                    if (id.Key < 0)
                    {
                        var buttons = GameList.Items(j.ButtonElementIdentifiers);
                        for (int e = 0; e < buttons.Count; e++)
                            if (buttons[e] != null && Array.IndexOf(t.Elements, buttons[e].name) >= 0) { id = new KeyValuePair<int, bool>(buttons[e].id, false); break; }
                    }
                    t.Ids[j.id] = id;
                    if (id.Key < 0) KitPrefabs.Once("kit pad " + t.Name + " " + j.hardwareName, $"Kit: no {t.Name} found on the pad '{j.hardwareName}'; LB / RB change the colour wheel's light.");
                }
                if (id.Key < 0) continue;
                most = Mathf.Max(most, id.Value ? j.GetAxisById(id.Key) : j.GetButtonById(id.Key) ? 1f : 0f);
            }
            return Mathf.Clamp01(most);
        }

        private static readonly Dictionary<int, Fed<KeyValuePair<Vector2, float>>> fedWheels = new Dictionary<int, Fed<KeyValuePair<Vector2, float>>>();
        private static readonly Dictionary<int, Fed<KeyValuePair<string, int>>> fedHovers = new Dictionary<int, Fed<KeyValuePair<string, int>>>();

        /// <summary>The test seam: <paramref name="pc"/>'s colour wheel gets this stick and light (+1 the right trigger, -1 the left) this frame.</summary>
        internal static void FeedWheel(PlayerController pc, Vector2 stick, float light) => Put(fedWheels, pc, new KeyValuePair<Vector2, float>(stick, light));

        internal static bool WheelFed(PlayerController pc, out Vector2 stick, out float light)
        {
            bool fed = Got(fedWheels, pc, v => true, out var got);
            stick = fed ? got.Key : Vector2.zero;
            light = fed ? got.Value : 0f;
            return fed;
        }

        /// <summary>The test seam: <paramref name="pc"/>'s mouse came to swatch <paramref name="index"/> of the row <paramref name="key"/> this frame (-1: left them all).</summary>
        internal static void FeedHover(PlayerController pc, string key, int index) => Put(fedHovers, pc, new KeyValuePair<string, int>(key, index));

        internal static bool HoverFed(PlayerController pc, string key, out int index)
        {
            bool fed = Got(fedHovers, pc, v => v.Key == key, out var got);
            index = got.Value;
            return fed;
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
