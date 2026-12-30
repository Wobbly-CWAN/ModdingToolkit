using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>The keyboard's maps for a game action (Game Pass). Runtime/Mono/BindMaps.Mono.cs has the same member.</summary>
    internal static class BindMaps
    {
        private static Il2CppSystem.Collections.Generic.List<Rewired.ActionElementMap> found;

        /// <summary>This player's keyboard button maps for an action, into <paramref name="into"/> (cleared first).</summary>
        internal static void Keyboard(Rewired.Player p, int action, List<Rewired.ActionElementMap> into)
        {
            into.Clear();
            if (found == null) found = new Il2CppSystem.Collections.Generic.List<Rewired.ActionElementMap>();
            found.Clear();
            p.controllers.maps.GetButtonMapsWithAction(Rewired.ControllerType.Keyboard, action, true, found);
            for (int i = 0; i < found.Count; i++) into.Add(found[i]);
        }
    }
}
