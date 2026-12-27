using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Everything in the network feature that touches a game type. Only public game members are used; reflection
    /// only picks the send overload the running game has. Signatures use primitives and object only, so NetFeature loads even when a game
    /// build lacks these types (each call fails on its own, inside a try).
    /// </summary>
    internal static class GameNet
    {
        /// <summary>The custom Hawk message id of the mod channel. The game uses up to 112 (103 is declared but unused).</summary>
        internal const byte MessageId = 227;

        internal struct State { internal bool Exists, Connected, Server, Offline; }

        /// <summary>What the toolkit reads from a PlayerController. HasNetworkId is false until the game has given the
        /// controller its network object (and on any failure); 0 is a real network id, so it can't be the marker.</summary>
        internal struct PlayerData
        {
            internal object Controller; internal bool HasNetworkId; internal uint NetworkId; internal bool IsLocal;
            internal int LocalPlayerId; internal uint ConnectionId; internal string Name;
            internal bool HasConnection;   // the owner was read: without it ConnectionId is 0, which is also the first client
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

        /// <summary>This machine hosts and someone on another PC is connected, greeted or not. Creates no manager.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool HasGuests()
        {
            if (!HawkNetworkManager.InstanceExists) return false;
            var m = HawkNetworkManager.DefaultInstance;
            return m != null && m.IsConnected() && m.IsServer() && m.HasPlayersConnected();
        }

        /// <summary>
        /// Receives toolkit messages through a prefix on HawkNetworkManager.OnReadMessage, the method that raises the game's
        /// message event, and hooks the connection events. The event itself can't be used on Game Pass: its delegate has an
        /// ArraySegment parameter, which Il2CppInterop can't convert. The same prefix runs on both editions.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Subscribe()
        {
            var read = AccessTools.DeclaredMethod(typeof(HawkNetworkManager), "OnReadMessage", new[] { typeof(HawkConnection), typeof(int), typeof(GameBytes) })
                       ?? throw new MissingMethodException(nameof(HawkNetworkManager), "OnReadMessage(HawkConnection, int, ArraySegment<byte>)");
            new Harmony(ModdingToolkitPlugin.PluginGuid + ".net").Patch(read, prefix: new HarmonyMethod(typeof(GameNet), nameof(ReadMessagePrefix)));
            WobblyNetworkManager.onServerPlayerConnected += GameDelegate.Of<GameActionHawk>((Action<HawkConnection>)OnPlayerAccepted);
            WobblyNetworkManager.onServerPlayerDisconnected += GameDelegate.Of<GameActionHawk>((Action<HawkConnection>)OnPlayerLeft);
            WobblyNetworkManager.onClientConnected += GameDelegate.Of<GameAction>((Action)OnClientConnected);
            WobblyNetworkManager.onClientDisconnected += GameDelegate.Of<GameAction>((Action)OnDisconnected);
            WobblyNetworkManager.onServerDisconnected += GameDelegate.Of<GameAction>((Action)OnDisconnected);
        }

        /// <summary>
        /// Before the game reads a message: the toolkit's own (id 227) from another machine, on a manager the game wired up (it
        /// raises its message event only on those), is copied and handed to the network feature. The same filter the event
        /// subscription had: the game raises the event for every id over 100 once the sender isn't null. Never skips the
        /// original and never throws, so the game and other listeners still see every message.
        /// </summary>
        private static void ReadMessagePrefix(HawkNetworkManager __instance, HawkConnection sender, int messageid, GameBytes data)
        {
            if (messageid != MessageId) return;
            try
            {
                if (sender == null || sender.Me || data.Array == null || __instance == null || __instance.onMessageRecieved == null) return;
                // The game's buffer is reused, so copy at once.
                var copy = GameTypes.Copy(data);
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
            if (!sendChecked)
            {
                // 1.0 and later send to one connection; 0.9.6.5 only has the params HawkConnection[] overload.
                var t = typeof(HawkNetworkManager);
                var seg = typeof(GameBytes);
                sendOne = t.GetMethod("HawkSendMessage", new[] { typeof(HawkDeliveryMethod), typeof(byte), seg, typeof(HawkConnection) }) != null;
                if (!sendOne) sendMany = t.GetMethod("HawkSendMessage", new[] { typeof(HawkDeliveryMethod), typeof(byte), seg, typeof(HawkConnection[]) });
                sendChecked = true;
                if (!sendOne && sendMany == null) throw new MissingMethodException(nameof(HawkNetworkManager), "HawkSendMessage(HawkDeliveryMethod, byte, ArraySegment<byte>, HawkConnection)");
            }
            var payload = GameTypes.Bytes(buffer, 0, buffer.Length);
            if (sendOne) SendOne(m, payload, target);
            else sendMany.Invoke(m, new object[] { HawkDeliveryMethod.Reliable, MessageId, payload, new[] { target } });
            return true;
        }

        private static bool sendChecked, sendOne;
        private static System.Reflection.MethodInfo sendMany;

        // Its own method: on a game without this overload only this method fails to compile, and it's never called there.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SendOne(HawkNetworkManager m, GameBytes payload, HawkConnection target)
        {
            m.HawkSendMessage(HawkDeliveryMethod.Reliable, MessageId, payload, target);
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

        /// <summary>
        /// Reads a PlayerController (passed as object). Never throws: on any failure, including a game build without
        /// these members, it returns a record with HasNetworkId false. The game access is in DescribeGame, so a JIT
        /// failure there surfaces here, inside the try.
        /// </summary>
        internal static PlayerData Describe(object controller)
        {
            try { return DescribeGame(controller); }
            catch (Exception) { return new PlayerData { Controller = controller }; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlayerData DescribeGame(object controller)
        {
            var pc = (PlayerController)controller;
            var d = new PlayerData { Controller = pc, IsLocal = pc.IsLocal(), LocalPlayerId = pc.GetLocalPlayerid(), Name = pc.GetPlayerName() };
            var no = pc.networkObject; // set once the game has spawned the controller on the network, null again on destroy
            if (no == null) return d;
            // Assigned by the server and the same on every machine; it never changes for this object.
            d.HasNetworkId = true; d.NetworkId = no.GetNetworkID();
            // Only the server knows the owner: clients build spawned objects without one, so it's 0 there.
            var owner = no.IsServer() ? no.GetOwner() : null;
            d.HasConnection = owner != null && !owner.Me;
            d.ConnectionId = owner != null ? Id(owner) : 0;
            return d;
        }

        /// <summary>The PlayerController in the game's player list with that network id, or null.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object FindController(uint networkId)
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var list = UnitySingleton<GameInstance>.Instance.GetPlayerControllers();
            for (int i = 0; i < list.Count; i++)
            {
                var pc = list[i];
                if (pc != null && pc.networkObject != null && pc.networkObject.GetNetworkID() == networkId) return pc;
            }
            return null;
        }

        /// <summary>
        /// True when the game's active scene is the main menu. The active scene changes when a single-scene load
        /// completes, so it still reads as the world while the menu is loading. False without a GameInstance.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool InMainMenu() =>
            WorldEvents.ActiveLoadScene() == LoadScene.MainMenu;   // with the 1.0.0.3/0.9.6.5 main-menu fix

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
