using System;

namespace ModdingToolkit
{
    /// <summary>What <see cref="ModEmptyWorld.Go"/> or <see cref="ModEmptyWorld.Leave"/> did. This enum may gain values: treat unknown ones like <see cref="Failed"/>.</summary>
    public enum ModWorldTripStatus
    {
        /// <summary>Something in the toolkit or the game failed; it's in the log. Also what a variable holds before it's set.</summary>
        Failed = 0,
        /// <summary>The world loads from the next frame.</summary>
        Started = 1,
        /// <summary>Only the host, or a player alone, can take everybody along.</summary>
        NotHost = 2,
        /// <summary>The trip doesn't start from this world.</summary>
        NotHere = 3,
        /// <summary>A world is loading.</summary>
        Loading = 4,
        /// <summary>This game version has no empty world.</summary>
        Unavailable = 5,
    }

    /// <summary>The answer of <see cref="ModEmptyWorld.Go"/> and <see cref="ModEmptyWorld.Leave"/>. May still change.</summary>
    public readonly struct ModWorldTrip
    {
        private readonly string reason;

        internal ModWorldTrip(ModWorldTripStatus status, string reason)
        {
            Status = status;
            this.reason = reason;
        }

        /// <summary>
        /// The trip started. A world that then fails to load is only logged: watch <see cref="ModWorld.Loaded"/>. If it's
        /// dropped after all, that's logged and no <see cref="ModWorld.Unloading"/> comes.
        /// </summary>
        public bool Started => Status == ModWorldTripStatus.Started;

        /// <summary>What happened.</summary>
        public ModWorldTripStatus Status { get; }

        /// <summary>Why not, to show the player. Null when <see cref="Started"/>.</summary>
        public string Reason => Started ? null : reason ?? "The world couldn't be loaded.";
    }

    /// <summary>The empty world's rules without game or Unity types: the offline tests compile this file.</summary>
    internal static class EmptyWorldRules
    {
        /// <summary>How far from the middle, along X and along Z, things count as in the empty world. The lawn is 3 x 3 km.</summary>
        internal const float HalfSide = 1490f;

        internal static bool InArea(float x, float z) => Math.Abs(x) <= HalfSide && Math.Abs(z) <= HalfSide;

        // The one switch for old game versions: a version (GameInfo.Version) where the run on it fails goes in here.
        private static readonly Version[] SwitchedOff = new Version[0];

        internal static bool AllowedOn(Version game, Version[] off = null) => game == null || Array.IndexOf(off ?? SwitchedOff, game) < 0;

        // Entry is from the island only, decided here. The way back leads to the island.
        internal static ModWorldTripStatus Go(bool available, bool host, bool loading, WorldKind kind, bool noArcade) =>
            !available ? ModWorldTripStatus.Unavailable
            : !host ? ModWorldTripStatus.NotHost
            : loading ? ModWorldTripStatus.Loading
            : kind != WorldKind.Island || !noArcade ? ModWorldTripStatus.NotHere
            : ModWorldTripStatus.Started;

        internal static ModWorldTripStatus Leave(WorldKind kind, bool host, bool loading) =>
            kind != WorldKind.Empty ? ModWorldTripStatus.NotHere
            : !host ? ModWorldTripStatus.NotHost
            : loading ? ModWorldTripStatus.Loading
            : ModWorldTripStatus.Started;

        internal static ModWorldTrip Answer(ModWorldTripStatus status, bool leaving)
        {
            string reason;
            switch (status)
            {
                case ModWorldTripStatus.Started: reason = null; break;
                case ModWorldTripStatus.NotHost: reason = "Only the host can do that."; break;
                case ModWorldTripStatus.NotHere: reason = leaving ? "You aren't in the empty world." : "You can go there from the island only."; break;
                case ModWorldTripStatus.Loading: reason = "Wait until the world has loaded."; break;
                case ModWorldTripStatus.Unavailable: reason = "This game version has no empty world."; break;
                default: reason = "The world couldn't be loaded."; break;
            }
            return new ModWorldTrip(status, reason);
        }
    }
}
