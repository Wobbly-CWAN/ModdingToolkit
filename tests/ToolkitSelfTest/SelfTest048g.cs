// ToolkitSelfTest: ModRpc on a game RPC handler, on both editions. Game Pass can't register a managed handler (Il2CppInterop
// can't convert a (HawkNetReader, HawkRPCInfo) delegate), so Mono/SelfTest048r.cs's probe runs on Steam only. These checks
// drive PlayerController.ClientSetPlatformID instead: it reads one string and stores it as the player's platform user id. A
// request that is only the length 0xFFFF makes its read throw ("The buffer requested is too big!", 15360 or more), which
// gives a handler that throws. An empty request doesn't: the reader goes on into stale bytes of its buffer. In a single-player world this machine is
// the host, whose own RPCs run at once. ServerSetPlatformID, the game's own path to it, sends a buffered ClientSetPlatformID:
// it makes the nested call here and puts the id back at the end, buffer included. Game 1.1 and later only (older builds
// have no platform id RPCs). Guards can't be removed, so each one checks rpcgLive and the player, and stays inert after.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string PlatformHandler = "ClientSetPlatformID";
        private static bool rpcgLive, rpcgDrop, rpcgGuardThrows, rpcgNoRead;
        private static readonly List<string> rpcgSeen = new List<string>();
        private static readonly List<string> rpcgAfters = new List<string>();
        private static ModRpcCall rpcgCall;
        private static bool rpcgCurrentWasCall, rpcgPayloadNullInAfter;

        private IEnumerator RpcGameChecks048()
        {
            Check("rpc game: ModRpc.Available", ModRpc.Available);
            var pc = LocalPc(0);
            if (pc == null || pc.networkObject == null) { Check("rpc game: a local player with a network object", false); yield break; }
            byte? found = StFields.Try(() => StFields.RpcClientSetPlatformId(pc)), foundServer = StFields.Try(() => StFields.RpcServerSetPlatformId(pc));
            if (found == null || foundServer == null) { Skip("rpc game: ModRpc on ClientSetPlatformID", "this game version has no platform id RPCs"); yield break; }
            byte idx = found.Value, idxServer = foundServer.Value;
            var me = pc.networkObject.GetMe();
            string original = StFields.PlatformUserId(pc) ?? "";
            Check("rpc game: Guard on a game method without the handler signature returns false",
                !ModRpc.Guard<PlayerController>("GetPlayerName", (b, c) => true));

            // Two guards on the handler, each reading the request from its start, plus one that throws on demand. Only this
            // player's calls while the section runs.
            bool g1 = ModRpc.Guard<PlayerController>(PlatformHandler, (b, call) =>
            {
                if (!rpcgLive || b != pc) return true;
                rpcgCall = call;
                rpcgCurrentWasCall = ReferenceEquals(ModRpc.Current, call);
                rpcgSeen.Add("g1:" + (rpcgNoRead ? "-" : call.Payload.ReadString()) + "|" + ReferenceEquals(b, call.Behaviour));
                call.After(c => { rpcgAfters.Add("g1"); rpcgPayloadNullInAfter = c.Payload == null; });
                return !rpcgDrop;
            });
            bool g2 = ModRpc.Guard<PlayerController>(PlatformHandler, (b, call) =>
            {
                if (!rpcgLive || b != pc) return true;
                rpcgSeen.Add("g2:" + (rpcgNoRead ? "-" : call.Payload.ReadString()));
                call.After(c => rpcgAfters.Add("g2"));
                return true;
            });
            bool g3 = ModRpc.Guard<PlayerController>(PlatformHandler, (b, call) =>
            {
                if (rpcgLive && rpcgGuardThrows && b == pc) throw new InvalidOperationException("a guard throws on purpose");
                return true;
            });
            Check("rpc game: Guard returns true for a game handler (three guards on one handler)", g1 && g2 && g3, $"{g1} {g2} {g3}");

            rpcgLive = true;
            try
            {
                // 1. Through: both guards read the whole request, the handler still gets it whole, After runs in reverse.
                Reset();
                bool sent = ModRpc.Send(pc, idx, ModRpcTarget.All, "st-rpc-through");
                Check("rpc game: Send to All returns true and the host's own call runs the game's handler at once",
                    sent && StFields.PlatformUserId(pc) == "st-rpc-through", $"sent {sent}, id '{StFields.PlatformUserId(pc)}'");
                Check("rpc game: two guards each read the request from its start",
                    rpcgSeen.SequenceEqual(new[] { "g1:st-rpc-through|True", "g2:st-rpc-through" }), string.Join(", ", rpcgSeen));
                Check("rpc game: After callbacks run in reverse order once the handler returns, with no payload",
                    rpcgAfters.SequenceEqual(new[] { "g2", "g1" }) && rpcgPayloadNullInAfter, string.Join(", ", rpcgAfters) + ", payload null " + rpcgPayloadNullInAfter);
                var c1 = rpcgCall;
                Check("rpc game: the call names the behaviour (the same object as the local player's), the handler and the RPC index",
                    c1 != null && ReferenceEquals(c1.Behaviour, pc) && c1.Handler == PlatformHandler && c1.Rpc == idx,
                    c1 == null ? "no call" : $"{c1.Behaviour?.GetType().Name} same {ReferenceEquals(c1.Behaviour, pc)} {c1.Handler} #{c1.Rpc} (want #{idx})");
                Check("rpc game: the host's own call is from this machine and the host, with its connection and no peer",
                    c1 != null && c1.FromThisMachine && c1.FromHost && c1.SenderPeer == null && me != null && c1.SenderId == unchecked((uint)me.Id)
                    && ReferenceEquals(c1.GameSender, me),
                    c1 == null ? "no call" : $"this machine {c1.FromThisMachine}, host {c1.FromHost}, peer {c1.SenderPeer}, id {c1.SenderId} (me {me?.Id}), same connection {ReferenceEquals(c1.GameSender, me)}, sender {c1.SenderName}");
                Check("rpc game: ModRpc.Current is the call inside a guard, null after", rpcgCurrentWasCall && ModRpc.Current == null,
                    $"guard {rpcgCurrentWasCall}, after {ModRpc.Current}");
                Check("rpc game: not dropped, and the payload is unusable once the guards are done", c1 != null && !c1.Dropped && c1.Payload == null);

                // 2. Drop: the handler doesn't run, later guards don't run, After still runs.
                Reset(); rpcgDrop = true;
                ModRpc.Send(pc, idx, ModRpcTarget.All, "st-rpc-drop");
                rpcgDrop = false;
                Check("rpc game: a guard returning false drops the call: the game's handler doesn't run", StFields.PlatformUserId(pc) == "st-rpc-through", $"id '{StFields.PlatformUserId(pc)}'");
                Check("rpc game: guards after the one that dropped don't run", rpcgSeen.SequenceEqual(new[] { "g1:st-rpc-drop|True" }), string.Join(", ", rpcgSeen));
                Check("rpc game: After runs for a dropped call, and Dropped is true",
                    rpcgAfters.SequenceEqual(new[] { "g1" }) && rpcgCall != null && rpcgCall.Dropped, string.Join(", ", rpcgAfters) + ", dropped " + rpcgCall?.Dropped);

                // 3. A handler that throws: a string length of 0xFFFF and no string. The game logs it.
                Reset(); rpcgNoRead = true;
                Info("rpc game: the next RPC claims a 65535-byte string on purpose; the game's 'The buffer requested is too big!' error in the log is expected");
                bool sentEmpty = ModRpc.Send(pc, idx, ModRpcTarget.All, (ushort)0xFFFF);
                rpcgNoRead = false;
                Check("rpc game: After runs after a game handler that threw, and the stack unwinds",
                    sentEmpty && rpcgSeen.Count == 2 && rpcgAfters.SequenceEqual(new[] { "g2", "g1" }) && ModRpc.Current == null && StFields.PlatformUserId(pc) == "st-rpc-through",
                    $"sent {sentEmpty}, guards {rpcgSeen.Count}, after {string.Join(", ", rpcgAfters)}, current {ModRpc.Current}, id '{StFields.PlatformUserId(pc)}'");

                // 4. A guard that throws counts as allow.
                Reset(); rpcgGuardThrows = true;
                ModRpc.Send(pc, idx, ModRpcTarget.All, "st-rpc-guard-throws");
                rpcgGuardThrows = false;
                Check("rpc game: a guard that throws counts as allow (logged once)", StFields.PlatformUserId(pc) == "st-rpc-guard-throws", $"id '{StFields.PlatformUserId(pc)}'");

                // 5. SendTo this machine's own connection.
                Reset();
                bool sentTo = me != null && ModRpc.SendTo(pc, idx, unchecked((uint)me.Id), "st-rpc-to-me");
                Check("rpc game: SendTo this machine's connection runs the handler through the guards",
                    sentTo && StFields.PlatformUserId(pc) == "st-rpc-to-me" && rpcgSeen.Count == 2, $"sent {sentTo}, id '{StFields.PlatformUserId(pc)}', guards {rpcgSeen.Count}");
                Check("rpc game: SendTo an unknown connection returns false", !ModRpc.SendTo(pc, idx, 0xFFFFFFF0u, "nobody"));

                // 6. The game's ServerSetPlatformID: no guard for it, and its handler sends the guarded one, a nested host-local RPC.
                Reset();
                bool sentServer = ModRpc.Send(pc, idxServer, ModRpcTarget.Server, "st-rpc-nested");
                Check("rpc game: guards run only for their handler, also when another handler sends it (nested)",
                    sentServer && rpcgSeen.SequenceEqual(new[] { "g1:st-rpc-nested|True", "g2:st-rpc-nested" }) && rpcgCall?.Rpc == idx && StFields.PlatformUserId(pc) == "st-rpc-nested" && ModRpc.Current == null,
                    $"sent {sentServer}, guards {string.Join(", ", rpcgSeen)}, rpc #{rpcgCall?.Rpc} (want #{idx}), id '{StFields.PlatformUserId(pc)}', current {ModRpc.Current}");

                // 7. Send on a component without a network object.
                var lone = new GameObject("ST rpc lone");
                try { Check("rpc game: Send on a behaviour without a network object returns false", !ModRpc.Send(lone.transform, 0, ModRpcTarget.All)); }
                finally { UnityEngine.Object.Destroy(lone); }
            }
            finally
            {
                rpcgLive = false; rpcgDrop = false; rpcgGuardThrows = false; rpcgNoRead = false;
                // Put the id back the game's way, which also resets the buffered ClientSetPlatformID.
                if (pc) ModRpc.Send(pc, idxServer, ModRpcTarget.Server, original);
            }
            Check("rpc game: the player's platform id is back", pc && StFields.PlatformUserId(pc) == original,
                pc ? $"same {StFields.PlatformUserId(pc) == original}, length {StFields.PlatformUserId(pc)?.Length ?? 0}, was {original.Length}" : "no player");
            yield return null;

            void Reset() { rpcgSeen.Clear(); rpcgAfters.Clear(); rpcgCall = null; rpcgCurrentWasCall = false; rpcgPayloadNullInAfter = false; }
        }
    }
}
