// ToolkitSelfTest: ModRpc (toolkit-il2cpp-plan.md section 3). In a single-player world this machine is the host, and the
// game delivers the host's own RPCs to itself at once (HawkSendMessage -> OnReadMessage(me) -> InvokeRPC ->
// InvokeRPC_Internal), so a probe RPC registered on the player's network object goes through the hook on the spot.
// Guards can't be removed, so each one checks rpcLive and stays inert after the section.
// Steam only: the probe's handler is a managed (HawkNetReader, HawkRPCInfo) delegate, which Il2CppInterop can't convert on
// Game Pass (HawkRPCInfo is a small struct with a reference field). SelfTest048g.cs runs the same checks on a game handler
// on both editions; Il2Cpp/SelfTest048r.Il2Cpp.cs skips this section there.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    /// <summary>A behaviour with an RPC handler, added to the local player for the ModRpc checks.</summary>
    internal sealed class RpcProbe : MonoBehaviour
    {
        internal readonly List<string> Got = new List<string>();
        internal bool Throw;
        internal string CurrentInHandler;

        internal void ProbeRpc(HawkNetReader reader, HawkRPCInfo info)
        {
            string s = reader.ReadString();
            int n = reader.ReadInt32();
            Got.Add(s + "|" + n);
            CurrentInHandler = ModRpc.Current?.Handler;
            if (Throw) throw new InvalidOperationException("the RPC probe throws on purpose");
        }
    }

    /// <summary>Another behaviour with a handler of the same name: guards on RpcProbe must not see it.</summary>
    internal sealed class RpcProbeOther : MonoBehaviour
    {
        internal int Calls;
        internal void ProbeRpc(HawkNetReader reader, HawkRPCInfo info) { reader.ReadString(); reader.ReadInt32(); Calls++; }
    }

    public partial class SelfTest
    {
        private static bool rpcLive, rpcDrop, rpcGuardThrows;
        private static readonly List<string> rpcSeen = new List<string>();
        private static readonly List<string> rpcAfters = new List<string>();
        private static ModRpcCall rpcCall;
        private static bool rpcCurrentWasCall, rpcPayloadNullInAfter;

        private IEnumerator RpcChecks048()
        {
            Check("rpc: ModRpc.Available", ModRpc.Available);
            Check("rpc: no current call outside an RPC", ModRpc.Current == null);
            Check("rpc: Guard on a misspelt handler returns false",
                !ModRpc.Guard<RpcProbe>("ProbeRcp", (b, c) => true));
            Check("rpc: Guard on a method without the handler signature returns false",
                !ModRpc.Guard<RpcProbe>("Awake", (b, c) => true));

            var pc = LocalPc(0);
            if (pc == null || pc.networkObject == null) { Check("rpc: a local player with a network object", false); yield break; }
            var no = pc.networkObject;
            var me = no.GetMe();
            var probe = pc.gameObject.AddComponent<RpcProbe>();
            var other = pc.gameObject.AddComponent<RpcProbeOther>();
#pragma warning disable CWAN004 // Steam-only file: a managed handler is the point here (SelfTest048g.cs uses a game handler)
            byte idx = no.RegisterRPC(probe.ProbeRpc);
            byte idxOther = no.RegisterRPC(other.ProbeRpc);
#pragma warning restore CWAN004

            // Two guards on one handler, each reading the request from its start, plus one that throws on demand.
            bool g1 = ModRpc.Guard<RpcProbe>("ProbeRpc", (b, call) =>
            {
                if (!rpcLive) return true;
                rpcCall = call;
                rpcCurrentWasCall = ReferenceEquals(ModRpc.Current, call);
                rpcSeen.Add("g1:" + call.Payload.ReadString() + "|" + call.Payload.ReadInt32() + "|" + ReferenceEquals(b, call.Behaviour));
                call.After(c => { rpcAfters.Add("g1"); rpcPayloadNullInAfter = c.Payload == null; });
                return !rpcDrop;
            });
            bool g2 = ModRpc.Guard<RpcProbe>("ProbeRpc", (b, call) =>
            {
                if (!rpcLive) return true;
                rpcSeen.Add("g2:" + call.Payload.ReadString() + "|" + call.Payload.ReadInt32());
                call.After(c => rpcAfters.Add("g2"));
                return true;
            });
            bool g3 = ModRpc.Guard<RpcProbe>("ProbeRpc", (b, call) =>
            {
                if (rpcLive && rpcGuardThrows) throw new InvalidOperationException("a guard throws on purpose");
                return true;
            });
            Check("rpc: Guard returns true for a real handler (three guards on one handler)", g1 && g2 && g3, $"{g1} {g2} {g3}");

            rpcLive = true;
            try
            {
                // 1. Through: both guards read the whole request, the handler still gets it whole, After runs in reverse.
                Reset();
                bool sent = ModRpc.Send(probe, idx, ModRpcTarget.All, "hello", 42);
                Check("rpc: Send to All returns true and the host's own call runs at once", sent && probe.Got.Count == 1, $"sent {sent}, handled {probe.Got.Count}");
                Check("rpc: two guards each read the request from its start",
                    rpcSeen.SequenceEqual(new[] { "g1:hello|42|True", "g2:hello|42" }), string.Join(", ", rpcSeen));
                Check("rpc: the handler gets the whole request after the guards' reads", probe.Got.LastOrDefault() == "hello|42", probe.Got.LastOrDefault());
                Check("rpc: After callbacks run in reverse order once the handler returns, with no payload",
                    rpcAfters.SequenceEqual(new[] { "g2", "g1" }) && rpcPayloadNullInAfter, string.Join(", ", rpcAfters) + ", payload null " + rpcPayloadNullInAfter);
                var c1 = rpcCall;
                Check("rpc: the call names the behaviour, the handler and the RPC index",
                    c1 != null && ReferenceEquals(c1.Behaviour, probe) && c1.Handler == "ProbeRpc" && c1.Rpc == idx,
                    c1 == null ? "no call" : $"{c1.Behaviour?.GetType().Name} {c1.Handler} #{c1.Rpc} (want #{idx})");
                Check("rpc: the host's own call is from this machine and the host, with its connection and no peer",
                    c1 != null && c1.FromThisMachine && c1.FromHost && c1.SenderPeer == null && me != null && c1.SenderId == unchecked((uint)me.Id)
                    && ReferenceEquals(c1.GameSender, me),
                    c1 == null ? "no call" : $"this machine {c1.FromThisMachine}, host {c1.FromHost}, peer {c1.SenderPeer}, id {c1.SenderId} (me {me?.Id}), sender {c1.SenderName}");
                Check("rpc: ModRpc.Current is the call inside a guard and inside the handler, null after",
                    rpcCurrentWasCall && probe.CurrentInHandler == "ProbeRpc" && ModRpc.Current == null,
                    $"guard {rpcCurrentWasCall}, handler {probe.CurrentInHandler}, after {ModRpc.Current}");
                Check("rpc: not dropped", c1 != null && !c1.Dropped);
                Check("rpc: the payload is unusable once the guards are done",
                    c1 != null && c1.Payload == null);

                // 2. Drop: the handler doesn't run, later guards don't run, After still runs.
                Reset(); rpcDrop = true;
                ModRpc.Send(probe, idx, ModRpcTarget.All, "drop", 7);
                rpcDrop = false;
                Check("rpc: a guard returning false drops the call: the handler doesn't run", probe.Got.Count == 0, string.Join(", ", probe.Got));
                Check("rpc: guards after the one that dropped don't run", rpcSeen.SequenceEqual(new[] { "g1:drop|7|True" }), string.Join(", ", rpcSeen));
                Check("rpc: After runs for a dropped call, and Dropped is true",
                    rpcAfters.SequenceEqual(new[] { "g1" }) && rpcCall != null && rpcCall.Dropped, string.Join(", ", rpcAfters) + ", dropped " + rpcCall?.Dropped);

                // 3. A handler that throws: the game logs it, After still runs, the stack unwinds.
                Reset(); probe.Throw = true;
                ModRpc.Send(probe, idx, ModRpcTarget.All, "boom", 1);
                probe.Throw = false;
                Check("rpc: After runs after a handler that threw", probe.Got.Count == 1 && rpcAfters.SequenceEqual(new[] { "g2", "g1" }),
                    $"handled {probe.Got.Count}, after {string.Join(", ", rpcAfters)}");
                Check("rpc: no current call after a handler that threw", ModRpc.Current == null);

                // 4. A guard that throws counts as allow.
                Reset(); rpcGuardThrows = true;
                ModRpc.Send(probe, idx, ModRpcTarget.All, "guard throws", 3);
                rpcGuardThrows = false;
                Check("rpc: a guard that throws counts as allow (logged once)", probe.Got.SequenceEqual(new[] { "guard throws|3" }), string.Join(", ", probe.Got));

                // 5. SendTo this machine's own connection.
                Reset();
                bool sentTo = me != null && ModRpc.SendTo(probe, idx, unchecked((uint)me.Id), "to me", 5);
                Check("rpc: SendTo this machine's connection runs the handler through the guards",
                    sentTo && probe.Got.SequenceEqual(new[] { "to me|5" }) && rpcSeen.Count == 2, $"sent {sentTo}, handled {string.Join(", ", probe.Got)}, guards {rpcSeen.Count}");
                Check("rpc: SendTo an unknown connection returns false", !ModRpc.SendTo(probe, idx, 0xFFFFFFF0u, "nobody", 0));

                // 6. Another behaviour type with a handler of the same name: no RpcProbe guard runs.
                Reset();
                ModRpc.Send(other, idxOther, ModRpcTarget.All, "other", 9);
                Check("rpc: guards match the behaviour type, not just the handler name", other.Calls == 1 && rpcSeen.Count == 0,
                    $"other handled {other.Calls}, guards {string.Join(", ", rpcSeen)}");

                // 7. Send on a component without a network object.
                var lone = new GameObject("ST rpc lone");
                try { Check("rpc: Send on a behaviour without a network object returns false", !ModRpc.Send(lone.transform, 0, ModRpcTarget.All)); }
                finally { UnityEngine.Object.Destroy(lone); }
            }
            finally
            {
                rpcLive = false; rpcDrop = false; rpcGuardThrows = false;
                if (probe) UnityEngine.Object.Destroy(probe);
                if (other) UnityEngine.Object.Destroy(other);
            }
            yield return null;

            void Reset() { rpcSeen.Clear(); rpcAfters.Clear(); rpcCall = null; rpcCurrentWasCall = false; rpcPayloadNullInAfter = false; probe.Got.Clear(); probe.CurrentInHandler = null; other.Calls = 0; }
        }
    }
}
