// The public value types of a modifier and an order. No Unity types: the offline tests compile this file.
using System.Globalization;

namespace ModdingToolkit
{
    /// <summary>How a <see cref="ModModifier"/> changes a value.</summary>
    public enum ModModifierKind
    {
        /// <summary>Added to the game's value.</summary>
        Add,
        /// <summary>Multiplies the value after every Add.</summary>
        Times,
        /// <summary>Replaces the value; the last one in stage order wins.</summary>
        Set,
        /// <summary>A lower limit.</summary>
        AtLeast,
        /// <summary>An upper limit.</summary>
        AtMost
    }

    /// <summary>
    /// One change to a value, recomputed from the game's value every step: the game's value, then every Add, then every
    /// Times, then Set (the last one in stage order wins), then the limits (AtLeast, AtMost).
    /// </summary>
    public struct ModModifier
    {
        /// <summary>What it does.</summary>
        public ModModifierKind Kind { get; }
        /// <summary>The number it does it with.</summary>
        public float Value { get; }

        private ModModifier(ModModifierKind kind, float value) { Kind = kind; Value = value; }

        /// <summary>Adds <paramref name="value"/>.</summary>
        public static ModModifier Add(float value) => new ModModifier(ModModifierKind.Add, value);
        /// <summary>Multiplies by <paramref name="value"/>.</summary>
        public static ModModifier Times(float value) => new ModModifier(ModModifierKind.Times, value);
        /// <summary>Sets <paramref name="value"/>.</summary>
        public static ModModifier Set(float value) => new ModModifier(ModModifierKind.Set, value);
        /// <summary>Never lower than <paramref name="value"/>.</summary>
        public static ModModifier AtLeast(float value) => new ModModifier(ModModifierKind.AtLeast, value);
        /// <summary>Never higher than <paramref name="value"/>.</summary>
        public static ModModifier AtMost(float value) => new ModModifier(ModModifierKind.AtMost, value);

        /// <inheritdoc/>
        public override string ToString()
        {
            var v = Value.ToString("0.###", CultureInfo.InvariantCulture);
            switch (Kind)
            {
                case ModModifierKind.Add: return (Value < 0 ? "" : "+") + v;
                case ModModifierKind.Times: return "x" + v;
                case ModModifierKind.Set: return "=" + v;
                case ModModifierKind.AtLeast: return ">=" + v;
                default: return "<=" + v;
            }
        }
    }

    /// <summary>
    /// Optional order inside a stage: Before/After by mod GUID first, then Order (lowest first), then registration order.
    /// A GUID that isn't installed is ignored.
    /// </summary>
    public struct ModOrder
    {
        /// <summary>Run before these mods' handlers.</summary>
        public string[] Before;
        /// <summary>Run after these mods' handlers.</summary>
        public string[] After;
        /// <summary>Lowest first.</summary>
        public int Order;
    }
}
