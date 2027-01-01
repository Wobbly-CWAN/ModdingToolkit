using System;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The game mode switch between PCs, on the cwan.moddingtoolkit.gamemode channel. The host sends the state on a change, to
    /// each PC that joins, at every world it loads and every 10 s; during a mode and shortly after, it also sends the cheats
    /// values again, for older toolkits. A joined PC takes the host's state as its own. Main thread only.
    /// </summary>
    internal static class GameModeNet
    {
        internal const string ChannelName = "cwan.moddingtoolkit.gamemode";

        private static ModChannel channel;
        // The host's own count of changes; never reset while the game runs. A joined PC's count is in Heard.
        private static uint counter;
        private static readonly GameModeRepeats Repeats = new GameModeRepeats();
        private static readonly GameModeHeard Heard = new GameModeHeard();
        private static bool warnedBad;

        // KitProbe only: the next sends of the cheats values that are left out.
        internal static int SkipCheats;

        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[gamemode] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            channel = NetFeature.Channel(plugin, ChannelName);
            channel.MaxMessageSize = ModChannel.MaxPayload;
            channel.Received += OnReceived;
            channel.PeerJoined += OnPeerJoined;
        }

        private static bool CanSend() => channel != null && NetFeature.IsAuthority() && NetFeature.InSession() && !NetFeature.IsOffline();

        private static bool InWorld() => ModWorld.Kind != WorldKind.None && !WorldEvents.Unloading;

        /// <summary>The state changed on this PC: the host tells the others, a joined PC closes the gifts that wait.</summary>
        internal static void Changed(ModGameModeInfo previous, ModGameModeInfo next)
        {
            if (NetFeature.IsOnlineClient())
            {
                if (previous == null && next != null) MoneyNet.CloseForMode(next.Owner);
                return;
            }
            if (previous == null && next == null) return;
            counter++;
            float now = Time.realtimeSinceStartup;
            if (next != null) Repeats.Started(now); else Repeats.Ended(now);
            if (!InWorld()) return;
            Send(now);
            ResendCheats();
        }

        private static void Send(float now)
        {
            Repeats.MessageSent(now);
            if (CanSend()) channel.SendToClients(GameModeWire.Write(counter, GameModeFeature.State));
        }

        private static void ResendCheats()
        {
            if (SkipCheats > 0) { SkipCheats--; return; }
            WorldFeature.ResendCheats();
        }

        private static void OnPeerJoined(ModPeer peer)
        {
            if (peer == null || peer.IsHost || !CanSend() || !InWorld()) return;
            channel.SendTo(peer, GameModeWire.Write(counter, GameModeFeature.State));
        }

        /// <summary>Four times a second, from GameModeFeature.Tick.</summary>
        internal static void Tick()
        {
            if (channel == null || NetFeature.IsOnlineClient() || !InWorld()) return;
            float now = Time.realtimeSinceStartup;
            if (Repeats.CheatsDue(now)) ResendCheats();
            if (Repeats.MessageDue(now)) Send(now);
        }

        /// <summary>A world unload, before the state is cleared.</summary>
        internal static void Unloading(bool wasRunning)
        {
            // The "over" is a change too; it goes with the next world.
            if (wasRunning && !NetFeature.IsOnlineClient()) counter++;
            Repeats.Unloaded();
        }

        /// <summary>After the Loaded handlers of a world.</summary>
        internal static void WorldLoaded()
        {
            if (channel == null) return;
            if (NetFeature.IsOnlineClient()) { ApplyHeard(); return; }
            float now = Time.realtimeSinceStartup;
            Send(now);
            if (Repeats.Loaded(now)) ResendCheats();
        }

        internal static void SessionChanged() => Heard.Forget();

        private static void OnReceived(ModPeer from, byte[] data)
        {
            if (from == null || !from.IsHost || !NetFeature.IsOnlineClient()) return;
            if (!GameModeWire.TryRead(data, out var message))
            {
                if (!warnedBad) { warnedBad = true; Warn("a message about game modes from the host couldn't be read (logged once); update ModdingToolkit on both PCs"); }
                return;
            }
            if (Heard.Take(message) && InWorld()) ApplyHeard();
        }

        private static void ApplyHeard()
        {
            if (Heard.Last == null) return;
            var next = GameModeWire.ToState(Heard.Last, NameOf);
            if (!GameModeWire.Same(GameModeFeature.State, next)) GameModeFeature.ApplyFromHost(next);
        }

        private static string NameOf(string guid)
        {
            try { return PluginTable.TryGet(guid, out var info) ? info.Metadata.Name : null; }
            catch { return null; }
        }
    }
}
