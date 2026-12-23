using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>One machine's players and what each may do: the body of a Grants message.</summary>
    internal sealed class GrantList
    {
        internal sealed class Row { internal string Capability; internal ModPermission[] Answers; }   // one answer per player, in order

        internal uint[] Players;
        internal readonly List<Row> Rows = new List<Row>();
    }

    /// <summary>
    /// A client's copy of the host's answers. A list may come in several parts, each complete in itself; it applies when
    /// all are in, and only when it's newer than the one in use.
    /// </summary>
    internal sealed class GrantsInbox
    {
        private sealed class Part
        {
            internal uint[] Players;
            internal readonly List<GrantList.Row> Rows = new List<GrantList.Row>();
        }

        private uint applied, buffering;
        private Part[] buffer;
        private Dictionary<uint, Dictionary<string, ModPermission>> table = new Dictionary<uint, Dictionary<string, ModPermission>>();

        /// <summary>The sequence number of the list in use; 0 before the first.</summary>
        internal uint Applied => applied;

        /// <summary>The capabilities listed for that player, or null when no list has named it.</summary>
        internal Dictionary<string, ModPermission> Row(uint networkId) => table.TryGetValue(networkId, out var row) ? row : null;

        internal void Clear()
        {
            applied = buffering = 0;
            buffer = null;
            table = new Dictionary<uint, Dictionary<string, ModPermission>>();
        }

        /// <summary>
        /// Takes one part, from the sequence number on. True when it completed a list, which is now in use. Throws on a part
        /// that can't be read, leaving everything as it was. Bytes after what is known here are ignored.
        /// </summary>
        internal bool Receive(BinaryReader r)
        {
            uint seq = r.ReadUInt32();
            int index = r.ReadByte(), parts = r.ReadByte();
            if (index >= parts) throw new InvalidDataException("part " + index + " of " + parts);
            var part = Read(r);
            if (seq <= applied) return false;
            if (seq > buffering) { buffering = seq; buffer = new Part[parts]; }
            else if (seq < buffering) return false;
            if (buffer.Length != parts) throw new InvalidDataException("the part count changed within a list");
            buffer[index] = part;
            foreach (var p in buffer) if (p == null) return false;

            var next = new Dictionary<uint, Dictionary<string, ModPermission>>();
            foreach (var p in buffer)
                for (int i = 0; i < p.Players.Length; i++)
                {
                    if (!next.TryGetValue(p.Players[i], out var row))
                        next[p.Players[i]] = row = new Dictionary<string, ModPermission>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in p.Rows) row[c.Capability] = c.Answers[i];
                }
            table = next;
            applied = seq;
            buffering = 0;
            buffer = null;
            return true;
        }

        private static Part Read(BinaryReader r)
        {
            int players = r.ReadByte();
            if (players < 1 || players > GrantsNet.MaxPlayers) throw new InvalidDataException("player count " + players);
            var part = new Part { Players = new uint[players] };
            for (int i = 0; i < players; i++) part.Players[i] = r.ReadUInt32();
            var reasons = new string[r.ReadByte()];
            for (int i = 0; i < reasons.Length; i++) reasons[i] = r.ReadString();
            int caps = r.ReadUInt16();
            for (int i = 0; i < caps; i++)
            {
                var row = new GrantList.Row { Capability = r.ReadString(), Answers = new ModPermission[players] };
                for (int j = 0; j < players; j++)
                {
                    int a = r.ReadByte();
                    row.Answers[j] = a == GrantsNet.AnswerYes ? new ModPermission(ModPermissionState.Yes, "")
                        : new ModPermission(ModPermissionState.No, reasons[a]);
                }
                part.Rows.Add(row);
            }
            return part;
        }
    }

    /// <summary>
    /// The cwan.moddingtoolkit.cmd channel. The host sends each client the answers for that PC's players (Grants); a client
    /// reports the commands it ran itself (Did). Types 1, 2, 3, 5 and 7 run commands on the host (CommandNet).
    /// </summary>
    internal static class GrantsNet
    {
        internal const string ChannelName = "cwan.moddingtoolkit.cmd";
        internal const byte TypeGrants = 4, TypeDid = 6;
        internal const byte AnswerYes = 255;
        internal const int MaxPlayers = 4;

        private const int MaxMessage = 1000, PartLimit = 900, MaxReasons = 254, MaxParts = 255, MaxText = 300;
        private const int Burst = 10;
        private const float Refill = 5f, DroppingLogInterval = 60f;
        private const string TooLongReason = "Not allowed (the reason was too long to send).";

        private sealed class Sent { internal uint Seq; internal byte[] Bytes; internal bool Warned; }
        private sealed class Bucket { internal float Tokens = Burst, At, LoggedAt = float.NegativeInfinity; internal bool BadPlayer; }

        private static readonly Dictionary<ModPeer, Sent> SentTo = new Dictionary<ModPeer, Sent>();
        private static readonly Dictionary<uint, Bucket> Reports = new Dictionary<uint, Bucket>();   // by ConnectionId
        private static readonly HashSet<byte> Malformed = new HashSet<byte>();
        private static readonly ModPlayer[] NoTargets = new ModPlayer[0];
        private static bool notHostLogged;
        private static ModChannel channel;

        /// <summary>A client's copy of the host's answers.</summary>
        internal static readonly GrantsInbox Inbox = new GrantsInbox();

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[cmd] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[cmd] " + s);

        internal static ModChannel Channel => channel;

        /// <summary>
        /// Takes one of the peer's tokens (bursts of 10, 5 a second) for a Run or Did frame; false when it's over. Logs dropping
        /// at most once a minute per peer.
        /// </summary>
        internal static bool TakeToken(ModPeer peer)
        {
            float now = Time.realtimeSinceStartup;
            var bucket = BucketOf(peer, now);
            bucket.Tokens = Math.Min(Burst, bucket.Tokens + (now - bucket.At) * Refill);
            bucket.At = now;
            if (bucket.Tokens < 1f)
            {
                if (now - bucket.LoggedAt >= DroppingLogInterval) { bucket.LoggedAt = now; Warn("too many commands from " + peer.Name + "; dropping some"); }
                return false;
            }
            bucket.Tokens -= 1f;
            return true;
        }

        private static Bucket BucketOf(ModPeer peer, float now)
        {
            if (!Reports.TryGetValue(peer.ConnectionId, out var bucket)) Reports[peer.ConnectionId] = bucket = new Bucket { At = now };
            return bucket;
        }

        internal static PeerState HostHasChannel => channel != null ? channel.HostHasChannel : PeerState.Unknown;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            channel = NetFeature.Channel(plugin, ChannelName);
            channel.MaxMessageSize = MaxMessage;
            channel.On(TypeGrants, OnGrants);
            channel.On(TypeDid, OnDid);
            NetFeature.PeerReady += peer => SentTo.Remove(peer);   // new again: the next pass sends it
            NetFeature.PeerLeft += peer => { SentTo.Remove(peer); Reports.Remove(peer.ConnectionId); };
            NetFeature.SessionChanged += () =>
            {
                SentTo.Clear();
                Reports.Clear();
                Malformed.Clear();
                notHostLogged = false;
                Inbox.Clear();
            };
        }

        private static void Drop(byte type, Exception e)
        {
            if (Malformed.Add(type)) Warn("a message of type " + type + " couldn't be read and was dropped (logged once a session): " + e.Message);
        }

        // ---- Grants ----

        /// <summary>
        /// The list as message bodies without the sequence number, each complete in itself and, with the number, at most
        /// <paramref name="partLimit"/> bytes. Capabilities fill the parts in order.
        /// </summary>
        internal static List<byte[]> Encode(GrantList list, int partLimit = PartLimit)
        {
            int players = list.Players.Length;
            // seq, part, parts, player count, ids, reason count, cap count
            int header = 4 + 1 + 1 + 1 + 4 * players + 1 + 2;
            var parts = new List<KeyValuePair<List<string>, List<KeyValuePair<string, byte[]>>>>();
            var reasons = new List<string>();
            var rows = new List<KeyValuePair<string, byte[]>>();
            int size = header;

            foreach (var row in list.Rows)
            {
                var texts = new string[players];
                for (int i = 0; i < players; i++) texts[i] = row.Answers[i].State == ModPermissionState.Yes ? null : row.Answers[i].Reason ?? "";
                int rowSize = StringSize(row.Capability) + players;
                if (header + rowSize + NewReasonsSize(texts, new List<string>()) > partLimit)
                    for (int i = 0; i < players; i++) if (texts[i] != null) texts[i] = TooLongReason;

                int added = rowSize + NewReasonsSize(texts, reasons);
                if (rows.Count > 0 && (size + added > partLimit || reasons.Count + NewReasons(texts, reasons).Count > MaxReasons))
                {
                    parts.Add(new KeyValuePair<List<string>, List<KeyValuePair<string, byte[]>>>(reasons, rows));
                    reasons = new List<string>();
                    rows = new List<KeyValuePair<string, byte[]>>();
                    size = header;
                    added = rowSize + NewReasonsSize(texts, reasons);
                }
                reasons.AddRange(NewReasons(texts, reasons));
                var answers = new byte[players];
                for (int i = 0; i < players; i++) answers[i] = texts[i] == null ? AnswerYes : (byte)reasons.IndexOf(texts[i]);
                rows.Add(new KeyValuePair<string, byte[]>(row.Capability, answers));
                size += added;
            }
            parts.Add(new KeyValuePair<List<string>, List<KeyValuePair<string, byte[]>>>(reasons, rows));

            var bodies = new List<byte[]>();
            int count = Math.Min(parts.Count, MaxParts);
            for (int n = 0; n < count; n++)
                using (var ms = new MemoryStream())
                using (var w = new BinaryWriter(ms, new UTF8Encoding(false)))
                {
                    w.Write((byte)n);
                    w.Write((byte)count);
                    w.Write((byte)players);
                    foreach (var id in list.Players) w.Write(id);
                    w.Write((byte)parts[n].Key.Count);
                    foreach (var reason in parts[n].Key) w.Write(reason);
                    w.Write((ushort)parts[n].Value.Count);
                    foreach (var row in parts[n].Value) { w.Write(row.Key); w.Write(row.Value); }
                    w.Flush();
                    bodies.Add(ms.ToArray());
                }
            return bodies;
        }

        private static int StringSize(string s)
        {
            int n = Encoding.UTF8.GetByteCount(s);
            return n + (n < 128 ? 1 : 2);
        }

        private static List<string> NewReasons(string[] texts, List<string> have)
        {
            var list = new List<string>();
            foreach (var t in texts) if (t != null && !have.Contains(t) && !list.Contains(t)) list.Add(t);
            return list;
        }

        private static int NewReasonsSize(string[] texts, List<string> have)
        {
            int size = 0;
            foreach (var t in NewReasons(texts, have)) size += StringSize(t);
            return size;
        }

        private static void OnGrants(ModMessage msg)
        {
            if (!msg.IsFromHost)
            {
                if (!notHostLogged) { notHostLogged = true; Warn("a permission list that isn't from the host was ignored (logged once a session)"); }
                return;
            }
            try { if (Inbox.Receive(msg.Reader)) PermissionsFeature.MarkDirty(); }
            catch (Exception e) { Drop(TypeGrants, e); }
        }

        /// <summary>On the host: sends each client its players' answers when they differ from what it has.</summary>
        internal static void HostPass()
        {
            if (channel == null) return;
            foreach (var peer in Net.Peers)
            {
                if (!peer.HasChannel(ChannelName)) continue;
                var players = new List<ModPlayer>();
                foreach (var p in Net.Players) if (!p.IsLocal && p.ConnectionId == peer.ConnectionId) players.Add(p);
                if (players.Count == 0) continue;   // not spawned yet: a later pass sends it
                players.Sort((a, b) => a.NetworkId.CompareTo(b.NetworkId));
                if (players.Count > MaxPlayers) players.RemoveRange(MaxPlayers, players.Count - MaxPlayers);

                var list = new GrantList { Players = new uint[players.Count] };
                for (int i = 0; i < players.Count; i++) list.Players[i] = players[i].NetworkId;
                foreach (var cap in PermissionsFeature.Declared)
                {
                    var row = new GrantList.Row { Capability = cap.Name, Answers = new ModPermission[players.Count] };
                    for (int i = 0; i < players.Count; i++) row.Answers[i] = PermissionsFeature.Evaluate(players[i], cap.Name, NoTargets);
                    list.Rows.Add(row);
                }
                var bodies = Encode(list);
                var all = Join(bodies);
                if (!SentTo.TryGetValue(peer, out var sent)) SentTo[peer] = sent = new Sent();
                if (sent.Bytes != null && Same(sent.Bytes, all)) continue;

                uint seq = ++sent.Seq;
                sent.Bytes = all;
                foreach (var body in bodies)
                {
                    var result = channel.To(peer, TypeGrants, w => { w.Write(seq); w.Write(body); });
                    if (result == ModSendResult.Queued) continue;
                    if (!sent.Warned) { sent.Warned = true; Warn("the permission list for " + peer.Name + " couldn't be sent (" + result + "); trying again (logged once)"); }
                    sent.Bytes = null;
                    break;
                }
            }
        }

        private static byte[] Join(List<byte[]> bodies)
        {
            var ms = new MemoryStream();
            foreach (var b in bodies) ms.Write(b, 0, b.Length);
            return ms.ToArray();
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // ---- Did ----

        /// <summary>On a client: tells the host what a command did here. Nothing when the host's toolkit can't take it.</summary>
        internal static void SendDid(ModPlayer actor, string line, string result)
        {
            if (channel == null || actor == null || !Net.IsOnlineClient || channel.HostHasChannel != PeerState.Present) return;
            channel.ToHost(TypeDid, w => { w.Write(actor.NetworkId); w.Write(Cut(line)); w.Write(Cut(result)); });
        }

        private static string Cut(string s)
        {
            s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ');   // one log line
            return s.Length > MaxText ? s.Substring(0, MaxText) : s;
        }

        private static void OnDid(ModMessage msg)
        {
            if (!Net.IsAuthority || msg.From == null) return;
            var peer = msg.From;
            ModPlayer actor;
            string line, result;
            try
            {
                actor = msg.ReadOwnPlayer();
                line = Cut(msg.Reader.ReadString());
                result = Cut(msg.Reader.ReadString());
            }
            catch (Exception e) { Drop(TypeDid, e); return; }

            if (actor == null)
            {
                var bad = BucketOf(peer, Time.realtimeSinceStartup);
                if (!bad.BadPlayer) { bad.BadPlayer = true; Warn(peer.Name + " reported a command for a player that isn't theirs"); }
                return;
            }
            if (!TakeToken(peer)) return;
            Log("reported by " + peer.Name + "'s PC (not checked): " + actor.Name + ": \"" + line + "\" -> " + result);
            var words = new List<Word>();
            if (!CommandLine.Split(line, words, out _) || words.Count == 0) return;
            var name = words[0].Text;
            words.RemoveAt(0);
            ConsoleFeature.TakeOptions(words, out _, out _);
            var rest = new string[words.Count];
            for (int i = 0; i < rest.Length; i++) rest[i] = words[i].Text;
            ConsoleFeature.FireRan(actor, peer, name, rest, null, ModCommandResult.Ran, result, false, true);
        }
    }
}
