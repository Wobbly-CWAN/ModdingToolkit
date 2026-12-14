// Two NetCores (the mod channel's protocol without the game) talking over a fake transport: the handshake, frames that
// beat it, a reused connection id, and which frame type each pair of capabilities gets. NetFeature is only glue on top.
using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    internal sealed class CoreSim
    {
        internal sealed class Env : NetCore.IEnv
        {
            internal CoreSim Sim; internal int Me; internal bool Authority;
            internal readonly List<string> Channels = new List<string> { "cwan.test" };
            internal readonly List<string> Logs = new List<string>();
            internal uint EpochSeed;
            internal int Cap = 64 * 1024;
            internal bool ThrowOnSend;
            public double Now => Sim.Now;
            public void Send(uint conn, byte[] frame)
            {
                if (ThrowOnSend) throw new InvalidOperationException("transport gone");
                Sim.Push(Me, frame);
            }
            public bool IsAuthority => Authority;
            public bool IsClient => !Authority;
            public bool IsOffline => false;
            public NetWire.HelloInfo LocalInfo()
            {
                var h = new NetWire.HelloInfo { ToolkitVersion = "0.4.5" };
                h.Channels.AddRange(Channels);
                return h;
            }
            public int ReceiveCap(uint hash) => Channels.Any(c => NetWire.Hash(c) == hash) ? Cap : 0;
            public uint NewEpoch() => ++EpochSeed;
            public void Log(string m) => Logs.Add(m);
            public void LogOnce(string k, string m) => Logs.Add(m);
        }

        internal double Now;
        internal double Latency = 0.05;
        internal readonly NetCore[] C = new NetCore[2];
        internal readonly Env[] E = new Env[2];
        internal readonly List<(int side, uint hash, uint? target, byte[] data)> Got = new List<(int, uint, uint?, byte[])>();
        internal readonly List<string> Events = new List<string>();
        /// <summary>Return a delay in seconds (added to the latency), or a negative number to drop the frame.</summary>
        internal Func<int, byte, double> Delay = (from, type) => 0;
        private readonly List<(double at, int to, byte[] f)> wire = new List<(double, int, byte[])>();
        internal const uint ClientConn = 7;   // the host's id for the client; the client sees the host as 0

        internal CoreSim(bool hostOrdered, bool clientOrdered, bool clientCaps = true)
        {
            for (int i = 0; i < 2; i++)
            {
                int me = i;
                E[i] = new Env { Sim = this, Me = i, Authority = i == 0, EpochSeed = (uint)(i + 1) * 1000 };
                C[i] = new NetCore(E[i]) { Ordered = i == 0 ? hostOrdered : clientOrdered };
                C[i].PeerReady = p => Events.Add($"{me}:ready {p.Id}");
                C[i].PeerLeft = p => Events.Add($"{me}:left {p.Id}");
                C[i].PeerUpdated = p => Events.Add($"{me}:updated {p.Id}");
                C[i].Delivered = (p, h, t, d) => { Events.Add($"{me}:got"); Got.Add((me, h, t, d)); };
            }
            C[1].AdvertiseCaps = clientCaps;
        }

        internal void Push(int from, byte[] f)
        {
            NetWire.TryHeader(f, out var type, out _);
            double d = Delay(from, type);
            if (d < 0) return;
            wire.Add((Now + Latency + d, 1 - from, f));
        }

        internal void Run(double seconds)
        {
            double end = Now + seconds;
            while (Now < end)
            {
                Now += 1.0 / 60;
                var due = wire.Where(w => w.at <= Now).OrderBy(w => w.at).ToList();
                wire.RemoveAll(w => w.at <= Now);
                foreach (var (_, to, f) in due)
                    C[to].OnFrame(to == 0 ? ClientConn : 0, to == 1, to == 0 ? "client" : "host", f);
                C[0].Tick(); C[1].Tick();
            }
        }

        internal void Connect(double seconds = 1) { C[0].Accepted(ClientConn); Run(seconds); }
        internal NetCore.Peer HostSide => C[0].Find(ClientConn);
        internal NetCore.Peer ClientSide => C[1].Find(0);
        internal uint Ch => NetWire.Hash("cwan.test");
    }

    public class CoreTests
    {
        [Fact]
        public void TheHandshakeMakesAPlainLinkByDefault()
        {
            var s = new CoreSim(false, false);
            s.Connect();
            Assert.NotNull(s.HostSide); Assert.NotNull(s.ClientSide);
            Assert.True(s.HostSide.Plain && !s.HostSide.Ordered);
            Assert.True(s.ClientSide.Plain && !s.ClientSide.Ordered);
            Assert.True(s.ClientSide.IsHost && !s.HostSide.IsHost);
            // each side's link sends with its own epoch and expects the other's
            Assert.Equal(s.HostSide.Link.RemoteEpoch, s.ClientSide.Link.LocalEpoch);
            Assert.Equal(s.ClientSide.Link.RemoteEpoch, s.HostSide.Link.LocalEpoch);
            Assert.Equal(new[] { "1:ready 0", "0:ready 7" }, s.Events.Where(e => !e.Contains("updated")));
        }

        [Fact]
        public void PlainCarriesTheTargetAndRefusesBigMessages()
        {
            var s = new CoreSim(false, false);
            s.Connect();
            Assert.Equal(NetCore.Sent.Queued, s.C[0].Send(s.HostSide, s.Ch, new byte[] { 1, 2, 3 }, 99u));
            Assert.Equal(NetCore.Sent.PeerTooOld, s.C[0].Send(s.HostSide, s.Ch, new byte[1001], null));
            s.Run(0.5);
            var got = Assert.Single(s.Got);
            Assert.Equal((1, s.Ch, (uint?)99u), (got.side, got.hash, got.target));
            Assert.Equal(new byte[] { 1, 2, 3 }, got.data);
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void OrderedOnlyWhenBothMachinesAdvertiseIt(bool host, bool client, bool expected)
        {
            var s = new CoreSim(host, client);
            s.Connect();
            Assert.Equal(expected, s.HostSide.Ordered);
            Assert.Equal(expected, s.ClientSide.Ordered);
            var big = new byte[5000]; new Random(1).NextBytes(big);
            var r = s.C[1].Send(s.ClientSide, s.Ch, big, null);
            Assert.Equal(expected ? NetCore.Sent.Queued : NetCore.Sent.PeerTooOld, r);
            s.Run(1);
            if (expected) Assert.Equal(big, Assert.Single(s.Got).data);
        }

        [Fact]
        public void AnOldPeerGetsVersion1DataWithoutATarget()
        {
            var s = new CoreSim(true, true, clientCaps: false);   // the client plays a 0.4.3 toolkit
            s.Connect();
            Assert.Null(s.HostSide.Link);
            Assert.False(s.HostSide.Info.HasCaps);
            int v1 = 0;
            s.Delay = (from, type) => { if (from == 0 && type == NetWire.Data) v1++; return 0; };
            Assert.Equal(NetCore.Sent.Queued, s.C[0].Send(s.HostSide, s.Ch, new byte[] { 5 }, 42u));
            Assert.Equal(NetCore.Sent.PeerTooOld, s.C[0].Send(s.HostSide, s.Ch, new byte[1001], null));
            s.Run(0.5);
            Assert.Equal(1, v1);
            var got = Assert.Single(s.Got);
            Assert.Null(got.target);
        }

        [Fact]
        public void DataThatBeatsTheHelloAckIsHeldAndDeliveredAfterPeerReady()
        {
            var s = new CoreSim(true, true);
            s.Delay = (from, type) => from == 1 && type == NetWire.HelloAck ? 0.3 : 0;   // the client's answer is slow
            s.C[0].Accepted(CoreSim.ClientConn);
            s.Run(0.1);   // the client has the host's hello and has answered
            Assert.NotNull(s.ClientSide);
            Assert.Null(s.HostSide);
            s.Delay = (from, type) => 0;
            Assert.Equal(NetCore.Sent.Queued, s.C[1].Send(s.ClientSide, s.Ch, new byte[] { 7 }, null));
            s.Run(0.15);
            Assert.Null(s.HostSide);
            Assert.True(s.C[0].Hold.Count > 0, "the early frame is held");
            s.Run(0.5);
            Assert.NotNull(s.HostSide);
            Assert.Equal(new byte[] { 7 }, Assert.Single(s.Got).data);
            Assert.True(s.Events.IndexOf("0:ready 7") < s.Events.LastIndexOf("0:got"), string.Join(", ", s.Events));
        }

        [Fact]
        public void HeldFramesExpireWhenTheHelloNeverComes()
        {
            var s = new CoreSim(false, false);
            s.Delay = (from, type) => from == 1 && type == NetWire.HelloAck ? -1 : 0;   // the client's answer is lost
            s.C[0].Accepted(CoreSim.ClientConn);
            s.Run(0.1);
            s.C[1].Send(s.ClientSide, s.Ch, new byte[] { 1 }, null);
            s.Run(3);
            Assert.Null(s.HostSide);
            Assert.Equal(0, s.C[0].Hold.Count);
            Assert.True(s.C[0].Hold.Dropped > 0);
            Assert.Empty(s.Got);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AReusedConnectionIdStartsOverAndDropsTheOldConnectionsFrames(bool ordered)
        {
            var s = new CoreSim(ordered, ordered);
            s.Connect();
            var first = s.HostSide;
            uint oldEpoch = s.ClientSide.Link.LocalEpoch;
            // The client's message is slow. The host sees the connection go and a new one come with the same id, and the
            // client's answer to the new hello is slower still, so the old message arrives while frames are held.
            s.Delay = (from, type) => from == 1 && type == NetWire.Message ? 0.1 : from == 1 && type == NetWire.HelloAck ? 0.3 : 0;
            s.C[1].Send(s.ClientSide, s.Ch, new byte[] { 1 }, null);
            s.Run(0.02);
            s.C[0].Gone(CoreSim.ClientConn);
            s.C[1].EndSession();                  // the client left; it joins again
            s.C[0].Accepted(CoreSim.ClientConn);
            s.Run(0.2);
            Assert.Null(s.HostSide);
            Assert.True(s.C[0].Hold.Count > 0, "the old connection's frame is held");
            s.Run(1);
            s.Delay = (from, type) => 0;
            Assert.NotSame(first, s.HostSide);
            Assert.NotEqual(oldEpoch, s.ClientSide.Link.LocalEpoch);
            Assert.Empty(s.Got);                  // released after the new PeerReady, and dropped: another epoch
            s.C[1].Send(s.ClientSide, s.Ch, new byte[] { 2 }, null);
            s.Run(1);
            Assert.Equal(new byte[] { 2 }, Assert.Single(s.Got).data);
        }

        [Fact]
        public void ASecondAcceptOnALiveConnectionStartsBothStreamsOver()
        {
            var s = new CoreSim(true, true);
            s.Connect();
            var clientPeer = s.ClientSide;
            // Four messages from the client, whose acks are slow: they are still on the way when the connection starts over.
            s.Delay = (from, type) => from == 0 && type == NetWire.Ack ? 1.0 : 0;
            for (int i = 0; i < 4; i++) s.C[1].Send(s.ClientSide, s.Ch, new byte[] { (byte)i }, null);
            s.Run(0.2);
            Assert.Equal(4, s.Got.Count);
            s.Got.Clear();
            s.Delay = (from, type) => 0;
            s.C[0].Accepted(CoreSim.ClientConn);   // the host starts the connection over
            s.Run(0.3);
            Assert.Same(clientPeer, s.ClientSide);  // the client keeps its peer: the same machine, a new stream
            Assert.Contains("1:updated 0", s.Events);
            Assert.DoesNotContain("1:left 0", s.Events);
            Assert.Equal(s.HostSide.Link.RemoteEpoch, s.ClientSide.Link.LocalEpoch);
            Assert.Equal(s.ClientSide.Link.RemoteEpoch, s.HostSide.Link.LocalEpoch);
            // The new stream's first sends are lost until after the stale acks of the old stream arrive (about 1.1 s):
            // those acks must not free the new stream's frames, so the resends deliver them.
            double until = s.Now + 1.3;
            s.Delay = (from, type) => from == 1 && type == NetWire.Message && s.Now < until ? -1 : 0;
            for (int i = 10; i < 14; i++) s.C[1].Send(s.ClientSide, s.Ch, new byte[] { (byte)i }, null);
            s.Run(6);
            Assert.Equal(new byte[] { 10, 11, 12, 13 }, s.Got.Select(g => g.data[0]).ToArray());
        }

        [Fact]
        public void AnAnswerThatCrossesANewerHelloIsIgnored()
        {
            var s = new CoreSim(true, true);
            s.C[0].Accepted(CoreSim.ClientConn);
            s.Run(0.02);
            s.C[0].Accepted(CoreSim.ClientConn);   // again, before the client's answer to the first hello arrives
            s.Run(1);
            Assert.NotNull(s.HostSide); Assert.NotNull(s.ClientSide);
            Assert.Equal(s.HostSide.Link.RemoteEpoch, s.ClientSide.Link.LocalEpoch);
            Assert.Equal(s.ClientSide.Link.RemoteEpoch, s.HostSide.Link.LocalEpoch);
            Assert.Contains(s.E[0].Logs, l => l.Contains("earlier connection"));
            var big = new byte[5000]; new Random(2).NextBytes(big);
            Assert.Equal(NetCore.Sent.Queued, s.C[1].Send(s.ClientSide, s.Ch, big, null));
            Assert.Equal(NetCore.Sent.Queued, s.C[0].Send(s.HostSide, s.Ch, new byte[] { 9 }, null));
            s.Run(2);
            Assert.Equal(2, s.Got.Count);
            Assert.Equal(big, s.Got.Single(g => g.side == 0).data);
        }

        [Fact]
        public void ALaterHelloChangesTheLargestMessageThePeerTakes()
        {
            var s = new CoreSim(true, true);
            s.Connect();
            Assert.Equal(NetCore.Sent.TooLarge, s.C[0].Send(s.HostSide, s.Ch, new byte[100_000], null));
            s.E[1].Cap = 200_000;                 // the client raised the channel's MaxMessageSize
            s.C[1].SendInfoToAll();
            s.Run(0.5);
            Assert.Equal(NetCore.Sent.Queued, s.C[0].Send(s.HostSide, s.Ch, new byte[100_000], null));
            s.Run(10);
            Assert.Equal(100_000, Assert.Single(s.Got).data.Length);
        }

        [Fact]
        public void ASendThatThrowsIsLoggedAndDoesNotReachTheCaller()
        {
            var s = new CoreSim(false, false);
            s.Connect();
            s.E[0].ThrowOnSend = true;
            Assert.Equal(NetCore.Sent.Queued, s.C[0].Send(s.HostSide, s.Ch, new byte[] { 1 }, null));
            s.C[0].Tick();
            s.C[0].SendInfoToAll();
            s.C[0].Accepted(99);
            Assert.Contains(s.E[0].Logs, l => l.Contains("transport gone"));
            s.E[0].ThrowOnSend = false;
            Assert.Equal(NetCore.Sent.Queued, s.C[0].Send(s.HostSide, s.Ch, new byte[] { 2 }, null));
            s.Run(0.5);
            Assert.Equal(new byte[] { 2 }, Assert.Single(s.Got).data);
        }

        [Fact]
        public void ALaterHelloUpdatesThePeerWithoutStartingOver()
        {
            var s = new CoreSim(true, true);
            s.Connect();
            var link = s.HostSide.Link;
            s.E[1].Channels.Add("cwan.other");
            s.C[1].SendInfoToAll();
            s.Run(0.5);
            Assert.Same(link, s.HostSide.Link);
            Assert.Contains("cwan.other", s.HostSide.Info.Channels);
            Assert.DoesNotContain("0:left 7", s.Events);
        }

        [Fact]
        public void SendingToAPeerThatLeftIsClosed()
        {
            var s = new CoreSim(false, false);
            s.Connect();
            var p = s.HostSide;
            s.C[0].Gone(CoreSim.ClientConn);
            Assert.Equal(NetCore.Sent.Closed, s.C[0].Send(p, s.Ch, new byte[] { 1 }, null));
            Assert.Contains("0:left 7", s.Events);
        }
    }
}
