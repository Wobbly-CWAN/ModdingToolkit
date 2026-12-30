using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>The keyboard's maps for a game action (Steam). Runtime/Il2Cpp/BindMaps.Il2Cpp.cs has the same member.</summary>
    internal static class BindMaps
    {
        /// <summary>This player's keyboard button maps for an action, into <paramref name="into"/> (cleared first).</summary>
        internal static void Keyboard(Rewired.Player p, int action, List<Rewired.ActionElementMap> into)
        {
            into.Clear();
            p.controllers.maps.GetButtonMapsWithAction(Rewired.ControllerType.Keyboard, action, true, into);
        }
    }
}
