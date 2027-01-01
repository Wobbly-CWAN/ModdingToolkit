using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ModdingToolkit
{
    /// <summary>
    /// Host-to-client sync of per-world settings (D41). The authority sends, a client with the toolkit applies; only the host's
    /// messages are accepted. Offline nothing is sent. A client never writes files.
    /// Channel "cwan.moddingtoolkit.world", each message at most 1000 bytes. str = ushort little-endian byte length + UTF-8;
    /// entry = str guid, str id (section + U+0001 + key), str value.
    /// Version 1 (0.3.0 to 0.4.0): byte 1, byte type, then for Values and Delta a run of entries to the end of the payload.
    ///   types: 1 Begin (starts a snapshot), 2 Values (part of a snapshot), 3 End (snapshot complete: apply),
    ///          4 Delta (apply now), 5 Clear (the world unloaded).
    ///   It assumes messages arrive in order. "Reliable" is unordered on the EOS exe and on LiteNetLib (toolkit-0.4.md), so a
    ///   late Begin or Delta can leave a client stale; version 2 fixes that.
    /// Version 2 (0.4.1): byte 2, byte type, uint seq (little-endian; the host's counter, +1 per snapshot or clear), then:
    ///   6 Snap: uint epoch (+1 per world the host loads), ushort part, ushort parts, entries. Every part has the same seq.
    ///   5 Clear: nothing more.
    ///   7 Head (host to client, every 5 s): the seq of the last snapshot or clear sent to that client.
    ///   8 Want (client to host): "I don't have seq N complete"; the host sends its last snapshot or clear to that client again.
    ///   Steam's send discards SendP2PPacket's result, so a full send queue loses a message without an error (custom-servers.md).
    ///   So the host paces version 2 messages per client (about 2 KB a frame), and Head and Want recover a lost one.
    ///   There are no deltas: a change sends the whole state again (queued from any thread, sent from the main thread at most
    ///   every 0.2 s, so several changes become one snapshot). A client applies a snapshot once all its parts are in, and only if
    ///   its seq is newer than the last one applied, so any arrival order ends in the newest state. Another epoch unloads first,
    ///   as the host did; the same epoch applies only the values whose text changed, as a delta did.
    /// The host sends version 2 to peers whose hello says ModdingToolkit 0.4.1 or later and version 1 to the rest; a client
    /// reads both.
    /// </summary>
    internal static partial class WorldFeature
    {
        private const string ChannelName = "cwan.moddingtoolkit.world";
        private const byte WireVersion = 1, TBegin = 1, TValues = 2, TEnd = 3, TDelta = 4, TClear = 5;
        private const byte WireVersion2 = 2, TSnap = 6, THead = 7, TWant = 8;
        private const int Header1 = 2, Header2 = 14, Clear2Length = 6;
        private const int MaxPending = 4 * 1024 * 1024;
        private static readonly Version FirstV2 = new Version(0, 4, 1);
        // Off until the two-PC test has run version 2 between machines (toolkit-0.4.md, "WorldSync wire version 2"). Reading
        // version 2 is always on; with this off, the host sends version 1 to everyone, as 0.4.0 did.
        private static bool SendV2 = false;   // not readonly: the self-test switches it on for its host-side checks

        private sealed class Entry { internal string Guid, Id, Value; }

        private static ModChannel chan;
        private static bool clientLoaded, versionLogged;
        // The host said it has no world loaded (arcade without a slot, for example), so there's nothing to wait for.
        private static bool hostNoWorld;

        /// <summary>
        /// A client in a game scene whose host has (or may have) the toolkit, before the host's world values arrived. Until then
        /// a world mark such as the achievements one isn't known.
        /// </summary>
        internal static bool WaitingForHost()
        {
            if (!ready || !NetFeature.IsOnlineClient() || clientLoaded || hostNoWorld) return false;
            if (NetFeature.HostToolkit() == PeerState.Absent) return false;
            return NetFeature.InWorldScene();
        }
        // Version 1: the snapshot being read, between Begin and End.
        private static Dictionary<string, Dictionary<string, string>> pendingSnap;
        private static int pendingBytes;
        private static readonly HashSet<uint> BadPeers = new HashSet<uint>();
        private static readonly HashSet<string> TooBig = new HashSet<string>();

        // Version 2, host: the counters. Changes (from any thread) wait in Changes for SyncFlush on the main thread, which sends
        // version 1 peers their deltas in order and version 2 peers one snapshot, at most every FlushInterval seconds.
        private static uint hostSeq, hostEpoch;
        private const float FlushInterval = 0.2f;
        private static float lastFlush = -1f;
        private static bool warnedFlush;
        private static readonly System.Collections.Concurrent.ConcurrentQueue<List<Entry>> Changes = new System.Collections.Concurrent.ConcurrentQueue<List<Entry>>();

        // Version 2, host, per client (main thread only): messages waiting to go, paced; the last snapshot or clear, for a Want;
        // when to send the next Head. A clear, a new world or a join replaces whatever of an older snapshot hasn't gone yet. A
        // change in the same world doesn't: it marks the outbox Dirty, and once the snapshot being sent has gone, one fresh
        // snapshot of the state then follows. Replacing it instead would starve a large snapshot while a value changes often.
        private sealed class Outbox
        {
            internal ModPeer Peer;
            internal readonly Queue<byte[]> Queue = new Queue<byte[]>();
            internal List<byte[]> Last; internal uint LastSeq;
            internal float NextHead, LastWant = -100f;
            internal bool Dirty;
        }
        private static readonly Dictionary<uint, Outbox> Outboxes = new Dictionary<uint, Outbox>();
        private const int FrameBudget = 2048;          // bytes per client per frame; at least one message always goes
        private const float HeadInterval = 5f, WantInterval = 2f;

        // Version 2, client: the newest seq applied (snapshot or clear), the epoch of the snapshot applied, and snapshots whose
        // parts are still arriving, by seq. Reliable delivery brings every part in the end, so an incomplete one is only dropped
        // once a newer snapshot or clear is applied, or the session ends.
        private sealed class Partial { internal ushort Parts; internal uint Epoch; internal int Bytes; internal readonly Dictionary<ushort, List<Entry>> Got = new Dictionary<ushort, List<Entry>>(); }
        private static uint applied, appliedEpoch;
        private static readonly SortedDictionary<uint, Partial> Partials = new SortedDictionary<uint, Partial>();
        // Snapshots refused for size: their later parts are ignored too.
        private static readonly HashSet<uint> Refused = new HashSet<uint>();
        private static bool warnedTooBig;
        private static int wantsSent; private static uint lastWant;   // read by the self-test

        private static void SyncInit(ModdingToolkitPlugin plugin)
        {
            try
            {
                chan = NetFeature.Channel(plugin, ChannelName);
                chan.Received += OnReceived;
                chan.PeerJoined += OnPeerJoined;
                NetFeature.PeerLeft += OnPeerLeft;
            }
            catch (Exception e) { chan = null; Warn("host-to-client sync is off: " + e.Message); }
        }

        // ---- host side ----

        private static bool CanSend() => chan != null && NetFeature.IsAuthority() && NetFeature.InSession() && !NetFeature.IsOffline();

        /// <summary>Whether the peer reads version 2: its hello says ModdingToolkit 0.4.1 or later.</summary>
        private static bool Speaks2(ModPeer p) => SendV2 && Speaks2(NetFeature.ToolkitVersionOf(p));

        private static bool Speaks2(string version)
        {
            var s = version ?? "";
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);
            return Version.TryParse(s, out var v) && v >= FirstV2;
        }

        /// <summary>The clients that opened the world channel, now.</summary>
        private static List<ModPeer> Clients()
        {
            var res = new List<ModPeer>();
            foreach (var p in NetFeature.Peers()) if (p != null && !p.IsHost && p.HasChannel(ChannelName)) res.Add(p);
            return res;
        }

        private static void OnPeerJoined(ModPeer peer)
        {
            if (peer == null || peer.IsHost || !CanSend()) return;
            if (loadedSlot == 0)
            {
                // Tell it there's no world, so it doesn't wait for values that never come.
                try { SendClear(new List<ModPeer> { peer }); }
                catch (Exception e) { Warn("sending the no-world note failed: " + e.Message); }
                return;
            }
            HostSendSnapshot(peer);
        }

        /// <summary>Full snapshot of every file the host holds, to one peer or (null) to all clients.</summary>
        private static void HostSendSnapshot(ModPeer to)
        {
            try
            {
                if (!CanSend()) return;
                // To everyone: the snapshot carries the current state, so changes queued before it are superseded (and on a world
                // load they belong to the world before). Drained before the values are read, so a change made meanwhile stays queued.
                if (to == null) while (Changes.TryDequeue(out _)) { }
                var targets = to == null ? Clients() : new List<ModPeer> { to };
                int n = SendSnapshot(targets, true);
                Log($"sent the world's settings to {(to == null ? "all clients" : to.ToString())} ({n} values)");
            }
            catch (Exception e) { Warn("sending the snapshot failed: " + e.Message); }
        }

        /// <summary>A file that joined a loaded world late (its mod called For after the load): send its values.</summary>
        private static void HostSendFile(FileState st)
        {
            try
            {
                if (!CanSend()) return;
                var entries = Effective(st);
                if (entries.Count > 0) Changes.Enqueue(entries);
            }
            catch (Exception e) { Warn("sending a file's values failed: " + e.Message); }
        }

        private static void HostSendDelta(FileState st, string id)
        {
            try
            {
                if (!CanSend() || !st.Active) return;
                // A bound setting sends what the host uses, which differs from the file's text when that value isn't accepted.
                string v = st.BoundById.TryGetValue(id, out var b) ? b.CurrentRaw() : st.Raw.TryGetValue(id, out var raw) ? raw : null;
                if (v == null) return;
                v = WireValue(st, id, v);
                // The value as of now; sent from the main thread (SyncFlush), where the peer list may be read.
                Changes.Enqueue(new List<Entry> { new Entry { Guid = st.Guid, Id = id, Value = v } });
            }
            catch (Exception e) { Warn("sending a changed value failed: " + e.Message); }
        }

        /// <summary>
        /// Every frame, on the main thread: queued changes go to version 1 clients as deltas, in order, and to version 2 clients as
        /// one snapshot of the current state. At most every <see cref="FlushInterval"/> seconds, so a value written every frame
        /// doesn't send the whole state every frame.
        /// </summary>
        private static void SyncFlush()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (Outboxes.Count > 0) PumpOutboxes(now);
            if (Changes.IsEmpty) return;
            if (lastFlush >= 0f && now - lastFlush < FlushInterval) return;
            lastFlush = now;
            var batch = new List<Entry>();
            while (Changes.TryDequeue(out var c)) batch.AddRange(c);
            try
            {
                if (!CanSend() || loadedSlot == 0) return;
                var clients = Clients();
                var v1 = clients.Where(p => !Speaks2(p)).ToList();
                if (v1.Count > 0)
                {
                    var msgs = Pack(TDelta, batch);
                    foreach (var p in v1) foreach (var m in msgs) chan.SendTo(p, m);
                }
                FlushTo2(clients.Where(Speaks2).ToList());
            }
            catch (Exception e)
            {
                // A failure here would leave clients stale; say so once. The next change, or a world load, sends the state again.
                if (!warnedFlush) { warnedFlush = true; Warn("sending changed settings failed: " + e.Message); }
            }
        }

        /// <summary>Same-world changes to version 2 clients: a snapshot now to the idle ones; the busy ones get theirs after.</summary>
        private static void FlushTo2(List<ModPeer> v2)
        {
            var idle = new List<ModPeer>();
            foreach (var p in v2)
            {
                if (Outboxes.TryGetValue(p.ConnectionId, out var ob) && ob.Peer == p && ob.Queue.Count > 0) ob.Dirty = true;
                else idle.Add(p);
            }
            if (idle.Count > 0) SendSnapshot(idle, false);
        }

        /// <summary>A snapshot to these peers, each in its own version; returns the number of values.</summary>
        private static int SendSnapshot(List<ModPeer> targets, bool v1Too)
        {
            var entries = new List<Entry>();
            foreach (var st in ByGuid.Values)
                if (st.Active) entries.AddRange(Effective(st));
            List<byte[]> v1 = null, v2 = null;
            if (targets.Any(Speaks2))
            {
                try { v2 = Snap2(entries); }
                catch (Exception e) { Warn("the world's settings can't go to clients with ModdingToolkit 0.4.1 or later: " + e.Message); }
            }
            if (v1Too && targets.Any(p => !Speaks2(p)))
            {
                v1 = new List<byte[]> { new[] { WireVersion, TBegin } };
                v1.AddRange(Pack(TValues, entries));
                v1.Add(new[] { WireVersion, TEnd });
            }
            foreach (var p in targets)
            {
                if (Speaks2(p)) { if (v2 != null) Queue2(p, v2); }
                else if (v1 != null) foreach (var m in v1) chan.SendTo(p, m);
            }
            return entries.Count;
        }

        /// <summary>Queues a version 2 snapshot or clear for one client, replacing what of an older one is still waiting.</summary>
        private static void Queue2(ModPeer p, List<byte[]> msgs)
        {
            if (p == null || msgs == null || msgs.Count == 0) return;
            if (!Outboxes.TryGetValue(p.ConnectionId, out var ob) || ob.Peer != p) Outboxes[p.ConnectionId] = ob = new Outbox { Peer = p };
            ob.Queue.Clear();
            ob.Dirty = false;   // what's queued now is the current state
            foreach (var m in msgs) ob.Queue.Enqueue(m);
            ob.Last = msgs; ob.LastSeq = U32(msgs[0], 2);
            ob.NextHead = UnityEngine.Time.realtimeSinceStartup + HeadInterval;
        }

        /// <summary>Every frame: up to <see cref="FrameBudget"/> bytes to each client; a Head to each idle one every 5 s.</summary>
        private static void PumpOutboxes(float now)
        {
            List<ModPeer> fresh = null;
            foreach (var ob in Outboxes.Values.ToList())
            {
                try
                {
                    int sent = 0;
                    while (ob.Queue.Count > 0 && (sent == 0 || sent + ob.Queue.Peek().Length <= FrameBudget))
                    {
                        var m = ob.Queue.Dequeue();
                        chan.SendTo(ob.Peer, m);
                        sent += m.Length;
                    }
                    // The Head comes 5 s after the last part went: sent in the same frame, it could arrive before that part (EOS
                    // doesn't keep order between packets) and ask for the whole snapshot again.
                    if (sent > 0 && ob.Queue.Count == 0) ob.NextHead = now + HeadInterval;
                    if (ob.Dirty && ob.Queue.Count == 0) { ob.Dirty = false; (fresh = fresh ?? new List<ModPeer>()).Add(ob.Peer); }
                    if (ob.Queue.Count == 0 && ob.LastSeq != 0 && now >= ob.NextHead)
                    {
                        var head = new byte[6]; head[0] = WireVersion2; head[1] = THead; PutU32(head, 2, ob.LastSeq);
                        chan.SendTo(ob.Peer, head);
                        ob.NextHead = now + HeadInterval;
                    }
                }
                catch (Exception e) { if (!warnedFlush) { warnedFlush = true; Warn("sending to a client failed: " + e.Message); } }
            }
            // Clients that got changes while a snapshot was going: one snapshot of the state now (a world unload queues a clear,
            // which clears Dirty, so this only runs in a loaded world).
            if (fresh != null && loadedSlot != 0)
            {
                try { SendSnapshot(fresh, false); }
                catch (Exception e) { if (!warnedFlush) { warnedFlush = true; Warn("sending changed settings failed: " + e.Message); } }
            }
        }

        /// <summary>A client's message to the host: only Want, from a client the host sends version 2 to.</summary>
        private static void HostReceived(ModPeer from, byte[] d)
        {
            if (!SendV2 || d == null || d.Length < 6 || d[0] != WireVersion2 || d[1] != TWant) return;
            if (!Outboxes.TryGetValue(from.ConnectionId, out var ob) || ob.Peer != from || ob.Last == null || ob.Queue.Count > 0) return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - ob.LastWant < WantInterval) return;   // a client asking too often gets one resend per interval
            ob.LastWant = now;
            foreach (var m in ob.Last) ob.Queue.Enqueue(m);
            ob.NextHead = now + HeadInterval;
        }

        /// <summary>
        /// What clients should hold for this file: the host's current value of every bound setting (which is the file's value,
        /// or the default when the file has none or a value the setting doesn't accept), plus every unbound value in the file.
        /// Otherwise a client would fall back to its own default or its own reading of the file's text, which can differ.
        /// </summary>
        private static List<Entry> Effective(FileState st)
        {
            var entries = new List<Entry>();
            foreach (var kv in st.Raw) if (!st.BoundById.ContainsKey(kv.Key)) entries.Add(new Entry { Guid = st.Guid, Id = kv.Key, Value = WireValue(st, kv.Key, kv.Value) });
            foreach (var kv in st.BoundById)
            {
                string v;
                try { v = kv.Value.CurrentRaw(); } catch { continue; }
                if (v != null) entries.Add(new Entry { Guid = st.Guid, Id = kv.Key, Value = WireValue(st, kv.Key, v) });
            }
            return entries;
        }

        /// <summary>
        /// What joined PCs are told a value is. During a game mode cheats read as off: the toolkit's own switch, and the
        /// activation of every file that follows it, which is what an older toolkit there goes by. Nothing saved changes.
        /// </summary>
        private static string WireValue(FileState st, string id, string value) =>
            GameModeFeature.State != null && IsCheatsValue(st, id) ? "false" : value;

        private static bool IsCheatsValue(FileState st, string id) =>
            st.Guid == ModdingToolkitPlugin.PluginGuid && id == Id("Cheats", "On") || st.CheatsSwitch && id == Id("Toolkit", "Active");

        /// <summary>
        /// Queues the cheats values of every loaded file again, as one list: an older toolkit hears of a change once, and a
        /// message can get lost.
        /// </summary>
        internal static void ResendCheats()
        {
            try
            {
                if (!CanSend()) return;
                var entries = new List<Entry>();
                foreach (var st in ByGuid.Values)
                {
                    if (!st.Active) continue;
                    foreach (var e in Effective(st)) if (IsCheatsValue(st, e.Id)) entries.Add(e);
                }
                if (entries.Count > 0) Changes.Enqueue(entries);
            }
            catch (Exception e) { Warn("sending the cheats values again failed: " + e.Message); }
        }

        private static void HostSendClear()
        {
            while (Changes.TryDequeue(out _)) { }
            try { if (CanSend()) SendClear(Clients()); }
            catch (Exception e) { Warn("sending the world clear failed: " + e.Message); }
        }

        private static void SendClear(List<ModPeer> targets)
        {
            byte[] v2 = null;
            foreach (var p in targets)
            {
                if (!Speaks2(p)) { chan.SendTo(p, new[] { WireVersion, TClear }); continue; }
                if (v2 == null) { v2 = new byte[Clear2Length]; v2[0] = WireVersion2; v2[1] = TClear; PutU32(v2, 2, ++hostSeq); }
                Queue2(p, new List<byte[]> { v2 });
            }
        }

        /// <summary>A version 2 snapshot: one seq for all its parts, the world's epoch, the parts numbered.</summary>
        private static List<byte[]> Snap2(List<Entry> entries)
        {
            var bodies = Chunks(entries, Header2);
            if (bodies.Count == 0) bodies.Add(new List<byte>());   // an empty world still says so
            if (bodies.Count > ushort.MaxValue || bodies.Sum(b => b.Count) > MaxPending)
                throw new InvalidOperationException($"they are over {MaxPending / 1024} KB ({bodies.Count} messages), more than a client takes");
            uint seq = ++hostSeq;
            var res = new List<byte[]>();
            for (int i = 0; i < bodies.Count; i++)
            {
                var m = new byte[Header2 + bodies[i].Count];
                m[0] = WireVersion2; m[1] = TSnap;
                PutU32(m, 2, seq); PutU32(m, 6, hostEpoch); PutU16(m, 10, (ushort)i); PutU16(m, 12, (ushort)bodies.Count);
                bodies[i].CopyTo(m, Header2);
                res.Add(m);
            }
            return res;
        }

        /// <summary>Version 1 messages of one type, entries packed to at most MaxPayload bytes each.</summary>
        private static List<byte[]> Pack(byte type, List<Entry> entries)
        {
            var res = new List<byte[]>();
            foreach (var body in Chunks(entries, Header1))
            {
                var m = new byte[Header1 + body.Count];
                m[0] = WireVersion; m[1] = type;
                body.CopyTo(m, Header1);
                res.Add(m);
            }
            return res;
        }

        /// <summary>Entries split into bodies that fit one message after a header. An entry too big for one message is logged and left out.</summary>
        private static List<List<byte>> Chunks(List<Entry> entries, int header)
        {
            var res = new List<List<byte>>();
            var buf = new List<byte>();
            foreach (var e in entries)
            {
                var b = new List<byte>();
                bool fits = PutStr(b, e.Guid) & PutStr(b, e.Id) & PutStr(b, e.Value);
                if (!fits || b.Count + header > ModChannel.MaxPayload)
                {
                    if (TooBig.Add(header + "|" + e.Guid + e.Id)) Warn($"{e.Guid}: a value of {e.Id.Replace('\u0001', '.')} is {b.Count} bytes, over the {ModChannel.MaxPayload - header} byte limit of one message; not sent to clients");
                    continue;
                }
                if (buf.Count > 0 && header + buf.Count + b.Count > ModChannel.MaxPayload) { res.Add(buf); buf = new List<byte>(); }
                buf.AddRange(b);
            }
            if (buf.Count > 0) res.Add(buf);
            return res;
        }

        /// <summary>Appends a length-prefixed string. False when it's too long for the prefix; the entry is then left out.</summary>
        private static bool PutStr(List<byte> b, string s)
        {
            var u = Encoding.UTF8.GetBytes(s ?? "");
            bool ok = u.Length <= ushort.MaxValue;
            if (!ok) u = new byte[0];
            b.Add((byte)(u.Length & 0xFF)); b.Add((byte)(u.Length >> 8));
            b.AddRange(u);
            return ok;
        }

        private static void PutU32(byte[] b, int at, uint v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
        private static void PutU16(byte[] b, int at, ushort v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
        private static uint U32(byte[] b, int at) => (uint)(b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24);
        private static ushort U16(byte[] b, int at) => (ushort)(b[at] | b[at + 1] << 8);

        // ---- client side ----

        private static void OnPeerLeft(ModPeer peer)
        {
            if (peer != null) Outboxes.Remove(peer.ConnectionId);
            if (peer == null || !peer.IsHost) return;
            ForgetV2();
            UnloadClient("the host left");
        }

        private static void ClientSessionReset()
        {
            Outboxes.Clear();   // the host side's, too: every session change starts over
            BadPeers.Clear();
            hostNoWorld = false;
            ForgetV2();
            UnloadClient("the session changed");
        }

        private static void ForgetV2() { applied = 0; appliedEpoch = 0; Partials.Clear(); Refused.Clear(); }

        private static void OnReceived(ModPeer from, byte[] d)
        {
            try
            {
                // The host takes only a client's Want; a client takes only the host's messages.
                if (from == null) return;
                if (NetFeature.IsAuthority()) { if (!from.IsHost) HostReceived(from, d); return; }
                if (!from.IsHost || !NetFeature.IsOnlineClient()) return;
                Handle(from, d);
            }
            catch (Exception e) { Bad(from, e.Message); }
        }

        /// <summary>A message from the host, past the checks on who sent it. The self-test calls this directly, offline.</summary>
        private static void Handle(ModPeer from, byte[] d)
        {
            try
            {
                if (d == null || d.Length < 2) { Bad(from, "message too short"); return; }
                if (d[0] == WireVersion2) { OnReceived2(from, d); return; }
                if (d[0] != WireVersion)
                {
                    if (!versionLogged) { versionLogged = true; Warn($"the host sent world settings in format version {d[0]}; this toolkit speaks {WireVersion} and {WireVersion2}. Update ModdingToolkit on both machines."); }
                    return;
                }
                switch (d[1])
                {
                    case TBegin: pendingSnap = new Dictionary<string, Dictionary<string, string>>(); pendingBytes = 0; hostNoWorld = false; break;
                    case TValues: OnValues(Parse(d, Header1)); break;
                    case TEnd: OnEnd(); break;
                    case TDelta: OnDelta(Parse(d, Header1)); break;
                    case TClear: hostNoWorld = true; UnloadClient("the host has no world loaded"); break;
                    default: Bad(from, "unknown message type " + d[1]); break;
                }
            }
            catch (Exception e) { Bad(from, e.Message); }
        }

        private static void Bad(ModPeer from, string why)
        {
            if (BadPeers.Add(from.ConnectionId)) Warn($"dropped a malformed world settings message from {from}: {why}");
        }

        private static bool warnedBadEntry;

        private static List<Entry> Parse(byte[] d, int start)
        {
            var res = new List<Entry>();
            int pos = start;
            while (pos < d.Length)
            {
                var e = new Entry { Guid = ReadStr(d, ref pos), Id = ReadStr(d, ref pos), Value = ReadStr(d, ref pos) };
                if (e.Guid.Length == 0 || e.Id.IndexOf('\u0001') <= 0) { if (!warnedBadEntry) { warnedBadEntry = true; Warn("skipped a world setting with no mod id or section from the host"); } continue; }   // skip it, keep the rest
                res.Add(e);
            }
            return res;
        }

        private static string ReadStr(byte[] d, ref int pos)
        {
            if (pos + 2 > d.Length) throw new FormatException("truncated");
            int n = d[pos] | (d[pos + 1] << 8); pos += 2;
            if (pos + n > d.Length) throw new FormatException("truncated");
            var s = Encoding.UTF8.GetString(d, pos, n); pos += n;
            return s;
        }

        // ---- version 1 ----

        private static void OnValues(List<Entry> entries)
        {
            if (pendingSnap == null) return;   // no Begin seen: not part of a snapshot we are reading
            foreach (var e in entries)
            {
                pendingBytes += e.Guid.Length + e.Id.Length + e.Value.Length + 16;
                if (pendingBytes > MaxPending) { pendingSnap = null; Warn("the host's world settings are over " + MaxPending / 1024 + " KB; ignoring them"); return; }
                PutPending(e);
            }
        }

        private static void PutPending(Entry e)
        {
            if (!pendingSnap.TryGetValue(e.Guid, out var m)) pendingSnap[e.Guid] = m = new Dictionary<string, string>();
            m[e.Id] = e.Value;
        }

        private static void OnEnd()
        {
            var snap = pendingSnap; pendingSnap = null;
            if (snap == null) return;
            ApplySnapshot(snap, true);
        }

        private static void OnDelta(List<Entry> entries)
        {
            foreach (var e in entries)
            {
                if (pendingSnap != null) PutPending(e);   // a delta in the middle of a snapshot is part of it too
                if (!clientLoaded) continue;
                if (!ByGuid.TryGetValue(e.Guid, out var st)) ByGuid[e.Guid] = st = new FileState { Guid = e.Guid, Active = true };
                st.Raw[e.Id] = e.Value;
                if (st.BoundById.TryGetValue(e.Id, out var b))
                {
                    var fire = new List<Action>();
                    b.Apply(e.Value, true, fire);
                    foreach (var a in fire) a();
                }
            }
        }

        // ---- version 2 ----

        private static void OnReceived2(ModPeer from, byte[] d)
        {
            if (d.Length < Clear2Length) { Bad(from, "message too short"); return; }
            uint seq = U32(d, 2);
            if (d[1] == THead)
            {
                // The host's last snapshot or clear for this client. Newer than what's applied: a part (or all of it) went missing.
                // A snapshot refused for size isn't asked for: it would only be refused again.
                if (seq > applied && !Refused.Contains(seq)) SendWant(seq);
                return;
            }
            if (seq <= applied) return;   // older than what this client holds: superseded
            switch (d[1])
            {
                case TClear:
                    applied = seq;
                    DropPartials(seq);
                    hostNoWorld = true;
                    UnloadClient("the host has no world loaded");
                    break;
                case TSnap:
                    if (d.Length < Header2) { Bad(from, "message too short"); return; }
                    uint epoch = U32(d, 6);
                    ushort part = U16(d, 10), parts = U16(d, 12);
                    if (parts == 0 || part >= parts) { Bad(from, $"snapshot part {part} of {parts}"); return; }
                    if (Refused.Contains(seq)) return;
                    var entries = Parse(d, Header2);
                    if (!Partials.TryGetValue(seq, out var p)) Partials[seq] = p = new Partial { Parts = parts, Epoch = epoch };
                    if (p.Parts != parts || p.Epoch != epoch) { Bad(from, "snapshot parts disagree"); return; }
                    if (p.Got.ContainsKey(part)) return;
                    p.Got[part] = entries;
                    foreach (var e in entries) p.Bytes += e.Guid.Length + e.Id.Length + e.Value.Length + 16;
                    if (!FitPending(seq)) return;
                    if (p.Got.Count < parts) return;
                    var snap = new Dictionary<string, Dictionary<string, string>>();
                    for (ushort i = 0; i < parts; i++)
                        foreach (var e in p.Got[i])
                        {
                            if (!snap.TryGetValue(e.Guid, out var m)) snap[e.Guid] = m = new Dictionary<string, string>();
                            m[e.Id] = e.Value;
                        }
                    applied = seq;
                    DropPartials(seq);
                    hostNoWorld = false;
                    // Another world on the host: unload first, as the host did (its Clear may still be on the way, and is older).
                    if (clientLoaded && epoch != appliedEpoch) UnloadClient("the host loaded another world");
                    // The first values, or another world: a full load. The same world again: only what changed.
                    bool full = !clientLoaded;
                    appliedEpoch = epoch;
                    ApplySnapshot(snap, full);
                    break;
                default: Bad(from, "unknown message type " + d[1]); break;
            }
        }

        private static void SendWant(uint seq)
        {
            var m = new byte[6]; m[0] = WireVersion2; m[1] = TWant; PutU32(m, 2, seq);
            wantsSent++; lastWant = seq;
            chan?.SendToHost(m);
        }

        private static void DropPartials(uint upTo)
        {
            foreach (var k in Partials.Keys.Where(k => k <= upTo).ToList()) Partials.Remove(k);
            Refused.RemoveWhere(k => k <= upTo);
        }

        /// <summary>
        /// Keeps the pending parts under <see cref="MaxPending"/>. Older snapshots go first: the newer one supersedes them, and
        /// every part of it arrives in the end. False when this snapshot alone is too big: it's refused, later parts included.
        /// </summary>
        private static bool FitPending(uint seq)
        {
            while (Partials.Values.Sum(x => x.Bytes) > MaxPending)
            {
                uint oldest = Partials.Keys.First();
                if (oldest == seq) break;
                Partials.Remove(oldest);
            }
            if (Partials.Values.Sum(x => x.Bytes) <= MaxPending) return true;
            Partials.Remove(seq); Refused.Add(seq);
            if (!warnedTooBig) { warnedTooBig = true; Warn("the host's world settings are over " + MaxPending / 1024 + " KB; ignoring them"); }
            return false;
        }

        /// <summary>
        /// The host's values replace this client's. <paramref name="full"/>: a world load, as on the host (Changed for differences,
        /// then WorldChanged for every file). Otherwise an update of the same world: Changed for differences only, as a delta did.
        /// </summary>
        private static void ApplySnapshot(Dictionary<string, Dictionary<string, string>> snap, bool full)
        {
            if (loadedSlot != 0) { Warn("ignored the host's world settings: this machine still has its own world loaded"); return; }
            foreach (var g in snap.Keys)
                if (!ByGuid.ContainsKey(g)) ByGuid[g] = new FileState { Guid = g };   // a mod that calls For later still finds its values
            clientLoaded = true;
            foreach (var st in new List<FileState>(ByGuid.Values))
            {
                var old = new Dictionary<string, string>(st.Raw);
                st.Raw.Clear();
                if (snap.TryGetValue(st.Guid, out var m)) foreach (var kv in m) st.Raw[kv.Key] = kv.Value;
                st.Active = true; st.Slot = 0; st.Dirty = false; st.Path = st.TmpPath = null;
                var fire = new List<Action>();
                foreach (var b in st.Bound.ToArray())
                {
                    string id = Id(b.Section, b.Key);
                    string now = st.Raw.TryGetValue(id, out var raw) ? raw : null;
                    // An update touches only the values whose text changed, as a delta did; a load applies them all.
                    if (!full && (old.TryGetValue(id, out var was) ? was : null) == now) continue;
                    b.Apply(now, true, fire);
                }
                if (full) Finish(st, fire);
                else foreach (var a in fire) a();
            }
            if (full) Log("received the host's world settings");
        }

        /// <summary>Back to defaults: Changed for differences, WorldChanged. Also forgets a half-received version 1 snapshot.</summary>
        private static void UnloadClient(string why)
        {
            pendingSnap = null;
            if (!clientLoaded) return;
            clientLoaded = false;
            foreach (var st in new List<FileState>(ByGuid.Values))
            {
                var fire = new List<Action>();
                st.Active = false; st.Raw.Clear(); st.Slot = 0;
                foreach (var b in st.Bound.ToArray()) b.Apply(null, false, fire);
                Finish(st, fire);
            }
            // States only the snapshot created have no mod behind them; drop them so a later authority load does not trip over them.
            foreach (var st in new List<FileState>(ByGuid.Values)) if (st.File == null) ByGuid.Remove(st.Guid);
            Log("the host's world settings were cleared (" + why + ")");
        }
    }
}
