// Steam build: the game calls behind SessionExit. Net/Il2Cpp/SessionExitGame.Il2Cpp.cs has the same members; it can't drop a
// guest (the game call takes an internal struct).
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;

// Steam-only file: the private game members here are real ones, so looking them up by name works.
#pragma warning disable CWAN005, CWAN006

namespace ModdingToolkit
{
    internal static class SessionExitGame
    {
        private static bool resolved, canDrop;
        private static MethodInfo guestDropout;     // LocalPlayerManager.ServerRequestLocalPlayerDropout(ArraySegment<byte>, HawkConnection)
        private static Type localPlayerMessage;     // internal struct LocalPlayerMessage
        private static FieldInfo msgLocalId, msgControllerId, msgName;

        internal static bool CanDropGuest()
        {
            if (resolved) return canDrop;
            resolved = true;
            try { Resolve(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("[session] dropping a split-screen guest is off: " + e.GetType().Name + ": " + e.Message); }
            return canDrop;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Resolve()
        {
            localPlayerMessage = AccessTools.TypeByName("LocalPlayerMessage") ?? throw new MissingMemberException("LocalPlayerMessage");
            msgLocalId = AccessTools.Field(localPlayerMessage, "localPlayerid") ?? throw new MissingFieldException("LocalPlayerMessage", "localPlayerid");
            msgControllerId = AccessTools.Field(localPlayerMessage, "playerControllerid") ?? throw new MissingFieldException("LocalPlayerMessage", "playerControllerid");
            msgName = AccessTools.Field(localPlayerMessage, "displayName") ?? throw new MissingFieldException("LocalPlayerMessage", "displayName");
            guestDropout = AccessTools.Method(typeof(LocalPlayerManager), "ServerRequestLocalPlayerDropout", new[] { typeof(ArraySegment<byte>), typeof(HawkConnection) })
                ?? throw new MissingMethodException("LocalPlayerManager", "ServerRequestLocalPlayerDropout");
            canDrop = true;
        }

        /// <summary>
        /// Takes one split-screen guest of another machine out of the game, the rest of that machine stays. The game's own
        /// server call, which also keeps its joined-guest list right.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool DropGuest(object controller, object connection)
        {
            var pc = controller as PlayerController;
            if (pc == null || pc.networkObject == null) return false;
            object msg = Activator.CreateInstance(localPlayerMessage);
            msgLocalId.SetValue(msg, pc.GetLocalPlayerid());
            msgControllerId.SetValue(msg, pc.networkObject.GetNetworkID());
            msgName.SetValue(msg, pc.GetPlayerName() ?? "");
            var data = SerializerDeserializerExtensions.Serialize((IHawkMessage)msg);
            guestDropout.Invoke(UnitySingleton<LocalPlayerManager>.Instance, new object[] { data, connection });
            return true;
        }

        /// <summary>Disconnects a whole PC: it shows the game's "kicked" screen. Never the host's own connection.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Kick(object connection)
        {
            var c = (HawkConnection)connection;
            var manager = WobblyNetworkManager.InstanceExists ? WobblyNetworkManager.Instance : null;
            if (manager == null || c.Me || c.IsHost) return false;
            manager.KickPlayer(c);
            return true;
        }
    }
}
