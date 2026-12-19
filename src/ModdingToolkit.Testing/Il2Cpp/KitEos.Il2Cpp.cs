// Game Pass build of the kit's EOS calls (SelfTestPlugin.Eos.cs). Game Pass plays over EOS with GameCoreNetworkManager (an
// EOSNetworkManager), so these are direct interop calls. Mono/KitEos.Mono.cs has the same names for the Crossplay exe.
using System;
using System.Runtime.CompilerServices;
using HawkNetworking;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace ModdingToolkit.Testing
{
    internal static class KitEos
    {
        private static EOSNetworkManager Manager() => HawkNetworkManager.InstanceExists ? EOSNetworkManager.EOSInstance : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsEosManager() => Manager() != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ManagerName()
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            return m ? m.GetIl2CppType().FullName : "none";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool UserConnected() { var u = EOSUserInterface.LocalUser; return u != null && u.IsConnected(); }

        /// <summary>This machine's Epic ProductUserId ("" before the sign-in).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string UserId() => EOSUserInterface.LocalUser?.ProductId?.ToString() ?? "";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string UserName() => EOSUserInterface.LocalUser?.DisplayName ?? "";

        /// <summary>EOSSessionManager.InviteCode: the hosted session's code (any session search overwrites it).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string InviteCode() => EOSSessionManager.InviteCode;

        /// <summary>The game's Cross-play option (SaveOptionsData.bUseCrossPlay; true when the options aren't loaded).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool CrossplayOption()
        {
            var o = SaveGameManager.Instance ? SaveGameManager.Instance.GetOptionsData() : null;
            return o == null || o.bUseCrossPlay;
        }

        /// <summary>The transport's CrossplayEnabled, which it uses to host and to search.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Crossplay() { var m = Manager(); return m != null && m.CrossplayEnabled; }

        /// <summary>On a client: the host's ProductUserId the transport connects to.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string HostUserId() => Manager()?.HostUserId?.ToString() ?? "";

        /// <summary>What the lobby list's join button does: EOSNetworkManager.JoinLobbyByInviteCode.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void JoinByCode(string code)
        {
            var m = Manager() ?? throw new InvalidOperationException("the transport isn't an EOSNetworkManager");
            m.JoinLobbyByInviteCode(code);
        }

        /// <summary>
        /// Starts EOSSessionManager.FindSessionByInviteCode, which fills <paramref name="into"/> when EOS answers. Null when it
        /// started, else why it can't run. SessionInfo is a struct with strings in it, so the interop wraps it as a boxed
        /// value; Il2CppReferenceArray boxes each element from the array's inline storage.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string FindByCode(string code, bool crossplay, EosSessionLookup into)
        {
            Action<Il2CppReferenceArray<EOSSessionManager.SessionInfo>, bool> cb = (sessions, ok) =>
            {
                try
                {
                    into.Success = ok;
                    into.Count = sessions == null ? 0 : sessions.Length;
                    if (into.Count > 0)
                    {
                        var s = sessions[0];
                        into.SessionId = s.SessionID;
                        into.Owner = s.OwnerProductID;
                        into.Platform = s.SessionPlatform ?? s.PlatformId;
                        into.Version = s.LobbyVersion;
                        into.Players = s.CurrentPlayers; into.Max = s.MaxPlayers;
                        into.Cross = s.IsCrossplatform; into.FriendsOnly = s.IsFriendsOnly;
                        into.HasDetails = true;
                    }
                }
                catch (Exception) { }
                finally { into.Done = true; }
            };
            var native = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<Il2CppReferenceArray<EOSSessionManager.SessionInfo>, bool>>(cb);
            if (native == null) return "the callback can't be converted for IL2CPP";
            EOSSessionManager.FindSessionByInviteCode(code, crossplay, native);
            return null;
        }
    }
}
