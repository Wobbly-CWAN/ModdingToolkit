using System;
using System.Collections.Generic;
using System.Text;

namespace ModdingToolkit
{
    /// <summary>
    /// Host-to-client sync of per-world settings (D41). The authority sends, a client with the toolkit applies; only the host's
    /// messages are accepted. Offline nothing is sent. A client never writes files.
    /// Wire (channel "cwan.moddingtoolkit.world", each message at most 1000 bytes):
    ///   byte Version (1), byte type, then for type Values and Delta a run of entries until the end of the payload:
    ///   entry = str guid, str id (section + U+0001 + key), str value; str = ushort little-endian byte length + UTF-8.
    ///   types: 1 Begin (starts a snapshot), 2 Values (part of a snapshot), 3 End (snapshot complete: apply),
    ///          4 Delta (apply now), 5 Clear (the world unloaded).
    /// The channel is reliable and ordered, so a snapshot is Begin, Values..., End.
    /// </summary>
    internal static partial class WorldFeature
    {
        private const string ChannelName = "cwan.moddingtoolkit.world";
        private const byte WireVersion = 1, TBegin = 1, TValues = 2, TEnd = 3, TDelta = 4, TClear = 5;
        private const int MaxPending = 4 * 1024 * 1024;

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
        private static Dictionary<string, Dictionary<string, string>> pendingSnap;
        private static int pendingBytes;
        private static readonly HashSet<uint> BadPeers = new HashSet<uint>();
        private static readonly HashSet<string> TooBig = new HashSet<string>();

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

        private static void OnPeerJoined(ModPeer peer)
        {
            if (peer == null || peer.IsHost || !CanSend()) return;
            if (loadedSlot == 0)
            {
                // Tell it there's no world, so it doesn't wait for values that never come.
                try { Send(peer, new[] { WireVersion, TClear }); }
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
                var entries = new List<Entry>();
                foreach (var st in ByGuid.Values)
                    if (st.Active) entries.AddRange(Effective(st));
                var msgs = new List<byte[]> { new[] { WireVersion, TBegin } };
                msgs.AddRange(Pack(TValues, entries));
                msgs.Add(new[] { WireVersion, TEnd });
                foreach (var m in msgs) Send(to, m);
                Log($"sent the world's settings to {(to == null ? "all clients" : to.ToString())} ({entries.Count} values)");
            }
            catch (Exception e) { Warn("sending the snapshot failed: " + e.Message); }
        }

        /// <summary>A file that joined a loaded world late (its mod called For after the load): send its values as a delta.</summary>
        private static void HostSendFile(FileState st)
        {
            try
            {
                if (!CanSend()) return;
                var entries = Effective(st);
                if (entries.Count == 0) return;
                foreach (var m in Pack(TDelta, entries)) Send(null, m);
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
                foreach (var m in Pack(TDelta, new List<Entry> { new Entry { Guid = st.Guid, Id = id, Value = v } })) Send(null, m);
            }
            catch (Exception e) { Warn("sending a changed value failed: " + e.Message); }
        }

        /// <summary>
        /// What clients should hold for this file: the host's current value of every bound setting (which is the file's value,
        /// or the default when the file has none or a value the setting doesn't accept), plus every unbound value in the file.
        /// Otherwise a client would fall back to its own default or its own reading of the file's text, which can differ.
        /// </summary>
        private static List<Entry> Effective(FileState st)
        {
            var entries = new List<Entry>();
            foreach (var kv in st.Raw) if (!st.BoundById.ContainsKey(kv.Key)) entries.Add(new Entry { Guid = st.Guid, Id = kv.Key, Value = kv.Value });
            foreach (var kv in st.BoundById)
            {
                string v;
                try { v = kv.Value.CurrentRaw(); } catch { continue; }
                if (v != null) entries.Add(new Entry { Guid = st.Guid, Id = kv.Key, Value = v });
            }
            return entries;
        }

        private static void HostSendClear()
        {
            try { if (CanSend()) Send(null, new[] { WireVersion, TClear }); }
            catch (Exception e) { Warn("sending the world clear failed: " + e.Message); }
        }

        private static void Send(ModPeer to, byte[] msg)
        {
            if (to == null) chan.SendToClients(msg); else chan.SendTo(to, msg);
        }

        /// <summary>Packs entries into messages of at most MaxPayload bytes. An entry too big for one message is logged and left out.</summary>
        private static List<byte[]> Pack(byte type, List<Entry> entries)
        {
            var res = new List<byte[]>();
            var buf = new List<byte> { WireVersion, type };
            int count = 0;
            foreach (var e in entries)
            {
                var b = new List<byte>();
                bool fits = PutStr(b, e.Guid) & PutStr(b, e.Id) & PutStr(b, e.Value);
                if (!fits || b.Count + 2 > ModChannel.MaxPayload)
                {
                    if (TooBig.Add(e.Guid + e.Id)) Warn($"{e.Guid}: a value of {e.Id.Replace('\u0001', '.')} is {b.Count} bytes, over the {ModChannel.MaxPayload - 2} byte limit of one message; not sent to clients");
                    continue;
                }
                if (buf.Count + b.Count > ModChannel.MaxPayload) { res.Add(buf.ToArray()); buf = new List<byte> { WireVersion, type }; count = 0; }
                buf.AddRange(b); count++;
            }
            if (count > 0) res.Add(buf.ToArray());
            return res;
        }

        /// <summary>Appends a length-prefixed string. False when it's too long for the prefix; Pack then leaves the entry out.</summary>
        private static bool PutStr(List<byte> b, string s)
        {
            var u = Encoding.UTF8.GetBytes(s ?? "");
            bool ok = u.Length <= ushort.MaxValue;
            if (!ok) u = new byte[0];
            b.Add((byte)(u.Length & 0xFF)); b.Add((byte)(u.Length >> 8));
            b.AddRange(u);
            return ok;
        }

        // ---- client side ----

        private static void OnPeerLeft(ModPeer peer)
        {
            if (peer != null && peer.IsHost) UnloadClient("the host left");
        }

        private static void ClientSessionReset()
        {
            BadPeers.Clear();
            hostNoWorld = false;
            UnloadClient("the session changed");
        }

        private static void OnReceived(ModPeer from, byte[] d)
        {
            try
            {
                // Only the host sends; a client takes nothing from other peers, and the authority takes nothing at all.
                if (from == null || !from.IsHost || !NetFeature.IsOnlineClient()) return;
                if (d == null || d.Length < 2) { Bad(from, "message too short"); return; }
                if (d[0] != WireVersion)
                {
                    if (!versionLogged) { versionLogged = true; Warn($"the host sent world settings in format version {d[0]}; this toolkit speaks {WireVersion}. Update ModdingToolkit on both machines."); }
                    return;
                }
                switch (d[1])
                {
                    case TBegin: pendingSnap = new Dictionary<string, Dictionary<string, string>>(); pendingBytes = 0; hostNoWorld = false; break;
                    case TValues: OnValues(Parse(d)); break;
                    case TEnd: OnEnd(); break;
                    case TDelta: OnDelta(Parse(d)); break;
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

        private static List<Entry> Parse(byte[] d)
        {
            var res = new List<Entry>();
            int pos = 2;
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
            if (loadedSlot != 0) { Warn("ignored the host's world settings: this machine still has its own world loaded"); return; }
            foreach (var g in snap.Keys)
                if (!ByGuid.ContainsKey(g)) ByGuid[g] = new FileState { Guid = g };   // a mod that calls For later still finds its values
            clientLoaded = true;
            foreach (var st in new List<FileState>(ByGuid.Values))
            {
                st.Raw.Clear();
                if (snap.TryGetValue(st.Guid, out var m)) foreach (var kv in m) st.Raw[kv.Key] = kv.Value;
                st.Active = true; st.Slot = 0; st.Dirty = false; st.Path = st.TmpPath = null;
                var fire = new List<Action>();
                foreach (var b in st.Bound.ToArray()) b.Apply(st.Raw.TryGetValue(Id(b.Section, b.Key), out var raw) ? raw : null, true, fire);
                Finish(st, fire);
            }
            Log("received the host's world settings");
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

        /// <summary>Back to defaults: Changed for differences, WorldChanged. Also forgets a half-received snapshot.</summary>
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
