using System;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Guards on the game's RPC handlers, and sending RPCs. One hook sits where the game hands an arriving RPC to its handler,
    /// so a guard runs before every call of that handler: from a client, from the host, and the host's own (host-local)
    /// calls. A guard can read the request and drop it. Works the same on Steam and Game Pass. No game type appears here:
    /// the game's objects are reachable through <c>object</c> handles (<see cref="ModRpcCall.GameSender"/>,
    /// <see cref="ModRpcPayload.GameReader"/>).
    /// <para>A direct C# call to a handler isn't an RPC and doesn't pass the hook. The game makes none to the handlers the
    /// CWAN mods guard.</para>
    /// </summary>
    public static class ModRpc
    {
        /// <summary>False when the hook can't be installed on this game version: every guard is then off.</summary>
        public static bool Available => RpcHook.Available;

        /// <summary>
        /// Runs <paramref name="before"/> before every RPC that arrives for a <typeparamref name="TBehaviour"/> handler named
        /// <paramref name="handler"/>. Return false to drop the call: the handler doesn't run. Guards on one handler run in
        /// the order they were added, each reading the request from its start, and stop at the first that drops. A guard
        /// that throws counts as "allow" and is logged once.
        /// Returns false, and logs once, when the hook isn't available or <typeparamref name="TBehaviour"/> (or a base) has
        /// no method of that name with the RPC handler signature; report the feature as off then.
        /// </summary>
        public static bool Guard<TBehaviour>(string handler, Func<TBehaviour, ModRpcCall, bool> before) where TBehaviour : Component
        {
            if (before == null) throw new ArgumentNullException(nameof(before));
            return RpcHook.AddGuard(typeof(TBehaviour), handler, (b, call) => before((TBehaviour)b, call));
        }

        /// <summary>The guarded call being handled on this thread, or null. Unguarded RPCs don't appear. Nested calls stack and unwind.</summary>
        public static ModRpcCall Current => RpcHook.Current;

        /// <summary>The number the game gave the RPC handled by handler on behaviour's network object (for Send and SendTo), or -1.</summary>
        public static int NumberOf(Component behaviour, string handler) => RpcHook.NumberOf(behaviour, handler);

        /// <summary>
        /// Sends RPC number <paramref name="rpc"/> on <paramref name="behaviour"/>'s network object. Arguments are what the
        /// game's handler reads: primitives, strings, <see cref="Guid"/>, Unity value types, <c>byte[]</c> and
        /// <c>ArraySegment&lt;byte&gt;</c> convert; anything else must already be a game object. False if it couldn't be sent.
        /// </summary>
        public static bool Send(Component behaviour, byte rpc, ModRpcTarget to, params object[] args)
            => RpcHook.Send(behaviour, rpc, to, args);

        /// <summary>
        /// As <see cref="Send"/>, to one connection: <paramref name="connectionId"/> is a <see cref="ModPeer.ConnectionId"/>
        /// or <see cref="ModPlayer.ConnectionId"/> (on the host; a client can reach only the host).
        /// </summary>
        public static bool SendTo(Component behaviour, byte rpc, uint connectionId, params object[] args)
            => RpcHook.SendTo(behaviour, rpc, connectionId, args);
    }

    /// <summary>One guarded RPC call. Valid only while the call runs: don't keep it.</summary>
    public sealed class ModRpcCall
    {
        internal ModRpcCall() { }

        /// <summary>The handler's behaviour.</summary>
        public Component Behaviour { get; internal set; }
        /// <summary>The handler's method name, for example "ServerSpawnProp".</summary>
        public string Handler { get; internal set; }
        /// <summary>The RPC's index on its network object.</summary>
        public byte Rpc { get; internal set; }
        /// <summary>The sender's connection id: the same number as <see cref="ModPeer.ConnectionId"/> and <see cref="ModPlayer.ConnectionId"/>.</summary>
        public uint SenderId { get; internal set; }
        /// <summary>The sender's name as the game has it ("" when unknown).</summary>
        public string SenderName { get; internal set; } = "";
        /// <summary>True when the host sent it (including the host's own calls).</summary>
        public bool FromHost { get; internal set; }
        /// <summary>True for this machine's own calls (the host calling its own handler).</summary>
        public bool FromThisMachine { get; internal set; }
        /// <summary>The sender's toolkit peer; null for this machine and for a sender without ModdingToolkit.</summary>
        public ModPeer SenderPeer { get; internal set; }
        /// <summary>The game's connection object (HawkConnection), for mods that use game types.</summary>
        public object GameSender { get; internal set; }
        /// <summary>The request, read from its start by each guard. Null once the guards are done (in the handler and in <see cref="After"/>).</summary>
        public ModRpcPayload Payload { get; internal set; }
        /// <summary>True when a guard dropped the call.</summary>
        public bool Dropped { get; internal set; }

        internal Action<ModRpcCall>[] afters;
        internal int afterCount;
        internal bool ended;

        /// <summary>
        /// Runs <paramref name="after"/> when the call ends: after the handler returns or throws, or once a guard dropped it.
        /// Callbacks run in reverse order of registration. Only while the call runs.
        /// </summary>
        public void After(Action<ModRpcCall> after)
        {
            if (after == null) throw new ArgumentNullException(nameof(after));
            if (ended) throw new InvalidOperationException("ModRpcCall.After: the call has ended");
            if (afters == null) afters = new Action<ModRpcCall>[2];
            else if (afterCount == afters.Length) Array.Resize(ref afters, afterCount * 2);
            afters[afterCount++] = after;
        }

        public override string ToString() => $"{Handler} #{Rpc} from {SenderName} ({SenderId}{(FromThisMachine ? ", this machine" : FromHost ? ", host" : "")}){(Dropped ? ", dropped" : "")}";
    }

    /// <summary>
    /// The request of a guarded RPC, read through the game's reader. Each guard starts at the beginning, and the handler
    /// still gets the whole request. Valid only inside a guard; the game reuses its readers.
    /// </summary>
    public sealed class ModRpcPayload
    {
        private readonly RpcHook.Reader r;
        internal ModRpcPayload(RpcHook.Reader reader) { r = reader; }

        public bool ReadBoolean() => r.Live().ReadBoolean();
        public byte ReadByte() => r.Live().ReadByte();
        public int ReadInt32() => r.Live().ReadInt32();
        public uint ReadUInt32() => r.Live().ReadUInt32();
        public uint ReadPackedUInt32() => r.Live().ReadPackedUInt32();
        public float ReadSingle() => r.Live().ReadSingle();
        public string ReadString() => r.Live().ReadString();
        public Guid ReadGuid() => r.Live().ReadGUID().ToGuid();
        public Vector3 ReadVector3() => r.Live().ReadVector3();
        /// <summary>The game's reader (HawkNetReader) for any other read; null once the guards are done.</summary>
        public object GameReader => r.Valid ? r.Game : null;
    }

    /// <summary>Who receives a sent RPC (the game's RPCRecievers values).</summary>
    public enum ModRpcTarget : byte
    {
        All = 0,
        Others = 1,
        Owner = 2,
        Server = 3,
        AllBuffered = 6,
        OthersBuffered = 7,
    }
}
