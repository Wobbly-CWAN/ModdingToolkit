using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>
    /// The mod channel's protocol, apart from the game (D62; knowledge/toolkit-0.4.md, "Message layer"): peer records,
    /// the hello and its capability block, one epoch per connection, which frame a send uses, frames that beat the
    /// hello, and the message engine's links. NetFeature is the glue to the game (GameNet, the main thread, events). No
    /// Unity, BepInEx or game types, so the offline tests run two of these against each other. Main thread only.
    /// </summary>
    internal sealed class NetCore
    {
        /// <summary>What the core needs from the machine it runs on.</summary>
        internal interface IEnv
        {
            double Now { get; }
            /// <summary>Hands a frame to the game's transport.</summary>
            void Send(uint conn, byte[] frame);
            bool IsAuthority { get; }
            bool IsClient { get; }
            bool IsOffline { get; }
            /// <summary>This machine's hello without the capability block: version, mods, sides, channels.</summary>
            NetWire.HelloInfo LocalInfo();
            /// <summary>The largest message a channel takes (its MaxMessageSize); 0 for a channel this machine doesn't have.</summary>
            int ReceiveCap(uint hash);
            uint NewEpoch();
            void Log(string message);
            void LogOnce(string key, string message);
        }

        internal sealed class Peer
        {
            internal uint Id; internal bool IsHost; internal string Name;
            internal NetWire.HelloInfo Info;
            internal uint RemoteEpoch; internal bool HasCaps;
            internal MsgEngine.Link Link;
            /// <summary>NetFeature's ModPeer.</summary>
            internal object Tag;
            internal bool Plain => Link != null && (Info.Caps & NetWire.CapPlain) != 0;
            internal bool Ordered => Link != null && Link.Ordered;
        }

        internal enum Sent { Queued, TooLarge, QueueFull, PeerTooOld, Closed }

        private readonly IEnv env;
        private readonly MsgEngine engine;
        private readonly FrameHold hold = new FrameHold();
        private readonly Dictionary<uint, Peer> peers = new Dictionary<uint, Peer>();
        private readonly Dictionary<uint, uint> epochs = new Dictionary<uint, uint>();   // this machine's epoch per connection

        /// <summary>A peer's hello arrived for the first time. Raised before its held frames are handled.</summary>
        internal Action<Peer> PeerReady;
        /// <summary>A later hello changed a known peer's channels or mods.</summary>
        internal Action<Peer> PeerUpdated;
        internal Action<Peer> PeerLeft;
        /// <summary>A whole message: the peer, the channel hash, the target NetworkId if any, the bytes.</summary>
        internal Action<Peer, uint, uint?, byte[]> Delivered;

        /// <summary>Advertise ORDERED in hellos (the hidden "ordered delivery" option). Set at session start.</summary>
        internal bool Ordered;
        /// <summary>Advertise a capability block at all. Off only in tests, to play a 0.4.3 peer.</summary>
        internal bool AdvertiseCaps = true;

        internal NetCore(IEnv env, MsgEngine.Settings settings = null)
        {
            this.env = env;
            engine = new MsgEngine(settings, () => env.Now, env.Send, OnDelivered, env.ReceiveCap, env.LogOnce);
        }

        internal MsgEngine Engine => engine;
        internal FrameHold Hold => hold;
        internal IEnumerable<Peer> Peers => peers.Values;
        internal int Count => peers.Count;
        internal Peer Find(uint id) => peers.TryGetValue(id, out var p) ? p : null;
        internal Peer Host() { foreach (var p in peers.Values) if (p.IsHost) return p; return null; }

        // ---- connections ----

        /// <summary>The authority accepted a connection: a fresh epoch, and its hello. A known id is a new connection.</summary>
        internal void Accepted(uint id)
        {
            Remove(id);
            hold.Release(id);   // frames held for an earlier connection with this id
            epochs[id] = env.NewEpoch();
            env.Send(id, NetWire.BuildHello(NetWire.Hello, HelloFor(id)));
        }

        internal void Gone(uint id)
        {
            hold.Release(id);
            epochs.Remove(id);
            Remove(id);
        }

        /// <summary>The session ended: every peer leaves, and nothing queued or held survives.</summary>
        internal void EndSession()
        {
            foreach (var id in new List<uint>(peers.Keys)) Remove(id);
            engine.Clear();
            hold.Clear();
            epochs.Clear();
        }

        private void Remove(uint id)
        {
            if (!peers.TryGetValue(id, out var p)) return;
            peers.Remove(id);
            engine.RemoveLink(p.Link);
            PeerLeft?.Invoke(p);
        }

        // ---- the hello ----

        private uint EpochFor(uint id)
        {
            if (!epochs.TryGetValue(id, out var e)) epochs[id] = e = env.NewEpoch();
            return e;
        }

        /// <summary>This machine's hello for one connection: the block carries the epoch toward it.</summary>
        internal NetWire.HelloInfo HelloFor(uint id)
        {
            var h = env.LocalInfo();
            if (!AdvertiseCaps) return h;
            h.HasCaps = true;
            h.Caps = NetWire.CapPlain | (Ordered ? NetWire.CapOrdered : 0);
            h.Epoch = EpochFor(id);
            int max = 0;
            foreach (var ch in h.Channels) max = Math.Max(max, env.ReceiveCap(NetWire.Hash(ch)));
            h.MaxMessage = (uint)Math.Max(max, MsgWire.MaxPlain);
            h.Window = (ushort)engine.Config.StreamWindow;
            return h;
        }

        /// <summary>A channel opened: every known peer gets this machine's current hello (as an ack, which nobody answers).</summary>
        internal void SendInfoToAll()
        {
            foreach (var p in new List<Peer>(peers.Values)) env.Send(p.Id, NetWire.BuildHello(NetWire.HelloAck, HelloFor(p.Id)));
        }

        // ---- frames in ----

        internal void OnFrame(uint id, bool fromHost, string name, byte[] frame)
        {
            if (!NetWire.TryHeader(frame, out var type, out var hash)) return;
            if (type == NetWire.Hello || type == NetWire.HelloAck) { OnHello(id, fromHost, name, frame, type); return; }
            if (type != NetWire.Data && type != NetWire.Message && type != NetWire.Ack) return;   // unknown types: newer toolkits
            if (!peers.TryGetValue(id, out var p))
            {
                // It beat the hello (the host's ack can trail the client's first message): held, handled once the peer is known.
                if (env.IsAuthority || env.IsClient) hold.Hold(id, fromHost, name, frame, env.Now);
                return;
            }
            Route(p, type, hash, frame);
        }

        private void Route(Peer p, byte type, uint hash, byte[] frame)
        {
            if (type == NetWire.Data) { Delivered?.Invoke(p, hash, null, NetWire.Slice(frame)); return; }
            if (p.Link == null) { env.LogOnce("nolink:" + p.Id, "dropped a type " + type + " frame from connection " + p.Id + ": its hello had no capability block"); return; }
            engine.OnFrame(p.Link, type, hash, frame);
        }

        private void OnDelivered(MsgEngine.Link l, uint hash, uint? target, byte[] data)
        {
            foreach (var p in peers.Values)
                if (p.Link == l) { Delivered?.Invoke(p, hash, target, data); return; }
        }

        private void OnHello(uint id, bool fromHost, string name, byte[] frame, byte type)
        {
            bool authority = env.IsAuthority, client = env.IsClient;
            // The authority takes answers from remote clients; a client takes the host's hello and later updates.
            if (authority ? (fromHost || env.IsOffline || type != NetWire.HelloAck) : (!client || !fromHost)) return;
            NetWire.HelloInfo info;
            try { info = NetWire.ParseHello(frame); }
            catch (Exception e) { env.Log("ignoring a malformed hello from connection " + id + ": " + e.Message); return; }

            // A client answers the host's hello, carrying its epoch toward the host. Nobody answers an ack, except the host's
            // one reply below, so nothing loops.
            if (client && type == NetWire.Hello) env.Send(id, NetWire.BuildHello(NetWire.HelloAck, HelloFor(id)));

            bool isNew = !peers.TryGetValue(id, out var p);
            if (!isNew && (p.Info.HasCaps != info.HasCaps || info.HasCaps && info.Epoch != p.Info.Epoch))
            {
                // The same id with another epoch: a new connection we weren't told about. Start it over.
                Remove(id);
                isNew = true;
            }
            if (isNew) p = new Peer { Id = id, IsHost = fromHost, Name = name };
            p.Info = info;
            if (isNew)
            {
                p.HasCaps = info.HasCaps && AdvertiseCaps;
                p.RemoteEpoch = info.Epoch;
                if (p.HasCaps)
                {
                    bool ordered = Ordered && (info.Caps & NetWire.CapOrdered) != 0;
                    p.Link = engine.AddLink(id, EpochFor(id), info.Epoch, ordered, info.Window, (int)Math.Min(int.MaxValue, info.MaxMessage));
                }
                peers[id] = p;
                // The hello this client answered may predate a channel the host opened since, so the host sends its current
                // info back once. The client never answers it.
                if (authority) env.Send(id, NetWire.BuildHello(NetWire.HelloAck, HelloFor(id)));
                PeerReady?.Invoke(p);
                foreach (var held in hold.Release(id))
                    if (peers.TryGetValue(id, out var still) && still == p && NetWire.TryHeader(held.Value, out var t, out var h)) Route(p, t, h, held.Value);
            }
            else PeerUpdated?.Invoke(p);
        }

        // ---- frames out ----

        /// <summary>
        /// One message to one peer, in the frame its capabilities allow: ordered when both machines advertise it, else
        /// plain, else version 1 Data (no target). Over 1000 bytes needs ordered.
        /// </summary>
        internal Sent Send(Peer p, uint hash, byte[] data, uint? target)
        {
            if (p == null || !peers.TryGetValue(p.Id, out var known) || known != p) return Sent.Closed;
            data = data ?? new byte[0];
            if (p.Ordered) return Map(engine.Enqueue(p.Link, hash, data, target));
            if (data.Length > MsgWire.MaxPlain) return Sent.PeerTooOld;
            if (p.Plain) return Map(engine.EnqueuePlain(p.Link, hash, data, target));
            env.Send(p.Id, NetWire.Frame(NetWire.Data, hash, data, data.Length));
            return Sent.Queued;
        }

        private static Sent Map(MsgEngine.Result r) =>
            r == MsgEngine.Result.Queued ? Sent.Queued : r == MsgEngine.Result.TooLarge ? Sent.TooLarge : r == MsgEngine.Result.QueueFull ? Sent.QueueFull : Sent.Closed;

        /// <summary>Every frame: the engine's sends, resends and acks, and held frames past their age.</summary>
        internal void Tick()
        {
            engine.Tick();
            hold.Prune(env.Now);
        }
    }
}
