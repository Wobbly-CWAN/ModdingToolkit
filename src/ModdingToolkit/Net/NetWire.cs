using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModdingToolkit
{
    /// <summary>The toolkit's wire format inside the one Hawk message id. Header: magic(2) version(1) type(1) channel-hash(4, LE).</summary>
    internal static class NetWire
    {
        internal const byte Magic0 = 0x54, Magic1 = 0x4B, Version = 1;
        internal const byte Hello = 1, HelloAck = 2, Data = 3, Message = 4, Ack = 5;
        /// <summary>Capability bits in the hello's block: reads type 4 class 1 (PLAIN), reads class 0 and type 5 (ORDERED).</summary>
        internal const uint CapPlain = 1, CapOrdered = 2;
        internal const int HeaderSize = 8;
        internal const int MaxHelloSize = 16384;

        internal sealed class HelloInfo
        {
            internal string ToolkitVersion = "";
            internal readonly Dictionary<string, string> Mods = new Dictionary<string, string>();
            internal readonly Dictionary<string, string> Sides = new Dictionary<string, string>();
            internal readonly List<string> Channels = new List<string>();
            /// <summary>The capability block (0.4.4 and later). An older hello has none: HasCaps false, Caps 0.</summary>
            internal bool HasCaps;
            internal uint Caps, Epoch, MaxMessage;
            internal ushort Window;
            /// <summary>The receiver's epoch this hello answers (0: none known yet). A hello answering an epoch the receiver no
            /// longer uses belongs to an earlier connection's handshake.</summary>
            internal uint Echo;
        }

        /// <summary>FNV-1a over the UTF-8 name: stable across runs and machines.</summary>
        internal static uint Hash(string name)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (var b in Encoding.UTF8.GetBytes(name)) { h ^= b; h *= 16777619; }
                return h;
            }
        }

        internal static byte[] Frame(byte type, uint hash, byte[] payload, int length)
        {
            var buf = new byte[HeaderSize + length];
            buf[0] = Magic0; buf[1] = Magic1; buf[2] = Version; buf[3] = type;
            buf[4] = (byte)hash; buf[5] = (byte)(hash >> 8); buf[6] = (byte)(hash >> 16); buf[7] = (byte)(hash >> 24);
            if (length > 0) Buffer.BlockCopy(payload, 0, buf, HeaderSize, length);
            return buf;
        }

        /// <summary>Checks magic and version. False for anything that isn't ours.</summary>
        internal static bool TryHeader(byte[] b, out byte type, out uint hash)
        {
            type = 0; hash = 0;
            if (b == null || b.Length < HeaderSize || b[0] != Magic0 || b[1] != Magic1 || b[2] != Version) return false;
            type = b[3];
            hash = (uint)(b[4] | (b[5] << 8) | (b[6] << 16) | (b[7] << 24));
            return true;
        }

        internal static byte[] Slice(byte[] b) { var r = new byte[b.Length - HeaderSize]; Buffer.BlockCopy(b, HeaderSize, r, 0, r.Length); return r; }

        internal static byte[] BuildHello(byte type, HelloInfo h)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(h.ToolkitVersion ?? "");
                w.Write(h.Mods.Count); foreach (var kv in h.Mods) { w.Write(kv.Key); w.Write(kv.Value ?? ""); }
                w.Write(h.Sides.Count); foreach (var kv in h.Sides) { w.Write(kv.Key); w.Write(kv.Value ?? ""); }
                w.Write(h.Channels.Count); foreach (var c in h.Channels) w.Write(c);
                // The capability block: its length, then caps, epoch, max message, window, echo. Readers skip what they don't
                // know (0.4.4 reads up to the window). Without it the hello stays byte for byte what 0.3.0 sends.
                if (h.HasCaps) { w.Write((ushort)18); w.Write(h.Caps); w.Write(h.Epoch); w.Write(h.MaxMessage); w.Write(h.Window); w.Write(h.Echo); }
                w.Flush();
                var body = ms.ToArray();
                return Frame(type, 0, body, body.Length);
            }
        }

        /// <summary>Parses a hello body. Throws on malformed input; the caller logs and ignores.</summary>
        internal static HelloInfo ParseHello(byte[] frame)
        {
            if (frame.Length > MaxHelloSize) throw new InvalidDataException("hello too large");
            var h = new HelloInfo();
            using (var ms = new MemoryStream(frame, HeaderSize, frame.Length - HeaderSize))
            using (var r = new BinaryReader(ms, Encoding.UTF8))
            {
                h.ToolkitVersion = r.ReadString();
                int n = Count(r, frame); for (int i = 0; i < n; i++) { var k = r.ReadString(); h.Mods[k] = r.ReadString(); }
                n = Count(r, frame); for (int i = 0; i < n; i++) { var k = r.ReadString(); h.Sides[k] = r.ReadString(); }
                n = Count(r, frame); for (int i = 0; i < n; i++) h.Channels.Add(r.ReadString());
                // The capability block, if there is one. Fields the block is too short for stay 0; bytes after it are ignored.
                if (ms.Length - ms.Position >= 2)
                {
                    int len = r.ReadUInt16();
                    if (len > ms.Length - ms.Position) throw new InvalidDataException("capability block past the hello's end");
                    long end = ms.Position + len;
                    h.HasCaps = true;
                    if (end - ms.Position >= 4) h.Caps = r.ReadUInt32();
                    if (end - ms.Position >= 4) h.Epoch = r.ReadUInt32();
                    if (end - ms.Position >= 4) h.MaxMessage = r.ReadUInt32();
                    if (end - ms.Position >= 2) h.Window = r.ReadUInt16();
                    if (end - ms.Position >= 4) h.Echo = r.ReadUInt32();
                }
            }
            return h;
        }

        private static int Count(BinaryReader r, byte[] frame)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > frame.Length) throw new InvalidDataException("bad count");
            return n;
        }
    }
}
