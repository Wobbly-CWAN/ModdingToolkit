using UnityEngine;

namespace ModdingToolkit.Testing
{
    // ModHud (0.9.0).
    public static partial class KitProbe
    {
        /// <summary>The strength of ModHud's outline and shadow, 0 to 2, for the pictures it is picked from.</summary>
        public static int HudLook { get => HudFeature.Look; set => HudFeature.Look = value; }

        /// <summary>True: this PC neither takes nor answers the host's ModHud messages.</summary>
        public static bool HudDeaf { get => HudNet.Deaf; set => HudNet.Deaf = value; }

        /// <summary>The object ModHud draws under for this local player, active or not, or null.</summary>
        public static GameObject HudRoot(ModPlayer player) => player?.GameController == null ? null : HudFeature.RootOf(player.GameController);

        /// <summary>Where a piece of UI is, in pixels of the screen.</summary>
        public static Rect ScreenRect(RectTransform rect) => KitHost.OnScreen(rect);
    }
}
