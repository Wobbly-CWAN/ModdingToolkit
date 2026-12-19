// Steam build of the direct-IP section's game calls (SelfTest049d.cs): the game's transport, a raw LiteNetLib client that
// knocks on a direct-IP host, and a Steam invite. Il2Cpp/StDirectIp.Il2Cpp.cs refuses (Game Pass has no direct IP).
using System;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using LiteNetLib;

// Steam-only file: real fields and managed LiteNetLib delegates here (Il2Cpp/StDirectIp.Il2Cpp.cs never touches them).
#pragma warning disable CWAN004, CWAN006

namespace ToolkitSelfTest
{
    internal static class StDirectIp
    {
        /// <summary>The game's transport component now (null when none).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object Transport() => HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;

        /// <summary>True once a Unity object the test kept is destroyed.</summary>
        internal static bool Destroyed(object o) => o is UnityEngine.Object u && !u;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Hosting()
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            return m is LiteNetworkManager && m.IsConnected() && m.IsServer() && !m.IsOffline();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string MyName() => HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance.GetMyPlayerName() : null;

        /// <summary>The host's connections (players that connected, accepted or not).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int Connections()
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            return m != null && Traverse.Create(m).Field("connections").GetValue() is System.Collections.ICollection c ? c.Count : -1;
        }

        /// <summary>True when this PC can't open the UDP port (something has it).</summary>
        internal static bool PortTaken(int port)
        {
            try { using (new UdpClient(port)) { } return false; }
            catch (SocketException) { return true; }
        }

        /// <summary>A UDP port nothing listens on now.</summary>
        internal static int FreePort()
        {
            using (var u = new UdpClient(0)) return ((System.Net.IPEndPoint)u.Client.LocalEndPoint).Port;
        }

        /// <summary>A bare LiteNetLib client, connected to 127.0.0.1:port with the game's key; counts what comes back.</summary>
        internal sealed class Knock : IDisposable
        {
            private readonly NetManager _net;
            internal int Packets, Connected, Disconnected;
            internal string Reason = "";

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal Knock(int port)
            {
                var l = new EventBasedNetListener();
                l.PeerConnectedEvent += p => Connected++;
                l.PeerDisconnectedEvent += (p, info) => { Disconnected++; Reason = info.Reason.ToString(); };
                l.NetworkReceiveEvent += (p, r, d) => Packets++;
                _net = new NetManager(l) { AutoRecycle = true };
                _net.Start();
                _net.Connect("127.0.0.1", port, "ConnectionRequest");
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal void Poll() => _net.PollEvents();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public void Dispose() => _net.Stop();
        }

        /// <summary>What Steam does when the player accepts an invite: WobblyNetworkManagerSteam.OnSteamJoinRequested (with an
        /// empty lobby, which only matters if the toolkit lets it through).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string FakeSteamInvite()
        {
            var steam = AccessTools.TypeByName("WobblyNetworkManagerSteam");
            var m = steam != null ? AccessTools.Method(steam, "OnSteamJoinRequested") : null;
            if (m == null) return "no WobblyNetworkManagerSteam.OnSteamJoinRequested";
            var args = m.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
            m.Invoke(WobblyNetworkManager.Instance, args);
            return null;
        }
    }
}
