using System;

namespace ModdingToolkit
{
    /// <summary>
    /// The inside of the game's two hot-air balloon baskets, in the balloon's own space. The prefabs have no trigger
    /// there, only the floor and wall boxes: the floor's top is at 0.17, the walls' inner faces at about 1.6.
    /// </summary>
    internal static class BalloonBasket
    {
        private const float Half = 1.7f, Bottom = -0.1f, Top = 3f;

        /// <summary>Whether a player whose body is there stands (sits, lies, jumps) in the basket.</summary>
        internal static bool Holds(float x, float y, float z) =>
            Math.Abs(x) <= Half && Math.Abs(z) <= Half && y >= Bottom && y <= Top;
    }
}
