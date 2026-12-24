using System.Collections.Generic;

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

        // Hints for more than one button. Numbers past ModFlyButton's: that enum stays as it is, its arrays are as long as it.
        internal const ModFlyButton MoveCode = (ModFlyButton)FlyButtonState.Count, ArrowsCode = (ModFlyButton)(FlyButtonState.Count + 1);

        /// <summary>
        /// A hint for moving: the left stick, or WASD. Its <see cref="Button"/> is no named <see cref="ModFlyButton"/>. (0.7.0)
        /// </summary>
        public static ModHint Move(string text) => new ModHint(MoveCode, text);

        /// <summary>
        /// A hint for <see cref="ModFlyCamera.Arrow"/>: the D-pad, or the arrow keys. Its <see cref="Button"/> is no named
        /// <see cref="ModFlyButton"/>. (0.7.0)
        /// </summary>
        public static ModHint Arrows(string text) => new ModHint(ArrowsCode, text);

        /// <summary>The button.</summary>
        public ModFlyButton Button { get; }

        /// <summary>What it does.</summary>
        public string Text { get; }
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
                if (n >= kept.Length || h.Button != kept[n].Button || h.Text != kept[n].Text) return false;
                n++;
            }
            return n == kept.Length;
        }
    }
}
