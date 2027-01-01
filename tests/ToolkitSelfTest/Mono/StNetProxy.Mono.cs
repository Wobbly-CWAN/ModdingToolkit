using System.Reflection;
// Steam build of the net-proxy section's game calls (SelfTest050n.cs): hosting over Steam or direct IP through the game's
// own Host path, the Steam lobby, and a bare LiteNetLib client that speaks just enough of the game's protocol to answer its
// join check wrongly. Il2Cpp/StNetProxy.Il2Cpp.cs refuses (Game Pass keeps the game's manager).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using HawkNetworking;
using LiteNetLib;

// Steam-only file: real fields and managed LiteNetLib delegates here.
#pragma warning disable CWAN004, CWAN006

namespace ToolkitSelfTest
{
    internal static class StNetProxy
    {
        /// <summary>Steam is up and logged on (the Steam transport's IsOnlineAvaliable; call it in native mode).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SteamOnline() => HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance.IsOnlineAvaliable();

        /// <summary>Hosts the slot online through the game's own Host path: GameInstance.Play (the manager decides the transport).
        /// A direct-IP host listens on WobblyNetworkManager's port.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Host(int slot, int port)
        {
            if (port > 0) WobblyNetworkManager.Instance.SetPort((ushort)port);
            SaveGameManager.Instance.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot);
        }

        // The field is an Action on game versions up to 1.0.0.3 and an Action<bool> from 1.1 on, so it is read by name: a direct
        // reference throws MissingFieldException on the older ones.
        private static readonly Dictionary<Action<bool>, Action> ServerCreatedWrappers = new Dictionary<Action<bool>, Action>();

        /// <summary>Counts the manager's onServerCreated (what WobblyNetworkManager waits for after a Host).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void WatchServerCreated(Action<bool> a)
        {
            var m = HawkNetworkManager.DefaultInstance;
            var f = ServerCreatedField(m);
            Delegate add = a;
            if (f.FieldType == typeof(Action))
            {
                Action wrapper = () => a(true);
                ServerCreatedWrappers[a] = wrapper;
                add = wrapper;
            }
            f.SetValue(m, Delegate.Combine((Delegate)f.GetValue(m), add));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void UnwatchServerCreated(Action<bool> a)
        {
            if (!HawkNetworkManager.InstanceExists) return;
            var m = HawkNetworkManager.DefaultInstance;
            var f = ServerCreatedField(m);
            Delegate remove = a;
            if (f.FieldType == typeof(Action))
            {
                if (!ServerCreatedWrappers.TryGetValue(a, out var wrapper)) return;
                ServerCreatedWrappers.Remove(a);
                remove = wrapper;
            }
            f.SetValue(m, Delegate.Remove((Delegate)f.GetValue(m), remove));
        }

        private static FieldInfo ServerCreatedField(HawkNetworkManager m)
        {
            var f = AccessTools.Field(m.GetType(), "onServerCreated");
            if (f == null) throw new MissingFieldException("HawkNetworkManager.onServerCreated");
            if (f.FieldType != typeof(Action) && f.FieldType != typeof(Action<bool>))
                throw new InvalidOperationException("HawkNetworkManager.onServerCreated has an unknown type: " + f.FieldType);
            return f;
        }

        /// <summary>
        /// What HostTools' live cap does (it writes every maxPlayers field of the manager's type chain): sets the Steam
        /// transport's maxPlayers to <paramref name="cap"/>, reads GetMaxPlayerCount, and puts the old value back. The count read.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int CapThroughSteamField(int cap)
        {
            var m = HawkNetworkManager.DefaultInstance;
            var f = Traverse.Create(m).Field("maxPlayers");
            int old = f.GetValue<int>();
            f.SetValue(cap);
            try { return m.GetMaxPlayerCount(); }
            finally { f.SetValue(old); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int MaxPlayers() => HawkNetworkManager.DefaultInstance.GetMaxPlayerCount();

        /// <summary>True when the manager's Steam lobby is a real one (SteamP2PNetworkManager.GetLobby().Id.IsValid).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool LobbyValid()
        {
            if (!(HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is SteamP2PNetworkManager s)) return false;
            object lobby = Traverse.Create(s).Method("GetLobby").GetValue();   // by name: Lobby is Facepunch.Steamworks', not referenced
            object id = Traverse.Create(lobby).Property("Id").GetValue();
            return id != null && Traverse.Create(id).Property("IsValid").GetValue<bool>();
        }

        /// <summary>
        /// A bare LiteNetLib client with the game's key on 127.0.0.1:port. It reads the host's messages (the game's framing:
        /// a 2-byte size, the payload, the message id; id 17 is a batch of such messages after a count byte) and can answer
        /// the join check (message 0) with a version the host won't take.
        /// </summary>
        internal sealed class AuthKnock : IDisposable
        {
            private readonly NetManager _net;
            private NetPeer _peer;
            internal int Connected, Disconnected, Packets;
            internal string Reason = "";
            /// <summary>Every message id read, in order (inside batches too).</summary>
            internal readonly List<int> Ids = new List<int>();
            /// <summary>The version string in the host's reject (message 1), or null.</summary>
            internal string RejectVersion;
            internal string Error;

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal AuthKnock(int port)
            {
                var l = new EventBasedNetListener();
                l.PeerConnectedEvent += p => { Connected++; _peer = p; };
                l.PeerDisconnectedEvent += (p, info) => { Disconnected++; Reason = info.Reason.ToString(); };
                l.NetworkReceiveEvent += (p, r, d) =>
                {
                    Packets++;
                    try { Read(r.GetRemainingBytes()); }
                    catch (Exception e) { Error = e.GetType().Name + ": " + e.Message; }
                };
                _net = new NetManager(l) { AutoRecycle = true };
                _net.Start();
                _net.Connect("127.0.0.1", port, "ConnectionRequest");
            }

            internal bool Saw(int id) { lock (Ids) return Ids.Contains(id); }

            private void Read(byte[] b)
            {
                int i = 0;
                var (payload, id) = Message(b, ref i);
                if (id != 17) { Note(id, payload); return; }
                int count = payload[0], j = 1;
                for (int k = 0; k < count; k++)
                {
                    var (p2, id2) = Message(payload, ref j);
                    Note(id2, p2);
                }
            }

            private static (byte[] payload, int id) Message(byte[] b, ref int i)
            {
                int size = b[i] | (b[i + 1] << 8);
                var payload = new byte[size];
                Array.Copy(b, i + 2, payload, 0, size);
                int id = b[i + 2 + size];
                i += 3 + size;
                return (payload, id);
            }

            private void Note(int id, byte[] payload)
            {
                lock (Ids) Ids.Add(id);
                if (id == 1 && payload.Length >= 2)
                {
                    int n = payload[0] | (payload[1] << 8);
                    RejectVersion = Encoding.UTF8.GetString(payload, 2, Math.Min(n, payload.Length - 2));
                }
            }

            /// <summary>Answers the join check (message 0) as a client of another game version would: a version string and a bool.</summary>
            [MethodImpl(MethodImplOptions.NoInlining)]
            internal void AnswerWrongly(string version)
            {
                var v = Encoding.UTF8.GetBytes(version);
                var payload = new byte[2 + v.Length + 1];
                payload[0] = (byte)v.Length; payload[1] = (byte)(v.Length >> 8);
                Array.Copy(v, 0, payload, 2, v.Length);
                payload[payload.Length - 1] = 0;   // false
                var msg = new byte[2 + payload.Length + 1];
                msg[0] = (byte)payload.Length; msg[1] = (byte)(payload.Length >> 8);
                Array.Copy(payload, 0, msg, 2, payload.Length);
                msg[msg.Length - 1] = 0;   // message id 0: the authenticator's
                _peer.Send(msg, DeliveryMethod.ReliableUnordered);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            internal void Poll() => _net.PollEvents();

            [MethodImpl(MethodImplOptions.NoInlining)]
            public void Dispose() => _net.Stop();
        }
    }
}
