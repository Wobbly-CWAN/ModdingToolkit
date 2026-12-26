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

        /// <summary>
        /// The mouse wheel turned by this much for this player in the toolkit's next update, with Shift or Ctrl down
        /// (0.7.0).
        /// </summary>
        public static void FlyWheel(ModPlayer player, float notch, bool shift, bool ctrl) => FlyInput.FeedWheel(player, notch, shift, ctrl);

        /// <summary>
        /// Holds the game's own button for the mods menu (Tab, the right stick's click) down for this player, or lets it go;
        /// it stays as fed (0.7.0).
        /// </summary>
        public static void FeedMenuButton(ModPlayer player, bool down) => MenuCanvases.FeedButton(player, down);

        /// <summary>Whether the toolkit's hotkeys would open the mods menu for this player now (0.7.0).</summary>
        public static bool MenuHotkeyAllowed(ModPlayer player) => MenuCanvases.HotkeyAllowed(player);

        /// <summary>What ModHints draws for this player, in screen pixels, or null. <see cref="ForcePad"/> decides its pictures too.</summary>
        public static string FlyHints(ModPlayer player) => HintsFeature.Probe(player);
    }
}
