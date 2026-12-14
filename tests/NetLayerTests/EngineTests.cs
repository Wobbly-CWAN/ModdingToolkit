using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using ModdingToolkit;
using Xunit;
using Xunit.Abstractions;

namespace NetLayerTests
{
    /// <summary>
    /// Two engines over a seeded fake network: latency, jitter (reordering), duplicates, random drops and Steam's
    /// queue-full drop. Host sees the client as connection 7; the client sees the host as 0, as on Steam.
    /// </summary>
    internal sealed class Sim
    {
        internal sealed class Side
        {
            internal MsgEngine Engine; internal MsgEngine.Link Link; internal uint PeerConn;
            internal readonly Dictionary<uint, List<byte[]>> Got = new Dictionary<uint, List<byte[]>>();
            internal readonly Dictionary<uint, List<double>> GotAt = new Dictionary<uint, List<double>>();
            internal readonly List<uint?> Targets = new List<uint?>();
            internal readonly List<string> Logs = new List<string>();
            internal int Cap = 1 << 20;
            internal long BytesSent;
        }

        internal double Now;
        internal readonly Random Rng;
        internal double Latency = 0.05, Jitter = 0.03, Drop, Dup;
        /// <summary>Steam-like: a send is dropped when more than this many bytes went out in the last 100 ms (0: off).</summary>
        internal int QueueBytes;
        /// <summary>Drops a specific frame: (from side, frame) → true to drop.</summary>
        internal Func<int, byte[], bool> DropIf;
        internal readonly Side[] S = { new Side(), new Side() };
        private readonly List<(double at, int to, byte[] f)> wire = new List<(double, int, byte[])>();
        private readonly Queue<(double at, int n)>[] recent = { new Queue<(double, int)>(), new Queue<(double, int)>() };
        internal int Dropped, Oversize;

        internal Sim(int seed, MsgEngine.Settings settings = null, bool ordered = true, int clientCap = 1 << 20)
        {
            Rng = new Random(seed);
            S[0].PeerConn = 7; S[1].PeerConn = 0; S[1].Cap = clientCap;
            for (int i = 0; i < 2; i++)
            {
                int me = i; var side = S[i];
                side.Engine = new MsgEngine(settings ?? new MsgEngine.Settings(), () => Now, (conn, f) => Push(me, f),
                    (l, hash, target, data) =>
                    {
                        if (!side.Got.TryGetValue(hash, out var list)) { side.Got[hash] = list = new List<byte[]>(); side.GotAt[hash] = new List<double>(); }
                        list.Add(data); side.GotAt[hash].Add(Now); side.Targets.Add(target);
                    },
                    hash => side.Cap, (k, m) => side.Logs.Add(m));
            }
            uint e0 = 0x1000 + (uint)seed, e1 = 0x2000 + (uint)seed;
            // each link holds what the OTHER side advertised: the host's link the client's largest message, and back
            S[0].Link = S[0].Engine.AddLink(7, e0, e1, ordered, 32, clientCap);
            S[1].Link = S[1].Engine.AddLink(0, e1, e0, ordered, 32, 1 << 20);
        }

        private void Push(int from, byte[] f)
        {
            S[from].BytesSent += f.Length;
            if (f.Length > MsgWire.FrameCeiling) Oversize++;
            if (QueueBytes > 0)
            {
                var q = recent[from];
                while (q.Count > 0 && Now - q.Peek().at > 0.1) q.Dequeue();
                if (q.Sum(x => x.n) + f.Length > QueueBytes) { Dropped++; return; }
                q.Enqueue((Now, f.Length));
            }
            if (DropIf != null && DropIf(from, f)) { Dropped++; return; }
            if (Rng.NextDouble() < Drop) { Dropped++; return; }
            int copies = Rng.NextDouble() < Dup ? 2 : 1;
            for (int c = 0; c < copies; c++) wire.Add((Now + Latency + Rng.NextDouble() * Jitter, 1 - from, f));
        }

        internal void Run(double seconds, double fps = 60)
        {
            double end = Now + seconds, dt = 1.0 / fps;
            while (Now < end)
            {
                Now += dt;
                var due = wire.Where(w => w.at <= Now).OrderBy(w => w.at).ToList();
                wire.RemoveAll(w => w.at <= Now);
                foreach (var (_, to, f) in due)
                {
                    Assert.True(NetWire.TryHeader(f, out var type, out var hash));
                    S[to].Engine.OnFrame(S[to].Link, type, hash, f);
                }
                S[0].Engine.Tick(); S[1].Engine.Tick();
            }
        }

        internal bool Settled => S[0].Link.Idle && S[1].Link.Idle && wire.Count == 0;
    }

    public class EngineTests
    {
        private readonly ITestOutputHelper output;
        public EngineTests(ITestOutputHelper output) { this.output = output; }

        private static byte[] Msg(Random r, int len, int tag) { var b = new byte[len]; r.NextBytes(b); if (len >= 4) BitConverter.GetBytes(tag).CopyTo(b, 0); return b; }
        private static string H(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

        /// <summary>Sends n messages per channel each way and checks every one arrives once, in order, intact.</summary>
        private void Exchange(Sim sim, int perChannel, int maxLen, double seconds)
        {
            var r = new Random(99);
            var sent = new Dictionary<(int, uint), List<byte[]>>();
            uint[] channels = { 0xA1, 0xB2, 0xC3 };
            for (int i = 0; i < perChannel; i++)
                for (int side = 0; side < 2; side++)
                    foreach (var ch in channels)
                    {
                        var m = Msg(r, r.Next(0, maxLen), i);
                        Assert.Equal(MsgEngine.Result.Queued, sim.S[side].Engine.Enqueue(sim.S[side].Link, ch, m, null));
                        if (!sent.TryGetValue((side, ch), out var l)) sent[(side, ch)] = l = new List<byte[]>();
                        l.Add(m);
                    }
            sim.Run(seconds);
            foreach (var kv in sent)
            {
                var got = sim.S[1 - kv.Key.Item1].Got.TryGetValue(kv.Key.Item2, out var g) ? g : new List<byte[]>();
                Assert.Equal(kv.Value.Count, got.Count);
                Assert.Equal(kv.Value.Select(H), got.Select(H));
            }
            Assert.Equal(0, sim.Oversize);
            Assert.True(sim.Settled, "outboxes still busy");
        }

        [Fact]
        public void CleanNetworkDeliversInOrder() => Exchange(new Sim(1), 60, 3000, 20);

        [Theory]
        [InlineData(2), InlineData(3), InlineData(4)]
        public void LossyNetworkDeliversEverythingOnceInOrder(int seed)
        {
            var sim = new Sim(seed) { Drop = 0.2, Dup = 0.1, Jitter = 0.2 };
            Exchange(sim, 60, 5000, 90);
            output.WriteLine($"dropped {sim.Dropped}, resends {sim.S[0].Link.Resends}/{sim.S[1].Link.Resends}, srtt {sim.S[0].Link.Srtt:0.000}");
        }

        [Fact]
        public void SteamQueueFullDropsAreRecovered()
        {
            var sim = new Sim(5) { QueueBytes = 4000 };
            Exchange(sim, 40, 4000, 60);
            Assert.True(sim.Dropped > 0, "the fake queue never filled; the test proves nothing");
            output.WriteLine($"queue drops {sim.Dropped}");
        }

        [Fact]
        public void ALoneLostMessageArrivesFromTheTimerAlone()
        {
            var sim = new Sim(6);
            bool dropped = false;
            sim.DropIf = (from, f) => { if (from == 1 && f[3] == NetWire.Message && !dropped) { dropped = true; return true; } return false; };
            sim.S[1].Engine.Enqueue(sim.S[1].Link, 0x55, new byte[] { 1, 2, 3 }, null);
            sim.Run(0.5);
            Assert.False(sim.S[0].Got.ContainsKey(0x55));
            sim.Run(1.5); // the initial timeout is 1 s
            Assert.Single(sim.S[0].Got[0x55]);
        }

        [Fact]
        public void TheLastPartOfABurstLostIsRecovered()
        {
            var sim = new Sim(7);
            int seen = 0;
            sim.DropIf = (from, f) => from == 0 && f[3] == NetWire.Message && ++seen == 5; // the 5th and last frame
            for (int i = 0; i < 5; i++) sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x66, new byte[] { (byte)i }, null);
            sim.Run(3);
            Assert.Equal(new byte[] { 0, 1, 2, 3, 4 }, sim.S[1].Got[0x66].Select(b => b[0]));
        }

        [Fact]
        public void AHoleIsResentBeforeTheTimeout()
        {
            var sim = new Sim(8) { Jitter = 0 };
            sim.Run(1); // no traffic yet: srtt unknown, so warm it up with one message
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x77, new byte[] { 9 }, null);
            sim.Run(1);
            int seen = 0;
            sim.DropIf = (from, f) => from == 0 && f[3] == NetWire.Message && ++seen == 1;
            double start = sim.Now;
            for (int i = 0; i < 10; i++) sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x77, new byte[] { (byte)i }, null);
            sim.Run(0.45);
            Assert.Equal(11, sim.S[1].Got[0x77].Count); // well under the 0.5 s minimum timeout: the hole was resent on the ack
        }

        [Fact]
        public void SmallMessagesAreNotStuckBehindAMegabyte()
        {
            var sim = new Sim(9);
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x10, new byte[1 << 20], null);
            var sentAt = new List<double>();
            for (int i = 0; i < 40; i++)
            {
                sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x20, new byte[] { (byte)i }, null);
                sentAt.Add(sim.Now);
                sim.Run(0.1);
            }
            var at = sim.S[1].GotAt[0x20];
            Assert.Equal(40, at.Count);
            double worst = at.Zip(sentAt, (a, s) => a - s).Max();
            output.WriteLine($"worst small-message delay {worst:0.000} s; big message done: {sim.S[1].Got.ContainsKey(0x10)}");
            Assert.True(worst < 0.4, worst.ToString());
            sim.Run(30);
            Assert.Single(sim.S[1].Got[0x10]);
        }

        [Theory]
        [InlineData(30), InlineData(240)]
        public void PacingDoesNotDependOnFrameRate(int fps)
        {
            var sim = new Sim(10) { Latency = 0.02, Jitter = 0 };
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x30, new byte[1 << 20], null);
            sim.Run(5, fps);
            double rate = sim.S[0].BytesSent / 5.0;
            output.WriteLine($"{fps} fps: {rate / 1024:0.0} KB/s");
            var cfg = new MsgEngine.Settings();
            Assert.True(rate <= cfg.LinkRate + cfg.LinkBurst / 5.0 + 1, rate.ToString());
            Assert.True(rate >= cfg.LinkRate * 0.85, rate.ToString());
        }

        [Fact]
        public void PlainSendsArePacedAndDelivered()
        {
            // Ordered off (what 0.4.5 ships): plain frames are the only new path, and must not outrun the link rate.
            var sim = new Sim(21, ordered: false) { Jitter = 0 };   // plain keeps only the transport's order
            var a = sim.S[0];
            var r = new Random(5);
            var sent = new List<byte[]>();
            for (int i = 0; i < 300; i++)
            {
                var m = Msg(r, 1000, i);
                Assert.Equal(MsgEngine.Result.Queued, a.Engine.EnqueuePlain(a.Link, 0x77, m, i % 3 == 0 ? 42u : (uint?)null));
                sent.Add(m);
            }
            Assert.Equal(MsgEngine.Result.TooLarge, a.Engine.EnqueuePlain(a.Link, 0x77, new byte[1001], null));
            Assert.Equal(MsgEngine.Result.Closed, a.Engine.Enqueue(a.Link, 0x77, new byte[10], null));   // no ordered on a plain link
            sim.Run(1.0);
            var cfg = a.Engine.Config;
            output.WriteLine($"after 1 s: {a.BytesSent} bytes sent (rate {cfg.LinkRate}, burst {cfg.LinkBurst})");
            Assert.True(a.BytesSent <= cfg.LinkRate * 1.0 + cfg.LinkBurst + 1100, a.BytesSent.ToString());
            sim.Run(8);
            Assert.Equal(sent.Select(H), sim.S[1].Got[0x77].Select(H));   // a clean network keeps the order
            Assert.Equal(100, sim.S[1].Targets.Count(t => t == 42u));
            Assert.True(sim.Settled);
        }

        [Fact]
        public void PlainQueueFull()
        {
            var sim = new Sim(22, ordered: false);
            var a = sim.S[0];
            int queued = 0;
            while (a.Engine.EnqueuePlain(a.Link, 1, new byte[1000], null) == MsgEngine.Result.Queued) queued++;
            Assert.InRange(a.Link.PlainQueued, a.Engine.Config.QueueCap - MsgWire.FrameCeiling, a.Engine.Config.QueueCap);
            Assert.True(queued > 1900, queued.ToString());
        }

        [Fact]
        public void QueueFullAndTooLarge()
        {
            var sim = new Sim(11, clientCap: 4096);
            var a = sim.S[0];
            Assert.Equal(MsgEngine.Result.TooLarge, a.Engine.Enqueue(a.Link, 1, new byte[4097], null)); // over what the client advertised
            var b = sim.S[1];
            Assert.Equal(MsgEngine.Result.TooLarge, b.Engine.Enqueue(b.Link, 1, new byte[(1 << 20) + 1], null));
            Assert.Equal(MsgEngine.Result.Queued, b.Engine.Enqueue(b.Link, 1, new byte[1 << 20], null));
            Assert.Equal(MsgEngine.Result.Queued, b.Engine.Enqueue(b.Link, 2, new byte[1 << 20], null));
            Assert.Equal(MsgEngine.Result.QueueFull, b.Engine.Enqueue(b.Link, 3, new byte[1], null));
        }

        [Fact]
        public void AMessageOverTheReceiversCapIsSkippedAndTheStreamGoesOn()
        {
            var sim = new Sim(12);
            sim.S[1].Cap = 2000;
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x40, new byte[] { 1 }, null);
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x40, new byte[5000], null);
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x40, new byte[] { 3 }, null);
            sim.Run(3);
            Assert.Equal(new[] { 1, 1 }, sim.S[1].Got[0x40].Select(b => b.Length));
            Assert.Contains(sim.S[1].Logs, l => l.Contains("MaxMessageSize"));
            Assert.True(sim.Settled);
        }

        [Fact]
        public void TargetsTravelWithTheMessage()
        {
            var sim = new Sim(13);
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x50, new byte[3000], 42u);
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x50, new byte[10], null);
            sim.Run(2);
            Assert.Equal(new uint?[] { 42u, null }, sim.S[1].Targets);
        }

        [Fact]
        public void FramesFromAnEarlierConnectionAreDropped()
        {
            var sim = new Sim(14);
            var stale = MsgWire.BuildOrdered(0x60, 0xDEAD, 0, true, true, 1, null, new byte[] { 7 }, 0, 1);
            sim.S[1].Engine.OnFrame(sim.S[1].Link, NetWire.Message, 0x60, stale);
            Assert.False(sim.S[1].Got.ContainsKey(0x60));
            Assert.Equal(1, sim.S[1].Link.StaleDropped);
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x60, new byte[] { 8 }, null);
            sim.Run(1);
            Assert.Equal(8, sim.S[1].Got[0x60].Single()[0]);
        }

        [Fact]
        public void RttIsSampledOnlyFromFramesSentOnce()
        {
            var sim = new Sim(15) { Drop = 0.3, Jitter = 0 };
            for (int i = 0; i < 200; i++) sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x70, new byte[200], null);
            sim.Run(60);
            Assert.Equal(200, sim.S[1].Got[0x70].Count);
            // true round trip: 2 × 50 ms latency, plus up to the 100 ms ack delay
            output.WriteLine($"srtt {sim.S[0].Link.Srtt:0.000}, rto {sim.S[0].Link.Rto:0.000}");
            Assert.InRange(sim.S[0].Link.Srtt, 0.09, 0.25);
        }

        [Fact]
        public void ResendsBackOffToTheCap()
        {
            var sim = new Sim(16) { Drop = 1.0 };
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x80, new byte[] { 1 }, null);
            sim.Run(40);
            // 1, 2, 4, 4, 4… s apart: about 11 sends in 40 s, never a storm
            output.WriteLine($"resends {sim.S[0].Link.Resends}");
            Assert.InRange(sim.S[0].Link.Resends, 8, 12);
        }

        [Fact]
        public void APeerThatLeavesMidTransferIsDropped()
        {
            var sim = new Sim(17);
            sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x90, new byte[300000], null);
            sim.Run(1);
            sim.S[0].Engine.RemoveLink(sim.S[0].Link);
            sim.Run(2);
            Assert.Equal(MsgEngine.Result.Closed, sim.S[0].Engine.Enqueue(sim.S[0].Link, 0x90, new byte[1], null));
            Assert.False(sim.S[1].Got.ContainsKey(0x90));
        }

        [Fact]
        public void OrderedFramesOnALinkWithoutOrderedDeliveryAreDropped()
        {
            var sim = new Sim(18, ordered: false);
            Assert.Equal(MsgEngine.Result.Closed, sim.S[0].Engine.Enqueue(sim.S[0].Link, 1, new byte[1], null));
            var f = MsgWire.BuildOrdered(1, sim.S[0].Link.LocalEpoch, 0, true, true, 1, null, new byte[] { 1 }, 0, 1);
            sim.S[1].Engine.OnFrame(sim.S[1].Link, NetWire.Message, 1, f);
            Assert.Empty(sim.S[1].Got);
            // plain frames still arrive, with their target
            sim.S[1].Engine.OnFrame(sim.S[1].Link, NetWire.Message, 1, MsgWire.BuildPlain(1, sim.S[0].Link.LocalEpoch, 9u, new byte[] { 5 }, 0, 1));
            Assert.Equal(5, sim.S[1].Got[1].Single()[0]);
            Assert.Equal(9u, sim.S[1].Targets.Single());
            // a plain frame from an earlier connection (another epoch) is dropped
            sim.S[1].Engine.OnFrame(sim.S[1].Link, NetWire.Message, 1, MsgWire.BuildPlain(1, sim.S[0].Link.LocalEpoch + 1, null, new byte[] { 6 }, 0, 1));
            Assert.Single(sim.S[1].Got[1]);
            Assert.Equal(1, sim.S[1].Link.StaleDropped);
        }

        [Fact]
        public void HeldFramesAreReleasedInOrderOrExpire()
        {
            var hold = new FrameHold();
            for (int i = 0; i < 70; i++) hold.Hold(7, false, "x", new byte[] { (byte)i }, 0.1 * (i % 2));
            var got = hold.Release(7);
            Assert.Equal(64, got.Count);
            Assert.Equal(0, got[0].Value[0]);
            Assert.Equal(6, hold.Dropped);
            hold.Hold(8, false, "y", new byte[] { 1 }, 10);
            hold.Prune(12.5);
            Assert.Empty(hold.Release(8));
        }
    }
}
