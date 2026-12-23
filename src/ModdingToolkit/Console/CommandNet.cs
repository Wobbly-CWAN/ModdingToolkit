using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Commands run on the host for a client, on the cwan.moddingtoolkit.cmd channel: Run (client to host), Output, Done and
    /// Wait (back), and the Catalog of the host's commands. Every reader ignores trailing bytes.
    /// </summary>
    internal static class CommandNet
    {
        private const byte TypeRun = 1, TypeOutput = 2, TypeDone = 3, TypeCatalog = 5, TypeWait = 7;
        private const int MaxLine = 300, MaxPending = 20, TextBytes = 900, HelpBytes = 160, PartLimit = 900, MaxParts = 255;
        private const float AnswerSeconds = 8f, LostAfter = 2f, LateSeconds = 12f;

        private static ModChannel channel;
        private static readonly HashSet<byte> Malformed = new HashSet<byte>();

        internal struct HostEntry { internal string Name, Help; internal bool NeedsCheats, HostOnly; }

        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[cmd] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            channel = GrantsNet.Channel;
            channel.On(TypeRun, OnRun);
            channel.On(TypeOutput, OnOutput);
            channel.On(TypeDone, OnDone);
            channel.On(TypeWait, OnWait);
            channel.On(TypeCatalog, OnCatalog);
            NetFeature.PeerReady += SendCatalog;   // the sequence number goes on: a client only takes a newer list
            NetFeature.PeerLeft += peer => { CatalogSeq.Remove(peer); TooFastAt.Remove(peer.ConnectionId); BadActor.Remove(peer.ConnectionId); };
            NetFeature.SessionChanged += OnSessionChanged;
        }

        private static void Drop(byte type, Exception e)
        {
            if (Malformed.Add(type)) Warn("a message of type " + type + " couldn't be read and was dropped (logged once a session): " + e.Message);
        }

        private static void OnSessionChanged()
        {
            Malformed.Clear();
            TooFastAt.Clear();
            BadActor.Clear();
            CatalogSeq.Clear();
            var lost = new List<Waiting>(Pending.Values);
            Pending.Clear();
            catalog.Clear();
            buffer = null;
            appliedSeq = bufferSeq = 0;
            CatalogKnown = false;
            foreach (var w in lost)
                if (w.DoneCount < 0) ConsoleFeature.Say(w.Sink, "The session ended before the host answered.", true);
        }

        // Cuts to at most that many UTF-8 bytes, never inside a character.
        private static string CutBytes(string s, int bytes)
        {
            s = s ?? "";
            if (Encoding.UTF8.GetByteCount(s) <= bytes) return s;
            int n = Math.Min(s.Length, bytes);
            while (n > 0 && (Encoding.UTF8.GetByteCount(s.Substring(0, n)) > bytes || char.IsHighSurrogate(s[n - 1]))) n--;
            return s.Substring(0, n);
        }

        // ---- the client ----

        private sealed class Waiting
        {
            internal Action<string, bool> Sink;
            internal string Name;
            internal float Deadline, DoneAt, LateUntil = float.PositiveInfinity;
            internal readonly SortedDictionary<ushort, KeyValuePair<bool, string>> Lines = new SortedDictionary<ushort, KeyValuePair<bool, string>>();
            internal int Printed, DoneCount = -1;
            internal bool Held, Complete;   // a Wait came; everything up to Done was printed
            internal ModCommandResult Result;
        }

        private static readonly Dictionary<uint, Waiting> Pending = new Dictionary<uint, Waiting>();
        private static uint nextId;

        /// <summary>Lines still waiting for the host's Done.</summary>
        internal static int Unanswered
        {
            get
            {
                int n = 0;
                foreach (var w in Pending.Values) if (w.DoneCount < 0 || !w.Complete) n++;
                return n;
            }
        }

        internal static void Send(ModPlayer actor, string line, Action<string, bool> sink)
        {
            if (actor == null) { ConsoleFeature.Say(sink, "No player in the world yet.", true); return; }
            if (line.Length > MaxLine) { ConsoleFeature.Say(sink, "That line is too long to send to the host (300 characters at most).", true); return; }
            if (Pending.Count >= MaxPending) { ConsoleFeature.Say(sink, "Too many commands are waiting for the host.", true); return; }
            if (channel == null) { ConsoleFeature.Say(sink, "The line couldn't be sent to the host (NoChannel).", true); return; }
            uint id = ++nextId;
            var words = new List<Word>();
            string name = CommandLine.Split(line, words, out _) && words.Count > 0 ? words[0].Text : line;
            var w = new Waiting { Sink = sink, Name = name, Deadline = Time.unscaledTime + AnswerSeconds };
            Pending[id] = w;
            var result = channel.ToHost(TypeRun, b => { b.Write(id); b.Write(actor.NetworkId); b.Write(line); });
            if (result == ModSendResult.Queued) return;
            Pending.Remove(id);
            ConsoleFeature.Say(sink, "The line couldn't be sent to the host (" + result + ").", true);
        }

        private static void Print(Waiting w, ushort no)
        {
            var line = w.Lines[no];
            w.Lines.Remove(no);
            ConsoleFeature.Say(w.Sink, line.Value, line.Key);
        }

        private static void PrintInOrder(Waiting w)
        {
            while (w.Printed <= ushort.MaxValue && w.Lines.ContainsKey((ushort)w.Printed)) Print(w, (ushort)w.Printed++);
        }

        private static void PrintRest(Waiting w)
        {
            foreach (var no in new List<ushort>(w.Lines.Keys)) Print(w, no);
        }

        // Done is in and so are its lines: they're printed, then any that came after it.
        private static void FinishIfComplete(Waiting w)
        {
            if (w.Complete || w.DoneCount < 0) return;
            PrintInOrder(w);
            if (w.Printed < w.DoneCount) return;
            w.Complete = true;
            PrintRest(w);
            if (w.Result == ModCommandResult.Unknown && w.DoneCount == 0) ConsoleFeature.Say(w.Sink, "The host has no command '" + w.Name + "'.", true);
        }

        private static void OnOutput(ModMessage msg)
        {
            if (!msg.IsFromHost) return;
            uint id; ushort no; bool error; string text;
            try { id = msg.Reader.ReadUInt32(); no = msg.Reader.ReadUInt16(); error = msg.Reader.ReadBoolean(); text = msg.Reader.ReadString(); }
            catch (Exception e) { Drop(TypeOutput, e); return; }
            if (!Pending.TryGetValue(id, out var w) || Time.unscaledTime > w.LateUntil || no < w.Printed) return;
            w.Lines[no] = new KeyValuePair<bool, string>(error, text);
            if (w.DoneCount >= 0) FinishIfComplete(w);
            if (w.Complete || w.Held) PrintInOrder(w);
        }

        private static void OnWait(ModMessage msg)
        {
            if (!msg.IsFromHost) return;
            uint id; ushort seconds;
            try { id = msg.Reader.ReadUInt32(); seconds = msg.Reader.ReadUInt16(); msg.Reader.ReadUInt16(); }
            catch (Exception e) { Drop(TypeWait, e); return; }
            if (!Pending.TryGetValue(id, out var w) || w.DoneCount >= 0) return;
            w.Deadline = Time.unscaledTime + seconds + 5f;
            w.Held = true;
            PrintInOrder(w);
        }

        private static void OnDone(ModMessage msg)
        {
            if (!msg.IsFromHost) return;
            uint id; byte result; ushort lines;
            try { id = msg.Reader.ReadUInt32(); result = msg.Reader.ReadByte(); lines = msg.Reader.ReadUInt16(); }
            catch (Exception e) { Drop(TypeDone, e); return; }
            if (!Pending.TryGetValue(id, out var w) || w.DoneCount >= 0) return;
            w.DoneCount = lines;
            w.Result = (ModCommandResult)result;
            w.DoneAt = Time.unscaledTime;
            w.LateUntil = w.DoneAt + LateSeconds;
            FinishIfComplete(w);
        }

        internal static void Tick()
        {
            if (Pending.Count == 0) return;
            float now = Time.unscaledTime;
            foreach (var kv in new List<KeyValuePair<uint, Waiting>>(Pending))
            {
                var w = kv.Value;
                if (w.DoneCount < 0)
                {
                    if (now <= w.Deadline) continue;
                    Pending.Remove(kv.Key);
                    PrintRest(w);
                    ConsoleFeature.Say(w.Sink, "The host didn't answer.", true);
                    continue;
                }
                if (!w.Complete && now > w.DoneAt + LostAfter)
                {
                    w.Complete = true;
                    PrintRest(w);
                    w.Printed = w.DoneCount;
                    ConsoleFeature.Say(w.Sink, "(part of the host's answer was lost)", true);
                }
                if (now > w.LateUntil)
                {
                    PrintRest(w);
                    Pending.Remove(kv.Key);
                }
            }
        }

        // ---- the host ----

        // What a forwarded line's handler says, sent back line by line.
        private sealed class Collector
        {
            internal ModPeer Peer;
            internal uint Id;
            internal ushort Lines;
            internal float DoneAt = -1f;

            internal void Add(string text, bool error)
            {
                if (DoneAt >= 0f && Time.unscaledTime > DoneAt + LateSeconds) return;
                foreach (var part in (text ?? "").Replace("\r\n", "\n").Split('\n'))
                {
                    if (Lines == ushort.MaxValue) return;
                    ushort no = Lines++;
                    var cut = CutBytes(part, TextBytes);
                    channel.To(Peer, TypeOutput, w => { w.Write(Id); w.Write(no); w.Write(error); w.Write(cut); });
                }
            }
        }

        private static readonly Dictionary<uint, float> TooFastAt = new Dictionary<uint, float>();   // by ConnectionId
        private static readonly HashSet<uint> BadActor = new HashSet<uint>();

        private static void SendDone(Collector c, ModCommandResult result)
        {
            c.DoneAt = Time.unscaledTime;
            channel.To(c.Peer, TypeDone, w => { w.Write(c.Id); w.Write((byte)result); w.Write(c.Lines); });
        }

        private static void SendWait(Collector c, ConsoleCall call)
        {
            ushort seconds = (ushort)Math.Min(ushort.MaxValue, Math.Ceiling((double)call.HoldSeconds));
            channel.To(c.Peer, TypeWait, w => { w.Write(c.Id); w.Write(seconds); w.Write(c.Lines); });
        }

        private static void Refuse(Collector c, string text, ModCommandResult result)
        {
            c.Add(text, true);
            SendDone(c, result);
        }

        private static void OnRun(ModMessage msg)
        {
            if (!Net.IsAuthority || msg.From == null) return;
            var peer = msg.From;
            bool allowed = GrantsNet.TakeToken(peer);   // first, for every Run frame
            uint id; ModPlayer actor; string line;
            try
            {
                id = msg.Reader.ReadUInt32();
                actor = msg.ReadOwnPlayer();
                line = msg.Reader.ReadString();
            }
            catch (Exception e) { Drop(TypeRun, e); return; }
            var c = new Collector { Peer = peer, Id = id };
            if (!allowed)
            {
                float now = Time.realtimeSinceStartup;
                if (TooFastAt.TryGetValue(peer.ConnectionId, out var at) && now - at < 1f) return;
                TooFastAt[peer.ConnectionId] = now;
                Refuse(c, "Too many commands; wait a moment.", ModCommandResult.TooFast);
                ConsoleFeature.FireRan(actor, peer, FirstWordOf(line), new string[0], null, ModCommandResult.TooFast, "Too many commands; wait a moment.", true, false);
                return;
            }
            if (actor == null)
            {
                if (BadActor.Add(peer.ConnectionId)) Warn(peer.Name + " sent a command for a player that isn't theirs");
                Refuse(c, "That player isn't on your PC.", ModCommandResult.Refused);
                return;
            }
            if (line.Length > MaxLine)
            {
                Refuse(c, "That line is too long.", ModCommandResult.Refused);
                ConsoleFeature.FireRan(actor, peer, FirstWordOf(line), new string[0], null, ModCommandResult.Refused, "That line is too long.", true, false);
                return;
            }
            var words = new List<Word>();
            if (!CommandLine.Split(line, words, out var error))
            {
                Refuse(c, error, ModCommandResult.Refused);
                ConsoleFeature.FireRan(actor, peer, FirstWordOf(line), new string[0], null, ModCommandResult.Refused, error, true, false);
                return;
            }
            var name = words.Count > 0 ? words[0].Text : "";
            var rest = new List<Word>(words);
            if (rest.Count > 0) rest.RemoveAt(0);
            if (!ConsoleFeature.IsForwardable(name))
            {
                var text = "The host has no command '" + name + "' that runs from another PC.";
                Refuse(c, text, ModCommandResult.Unknown);
                var args = new string[rest.Count];
                for (int i = 0; i < args.Length; i++) args[i] = rest[i].Text;
                ConsoleFeature.FireRan(actor, peer, name, args, null, ModCommandResult.Unknown, text, true, false);
                return;
            }
            ConsoleFeature.RunEngine(name, line, rest, actor, peer, c.Add, call => SendDone(c, call.FinalResult), call => SendWait(c, call));
        }

        private static string FirstWordOf(string line)
        {
            var s = (line ?? "").Trim();
            int end = s.IndexOfAny(new[] { ' ', '\t' });
            s = end < 0 ? s : s.Substring(0, end);
            return s.Length > 64 ? s.Substring(0, 64) : s;
        }

        // ---- the catalog: the host's commands that a client can run ----

        private static readonly Dictionary<ModPeer, uint> CatalogSeq = new Dictionary<ModPeer, uint>();

        /// <summary>A command was added: every client gets the list again.</summary>
        internal static void CatalogChanged()
        {
            if (channel == null || !Net.IsAuthority) return;
            foreach (var peer in Net.Peers) SendCatalog(peer);
        }

        private static void SendCatalog(ModPeer peer)
        {
            if (channel == null || !Net.IsAuthority || peer == null || !peer.HasChannel(GrantsNet.ChannelName)) return;
            var parts = new List<List<HostEntry>> { new List<HostEntry>() };
            int size = 16;
            foreach (var e in ConsoleFeature.HostCommands())
            {
                var cut = e;
                cut.Help = CutBytes(e.Help, HelpBytes);
                int n = Encoding.UTF8.GetByteCount(cut.Name) + Encoding.UTF8.GetByteCount(cut.Help) + 5;
                if (parts[parts.Count - 1].Count > 0 && size + n > PartLimit)
                {
                    if (parts.Count == MaxParts) break;
                    parts.Add(new List<HostEntry>());
                    size = 16;
                }
                parts[parts.Count - 1].Add(cut);
                size += n;
            }
            CatalogSeq.TryGetValue(peer, out var seq);
            CatalogSeq[peer] = ++seq;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                int index = i;
                channel.To(peer, TypeCatalog, w =>
                {
                    w.Write(seq);
                    w.Write((byte)index);
                    w.Write((byte)parts.Count);
                    w.Write((ushort)part.Count);
                    foreach (var e in part)
                    {
                        w.Write(e.Name);
                        w.Write(e.Help);
                        w.Write((byte)((e.NeedsCheats ? 1 : 0) | (e.HostOnly ? 2 : 0)));
                    }
                });
            }
        }

        private static Dictionary<string, HostEntry> catalog = new Dictionary<string, HostEntry>(StringComparer.OrdinalIgnoreCase);
        private static List<HostEntry>[] buffer;
        private static uint appliedSeq, bufferSeq;

        /// <summary>A client has the host's whole list.</summary>
        internal static bool CatalogKnown { get; private set; }

        /// <summary>The host's command of that name, or null.</summary>
        internal static HostEntry? HostCommand(string name) => name != null && catalog.TryGetValue(name, out var e) ? e : (HostEntry?)null;

        internal static IEnumerable<HostEntry> Catalog => catalog.Values;

        private static void OnCatalog(ModMessage msg)
        {
            if (!msg.IsFromHost) return;
            try
            {
                var r = msg.Reader;
                uint seq = r.ReadUInt32();
                int index = r.ReadByte(), parts = r.ReadByte(), count = r.ReadUInt16();
                if (index >= parts) throw new InvalidDataException("part " + index + " of " + parts);
                var list = new List<HostEntry>();
                for (int i = 0; i < count; i++)
                {
                    var e = new HostEntry { Name = r.ReadString(), Help = r.ReadString() };
                    int flags = r.ReadByte();
                    e.NeedsCheats = (flags & 1) != 0;
                    e.HostOnly = (flags & 2) != 0;
                    list.Add(e);
                }
                if (seq <= appliedSeq) return;
                if (seq > bufferSeq) { bufferSeq = seq; buffer = new List<HostEntry>[parts]; }
                else if (seq < bufferSeq) return;
                if (buffer.Length != parts) throw new InvalidDataException("the part count changed within a list");
                buffer[index] = list;
                foreach (var p in buffer) if (p == null) return;
                var next = new Dictionary<string, HostEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in buffer)
                    foreach (var e in p) next[e.Name] = e;
                catalog = next;
                appliedSeq = seq;
                bufferSeq = 0;
                buffer = null;
                CatalogKnown = true;
            }
            catch (Exception e) { Drop(TypeCatalog, e); }
        }
    }
}
