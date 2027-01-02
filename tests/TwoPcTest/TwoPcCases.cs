// TwoPcTest's cases. The host drives (HostCases): for each case it does its part and calls the kit's Step, which has the
// client run ClientCase and waits for its verdict. Both machines log their own PASS/FAIL lines; the host also logs the
// client's verdict per case ("client side of '<case>'"), so the host's RESULT covers both sides.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using ModdingToolkit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TwoPcTest
{
    public partial class TwoPc
    {
        // control channel types (the steps themselves go over the kit's channel)
        private const byte THello = 3, TPing = 10, TPong = 11, TOwn = 12, TToPlayer = 13, TPos = 14, TBurst = 20, TBig = 40, TCapBig = 50, TCapSmall = 51;

        private ModChannel _ctl, _order, _big, _cap;
        private WorldConfigFile _wc;
        private WorldSetting<int> _ws;
        private int _wsChanged, _camAdded, _peerLeft;

        // host side
        private bool _clientReady;   // the old client's raw hello on the control channel
        private readonly Dictionary<int, float> _pingSent = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _rtt = new Dictionary<int, float>();
        private Vector3? _clientPos;
        private ModPlayer _ownSeen;

        // both sides
        private readonly Dictionary<int, List<int>> _bursts = new Dictionary<int, List<int>>();
        private readonly Dictionary<int, (bool intact, float at)> _bigs = new Dictionary<int, (bool, float)>();
        private bool _capBig, _capSmall;
        private string _toPlayerText; private ModPlayer _toPlayerTarget; private uint? _toPlayerTargetId;

        private void SetUp()
        {
            _ctl = Net.Channel(this, "twopc");
            _order = Net.Channel(this, "order");
            _big = Net.Channel(this, "big"); _big.MaxMessageSize = 1 << 20;
            _cap = Net.Channel(this, "cap");
            if (IsNetHost) _cap.MaxMessageSize = 256 * 1024;   // the client keeps the default 64 KB
            _wc = WorldConfig.For(this);
            _ws = _wc.Bind("TwoPc", "Value", 0, "A per-world value the host changes.", new BepInEx.Configuration.AcceptableValueRange<int>(0, 100));
            _ws.Changed += v => _wsChanged++;
            ModCameras.Added += c => _camAdded++;
            Net.PeerLeft += p => _peerLeft++;

            _ctl.On(THello, m => _clientReady = true);
            _ctl.On(TPing, m => { int n = m.Reader.ReadInt32(); m.Reply(TPong, w => w.Write(n)); });
            _ctl.On(TPong, m => { int n = m.Reader.ReadInt32(); if (_pingSent.TryGetValue(n, out var t)) _rtt[n] = Time.realtimeSinceStartup - t; });
            _ctl.On(TOwn, m => _ownSeen = m.ReadOwnPlayer());
            _ctl.On(TToPlayer, m => { _toPlayerText = m.Reader.ReadString(); _toPlayerTarget = m.Target; _toPlayerTargetId = m.TargetId; });
            _ctl.On(TPos, m => _clientPos = new Vector3(m.Reader.ReadSingle(), m.Reader.ReadSingle(), m.Reader.ReadSingle()));
            _order.On(TBurst, m =>
            {
                int round = m.Reader.ReadInt32(), i = m.Reader.ReadInt32();
                if (!_bursts.TryGetValue(round, out var l)) _bursts[round] = l = new List<int>();
                l.Add(i);
            });
            _big.On(TBig, m =>
            {
                int seed = m.Reader.ReadInt32(), len = m.Reader.ReadInt32();
                var got = m.Reader.ReadBytes(len);
                _bigs[seed] = (got.Length == len && got.SequenceEqual(Bytes(seed, len)), Time.realtimeSinceStartup);
            });
            _cap.On(TCapBig, m => _capBig = true);
            _cap.On(TCapSmall, m => _capSmall = true);
            EmSetUp();
        }

        private static byte[] Bytes(int seed, int len)
        {
            var r = new System.Random(seed); var b = new byte[len]; r.NextBytes(b); return b;
        }

        private static ModPlayer Remote => Net.Players.FirstOrDefault(p => !p.IsLocal);
        private static ModPlayer Me => Net.LocalPlayers.FirstOrDefault();

        // ================================================================== host

#if !OLDCLIENT
        /// <summary>Hosting, nobody in yet: the first of Net.HasGuests' three checks.</summary>
        protected override IEnumerator HostBeforeJoin()
        {
            Check("guests: Net.HasGuests is false while the host is alone", !Net.HasGuests, $"players {Net.Players.Count}, peers {Net.Peers.Count}");
            StartCoroutine(WatchGuests());
            // For the spawnpos case's late joiner: made while nobody is in.
            if (!OldPeer && _peerMode.Value != "oldclient" && _peerMode.Value != "plain" && Want("spawnpos")) yield return SpawnStill(-2f, o => _spawnedBefore = o);
            if (EmptyWanted && !OldPeer) yield return EmBeforeJoin();
        }

        private bool _guestEarly;
        private int _guestEarlyFrames;

        /// <summary>Whether Net.HasGuests turns true before the guest's character is there, as it promises.</summary>
        private IEnumerator WatchGuests()
        {
            float t0 = Time.realtimeSinceStartup;
            while (Net.Players.All(p => p.IsLocal) && Time.realtimeSinceStartup - t0 < 900f)
            {
                if (Net.HasGuests)
                {
                    _guestEarly = true;
                    _guestEarlyFrames++;
                }
                yield return null;
            }
        }
#endif

        /// <summary>The cases, once the kit has the client in (and has waited 3 s).</summary>
        private IEnumerator HostRun()
        {
            Check("guests: Net.HasGuests is true once the guest is connected", Net.HasGuests, $"players {Net.Players.Count}, peers {Net.Peers.Count}");
#if !OLDCLIENT
            Check("guests: Net.HasGuests was already true before the guest's character", _guestEarly, $"{_guestEarlyFrames} frames");
#endif
            if (Want("peers")) yield return Guard("peers", HostPeers(), SectionLimit);
            if (Want("reads")) yield return Guard("reads", HostReads(), SectionLimit);
            if (Want("typed")) yield return Guard("typed", HostTyped(), SectionLimit);
            if (Want("order")) yield return Guard("order", OrderRound(1, 400, "order"), SectionLimit);
            if (Want("notify")) yield return Guard("notify", HostNotify(), SectionLimit);
            if (Want("world")) yield return Guard("world", HostWorld(), SectionLimit);
            if (Want("camera")) yield return Guard("camera", HostCamera(), SectionLimit);
#if !OLDCLIENT
            if (Want("spawnpos")) yield return Guard("spawnpos", HostSpawnPos(), SectionLimit);
#endif
            if (Want("big")) yield return Guard("big", BigRound(10, (1 << 20) - 64, "big"), SectionLimit);
            if (Want("cap")) yield return Guard("cap", HostCap(), SectionLimit);
            if (Want("drops")) yield return Guard("drops", HostDrops(), SectionLimit);
            // Before commands and cheats: they mark the host's world and this case needs it unmarked.
            if (Want("ownmark")) yield return Guard("ownmark", HostOwnMark(), SectionLimit);
            if (Want("commands")) yield return Guard("commands", HostCommandCases(), SectionLimit);
            if (Want("cheats")) yield return Guard("cheats", HostCheats(), SectionLimit);
            if (Want("players")) yield return Guard("players", HostPlayers(), SectionLimit);
            if (Want("markers")) yield return Guard("markers", HostMarkers(), SectionLimit);
            // Last but for the leaving: run alone, it ends with the host quitting.
            if (Want("hud")) yield return Guard("hud", HostHud(), SectionLimit);
            if (Want("gamemode")) yield return Guard("gamemode", HostGameMode(), SectionLimit);
            if (Want("commands") && !_kicked) yield return Guard("leaving", HostCommandLeave(), SectionLimit);
            if (!_kicked) yield return Guard("leave", HostLeave(), SectionLimit);   // not after the leaving case sent the client out
            var gone = new Outcome();
            yield return Until(() => !Net.HasGuests, 30f, gone);
            Check("guests: Net.HasGuests is false after the guest left", gone.Ok, $"players {Net.Players.Count}, peers {Net.Peers.Count}");
        }

        private IEnumerator HostPeers()
        {
            var r = Remote; var peer = r.Peer;
            Check("peers: the remote player has a peer record, not the host's", peer != null && !peer.IsHost, $"{peer}");
            Check("peers: ModPlayer.HasMod sees the test plugin and the toolkit on the remote player", r.HasMod(Guid) && r.HasMod(ToolkitGuid));
            Check("peers: Net.Peers holds exactly the client", Net.Peers.Count == 1 && Net.Peers[0] == peer, string.Join(", ", Net.Peers));
            Check("peers: PlayerById and PlayerFor round-trip the remote player", Net.PlayerById(r.NetworkId) == r && Net.PlayerFor(r.GameController) == r);
            Check("peers: two players, one local", Net.Players.Count == 2 && Net.LocalPlayers.Count == 1, $"{Net.Players.Count}/{Net.LocalPlayers.Count}");
            Info($"peers: remote player {r}, peer {peer}, mods {string.Join(", ", peer?.ModVersions.Select(kv => kv.Key + " " + kv.Value) ?? new string[0])}");
            yield return Step("peers");
        }

        private IEnumerator HostReads()
        {
            _clientPos = null;
            yield return Step("reads");
            yield return WaitFor(() => _clientPos.HasValue, 5f);
            var r = Remote; var p = r.Position;
            float d = p.HasValue && _clientPos.HasValue ? Vector3.Distance(p.Value, _clientPos.Value) : -1f;
            Check("reads: the host reads the remote player's position where the client says it stands (< 3 m)", d >= 0f && d < 3f, $"{d:F2} m");
            Check("reads: the remote player is alive, not seated, not in a cutscene", r.IsDead == false && r.IsSeated == false && r.InCutscene != true,
                $"dead {r.IsDead}, seated {r.IsSeated}, cutscene {r.InCutscene}");
        }

        private IEnumerator HostTyped()
        {
            var peer = Remote.Peer;
            _pingSent.Clear(); _rtt.Clear();
            var results = new List<ModSendResult>();
            for (int n = 0; n < 20; n++)
            {
                int k = n;
                _pingSent[k] = Time.realtimeSinceStartup;
                results.Add(_ctl.To(peer, TPing, w => w.Write(k)));
                yield return Wait(0.1f);
            }
            yield return WaitFor(() => _rtt.Count == 20, 10f);
            Check("typed: 20 pings to the client are queued and all 20 replies come back", results.All(x => x == ModSendResult.Queued) && _rtt.Count == 20,
                $"{string.Join(",", results.Distinct())}; {_rtt.Count} back");
            if (_rtt.Count > 0) { var s = _rtt.Values.OrderBy(x => x).ToList(); Info($"typed: round trip median {s[s.Count / 2] * 1000:F0} ms, max {s.Last() * 1000:F0} ms"); }
            var tp = _ctl.ToPlayer(Remote, TToPlayer, w => w.Write("for the remote player"));
            Check("typed: ToPlayer to the remote player is queued", tp == ModSendResult.Queued, $"{tp}");
            _ownSeen = null;
            yield return Step("typed");
            yield return WaitFor(() => _ownSeen != null, 5f);
            Check("typed: the client's ToHost arrives and ReadOwnPlayer gives the remote player", _ownSeen == Remote, $"{_ownSeen}");
        }

        /// <summary>Both machines send <paramref name="n"/> messages on the order channel at once; each checks what it got.</summary>
        private IEnumerator OrderRound(int round, int n, string label)
        {
            _bursts.Remove(round);
            bool sentAll = true; ModSendResult bad = ModSendResult.Queued;
            yield return Step(label + "-go", $"{round}|{n}", 30f, null);   // the client starts its burst on "go"
            for (int i = 0; i < n; i++) { int k = i; var r = _order.ToClients(TBurst, w => { w.Write(round); w.Write(k); }) == 1 ? ModSendResult.Queued : ModSendResult.Failed; if (r != ModSendResult.Queued) { sentAll = false; bad = r; } }
            Check($"{label}: the host's {n} messages are queued", sentAll, $"{bad}");
            var o = new Outcome();
            yield return Until(() => _bursts.TryGetValue(round, out var l) && l.Count >= n, 60f, o);
            JudgeBurst($"{label}: host", round, n, o);
            yield return Step(label + "-check", $"{round}|{n}", 90f);
        }

        private void JudgeBurst(string label, int round, int n, Outcome o)
        {
            _bursts.TryGetValue(round, out var l); l = l ?? new List<int>();
            int outOfOrder = 0; for (int i = 1; i < l.Count; i++) if (l[i] < l[i - 1]) outOfOrder++;
            bool complete = l.Count == n && l.Distinct().Count() == n;
            Check($"{label} gets all {n} messages exactly once", complete, $"{l.Count} in {o.Seconds:F1} s");
            if (Ordered) Check($"{label} gets them in order (ordered delivery on)", outOfOrder == 0, $"{outOfOrder} out of order");
            else Info($"{label}: {outOfOrder} of {l.Count} arrived out of order (ordered delivery off: plain frames over an unordered transport)");
        }

        private IEnumerator BigRound(int seed, int len, string label)
        {
            var peer = Remote.Peer;
            _bigs.Remove(seed + 1);
            var data = Bytes(seed, len);
            var r = _big.To(peer, TBig, w => { w.Write(seed); w.Write(len); w.Write(data); });
            if (!Ordered)
            {
                Check($"{label}: a {len / 1024} KB message to a peer without ordered delivery returns PeerTooOld", r == ModSendResult.PeerTooOld, $"{r}");
                yield break;
            }
            Check($"{label}: a {len / 1024} KB message is queued", r == ModSendResult.Queued, $"{r}");
            // ping the client every frame while the parts go out: small messages on another channel mustn't wait behind it
            _pingSent.Clear(); _rtt.Clear(); int n = 1000; float t0 = Time.realtimeSinceStartup;
            yield return Step(label, $"{seed}|{len}", 120f, () =>
            {
                if (Time.frameCount % 5 != 0) return;
                int k = n++; _pingSent[k] = Time.realtimeSinceStartup; _ctl.To(peer, TPing, w => w.Write(k));
            });
            Info($"{label}: the client confirmed after {Time.realtimeSinceStartup - t0:F1} s");
            if (_rtt.Count > 0)
            {
                var s = _rtt.Values.OrderBy(x => x).ToList();
                Info($"{label}: {_rtt.Count} pings during the transfer, median {s[s.Count / 2] * 1000:F0} ms, max {s.Last() * 1000:F0} ms");
                Check($"{label}: small messages on another channel keep moving during the transfer (max round trip < 2 s)", s.Last() < 2f, $"{s.Last():F2} s");
            }
            else Check($"{label}: pings come back during the transfer", false, "none");
            var o = new Outcome();
            yield return Until(() => _bigs.ContainsKey(seed + 1), 120f, o);
            Check($"{label}: the client's {len / 1024} KB message reaches the host intact", _bigs.TryGetValue(seed + 1, out var b) && b.intact, $"{o.Seconds:F1} s");
        }

        private IEnumerator HostCap()
        {
            if (!Ordered) { Skip("cap: receive caps apply to messages in parts (ordered delivery off)", "needs ordered"); yield break; }
            var peer = Remote.Peer;
            var r1 = _cap.To(peer, TCapBig, w => w.Write(new byte[100 * 1024]));
            var r2 = _cap.To(peer, TCapSmall, w => w.Write(1));
            var r3 = _cap.To(peer, TCapBig, w => w.Write(new byte[300 * 1024]));
            Check("cap: 100 KB (under the host's 256 KB cap) and a small message are queued; 300 KB is TooLarge here",
                r1 == ModSendResult.Queued && r2 == ModSendResult.Queued && r3 == ModSendResult.TooLarge, $"{r1}, {r2}, {r3}");
            yield return Step("cap", "", 60f);
        }

        private IEnumerator HostDrops()
        {
            if (!Ordered) { Skip("drops: recovery needs ordered delivery", "needs ordered"); yield break; }
            var e = DropRate;
            if (e == null) { Check("drops: the toolkit's DebugDropRate option exists", false); yield break; }
            int before = Dropped;
            e.Value = 0.2f;
            yield return Step("setdrop", "0.2");
            yield return OrderRound(2, 300, "drops order");
            yield return BigRound(20, 200 * 1024, "drops big");
            Check("drops: the host really dropped frames", Dropped > before, $"{Dropped - before}");
            e.Value = 0f;
            yield return Step("setdrop", "0");
        }

        private IEnumerator HostNotify()
        {
            var r = Remote;
            var s1 = ModNotify.Show(this, r, ModNotifyPlace.Feed, "Two-PC feed line");
            Check("notify: Show to the remote player's feed is queued", s1 == ModSendResult.Queued, $"{s1}");
            yield return Step("notify-feed", "Two-PC feed line");
            var s2 = ModNotify.Show(this, r, ModNotifyPlace.Center, "Two-PC center");
            Check("notify: Show to the remote player's center is queued", s2 == ModSendResult.Queued, $"{s2}");
            yield return Step("notify-center", "Two-PC center");
            var s3 = ModNotify.Clear(this, r, ModNotifyPlace.Center);
            Check("notify: Clear on the remote player is queued", s3 == ModSendResult.Queued, $"{s3}");
            yield return Step("notify-cleared", "Center");

            yield return PromptClick(new[] { "Red", "Green", "Blue" }, 1);
            yield return PromptClick(new[] { "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight" }, 6);

            ModPromptAnswer ans = null;
            var h = ModNotify.Prompt(this, r, "Two-PC close", "The host closes this.", new[] { "A", "B" }, a => ans = a);
            yield return Step("notify-shows");
            h.Close();
            yield return Step("notify-hides");
            Check("notify: the host's Close ends a remote prompt as Closed", ans != null && ans.How == ModPromptEnd.Closed && !h.Active, $"{ans}");

            ans = null;
            h = ModNotify.Prompt(this, r, "Two-PC timeout", "Nobody answers this.", new[] { "A", "B" }, a => ans = a, new ModPromptOptions { TimeoutSeconds = 4f });
            yield return Step("notify-shows");
            yield return WaitFor(() => ans != null, 8f);
            Check("notify: an unanswered remote prompt ends TimedOut", ans != null && ans.How == ModPromptEnd.TimedOut, $"{ans}");
            yield return Step("notify-hides");
        }

        private IEnumerator PromptClick(string[] choices, int click)
        {
            ModPromptAnswer ans = null;
            var h = ModNotify.Prompt(this, Remote, "Two-PC vote", $"{choices.Length} choices; the client picks {choices[click]}.", choices, a => ans = a);
            Check($"notify: a {choices.Length}-choice prompt to the remote player is queued", h.Result == ModSendResult.Queued, $"{h.Result} {h.Error}");
            yield return Step("notify-click", $"{click}|{choices.Length}");
            yield return WaitFor(() => ans != null, 8f);
            Check($"notify: the client's click comes back as the answer ({choices.Length} choices)",
                ans != null && ans.How == ModPromptEnd.Chosen && ans.Choice == click && ans.ChoiceText == choices[click] && ans.Player == Remote, $"{ans}");
        }

        private IEnumerator HostWorld()
        {
            Check("world: the per-world values are loaded on the host", _wc.IsLoaded);
            int v = UnityEngine.Random.Range(1, 100); if (v == _ws.Value) v = v % 99 + 1;
            _ws.Value = v;
            Check("world: the host sets the value", _ws.Value == v, $"{_ws.Value}");
            yield return Step("world", v.ToString());
        }

        private IEnumerator HostCamera()
        {
            var all = ModCameras.All;
            Check("camera: the host lists one camera, its own player's", all.Count == 1 && all[0].Player != null && all[0].Player.IsLocal, string.Join(", ", all));
            var shook = Remote.ShakeCamera(0.5f, 0.2f);
            Check("camera: ShakeCamera on the remote player is sent", shook);
            yield return Step("camera");
        }

#if !OLDCLIENT
        private const string StillPrefab = "69991e08243e93f47be0016526d08882";   // Bowling_Ball
        private ModWorldObject _spawnedBefore;   // spawned before the client joined

        // A spawned thing arrives held, so it never moves on the host: a joined player has only the spawn's position for it.
        private IEnumerator SpawnStill(float side, Action<ModWorldObject> got)
        {
            var at = LocalPc(0).GetPlayerTransform().position + new Vector3(side, 1f, 2f);
            ModWorldObject made = null;
            ModRespawnResult? result = null;
            ModWorldObjects.Spawn(StillPrefab, at, Quaternion.identity, (r, o) => { result = r; made = o; });
            yield return WaitFor(() => result != null, 25f);
            Check("spawnpos: the host spawns a ball", made != null && made.IsValid, $"{result} at {at:F2}");
            got(made);
        }

        private IEnumerator HostSpawnPos()
        {
            ModWorldObject now = null;
            yield return SpawnStill(2f, o => now = o);
            yield return new WaitForSecondsRealtime(3f);
            foreach (var (made, when) in new[] { (_spawnedBefore, "before the client joined"), (now, "with the client in") })
            {
                if (made == null || !made.IsValid) { Check($"spawnpos: the ball spawned {when} is still there on the host", false); continue; }
                var at = made.GameObject.transform.position;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                yield return Step("spawnpos", string.Join("|", at.x.ToString(inv), at.y.ToString(inv), at.z.ToString(inv), when));
                made.Delete();
            }
        }

        private IEnumerator ClientSpawnPos(string[] parts)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var at = new Vector3(float.Parse(parts[0], inv), float.Parse(parts[1], inv), float.Parse(parts[2], inv));
            Vector3? nearest = null;
            Func<bool> there = () =>
            {
                nearest = UnityEngine.Object.FindObjectsOfType<DynamicObject>()
                    .Where(d => (d.GetAssetIdRaw() ?? "").Replace("-", "").ToLowerInvariant() == StillPrefab)
                    .Select(d => (Vector3?)d.gameObject.transform.position)
                    .OrderBy(p => Vector3.Distance(p.Value, at)).FirstOrDefault();
                // Across within 1 m; more in height, as this machine's copy may drop to the ground.
                return nearest != null && new Vector2(nearest.Value.x - at.x, nearest.Value.z - at.z).magnitude <= 1f && Mathf.Abs(nearest.Value.y - at.y) <= 2f;
            };
            yield return WaitFor(there, 15f);
            Check($"client spawnpos: the ball the host spawned {parts[3]} and never moved is at the host's place", there(),
                $"host {at:F2}, nearest ball here {(nearest != null ? nearest.Value.ToString("F2") : "none")}");
        }
#endif

        private IEnumerator HostLeave()
        {
            ModPromptAnswer ans = null;
            int left = _peerLeft;
            var h = ModNotify.Prompt(this, Remote, "Two-PC leave", "The client leaves with this open.", new[] { "OK" }, a => ans = a);
            yield return Step("notify-shows");
            yield return Step("leave", "", 20f);
            var o = new Outcome();
            yield return Until(() => ans != null && Net.Players.Count == 1, 30f, o);
            Check("leave: a prompt open on a player who leaves ends PlayerLeft", ans != null && ans.How == ModPromptEnd.PlayerLeft, $"{ans}");
            Check("leave: the host is alone again: one player, no peers, PeerLeft fired", Net.Players.Count == 1 && Net.Peers.Count == 0 && _peerLeft > left,
                $"players {Net.Players.Count}, peers {Net.Peers.Count}, left {_peerLeft - left}");
        }

        // ================================================================== client

        // The kit runs the client's loop: each step the host sends comes here, inside a section named "client <case>".

        private IEnumerator ClientCase(string name, string arg, Action<string> detail)
        {
            var me = Me; var pc = LocalPc(0);
            var parts = (arg ?? "").Split('|');
            switch (name)
            {
                case "peers":
                {
                    var host = Net.Players.FirstOrDefault(p => !p.IsLocal);
                    Check("client peers: the host's toolkit is present and has the test plugin", Net.HostToolkit == PeerState.Present && Net.HostHasMod(Guid) && Net.HostHasMod(ToolkitGuid),
                        $"{Net.HostToolkit}");
                    Check("client peers: one peer, the host", Net.Peers.Count == 1 && Net.Peers[0].IsHost, string.Join(", ", Net.Peers));
                    Check("client peers: a remote player's Peer is null on a client (documented: only the host knows)", host != null && host.Peer == null && !host.HasMod(Guid), $"{host}");
                    Check("client peers: two players, one local", Net.Players.Count == 2 && Net.LocalPlayers.Count == 1);
                    detail($"host player {host}");
                    break;
                }
                case "reads":
                {
                    var p = me?.Position;
                    if (p.HasValue) _ctl.ToHost(TPos, w => { w.Write(p.Value.x); w.Write(p.Value.y); w.Write(p.Value.z); });
                    Check("client reads: own position is readable", p.HasValue);
                    break;
                }
                case "typed":
                {
                    yield return WaitFor(() => _toPlayerText != null, 5f);
                    Check("client typed: the host's ToPlayer arrives, aimed at this machine's player",
                        _toPlayerText == "for the remote player" && _toPlayerTarget != null && _toPlayerTarget.IsLocal && _toPlayerTargetId == me?.NetworkId,
                        $"{_toPlayerText}, target {_toPlayerTarget}, id {_toPlayerTargetId}");
                    var r = _ctl.ToHost(TOwn, w => w.Write(me.NetworkId));
                    Check("client typed: ToHost is queued", r == ModSendResult.Queued, $"{r}");
                    break;
                }
                case "order-go": case "drops order-go":
                {
                    int round = int.Parse(parts[0]), n = int.Parse(parts[1]);
                    bool all = true;
                    for (int i = 0; i < n; i++) { int k = i; if (_order.ToHost(TBurst, w => { w.Write(round); w.Write(k); }) != ModSendResult.Queued) all = false; }
                    Check($"client {name}: its {n} messages are queued", all);
                    break;
                }
                case "order-check": case "drops order-check":
                {
                    int round = int.Parse(parts[0]), n = int.Parse(parts[1]);
                    var o = new Outcome();
                    yield return Until(() => _bursts.TryGetValue(round, out var l) && l.Count >= n, 60f, o);
                    JudgeBurst($"client {name}", round, n, o);
                    break;
                }
                case "big": case "drops big":
                {
                    int seed = int.Parse(parts[0]), len = int.Parse(parts[1]);
                    var o = new Outcome();
                    yield return Until(() => _bigs.ContainsKey(seed), 120f, o);
                    Check($"client {name}: the host's {len / 1024} KB message arrives intact", _bigs.TryGetValue(seed, out var b) && b.intact, $"{o.Seconds:F1} s");
                    var data = Bytes(seed + 1, len);
                    var r = _big.ToHost(TBig, w => { w.Write(seed + 1); w.Write(len); w.Write(data); });
                    Check($"client {name}: its own {len / 1024} KB message to the host is queued", r == ModSendResult.Queued, $"{r}");
                    break;
                }
                case "cap":
                {
                    yield return WaitFor(() => _capSmall, 60f);
                    Check("client cap: the small message after an over-cap one arrives", _capSmall);
                    Check("client cap: the 100 KB message over this machine's 64 KB cap is skipped", !_capBig);
                    break;
                }
                case "setdrop":
                {
                    var e = DropRate; float v = float.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
                    if (e != null) e.Value = v;
                    Check("client setdrop: the drop rate is set", e != null && Mathf.Approximately(e.Value, v));
                    detail($"dropped so far {Dropped}");
                    break;
                }
                case "notify-feed":
                {
                    yield return WaitFor(() => FeedShown(pc).Contains(arg), 6f);
                    Check("client notify: the host's line shows in this player's feed", FeedShown(pc).Contains(arg), string.Join(" | ", FeedShown(pc)));
                    break;
                }
                case "notify-center":
                {
                    yield return WaitFor(() => Shown(pc, "Center") == arg, 6f);
                    Check("client notify: the host's center text shows", Shown(pc, "Center") == arg, Shown(pc, "Center"));
                    break;
                }
                case "notify-cleared":
                {
                    yield return WaitFor(() => Shown(pc, arg) == null, 6f);
                    Check("client notify: the host's Clear removes it", Shown(pc, arg) == null, Shown(pc, arg));
                    break;
                }
                case "notify-click":
                {
                    int click = int.Parse(parts[0]), n = int.Parse(parts[1]);
                    var basic = Basic(pc);
                    yield return WaitFor(() => basic && basic.IsShowing(), 8f);
                    Check($"client notify: the host's {n}-choice prompt shows here", basic && basic.IsShowing());
                    if (!basic || !basic.IsShowing()) break;
                    yield return Shot($"prompt-{n}");
                    yield return new WaitForSecondsRealtime(0.6f);   // the game's buttons ignore clicks for 0.3 s
                    var bs = PromptButtons(basic, n);
                    Check($"client notify: it has {n} buttons", bs.Count == n, $"{bs.Count}");
                    if (bs.Count > click) bs[click].onClick.Invoke();
                    yield return WaitFor(() => !basic.IsShowing(), 5f);
                    Check("client notify: the prompt closes after the click", !basic.IsShowing());
                    break;
                }
                case "notify-shows":
                {
                    var basic = Basic(pc);
                    yield return WaitFor(() => basic && basic.IsShowing(), 8f);
                    Check("client notify: the host's prompt shows here", basic && basic.IsShowing());
                    break;
                }
                case "notify-hides":
                {
                    var basic = Basic(pc);
                    yield return WaitFor(() => !basic || !basic.IsShowing(), 8f);
                    Check("client notify: the prompt is gone", !basic || !basic.IsShowing());
                    break;
                }
                case "world":
                {
                    int v = int.Parse(arg);
                    yield return WaitFor(() => _ws.Value == v, 10f);
                    Check("client world: the host's new per-world value arrives", _ws.Value == v && _wsChanged > 0, $"{_ws.Value}, changed {_wsChanged}");
                    break;
                }
                case "camera":
                {
                    var all = ModCameras.All;
                    Check("client camera: one camera, this machine's player's, and Added fired", all.Count == 1 && all[0].Player != null && all[0].Player.IsLocal && all[0].IsValid && _camAdded > 0,
                        $"{string.Join(", ", all)}, added {_camAdded}");
                    break;
                }
#if !OLDCLIENT
                case "spawnpos":
                    yield return ClientSpawnPos(parts);
                    break;
#endif
                case "cheats-off": case "allowed": case "refused": case "add-confirm": case "saved-set": case "saved-check": case "off-again":
                    yield return ClientCheats(name);
                    break;
                case "ownmark-clear": case "ownmark-set": case "ownmark-blocked": case "ownmark-restore":
                    yield return ClientOwnMark(name);
                    break;
                case string n when n.StartsWith("em-", StringComparison.Ordinal) || n.StartsWith("sq-", StringComparison.Ordinal):
                    yield return EmClient(name, arg);
                    break;
                case "leave":
                    _expectKick = arg == "kick";
                    _expectHostQuit = arg == "gm-quit";
                    _expectHudQuit = arg == "hud-quit";
                    break;
                case string n when n.StartsWith("mk-", StringComparison.Ordinal):
                    yield return ClientMarkers(name, arg);
                    break;
                case string n when n.StartsWith("hud-", StringComparison.Ordinal):
                    yield return ClientHud(name, arg);
                    break;
                case string n when n.StartsWith("gm-", StringComparison.Ordinal):
                    yield return ClientGameMode(name, arg);
                    break;
                case string n when n.StartsWith("pl-", StringComparison.Ordinal):
                    yield return PlClient(name, parts, detail);
                    break;
                case string n when n.StartsWith("cmd-", StringComparison.Ordinal):
                    yield return ClientCommands(name, parts, detail);
                    break;
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }

        // ================================================================== the game's UI, read for the checks

        private static Transform View(PlayerController pc)
        {
            var ext = pc ? pc.GetPlayerBasedUI()?.GetUIGameplayCanvas()?.GetExternalCanvas() : null;
            return ext ? ext.transform.Find($"ModNotify P{pc.GetLocalPlayerid() + 1} (ModdingToolkit)") : null;
        }

        private static List<string> FeedShown(PlayerController pc)
        {
            var v = View(pc);
            if (!v) return new List<string>();
            return Enumerable.Range(0, ModNotify.FeedLines).Select(i => v.Find("Feed " + i)).Where(t => t && t.gameObject.activeSelf)
                .Select(t => t.GetComponent<TMP_Text>()).Where(t => t.color.a > 0.01f).Select(t => t.text).ToList();
        }

        private static string Shown(PlayerController pc, string name)
        {
            var t = View(pc)?.Find(name);
            if (!t || !t.gameObject.activeSelf) return null;
            var tx = t.GetComponent<TMP_Text>();
            return tx.color.a > 0.01f ? tx.text : null;
        }

        private static UIPlayerBasedPromptBasicPrompt Basic(PlayerController pc) =>
            pc ? AccessTools.Field(typeof(UIPlayerBasedPromptCanvas), "basicPrompt").GetValue(pc.GetPlayerBasedUI().GetUIPromptCanvas()) as UIPlayerBasedPromptBasicPrompt : null;

        private static List<Button> PromptButtons(UIPlayerBasedPromptBasicPrompt b, int n)
        {
            var row = ((HorizontalOrVerticalLayoutGroup)AccessTools.Field(typeof(UIPlayerBasedPromptBasicPrompt), "buttonLayout").GetValue(b)).transform;
            return Enumerable.Range(Math.Max(0, row.childCount - n), Math.Min(n, row.childCount)).Select(i => row.GetChild(i).GetComponentInChildren<Button>()).ToList();
        }
    }
}
