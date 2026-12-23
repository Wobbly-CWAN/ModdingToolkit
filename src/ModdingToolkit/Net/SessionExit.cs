using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>May gain values.</summary>
    public enum ModDisconnectResult { Done = 0, AlreadyLeaving, NotAuthority, ThisMachine, NoPlayer, Unavailable, Failed }

    /// <summary>
    /// Sending a player's PC (or a split-screen guest) out of the session, on the host. A message shows as the game's banner
    /// first, and they leave a few seconds later.
    /// </summary>
    internal static class SessionExit
    {
        private const float MessageSeconds = 4f;

        private sealed class Leaving
        {
            internal ModPlayer Player;
            internal uint ConnectionId, NetworkId;
            internal bool Guest;
            internal string Mod;
            internal float At;
        }

        private static readonly List<Leaving> Pending = new List<Leaving>();
        private static bool available, nullModWarned;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[session] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[session] " + s);

        internal static void Init()
        {
            Probe();
            NetFeature.SessionChanged += Pending.Clear;
            available = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Probe()
        {
            if (AccessTools.Method(typeof(WobblyNetworkManager), "KickPlayer") == null)
                throw new MissingMethodException("WobblyNetworkManager", "KickPlayer");
        }

        internal static ModDisconnectResult Disconnect(ModPlayer player, PluginBase mod, string message, bool onlyThisPlayer)
        {
            try
            {
                if (!NetFeature.OnMain) return ModDisconnectResult.Failed;
                if (!Net.IsAuthority || Net.IsOffline) return ModDisconnectResult.NotAuthority;
                if (mod == null)
                {
                    if (!nullModWarned) { nullModWarned = true; Warn("Disconnect was called without a mod"); }
                    return ModDisconnectResult.Failed;
                }
                if (player == null || !player.IsValid) return ModDisconnectResult.NoPlayer;
                if (player.IsLocal) return ModDisconnectResult.ThisMachine;
                if (!available) return ModDisconnectResult.Unavailable;

                var leaving = new Leaving
                {
                    Player = player, ConnectionId = player.ConnectionId, NetworkId = player.NetworkId,
                    Guest = onlyThisPlayer && player.LocalPlayerId > 0, Mod = Callbacks.Name(mod),
                };
                if (leaving.Guest)
                {
                    if (!SessionExitGame.CanDropGuest()) return ModDisconnectResult.Unavailable;
                    if (Pending.Exists(l => l.Guest && l.NetworkId == leaving.NetworkId)) return ModDisconnectResult.AlreadyLeaving;
                }
                else if (Pending.Exists(l => !l.Guest && l.ConnectionId == leaving.ConnectionId)) return ModDisconnectResult.AlreadyLeaving;

                if (!string.IsNullOrWhiteSpace(message))
                {
                    var shown = ModNotify.Banner(mod, player, message.Trim());
                    if (shown == ModSendResult.RanHere || shown == ModSendResult.Queued)
                    {
                        leaving.At = Time.unscaledTime + MessageSeconds;
                        Pending.Add(leaving);
                        return ModDisconnectResult.Done;
                    }
                }
                return Leave(leaving);
            }
            catch (Exception e)
            {
                Warn("disconnecting a player failed: " + e);
                return ModDisconnectResult.Failed;
            }
        }

        private static ModDisconnectResult Leave(Leaving l)
        {
            var connection = RpcHook.Connection(l.ConnectionId);
            if (connection == null) return ModDisconnectResult.NoPlayer;
            if (l.Guest)
            {
                if (!l.Player.IsValid) return ModDisconnectResult.NoPlayer;
                if (!SessionExitGame.DropGuest(l.Player.GameController, connection)) return ModDisconnectResult.Failed;
                Log(l.Player.Name + " leaves the session (" + l.Mod + ") (only this guest)");
            }
            else
            {
                var name = l.Player.Name;
                if (!SessionExitGame.Kick(connection)) return ModDisconnectResult.Failed;
                Log(name + "'s PC leaves the session (" + l.Mod + ")");
            }
            return ModDisconnectResult.Done;
        }

        internal static void Tick()
        {
            if (Pending.Count == 0) return;
            float now = Time.unscaledTime;
            foreach (var l in Pending.ToArray())
            {
                if (now < l.At) continue;
                Pending.Remove(l);
                if (!Net.IsAuthority) continue;
                try
                {
                    var result = Leave(l);
                    if (result == ModDisconnectResult.Failed) Warn("disconnecting " + l.Player.Name + " failed");
                }
                catch (Exception e) { Warn("disconnecting a player failed: " + e); }
            }
        }
    }
}
