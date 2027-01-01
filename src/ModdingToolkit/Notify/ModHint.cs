using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>One entry of <see cref="ModHints"/>: a button and what it does.</summary>
    public sealed class ModHint
    {
        /// <summary>An empty <paramref name="text"/> puts the button right before the next one, so two can share a text.</summary>
        public ModHint(ModFlyButton button, string text)
        {
            Button = button;
            Text = text ?? "";
        }

        /// <summary>
        /// A hint for any key of the keyboard or mouse: the game's picture of it, or a square with its name. Left out on a
        /// pad. <see cref="Button"/> only means something when <see cref="Key"/> is None or a pad button was given: here it
        /// is no named value. With <see cref="KeyCode.None"/> the hint is its text alone. (0.8.0)
        /// </summary>
        public ModHint(KeyCode key, string text) : this((ModFlyButton)(-1), text)
        {
            Key = key;
            Keyed = true;
        }

        /// <summary>As the hint for a key, with the picture of <paramref name="onPad"/> on a pad. With
        /// <see cref="KeyCode.None"/> the hint is its text alone. (0.8.0)</summary>
        public ModHint(KeyCode key, ModFlyButton onPad, string text) : this(key == KeyCode.None ? (ModFlyButton)(-1) : onPad, text)
        {
            Key = key;
            Keyed = true;
            HasPad = key != KeyCode.None;
        }

        private ModHint(ModHint from, string text) : this(from.Button, text)
        {
            Key = from.Key;
            Keyed = from.Keyed;
            HasPad = from.HasPad;
        }

        /// <summary>A hint for moving: <see cref="ModFlyButton.Move"/>. (0.7.0)</summary>
        public static ModHint Move(string text) => new ModHint(ModFlyButton.Move, text);

        /// <summary>A hint for <see cref="ModFlyCamera.Arrow"/>: <see cref="ModFlyButton.Arrows"/>. (0.7.0)</summary>
        public static ModHint Arrows(string text) => new ModHint(ModFlyButton.Arrows, text);

        /// <summary>The button.</summary>
        public ModFlyButton Button { get; }

        /// <summary>What it does.</summary>
        public string Text { get; }

        /// <summary>The key, for a hint made from one; None for a hint made from a button. (0.8.0)</summary>
        public KeyCode Key { get; }

        /// <summary>Made from a key, not from a button.</summary>
        internal bool Keyed { get; }

        /// <summary>A key hint with a pad button of its own.</summary>
        internal bool HasPad { get; }

        /// <summary>The same hint with another text.</summary>
        internal ModHint With(string text) => new ModHint(this, text);
    }

    /// <summary>No game types: the offline tests compile it.</summary>
    internal static class HintList
    {
        /// <summary>
        /// Whether <paramref name="given"/>, nulls skipped, says what <paramref name="kept"/> says. Allocates nothing:
        /// <see cref="ModHints.Set"/> is called every frame.
        /// </summary>
        internal static bool Same(IList<ModHint> given, ModHint[] kept)
        {
            if (kept == null) return false;
            int n = 0;
            for (int i = 0; given != null && i < given.Count; i++)
            {
                var h = given[i];
                if (h == null) continue;
                if (n >= kept.Length || h.Button != kept[n].Button || h.Key != kept[n].Key || h.Text != kept[n].Text) return false;
                n++;
            }
            return n == kept.Length;
        }

        /// <summary>
        /// The hints to draw: on a pad without the finer turn and without keys that have no pad button. Where the hint left
        /// out carried the text of a pair, the half before it takes the text over.
        /// </summary>
        internal static ModHint[] Shown(ModHint[] hints, bool pad)
        {
            if (!pad) return hints;
            var shown = new List<ModHint>(hints.Length);
            foreach (var h in hints)
            {
                bool left = h.Keyed ? h.Key != KeyCode.None && !h.HasPad : h.Button == ModFlyButton.TurnFine;
                if (!left) shown.Add(h);
                else if (h.Text.Length > 0 && shown.Count > 0 && shown[shown.Count - 1].Text.Length == 0)
                    shown[shown.Count - 1] = shown[shown.Count - 1].With(h.Text);
            }
            return shown.ToArray();
        }
    }
}
