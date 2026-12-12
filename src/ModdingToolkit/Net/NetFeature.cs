using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    // STUB: the network feature (E). Replaced by the real implementation.
    internal static class NetFeature
    {
        internal static event Action<ModPeer> PeerReady;
        internal static event Action<ModPeer> PeerLeft;
        internal static event Action SessionChanged;
        internal static void Init(ModdingToolkitPlugin plugin) { }
        internal static bool IsAuthority() => false;
        internal static bool IsOffline() => false;
        internal static bool IsOnlineClient() => false;
        internal static bool InSession() => false;
        internal static IReadOnlyList<ModPlayer> LocalPlayers() => Array.Empty<ModPlayer>();
        internal static IReadOnlyList<ModPlayer> Players() => Array.Empty<ModPlayer>();
        internal static IReadOnlyList<ModPeer> Peers() => Array.Empty<ModPeer>();
        internal static PeerState HostToolkit() => PeerState.Unknown;
        internal static ModChannel Channel(BaseUnityPlugin mod, string name) => new ModChannel(name ?? mod.Info.Metadata.GUID, mod);
        internal static PeerState HostHasChannel(ModChannel c) => PeerState.Unknown;
        internal static void SendToHost(ModChannel c, byte[] payload) { }
        internal static void SendToClients(ModChannel c, byte[] payload) { }
        internal static void SendTo(ModChannel c, ModPeer peer, byte[] payload) { }
        /// <summary>Runs a mod callback; an exception is logged with the mod's name and swallowed.</summary>
        internal static void Guard(BaseUnityPlugin owner, string what, Action a)
        {
            try { a(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[{owner?.Info?.Metadata?.Name ?? "?"}] {what} failed: {e}"); }
        }
        private static void Touch() { PeerReady?.Invoke(null); PeerLeft?.Invoke(null); SessionChanged?.Invoke(); }
    }
}
