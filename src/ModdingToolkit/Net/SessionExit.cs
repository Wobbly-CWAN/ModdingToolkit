using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>May gain values.</summary>
    public enum ModDisconnectResult { Done = 0, AlreadyLeaving, NotAuthority, ThisMachine, NoPlayer, Unavailable, Failed }

    /// <summary>What a mod's <see cref="ModPlayer.Disconnect"/> started, for <see cref="Net.Disconnecting"/>. May gain members.</summary>
    public sealed class ModDisconnecting
    {
        internal ModDisconnecting(ModPlayer player, PluginBase mod, string message, bool onlyThisPlayer)
        { Player = player; Mod = mod; Message = message; OnlyThisPlayer = onlyThisPlayer; }
        /// <summary>Who leaves. Its Name and ids stay readable after it has gone.</summary>
        public ModPlayer Player { get; }
        /// <summary>The mod that called Disconnect.</summary>
        public PluginBase Mod { get; }
        /// <summary>The message the mod asked to show first (trimmed), or null.</summary>
        public string Message { get; }
        /// <summary>True when only this split-screen guest leaves, false when the player's whole PC does.</summary>
        public bool OnlyThisPlayer { get; }
    }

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
            internal float At;                   // real time (realtimeSinceStartup)
            internal float Asked, AskedGame;     // when it was asked for: real time and unscaledTime
            internal float LastTick, LongestGap; // the updates since then, for the line about a late leave
            internal int Ticks;
        }

        private static readonly List<Leaving> Pending = new List<Leaving>();
        private static bool available, nullModWarned;

        internal static event Action<ModDisconnecting> Started;
        private static void RaiseStarted(Leaving l, PluginBase mod, string message)
        {
            var e = new ModDisconnecting(l.Player, mod, string.IsNullOrWhiteSpace(message) ? null : message.Trim(), l.Guest);
            Callbacks.Guard(null, "Net.Disconnecting", () => Started?.Invoke(e));
        }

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
                // Unknown owner: its ConnectionId is 0, and kicking by that would take the first client's PC out.
                if (!player.HasConnection) return ModDisconnectResult.NoPlayer;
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
                        leaving.Asked = leaving.LastTick = Time.realtimeSinceStartup;
                        leaving.AskedGame = GameClock();
                        leaving.At = leaving.Asked + MessageSeconds;
                        Pending.Add(leaving);
                        RaiseStarted(leaving, mod, message);
                        return ModDisconnectResult.Done;
                    }
                }
                var result = Leave(leaving);
                if (result == ModDisconnectResult.Done) RaiseStarted(leaving, mod, message);
                return result;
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
            float now = Time.realtimeSinceStartup;
            foreach (var l in Pending.ToArray())
            {
                l.Ticks++;
                l.LongestGap = Math.Max(l.LongestGap, now - l.LastTick);
                l.LastTick = now;
                if (now < l.At) continue;
                Pending.Remove(l);
                if (!Net.IsAuthority) continue;
                try
                {
                    var result = Leave(l);
                    if (result == ModDisconnectResult.Done && now - l.At > 1f) LogLate(l, now);   // not for one who had gone already
                    if (result == ModDisconnectResult.Failed) Warn("disconnecting " + l.Player.Name + " failed");
                }
                catch (Exception e) { Warn("disconnecting a player failed: " + e); }
            }
        }

        // Only for the late line. Nothing waits on this clock.
        private static float GameClock() => Time.unscaledTime;

        // Few updates with a long gap means this PC froze; a game clock well under the real one means unscaledTime fell behind.
        // The name was read when the player was found, so it's there even if the player has gone.
        private static void LogLate(Leaving l, float now)
        {
            string S(float v) => v.ToString("0.0", CultureInfo.InvariantCulture) + " s";
            Log($"{l.Player.Name} left after {S(now - l.Asked)} instead of {MessageSeconds.ToString("0", CultureInfo.InvariantCulture)} s: this PC was busy "
                + $"({l.Ticks} updates, longest gap {S(l.LongestGap)}; game clock {S(GameClock() - l.AskedGame)})");
        }
    }
}
