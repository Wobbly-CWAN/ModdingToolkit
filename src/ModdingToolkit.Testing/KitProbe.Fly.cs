using UnityEngine;

namespace ModdingToolkit.Testing
{
    public static partial class KitProbe
    {
        /// <summary>
        /// Holds a fly camera button down for this player in the toolkit's next update. A button counts only once it has
        /// been seen up, so feed nothing for a frame before and between presses (0.7.0).
        /// </summary>
        public static void FlyPress(ModPlayer player, ModFlyButton button) => FlyInput.Feed(player, button);

        /// <summary>
        /// The fly camera's movement (sideways, up, forward, each -1 to 1) and look axes for this player in the toolkit's
        /// next update. A look value of 1 turns 5 degrees; a positive y looks up (0.7.0).
        /// </summary>
        public static void FlyMove(ModPlayer player, Vector3 move, Vector2 look) => FlyInput.FeedMove(player, move, look);

        /// <summary>
        /// Holds the fly camera's D-pad this way (x right, y up, each -1 to 1) for this player in the toolkit's next update.
        /// Like a button it counts only once it has been seen up (0.7.0).
        /// </summary>
        public static void FlyArrow(ModPlayer player, Vector2Int arrow) => FlyInput.FeedArrow(player, arrow);

        /// <summary>What ModHints draws for this player, in screen pixels, or null.</summary>
        public static string FlyHints(ModPlayer player) => HintsFeature.Probe(player);
    }
}
