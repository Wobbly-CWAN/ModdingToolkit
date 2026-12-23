using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// ModRpc's hook: a prefix, postfix and finalizer on HawkNetworkObject.InvokeRPC_Internal(HawkNetReader), the method the
    /// game's RPC dispatch reaches through a delegate (so it's never inlined) and whose only argument is a reference.
    /// InvokeRPC sets currentRPCIndex and rpcInfoCache.sender, then the reader is deserialized into this method, which calls
    /// rpcCallbacks[currentRPCIndex].callback inside its own try/catch. Installed with the first guard.
    /// </summary>
    internal static class RpcHook
    {
        private const string HarmonyId = "cwan.moddingtoolkit.rpc";

        // ---- guards ----

        private sealed class GuardEntry { internal Type Behaviour; internal Func<Component, ModRpcCall, bool> Before; internal string Key; }
        private static readonly Dictionary<string, List<GuardEntry>> Guards = new Dictionary<string, List<GuardEntry>>();
        private static volatile bool anyGuard;
        private static readonly object Gate = new object();

        // ---- the game's members, resolved once ----

        private static bool resolved, available, installed, installFailed;
        private static GameField<HawkNetworkObject, int> currentIndex;
        private static GameField<HawkNetworkObject, GameRpcList> callbacks;
        private static GameField<HawkNetworkObject, HawkRPCInfo> infoCache;
        private static GameField<HawkNetReader, HawkNetBuffer> readerBuffer;
        private static System.Reflection.MethodInfo target;

        internal static bool Available
        {
            get
            {
                lock (Gate)
                {
                    if (!resolved)
                    {
                        resolved = true;
                        try { Resolve(); available = true; }
                        catch (Exception e) { available = false; Log("ModRpc is off on this game version: " + e.Message); }
                    }
                    return available && !installFailed;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Resolve()
        {
            target = AccessTools.DeclaredMethod(typeof(HawkNetworkObject), "InvokeRPC_Internal", new[] { typeof(HawkNetReader) })
                     ?? throw new MissingMethodException("HawkNetworkObject", "InvokeRPC_Internal(HawkNetReader)");
            currentIndex = new GameField<HawkNetworkObject, int>("currentRPCIndex");
            callbacks = new GameField<HawkNetworkObject, GameRpcList>("rpcCallbacks");
            infoCache = new GameField<HawkNetworkObject, HawkRPCInfo>("rpcInfoCache");
            readerBuffer = new GameField<HawkNetReader, HawkNetBuffer>("m_Buffer");
        }

        internal static bool AddGuard(Type behaviour, string handler, Func<Component, ModRpcCall, bool> before)
        {
            string key = behaviour.Name + "." + handler;
            try
            {
                if (string.IsNullOrEmpty(handler)) { Log("ModRpc.Guard: no handler name given for " + behaviour.Name); return false; }
                if (!Available) { LogOnce("guard:" + key, "ModRpc.Guard " + key + ": the RPC hook isn't available on this game version; the guard is off"); return false; }
                if (!HasHandler(behaviour, handler))
                {
                    LogOnce("guard:" + key, "ModRpc.Guard " + key + ": " + behaviour.Name + " has no RPC handler named '" + handler
                        + "' (HawkNetReader, HawkRPCInfo) on this game version; the guard is off");
                    return false;
                }
                lock (Gate)
                {
                    if (!installed && !Install()) return false;
                    if (!Guards.TryGetValue(handler, out var list)) Guards[handler] = list = new List<GuardEntry>();
                    // Copy on write: the prefix reads the list without the lock.
                    var copy = new List<GuardEntry>(list) { new GuardEntry { Behaviour = behaviour, Before = before, Key = key + "#" + (list.Count + 1) } };
                    Guards[handler] = copy;
                    anyGuard = true;
                }
                return true;
            }
            catch (Exception e) { LogOnce("guard:" + key, "ModRpc.Guard " + key + " failed: " + e.Message); return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasHandler(Type behaviour, string handler)
            => AccessTools.Method(behaviour, handler, new[] { typeof(HawkNetReader), typeof(HawkRPCInfo) }) != null;

        private static bool Install()
        {
            try
            {
                new Harmony(HarmonyId).Patch(target,
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(RpcHook), nameof(Prefix))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(RpcHook), nameof(Postfix))),
                    finalizer: new HarmonyMethod(AccessTools.Method(typeof(RpcHook), nameof(Finalizer))));
                installed = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("[rpc] the RPC hook is on");
                return true;
            }
            catch (Exception e)
            {
                installFailed = true;
                Log("ModRpc is off: the RPC hook couldn't be installed: " + e);
                return false;
            }
        }

        // ---- per network object: what each RPC index calls ----

        private sealed class Slot { internal object Id; internal string Name; internal Type Type; }
        private sealed class Handlers { internal int Count = -1; internal Slot[] Slots = new Slot[0]; }
        private static readonly ConditionalWeakTable<HawkNetworkObject, Handlers> Cache = new ConditionalWeakTable<HawkNetworkObject, Handlers>();

        private static Slot SlotFor(HawkNetworkObject no, GameRpcList list, int index, out HawkNetworkObject.RPCCallback cb)
        {
            cb = null;
            int count = list.Count;
            if (index < 0 || index >= count) return null;
            var h = Cache.GetValue(no, _ => new Handlers());
            if (h.Count != count)
            {
                // The list grew (a sub-behaviour registered later) or this is the first look: walk it again.
                var slots = new Slot[count];
                for (int i = 0; i < count; i++) slots[i] = Describe(list[i]?.callback);
                h.Slots = slots; h.Count = count;
            }
            cb = list[index]?.callback;
            var s = h.Slots[index];
            if (s == null || !Equals(s.Id, RpcGame.Identity(cb))) h.Slots[index] = s = Describe(cb);
            return s;
        }

        private static Slot Describe(HawkNetworkObject.RPCCallback cb)
        {
            if (cb == null) return new Slot();
            var t = RpcGame.Target(cb);
            return new Slot { Id = RpcGame.Identity(cb), Name = RpcGame.HandlerName(cb), Type = t?.GetType() };
        }

        // ---- the hook ----

        /// <summary>One guarded call in progress; the stack unwinds in the postfix.</summary>
        internal sealed class Frame { internal ModRpcCall Call; internal Frame Outer; internal bool Done; }
        [ThreadStatic] private static Frame top;

        internal static ModRpcCall Current => top?.Call;

        /// <summary>The game's reader while the guards run.</summary>
        internal sealed class Reader
        {
            internal HawkNetReader Game;
            internal bool Valid;
            internal HawkNetReader Live() => Valid ? Game : throw new InvalidOperationException("ModRpcPayload: only valid inside a guard");
        }

        private static bool Prefix(HawkNetworkObject __instance, HawkNetReader __0, out Frame __state)
        {
            __state = null;
            if (!anyGuard) return true;
            try
            {
                var list = callbacks[__instance];
                if (list == null) return true;   // released: no handlers left
                int index = currentIndex[__instance];
                var slot = SlotFor(__instance, list, index, out var cb);
                if (slot?.Name == null || !Guards.TryGetValue(slot.Name, out var guards)) return true;
                List<GuardEntry> matching = null;
                foreach (var g in guards)
                    if (slot.Type != null && g.Behaviour.IsAssignableFrom(slot.Type)) (matching ?? (matching = new List<GuardEntry>(2))).Add(g);
                if (matching == null) return true;
                return RunGuards(__instance, __0, cb, slot, (byte)index, matching, out __state);
            }
            catch (Exception e) { LogOnce("prefix", "[rpc] the RPC hook failed (the call goes through unguarded): " + e); return true; }
        }

        private static bool RunGuards(HawkNetworkObject no, HawkNetReader reader, HawkNetworkObject.RPCCallback cb, Slot slot, byte index,
                                      List<GuardEntry> guards, out Frame frame)
        {
            var behaviour = RpcGame.Target(cb) as Component;
            var sender = infoCache[no].sender;
            var call = new ModRpcCall { Behaviour = behaviour, Handler = slot.Name, Rpc = index, GameSender = sender };
            if (sender != null)
            {
                call.SenderId = unchecked((uint)sender.Id);
                call.SenderName = sender.Name ?? "";
                call.FromHost = sender.IsHost;
                call.FromThisMachine = sender.Me;
                if (!sender.Me)
                    foreach (var p in NetFeature.Peers()) if (p.ConnectionId == call.SenderId) { call.SenderPeer = p; break; }
            }
            frame = new Frame { Call = call, Outer = top };
            top = frame;

            var buffer = reader != null ? readerBuffer[reader] : null;
            int start = buffer != null ? buffer.bitPosition : 0;
            var r = new Reader { Game = reader, Valid = reader != null };
            call.Payload = reader != null ? new ModRpcPayload(r) : null;
            bool allow = true;
            try
            {
                foreach (var g in guards)
                {
                    if (buffer != null) buffer.bitPosition = start;
                    bool ok;
                    try { ok = g.Before(behaviour, call); }
                    catch (Exception e)
                    {
                        ok = true;
                        LogOnce("guard-threw:" + g.Key, "[rpc] a guard on " + g.Key + " threw (the call is allowed): " + e);
                    }
                    if (!ok) { allow = false; break; }
                }
            }
            finally
            {
                if (buffer != null) buffer.bitPosition = start;
                r.Valid = false;
                call.Payload = null;
            }
            call.Dropped = !allow;
            return allow;
        }

        private static void Postfix(Frame __state) => End(__state);

        // The game's own try/catch catches a handler's exception, so the postfix runs after one too. This covers anything else.
        private static void Finalizer(Frame __state) => End(__state);

        private static void End(Frame f)
        {
            if (f == null || f.Done) return;
            f.Done = true;
            // Unwind to this frame's caller. Frames above it belong to calls that ended without their postfix.
            top = f.Outer;
            var call = f.Call;
            call.ended = true;
            for (int i = call.afterCount - 1; i >= 0; i--)
            {
                try { call.afters[i](call); }
                catch (Exception e) { LogOnce("after:" + call.Handler + ":" + i, "[rpc] an After callback on " + call.Handler + " threw: " + e); }
            }
            call.afters = null;
        }

        // ---- sending ----

        /// <summary>
        /// The RPC on the behaviour's network object handled by that method of this behaviour, else by that name on its type
        /// (on Game Pass the wrapper matches that way), or -1.
        /// </summary>
        internal static int NumberOf(Component behaviour, string handler)
        {
            try { return Available && behaviour != null && !string.IsNullOrEmpty(handler) ? NumberOfGame(behaviour, handler) : -1; }
            catch (Exception e) { LogOnce("numberof:" + handler, "ModRpc.NumberOf " + handler + " failed: " + e.Message); return -1; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int NumberOfGame(Component behaviour, string handler)
        {
            var no = NetworkObjectOf(behaviour);
            var list = no != null ? callbacks[no] : null;
            if (list == null) return -1;
            var type = behaviour.GetType();
            int byName = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var cb = list[i]?.callback;
                if (cb == null || RpcGame.HandlerName(cb) != handler) continue;
                var target = RpcGame.Target(cb);
                if (ReferenceEquals(target, behaviour)) return i;
                if (byName < 0 && target != null && type.IsAssignableFrom(target.GetType())) byName = i;
            }
            return byName;
        }

        internal static bool Send(Component behaviour, byte rpc, ModRpcTarget to, object[] args)
        {
            try { return SendGame(behaviour, rpc, to, args); }
            catch (Exception e) { LogOnce("send:" + rpc, "ModRpc.Send failed: " + e.Message); return false; }
        }

        internal static bool SendTo(Component behaviour, byte rpc, uint connectionId, object[] args)
        {
            try { return SendToGame(behaviour, rpc, connectionId, args); }
            catch (Exception e) { LogOnce("sendto:" + rpc, "ModRpc.SendTo failed: " + e.Message); return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SendGame(Component behaviour, byte rpc, ModRpcTarget to, object[] args)
        {
            var no = NetworkObjectOf(behaviour);
            if (no == null) return false;
            no.SendRPC(rpc, (RPCRecievers)to, RpcGame.Args(args));
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SendToGame(Component behaviour, byte rpc, uint connectionId, object[] args)
        {
            var no = NetworkObjectOf(behaviour);
            if (no == null) return false;
            var c = Connection(connectionId);
            if (c == null) return false;
            no.SendRPC(rpc, c, RpcGame.Args(args));
            return true;
        }

        private static HawkNetworkObject NetworkObjectOf(Component behaviour)
        {
            if (behaviour == null) return null;
            if (behaviour is HawkNetworkBehaviour nb) return nb.networkObject;
            if (behaviour is HawkNetworkSubBehaviour sb) return sb.networkObject;
            var parent = behaviour.GetComponentInParent<HawkNetworkBehaviour>();
            return parent != null ? parent.networkObject : null;
        }

        internal static HawkConnection Connection(uint id)
        {
            var m = HawkNetworkManager.InstanceExists ? HawkNetworkManager.DefaultInstance : null;
            if (m == null) return null;
            var players = m.GetPlayers();
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && unchecked((uint)players[i].Id) == id) return players[i];
            var host = m.GetHost();
            return host != null && unchecked((uint)host.Id) == id ? host : null;
        }

        private static void Log(string message) => ModdingToolkitPlugin.LogSource?.LogWarning(message);
        private static void LogOnce(string key, string message) => ModdingToolkitPlugin.LogSource?.LogOnce("rpc:" + key, message);
    }
}
