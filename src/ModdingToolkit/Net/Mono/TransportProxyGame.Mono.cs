// Steam build: the game half of TransportProxy. Net/Il2Cpp/TransportProxyGame.Il2Cpp.cs has the same members and refuses
// (Game Pass needs an injected GameCoreNetworkManager subclass: a later phase).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;

// Steam-only file (the Game Pass build compiles Net/Il2Cpp/TransportProxyGame.Il2Cpp.cs instead): the private game members
// here are real members, so looking them up by name works.
#pragma warning disable CWAN006

namespace ModdingToolkit
{
    /// <summary>
    /// Puts <see cref="CwanNetworkManager"/> in the game's HawkNetworkManager.HawkNetworkManagerType before the game makes its
    /// manager, binds the calls that skip the Steam transport's code (<see cref="HawkBase"/>) and patches the three Steam-layer
    /// places that would otherwise reach Steam state during a direct-IP game.
    /// </summary>
    internal static class TransportProxyGame
    {
        private const string HarmonyId = ModdingToolkitPlugin.PluginGuid + ".netproxy";

        private static FieldInfo wobblyPort, wobblyIp;

        /// <summary>SteamP2PNetworkManager.maxPlayers: the cap its GetMaxPlayerCount returns. Direct mode hosts with it too.</summary>
        internal static AccessTools.FieldRef<SteamP2PNetworkManager, int> SteamMaxPlayers;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Install()
        {
            var flavour = GameInfo.Flavour;
            if (flavour == BuildFlavour.Eos)
                return "the Crossplay exe (Wobbly Life_EOS.exe) keeps the game's own network manager for now; the toolkit's runs on the Steam exe (Wobbly Life.exe) only";
            if (flavour != BuildFlavour.Steam) return "this game wasn't recognised as the Steam exe (Wobbly Life.exe), the only one the toolkit's network manager runs on for now";
            if (typeof(SteamP2PNetworkManager).BaseType != typeof(HawkNetworkManager))
                return "this game's Steam transport isn't the Steam exe's (it sits on another transport)";
            if (HawkNetworkManager.InstanceExists)
                return "too late: the game made its network manager (" + HawkNetworkManager.DefaultInstance.GetType().Name + ") before the toolkit started";
            var now = HawkNetworkManager.HawkNetworkManagerType;
            if (now != typeof(SteamP2PNetworkManager))
                return "the game's network manager type is " + (now?.Name ?? "null") + ", not SteamP2PNetworkManager (another mod changed it?)";

            string missing = HawkBase.Bind() ?? Overridden();
            if (missing != null) return "this game has no " + missing;
            if (AccessTools.DeclaredField(typeof(SteamP2PNetworkManager), "maxPlayers")?.FieldType != typeof(int))
                return "this game has no int SteamP2PNetworkManager.maxPlayers";
            SteamMaxPlayers = AccessTools.FieldRefAccess<SteamP2PNetworkManager, int>("maxPlayers");
            var wobbly = typeof(WobblyNetworkManager);
            wobblyPort = AccessTools.Field(wobbly, "port");
            wobblyIp = AccessTools.Field(wobbly, "ipAddress");
            if (wobblyPort == null || wobblyIp == null) return "this game has no WobblyNetworkManager.port or .ipAddress";

            var steamWobbly = AccessTools.TypeByName("WobblyNetworkManagerSteam");
            var joinLobby = steamWobbly != null ? AccessTools.DeclaredMethod(steamWobbly, "JoinLobby") : null;
            var presence = AccessTools.DeclaredMethod(typeof(RichPresenceManager), "OnConnectToServer");
            var lobbyData = AccessTools.DeclaredMethod(typeof(SteamP2PNetworkManager), "OnLobbyDataChanged");
            if (joinLobby == null) return "this game has no WobblyNetworkManagerSteam.JoinLobby (the Steam invite's join)";
            if (presence == null) return "this game has no RichPresenceManager.OnConnectToServer";
            if (lobbyData == null) return "this game has no SteamP2PNetworkManager.OnLobbyDataChanged";

            var h = new Harmony(HarmonyId);
            h.Patch(joinLobby, prefix: new HarmonyMethod(typeof(TransportProxyGame), nameof(JoinLobbyPrefix)));
            h.Patch(presence, prefix: new HarmonyMethod(typeof(TransportProxyGame), nameof(RichPresencePrefix)));
            h.Patch(lobbyData, prefix: new HarmonyMethod(typeof(TransportProxyGame), nameof(LobbyDataPrefix)));
            SetType();
            return null;
        }

        /// <summary>Its own method: typeof(CwanNetworkManager) loads the class, which only the Steam exe can load.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetType() => HawkNetworkManager.HawkNetworkManagerType = typeof(CwanNetworkManager);

        /// <summary>
        /// Every method CwanNetworkManager overrides must be one the Steam transport has (else the override is a method of its
        /// own the game never calls, and its base call can't bind). The first missing one, or null.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Overridden()
        {
            foreach (var m in typeof(CwanNetworkManager).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                // A C# override is virtual without NewSlot; when its base definition is the class itself, it overrides nothing
                // in this game and the game never calls it. (Interface implementations are NewSlot.)
                if (m.IsVirtual && (m.Attributes & MethodAttributes.NewSlot) == 0 && m.GetBaseDefinition().DeclaringType == typeof(CwanNetworkManager))
                    return "SteamP2PNetworkManager." + m.Name + " (or it isn't virtual there)";
            }
            return null;
        }

        internal static bool IsOurs() => HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is CwanNetworkManager;

        internal static TransportProxy.Mode CurrentMode()
            => HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is CwanNetworkManager c ? c.Mode : TransportProxy.Mode.Native;

        internal static string SetMode(TransportProxy.Mode mode, string why)
        {
            if (!HawkNetworkManager.InstanceExists) return "the game's network manager doesn't exist yet";
            if (!(HawkNetworkManager.DefaultInstance is CwanNetworkManager c))
                return "the game's network manager is " + HawkNetworkManager.DefaultInstance.GetType().Name + ", not the toolkit's";
            return c.TrySetMode(mode, why);
        }

        /// <summary>For the self-test and the log: the manager and its counters, as "key=value" words.</summary>
        internal static string Describe()
        {
            if (!HawkNetworkManager.InstanceExists) return "type=none";
            var m = HawkNetworkManager.DefaultInstance;
            int objects = -1;
            try { objects = m.GetNetworkObjects().Count; } catch { }
            string s = $"type={m.GetType().Name} connected={m.IsConnected()} server={m.IsServer()} offline={m.IsOffline()} objects={objects}";
            if (m is CwanNetworkManager c)
                s += $" mode={c.Mode} servers={c.ServersCreated} connects={c.PlayersConnected} disconnects={c.PlayersDisconnected} changes={c.ModeChanges}"
                   + $" port={c.DirectPort} peers={c.DirectPeers} sent={c.DirectPacketsSent} wrongsends={c.WrongConnectionSends} bindfails={c.DirectBindFailures} pending={c.NativePending}";
            return s;
        }

        /// <summary>For the self-test: what the Steam-invite prefix does (the invite's own flow loads menus and joins a lobby).</summary>
        internal static string InviteForTest()
        {
            if (!(HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is CwanNetworkManager c)) return "not the toolkit's manager";
            c.NativeForInvite();
            return null;
        }

        /// <summary>For the self-test: true when the Steam invite's join carries this feature's prefix.</summary>
        internal static bool InvitePatched()
        {
            var t = AccessTools.TypeByName("WobblyNetworkManagerSteam");
            var m = t != null ? AccessTools.DeclaredMethod(t, "JoinLobby") : null;
            var info = m != null ? Harmony.GetPatchInfo(m) : null;
            if (info == null) return false;
            foreach (var p in info.Prefixes) if (p.owner == HarmonyId) return true;
            return false;
        }

        /// <summary>WobblyNetworkManager's port (its SetPort), for a direct-IP host or join; 0 when unset.</summary>
        internal static int Port()
        {
            try { return WobblyNetworkManager.InstanceExists ? Convert.ToInt32(wobblyPort.GetValue(WobblyNetworkManager.Instance)) : 0; }
            catch { return 0; }
        }

        /// <summary>WobblyNetworkManager's address (its SetIpAddress), for a direct-IP join.</summary>
        internal static string Ip()
        {
            try { return WobblyNetworkManager.InstanceExists ? wobblyIp.GetValue(WobblyNetworkManager.Instance) as string : null; }
            catch { return null; }
        }

        // ================================================================== patches

        /// <summary>
        /// A Steam invite's join (WobblyNetworkManagerSteam.JoinLobby, after the invite has loaded the main menu) needs Steam
        /// lobbies. From the menu the manager goes back to native mode at once; from a direct-IP game the join's own
        /// Disconnect ends that game first and the manager goes native right after it (CwanNetworkManager.Disconnect).
        /// </summary>
        private static void JoinLobbyPrefix()
        {
            try
            {
                if (!(HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is CwanNetworkManager c) || c.Mode != TransportProxy.Mode.Direct) return;
                c.NativeForInvite();
            }
            catch (Exception e) { TransportProxy.LogError("the Steam invite's switch to Steam lobbies failed: " + e); }
        }

        /// <summary>RichPresenceManager's connect handler reads the Steam lobby (group "0" over direct IP): skipped in direct mode.</summary>
        private static bool RichPresencePrefix()
            => !(HawkNetworkManager.InstanceExists && HawkNetworkManager.DefaultInstance is CwanNetworkManager c && c.Mode == TransportProxy.Mode.Direct);

        /// <summary>The Steam transport's lobby-data handler casts the host connection to SteamConnection: in direct mode it's a
        /// LiteConnection, so the handler is skipped (no Steam lobby belongs to a direct-IP game).</summary>
        private static bool LobbyDataPrefix(SteamP2PNetworkManager __instance)
            => !(__instance is CwanNetworkManager c && c.Mode == TransportProxy.Mode.Direct);
    }

    /// <summary>
    /// HawkNetworkManager's own versions of the methods the Steam transport overrides, called without virtual dispatch: in
    /// direct mode CwanNetworkManager skips the Steam code and runs these (C# can't write "base.base.X()"). Harmony's
    /// MethodDelegate with virtualCall false emits a plain IL call to the method.
    /// </summary>
    internal static class HawkBase
    {
        internal static Action<HawkNetworkManager> Update, InviteOverlay;
        internal static Func<HawkNetworkManager, bool> IsServer, IsConnected;
        internal static Action<HawkNetworkManager, HawkConnection> OnPlayerDisconnected;
        internal static Action<HawkNetworkManager, bool> OnJoinableChanged;
        internal static Action<HawkNetworkManager, HawkPublicType> SetPublicType;

        /// <summary>Null when every call is bound, else the first missing method.</summary>
        internal static string Bind()
        {
            var t = typeof(HawkNetworkManager);
            var missing = new List<string>();
            T D<T>(string name, params Type[] args) where T : Delegate
            {
                var m = AccessTools.DeclaredMethod(t, name, args);
                if (m == null) { missing.Add("HawkNetworkManager." + name); return null; }
                return AccessTools.MethodDelegate<T>(m, null, false);
            }
            Update = D<Action<HawkNetworkManager>>("Update");
            InviteOverlay = D<Action<HawkNetworkManager>>("InviteOverlay");
            IsServer = D<Func<HawkNetworkManager, bool>>("IsServer");
            IsConnected = D<Func<HawkNetworkManager, bool>>("IsConnected");
            OnPlayerDisconnected = D<Action<HawkNetworkManager, HawkConnection>>("OnPlayerDisconnected", typeof(HawkConnection));
            OnJoinableChanged = D<Action<HawkNetworkManager, bool>>("OnJoinableChanged", typeof(bool));
            SetPublicType = D<Action<HawkNetworkManager, HawkPublicType>>("SetPublicType", typeof(HawkPublicType));
            return missing.Count > 0 ? missing[0] : null;
        }
    }
}
