// Game Pass: the transport is GameCoreNetworkManager, which plays over EOS and makes no Steam lobby.
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;

namespace ModdingToolkit
{
    internal static class FriendsOnlyGame
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodBase HostTarget(PatchGroup g) =>
            g.Need(AccessTools.DeclaredMethod(typeof(GameCoreNetworkManager), "HostServer", new[] { typeof(int) }), "GameCoreNetworkManager.HostServer(int)");

        // This transport has no "connecting" to ask about.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Busy(HawkNetworkManager manager) => manager.IsConnected();

        internal static bool Joining(object manager) => false;

        internal static void PatchLobby(PatchGroup g) { }
    }
}
