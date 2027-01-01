using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModdingToolkit
{
    // The message about game modes, what a joined PC remembers of it, and when the host sends again. No game types:
    // tests/NetLayerTests compiles this file.

    /// <summary>What the host said. <see cref="Running"/> false: free roam, and the strings are empty.</summary>
    internal sealed class GameModeMessage
    {
        internal uint Counter;
        internal bool Running;
        internal string Name = "", Owner = "", Pack = "", Mode = "";
        internal readonly List<string> LeaveOn = new List<string>();
    }

    internal static class GameModeWire
    {
        internal const byte Version = 1;

        /// <summary>
        /// byte 1, uint counter, bool running; when running also Name, Owner, Pack, Mode, then a byte with the count and the
        /// left-on names. With the limits of <see cref="GameModeRules"/> the longest is under 900 bytes.
        /// </summary>
        internal static byte[] Write(uint counter, ModGameModeInfo state)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(Version);
                w.Write(counter);
                w.Write(state != null);
                if (state != null)
                {
                    w.Write(state.Name);
                    w.Write(Encoding.UTF8.GetByteCount(state.Owner) > GameModeRules.MaxGuidBytes ? "" : state.Owner);
                    w.Write(state.Pack);
                    w.Write(state.Mode);
                    w.Write((byte)state.LeaveOn.Count);
                    foreach (var f in state.LeaveOn) w.Write(f);
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>False for another version or a cut message. Bytes after the known ones are ignored.</summary>
        internal static bool TryRead(byte[] data, out GameModeMessage message)
        {
            message = null;
            if (data == null || data.Length < 6 || data[0] != Version) return false;
            try
            {
                using (var r = new BinaryReader(new MemoryStream(data, 1, data.Length - 1), Encoding.UTF8))
                {
                    var m = new GameModeMessage { Counter = r.ReadUInt32(), Running = r.ReadBoolean() };
                    if (m.Running)
                    {
                        m.Name = r.ReadString();
                        m.Owner = r.ReadString();
                        m.Pack = r.ReadString();
                        m.Mode = r.ReadString();
                        int n = r.ReadByte();
                        for (int i = 0; i < n; i++) m.LeaveOn.Add(r.ReadString());
                    }
                    message = m;
                    return true;
                }
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The state a message stands for, through the same limits as on the host. <paramref name="nameOf"/> gives the installed
        /// mod's name for a GUID, or null.
        /// </summary>
        internal static ModGameModeInfo ToState(GameModeMessage m, Func<string, string> nameOf)
        {
            if (m == null || !m.Running) return null;
            var owner = GameModeRules.Cut(m.Owner, GameModeRules.MaxGuidBytes, GameModeRules.MaxGuidBytes);
            var ownerName = owner.Length == 0 ? "" : nameOf?.Invoke(owner) ?? owner;
            return GameModeRules.Make(owner, ownerName, new ModGameModeOptions { Name = m.Name, Pack = m.Pack, Mode = m.Mode, LeaveOn = m.LeaveOn }, null);
        }

        /// <summary>Whether two states say the same. The owner's name is each PC's own, so it doesn't count.</summary>
        internal static bool Same(ModGameModeInfo a, ModGameModeInfo b)
        {
            if (a == null || b == null) return a == b;
            if (a.Owner != b.Owner || a.Name != b.Name || a.Pack != b.Pack || a.Mode != b.Mode || a.LeaveOn.Count != b.LeaveOn.Count) return false;
            for (int i = 0; i < a.LeaveOn.Count; i++) if (a.LeaveOn[i] != b.LeaveOn[i]) return false;
            return true;
        }
    }

    /// <summary>What a joined PC heard in this session: the highest counter, and that message, kept over a world unload.</summary>
    internal sealed class GameModeHeard
    {
        private uint seen;

        internal GameModeMessage Last { get; private set; }

        /// <summary>False for a message older than one already heard.</summary>
        internal bool Take(GameModeMessage m)
        {
            if (m == null || m.Counter < seen) return false;
            seen = m.Counter;
            Last = m;
            return true;
        }

        internal void Forget() { seen = 0; Last = null; }
    }

    /// <summary>
    /// The host's clock for what it sends again: the cheats values every 10 s during a mode and 2, 10 and 20 s after it, and the
    /// message every 10 s. Times are in seconds from any fixed point.
    /// </summary>
    internal sealed class GameModeRepeats
    {
        internal const float Every = 10f;
        private static readonly float[] Afterwards = { 2f, 10f, 20f };

        private bool running, owed;
        private float nextCheats, nextMessage;
        private readonly List<float> after = new List<float>();

        /// <summary>A mode began or changed; the caller sends the values now.</summary>
        internal void Started(float now)
        {
            running = true;
            after.Clear();
            nextCheats = now + Every;
        }

        /// <summary>A mode ended; the caller sends the values now.</summary>
        internal void Ended(float now)
        {
            running = false;
            Later(now);
        }

        /// <summary>The world is unloading: nothing waits any more, and the next world owes the real values.</summary>
        internal void Unloaded()
        {
            if (running || after.Count > 0) owed = true;
            running = false;
            after.Clear();
        }

        /// <summary>The next world is announced. True when the values go now.</summary>
        internal bool Loaded(float now)
        {
            if (!owed) return false;
            owed = false;
            Later(now);
            return true;
        }

        private void Later(float now)
        {
            after.Clear();
            foreach (var t in Afterwards) after.Add(now + t);
        }

        internal bool CheatsDue(float now)
        {
            if (running)
            {
                if (now < nextCheats) return false;
                nextCheats = now + Every;
                return true;
            }
            bool due = false;
            while (after.Count > 0 && now >= after[0]) { after.RemoveAt(0); due = true; }
            return due;
        }

        internal bool MessageDue(float now) => now >= nextMessage;

        internal void MessageSent(float now) => nextMessage = now + Every;
    }
}
