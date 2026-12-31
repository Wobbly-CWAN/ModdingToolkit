// The arithmetic behind ModPlayer.TakeMoney. No Unity or game types: the offline tests compile this file.
namespace ModdingToolkit
{
    internal static class MoneyRules
    {
        /// <summary>The balance covers the whole amount.</summary>
        internal static bool Enough(int before, int amount) => before >= amount;

        /// <summary>The balance fell by exactly the amount.</summary>
        internal static bool TookAll(int before, int? after, int amount) => after.HasValue && (long)before - after.Value == amount;

        /// <summary>The balance is what it was before the take.</summary>
        internal static bool AsBefore(int before, int? after) => after == before;

        /// <summary>What to add to undo a take that didn't go as asked; null when the balance didn't move or can't be read.</summary>
        internal static int? PutBack(int before, int? after) => after.HasValue && after.Value != before ? before - after.Value : (int?)null;
    }
}
