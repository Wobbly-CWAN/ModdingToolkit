// Steam build: the toolkit's network manager (D97). Game Pass has no Steam transport to derive from; its version (an
// injected GameCoreNetworkManager subclass) is a later phase. Design: scratch/net-proxy/design.md, section 1.6.
using System;
using System.Collections.Generic;
using HawkNetworking;

namespace ModdingToolkit
{
    /// <summary>
    /// The game's network manager when [Network] TransportProxy is on: a SteamP2PNetworkManager, so every place in the game
    /// that casts the manager to the Steam transport still works. It has two modes.
    /// <list type="bullet">
    /// <item>Native (the default): every override calls the Steam transport's own code, so the game runs as shipped.</item>
    /// <item>Direct: the toolkit's LiteNetLib transport (<see cref="CwanLiteTransport"/>) carries the game over direct IP, and
    /// the overrides skip the Steam code and run HawkNetworkManager's own versions (<see cref="HawkBase"/>). The engine
    /// (authentication, scenes, objects) is HawkNetworkManager's in both modes: the join check holds over direct IP too.</item>
    /// </list>
    /// The mode changes only outside a game (<see cref="TrySetMode"/>): the connections belong to one transport.
    /// </summary>
    internal sealed class CwanNetworkManager : SteamP2PNetworkManager, CwanLiteTransport.IHost
    {
        internal TransportProxy.Mode Mode { get; private set; } = TransportProxy.Mode.Native;

        private CwanLiteTransport lite;
        /// <summary>A Steam invite came during a direct-IP game: back to native mode once that game has disconnected.</summary>
        private bool nativeAfterDisconnect;
        private readonly HashSet<string> directFilters = new HashSet<string>();
        private readonly Dictionary<string, string> directServerData = new Dictionary<string, string>();

        // Counters for the self-test and a later traffic page. Main thread only.
        internal int ServersCreated, PlayersConnected, PlayersDisconnected, ModeChanges;
        internal long DirectPacketsSent, DirectBytesSent;
        /// <summary>Sends in direct mode to a connection that isn't the Lite transport's (dropped; should stay 0).</summary>
        internal int WrongConnectionSends;
        /// <summary>Direct-IP hosts whose UDP port couldn't be opened.</summary>
        internal int DirectBindFailures;

        /// <summary>True while a Steam invite waits for this direct-IP game to end before going back to Steam lobbies.</summary>
        internal bool NativePending => nativeAfterDisconnect;

        private bool Direct => Mode == TransportProxy.Mode.Direct;

        /// <summary>Null when the mode is now <paramref name="mode"/>, else why not.</summary>
        internal string TrySetMode(TransportProxy.Mode mode, string why)
        {
            if (mode == Mode) return null;
            if (IsConnected()) return IsOffline() ? "an offline world is open" : "a game is on (hosting, joined or joining)";
            if (IsConnecting()) return "a Steam lobby is being created or joined";
            if (lite != null && lite.Active) return "the direct-IP socket is still open";
            SwitchTo(mode, why);
            return null;
        }

        private void SwitchTo(TransportProxy.Mode mode, string why)
        {
            if (mode == TransportProxy.Mode.Direct && lite == null) lite = new CwanLiteTransport(this);
            lite?.Stop();
            nativeAfterDisconnect = false;
            Mode = mode;
            ModeChanges++;
            TransportProxy.Log((mode == TransportProxy.Mode.Direct ? "direct mode (direct IP)" : "native mode (Steam lobbies)") + (why != null ? ", " + why : ""));
        }

        /// <summary>A Steam invite's join is starting (TransportProxyGame.JoinLobbyPrefix).</summary>
        internal void NativeForInvite()
        {
            if (!Direct) return;
            if (IsConnected())
            {
                nativeAfterDisconnect = true;
                TransportProxy.Invite("A Steam invite: this direct-IP game ends, and the game goes back to Steam lobbies to join it.");
            }
            else
            {
                SwitchTo(TransportProxy.Mode.Native, "for a Steam invite");
                TransportProxy.Invite("A Steam invite: back on Steam lobbies to join it.");
            }
        }

        /// <summary>The port the last direct-IP host bound (0 when not hosting).</summary>
        internal int DirectPort => lite != null && lite.Active && lite.IsServer ? lite.Port : 0;

        /// <summary>The direct-IP connections the socket has now (peers, not counting this machine).</summary>
        internal int DirectPeers => lite != null ? lite.PeerCount : 0;

        // ================================================================== the transport contract

        public override void HostServer(int maxPlayers)
        {
            if (!Direct) { base.HostServer(maxPlayers); return; }
            // The cap goes in the Steam transport's own field, which its GetMaxPlayerCount reads in both modes: a mod that
            // changes the cap of a running game there (HostTools' live cap) works over direct IP too.
            TransportProxyGame.SteamMaxPlayers(this) = maxPlayers;
            int port = TransportProxyGame.Port();
            lite.Host(port > 0 ? port : DirectIpArgs.DefaultPort);
        }

        public override void JoinServer()
        {
            if (!Direct) { base.JoinServer(); return; }
            int port = TransportProxyGame.Port();
            lite.Join(TransportProxyGame.Ip(), port > 0 ? port : DirectIpArgs.DefaultPort);
        }

        public override void Disconnect()
        {
            if (!Direct) { base.Disconnect(); return; }
            // As LiteNetworkManager: only while connected (an offline world counts, its OnDisconnect clears bOffline).
            if (IsConnected())
            {
                lite.Stop();
                OnDisconnect();
            }
            if (nativeAfterDisconnect && !IsConnected()) SwitchTo(TransportProxy.Mode.Native, "for the Steam invite");
        }

#if GAME_STRICT
        protected
#else
        public
#endif
        override void DoSend(HawkDeliveryMethod deliveryMethod, HawkConnection receiver, byte[] data, int length)
        {
            if (!Direct) { base.DoSend(deliveryMethod, receiver, data, length); return; }
            if (!(receiver is LiteConnection lc) || lc.Peer == null)
            {
                if (++WrongConnectionSends == 1) TransportProxy.LogError($"a send in direct mode to a {receiver?.GetType().Name ?? "null"} connection was dropped (logged once)");
                return;
            }
            lite.Send(lc, deliveryMethod, data, length);
            DirectPacketsSent++;
            DirectBytesSent += length;
        }

        /// <summary>The Steam name in both modes (the game's own Lite transport says "Developer").</summary>
        public override string GetMyPlayerName() => base.GetMyPlayerName();

        public override void RequestLobbies(params string[] filters)
        {
            if (!Direct) { base.RequestLobbies(filters); return; }
            OnLobbiesUpdated(new List<HawkLobby>());   // no lobby list over direct IP
        }

        public override void EnableServerFilter(string filter)
        {
            if (!Direct) { base.EnableServerFilter(filter); return; }
            directFilters.Add(filter);
        }

        public override void DisableServerFilter(string filter)
        {
            if (!Direct) { base.DisableServerFilter(filter); return; }
            directFilters.Remove(filter);
        }

        public override void ClearServerFilters()
        {
            if (!Direct) { base.ClearServerFilters(); return; }
            directFilters.Clear();
        }

        /// <summary>Direct mode keeps the values (a later server-info query answers with them).</summary>
        public override void SetServerData(string key, string data)
        {
            if (!Direct) { base.SetServerData(key, data); return; }
            if (key != null) directServerData[key] = data;
        }

        public override bool IsOnlineAvaliable() => Direct || base.IsOnlineAvaliable();

#if GAME_STRICT
        protected
#else
        public
#endif
        override void Update()
        {
            if (!Direct) { base.Update(); return; }
            // The engine loop, then the socket: the Steam receive loop doesn't run.
            HawkBase.Update(this);
            lite.Poll();
        }

        public override bool IsServer() => Direct ? HawkBase.IsServer(this) || lite.IsServer : base.IsServer();

        public override bool IsConnected() => Direct ? HawkBase.IsConnected(this) || lite.Active : base.IsConnected();

#if GAME_STRICT
        protected
#else
        public
#endif
        override void OnPlayerConnected(HawkConnection connection)
        {
            PlayersConnected++;
            base.OnPlayerConnected(connection);
        }

#if GAME_STRICT
        protected
#else
        public
#endif
        override void OnPlayerDisconnected(HawkConnection connection)
        {
            PlayersDisconnected++;
            if (!Direct) { base.OnPlayerDisconnected(connection); return; }
            // As LiteNetworkManager: drop the peer, then the engine's handler (the Steam one would close a P2P session).
            if (connections.Contains(connection) && connection is LiteConnection lc) lc.Peer?.Disconnect();
            HawkBase.OnPlayerDisconnected(this, connection);
        }

#if GAME_STRICT
        protected
#else
        public
#endif
        override void OnServerCreated()
        {
            ServersCreated++;
            base.OnServerCreated();
        }

#if GAME_STRICT
        protected
#else
        public
#endif
        override void OnJoinableChanged(bool bJoinable)
        {
            if (!Direct) { base.OnJoinableChanged(bJoinable); return; }
            HawkBase.OnJoinableChanged(this, bJoinable);
        }

        public override void SetPublicType(HawkPublicType publicType)
        {
            if (!Direct) { base.SetPublicType(publicType); return; }
            HawkBase.SetPublicType(this, publicType);
        }

        public override void InviteOverlay()
        {
            if (!Direct) { base.InviteOverlay(); return; }
            HawkBase.InviteOverlay(this);
        }

#if GAME_STRICT
        protected
#else
        public
#endif
        override void OnDestroy()
        {
            base.OnDestroy();   // HawkNetworkManager's: marks shutting down and calls Disconnect
            lite?.Stop();
        }

        // ================================================================== what the Lite transport raises (IHost)

        bool CwanLiteTransport.IHost.Joinable() => IsJoinable();
        void CwanLiteTransport.IHost.ServerCreated() => OnServerCreated();
        void CwanLiteTransport.IHost.ServerBindFailed() { DirectBindFailures++; OnServerBindFailed(); }
        void CwanLiteTransport.IHost.Joining() => OnJoining();
        void CwanLiteTransport.IHost.Connected(HawkConnection c) => OnPlayerConnected(c);
        void CwanLiteTransport.IHost.Disconnected(HawkConnection c) => OnPlayerDisconnected(c);
        HawkConnection CwanLiteTransport.IHost.Find(int id) => GetConnection(id);
        void CwanLiteTransport.IHost.Received(HawkConnection c, ArraySegment<byte> data) => OnMessageRecieved(c, data);
        void CwanLiteTransport.IHost.Error(HawkSocketError error, string args, int code) => ErrorOccured(error, null, args, code);
    }
}
