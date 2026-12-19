// Steam build of the kit's EOS calls (SelfTestPlugin.Eos.cs), for the Crossplay exe. The kit compiles against the Steam exe's
// libraries (WobblyLife.GameLibs), whose HawkNetworking has no EOSNetworkManager, so every call here goes through reflection
// on the running game's types. Il2Cpp/KitEos.Il2Cpp.cs calls the interop directly, with the same names.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HawkNetworking;

namespace ModdingToolkit.Testing
{
    internal static class KitEos
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static Type _manager, _sessions, _users;
        private static bool _looked;

        private static void Look()
        {
            if (_looked) return;
            _looked = true;
            _manager = typeof(HawkNetworkManager).Assembly.GetType("HawkNetworking.EOSNetworkManager");
            var eos = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "EOS");
            _sessions = eos?.GetType("EOSSessionManager");
            _users = eos?.GetType("EOSUserInterface");
        }

        /// <summary>The game's transport when it's an EOSNetworkManager (the Crossplay exe's SteamP2PNetworkManager is one), else null.</summary>
        private static object Manager()
        {
            Look();
            if (_manager == null || !HawkNetworkManager.InstanceExists) return null;
            var m = HawkNetworkManager.DefaultInstance;
            return m && _manager.IsInstanceOfType(m) ? m : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsEosManager() => Manager() != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ManagerName()
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            return m ? m.GetType().FullName : "none";
        }

        private static object LocalUser() { Look(); return _users?.GetProperty("LocalUser", Any)?.GetValue(null, null); }

        private static object Prop(object o, string name) => o?.GetType().GetProperty(name, Any)?.GetValue(o, null);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool UserConnected()
        {
            var u = LocalUser();
            return u != null && u.GetType().GetMethod("IsConnected", Type.EmptyTypes)?.Invoke(u, null) is bool b && b;
        }

        /// <summary>This machine's Epic ProductUserId ("" before the sign-in).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string UserId() => Prop(LocalUser(), "ProductId")?.ToString() ?? "";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string UserName() => Prop(LocalUser(), "DisplayName") as string ?? "";

        /// <summary>EOSSessionManager.InviteCode: the hosted session's code (any session search overwrites it).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string InviteCode() { Look(); return _sessions?.GetProperty("InviteCode", Any)?.GetValue(null, null) as string; }

        /// <summary>
        /// The game's Cross-play option (SaveOptionsData.bUseCrossPlay, a field only the Crossplay exe has; true when the
        /// options aren't loaded or the field is missing).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool CrossplayOption()
        {
            var o = SaveGameManager.Instance ? SaveGameManager.Instance.GetOptionsData() : null;
            if (o == null) return true;
#pragma warning disable CWAN006 // Steam-only file: a real field on the Crossplay exe (Il2Cpp/KitEos.Il2Cpp.cs uses the interop property)
            var f = typeof(SaveOptionsData).GetField("bUseCrossPlay", Any);
#pragma warning restore CWAN006
            return f == null || f.GetValue(o) is bool b && b;
        }

        /// <summary>The transport's CrossplayEnabled (protected), which it uses to host and to search.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Crossplay()
        {
            var m = Manager();
            return m != null && _manager.GetField("CrossplayEnabled", Any)?.GetValue(m) is bool b && b;
        }

        /// <summary>On a client: the host's ProductUserId the transport connects to (private HostUserId).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string HostUserId()
        {
            var m = Manager();
            return m == null ? "" : _manager.GetField("HostUserId", Any)?.GetValue(m)?.ToString() ?? "";
        }

        /// <summary>What the lobby list's join button does: EOSNetworkManager.JoinLobbyByInviteCode.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void JoinByCode(string code)
        {
            var m = Manager() ?? throw new InvalidOperationException("the transport isn't an EOSNetworkManager");
            var join = _manager.GetMethod("JoinLobbyByInviteCode", Any, null, new[] { typeof(string) }, null)
                       ?? throw new MissingMethodException("EOSNetworkManager", "JoinLobbyByInviteCode");
            join.Invoke(m, new object[] { code });
        }

        /// <summary>
        /// Starts EOSSessionManager.FindSessionByInviteCode, which fills <paramref name="into"/> when EOS answers. Null when it
        /// started, else why it can't run.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string FindByCode(string code, bool crossplay, EosSessionLookup into)
        {
            Look();
            var find = _sessions?.GetMethod("FindSessionByInviteCode", BindingFlags.Public | BindingFlags.Static);
            if (find == null) return "no EOSSessionManager.FindSessionByInviteCode";
            var cbType = find.GetParameters()[2].ParameterType;   // Action<SessionInfo[], bool>
            var info = cbType.IsGenericType ? cbType.GetGenericArguments()[0].GetElementType() : null;
            if (info == null) return $"unexpected callback type {cbType}";
            var make = typeof(KitEos).GetMethod(nameof(Callback), BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(info);
            var cb = make.Invoke(null, new object[] { into });
            find.Invoke(null, new object[] { code, crossplay, cb });
            return null;
        }

        private static Action<T[], bool> Callback<T>(EosSessionLookup into) => (sessions, ok) =>
        {
            try
            {
                into.Success = ok;
                into.Count = sessions?.Length ?? 0;
                if (into.Count > 0)
                {
                    object s = sessions[0];
                    T0 F<T0>(string n) => s.GetType().GetField(n, Any)?.GetValue(s) is T0 v ? v : default;
                    into.SessionId = F<string>("SessionID");
                    into.Owner = F<string>("OwnerProductID");
                    into.Platform = F<string>("SessionPlatform") ?? F<string>("PlatformId");
                    into.Version = F<string>("LobbyVersion");
                    into.Players = F<int>("CurrentPlayers"); into.Max = F<int>("MaxPlayers");
                    into.Cross = F<bool>("IsCrossplatform"); into.FriendsOnly = F<bool>("IsFriendsOnly");
                    into.HasDetails = true;
                }
            }
            catch (Exception) { }
            finally { into.Done = true; }
        };
    }
}
