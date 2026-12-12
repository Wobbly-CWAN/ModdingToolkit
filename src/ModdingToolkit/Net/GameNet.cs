using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HawkNetworking;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Everything in the network feature that touches a game type. Only public game members are used, so no
    /// reflection is needed. Signatures use primitives and object only, so NetFeature loads even when a game
    /// build lacks these types (each call fails on its own, inside a try).
    /// </summary>
    internal static class GameNet
    {
        /// <summary>The custom Hawk message id of the mod channel. The game uses up to 112 (103 is declared but unused).</summary>
        internal const byte MessageId = 227;

        internal struct State { internal bool Exists, Connected, Server, Offline; }

        internal struct PlayerData
        {
            internal object Controller; internal bool IsLocal; internal int LocalPlayerId; internal uint ConnectionId; internal string Name;
        }

        /// <summary>Touches every game type the feature uses, so a missing one throws here, at start.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Probe()
        {
            _ = HawkNetworkManager.InstanceExists;
            _ = WobblyNetworkManager.InstanceExists;
            _ = UnitySingleton<GameInstance>.InstanceExists;
        }

        /// <summary>Reads the manager's state without ever creating the manager.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static State ReadState()
        {
            var s = new State();
            if (!HawkNetworkManager.InstanceExists) return s;
            var m = HawkNetworkManager.DefaultInstance;
            if (m == null) return s;
            s.Exists = true;
            s.Connected = m.IsConnected();
            s.Server = m.IsServer();
            s.Offline = m.IsOffline();
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Subscribe()
        {
            WobblyNetworkManager.onMessageRecieved += OnMessage;
            WobblyNetworkManager.onServerPlayerConnected += OnPlayerAccepted;
            WobblyNetworkManager.onServerPlayerDisconnected += OnPlayerLeft;
            WobblyNetworkManager.onClientConnected += OnClientConnected;
            WobblyNetworkManager.onClientDisconnected += OnDisconnected;
            WobblyNetworkManager.onServerDisconnected += OnDisconnected;
        }

        private static void OnMessage(HawkConnection sender, int messageid, ArraySegment<byte> data)
        {
            if (messageid != MessageId || sender == null || sender.Me || data.Array == null) return;
            try
            {
                // The game's buffer is reused, so copy at once.
                var copy = new byte[data.Count];
                Buffer.BlockCopy(data.Array, data.Offset, copy, 0, data.Count);
                NetFeature.OnPacket(Id(sender), sender.IsHost, sender.Name, copy);
            }
            catch (Exception e) { NetFeature.LogError("receive failed: " + e); }
        }

        private static void OnPlayerAccepted(HawkConnection c)
        {
            try { if (c != null) NetFeature.OnPeerAccepted(Id(c), c.Name, c.Me); }
            catch (Exception e) { NetFeature.LogError("peer accepted handler failed: " + e); }
        }

        private static void OnPlayerLeft(HawkConnection c)
        {
            try { if (c != null) NetFeature.OnPeerGone(Id(c)); }
            catch (Exception e) { NetFeature.LogError("peer left handler failed: " + e); }
        }

        private static void OnClientConnected() { try { NetFeature.OnClientConnected(); } catch (Exception e) { NetFeature.LogError("connect handler failed: " + e); } }
        private static void OnDisconnected() { try { NetFeature.OnDisconnected(); } catch (Exception e) { NetFeature.LogError("disconnect handler failed: " + e); } }

        private static uint Id(HawkConnection c) => unchecked((uint)c.Id);

        /// <summary>Sends a reliable toolkit message to one remote connection (never Me: that would loop back).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Send(uint connectionId, byte[] buffer)
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            if (m == null || !m.IsConnected() || m.IsOffline()) return false;
            HawkConnection target = null;
            if (m.IsServer())
            {
                var players = m.GetPlayers();
                for (int i = 0; i < players.Count; i++)
                    if (players[i] != null && !players[i].Me && Id(players[i]) == connectionId) { target = players[i]; break; }
            }
            else
            {
                var host = m.GetHost();
                if (host != null && Id(host) == connectionId) target = host;
            }
            if (target == null) return false;
            m.HawkSendMessage(HawkDeliveryMethod.Reliable, MessageId, new ArraySegment<byte>(buffer, 0, buffer.Length), target);
            return true;
        }

        /// <summary>True while a remote connection with that id is still in the manager's player list (authority only).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool HasRemote(uint connectionId)
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            if (m == null) return false;
            var players = m.GetPlayers();
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && !players[i].Me && Id(players[i]) == connectionId) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string HostName()
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            return m?.GetHost()?.Name;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<PlayerData> ReadPlayers(bool localOnly)
        {
            var result = new List<PlayerData>();
            if (!UnitySingleton<GameInstance>.InstanceExists) return result;
            var list = UnitySingleton<GameInstance>.Instance.GetPlayerControllers();
            for (int i = 0; i < list.Count; i++)
            {
                var pc = list[i];
                if (pc == null) continue;
                var d = Describe(pc);
                if (localOnly && !d.IsLocal) continue;
                result.Add(d);
            }
            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static PlayerData Describe(object controller)
        {
            var pc = (PlayerController)controller;
            var d = new PlayerData { Controller = pc, IsLocal = pc.IsLocal(), LocalPlayerId = pc.GetLocalPlayerid(), Name = pc.GetPlayerName() };
            var owner = pc.networkObject != null ? pc.networkObject.GetOwner() : null;
            d.ConnectionId = owner != null ? Id(owner) : 0;
            return d;
        }

        /// <summary>Position of a local controller among the local players, ordered by the game's local player id; -1 if not local.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int LocalIndexOf(object controller)
        {
            var pc = (PlayerController)controller;
            if (!pc.IsLocal()) return -1;
            int index = 0, mine = pc.GetLocalPlayerid();
            var list = UnitySingleton<GameInstance>.InstanceExists ? UnitySingleton<GameInstance>.Instance.GetPlayerControllers() : null;
            if (list == null) return 0;
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i];
                if (o == null || o == pc || !o.IsLocal()) continue;
                if (o.GetLocalPlayerid() < mine) index++;
            }
            return index;
        }
    }
}
