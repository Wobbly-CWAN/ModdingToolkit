using HawkNetworking;

namespace ModdingToolkit.Testing
{
    // Platform IDs and player moves (0.6.0).
    public static partial class KitProbe
    {
        /// <summary>Moves and respawns under way.</summary>
        public static int MovesPending() => PlayerMoves.PendingCount;
        /// <summary>"Skip the pop-in" notes this host has sent.</summary>
        public static int MovePrepsSent() => PlayerMoves.PrepsSent;
        /// <summary>Notes this PC got from its host and acted on.</summary>
        public static int MovePrepsReceived() => MoveNet.PrepsReceived;
        /// <summary>Chunk loaders of moves that are still there.</summary>
        public static int MoveChunkHolders() => PlayerMoves.ChunkHolders;
        /// <summary>The last move with a destination waited for a valid chunk.</summary>
        public static bool MoveLastWaitedChunk() => PlayerMoves.LastWaitedChunk;
        /// <summary>False: a square whose old scene is still being removed counts as loaded, as before 0.9.0.</summary>
        public static bool SquareWait { get => SquareWatch.Wait; set => SquareWatch.Wait = value; }
        /// <summary>Scenes noted as queued for removal.</summary>
        public static int SquaresGoing => SquareWatch.Count;
        /// <summary>The destination's chunk was loaded when the last Teleport moved.</summary>
        public static bool MoveLastChunkLoaded() => PlayerMoves.LastChunkLoaded;
        /// <summary>Seconds between the host's loading-delay skip and the last Teleport's move; -1 before one.</summary>
        public static float MoveLastNoDelayAge() => PlayerMoves.LastNoDelayAge;
        /// <summary>"set false, restored true", "off" or "none".</summary>
        public static string MoveLastKnockoutGuard() => PlayerMoves.LastKnockoutGuard;

        /// <summary>This machine's own HawkConnection, or null.</summary>
        public static object OwnConnection()
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            if (m == null) return null;
            if (!Net.IsOnlineClient) return m.GetHost();
            var players = m.GetPlayers();
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && players[i].Me) return players[i];
            return null;
        }

        /// <summary>The player's HawkConnection as the host has it, or null.</summary>
        public static object ConnectionOf(ModPlayer p) => RpcHook.Connection(p.ConnectionId);

        /// <summary>This machine's Epic ProductUserId ("" before the sign-in).</summary>
        public static string EosUserId() => KitEos.UserId();
        /// <summary>Signed in to EOS.</summary>
        public static bool EosUserConnected() => KitEos.UserConnected();
    }
}
