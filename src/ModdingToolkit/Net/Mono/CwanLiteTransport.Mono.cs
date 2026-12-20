// Steam build: the toolkit's direct-IP transport, over the game's own LiteNetLib (HawkNetworkingPlugins). Modelled on the
// game's HawkNetworking.LiteNetworkManager and the same on the wire (key, delivery methods, LiteConnection), so a player
// on the game's Lite transport (the self-test's NetRole runs, toolkit 0.4.9's live swap) and one on this can play together.
using System;
using System.Net;
using System.Net.Sockets;
using HawkNetworking;
using LiteNetLib;

// Steam-only file: managed LiteNetLib delegates are fine here (Game Pass never compiles it).
#pragma warning disable CWAN004

namespace ModdingToolkit
{
    /// <summary>
    /// A LiteNetLib socket that hosts or joins and hands every event to the manager's engine (<see cref="IHost"/>). It owns
    /// no game state: the connections live in the manager's lists as in the game's own transports.
    /// </summary>
    internal sealed class CwanLiteTransport
    {
        /// <summary>The connection key the game's LiteNetworkManager uses: a peer with another key is refused.</summary>
        internal const string Key = "ConnectionRequest";

        /// <summary>The manager's engine handlers (protected there, so it passes them in).</summary>
        internal interface IHost
        {
            bool Joinable();
            void ServerCreated();
            void ServerBindFailed();
            void Joining();
            void Connected(HawkConnection c);
            void Disconnected(HawkConnection c);
            HawkConnection Find(int id);
            void Received(HawkConnection c, ArraySegment<byte> data);
            void Error(HawkSocketError error, string args, int code);
        }

        // HawkDeliveryMethod.Unreliable, .Reliable, as the game's Lite transport.
        private static readonly DeliveryMethod[] Methods = { DeliveryMethod.Unreliable, DeliveryMethod.ReliableUnordered };

        private readonly IHost host;
        private NetManager socket;
        private byte[] buffer = new byte[10240];

        internal CwanLiteTransport(IHost host) { this.host = host; }

        internal bool Active => socket != null;
        internal bool IsServer { get; private set; }
        internal int MaxPlayers { get; private set; }
        internal int Port { get; private set; }
        internal int PeerCount => socket?.PeersCount ?? 0;

        internal void Host(int maxPlayers, int port)
        {
            if (socket != null) return;
            MaxPlayers = maxPlayers;
            socket = new NetManager(Listener(true)) { AutoRecycle = true };
            if (socket.Start(port))
            {
                IsServer = true;
                Port = port;
                TransportProxy.Log($"hosting over direct IP on UDP port {port}");
                host.ServerCreated();
                host.Connected(new LiteConnection { Id = -1, IsHost = true, Me = true });
            }
            else
            {
                // The game's Lite transport keeps its socket here, so the game thinks it's still connected and never hosts
                // again (toolkit 0.4.9 patched that): this one closes it before the game hears of the failure.
                TransportProxy.LogWarn($"UDP port {port} couldn't be opened for a direct-IP host");
                Stop();
                host.ServerBindFailed();
            }
        }

        internal void Join(string ip, int port)
        {
            if (socket != null) return;
            if (string.IsNullOrEmpty(ip)) ip = "localhost";
            socket = new NetManager(Listener(false)) { AutoRecycle = true };
            if (socket.Start())
            {
                socket.Connect(ip, port, Key);
                IsServer = false;
                Port = port;
                TransportProxy.Log($"joining {ip}:{port} over direct IP");
            }
            host.Joining();
        }

        internal void Stop()
        {
            var s = socket;
            socket = null;
            IsServer = false;
            Port = 0;
            if (s != null)
            {
                try { s.Stop(); }
                catch (Exception e) { TransportProxy.LogWarn("closing the direct-IP socket threw: " + e.Message); }
            }
        }

        internal void Poll() => socket?.PollEvents();

        internal void Send(LiteConnection to, HawkDeliveryMethod method, byte[] data, int length)
            => to.Peer.Send(data, 0, length, Methods[(uint)method]);

        private EventBasedNetListener Listener(bool server)
        {
            var l = new EventBasedNetListener();
            if (server) l.ConnectionRequestEvent += OnConnectionRequest;
            l.NetworkReceiveEvent += OnReceive;
            l.PeerConnectedEvent += OnPeerConnected;
            l.PeerDisconnectedEvent += OnPeerDisconnected;
            l.NetworkErrorEvent += OnNetworkError;
            return l;
        }

        private void OnConnectionRequest(ConnectionRequest request)
        {
            if (host.Joinable()) request.AcceptIfKey(Key);
            else request.Reject();
        }

        private void OnReceive(NetPeer peer, NetPacketReader reader, DeliveryMethod method)
        {
            var c = host.Find(peer.Id);
            if (c == null) return;
            int n = reader.GetRemainingBytes(ref buffer);
            host.Received(c, new ArraySegment<byte>(buffer, 0, n));
        }

        private void OnPeerConnected(NetPeer peer)
            => host.Connected(new LiteConnection { Id = peer.Id, Peer = peer, IsHost = !IsServer });

        private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            var c = host.Find(peer.Id);
            if (c != null) host.Disconnected(c);
        }

        private void OnNetworkError(IPEndPoint endPoint, SocketError error)
        {
            switch (error)
            {
                case SocketError.TimedOut: host.Error(HawkSocketError.TimedOut, error.ToString(), (int)error); break;
                case SocketError.ConnectionRefused: host.Error(HawkSocketError.Refused, error.ToString(), (int)error); break;
                default: host.Error(HawkSocketError.Error, error.ToString(), (int)error); break;
            }
        }
    }
}
