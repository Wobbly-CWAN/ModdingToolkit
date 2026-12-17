// SelfTestPlugin's network mode: self-tests between two machines, over the game's hidden direct-IP transport
// (HawkNetworking.LiteNetworkManager: UDP, reliable but unordered), so no Steam lobby is involved and one Steam account
// can drive both PCs. Generalised from tests/TwoPcTest.
//
// Switched on by [SelfTest] NetRole (the runner's CFG) with Auto = true: "host" or "client"; empty runs the normal
// offline self-test. Without Auto nothing changes (hands-on play keeps the game's own transport).
//   NetHostIp       the host's address (client only; default 127.0.0.1)
//   NetPort         the UDP port the host listens on (default 27015)
//   NetWaitSeconds  how long the host waits for a client (default 900)
//   NetOrder        several self-tests in one run: the order of the guests' GUIDs (comma-separated)
//
// The run, both sides: the direct-IP checks (the switch happened in the constructor, before the game's network managers
// exist), then BeforeWorld (set up channels and settings here), then:
//   host    hosts [SelfTest] SaveSlot online, runs HostBeforeJoin (late-join setup), logs ReadyLine (the orchestrator
//           starts the client when it sees it), waits for a client, then runs HostCases. Step(name, arg) asks the client
//           to run ClientStep(name, arg) and logs "client side of '<name>'" PASS or FAIL from the client's answer (with the
//           client's failed checks), so the host's RESULT covers both machines. Then the client leaves (Step(LeaveStep),
//           unless HostCases already did it), or with no partner the host leaves the session itself.
//   client  joins NetHostIp:NetPort and waits for the island. It answers the host's steps until LeaveStep, then
//           ClientLeave. Where the host doesn't run a test, it runs that test's ClientCases (its own checks) first.
// MenuChecks and WorldChecks don't run in network mode.
//
// Several self-tests in one session: install them together; the one whose config has Auto and NetRole drives (the runner
// writes that one's cfg), the others (Auto off) become its guests. The driver enters the session and quits; each test's
// HostBeforeJoin, HostCases and ClientCases run in their own section with their own time limit (NetCaseLimit), so one
// test's hang doesn't stall the others; steps go to the same test on the other machine.
//
// Partner: HasPartner is true when the other machine runs this same self-test plugin. It may run something else: the
// toolkit only, no toolkit at all, or tests/NetPartner (a plugin that only hosts or joins and waits). Then Step skips with
// a reason and the side with the test drives alone.
//
// The steps travel on one raw channel ("cwan.selftest/net", [type][BinaryWriter fields], under 1000 bytes), which every
// toolkit since 0.4 carries, so a client on toolkit 0.4.4 can still answer. The toolkit calls here use only 0.4.4's API.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Logging;
using HawkNetworking;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit.Testing
{
    public abstract partial class SelfTestPlugin
    {
        /// <summary>
        /// The line the host logs once it is hosting and waiting for a client; an orchestrator waits for it before it starts
        /// the client. tests/NetPartner logs the same text.
        /// </summary>
        public const string ReadyLine = "TWOPC READY";

        /// <summary>The step that makes the client leave: it runs ClientStep(LeaveStep), answers, then ClientLeave.</summary>
        public const string LeaveStep = "leave";

        /// <summary>The raw channel the steps travel on, the same for every self-test.</summary>
        public const string NetChannelName = "cwan.selftest/net";

        /// <summary>[SelfTest] NetRole: "host", "client", or empty for the normal offline run.</summary>
        protected ConfigEntry<string> NetRole { get; private set; }
        /// <summary>[SelfTest] NetHostIp: the host's address (client only).</summary>
        protected ConfigEntry<string> NetHostIp { get; private set; }
        /// <summary>[SelfTest] NetPort: the UDP port the host listens on.</summary>
        protected ConfigEntry<int> NetPort { get; private set; }
        /// <summary>[SelfTest] NetWaitSeconds: how long the host waits for a client.</summary>
        protected ConfigEntry<int> NetWaitSeconds { get; private set; }
        /// <summary>[SelfTest] NetOrder: the guests' GUIDs in the order their cases run (the rest follow in load order).</summary>
        protected ConfigEntry<string> NetOrder { get; private set; }

        /// <summary>True when this test is part of a network run, as the driver or as one of its guests.</summary>
        protected bool NetMode => IsNetHost || IsNetClient;
        /// <summary>True when this machine hosts the network run.</summary>
        protected bool IsNetHost => string.Equals(RoleSource.NetRole?.Value?.Trim(), "host", StringComparison.OrdinalIgnoreCase);
        /// <summary>True when this machine joins the host in a network run.</summary>
        protected bool IsNetClient => string.Equals(RoleSource.NetRole?.Value?.Trim(), "client", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// True once the other machine is known to run this same self-test plugin: on the host, from the client's hello and its
        /// toolkit's mod list; on a client, from the host's mod list. False until then, and for a partner without it.
        /// </summary>
        protected bool HasPartner { get; private set; }

        /// <summary>On the host: the client's toolkit peer while it is connected (null without a toolkit on the client).</summary>
        protected ModPeer PartnerPeer => _netPeer;

        /// <summary>The first player that isn't on this machine, or null.</summary>
        protected static ModPlayer RemotePlayer => Net.Players.FirstOrDefault(p => !p.IsLocal);

        /// <summary>
        /// On the host: the client's local players by their local index on the client (0 is its first player), as of the
        /// last <see cref="RefreshClientPlayers"/>. Use them for <see cref="StepFor"/> and <see cref="MoveRemotePlayer"/>.
        /// </summary>
        protected static IReadOnlyList<ModPlayer> ClientPlayers => _clientPlayers;

        /// <summary>
        /// The name of the host's check that the client joined and its self-test said hello. Override it to keep an older
        /// test's check name.
        /// </summary>
        protected virtual string PartnerJoinCheck => "host: the client joins and its self-test says hello";

        /// <summary>
        /// The time limit of each of this test's network sections (HostBeforeJoin, HostCases, ClientCases): when one runs over,
        /// it logs a FAIL and the run goes on with the next test. Default <see cref="WorldLimit"/>.
        /// </summary>
        protected virtual float NetCaseLimit => WorldLimit;

        /// <summary>The name this test's sections and log lines carry in a run with several tests.</summary>
        protected virtual string NetName => GetType().Name;

        // ================================================================== hooks

        /// <summary>
        /// On the host, after hosting starts and before the client is let in (before <see cref="ReadyLine"/>): set state here
        /// for late-join cases, then check what the client got in <see cref="HostCases"/>.
        /// </summary>
        protected virtual IEnumerator HostBeforeJoin() { yield break; }

        /// <summary>
        /// The host's cases, run once a client is in. Use <see cref="Step"/> or <see cref="StepFor"/> for the client's part;
        /// check <see cref="HasPartner"/> for host checks that only make sense with the test on both machines. In a run with
        /// several tests, leave the client in the session (use <see cref="ClientRejoin"/> for leave-and-rejoin cases); the kit
        /// sends <see cref="LeaveStep"/> after the last test.
        /// </summary>
        protected virtual IEnumerator HostCases() { yield break; }

        /// <summary>
        /// The client's part of one step: its own checks (PASS/FAIL lines here), run inside a section named "client
        /// &lt;name&gt;". The host logs "client side of '&lt;name&gt;'" as PASS when none of them failed, and lists the failed
        /// ones otherwise. <paramref name="detail"/> sets the text the host shows with it. The default checks nothing for
        /// <see cref="LeaveStep"/> and fails any other name ("client: knows the case").
        /// </summary>
        protected virtual IEnumerator ClientStep(string name, string arg, Action<string> detail)
        {
            if (name != LeaveStep) Check($"client: knows the case '{name}'", false);
            yield break;
        }

        /// <summary>
        /// The same, for a step sent with <see cref="StepFor"/>: <paramref name="player"/> is the local index on this client
        /// (0 for <see cref="Step"/>; <see cref="LocalPc"/>(player) is its controller). The default calls the overload
        /// without the player, so override whichever you need.
        /// </summary>
        protected virtual IEnumerator ClientStep(string name, string arg, int player, Action<string> detail) => ClientStep(name, arg, detail);

        /// <summary>The client's own checks when the host doesn't run this test (<see cref="HasPartner"/> false).</summary>
        protected virtual IEnumerator ClientCases() { yield break; }

        /// <summary>The client leaves the host for the main menu and checks it is out of the session (the driver's only).</summary>
        protected virtual IEnumerator ClientLeave()
        {
            yield return Wait(1f);
            Info("leaving the host");
            GameReady.LeaveToMenu();
            var o = new Outcome();
            yield return Until(() => OnMainMenu, 120f, o);
            Check("client leave: back on the main menu", o.Ok, $"{o.Seconds:F0} s");
            NetCheckOutOfSession("client leave: no session, no peers");
        }

        // ================================================================== steps (host)

        /// <summary>
        /// On the host: asks the client to run <see cref="ClientStep(string, string, Action{string})"/> of this test and waits
        /// for its answer (<paramref name="timeout"/> seconds), calling <paramref name="whileWaiting"/> every frame. Logs
        /// "client side of '&lt;name&gt;'" PASS or FAIL with the client's detail; without a partner it logs a SKIP.
        /// Name and arg together must stay under about 900 bytes.
        /// </summary>
        protected IEnumerator Step(string name, string arg = "", float timeout = 60f, Action whileWaiting = null)
            => StepFor(0, name, arg, timeout, whileWaiting);

        /// <summary>
        /// <see cref="Step"/> for one of the client's local players (its local index on the client): the client runs
        /// <see cref="ClientStep(string, string, int, Action{string})"/> with it. For split-screen clients.
        /// </summary>
        protected IEnumerator StepFor(int player, string name, string arg = "", float timeout = 60f, Action whileWaiting = null)
        {
            if (!IsNetHost) { Check($"step '{name}': steps are sent by the host", false, $"NetRole '{RoleSource.NetRole?.Value}'"); yield break; }
            if (!HasPartner) { Skip($"client side of '{name}'", "the client doesn't run this test"); yield break; }
            var answer = new Answer();
            yield return Ask(TestGuid, name, arg, player, timeout, whileWaiting, answer);
            if (answer.Error != null) { Check($"client step '{name}' answers", false, answer.Error); yield break; }
            Check($"client side of '{name}'", answer.Ok, answer.Detail);
        }

        /// <summary>
        /// On the host: asks the client which local players it has, and fills <see cref="ClientPlayers"/> (index = the
        /// client's local index). <paramref name="result"/> is ok when the client answered and every id is a player here.
        /// </summary>
        protected IEnumerator RefreshClientPlayers(Outcome result = null)
        {
            float t0 = Time.realtimeSinceStartup;
            var answer = new Answer();
            if (_driverPartner) yield return Ask("", KitPlayers, "", 0, 15f, null, answer);
            else answer.Error = "the client doesn't run a self-test";
            var list = new List<ModPlayer>();
            if (answer.Error == null && answer.Ok)
                foreach (var id in (answer.Detail ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    list.Add(uint.TryParse(id, out var n) ? Net.PlayerById(n) : null);
            _clientPlayers = list;
            if (result != null) { result.Ok = answer.Error == null && list.Count > 0 && list.All(p => p != null); result.Seconds = Time.realtimeSinceStartup - t0; }
            if (answer.Error != null) Info($"client players: {answer.Error}");
        }

        /// <summary>
        /// On the host: moves a remote player's character (the host simulates every character; a client can't move its own)
        /// and waits until it is within <paramref name="tolerance"/> metres of <paramref name="position"/>: on the client
        /// itself when it runs a self-test, else as the host sees it. Logs nothing; <paramref name="result"/> says how it went.
        /// </summary>
        protected IEnumerator MoveRemotePlayer(ModPlayer remote, Vector3 position, Quaternion rotation, Outcome result = null, float tolerance = 2f, float timeout = 15f)
        {
            float t0 = Time.realtimeSinceStartup;
            bool ok = false;
            string why;
            var pc = remote?.GameController as PlayerController;
            var ch = pc ? pc.GetPlayerCharacter() : null;
            if (!ch) why = $"no character for {remote}";
            else
            {
                ch.SetPlayerPositionAndRotation(position, rotation, true);
                if (_driverPartner && !remote.IsLocal)
                {
                    var answer = new Answer();
                    string arg = string.Join("|", remote.NetworkId, F(position.x), F(position.y), F(position.z), F(tolerance), F(timeout));
                    yield return Ask("", KitAt, arg, 0, timeout + 10f, null, answer);
                    ok = answer.Error == null && answer.Ok;
                    why = answer.Error ?? answer.Detail;
                }
                else
                {
                    var o = new Outcome();
                    yield return Until(() => ch && Vector3.Distance(CharacterPosition(pc), position) <= tolerance, timeout, o);
                    ok = o.Ok;
                    why = $"as the host sees it: {CharacterPosition(pc)}";
                }
            }
            Info($"move {remote} to {position}: {(ok ? "there" : "not there")} ({why})");
            if (result != null) { result.Ok = ok; result.Seconds = Time.realtimeSinceStartup - t0; }
        }

        /// <summary>
        /// On the host: the client leaves to the main menu and joins again in the same process; the host keeps hosting.
        /// <paramref name="whileAway"/> runs on the host once the client is gone (change state for a late-join check); the
        /// client waits <paramref name="awaySeconds"/> on the menu, so keep whileAway shorter. <paramref name="result"/> is ok
        /// when the client is back and its self-test said hello again. Every test's <see cref="HasPartner"/> is read again.
        /// </summary>
        protected IEnumerator ClientRejoin(Outcome result = null, float awaySeconds = 10f, Func<IEnumerator> whileAway = null, float timeout = 420f)
        {
            float t0 = Time.realtimeSinceStartup;
            bool ok = false;
            if (!IsNetHost || !_driverPartner) Info("rejoin: needs the host role and a client that runs a self-test");
            else
            {
                _partnerHello = false;
                var answer = new Answer();
                yield return Ask("", KitRejoin, F(awaySeconds), 0, 20f, null, answer);
                if (answer.Error != null) Info($"rejoin: {answer.Error}");
                else
                {
                    var gone = new Outcome();
                    yield return Until(() => RemotePlayer == null, 60f, gone);
                    Info($"rejoin: the client {(gone.Ok ? "left" : "did not leave")} ({gone.Seconds:F0} s)");
                    if (gone.Ok && whileAway != null) yield return whileAway();
                    var back = new Outcome();
                    yield return Until(() => _partnerHello && RemotePlayer?.Peer != null, timeout, back);
                    ok = gone.Ok && back.Ok;
                    if (back.Ok) { SetPartners(RemotePlayer.Peer); yield return RefreshClientPlayers(); }
                    Info($"rejoin: the client {(back.Ok ? "is back" : "didn't come back")} after {Time.realtimeSinceStartup - t0:F0} s");
                }
            }
            if (result != null) { result.Ok = ok; result.Seconds = Time.realtimeSinceStartup - t0; }
        }

        // ================================================================== helpers for cases

        /// <summary>A local player's character position (its body), or Vector3.zero without one.</summary>
        protected static Vector3 CharacterPosition(PlayerController pc)
        {
            var ch = pc ? pc.GetPlayerCharacter() : null;
            return ch ? ch.GetPlayerPosition() : Vector3.zero;
        }

        /// <summary>The game's basic prompt of a player's view (the one ModNotify.Prompt and the game's yes/no prompts use).</summary>
        protected static UIPlayerBasedPromptBasicPrompt BasicPrompt(PlayerController pc)
        {
            var canvas = pc ? pc.GetPlayerBasedUI()?.GetUIPromptCanvas() : null;
            return canvas ? canvas.GetComponentInChildren<UIPlayerBasedPromptBasicPrompt>(true) : null;
        }

        /// <summary>
        /// Waits for a player's basic prompt to show (<paramref name="timeout"/>), waits <paramref name="settle"/> seconds
        /// (the game's prompt buttons ignore clicks for 0.3 s after they appear), clicks button <paramref name="button"/>
        /// (0 is the first) and waits for the prompt to close. <paramref name="result"/> is ok when it closed.
        /// </summary>
        protected static IEnumerator ClickPrompt(PlayerController pc, int button, Outcome result = null, float timeout = 10f, float settle = 0.4f)
        {
            float t0 = Time.realtimeSinceStartup;
            var p = BasicPrompt(pc);
            yield return Until(() => (p = BasicPrompt(pc)) && p.IsShowing(), timeout);
            bool clicked = false;
            if (p && p.IsShowing())
            {
                yield return Wait(settle);
                var buttons = p.GetComponentsInChildren<Button>(false);
                if (button >= 0 && button < buttons.Length) { buttons[button].onClick.Invoke(); clicked = true; }
                else Info($"prompt: no button {button} (it has {buttons.Length})");
            }
            var closed = new Outcome();
            if (clicked) yield return Until(() => !p || !p.IsShowing(), 5f, closed);
            if (result != null) { result.Ok = clicked && closed.Ok; result.Seconds = Time.realtimeSinceStartup - t0; }
        }

        /// <summary>
        /// Waits for a button (<paramref name="find"/> returns it once it is there), waits <paramref name="settle"/> seconds,
        /// then clicks it. <paramref name="result"/> is ok when it clicked.
        /// </summary>
        protected static IEnumerator ClickWhenReady(Func<Button> find, Outcome result = null, float timeout = 10f, float settle = 0.4f)
        {
            float t0 = Time.realtimeSinceStartup;
            Button b = null;
            yield return Until(() => (b = find()) && b.gameObject.activeInHierarchy && b.interactable, timeout);
            bool clicked = false;
            if (b && b.gameObject.activeInHierarchy && b.interactable)
            {
                yield return Wait(settle);
                if (b) { b.onClick.Invoke(); clicked = true; }
            }
            if (result != null) { result.Ok = clicked; result.Seconds = Time.realtimeSinceStartup - t0; }
        }

        // ================================================================== the run

        private const byte KHello = 1, KGo = 2, KDone = 3;
        private const string KitPlayers = "kit:players", KitAt = "kit:at", KitRejoin = "kit:rejoin";

        // Network state lives with the driver (statics: there is one network run per game).
        private static readonly List<SelfTestPlugin> _guests = new List<SelfTestPlugin>();
        private static ModChannel _kit;
        private static bool _partnerHello, _driverPartner;
        private static ModPeer _netPeer;
        private static List<ModPlayer> _clientPlayers = new List<ModPlayer>();
        private static readonly Dictionary<string, (bool ok, string detail)> _done = new Dictionary<string, (bool, string)>();
        private static readonly Queue<Go> _goes = new Queue<Go>();
        private static List<string> _failCapture;
        private static int _seq;

        private bool _guest;
        private string _directIpWhy = "";
        private bool _directIpOk;

        private struct Go { public string Guid, Name, Arg; public int Player, Seq; }

        private sealed class Answer { public bool Ok; public string Detail = "", Error; }

        private SelfTestPlugin RoleSource => _guest && _current != null ? _current : this;
        private string TestGuid => BepInEx.MetadataHelper.GetMetadata(this).GUID;
        private static string F(float v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        private static float PF(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        private void BindNet()
        {
            NetRole = BindConfig("SelfTest", "NetRole", "", "Network mode: host (host the save slot online over direct IP) or client (join NetHostIp:NetPort); empty runs the offline self-test.",
                new AcceptableValueList<string>("", "host", "client"));
            NetHostIp = BindConfig("SelfTest", "NetHostIp", "127.0.0.1", "Network mode: the host's address (client only).");
            NetPort = BindConfig("SelfTest", "NetPort", 27015, "Network mode: the UDP port the host listens on.", new AcceptableValueRange<int>(1025, 65535));
            NetWaitSeconds = BindConfig("SelfTest", "NetWaitSeconds", 900, "Network mode: how long the host waits for a client (seconds).", new AcceptableValueRange<int>(30, 7200));
            NetOrder = BindConfig("SelfTest", "NetOrder", "", "Network mode with several self-tests installed: the other tests' GUIDs in the order their cases run, comma-separated (the rest follow in load order).");
        }

        private static void BecomeGuest(SelfTestPlugin t)
        {
            t._guest = true;
            if (!_guests.Contains(t)) _guests.Add(t);
        }

        /// <summary>The driver first, then the guests in NetOrder, then the rest in load order.</summary>
        private List<SelfTestPlugin> NetTests()
        {
            var order = (NetOrder.Value ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var guests = _guests.OrderBy(g => { int i = order.IndexOf(g.TestGuid); return i < 0 ? int.MaxValue : i; }).ToList();
            var all = new List<SelfTestPlugin> { this };
            all.AddRange(guests);
            return all;
        }

        private static bool Overrides(SelfTestPlugin t, string method)
        {
            foreach (var m in t.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                if (m.Name == method && m.DeclaringType != typeof(SelfTestPlugin)) return true;
            return false;
        }

        private SelfTestPlugin TestFor(string guid) => string.IsNullOrEmpty(guid) ? this : NetTests().FirstOrDefault(t => t.TestGuid == guid);

        private void SwitchToDirectIp()
        {
            try { _directIpWhy = DirectIp.Switch(); _directIpOk = _directIpWhy == null; }
            catch (Exception e) { _directIpOk = false; _directIpWhy = e.ToString(); }
        }

        private IEnumerator KeepRichPresenceOff()
        {
            Action last = null;
            while (true)
            {
                try { last = DirectIp.StripRichPresence(last); } catch { }
                yield return null;
            }
        }

        private IEnumerator NetRun()
        {
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            Check("direct IP: the transport switch applied before the network started", _directIpOk, _directIpWhy ?? "");
            string transport = DirectIp.TransportName(), manager = DirectIp.ManagerName();
            Check("direct IP: the game's transport is LiteNetworkManager", DirectIp.IsLite(), transport);
            Check("direct IP: the game's manager is the base WobblyNetworkManager", DirectIp.IsBaseManager(), manager);
            if (!DirectIp.IsLite()) { Finish(); yield break; }
            var tests = NetTests();
            if (tests.Count > 1) Info($"network run with {tests.Count} self-tests: {string.Join(", ", tests.Select(t => t.NetName))}");
            NetOpenChannel();
            var o = new Outcome();
            yield return Until(GameReady.SaveListKnown, 60f, o);
            if (!o.Ok) { Check("the save list loads", false, "60 s"); Finish(); yield break; }
            foreach (var t in tests)
            {
                try { t.BeforeWorld(); }
                catch (Exception e) { Check($"{t.NetName}: preparing the network run runs without exceptions", false, e.ToString()); }
            }
            // No limit of its own: each test's sections have theirs (NetCaseLimit), and the steps and waits have timeouts.
            if (IsNetHost) yield return Section("host", NetHostRun(tests), 1e9f, false);
            else yield return Section("client", NetClientRun(tests), 1e9f, false);
            Finish();
        }

        private IEnumerator EnterOnline(bool host)
        {
            int slot = SaveSlot.Value;
            if (host) Info($"hosting save slot {slot} online on UDP port {NetPort.Value}");
            else Info($"joining {NetHostIp.Value}:{NetPort.Value} with save slot {slot}");
            try { DirectIp.Enter(host, slot, NetHostIp.Value, NetPort.Value); }
            catch (Exception e) { Check(host ? "host: hosting starts" : "client: joining starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => IslandLoaded && GameReady.LocalCharacter(0) != null, host ? 180f : 300f, o);
            Check(host ? "host: the island and a local character load, online" : "client: joins the host and the island and a local character load", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(10f);
            yield return SkipDialogs();
            NetCheckRole(host);
        }

        private void SetPartners(ModPeer peer)
        {
            _netPeer = peer;
            _driverPartner = peer != null && _partnerHello;
            foreach (var t in NetTests()) t.HasPartner = _driverPartner && PeerHasMod(peer, t.TestGuid);
        }

        private IEnumerator NetHostRun(List<SelfTestPlugin> tests)
        {
            yield return EnterOnline(true);
            if (!IslandLoaded) yield break;
            foreach (var t in tests.Where(t => Overrides(t, nameof(HostBeforeJoin))))
                yield return t.Section(Label(t, "before the client joins", tests), t.HostBeforeJoin(), t.NetCaseLimit, false);
            int wait = NetWaitSeconds.Value;
            Info($"{ReadyLine}: hosting on UDP {NetPort.Value}; waiting up to {wait} s for the client");
            // A client with a self-test says hello once it is in the world. A client without one (toolkit only, no toolkit)
            // gets 60 s from when its player shows up; then the host drives alone.
            float t0 = Time.realtimeSinceStartup, inSince = -1f;
            string why = "";
            bool joined = false;
            while (Time.realtimeSinceStartup - t0 < wait)
            {
                var r = RemotePlayer;
                var peer = r?.Peer;
                if (r != null && peer != null && _partnerHello) { joined = true; break; }
                if (r == null) { inSince = -1f; yield return null; continue; }
                if (inSince < 0f) inSince = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - inSince > 60f)
                {
                    joined = true;
                    why = peer == null ? "no toolkit answered from it in 60 s" : "its toolkit is there, but no self-test said hello in 60 s";
                    break;
                }
                yield return null;
            }
            SetPartners(RemotePlayer?.Peer);
            float secs = Time.realtimeSinceStartup - t0;
            if (HasPartner || !joined)
                Check(PartnerJoinCheck, HasPartner, $"{secs:F0} s; players {Net.Players.Count}, peers {Net.Peers.Count}, hello {_partnerHello}");
            else
                Check("host: a client joins (it doesn't run this test, so the host drives alone)", true, $"{secs:F0} s; {why}");
            if (!joined) yield break;
            if (tests.Count > 1)
                Info("partners: " + string.Join(", ", tests.Select(t => $"{t.NetName} {(t.HasPartner ? "on both" : "here only")}")));
            yield return Wait(3f);
            if (_driverPartner) yield return RefreshClientPlayers();
            foreach (var t in tests)
            {
                if (tests.Count == 1) yield return t.Section("cases", t.HostCases(), t.NetCaseLimit, false);
                else yield return t.Section(t.NetName, t.HostCases(), t.NetCaseLimit, false);
            }
            if (_driverPartner && RemotePlayer != null)
            {
                if (HasPartner) yield return Step(LeaveStep, "", 20f);
                else
                {
                    var a = new Answer();
                    yield return Ask("", LeaveStep, "", 0, 20f, null, a);
                    Check($"client side of '{LeaveStep}'", a.Error == null && a.Ok, a.Error ?? a.Detail);
                }
                var o = new Outcome();
                yield return Until(() => RemotePlayer == null, 30f, o);
                Check("host: the client leaves and the host is alone again", o.Ok, $"players {Net.Players.Count}, peers {Net.Peers.Count}");
            }
            else if (!_driverPartner)
            {
                Info("leaving the session, so the client's run can end");
                GameReady.LeaveToMenu();
                var o = new Outcome();
                yield return Until(() => OnMainMenu, 120f, o);
                Check("host: back on the main menu after the cases", o.Ok, $"{o.Seconds:F0} s");
            }
        }

        private static string Label(SelfTestPlugin t, string what, List<SelfTestPlugin> tests) => tests.Count > 1 ? $"{t.NetName}: {what}" : what;

        private IEnumerator NetClientRun(List<SelfTestPlugin> tests)
        {
            yield return EnterOnline(false);
            if (!IslandLoaded || !NetIsOnlineClient()) yield break;
            // The host's toolkit answers the client's hello with its mods and channels, or there is no toolkit there.
            var o = new Outcome();
            yield return Until(() => NetHostToolkitKnown(), 90f, o);
            bool hostDrives = NetHostHasKitChannel();
            foreach (var t in tests) t.HasPartner = hostDrives && NetHostHasMod(t.TestGuid);
            Info($"the host {(hostDrives ? "runs a self-test" : $"runs no self-test ({NetHostState()})")}"
                + (tests.Count > 1 || !HasPartner ? "; " + string.Join(", ", tests.Select(t => $"{t.NetName} {(t.HasPartner ? "on both" : "here only")}")) : ""));
            foreach (var t in tests.Where(t => !t.HasPartner))
                yield return t.Section(Label(t, "client cases", tests), t.ClientCases(), t.NetCaseLimit, false);
            if (!hostDrives) { yield return ClientLeave(); yield break; }

            float lastGo = Time.realtimeSinceStartup, lastHello = -10f;
            bool anyGo = false;
            while (true)
            {
                if (!anyGo && Time.realtimeSinceStartup - lastHello > 3f)
                {
                    lastHello = Time.realtimeSinceStartup;
                    NetSendToHost(Frame(KHello, w => w.Write(TestGuid)));
                }
                if (_goes.Count > 0)
                {
                    anyGo = true;
                    var go = _goes.Dequeue();
                    if (go.Name == KitRejoin)
                    {
                        Reply(go, true, "");
                        var back = new Outcome();
                        yield return Rejoin(go.Arg, back);
                        if (!back.Ok) yield break;
                        anyGo = false; lastHello = -10f; lastGo = Time.realtimeSinceStartup;
                        continue;
                    }
                    if (go.Name == KitPlayers) { Reply(go, true, string.Join(",", NetLocalPlayerIds())); lastGo = Time.realtimeSinceStartup; continue; }
                    if (go.Name == KitAt) { yield return AnswerAt(go); lastGo = Time.realtimeSinceStartup; continue; }
                    var t = TestFor(go.Guid);
                    int passBefore = _pass, failBefore = _fail;
                    var fails = new List<string>();
                    string detail = "";
                    if (t == null) Check($"client: runs the self-test '{go.Guid}' the host asks for", false);
                    else
                    {
                        var outer = _failCapture;
                        _failCapture = fails;
                        try { yield return t.Section("client " + go.Name, t.ClientStep(go.Name, go.Arg, go.Player, s => detail = s), t.SectionLimit, false); }
                        finally { _failCapture = outer; }
                    }
                    bool ok = _fail == failBefore;
                    int checks = _pass - passBefore + _fail - failBefore;
                    if (!ok) detail = $"{_fail - failBefore} of {checks} failed there: {string.Join("; ", fails)}" + (string.IsNullOrEmpty(detail) ? "" : " | " + detail);
                    Reply(go, ok, detail);
                    if (go.Name == LeaveStep && t == this) { yield return ClientLeave(); yield break; }
                    lastGo = Time.realtimeSinceStartup;
                }
                if (Time.realtimeSinceStartup - lastGo > 900f) { Check("client: the host keeps sending cases", false, "nothing for 900 s"); yield break; }
                if (!NetIsOnlineClient()) { Check("client: still connected to the host", false); yield break; }
                yield return null;
            }
        }

        private void Reply(Go go, bool ok, string detail)
        {
            detail = detail ?? "";
            if (Encoding.UTF8.GetByteCount(detail) > 700) detail = detail.Substring(0, Math.Min(detail.Length, 600)) + "...";
            NetSendToHost(Frame(KDone, w => { w.Write(go.Seq); w.Write(ok); w.Write(detail); }));
        }

        /// <summary>Client: the kit's "kit:at" step: wait until the local player with that network id stands there.</summary>
        private IEnumerator AnswerAt(Go go)
        {
            var a = go.Arg.Split('|');
            uint id = uint.Parse(a[0]);
            var target = new Vector3(PF(a[1]), PF(a[2]), PF(a[3]));
            float tol = PF(a[4]), timeout = PF(a[5]);
            PlayerController pc = null;
            var o = new Outcome();
            yield return Until(() => (pc = NetLocalController(id)) && Vector3.Distance(CharacterPosition(pc), target) <= tol, timeout, o);
            Reply(go, o.Ok, $"{(pc ? CharacterPosition(pc).ToString() : "no local player " + id)} after {o.Seconds:F1} s");
        }

        /// <summary>Client: the kit's "kit:rejoin" step: leave to the menu, wait, join the same host again.</summary>
        private IEnumerator Rejoin(string arg, Outcome result)
        {
            float away = PF(arg);
            Info($"rejoin: leaving, back in {away:F0} s");
            GameReady.LeaveToMenu();
            var menu = new Outcome();
            yield return Until(() => OnMainMenu, 120f, menu);
            if (!menu.Ok) { Check("client rejoin: back on the main menu", false, "120 s"); yield break; }
            yield return Wait(away);
            yield return Until(GameReady.SaveListKnown, 60f);
            try { DirectIp.Enter(false, SaveSlot.Value, NetHostIp.Value, NetPort.Value); }
            catch (Exception e) { Check("client rejoin: joining starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => IslandLoaded && GameReady.LocalCharacter(0) != null && NetIsOnlineClient(), 300f, o);
            if (!o.Ok) { Check("client rejoin: joins the host again", false, $"{o.Seconds:F0} s"); yield break; }
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(5f);
            yield return SkipDialogs();
            yield return Until(() => NetHostToolkitKnown(), 60f);
            foreach (var t in NetTests()) t.HasPartner = NetHostHasKitChannel() && NetHostHasMod(t.TestGuid);
            Info($"rejoin: back in the host's world after {o.Seconds:F0} s");
            result.Ok = true;
        }

        /// <summary>Host: sends a step (guid "" = the kit's own) and waits for the answer.</summary>
        private IEnumerator Ask(string guid, string name, string arg, int player, float timeout, Action whileWaiting, Answer answer)
        {
            var peer = _netPeer;
            if (peer == null || RemotePlayer == null) { answer.Error = "the client is gone"; yield break; }
            int seq = ++_seq;
            byte[] go = Frame(KGo, w => { w.Write(seq); w.Write(guid ?? ""); w.Write(name ?? ""); w.Write(arg ?? ""); w.Write(player); });
            if (go.Length > ModChannel.MaxPayload) { answer.Error = $"the step doesn't fit one message ({go.Length} bytes)"; yield break; }
            NetSendTo(peer, go);
            float t0 = Time.realtimeSinceStartup;
            string key = seq.ToString();
            while (!_done.ContainsKey(key) && Time.realtimeSinceStartup - t0 < timeout) { whileWaiting?.Invoke(); yield return null; }
            if (!_done.TryGetValue(key, out var d)) { answer.Error = $"nothing in {timeout:F0} s"; yield break; }
            _done.Remove(key);
            answer.Ok = d.ok; answer.Detail = d.detail;
        }

        private void OnKitMessage(ModPeer from, byte[] b)
        {
            if (b == null || b.Length == 0) return;
            try
            {
                var r = new BinaryReader(new MemoryStream(b, 1, b.Length - 1), Encoding.UTF8);
                switch (b[0])
                {
                    case KHello: if (IsNetHost) _partnerHello = true; break;
                    case KGo:
                        if (IsNetClient) _goes.Enqueue(new Go { Seq = r.ReadInt32(), Guid = r.ReadString(), Name = r.ReadString(), Arg = r.ReadString(), Player = r.ReadInt32() });
                        break;
                    case KDone:
                        if (IsNetHost) { int seq = r.ReadInt32(); bool ok = r.ReadBoolean(); _done[seq.ToString()] = (ok, r.ReadString()); }
                        break;
                }
            }
            catch (Exception e) { L.LogWarning($"{Prefix}a bad network-mode message ({b.Length} bytes): {e.Message}"); }
        }

        private static byte[] Frame(byte type, Action<BinaryWriter> write)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(type); write(w); w.Flush();
                return ms.ToArray();
            }
        }

        // The toolkit calls, each in its own method: only API that toolkit 0.4.4 already had (the raw channel, the peer and
        // player lists), so a client on an older toolkit can run its side.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void NetOpenChannel()
        {
            if (_kit != null) return;
            _kit = Net.Channel(this, NetChannelName);
            _kit.Received += OnKitMessage;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NetSendTo(ModPeer peer, byte[] frame) => _kit.SendTo(peer, frame);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NetSendToHost(byte[] frame) => _kit.SendToHost(frame);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NetIsOnlineClient() => Net.IsOnlineClient;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NetHostToolkitKnown() => Net.HostToolkit != PeerState.Unknown;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NetHostHasKitChannel() => _kit != null && _kit.HostHasChannel == PeerState.Present;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NetHostHasMod(string guid) => Net.HostToolkit == PeerState.Present && Net.HostHasMod(guid);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PeerHasMod(ModPeer peer, string guid) => peer != null && peer.HasMod(guid);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string NetHostState() => $"host toolkit {Net.HostToolkit}";

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<uint> NetLocalPlayerIds() => Net.Players.Where(p => p.IsLocal).OrderBy(p => p.LocalIndex).Select(p => p.NetworkId).ToList();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlayerController NetLocalController(uint id)
        {
            var p = Net.PlayerById(id);
            return p != null && p.IsLocal ? p.GameController as PlayerController : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NetCheckRole(bool host) =>
            Check(host ? "host: this machine is the authority in an online session" : "client: this machine is an online client",
                host ? Net.IsAuthority && !Net.IsOffline && Net.InSession : Net.IsOnlineClient,
                $"authority {Net.IsAuthority}, offline {Net.IsOffline}, client {Net.IsOnlineClient}");

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NetCheckOutOfSession(string what) =>
            Check(what, !Net.InSession && Net.Peers.Count == 0, $"session {Net.InSession}, peers {Net.Peers.Count}");
    }

    /// <summary>
    /// Collects every BepInEx log line (all plugins) while it is open: for checks like "this line appeared on this machine".
    /// Dispose it when done. <c>using (var log = new LogCapture()) { ...; Check("...", log.Contains("[notice]")); }</c>
    /// </summary>
    public sealed class LogCapture : ILogListener
    {
        private readonly List<string> _lines = new List<string>();
        private bool _open;

        /// <summary>Starts collecting.</summary>
        public LogCapture() { BepInEx.Logging.Logger.Listeners.Add(this); _open = true; }

        /// <summary>Called by BepInEx for each line.</summary>
        public void LogEvent(object sender, LogEventArgs e)
        {
            string src = (sender as ILogSource)?.SourceName ?? "";
            lock (_lines) _lines.Add($"[{e.Level}:{src}] {e.Data}");
        }

        /// <summary>Every line so far ("[Level:Source] text").</summary>
        public List<string> Lines { get { lock (_lines) return _lines.ToList(); } }

        /// <summary>How many lines so far.</summary>
        public int Count { get { lock (_lines) return _lines.Count; } }

        /// <summary>The lines after the first <paramref name="n"/>.</summary>
        public List<string> Since(int n) { lock (_lines) return _lines.Skip(n).ToList(); }

        /// <summary>Whether a line so far contains the text.</summary>
        public bool Contains(string text) { lock (_lines) return _lines.Any(l => l.IndexOf(text, StringComparison.Ordinal) >= 0); }

        /// <summary>Stops collecting.</summary>
        public void Dispose()
        {
            if (!_open) return;
            _open = false;
            BepInEx.Logging.Logger.Listeners.Remove(this);
        }
    }

    /// <summary>
    /// The direct-IP switch and the game calls of the network mode. All public members of the game; each in its own method,
    /// so a member missing on one build fails only that call.
    /// </summary>
    internal static class DirectIp
    {
        /// <summary>Points both network singletons at the direct-IP transport. Null when applied, else why not.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Switch()
        {
            bool hawkMade = HawkNetworkManager.InstanceExists, wobblyMade = WobblyNetworkManager.InstanceExists;
            if (hawkMade || wobblyMade) return $"too late: the network singletons already exist (hawk {hawkMade}, wobbly {wobblyMade})";
            HawkNetworkManager.HawkNetworkManagerType = typeof(LiteNetworkManager);
            WobblyNetworkManager.HawkNetworkManagerType = typeof(WobblyNetworkManager);
            return null;
        }

        /// <summary>
        /// The game's RichPresenceManager casts the transport to SteamP2PNetworkManager on every connect (both exes), which
        /// throws over direct IP and stops the other connect handlers: take its handler out of the transport's onConnect.
        /// Returns the delegate now in place, so the caller skips the work until it changes.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Action StripRichPresence(Action last)
        {
            if (!HawkNetworkManager.InstanceExists) return null;
            var m = HawkNetworkManager.DefaultInstance;
            if (!(m is LiteNetworkManager)) return last;
            var d = m.onConnect;
            if (d == null || ReferenceEquals(d, last)) return d;
            Action kept = null;
            foreach (Action a in d.GetInvocationList()) if (!(a.Target is RichPresenceManager)) kept += a;
            m.onConnect = kept;
            return kept;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsLite() => HawkNetworkManager.DefaultInstance is LiteNetworkManager;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string TransportName() { var h = HawkNetworkManager.DefaultInstance; return h ? h.GetType().FullName : "none"; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsBaseManager() { var w = WobblyNetworkManager.Instance; return w && w.GetType() == typeof(WobblyNetworkManager); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string ManagerName() { var w = WobblyNetworkManager.Instance; return w ? w.GetType().FullName : "none"; }

        /// <summary>Hosts the slot online on the port, or joins ip:port with the slot.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Enter(bool host, int slot, string ip, int port)
        {
            if (host)
            {
                WobblyNetworkManager.Instance.SetPort((ushort)port);
                SaveGameManager.Instance.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot);
            }
            else
            {
                SaveGameManager.Instance.SetActiveSlot(s =>
                {
                    var wnm = WobblyNetworkManager.Instance;
                    wnm.SetIpAddress(ip);
                    wnm.SetPort((ushort)port);
                    wnm.JoinServer();
                }, slot);
            }
        }
    }
}
