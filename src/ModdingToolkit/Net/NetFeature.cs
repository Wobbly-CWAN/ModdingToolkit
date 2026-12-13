using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// The network facade and the mod channel (feature E). This class holds no game types: GameNet does, so a
    /// build that lacks them fails inside one GameNet call, never here. Everything runs on the main thread;
    /// game callbacks from other threads are queued.
    /// </summary>
    internal static class NetFeature
    {
        private const float HelloTimeout = 10f;

        internal static event Action<ModPeer> PeerReady;
        internal static event Action<ModPeer> PeerLeft;
        internal static event Action SessionChanged;

        /// <summary>True when Init succeeded (the game has the types the feature needs).</summary>
        internal static bool Ready { get; private set; }

        private enum Kind { None, Offline, Host, Client }

        private sealed class PeerRec
        {
            internal uint Id; internal ModPeer Peer; internal string ToolkitVersion = "";
            internal Dictionary<string, string> Sides = new Dictionary<string, string>();
            internal readonly HashSet<string> Notified = new HashSet<string>();
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, ModChannel> ByName = new Dictionary<string, ModChannel>();
        private static readonly Dictionary<uint, ModChannel> ByHash = new Dictionary<uint, ModChannel>();
        private static readonly Dictionary<uint, PeerRec> PeerRecs = new Dictionary<uint, PeerRec>();
        private static readonly Dictionary<uint, float> Pending = new Dictionary<uint, float>();
        private static readonly ConcurrentQueue<Action> MainQueue = new ConcurrentQueue<Action>();
        private static ModPeer[] peerSnapshot = new ModPeer[0];
        private static int mainThread;
        private static Kind kind;
        private static PeerState hostState = PeerState.Unknown;
        private static float joinedAt = -1f;
        private static bool warnedVersion;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            GameNet.Probe();
            mainThread = Thread.CurrentThread.ManagedThreadId;
            GameNet.Subscribe();
            Ready = true;
            plugin.StartCoroutine(Pump());
            Log("network feature on (mod channel message id " + GameNet.MessageId + ")");
        }

        internal static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[net] " + s);
        internal static void LogError(string s) => ModdingToolkitPlugin.LogSource?.LogError("[net] " + s);
        private static void LogWarn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[net] " + s);

        private static bool OnMain => Thread.CurrentThread.ManagedThreadId == mainThread;
        private static void RunOnMain(Action a) { if (OnMain) a(); else MainQueue.Enqueue(a); }

        // ---- facade ----

        internal static bool IsAuthority() { if (!Ready) return false; var s = GameNet.ReadState(); return s.Exists && s.Server; }
        internal static bool IsOffline() { if (!Ready) return false; var s = GameNet.ReadState(); return s.Exists && s.Offline; }
        internal static bool IsOnlineClient() { if (!Ready) return false; var s = GameNet.ReadState(); return s.Exists && s.Connected && !s.Server; }
        internal static bool InSession() { if (!Ready) return false; var s = GameNet.ReadState(); return s.Exists && s.Connected; }
        internal static IReadOnlyList<ModPlayer> LocalPlayers() => Ready && InSession() ? ModdingToolkit.Players.Read(true) : new ModPlayer[0];
        internal static IReadOnlyList<ModPlayer> Players() => Ready && InSession() ? ModdingToolkit.Players.Read(false) : new ModPlayer[0];
        internal static IReadOnlyList<ModPeer> Peers() => peerSnapshot;

        /// <summary>The ModdingToolkit version in the peer's hello ("" when unknown). Any thread.</summary>
        internal static string ToolkitVersionOf(ModPeer peer) => peer?.ToolkitVersion ?? "";

        /// <summary>
        /// True when the active scene isn't the main menu. The game can keep a session for a moment on the menu: a Steam
        /// invite accepted inside a world loads the menu and runs slot selection before it leaves the old session, so
        /// <see cref="IsAuthority"/> is still true there. The arcade lobby, and a scene the game doesn't know (or none
        /// yet), count as not the menu. Never throws: if the game check fails, it falls back to Unity's scene name.
        /// </summary>
        internal static bool InWorldScene()
        {
            if (!gameSceneCheckFailed)
            {
                try { return !GameNet.InMainMenu(); }
                catch (Exception e) { gameSceneCheckFailed = true; LogWarn("the game's scene check failed, using Unity's scene name: " + e.Message); }
            }
            try { return SceneManager.GetActiveScene().name != "MainMenu"; }
            catch (Exception) { return true; }
        }

        private static bool gameSceneCheckFailed;

        internal static PeerState HostToolkit()
        {
            if (!Ready) return PeerState.Unknown;
            if (IsAuthority()) return PeerState.Present;
            return IsOnlineClient() ? hostState : PeerState.Unknown;
        }

        // ---- channels ----

        internal static ModChannel Channel(BaseUnityPlugin mod, string name)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (string.IsNullOrEmpty(name)) name = mod.Info.Metadata.GUID;
            ModChannel c;
            lock (Sync)
            {
                if (ByName.TryGetValue(name, out c)) return c;
                uint h = NetWire.Hash(name);
                if (ByHash.TryGetValue(h, out var other))
                    throw new InvalidOperationException($"Channel name '{name}' collides with '{other.Name}' (same hash); pick another name.");
                c = new ModChannel(name, mod);
                ByName[name] = c; ByHash[h] = c;
            }
            if (Ready) RunOnMain(() => { SendInfoToAll(); foreach (var rec in SnapshotRecs()) NotifyJoins(rec); });
            return c;
        }

        internal static PeerState HostHasChannel(ModChannel c)
        {
            if (!Ready) return PeerState.Unknown;
            if (IsAuthority()) return PeerState.Present;
            var s = HostToolkit();
            if (s != PeerState.Present) return s;
            var host = HostRec();
            return host != null && host.Peer.HasChannel(c.Name) ? PeerState.Present : PeerState.Absent;
        }

        internal static void SendToHost(ModChannel c, byte[] payload)
        {
            if (!CheckSend(c, payload, out var data)) return;
            RunOnMain(() =>
            {
                if (!IsOnlineClient()) return; // the host and offline play handle things in-process
                var host = HostRec();
                if (host == null || !host.Peer.HasChannel(c.Name)) { Debug("SendToHost on '" + c.Name + "' dropped: host has no such channel"); return; }
                GameNet.Send(host.Id, NetWire.Frame(NetWire.Data, NetWire.Hash(c.Name), data, data.Length));
            });
        }

        internal static void SendToClients(ModChannel c, byte[] payload)
        {
            if (!CheckSend(c, payload, out var data)) return;
            RunOnMain(() =>
            {
                if (!IsAuthority() || IsOffline()) return;
                var frame = NetWire.Frame(NetWire.Data, NetWire.Hash(c.Name), data, data.Length);
                foreach (var rec in SnapshotRecs()) if (rec.Peer.HasChannel(c.Name)) GameNet.Send(rec.Id, frame);
            });
        }

        internal static void SendTo(ModChannel c, ModPeer peer, byte[] payload)
        {
            if (peer == null || !CheckSend(c, payload, out var data)) return;
            RunOnMain(() =>
            {
                if (!PeerRecs.TryGetValue(peer.ConnectionId, out var rec) || rec.Peer != peer || !peer.HasChannel(c.Name)) { Debug("SendTo on '" + c.Name + "' dropped: peer not ready or lacks the channel"); return; }
                GameNet.Send(rec.Id, NetWire.Frame(NetWire.Data, NetWire.Hash(c.Name), data, data.Length));
            });
        }

        private static bool CheckSend(ModChannel c, byte[] payload, out byte[] data)
        {
            data = payload ?? new byte[0];
            if (!Ready || c == null) return false;
            if (data.Length > ModChannel.MaxPayload)
            {
                LogError($"channel '{c.Name}': payload of {data.Length} bytes is over the {ModChannel.MaxPayload} byte limit; not sent");
                return false;
            }
            if (!InSession() || IsOffline()) return false;
            if (!OnMain) data = (byte[])data.Clone(); // the caller may reuse its array
            return true;
        }

        private static void Debug(string s) => ModdingToolkitPlugin.LogSource?.LogDebug("[net] " + s);

        // ---- game events (main thread, or queued to it) ----

        /// <summary>The authority accepted a remote player: say hello. A new connection with a known id replaces the old peer.</summary>
        internal static void OnPeerAccepted(uint id, string name, bool me)
        {
            if (me) return;
            RunOnMain(() =>
            {
                SyncKind();
                if (!IsAuthority() || IsOffline()) return;
                RemovePeer(id);
                Pending[id] = Time.realtimeSinceStartup;
                GameNet.Send(id, NetWire.BuildHello(NetWire.Hello, LocalHello()));
                Debug("hello sent to connection " + id);
            });
        }

        internal static void OnPeerGone(uint id) => RunOnMain(() => { SyncKind(); Pending.Remove(id); RemovePeer(id); });

        internal static void OnClientConnected() => RunOnMain(() => SyncKind()); // StartSession starts the hello timeout

        // Steam and EOS (online and offline) already read as disconnected when they raise this, so SyncKind ends the
        // session first. The resets after it cover any path that still reads as connected; the next poll ends that one.
        internal static void OnDisconnected() => RunOnMain(() => { SyncKind(); ResetPeers(); hostState = PeerState.Unknown; joinedAt = -1f; Pending.Clear(); });

        internal static void OnPacket(uint senderId, bool senderIsHost, string senderName, byte[] frame)
        {
            if (!NetWire.TryHeader(frame, out var type, out var hash))
            {
                if (frame.Length >= 3 && frame[0] == NetWire.Magic0 && frame[1] == NetWire.Magic1 && frame[2] != NetWire.Version && !warnedVersion)
                { warnedVersion = true; LogWarn("received a toolkit message of format version " + frame[2] + "; this toolkit speaks " + NetWire.Version + ". Update ModdingToolkit on both machines."); }
                return;
            }
            RunOnMain(() =>
            {
                try
                {
                    SyncKind(); // a session must start (and fire SessionChanged) before any of its messages are handled
                    Handle(senderId, senderIsHost, senderName, frame, type, hash);
                }
                catch (Exception e) { LogError("handling a message from " + senderId + " failed: " + e); }
            });
        }

        private static void Handle(uint id, bool fromHost, string name, byte[] frame, byte type, uint hash)
        {
            bool authority = IsAuthority(), client = IsOnlineClient();
            if (type == NetWire.Data)
            {
                if (!PeerRecs.TryGetValue(id, out var rec)) return;
                ModChannel c; lock (Sync) ByHash.TryGetValue(hash, out c);
                if (c == null) return;
                c.RaiseReceived(rec.Peer, NetWire.Slice(frame));
                return;
            }
            if (type != NetWire.Hello && type != NetWire.HelloAck) return;
            // The authority takes answers from remote clients; a client takes the host's hello and later updates.
            if (authority ? (fromHost || IsOffline() || type != NetWire.HelloAck) : (!client || !fromHost)) return;
            NetWire.HelloInfo info;
            try { info = NetWire.ParseHello(frame); }
            catch (Exception e) { LogWarn("ignoring a malformed hello from connection " + id + ": " + e.Message); return; }

            // A client answers the host's hello. Nobody answers an ack, except the host's one reply below, so nothing loops.
            if (client && type == NetWire.Hello) GameNet.Send(id, NetWire.BuildHello(NetWire.HelloAck, LocalHello()));

            bool isNew = !PeerRecs.TryGetValue(id, out var r);
            if (isNew)
            {
                r = new PeerRec { Id = id, Peer = new ModPeer(id, string.IsNullOrEmpty(name) ? (client ? GameNet.HostName() : null) ?? (client ? "Host" : "Player " + id) : name, fromHost) };
                PeerRecs[id] = r;
            }
            r.ToolkitVersion = info.ToolkitVersion; r.Peer.ToolkitVersion = info.ToolkitVersion; r.Sides = info.Sides;
            r.Peer.Channels.Clear(); foreach (var ch in info.Channels) r.Peer.Channels.Add(ch);
            r.Peer.Mods.Clear(); foreach (var kv in info.Mods) r.Peer.Mods[kv.Key] = kv.Value;
            if (isNew)
            {
                Pending.Remove(id);
                if (client) hostState = PeerState.Present;
                // The hello this client answered may predate a channel the host opened since (SendInfoToAll skipped
                // the client, which had no record yet), so send the current info back. The client never answers it.
                if (authority) GameNet.Send(id, NetWire.BuildHello(NetWire.HelloAck, LocalHello()));
                RebuildSnapshot();
                Log($"peer {r.Peer}: ModdingToolkit {r.ToolkitVersion}, mods [{Join(info.Mods, null)}], sides [{Join(info.Sides, null)}], channels [{string.Join(", ", info.Channels)}]");
                Raise(PeerReady, r.Peer, "PeerReady");
            }
            NotifyJoins(r);
        }

        private static void NotifyJoins(PeerRec rec)
        {
            List<ModChannel> mine; lock (Sync) mine = new List<ModChannel>(ByName.Values);
            foreach (var c in mine)
                if (rec.Peer.HasChannel(c.Name) && rec.Notified.Add(c.Name)) c.RaisePeerJoined(rec.Peer);
        }

        // ---- peers ----

        private static List<PeerRec> SnapshotRecs() => new List<PeerRec>(PeerRecs.Values);

        private static PeerRec HostRec()
        {
            foreach (var r in PeerRecs.Values) if (r.Peer.IsHost) return r;
            return null;
        }

        private static void RebuildSnapshot()
        {
            var a = new ModPeer[PeerRecs.Count]; int i = 0;
            foreach (var r in PeerRecs.Values) a[i++] = r.Peer;
            peerSnapshot = a;
        }

        private static void RemovePeer(uint id)
        {
            if (!PeerRecs.TryGetValue(id, out var r)) return;
            PeerRecs.Remove(id);
            RebuildSnapshot();
            Log($"peer {r.Peer} left");
            Raise(PeerLeft, r.Peer, "PeerLeft");
        }

        private static void ResetPeers() { foreach (var id in new List<uint>(PeerRecs.Keys)) RemovePeer(id); }

        private static void SendInfoToAll()
        {
            if (PeerRecs.Count == 0) return;
            var frame = NetWire.BuildHello(NetWire.HelloAck, LocalHello());
            foreach (var r in SnapshotRecs()) GameNet.Send(r.Id, frame);
        }

        // ---- hello content ----

        private static NetWire.HelloInfo LocalHello()
        {
            var h = new NetWire.HelloInfo { ToolkitVersion = MyPluginInfo.PLUGIN_VERSION };
            foreach (var m in ToolkitMod.Snapshot()) h.Mods[m.Info.Metadata.GUID] = m.Info.Metadata.Version.ToString();
            foreach (var kv in LocalSides()) h.Sides[kv.Key] = kv.Value.Key + (kv.Value.Value != 1 ? "/p" + kv.Value.Value : "");
            lock (Sync) h.Channels.AddRange(ByName.Keys);
            return h;
        }

        /// <summary>GUID to (side, protocol) for every loaded plugin that declares [ModNetwork].</summary>
        private static Dictionary<string, KeyValuePair<NetworkSide, int>> LocalSides()
        {
            var d = new Dictionary<string, KeyValuePair<NetworkSide, int>>();
            foreach (var info in Chainloader.PluginInfos.Values)
            {
                try
                {
                    if (info.Instance == null) continue;
                    var attrs = info.Instance.GetType().GetCustomAttributes(typeof(ModNetworkAttribute), false);
                    if (attrs.Length > 0) { var a = (ModNetworkAttribute)attrs[0]; d[info.Metadata.GUID] = new KeyValuePair<NetworkSide, int>(a.Side, a.Protocol); }
                }
                catch (Exception) { }
            }
            return d;
        }

        private static string LocalModsLine()
        {
            var sides = LocalSides(); var parts = new List<string>();
            foreach (var info in Chainloader.PluginInfos.Values)
            {
                if (info.Metadata.GUID == ModdingToolkitPlugin.PluginGuid) continue;
                parts.Add(info.Metadata.Name + " " + info.Metadata.Version + " [" + (sides.TryGetValue(info.Metadata.GUID, out var s) ? s.Key.ToString() : "undeclared") + "]");
            }
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }

        private static string Join(Dictionary<string, string> d, string unused)
        {
            var sb = new StringBuilder();
            foreach (var kv in d) { if (sb.Length > 0) sb.Append(", "); sb.Append(kv.Key).Append(' ').Append(kv.Value); }
            return sb.ToString();
        }

        // ---- polling ----

        private static IEnumerator Pump()
        {
            float next = 0f;
            while (true)
            {
                yield return null;
                try
                {
                    while (MainQueue.TryDequeue(out var a)) { try { a(); } catch (Exception e) { LogError("queued action failed: " + e); } }
                    if (Time.realtimeSinceStartup >= next) { next = Time.realtimeSinceStartup + 1f; Poll(); }
                }
                catch (Exception e) { LogError("poll failed: " + e); }
            }
        }

        /// <summary>
        /// Notices a session start or end. Runs on the main thread before every game event and message is handled, as
        /// well as from the poll, so SessionChanged(start) always comes before that session's PeerReady and PeerJoined.
        /// </summary>
        private static void SyncKind()
        {
            var s = GameNet.ReadState();
            Kind k = !s.Exists || !s.Connected ? Kind.None : s.Offline ? Kind.Offline : s.Server ? Kind.Host : Kind.Client;
            if (k == kind) return;
            var old = kind; kind = k;
            if (old != Kind.None) EndSession();
            if (k != Kind.None) StartSession(k);
        }

        private static void Poll()
        {
            SyncKind();
            Kind k = kind;
            float now = Time.realtimeSinceStartup;
            if (k == Kind.Client && joinedAt < 0f) joinedAt = now;
            if (k == Kind.Client && hostState == PeerState.Unknown && now - joinedAt >= HelloTimeout)
            {
                hostState = PeerState.Absent;
                Log("the host did not answer with a ModdingToolkit hello after " + HelloTimeout + " s; treating the host as vanilla");
            }
            if (k == Kind.Host)
            {
                foreach (var r in SnapshotRecs()) if (!GameNet.HasRemote(r.Id)) RemovePeer(r.Id);
                foreach (var kv in new List<KeyValuePair<uint, float>>(Pending))
                {
                    if (!GameNet.HasRemote(kv.Key)) Pending.Remove(kv.Key);
                    else if (now - kv.Value >= HelloTimeout) { Pending.Remove(kv.Key); Log("connection " + kv.Key + " did not answer the hello (no ModdingToolkit)"); }
                }
            }
            ModdingToolkit.Players.Prune();
        }

        private static void StartSession(Kind k)
        {
            // SyncKind runs before any message is handled, so the host's record can't exist yet; keep it Present if it does.
            hostState = k != Kind.Client || HostRec() != null ? PeerState.Present : PeerState.Unknown;
            joinedAt = k == Kind.Client ? Time.realtimeSinceStartup : -1f;
            Log($"session started ({k.ToString().ToLowerInvariant()}). Local mods: {LocalModsLine()}");
            Raise(SessionChanged, "SessionChanged");
        }

        private static void EndSession()
        {
            ResetPeers(); Pending.Clear(); hostState = PeerState.Unknown; joinedAt = -1f;
            Log("session ended");
            Raise(SessionChanged, "SessionChanged");
        }

        private static void Raise(Action ev, string what)
        {
            if (ev == null) return;
            foreach (Action d in ev.GetInvocationList()) Callbacks.Guard(null, what, d);
        }

        private static void Raise(Action<ModPeer> ev, ModPeer p, string what)
        {
            if (ev == null) return;
            foreach (Action<ModPeer> d in ev.GetInvocationList()) Callbacks.Guard(null, what, () => d(p));
        }
    }
}
