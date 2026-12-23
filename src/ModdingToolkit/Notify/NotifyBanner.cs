using System;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The game's own banner (top left, about 3 s, queued), which machines without the toolkit show too: to this PC through
    /// NotificationManager.QueuePrompt, to everyone through ServerQueuePrompt, to one machine by sending the same prompt RPC
    /// to that connection only.
    /// </summary>
    internal static class NotifyBanner
    {
        private const int MaxChars = 200;
        private const string Handler = "ClientRecievePrompt";   // the game's spelling

        private static bool on, offLogged, numberLogged, failedLogged;
        private static Component manager;

        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[notify] " + s);

        internal static void Init()
        {
            Probe();
            on = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Probe()
        {
            if (AccessTools.Method(typeof(NotificationManager), "QueuePrompt") == null) throw new MissingMethodException("NotificationManager", "QueuePrompt");
            if (AccessTools.Method(typeof(NotificationManager), "ServerQueuePrompt") == null) throw new MissingMethodException("NotificationManager", "ServerQueuePrompt");
        }

        internal static ModSendResult Banner(PluginBase mod, ModPlayer player, string text)
        {
            try
            {
                if (!Usable(mod, ref text)) return ModSendResult.Failed;
                if (player == null || !player.IsValid) return ModSendResult.NoPeer;
                if (!player.IsLocal && !Net.IsAuthority) return ModSendResult.NotAuthority;
                var nm = Manager();
                if (nm == null || !Networked(nm)) return ModSendResult.NoSession;
                if (player.IsLocal) { Queue(nm, text); return ModSendResult.RanHere; }
                int no = RpcHook.NumberOf(nm, Handler);
                if (no < 0)
                {
                    if (!numberLogged) { numberLogged = true; Warn("the banner's RPC wasn't found, so it can't go to one machine"); }
                    return ModSendResult.Failed;
                }
                return RpcHook.SendTo(nm, (byte)no, player.ConnectionId, new object[] { text }) ? ModSendResult.Queued : ModSendResult.Failed;
            }
            catch (Exception e) { return Failed(e); }
        }

        internal static ModSendResult BannerToAll(PluginBase mod, string text)
        {
            try
            {
                if (!Usable(mod, ref text)) return ModSendResult.Failed;
                if (Net.IsOnlineClient) return ModSendResult.NotAuthority;
                var nm = Manager();
                if (nm == null || !Networked(nm)) return ModSendResult.NoSession;
                if (Net.IsOffline) { Queue(nm, text); return ModSendResult.RanHere; }
                if (!Net.IsAuthority) return ModSendResult.NoSession;
                QueueForAll(nm, text);
                return ModSendResult.Queued;
            }
            catch (Exception e) { return Failed(e); }
        }

        // Main thread, a mod, a feature that's on and some text, cut to length.
        private static bool Usable(PluginBase mod, ref string text)
        {
            if (!NetFeature.OnMain || mod == null || string.IsNullOrWhiteSpace(text)) return false;
            if (!on)
            {
                if (!offLogged) { offLogged = true; Warn("banners are off on this game version"); }
                return false;
            }
            if (text.Length > MaxChars) text = text.Substring(0, char.IsHighSurrogate(text[MaxChars - 1]) ? MaxChars - 1 : MaxChars);
            return true;
        }

        private static ModSendResult Failed(Exception e)
        {
            if (!failedLogged) { failedLogged = true; Warn("a banner couldn't be shown (later failures aren't logged): " + e); }
            return ModSendResult.Failed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Component Manager()
        {
            if (manager == null) manager = UnityEngine.Object.FindObjectOfType<NotificationManager>();
            return manager;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Networked(Component nm) => ((NotificationManager)nm).networkObject != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Queue(Component nm, string text) => ((NotificationManager)nm).QueuePrompt(text);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void QueueForAll(Component nm, string text) => ((NotificationManager)nm).ServerQueuePrompt(text);
    }
}
