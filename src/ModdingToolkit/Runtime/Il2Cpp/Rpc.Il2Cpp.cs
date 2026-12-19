// Game Pass build of ModRpc's game side (Net/RpcHook.cs); see Runtime/Mono/Rpc.Mono.cs.
global using GameRpcList = Il2CppSystem.Collections.Generic.List<HawkNetworking.RPCCallbackData>;
using System;
using HawkNetworking;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ModdingToolkit
{
    internal static class RpcGame
    {
        internal static string HandlerName(HawkNetworkObject.RPCCallback cb) => cb?.Method?.Name;
        /// <summary>The callback's target, as the wrapper of its real class (the fork's wrappers), so `is` and `as` work.</summary>
        internal static object Target(HawkNetworkObject.RPCCallback cb) => cb?.Target;
        /// <summary>The native delegate: a wrapper can be rebuilt, the object can't change under the same pointer while referenced.</summary>
        internal static object Identity(HawkNetworkObject.RPCCallback cb) => cb == null ? null : (object)cb.Pointer;

        /// <summary>SendRPC's arguments as IL2CPP objects: primitives and strings boxed, value types boxed, arrays wrapped.</summary>
        internal static Il2CppReferenceArray<Il2CppSystem.Object> Args(object[] args)
        {
            args ??= Array.Empty<object>();
            var a = new Il2CppReferenceArray<Il2CppSystem.Object>(args.Length);
            for (int i = 0; i < args.Length; i++) a[i] = Box(args[i]);
            return a;
        }

        private static Il2CppSystem.Object Box(object o)
        {
            switch (o)
            {
                case null: return null;
                case Il2CppSystem.Object io: return io;
                case string s: return s;
                case bool b: return b;
                case byte b: return b;
                case sbyte b: return b;
                case short v: return v;
                case ushort v: return v;
                case int v: return v;
                case uint v: return v;
                case long v: return v;
                case ulong v: return v;
                case float v: return v;
                case double v: return v;
                case char v: return v;
                case Guid g: return g.ToGame().BoxIl2CppObject();
                case Vector2 v: return v.BoxIl2CppObject();
                case Vector3 v: return v.BoxIl2CppObject();
                case Vector4 v: return v.BoxIl2CppObject();
                case Quaternion v: return v.BoxIl2CppObject();
                case Color v: return v.BoxIl2CppObject();
                case Color32 v: return v.BoxIl2CppObject();
                case byte[] bytes: return new Il2CppSystem.Object(((Il2CppStructArray<byte>)bytes).Pointer);
                case ArraySegment<byte> seg: return GameTypes.Bytes(seg.Array, seg.Offset, seg.Count);
                case Il2CppObjectBase ob: return new Il2CppSystem.Object(ob.Pointer);
                default: throw new ArgumentException("ModRpc can't send a " + o.GetType().Name + " to the game");
            }
        }
    }
}
