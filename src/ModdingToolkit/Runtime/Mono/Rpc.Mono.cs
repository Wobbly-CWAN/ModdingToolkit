// Steam build of ModRpc's game side (Net/RpcHook.cs). Runtime/Il2Cpp/Rpc.Il2Cpp.cs has the same names.
global using GameRpcList = System.Collections.Generic.List<HawkNetworking.RPCCallbackData>;
using System;
using HawkNetworking;

namespace ModdingToolkit
{
    internal static class RpcGame
    {
        internal static string HandlerName(HawkNetworkObject.RPCCallback cb) => cb?.Method?.Name;
        internal static object Target(HawkNetworkObject.RPCCallback cb) => cb?.Target;
        /// <summary>What says "the same callback" from one RPC to the next: the delegate itself.</summary>
        internal static object Identity(HawkNetworkObject.RPCCallback cb) => cb;
        /// <summary>SendRPC's arguments: on Mono the game serializes the values as they are.</summary>
        internal static object[] Args(object[] args) => args ?? Array.Empty<object>();
    }
}
