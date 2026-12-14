using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>
    /// Ordered, recovered, paced delivery over the game's transports (D62; knowledge/toolkit-0.4.md, "Message layer").
    /// One <see cref="Link"/> per peer record; one stream per link and channel in each direction. Pure code with an
    /// injected clock and send function, so the offline tests drive it against a lossy fake network. Not thread-safe:
    /// the toolkit calls it on the main thread only.
    /// </summary>
    internal sealed class MsgEngine
    {
        internal sealed class Settings
        {
            internal int StreamWindow = 32;               // frames in flight per stream: the ack bitmap's reach
            internal int MaxUnackedBytes = 32 * 1024;     // per link
            internal double LinkRate = 64 * 1024, LinkBurst = 8 * 1024;
            internal double TotalRate = 192 * 1024, TotalBurst = 24 * 1024;
            internal long QueueCap = 2 * 1024 * 1024;     // bytes waiting to go out, per link
            internal double InitialRto = 1.0, MinRto = 0.5, MaxRto = 4.0;
            internal double AckDelay = 0.03;              // in-order data; holes and duplicates are acked at once
            internal double FastResendFactor = 1.25;
            internal int MaxMessage = 1024 * 1024;
        }

        internal enum Result { Queued, TooLarge, QueueFull, Closed }

        internal sealed class Link
        {
            internal readonly uint Conn, LocalEpoch, RemoteEpoch;
            internal readonly bool Ordered;
            internal readonly int RemoteWindow;
            /// <summary>The largest message the peer takes; a later hello can change it (a channel opened, MaxMessageSize).</summary>
            internal int RemoteMaxMessage;
            internal readonly Dictionary<uint, OutStream> Out = new Dictionary<uint, OutStream>();
            internal readonly List<OutStream> OutOrder = new List<OutStream>();
            internal readonly Dictionary<uint, InStream> In = new Dictionary<uint, InStream>();
            /// <summary>Plain frames (class 1) waiting for the pacer: built already, sent in order.</summary>
            internal readonly Queue<byte[]> Plain = new Queue<byte[]>();
            internal long PlainQueued;
            internal int Rr, Unacked;
            internal long Queued;
            internal double Tokens, Srtt = -1, Rttvar, Rto;
            internal double AckAt = double.MaxValue;
            internal bool Closed;
            internal int FramesSent, Resends, AcksSent, StaleDropped;

            internal Link(uint conn, uint localEpoch, uint remoteEpoch, bool ordered, int remoteWindow, int remoteMaxMessage, double rto, double burst)
            {
                Conn = conn; LocalEpoch = localEpoch; RemoteEpoch = remoteEpoch; Ordered = ordered;
                RemoteWindow = remoteWindow; RemoteMaxMessage = remoteMaxMessage; Rto = rto; Tokens = burst;
            }

            /// <summary>Bytes queued or in flight: what the outbox still has to deliver.</summary>
            internal long Pending => Queued + PlainQueued + Unacked;
            internal bool Idle { get { if (Plain.Count > 0) return false; foreach (var s in OutOrder) if (s.Pending.Count > 0 || s.Flight.Count > 0) return false; return true; } }
        }

        internal sealed class OutStream
        {
            internal uint Hash, NextSeq;
            /// <summary>The highest sequence an ack showed arrived: frames below it that are still in flight are holes.</summary>
            internal uint HighestAcked; internal bool AnyAcked;
            internal readonly Queue<PendingMsg> Pending = new Queue<PendingMsg>();
            internal readonly Dictionary<uint, Sent> Flight = new Dictionary<uint, Sent>();
            internal uint OldestUnacked { get { uint o = NextSeq; foreach (var k in Flight.Keys) if (k < o) o = k; return o; } }
        }

        internal sealed class PendingMsg { internal byte[] Data; internal uint? Target; internal int Offset; }
        internal sealed class Sent { internal byte[] Frame; internal double SentAt, Due; internal int Sends; }

        internal sealed class InStream
        {
            internal uint Hash, Next;
            internal readonly Dictionary<uint, byte[]> Buffer = new Dictionary<uint, byte[]>();
            internal byte[] Assembling; internal int Fill;
            internal bool InMessage, Skipping, Dirty;
            internal uint? Target;
        }

        private readonly Settings cfg;
        private readonly Func<double> clock;
        private readonly Action<uint, byte[]> send;
        private readonly Action<Link, uint, uint?, byte[]> deliver;
        private readonly Func<uint, int> receiveCap;
        private readonly Action<string, string> logOnce;
        private readonly List<Link> links = new List<Link>();
        private readonly List<MsgWire.AckEntry> ackScratch = new List<MsgWire.AckEntry>();
        private double totalTokens, lastTick = double.NaN;

        /// <param name="settings">Limits and timers; null for the defaults.</param>
        /// <param name="clock">Seconds, never going back.</param>
        /// <param name="send">Hands a frame to the transport for a connection id.</param>
        /// <param name="deliver">A whole message arrived: link, channel hash, target NetworkId if any, bytes.</param>
        /// <param name="receiveCap">The largest message a channel takes (its MaxMessageSize); 0 for a channel this machine doesn't have.</param>
        /// <param name="logOnce">Key, message: the caller logs each key once.</param>
        internal MsgEngine(Settings settings, Func<double> clock, Action<uint, byte[]> send, Action<Link, uint, uint?, byte[]> deliver, Func<uint, int> receiveCap, Action<string, string> logOnce)
        {
            cfg = settings ?? new Settings();
            this.clock = clock; this.send = send; this.deliver = deliver; this.receiveCap = receiveCap; this.logOnce = logOnce ?? ((k, m) => { });
            totalTokens = cfg.TotalBurst;
        }

        internal Settings Config => cfg;
        internal IReadOnlyList<Link> Links => links;

        /// <summary>A link for a peer whose hello carried a capability block. Ordered only when both machines advertise ORDERED.</summary>
        internal Link AddLink(uint conn, uint localEpoch, uint remoteEpoch, bool ordered, int remoteWindow, int remoteMaxMessage)
        {
            int window = remoteWindow <= 0 ? cfg.StreamWindow : Math.Min(cfg.StreamWindow, remoteWindow);
            int max = remoteMaxMessage <= 0 ? 0 : Math.Min(cfg.MaxMessage, remoteMaxMessage);
            var l = new Link(conn, localEpoch, remoteEpoch, ordered, window, max, cfg.InitialRto, cfg.LinkBurst);
            links.Add(l);
            return l;
        }

        /// <summary>A later hello from the same connection: its largest message may have changed.</summary>
        internal void UpdateRemote(Link l, int remoteMaxMessage)
        {
            if (l == null) return;
            l.RemoteMaxMessage = remoteMaxMessage <= 0 ? 0 : Math.Min(cfg.MaxMessage, remoteMaxMessage);
        }

        /// <summary>The peer left or the session ended: everything queued or in flight to it is dropped.</summary>
        internal void RemoveLink(Link l)
        {
            if (l == null) return;
            l.Closed = true;
            links.Remove(l);
        }

        internal void Clear() { foreach (var l in links) l.Closed = true; links.Clear(); }

        /// <summary>Queues a message on an ordered link. The bytes are kept, not copied: the caller must not change them.</summary>
        internal Result Enqueue(Link l, uint hash, byte[] data, uint? target)
        {
            if (l == null || l.Closed || !l.Ordered) return Result.Closed;
            data = data ?? new byte[0];
            if (data.Length > Math.Min(cfg.MaxMessage, l.RemoteMaxMessage)) return Result.TooLarge;
            if (l.Queued + l.PlainQueued + data.Length > cfg.QueueCap) return Result.QueueFull;
            if (!l.Out.TryGetValue(hash, out var s))
            {
                s = new OutStream { Hash = hash };
                l.Out[hash] = s; l.OutOrder.Add(s);
            }
            s.Pending.Enqueue(new PendingMsg { Data = data, Target = target });
            l.Queued += data.Length;
            return Result.Queued;
        }

        /// <summary>
        /// Queues a plain message (class 1: one frame, no sequence, delivered as the transport delivers) on any link, for
        /// the pacer. At most <see cref="MsgWire.MaxPlain"/> bytes. Plain frames go out before a tick's ordered frames.
        /// </summary>
        internal Result EnqueuePlain(Link l, uint hash, byte[] data, uint? target)
        {
            if (l == null || l.Closed) return Result.Closed;
            data = data ?? new byte[0];
            if (data.Length > MsgWire.MaxPlain) return Result.TooLarge;
            var frame = MsgWire.BuildPlain(hash, l.LocalEpoch, target, data, 0, data.Length);
            if (l.Queued + l.PlainQueued + frame.Length > cfg.QueueCap) return Result.QueueFull;
            l.Plain.Enqueue(frame);
            l.PlainQueued += frame.Length;
            return Result.Queued;
        }

        // ---- the clock ----

        internal void Tick()
        {
            double now = clock();
            double dt = double.IsNaN(lastTick) ? 0 : Math.Max(0, now - lastTick);
            lastTick = now;
            totalTokens = Math.Min(cfg.TotalBurst, totalTokens + cfg.TotalRate * dt);
            foreach (var l in links) l.Tokens = Math.Min(cfg.LinkBurst, l.Tokens + cfg.LinkRate * dt);
            // Fair start across links: rotate who goes first.
            int n = links.Count;
            for (int i = 0; i < n; i++)
            {
                var l = links[(i + tickRotor) % n];
                SendPlain(l);
                if (!l.Ordered) continue;
                Resend(l, now);
                SendNew(l, now);
                if (l.AckAt <= now) SendAcks(l);
            }
            if (n > 0) tickRotor = (tickRotor + 1) % n;
        }

        private int tickRotor;

        private bool Spend(Link l, int bytes)
        {
            if (l.Tokens < bytes || totalTokens < bytes) return false;
            l.Tokens -= bytes; totalTokens -= bytes;
            return true;
        }

        private void SendPlain(Link l)
        {
            while (l.Plain.Count > 0)
            {
                var f = l.Plain.Peek();
                if (!Spend(l, f.Length)) return;
                l.Plain.Dequeue();
                l.PlainQueued -= f.Length;
                send(l.Conn, f);
                l.FramesSent++;
            }
        }

        private double Backoff(Link l, int sends)
        {
            double t = l.Rto;
            for (int i = 1; i < sends && t < cfg.MaxRto; i++) t *= 2;
            return Math.Min(cfg.MaxRto, Math.Max(cfg.MinRto, t));
        }

        private void Resend(Link l, double now)
        {
            foreach (var s in l.OutOrder)
            {
                if (s.Flight.Count == 0) continue;
                var due = new List<uint>();
                foreach (var kv in s.Flight)
                    if (kv.Value.Due <= now || (s.AnyAcked && kv.Key < s.HighestAcked && l.Srtt > 0 && now - kv.Value.SentAt > cfg.FastResendFactor * l.Srtt))
                        due.Add(kv.Key);
                due.Sort();
                foreach (var seq in due)
                {
                    var f = s.Flight[seq];
                    if (!Spend(l, f.Frame.Length)) return;
                    send(l.Conn, f.Frame);
                    f.Sends++; f.SentAt = now; f.Due = now + Backoff(l, f.Sends);
                    l.Resends++; l.FramesSent++;
                }
            }
        }

        private void SendNew(Link l, double now)
        {
            int count = l.OutOrder.Count;
            if (count == 0) return;
            bool progress = true;
            while (progress)
            {
                progress = false;
                for (int k = 0; k < count; k++)
                {
                    var s = l.OutOrder[(l.Rr + k) % count];
                    if (s.Pending.Count == 0) continue;
                    if (s.NextSeq - s.OldestUnacked >= (uint)l.RemoteWindow) continue;
                    var p = s.Pending.Peek();
                    int len = Math.Min(MsgWire.PartSize, p.Data.Length - p.Offset);
                    bool first = p.Offset == 0, last = p.Offset + len == p.Data.Length;
                    int frameSize = MsgWire.MaxMessageHeader + len;
                    if (l.Unacked > 0 && l.Unacked + frameSize > cfg.MaxUnackedBytes) return;
                    if (l.Tokens < frameSize || totalTokens < frameSize) return;
                    var frame = MsgWire.BuildOrdered(s.Hash, l.LocalEpoch, s.NextSeq, first, last, (uint)p.Data.Length, p.Target, p.Data, p.Offset, len);
                    Spend(l, frame.Length);
                    send(l.Conn, frame);
                    s.Flight[s.NextSeq] = new Sent { Frame = frame, SentAt = now, Due = now + Backoff(l, 1), Sends = 1 };
                    s.NextSeq++;
                    l.Unacked += frame.Length; l.Queued -= len; l.FramesSent++;
                    p.Offset += len;
                    if (last) s.Pending.Dequeue();
                    l.Rr = (l.Rr + k + 1) % count;
                    progress = true;
                    break;
                }
            }
        }

        private void SendAcks(Link l)
        {
            ackScratch.Clear();
            foreach (var st in l.In.Values)
            {
                if (!st.Dirty) continue;
                st.Dirty = false;
                ulong bits = 0;
                for (int i = 0; i < 8 * MsgWire.AckBitmapBytes; i++) if (st.Buffer.ContainsKey(st.Next + 1 + (uint)i)) bits |= 1UL << i;
                ackScratch.Add(new MsgWire.AckEntry { Hash = st.Hash, Epoch = l.RemoteEpoch, Next = st.Next, Bits = bits });
            }
            l.AckAt = double.MaxValue;
            if (ackScratch.Count == 0) return;
            foreach (var f in MsgWire.BuildAcks(ackScratch)) { send(l.Conn, f); l.AcksSent++; }
        }

        // ---- frames in ----

        /// <summary>A type 4 or 5 frame from this link's connection (header already checked).</summary>
        internal void OnFrame(Link l, byte type, uint hash, byte[] frame)
        {
            if (l == null || l.Closed) return;
            if (type == NetWire.Ack) { OnAck(l, frame); return; }
            if (type != NetWire.Message) return;
            if (!MsgWire.TryReadMessage(frame, out var m, out var error)) { logOnce("bad:" + error, "dropped a malformed message frame from connection " + l.Conn + ": " + error); return; }
            if (m.Epoch != l.RemoteEpoch) { l.StaleDropped++; return; } // from an earlier connection that reused the id
            if (m.Class == MsgWire.ClassPlain)
            {
                var data = new byte[m.PartLength];
                Buffer.BlockCopy(frame, m.PartOffset, data, 0, m.PartLength);
                deliver(l, hash, m.Targeted ? m.Target : (uint?)null, data);
                return;
            }
            if (!l.Ordered) { logOnce("unordered:" + l.Conn, "dropped ordered frames from connection " + l.Conn + ": ordered delivery isn't on toward it"); return; }
            if (!l.In.TryGetValue(hash, out var st)) { st = new InStream { Hash = hash }; l.In[hash] = st; }
            MarkDirty(l, st);
            // Duplicate, old, or past the window: ack at once, so the sender stops resending what already arrived.
            if (m.Seq < st.Next || m.Seq - st.Next >= (uint)cfg.StreamWindow || st.Buffer.ContainsKey(m.Seq)) { l.AckAt = clock(); return; }
            if (m.Seq != st.Next) l.AckAt = clock(); // a hole: tell the sender now
            st.Buffer[m.Seq] = frame;
            while (st.Buffer.TryGetValue(st.Next, out var f))
            {
                st.Buffer.Remove(st.Next);
                st.Next++;
                MsgWire.TryReadMessage(f, out var part, out _);
                Assemble(l, st, f, part);
            }
        }

        private void MarkDirty(Link l, InStream st)
        {
            st.Dirty = true;
            if (l.AckAt == double.MaxValue) l.AckAt = clock() + cfg.AckDelay;
        }

        private void Assemble(Link l, InStream st, byte[] frame, MsgWire.Message m)
        {
            if (m.IsFirst)
            {
                if (st.InMessage) logOnce("cut:" + st.Hash, "a message on channel " + st.Hash.ToString("x8") + " from connection " + l.Conn + " was cut short by the next one");
                uint total = m.IsLast ? (uint)m.PartLength : m.Total;
                st.InMessage = true; st.Fill = 0; st.Target = m.Targeted ? m.Target : (uint?)null;
                int cap = receiveCap(st.Hash);
                st.Skipping = total > (uint)Math.Max(0, cap) || total > (uint)cfg.MaxMessage;
                st.Assembling = st.Skipping ? null : new byte[total];
                if (st.Skipping) logOnce("cap:" + st.Hash, "skipped a message of " + total + " bytes on channel " + st.Hash.ToString("x8") + " from connection " + l.Conn + ": over the channel's MaxMessageSize (" + cap + ")");
            }
            else if (!st.InMessage) { logOnce("orphan:" + st.Hash, "dropped a message part with no first part on channel " + st.Hash.ToString("x8")); return; }
            if (!st.Skipping)
            {
                if (st.Fill + m.PartLength > st.Assembling.Length)
                {
                    logOnce("over:" + st.Hash, "dropped a message on channel " + st.Hash.ToString("x8") + ": its parts are longer than its length");
                    st.InMessage = false; st.Assembling = null; return;
                }
                Buffer.BlockCopy(frame, m.PartOffset, st.Assembling, st.Fill, m.PartLength);
                st.Fill += m.PartLength;
            }
            if (!m.IsLast) return;
            var done = st.Assembling; bool whole = !st.Skipping && done != null && st.Fill == done.Length;
            st.InMessage = false; st.Assembling = null; st.Skipping = false;
            if (whole) deliver(l, st.Hash, st.Target, done);
            else if (done != null) logOnce("short:" + st.Hash, "dropped a message on channel " + st.Hash.ToString("x8") + ": its parts are shorter than its length");
        }

        private void OnAck(Link l, byte[] frame)
        {
            if (!l.Ordered) return;
            var entries = new List<MsgWire.AckEntry>();
            if (!MsgWire.TryReadAck(frame, entries, out var error)) { logOnce("badack:" + error, "dropped a malformed ack from connection " + l.Conn + ": " + error); return; }
            double now = clock();
            foreach (var e in entries)
            {
                if (e.Epoch != l.LocalEpoch || !l.Out.TryGetValue(e.Hash, out var s) || s.Flight.Count == 0) continue;
                double sample = -1; uint sampleSeq = 0; bool sampled = false;
                uint highest = e.Next == 0 ? 0 : e.Next - 1; bool any = e.Next > 0;
                var freed = new List<uint>();
                foreach (var kv in s.Flight)
                {
                    uint seq = kv.Key; bool acked = seq < e.Next;
                    if (!acked && seq > e.Next) { int bit = (int)(seq - e.Next - 1); acked = bit < 64 && (e.Bits & (1UL << bit)) != 0; }
                    if (!acked) continue;
                    freed.Add(seq);
                    if (kv.Value.Sends == 1 && (!sampled || seq > sampleSeq)) { sample = now - kv.Value.SentAt; sampleSeq = seq; sampled = true; }
                }
                for (int i = 0; i < 64; i++) if ((e.Bits & (1UL << i)) != 0) { highest = Math.Max(highest, e.Next + 1 + (uint)i); any = true; }
                foreach (var seq in freed) { l.Unacked -= s.Flight[seq].Frame.Length; s.Flight.Remove(seq); }
                if (sampled) Sample(l, sample);
                // Holes below the highest frame known to have arrived are resent on the next tick once they've had
                // 1.25 round trips to arrive (Resend), without waiting for their timeout or for another ack.
                if (any && (!s.AnyAcked || highest > s.HighestAcked)) { s.HighestAcked = highest; s.AnyAcked = true; }
            }
        }

        private void Sample(Link l, double r)
        {
            if (r < 0) return;
            if (l.Srtt < 0) { l.Srtt = r; l.Rttvar = r / 2; }
            else { l.Rttvar = 0.75 * l.Rttvar + 0.25 * Math.Abs(l.Srtt - r); l.Srtt = 0.875 * l.Srtt + 0.125 * r; }
            l.Rto = Math.Min(cfg.MaxRto, Math.Max(cfg.MinRto, l.Srtt + 4 * l.Rttvar));
        }
    }

    /// <summary>Frames from a connection with no peer record yet (they beat the hello): held briefly, then handled or dropped.</summary>
    internal sealed class FrameHold
    {
        private struct Held { internal double At; internal byte[] Frame; internal bool FromHost; internal string Name; }
        private readonly Dictionary<uint, List<Held>> held = new Dictionary<uint, List<Held>>();
        internal double MaxAge = 2.0;
        internal int MaxFrames = 64;
        internal int Dropped;

        internal void Hold(uint conn, bool fromHost, string name, byte[] frame, double now)
        {
            Prune(now);
            if (!held.TryGetValue(conn, out var list)) held[conn] = list = new List<Held>();
            if (list.Count >= MaxFrames) { Dropped++; return; }
            list.Add(new Held { At = now, Frame = frame, FromHost = fromHost, Name = name });
        }

        /// <summary>The held frames for a connection, oldest first, and forgets them.</summary>
        internal List<KeyValuePair<bool, byte[]>> Release(uint conn)
        {
            var r = new List<KeyValuePair<bool, byte[]>>();
            if (!held.TryGetValue(conn, out var list)) return r;
            held.Remove(conn);
            foreach (var h in list) r.Add(new KeyValuePair<bool, byte[]>(h.FromHost, h.Frame));
            return r;
        }

        internal void Prune(double now)
        {
            List<uint> empty = null;
            foreach (var kv in held)
            {
                int before = kv.Value.Count;
                kv.Value.RemoveAll(h => now - h.At > MaxAge);
                Dropped += before - kv.Value.Count;
                if (kv.Value.Count == 0) (empty ?? (empty = new List<uint>())).Add(kv.Key);
            }
            if (empty != null) foreach (var k in empty) held.Remove(k);
        }

        internal void Clear() => held.Clear();
        internal int Count { get { int n = 0; foreach (var l in held.Values) n += l.Count; return n; } }
    }
}
