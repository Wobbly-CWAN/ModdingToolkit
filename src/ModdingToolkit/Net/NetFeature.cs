using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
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

        /// <summary>What NetFeature keeps on a core peer (its Tag).</summary>
        private sealed class PeerTag
        {
            internal ModPeer Peer;
            internal readonly HashSet<string> Notified = new HashSet<string>();
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, ModChannel> ByName = new Dictionary<string, ModChannel>();
        private static readonly Dictionary<uint, ModChannel> ByHash = new Dictionary<uint, ModChannel>();
        private static NetCore core;
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly Dictionary<uint, float> Pending = new Dictionary<uint, float>();
        private static readonly HashSet<string> SendWarned = new HashSet<string>();
        private static ConfigEntry<bool> orderedOption;
        private static ConfigEntry<float> debugDrop;
        private static readonly System.Random DropRng = new System.Random();
        internal static int DebugDropped;
        private static readonly ConcurrentQueue<Action> MainQueue = new ConcurrentQueue<Action>();
        /// <summary>Typed messages for this machine that couldn't run at once: drained a fixed count per frame, so two handlers
        /// that answer each other go one step a frame instead of recursing.</summary>
        private static readonly ConcurrentQueue<Action> LocalQueue = new ConcurrentQueue<Action>();
        /// <summary>How many typed handlers are running (main thread only).</summary>
        internal static int DispatchDepth;
        private static ModPeer[] peerSnapshot = new ModPeer[0];
        private static int mainThread = -1;

        /// <summary>Records Unity's main thread. The plugin's Awake calls it first, so OnMain doesn't depend on any feature starting.</summary>
        internal static void MarkMainThread() => mainThread = Thread.CurrentThread.ManagedThreadId;
        private static Kind kind;
        private static PeerState hostState = PeerState.Unknown;
        private static float joinedAt = -1f;
        private static bool warnedVersion;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            GameNet.Probe();
            var hidden = new HiddenOption();
            orderedOption = plugin.Config.Bind("Network", "OrderedDelivery", false, new ConfigDescription(
                "Ordered, recovered delivery between machines that both turn it on (the message layer, D62). Off until the two-PC test passes. Read at session start.", null, hidden));
            debugDrop = plugin.Config.Bind("Network", "DebugDropRate", 0f, new ConfigDescription(
                "For testing recovery: the share of ordered frames and acks this machine doesn't send, 0 to 1. Plain frames, which nothing resends, always go.", new AcceptableValueRange<float>(0f, 1f), hidden));
            core = new NetCore(new GameEnv());
            core.PeerReady = OnCorePeerReady;
            core.PeerUpdated = OnCorePeerUpdated;
            core.PeerLeft = OnCorePeerLeft;
            core.Delivered = OnCoreDelivered;
            GameNet.Subscribe();
            Ready = true;
            plugin.StartCoroutine(Pump());
            Log("network feature on (mod channel message id " + GameNet.MessageId + ")");
            try { SessionExit.Init(); }
            catch (Exception e) { LogWarn("disconnecting players is off: " + e.GetType().Name + ": " + e.Message); }
        }

        /// <summary>ConfigurationManager's convention, which the Mods window follows: Browsable = false keeps it off the page.</summary>
        private sealed class HiddenOption { public bool? Browsable = false; }

        /// <summary>The core's view of this machine: the game's transport and session, the channels, the clock.</summary>
        private sealed class GameEnv : NetCore.IEnv
        {
            public double Now => Clock.Elapsed.TotalSeconds;
            public void Send(uint conn, byte[] frame)
            {
                float drop = debugDrop?.Value ?? 0f;
                bool resent = frame.Length > NetWire.HeaderSize && (frame[3] == NetWire.Ack || frame[3] == NetWire.Message && (frame[NetWire.HeaderSize] & MsgWire.ClassMask) == 0);
                if (drop > 0f && resent && DropRng.NextDouble() < drop) { DebugDropped++; return; }
                GameNet.Send(conn, frame);
            }
            public bool IsAuthority => NetFeature.IsAuthority();
            public bool IsClient => IsOnlineClient();
            public bool IsOffline => NetFeature.IsOffline();
            public NetWire.HelloInfo LocalInfo() => LocalHello();
            public int ReceiveCap(uint hash) { lock (Sync) return ByHash.TryGetValue(hash, out var c) ? c.ReceiveCap : 0; }
            public uint NewEpoch()
            {
                var b = new byte[4];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
                uint e = BitConverter.ToUInt32(b, 0);
                return e == 0 ? 1u : e;
            }
            void NetCore.IEnv.Log(string message) => LogWarn(message);
            public void LogOnce(string key, string message) => ModdingToolkitPlugin.LogSource?.LogOnce("net:" + key, "[net] " + message + " (logged once)");
        }

        internal static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[net] " + s);
        internal static void LogError(string s) => ModdingToolkitPlugin.LogSource?.LogError("[net] " + s);
        private static void LogWarn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[net] " + s);

        internal static bool OnMain => Thread.CurrentThread.ManagedThreadId == mainThread;
        private static void RunOnMain(Action a) { if (OnMain) a(); else MainQueue.Enqueue(a); }

        // ---- facade ----

        internal static bool IsAuthority() { if (!Ready) return false; var s = GameNet.ReadState(); return s.Exists && s.Server; }
        internal static bool HasGuests() => Ready && GameNet.HasGuests();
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

        internal static ModChannel Channel(PluginBase mod, string name)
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
            if (Ready) RunOnMain(() => { core.SendInfoToAll(); foreach (var rec in SnapshotRecs()) NotifyJoins(rec); });
            return c;
        }

        internal static PeerState HostHasChannel(ModChannel c)
        {
            if (!Ready) return PeerState.Unknown;
            if (IsAuthority()) return PeerState.Present;
            var s = HostToolkit();
            if (s != PeerState.Present) return s;
            var host = core.Host();
            return host != null && Tag(host).Peer.HasChannel(c.Name) ? PeerState.Present : PeerState.Absent;
        }

        internal static void SendToHost(ModChannel c, byte[] payload)
        {
            if (!CheckSend(c, payload, out var data)) return;
            RunOnMain(() =>
            {
                if (!IsOnlineClient()) return; // the host and offline play handle things in-process
                var host = core.Host();
                if (host == null || !Tag(host).Peer.HasChannel(c.Name)) { Debug("SendToHost on '" + c.Name + "' dropped: host has no such channel"); return; }
                Report(c, core.Send(host, NetWire.Hash(c.Name), data, null));
            });
        }

        internal static void SendToClients(ModChannel c, byte[] payload)
        {
            if (!CheckSend(c, payload, out var data)) return;
            RunOnMain(() =>
            {
                if (!IsAuthority() || IsOffline()) return;
                uint hash = NetWire.Hash(c.Name);
                foreach (var rec in SnapshotRecs()) if (Tag(rec).Peer.HasChannel(c.Name)) Report(c, core.Send(rec, hash, data, null));
            });
        }

        internal static void SendTo(ModChannel c, ModPeer peer, byte[] payload)
        {
            if (peer == null || !CheckSend(c, payload, out var data)) return;
            RunOnMain(() =>
            {
                var rec = core.Find(peer.ConnectionId);
                if (rec == null || Tag(rec).Peer != peer || !peer.HasChannel(c.Name)) { Debug("SendTo on '" + c.Name + "' dropped: peer not ready or lacks the channel"); return; }
                Report(c, core.Send(rec, NetWire.Hash(c.Name), data, null));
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
            data = (byte[])data.Clone(); // the caller may reuse its array, and the layer reads it when it sends
            return true;
        }

        private static void Debug(string s) => ModdingToolkitPlugin.LogSource?.LogDebug("[net] " + s);

        /// <summary>A raw send the layer refused: logged once per channel and reason (the raw members stay void, D58).</summary>
        private static void Report(ModChannel c, NetCore.Sent r)
        {
            if (r == NetCore.Sent.Queued || r == NetCore.Sent.Closed) return;
            if (SendWarned.Add(c.Name + "/" + r)) LogWarn($"channel '{c.Name}': a message wasn't sent ({r}); logged once per channel and reason");
        }

        private static PeerTag Tag(NetCore.Peer p) => (PeerTag)p.Tag;

        // ---- game events (main thread, or queued to it) ----

        /// <summary>The authority accepted a remote player: say hello. A new connection with a known id replaces the old peer.</summary>
        internal static void OnPeerAccepted(uint id, string name, bool me)
        {
            if (me) return;
            RunOnMain(() =>
            {
                SyncKind();
                if (!IsAuthority() || IsOffline()) return;
                Pending[id] = Time.realtimeSinceStartup;
                core.Accepted(id);   // a known id is a new connection: the old peer leaves, a fresh epoch, the hello
                Debug("hello sent to connection " + id);
            });
        }

        internal static void OnPeerGone(uint id) => RunOnMain(() => { SyncKind(); Pending.Remove(id); core.Gone(id); ReturnFeature.Gone(id); });

        internal static void OnClientConnected() => RunOnMain(() => SyncKind()); // StartSession starts the hello timeout

        // Steam and EOS (online and offline) already read as disconnected when they raise this, so SyncKind ends the
        // session first. The resets after it cover any path that still reads as connected; the next poll ends that one.
        internal static void OnDisconnected() => RunOnMain(() => { SyncKind(); core.EndSession(); hostState = PeerState.Unknown; joinedAt = -1f; Pending.Clear(); });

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
                    core.OnFrame(senderId, senderIsHost, senderName, frame);
                }
                catch (Exception e) { LogError("handling a message from " + senderId + " failed: " + e); }
            });
        }

        // ---- the core's callbacks (main thread) ----

        private static void OnCorePeerReady(NetCore.Peer p)
        {
            bool client = IsOnlineClient();
            string name = string.IsNullOrEmpty(p.Name) ? (client ? GameNet.HostName() : null) ?? (client ? "Host" : "Player " + p.Id) : p.Name;
            var tag = new PeerTag { Peer = new ModPeer(p.Id, name, p.IsHost) };
            p.Tag = tag;
            Fill(p);
            Pending.Remove(p.Id);
            if (client) hostState = PeerState.Present;
            RebuildSnapshot();
            var info = p.Info;
            Log($"peer {tag.Peer}: ModdingToolkit {info.ToolkitVersion}, mods [{Join(info.Mods, null)}], sides [{Join(info.Sides, null)}], channels [{string.Join(", ", info.Channels)}], " +
                (p.Ordered ? "ordered delivery" : p.Plain ? "plain delivery" : "version 1 delivery"));
            Raise(PeerReady, tag.Peer, "PeerReady");
            NotifyJoins(p);
        }

        private static void OnCorePeerUpdated(NetCore.Peer p) { Fill(p); NotifyJoins(p); }

        private static void Fill(NetCore.Peer p)
        {
            var peer = Tag(p).Peer; var info = p.Info;
            peer.ToolkitVersion = info.ToolkitVersion;
            peer.Channels.Clear(); foreach (var ch in info.Channels) peer.Channels.Add(ch);
            peer.Mods.Clear(); foreach (var kv in info.Mods) peer.Mods[kv.Key] = kv.Value;
        }

        private static void OnCorePeerLeft(NetCore.Peer p)
        {
            if (!(p.Tag is PeerTag tag)) return;
            RebuildSnapshot();
            Log($"peer {tag.Peer} left");
            Raise(PeerLeft, tag.Peer, "PeerLeft");
        }

        private static void OnCoreDelivered(NetCore.Peer p, uint hash, uint? target, byte[] data)
        {
            ModChannel c; lock (Sync) ByHash.TryGetValue(hash, out c);
            if (c == null || !(p.Tag is PeerTag tag)) return;
            // Received gets the array, and the typed handler its own copy: a Received handler may change the bytes.
            var typed = data.Length > 0 && c.HasHandler(data[0]) ? (byte[])data.Clone() : null;
            c.RaiseReceived(tag.Peer, data);
            if (typed != null) c.Dispatch(tag.Peer, target, typed);
        }

        // ---- typed sends (ModChannel.On / ToHost / To / ToClients / ToPlayer) ----

        private static ModSendResult Map(NetCore.Sent r)
        {
            switch (r)
            {
                case NetCore.Sent.Queued: return ModSendResult.Queued;
                case NetCore.Sent.TooLarge: return ModSendResult.TooLarge;
                case NetCore.Sent.QueueFull: return ModSendResult.QueueFull;
                case NetCore.Sent.PeerTooOld: return ModSendResult.PeerTooOld;
                default: return ModSendResult.NoPeer;
            }
        }

        /// <summary>
        /// A typed message for this machine: handled now on the main thread outside a handler, else from the local queue by
        /// the next frame (a handler that sends here can't recurse).
        /// </summary>
        internal static void RunHere(ModChannel c, byte[] data, uint? target)
        {
            if (OnMain && DispatchDepth == 0) c.Dispatch(null, target, data);
            else LocalQueue.Enqueue(() => c.Dispatch(null, target, data));
        }

        /// <summary>A typed send that fails inside the toolkit (a game build it doesn't know) says so, never throws (D50).</summary>
        private static T Guarded<T>(Func<T> f, T fallback)
        {
            try { return f(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogOnce("net:typed:" + e.GetType().Name, "[net] a typed send failed: " + e + " (logged once)"); return fallback; }
        }

        private static bool TooBig(ModChannel c, byte[] data) => data.Length > c.MaxMessageSize;

        /// <summary>The checks every typed send to another machine makes, on the main thread, then the core's send.</summary>
        private static ModSendResult SendOne(ModChannel c, NetCore.Peer rec, byte[] data, uint? target)
        {
            if (rec == null || !(rec.Tag is PeerTag tag)) return ModSendResult.NoPeer;
            if (!tag.Peer.HasChannel(c.Name)) return ModSendResult.NoChannel;
            return Map(core.Send(rec, NetWire.Hash(c.Name), data, target));
        }

        /// <summary>
        /// Runs on the main thread: now when called there, else from the queue while the caller waits. After 5 seconds the
        /// caller gets <paramref name="busy"/>, and the queued call is cancelled unless it has started (then it's awaited),
        /// so a result never claims less than happened.
        /// </summary>
        private static T OnMainWait<T>(Func<T> f, T busy)
        {
            if (OnMain) return f();
            int state = 0;   // 0 waiting, 1 running, 2 given up
            T result = busy;
            using (var done = new ManualResetEventSlim(false))
            {
                MainQueue.Enqueue(() =>
                {
                    if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
                    try { result = f(); } finally { done.Set(); }
                });
                if (done.Wait(5000)) return result;
                if (Interlocked.CompareExchange(ref state, 2, 0) == 0) return busy;
                done.Wait();
                return result;
            }
        }

        internal static ModSendResult TypedToHost(ModChannel c, byte[] data) => Guarded(() =>
        {
            if (!Ready || !InSession()) return ModSendResult.NoSession;
            if (TooBig(c, data)) return ModSendResult.TooLarge;
            if (IsAuthority()) { RunHere(c, data, null); return ModSendResult.RanHere; }
            return OnMainWait(() =>
            {
                if (!IsOnlineClient()) return ModSendResult.NoSession;
                var host = core.Host();
                if (host == null) return hostState == PeerState.Absent ? ModSendResult.NoToolkit : ModSendResult.NotReadyYet;
                return SendOne(c, host, data, null);
            }, ModSendResult.Busy);
        }, ModSendResult.Failed);

        internal static ModSendResult TypedTo(ModChannel c, ModPeer peer, byte[] data) => Guarded(() =>
        {
            if (peer == null) return ModSendResult.NoPeer;
            if (!Ready || !InSession() || IsOffline()) return ModSendResult.NoSession;
            if (TooBig(c, data)) return ModSendResult.TooLarge;
            return OnMainWait(() =>
            {
                var rec = core.Find(peer.ConnectionId);
                if (rec == null || !(rec.Tag is PeerTag t) || t.Peer != peer) return ModSendResult.NoPeer;
                return SendOne(c, rec, data, null);
            }, ModSendResult.Busy);
        }, ModSendResult.Failed);

        internal static int TypedToClients(ModChannel c, byte[] data) => Guarded(() =>
        {
            if (!Ready || !InSession() || IsOffline() || !IsAuthority()) return 0;
            if (TooBig(c, data))
            {
                if (SendWarned.Add(c.Name + "/ToClients/TooLarge")) LogWarn($"channel '{c.Name}': ToClients got {data.Length} bytes, over its MaxMessageSize of {c.MaxMessageSize}; not sent (logged once)");
                return 0;
            }
            return OnMainWait(() =>
            {
                int n = 0;
                foreach (var rec in SnapshotRecs()) if (SendOne(c, rec, data, null) == ModSendResult.Queued) n++;
                return n;
            }, 0);
        }, 0);

        internal static ModSendResult TypedToPlayer(ModChannel c, ModPlayer player, byte[] data) => Guarded(() =>
        {
            if (player == null) return ModSendResult.NoPeer;
            if (!Ready || !InSession()) return ModSendResult.NoSession;
            if (!player.IsLocal && !IsAuthority()) return ModSendResult.NotAuthority;
            if (TooBig(c, data)) return ModSendResult.TooLarge;
            return OnMainWait(() =>
            {
                if (!player.IsValid) return ModSendResult.NoPeer;   // left; a split-screen player can go while their machine stays
                if (player.IsLocal) { RunHere(c, data, player.NetworkId); return ModSendResult.RanHere; }
                var peer = Net.PeerOf(player);
                if (peer == null)
                {
                    if (!GameNet.HasRemote(player.ConnectionId)) return ModSendResult.NoPeer;
                    return Pending.ContainsKey(player.ConnectionId) ? ModSendResult.NotReadyYet : ModSendResult.NoToolkit;
                }
                return SendOne(c, core.Find(peer.ConnectionId), data, player.NetworkId);
            }, ModSendResult.Busy);
        }, ModSendResult.Failed);

        /// <summary>
        /// What's known about the PC of another PC's player, with <see cref="TypedToPlayer"/>'s checks in its order. Host and
        /// main thread only, for a valid player.
        /// </summary>
        internal static HudBook.Peer Seen(ModChannel c, ModPlayer player)
        {
            var peer = Net.PeerOf(player);
            if (peer == null)
            {
                if (!GameNet.HasRemote(player.ConnectionId)) return HudBook.Peer.Gone;
                return Pending.ContainsKey(player.ConnectionId) ? HudBook.Peer.Pending : HudBook.Peer.NoToolkit;
            }
            var rec = core.Find(peer.ConnectionId);
            if (rec == null || !(rec.Tag is PeerTag tag)) return HudBook.Peer.Gone;
            return tag.Peer.HasChannel(c.Name) ? HudBook.Peer.Ready : HudBook.Peer.NoChannel;
        }

        /// <summary>Whether a player's PC has this channel, for <see cref="ModHud.CanShow"/>. Main thread only.</summary>
        internal static ModHudReach Reach(ModChannel c, ModPlayer p)
        {
            var f = new HudBook.Facts { Player = p != null };
            if (p != null && Ready && InSession())
            {
                f.Session = true;
                f.Local = p.IsLocal;
                f.Authority = IsAuthority();
                f.Valid = p.IsValid;
                f.Draws = f.Local;
                if (!f.Local && f.Authority && f.Valid) f.Peer = Seen(c, p);
            }
            return HudBook.Decide(f);
        }

        /// <summary>A channel's MaxMessageSize changed: peers get the new largest message in a fresh hello.</summary>
        internal static void CapsChanged() { if (Ready) RunOnMain(() => core.SendInfoToAll()); }

        private static void NotifyJoins(NetCore.Peer rec)
        {
            if (!(rec.Tag is PeerTag tag)) return;
            List<ModChannel> mine; lock (Sync) mine = new List<ModChannel>(ByName.Values);
            foreach (var c in mine)
                if (tag.Peer.HasChannel(c.Name) && tag.Notified.Add(c.Name)) c.RaisePeerJoined(tag.Peer);
        }

        // ---- peers ----

        private static List<NetCore.Peer> SnapshotRecs()
        {
            var r = new List<NetCore.Peer>();
            foreach (var p in core.Peers) if (p.Tag is PeerTag) r.Add(p);
            return r;
        }

        private static void RebuildSnapshot()
        {
            var r = new List<ModPeer>();
            foreach (var p in core.Peers) if (p.Tag is PeerTag t) r.Add(t.Peer);
            peerSnapshot = r.ToArray();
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
            foreach (var info in PluginTable.All)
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
            foreach (var info in PluginTable.All)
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
                    // Only what was queued before this frame: a handler that sends here again runs next frame.
                    for (int n = LocalQueue.Count; n > 0 && LocalQueue.TryDequeue(out var l); n--) { try { l(); } catch (Exception e) { LogError("queued message failed: " + e); } }
                    if (kind == Kind.Host || kind == Kind.Client) core.Tick();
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
                foreach (var r in SnapshotRecs()) if (!GameNet.HasRemote(r.Id)) core.Gone(r.Id);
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
            hostState = k != Kind.Client || core.Host() != null ? PeerState.Present : PeerState.Unknown;
            // Carried in this session's hellos, so it changes from the next session.
            core.Ordered = orderedOption?.Value ?? false;
            joinedAt = k == Kind.Client ? Time.realtimeSinceStartup : -1f;
            Log($"session started ({k.ToString().ToLowerInvariant()}). Local mods: {LocalModsLine()}");
            Raise(SessionChanged, "SessionChanged");
        }

        private static void EndSession()
        {
            core.EndSession(); Pending.Clear(); hostState = PeerState.Unknown; joinedAt = -1f;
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
