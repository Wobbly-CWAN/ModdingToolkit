using System.Globalization;

namespace ModdingToolkit
{
    /// <summary>What happened to a money change. May gain values: treat one you don't know as failed.</summary>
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
        /// <summary>The game's money members weren't found, or another machine's player through AddMoney or SetMoney (use ExchangeMoney).</summary>
        Unavailable,
        /// <summary>A bad argument (null mod, negative set), the own world couldn't be marked, or an exception (logged).</summary>
        Failed,
        /// <summary>From <see cref="ModPlayer.TakeMoney"/>: the balance is smaller than the amount; nothing was taken. (0.8.0)</summary>
        NotEnough = 7
    }

    /// <summary>What came of an ExchangeMoney. May gain values.</summary>
    public enum ModMoneyOutcome
    {
        /// <summary>Changed (or nothing to change) without asking: a take, a set that lowers, her save already marked, this PC's player.</summary>
        Applied = 0,
        /// <summary>She was asked and accepted; her save was marked and the money added.</summary>
        Accepted,
        /// <summary>She said no.</summary>
        Refused,
        /// <summary>She didn't answer in time, or her PC didn't answer at all (Status says which: Unchanged or Failed).</summary>
        TimedOut,
        /// <summary>She left, or the world unloaded, before an answer.</summary>
        TargetLeft,
        /// <summary>A raise for a player without ModdingToolkit 0.4.10 or later, or a TakeMoney for one without 0.8.0 or later; nothing was sent.</summary>
        NoToolkit,
        /// <summary>She already has a gift prompt open.</summary>
        GiftPending,
        /// <summary>Something else; Status says what (NotAuthority, NotInWorld, NoSave, Unavailable, Failed, NotEnough).</summary>
        Failed,
        /// <summary>She turned a gift down (or let it time out) in the last 30 s; she wasn't asked.</summary>
        RecentlyRefused
    }

    /// <summary>The result of <see cref="ModPlayer.AddMoney"/>, <see cref="ModPlayer.SetMoney"/>, <see cref="ModPlayer.ExchangeMoney"/> or <see cref="ModPlayer.TakeMoney"/>.</summary>
    public sealed class ModMoneyResult
    {
        internal ModMoneyResult(ModPlayer player, ModMoneyStatus status, int? before, int? after)
        {
            Player = player; Status = status; Before = before; After = after;
            Outcome = status == ModMoneyStatus.Done || status == ModMoneyStatus.Unchanged ? ModMoneyOutcome.Applied : ModMoneyOutcome.Failed;
        }

        internal ModMoneyResult(ModPlayer player, ModMoneyStatus status, int? before, int? after, ModMoneyOutcome outcome, bool estimated, string reason)
        {
            Player = player; Status = status; Before = before; After = after; Outcome = outcome; Estimated = estimated; Reason = reason;
            showOutcome = true;
        }

        private readonly bool showOutcome;

        public ModPlayer Player { get; }
        public ModMoneyStatus Status { get; }
        /// <summary>The balance before; null when unknown.</summary>
        public int? Before { get; }
        /// <summary>The balance after; null when unknown.</summary>
        public int? After { get; }
        /// <summary>From AddMoney and SetMoney: Applied when Status is Done or Unchanged, else Failed.</summary>
        public ModMoneyOutcome Outcome { get; }
        /// <summary>Before and After come from the host's copy of a player without the toolkit.</summary>
        public bool Estimated { get; }
        /// <summary>One line for the player who asked, for every outcome but Applied and Accepted; else null.</summary>
        public string Reason { get; }

        public override string ToString() => Status + " " + Text(Before) + " -> " + Text(After) + (Estimated ? " (estimated)" : "") + (showOutcome ? " [" + Outcome + "]" : "");
        private static string Text(int? v) => v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : "?";
    }
}
