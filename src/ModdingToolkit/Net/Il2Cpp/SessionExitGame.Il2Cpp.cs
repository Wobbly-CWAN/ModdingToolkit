// Game Pass build: the game calls behind SessionExit (Net/Mono/SessionExitGame.Mono.cs). Dropping a split-screen guest isn't
// done here: the game call takes an internal struct.
using System.Runtime.CompilerServices;
using HawkNetworking;

namespace ModdingToolkit
{
    internal static class SessionExitGame
    {
        internal static bool CanDropGuest() => false;

        internal static bool DropGuest(object controller, object connection) => false;

        /// <summary>Disconnects a whole PC: it shows the game's "kicked" screen. Never the host's own connection.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Kick(object connection)
        {
            var c = (HawkConnection)connection;
            var manager = WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance : null;
            if (manager == null || c.Me || c.IsHost) return false;
            manager.KickPlayer(c);
            return true;
        }
    }
}
