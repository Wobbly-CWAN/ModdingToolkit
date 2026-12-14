using System;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using Xunit;

namespace NetLayerTests
{
    /// <summary>The frozen bytes (knowledge/toolkit-0.4.md, "Wire format"). A failure here means the wire changed.</summary>
    public class WireTests
    {
        private static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "");
        private static byte[] Bytes(string hex) { hex = hex.Replace(" ", ""); return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(2 * i, 2), 16)).ToArray(); }

        [Fact]
        public void OrderedFirstPartWithTotalAndTarget()
        {
            var f = MsgWire.BuildOrdered(0x11223344, 0xAABBCCDD, 5, true, false, 3000, 0x01020304u, new byte[] { 1, 2, 3 }, 0, 3);
            Assert.Equal("544B0104" + "44332211" + "05" + "DDCCBBAA" + "05000000" + "B80B0000" + "04030201" + "010203", Hex(f));
        }

        [Fact]
        public void OrderedMiddleAndLastParts()
        {
            Assert.Equal("544B0104" + "44332211" + "00" + "DDCCBBAA" + "06000000" + "AA", Hex(MsgWire.BuildOrdered(0x11223344, 0xAABBCCDD, 6, false, false, 3000, 7u, new byte[] { 0xAA }, 0, 1)));
            Assert.Equal("544B0104" + "44332211" + "02" + "DDCCBBAA" + "07000000" + "BB", Hex(MsgWire.BuildOrdered(0x11223344, 0xAABBCCDD, 7, false, true, 3000, null, new byte[] { 0xBB }, 0, 1)));
        }

        [Fact]
        public void OrderedWholeMessageHasNoTotal()
        {
            Assert.Equal("544B0104" + "44332211" + "03" + "DDCCBBAA" + "00000000" + "0102", Hex(MsgWire.BuildOrdered(0x11223344, 0xAABBCCDD, 0, true, true, 2, null, new byte[] { 1, 2 }, 0, 2)));
        }

        [Fact]
        public void PlainFrames()
        {
            Assert.Equal("544B0104" + "44332211" + "13" + "DDCCBBAA" + "09", Hex(MsgWire.BuildPlain(0x11223344, 0xAABBCCDD, null, new byte[] { 9 }, 0, 1)));
            Assert.Equal("544B0104" + "44332211" + "17" + "DDCCBBAA" + "07000000" + "09", Hex(MsgWire.BuildPlain(0x11223344, 0xAABBCCDD, 7u, new byte[] { 9 }, 0, 1)));
            Assert.True(MsgWire.TryReadMessage(MsgWire.BuildPlain(1, 0xAABBCCDD, 7u, new byte[] { 9 }, 0, 1), out var m, out _));
            Assert.Equal(0xAABBCCDDu, m.Epoch); Assert.Equal(7u, m.Target); Assert.Equal(1, m.PartLength);
        }

        [Fact]
        public void AckFrame()
        {
            var frames = MsgWire.BuildAcks(new List<MsgWire.AckEntry> { new MsgWire.AckEntry { Hash = 0x11223344, Epoch = 0xAABBCCDD, Next = 10, Bits = 0b101 } });
            Assert.Single(frames);
            Assert.Equal("544B0105" + "00000000" + "01" + "44332211" + "DDCCBBAA" + "0A000000" + "04" + "05000000", Hex(frames[0]));
        }

        [Fact]
        public void AcksSplitUnderTheCeiling()
        {
            var many = Enumerable.Range(0, 200).Select(i => new MsgWire.AckEntry { Hash = (uint)i, Epoch = 1, Next = 2 }).ToList();
            var frames = MsgWire.BuildAcks(many);
            Assert.True(frames.Count > 1);
            Assert.All(frames, f => Assert.True(f.Length <= MsgWire.FrameCeiling));
            var back = new List<MsgWire.AckEntry>();
            foreach (var f in frames) Assert.True(MsgWire.TryReadAck(f, back, out _));
            Assert.Equal(many.Select(e => e.Hash), back.Select(e => e.Hash));
        }

        [Fact]
        public void AckReaderTakesLongerBitmaps()
        {
            // a later version may send 8 bitmap bytes: bits past 64 are dropped, the next entry still lines up
            var f = Bytes("544B0105 00000000 02" + "01000000 02000000 03000000 09 FF00000000000080 77" + "05000000 06000000 07000000 00");
            var back = new List<MsgWire.AckEntry>();
            Assert.True(MsgWire.TryReadAck(f, back, out _));
            Assert.Equal(2, back.Count);
            Assert.Equal(0x80000000000000FFUL, back[0].Bits);
            Assert.Equal(5u, back[1].Hash); Assert.Equal(7u, back[1].Next); Assert.Equal(0UL, back[1].Bits);
        }

        [Fact]
        public void LargestOrderedFrameIsUnderTheCeiling()
        {
            var part = new byte[MsgWire.PartSize];
            var f = MsgWire.BuildOrdered(1, 2, 3, true, false, 1 << 20, 4u, part, 0, part.Length);
            Assert.True(f.Length <= MsgWire.FrameCeiling, f.Length.ToString());
            Assert.True(MsgWire.MaxMessageHeader + MsgWire.PartSize <= MsgWire.FrameCeiling);
        }

        [Theory]
        [InlineData("544B0104 00000000 43", "reserved flag bits")]      // bit 6
        [InlineData("544B0104 00000000 23", "reserved class")]          // class 2
        [InlineData("544B0104 00000000 11", "one whole part")]          // plain without LAST
        [InlineData("544B0104 00000000 04 01000000 02000000", "isn't the first")] // target on a middle part
        [InlineData("544B0104 00000000 03 0100", "short frame")]
        [InlineData("544B0104 00000000 1B 01000000 0500 0102", "past the frame's end")]   // plain, epoch, ext of 5 bytes, 2 present
        public void ReaderRefusesMalformedFrames(string hex, string why)
        {
            Assert.False(MsgWire.TryReadMessage(Bytes(hex), out _, out var error));
            Assert.Contains(why, error);
        }

        [Fact]
        public void ReaderSkipsAnExtensionBlock()
        {
            // plain, epoch, EXT: 3 bytes of entries the reader doesn't know, then the part
            Assert.True(MsgWire.TryReadMessage(Bytes("544B0104 00000000 1B 01000000 0300 990100 AB CD"), out var m, out _));
            Assert.Equal(2, m.PartLength);
            Assert.Equal(2u, m.Total);
        }

        // ---- the hello's capability block ----

        private static NetWire.HelloInfo SampleHello(bool caps)
        {
            var h = new NetWire.HelloInfo { ToolkitVersion = "0.4.4" };
            h.Mods["cwan.cheatsmenu"] = "0.3.0"; h.Sides["cwan.cheatsmenu"] = "Both"; h.Channels.Add("cwan.cheatsmenu");
            if (caps) { h.HasCaps = true; h.Caps = NetWire.CapPlain | NetWire.CapOrdered; h.Epoch = 0x01020304; h.MaxMessage = 1 << 20; h.Window = 32; h.Echo = 0x0A0B0C0D; }
            return h;
        }

        [Fact]
        public void HelloEndsWithTheCapabilityBlock()
        {
            var f = NetWire.BuildHello(NetWire.Hello, SampleHello(true));
            Assert.EndsWith("1200" + "03000000" + "04030201" + "00001000" + "2000" + "0D0C0B0A", Hex(f));
            var back = NetWire.ParseHello(f);
            Assert.True(back.HasCaps);
            Assert.Equal(3u, back.Caps); Assert.Equal(0x01020304u, back.Epoch); Assert.Equal(1u << 20, back.MaxMessage); Assert.Equal(32, back.Window);
            Assert.Equal(0x0A0B0C0Du, back.Echo);
            Assert.Equal("0.3.0", back.Mods["cwan.cheatsmenu"]);
        }

        [Fact]
        public void HelloWithoutCapabilitiesIsTheOldHello()
        {
            var h = SampleHello(false);
            Assert.Equal(Hex(OldToolkit030.NetWire.BuildHello(OldToolkit030.NetWire.Hello, Old(h))), Hex(NetWire.BuildHello(NetWire.Hello, h)));
        }

        [Fact]
        public void HelloWithoutBlockMeansNoCapabilities()
        {
            var f = OldToolkit030.NetWire.BuildHello(OldToolkit030.NetWire.Hello, Old(SampleHello(false)));
            var back = NetWire.ParseHello(f);
            Assert.False(back.HasCaps);
            Assert.Equal(0u, back.Caps);
            Assert.Equal("cwan.cheatsmenu", back.Channels.Single());
        }

        [Fact]
        public void HelloReaderSkipsFieldsItDoesNotKnowAndBytesAfterTheBlock()
        {
            var f = NetWire.BuildHello(NetWire.Hello, SampleHello(true)).ToList();
            // grow the block by 3 unknown bytes, then add 2 bytes after it
            int lenAt = f.Count - 20;
            f[lenAt] = 18 + 3;
            f.AddRange(new byte[] { 0xEE, 0xEE, 0xEE, 0x55, 0x55 });
            var back = NetWire.ParseHello(f.ToArray());
            Assert.Equal(3u, back.Caps); Assert.Equal(32, back.Window); Assert.Equal(0x0A0B0C0Du, back.Echo);
        }

        [Fact]
        public void HelloReaderTakesTheBlockWithoutEcho()
        {
            // The 14-byte block (no echo): what this branch sent before the echo was added. Echo reads as 0, "none known".
            var f = NetWire.BuildHello(NetWire.Hello, SampleHello(true)).ToList();
            int lenAt = f.Count - 20;
            f[lenAt] = 14;
            f.RemoveRange(f.Count - 4, 4);
            var back = NetWire.ParseHello(f.ToArray());
            Assert.Equal(32, back.Window); Assert.Equal(0u, back.Echo);
        }

        [Fact]
        public void HelloReaderTakesAShorterBlock()
        {
            var f = NetWire.BuildHello(NetWire.Hello, SampleHello(true)).ToList();
            int lenAt = f.Count - 20;
            f[lenAt] = 4; // a block with only the caps
            f.RemoveRange(lenAt + 2 + 4, 14);
            var back = NetWire.ParseHello(f.ToArray());
            Assert.True(back.HasCaps); Assert.Equal(3u, back.Caps); Assert.Equal(0u, back.Epoch); Assert.Equal(0, back.Window);
        }

        // ---- older toolkits (0.3.0 to 0.4.3 share this NetWire: git show v0.3.0 / v0.4.2) ----

        [Fact]
        public void OldToolkitsReadTheNewHello()
        {
            var f = NetWire.BuildHello(NetWire.HelloAck, SampleHello(true));
            var old = OldToolkit030.NetWire.ParseHello(f);
            Assert.Equal("0.4.4", old.ToolkitVersion);
            Assert.Equal("0.3.0", old.Mods["cwan.cheatsmenu"]);
            Assert.Equal("Both", old.Sides["cwan.cheatsmenu"]);
            Assert.Equal("cwan.cheatsmenu", old.Channels.Single());
        }

        [Fact]
        public void OldToolkitsIgnoreTheNewFrameTypes()
        {
            // Their Handle takes Data (3) and the two hellos (1, 2) only, and returns on anything else
            // (NetFeature.cs: `if (type != NetWire.Hello && type != NetWire.HelloAck) return;`).
            var frames = new[]
            {
                MsgWire.BuildOrdered(1, 2, 3, true, true, 1, null, new byte[] { 1 }, 0, 1),
                MsgWire.BuildPlain(1, 2, 5u, new byte[] { 1 }, 0, 1),
                MsgWire.BuildAcks(new List<MsgWire.AckEntry> { new MsgWire.AckEntry { Hash = 1, Epoch = 2, Next = 3 } })[0],
            };
            foreach (var f in frames)
            {
                Assert.True(OldToolkit030.NetWire.TryHeader(f, out var type, out _)); // same header: no "update" warning
                Assert.True(type != OldToolkit030.NetWire.Hello && type != OldToolkit030.NetWire.HelloAck && type != OldToolkit030.NetWire.Data);
            }
        }

        private static OldToolkit030.NetWire.HelloInfo Old(NetWire.HelloInfo h)
        {
            var o = new OldToolkit030.NetWire.HelloInfo { ToolkitVersion = h.ToolkitVersion };
            foreach (var kv in h.Mods) o.Mods[kv.Key] = kv.Value;
            foreach (var kv in h.Sides) o.Sides[kv.Key] = kv.Value;
            o.Channels.AddRange(h.Channels);
            return o;
        }
    }
}
