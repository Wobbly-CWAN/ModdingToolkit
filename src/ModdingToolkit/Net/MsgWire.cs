using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>
    /// Frame types 4 (Message) and 5 (Ack): the byte layout in knowledge/toolkit-0.4.md, "Wire format". Pure code: no
    /// Unity, BepInEx or game types, so the offline tests compile it as it is. Little-endian throughout.
    /// </summary>
    internal static class MsgWire
    {
        internal const byte First = 1, Last = 2, HasTarget = 4, HasExt = 8;
        internal const byte ClassMask = 0x30, ReservedMask = 0xC0;
        internal const byte ClassOrdered = 0, ClassPlain = 1;

        /// <summary>No frame is larger: the Crossplay exe splits sends of 1170 bytes and more.</summary>
        internal const int FrameCeiling = 1100;
        /// <summary>The largest part of an ordered message.</summary>
        internal const int PartSize = 1024;
        /// <summary>The most a plain (class 1) frame carries, as version 1's MaxPayload.</summary>
        internal const int MaxPlain = 1000;
        /// <summary>Flags, epoch, sequence, total length, target: the most an ordered frame adds before an extension block.</summary>
        internal const int MaxMessageHeader = NetWire.HeaderSize + 1 + 4 + 4 + 4 + 4;
        /// <summary>The largest bitmap an ack carries in version 1 (32 frames past next).</summary>
        internal const int AckBitmapBytes = 4;
        private const int AckEntrySize = 4 + 4 + 4 + 1 + AckBitmapBytes;

        internal struct Message
        {
            internal byte Flags;
            internal uint Epoch, Seq, Total, Target;
            internal int PartOffset, PartLength;
            internal byte Class => (byte)((Flags & ClassMask) >> 4);
            internal bool IsFirst => (Flags & First) != 0;
            internal bool IsLast => (Flags & Last) != 0;
            internal bool Targeted => (Flags & HasTarget) != 0;
        }

        internal struct AckEntry
        {
            internal uint Hash, Epoch, Next;
            /// <summary>Bit i: sequence Next + 1 + i has arrived. Bits past 64 are dropped when reading.</summary>
            internal ulong Bits;
        }

        // ---- type 4 ----

        /// <summary>An ordered frame: flags, epoch, sequence, the total length on a first part of several, the target on a first part.</summary>
        internal static byte[] BuildOrdered(uint hash, uint epoch, uint seq, bool first, bool last, uint total, uint? target, byte[] src, int offset, int length)
        {
            byte flags = (byte)((first ? First : 0) | (last ? Last : 0) | (first && target.HasValue ? HasTarget : 0) | (ClassOrdered << 4));
            int size = NetWire.HeaderSize + 1 + 8 + (first && !last ? 4 : 0) + ((flags & HasTarget) != 0 ? 4 : 0) + length;
            var b = new byte[size];
            int p = Header(b, NetWire.Message, hash);
            b[p++] = flags;
            p = U32(b, p, epoch); p = U32(b, p, seq);
            if (first && !last) p = U32(b, p, total);
            if ((flags & HasTarget) != 0) p = U32(b, p, target.Value);
            if (length > 0) Buffer.BlockCopy(src, offset, b, p, length);
            return b;
        }

        /// <summary>A plain frame: one part, the sender's epoch but no sequence, delivered as the transport delivers.</summary>
        internal static byte[] BuildPlain(uint hash, uint epoch, uint? target, byte[] src, int offset, int length)
        {
            byte flags = (byte)(First | Last | (target.HasValue ? HasTarget : 0) | (ClassPlain << 4));
            var b = new byte[NetWire.HeaderSize + 1 + 4 + (target.HasValue ? 4 : 0) + length];
            int p = Header(b, NetWire.Message, hash);
            b[p++] = flags;
            p = U32(b, p, epoch);
            if (target.HasValue) p = U32(b, p, target.Value);
            if (length > 0) Buffer.BlockCopy(src, offset, b, p, length);
            return b;
        }

        /// <summary>Reads a type 4 frame whose header the caller checked. False with a reason for anything malformed or reserved.</summary>
        internal static bool TryReadMessage(byte[] b, out Message m, out string error)
        {
            m = default; error = null;
            int p = NetWire.HeaderSize;
            if (b == null || b.Length < p + 1) { error = "short frame"; return false; }
            m.Flags = b[p++];
            if ((m.Flags & ReservedMask) != 0) { error = "reserved flag bits " + (m.Flags & ReservedMask); return false; }
            byte cls = m.Class;
            if (cls != ClassOrdered && cls != ClassPlain) { error = "reserved class " + cls; return false; }
            if (cls == ClassPlain && (!m.IsFirst || !m.IsLast)) { error = "a plain frame must be one whole part"; return false; }
            if (m.Targeted && !m.IsFirst) { error = "a target on a part that isn't the first"; return false; }
            if (!ReadU32(b, ref p, out m.Epoch)) { error = "short frame"; return false; }
            if (cls == ClassOrdered)
            {
                if (!ReadU32(b, ref p, out m.Seq)) { error = "short frame"; return false; }
                if (m.IsFirst && !m.IsLast && !ReadU32(b, ref p, out m.Total)) { error = "short frame"; return false; }
            }
            if (m.Targeted && !ReadU32(b, ref p, out m.Target)) { error = "short frame"; return false; }
            if ((m.Flags & HasExt) != 0)
            {
                if (p + 2 > b.Length) { error = "short frame"; return false; }
                int extLen = b[p] | (b[p + 1] << 8); p += 2;
                if (p + extLen > b.Length) { error = "extension block past the frame's end"; return false; }
                p += extLen; // version 1 defines no entries
            }
            m.PartOffset = p; m.PartLength = b.Length - p;
            if (m.IsFirst && m.IsLast) m.Total = (uint)m.PartLength;
            return true;
        }

        // ---- type 5 ----

        /// <summary>Ack frames for these entries, as many as fit under the frame ceiling in each.</summary>
        internal static List<byte[]> BuildAcks(IList<AckEntry> entries)
        {
            var frames = new List<byte[]>();
            int perFrame = Math.Min(255, (FrameCeiling - NetWire.HeaderSize - 1) / AckEntrySize);
            for (int start = 0; start < entries.Count; start += perFrame)
            {
                int n = Math.Min(perFrame, entries.Count - start);
                var b = new byte[NetWire.HeaderSize + 1 + n * AckEntrySize];
                int p = Header(b, NetWire.Ack, 0);
                b[p++] = (byte)n;
                for (int i = 0; i < n; i++)
                {
                    var e = entries[start + i];
                    p = U32(b, p, e.Hash); p = U32(b, p, e.Epoch); p = U32(b, p, e.Next);
                    b[p++] = AckBitmapBytes;
                    for (int j = 0; j < AckBitmapBytes; j++) b[p++] = (byte)(e.Bits >> (8 * j));
                }
                frames.Add(b);
            }
            return frames;
        }

        internal static bool TryReadAck(byte[] b, List<AckEntry> into, out string error)
        {
            error = null;
            int p = NetWire.HeaderSize;
            if (b == null || b.Length < p + 1) { error = "short frame"; return false; }
            int n = b[p++];
            for (int i = 0; i < n; i++)
            {
                var e = new AckEntry();
                if (!ReadU32(b, ref p, out e.Hash) || !ReadU32(b, ref p, out e.Epoch) || !ReadU32(b, ref p, out e.Next) || p >= b.Length) { error = "short frame"; return false; }
                int len = b[p++];
                if (p + len > b.Length) { error = "bitmap past the frame's end"; return false; }
                for (int j = 0; j < len; j++) if (j < 8) e.Bits |= (ulong)b[p + j] << (8 * j);
                p += len;
                into.Add(e);
            }
            return true;
        }

        // ---- helpers ----

        private static int Header(byte[] b, byte type, uint hash)
        {
            b[0] = NetWire.Magic0; b[1] = NetWire.Magic1; b[2] = NetWire.Version; b[3] = type;
            return U32(b, 4, hash);
        }

        internal static int U32(byte[] b, int p, uint v)
        {
            b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); b[p + 2] = (byte)(v >> 16); b[p + 3] = (byte)(v >> 24);
            return p + 4;
        }

        internal static bool ReadU32(byte[] b, ref int p, out uint v)
        {
            v = 0;
            if (p + 4 > b.Length) return false;
            v = (uint)(b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24));
            p += 4;
            return true;
        }
    }
}
