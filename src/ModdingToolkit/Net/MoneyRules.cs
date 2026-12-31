// The arithmetic behind ModPlayer.TakeMoney. No Unity or game types: the offline tests compile this file.
namespace ModdingToolkit
{
    internal static class MoneyRules
    {
        /// <summary>The balance covers the whole amount.</summary>
        internal static bool Enough(int before, int amount) => before >= amount;

        /// <summary>The balance fell by exactly the amount.</summary>
        internal static bool TookAll(int before, int? after, int amount) => after.HasValue && (long)before - after.Value == amount;
    }
}
