using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>The mods menu's root when entries with a shown callback come and go. No game types, so the offline tests run it.</summary>
    internal static class MenuEntryRules
    {
        /// <summary>The root has to be drawn again: <paramref name="now"/> isn't the entries it drew.</summary>
        internal static bool Changed<T>(IList<T> drawn, IList<T> now) where T : class
        {
            if (drawn.Count != now.Count) return true;
            for (int i = 0; i < now.Count; i++) if (!ReferenceEquals(drawn[i], now[i])) return true;
            return false;
        }

        /// <summary>
        /// Where the cursor goes when its entry <paramref name="gone"/> isn't shown any more: the next shown one in
        /// <paramref name="order"/>, else the one before. Null: it's still shown, isn't in the order, or nothing is shown.
        /// </summary>
        internal static T Nearest<T>(IList<T> order, IList<T> shown, T gone) where T : class
        {
            int at = order.IndexOf(gone);
            if (at < 0 || shown.Contains(gone)) return null;
            for (int i = at + 1; i < order.Count; i++) if (shown.Contains(order[i])) return order[i];
            for (int i = at - 1; i >= 0; i--) if (shown.Contains(order[i])) return order[i];
            return null;
        }
    }
}
