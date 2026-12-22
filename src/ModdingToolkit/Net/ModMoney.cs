using System.Globalization;

namespace ModdingToolkit
{
    /// <summary>What happened to a money change. May gain values.</summary>
    public enum ModMoneyStatus
    {
        /// <summary>The balance changed.</summary>
        Done = 0,
        /// <summary>The change was 0, or the balance didn't move (another mod held it).</summary>
        Unchanged,
        /// <summary>A client asked for another machine's player.</summary>
        NotAuthority,
        /// <summary>Not in a session or not free roam.</summary>
        NotInWorld,
        /// <summary>The player's save hasn't loaded.</summary>
        NoSave,
        /// <summary>The game's money members weren't found, or (in 0.4.9) another machine's player on the host.</summary>
        Unavailable,
        /// <summary>A bad argument (null mod, negative set), the own world couldn't be marked, or an exception (logged).</summary>
        Failed
    }

    /// <summary>The result of <see cref="ModPlayer.AddMoney"/> or <see cref="ModPlayer.SetMoney"/>.</summary>
    public sealed class ModMoneyResult
    {
        internal ModMoneyResult(ModPlayer player, ModMoneyStatus status, int? before, int? after)
        { Player = player; Status = status; Before = before; After = after; }

        public ModPlayer Player { get; }
        public ModMoneyStatus Status { get; }
        /// <summary>The balance before; null when unknown.</summary>
        public int? Before { get; }
        /// <summary>The balance after; null when unknown.</summary>
        public int? After { get; }

        public override string ToString() => Status + " " + Text(Before) + " -> " + Text(After);
        private static string Text(int? v) => v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : "?";
    }
}
