// SelfTestPlugin's network mode: self-tests between two machines. By default over the game's hidden direct-IP transport
// (HawkNetworking.LiteNetworkManager: UDP, reliable but unordered), so no Steam lobby is involved and one Steam account
// can drive both PCs. Generalised from tests/TwoPcTest. With NetTransport = eos, over the game's own EOS transport, joined
// by the host's invite code: the Crossplay exe and Game Pass, across editions (SelfTestPlugin.Eos.cs).
//
// Switched on by [SelfTest] NetRole (the runner's CFG) with Auto = true: "host" or "client"; empty runs the normal
// offline self-test. Without Auto nothing changes (hands-on play keeps the game's own transport).
//   NetTransport    direct (default), console (the toolkit's host and connect commands switch the transport live; Steam exe) or eos
//   NetHostIp       the host's address (client only; default 127.0.0.1; direct only)
//   NetPort         the UDP port the host listens on (default 27015; direct only)
//   NetInviteCode   the host's invite code (client only; eos only)
//   NetWaitSeconds  how long the host waits for a client (default 900)
//   NetOrder        several self-tests in one run: the order of the guests' GUIDs (comma-separated)
//
// The run, both sides: the transport's checks (direct IP: the switch happened in the constructor, before the game's network
// managers exist; EOS: the transport, the sign-in, crossplay), then BeforeWorld (set up channels and settings here), then:
//   host    hosts [SelfTest] SaveSlot online, runs HostBeforeJoin (late-join setup), logs ReadyLine (the orchestrator
//           starts the client when it sees it; over EOS the line carries the invite code), waits for a client, then runs HostCases. Step(name, arg) asks the client
//           to run ClientStep(name, arg) and logs "client side of '<name>'" PASS or FAIL from the client's answer (with the
//           client's failed checks), so the host's RESULT covers both machines. Then the client leaves (Step(LeaveStep),
//           unless HostCases already did it), or with no partner the host leaves the session itself.
//   client  joins NetHostIp:NetPort (EOS: NetInviteCode) and waits for the island. It answers the host's steps until LeaveStep, then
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
// Helpers for cases (host unless noted): Step(name, StepCall) for data back from the client (StepData there) and a
// client-side limit; StepFor for split-screen players; MoveRemotePlayer (the host moves the character; a client with
// the kit confirms it sees itself there); ClientRejoin (with whileAway and whenIn hooks, and a quick form); TravelAll
// (a trip between worlds, both machines voting Yes); AnswerPrompts and ClientAnswerPrompts; Once (a shared preamble);
// NotifyFeed and NotifyText (a player's ModNotify lines); ClickPrompt; LogCapture.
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
        /// last <see cref="RefreshClientPlayers"/>. Use them for <see cref="StepFor"/> and <see cref="MoveRemotePlayer(ModPlayer, Vector3, Quaternion, Outcome, float, float)"/>.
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
        /// The host's cases, run once a client is in. Use <see cref="Step(string, string, float, Action)"/> or <see cref="StepFor"/> for the client's part;
        /// check <see cref="HasPartner"/> for host checks that only make sense with the test on both machines. In a run with
        /// several tests, leave the client in the session (use <see cref="ClientRejoin(Outcome, float, Func{IEnumerator}, float)"/> for leave-and-rejoin cases); the kit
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
        /// (0 for <see cref="Step(string, string, float, Action)"/>; <see cref="LocalPc"/>(player) is its controller). The default calls the overload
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
        /// <see cref="Step(string, string, float, Action)"/> for one of the client's local players (its local index on the client): the client runs
        /// <see cref="ClientStep(string, string, int, Action{string})"/> with it. For split-screen clients.
        /// </summary>
        protected IEnumerator StepFor(int player, string name, string arg = "", float timeout = 60f, Action whileWaiting = null)
            => Step(name, new StepCall { Player = player, Arg = arg, Timeout = timeout, WhileWaiting = whileWaiting });

        /// <summary>
        /// A step's settings and, after <see cref="Step(string, StepCall)"/>, what came back. Set the fields you need:
        /// <c>var c = new StepCall { Arg = "x", ClientLimit = 20f }; yield return Step("read", c); Check("...", c.Data == "7");</c>
        /// </summary>
        protected sealed class StepCall
        {
            /// <summary>The client's local player the step is for (0 = its first).</summary>
            public int Player;
            /// <summary>The argument the client's ClientStep gets. Name and arg together must stay under about 900 bytes.</summary>
            public string Arg = "";
            /// <summary>How long the host waits for the answer.</summary>
            public float Timeout = 60f;
            /// <summary>
            /// The time limit of the client's section for this step; below 0 the client uses its test's SectionLimit. Keep it
            /// under <see cref="Timeout"/>, so the client stops and answers before the host gives up.
            /// </summary>
            public float ClientLimit = -1f;
            /// <summary>Called every frame while the host waits.</summary>
            public Action WhileWaiting;
            /// <summary>Log the usual "client side of '&lt;name&gt;'" check (true), or only fill the results (false).</summary>
            public bool Check = true;

            /// <summary>Result: the client answered in time (false also without a partner; see <see cref="Error"/>).</summary>
            public bool Answered;
            /// <summary>Result: none of the client's checks failed.</summary>
            public bool Ok;
            /// <summary>Result: the client's detail (its failed checks when not <see cref="Ok"/>).</summary>
            public string Detail;
            /// <summary>Result: what the client's step passed to <see cref="StepData"/>, or null.</summary>
            public string Data;
            /// <summary>Result: why there is no answer (no partner, the client is gone, timed out), or null.</summary>
            public string Error;
            /// <summary>Result: seconds from sending to the answer.</summary>
            public float Seconds;
        }

        /// <summary>
        /// The full form of <see cref="Step(string, string, float, Action)"/>: a player, a client-side time limit, data back from
        /// the client (<see cref="StepData"/>), and the choice to leave the check to the caller (<see cref="StepCall.Check"/>).
        /// </summary>
        protected IEnumerator Step(string name, StepCall call)
        {
            call = call ?? new StepCall();
            float t0 = Time.realtimeSinceStartup;
            if (!IsNetHost)
            {
                call.Error = "steps are sent by the host";
                if (call.Check) Check($"step '{name}': steps are sent by the host", false, $"NetRole '{RoleSource.NetRole?.Value}'");
                yield break;
            }
            if (!HasPartner)
            {
                call.Error = "the client doesn't run this test";
                if (call.Check) Skip($"client side of '{name}'", call.Error);
                yield break;
            }
            if (_partnerLostReason != null)
            {
                call.Error = _partnerLostReason;
                if (call.Check) Skip($"client side of '{name}'", _partnerLostReason);
                yield break;
            }
            var answer = new Answer();
            yield return Ask(TestGuid, name, call.Arg, call.Player, call.Timeout, call.WhileWaiting, answer, call.ClientLimit);
            call.Seconds = Time.realtimeSinceStartup - t0;
            call.Answered = answer.Error == null;
            call.Ok = answer.Error == null && answer.Ok;
            call.Detail = answer.Detail; call.Data = answer.Data; call.Error = answer.Error;
            if (!call.Check) yield break;
            if (answer.Error != null) { Check($"client step '{name}' answers", false, answer.Error); yield break; }
            Check($"client side of '{name}'", answer.Ok, answer.Detail);
        }

        /// <summary>
        /// On a client, inside <see cref="ClientStep(string, string, int, Action{string})"/>: data for the host (a value the
        /// client read), returned in <see cref="StepCall.Data"/>. Up to about 600 bytes; the last call wins.
        /// </summary>
        protected static void StepData(string data) => _stepData = data;

        /// <summary>
        /// Runs <paramref name="body"/> once per game session for <paramref name="key"/>, whichever test asks first: a preamble
        /// that several tests share in one run. Later calls with the same key log that it already ran and return.
        /// </summary>
        protected IEnumerator Once(string key, Func<IEnumerator> body)
        {
            if (_once.TryGetValue(key, out var by)) { Info($"once '{key}': already run by {by}"); yield break; }
            _once[key] = NetName;
            yield return Section($"once: {key}", body(), NetCaseLimit, false);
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
                foreach (var id in (answer.Data ?? answer.Detail ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    list.Add(uint.TryParse(id, out var n) ? Net.PlayerById(n) : null);
            _clientPlayers = list;
            if (result != null) { result.Ok = answer.Error == null && list.Count > 0 && list.All(p => p != null); result.Seconds = Time.realtimeSinceStartup - t0; }
            if (answer.Error != null) Info($"client players: {answer.Error}");
        }

        /// <summary>
        /// On the host: moves a player's character (the host simulates every character, so the game's move works on a remote
        /// one too, as its race jobs do) and waits until it is within <paramref name="tolerance"/> metres of
        /// <paramref name="position"/> (across; up and down may differ by up to 5 m, for the ground). When the client runs a
        /// self-test, it first skips the game's loading pause for the far chunks, and afterwards confirms that it sees itself
        /// there; otherwise the host's view decides. Moves over 200 m get at least 45 s. Logs nothing;
        /// <paramref name="result"/> has Ok and a Detail that says what each side saw.
        /// </summary>
        protected IEnumerator MoveRemotePlayer(ModPlayer remote, Vector3 position, Quaternion rotation, Outcome result = null, float tolerance = 2f, float timeout = 15f)
        {
            float t0 = Time.realtimeSinceStartup;
            bool ok = false;
            string why;
            var pc = remote?.GameController as PlayerController;
            var ch = pc ? pc.GetPlayerCharacter() : null;
            if (!ch) why = $"no character for {remote}";
            else if (remote.IsLocal)
            {
                var o = new Outcome();
                yield return MoveOwn(pc, position, rotation, tolerance, timeout, o);
                ok = o.Ok; why = o.Detail;
            }
            else
            {
                if (Vector3.Distance(ch.GetPlayerPosition(), position) > 200f) timeout = Math.Max(timeout, 45f);
                bool ask = _driverPartner && IsNetHost;
                if (ask)
                {
                    var prep = new Answer();
                    yield return Ask("", KitNoDelay, "", 0, 10f, null, prep);
                }
                GameMove.NoLoadingDelay();
                string seat = GameMove.Seated(pc) ? " (it was seated)" : "";
                ch.SetPlayerPositionAndRotation(position, rotation, true);
                var here = new Outcome();
                yield return Until(() => pc && Near(CharacterPosition(pc), position, tolerance), timeout, here);
                why = $"the host sees it at {CharacterPosition(pc)}{seat}";
                ok = here.Ok;
                if (ask)
                {
                    var answer = new Answer();
                    string arg = string.Join("|", remote.NetworkId, F(position.x), F(position.y), F(position.z), F(tolerance), F(Math.Max(3f, timeout - here.Seconds)));
                    yield return Ask("", KitAt, arg, 0, timeout + 10f, null, answer);
                    ok = ok && answer.Error == null && answer.Ok;
                    why += $"; the client sees itself at {answer.Error ?? answer.Detail}";
                }
            }
            Info($"move {remote} to {position}: {(ok ? "there" : "not there")} ({why})");
            if (result != null) { result.Ok = ok; result.Seconds = Time.realtimeSinceStartup - t0; result.Detail = why; }
        }

        private static bool Near(Vector3 a, Vector3 b, float tolerance)
            => new Vector2(a.x - b.x, a.z - b.z).magnitude <= tolerance && Math.Abs(a.y - b.y) <= Math.Max(tolerance, 5f);

        /// <summary>Moves one of this machine's characters: out of a seat, no loading delay, then the game's move.</summary>
        private static IEnumerator MoveOwn(PlayerController pc, Vector3 position, Quaternion rotation, float tolerance, float timeout, Outcome result)
        {
            float t0 = Time.realtimeSinceStartup;
            var ch = pc ? pc.GetPlayerCharacter() : null;
            if (!ch) { result.Detail = "no character"; yield break; }
            if (ch.IsDead()) { result.Detail = "the character is dead"; yield break; }
            if (GameMove.Seated(pc))
            {
                GameMove.LeaveSeat(pc);
                for (int f = 0; f < 30 && GameMove.Seated(pc); f++) yield return null;
                if (GameMove.Seated(pc)) { result.Detail = "it can't leave its seat"; yield break; }
                ch = pc.GetPlayerCharacter();
                if (!ch) { result.Detail = "no character after leaving the seat"; yield break; }
            }
            GameMove.NoLoadingDelay();
            ch.SetPlayerPositionAndRotation(position, rotation, true);
            var o = new Outcome();
            yield return Until(() => pc && Near(CharacterPosition(pc), position, tolerance), timeout, o);
            result.Ok = o.Ok;
            result.Seconds = Time.realtimeSinceStartup - t0;
            result.Detail = $"at {CharacterPosition(pc)} after {o.Seconds:F1} s";
        }

        /// <summary>
        /// On the host: the client leaves to the main menu and joins again in the same process; the host keeps hosting.
        /// <paramref name="whileAway"/> runs on the host once the client is gone (change state for a late-join check); the
        /// client waits <paramref name="awaySeconds"/> on the menu, so keep whileAway shorter. <paramref name="result"/> is ok
        /// when the client is back and its self-test said hello again. Every test's <see cref="HasPartner"/> is read again.
        /// </summary>
        protected IEnumerator ClientRejoin(Outcome result = null, float awaySeconds = 10f, Func<IEnumerator> whileAway = null, float timeout = 420f)
            => ClientRejoin(result, awaySeconds, whileAway, null, false, timeout);

        /// <summary>
        /// <see cref="ClientRejoin(Outcome, float, Func{IEnumerator}, float)"/> with two more choices.
        /// <paramref name="whenIn"/> runs on the host as soon as the client's player is in the session again, before its
        /// self-test settles and says hello (check what a late joiner gets first). <paramref name="quick"/> skips the client's
        /// settling after the join (the docks wait and 5 s), so with <paramref name="awaySeconds"/> 0 the round trip is about
        /// the game's own leave and join time.
        /// </summary>
        protected IEnumerator ClientRejoin(Outcome result, float awaySeconds, Func<IEnumerator> whileAway, Func<IEnumerator> whenIn, bool quick = false, float timeout = 420f)
        {
            float t0 = Time.realtimeSinceStartup;
            bool ok = false;
            string why = "";
            if (!IsNetHost || !_driverPartner) why = "rejoin needs the host role and a client that runs a self-test";
            else
            {
                _partnerHello = false;
                var answer = new Answer();
                yield return Ask("", KitRejoin, F(awaySeconds) + (quick ? "|quick" : ""), 0, 20f, null, answer);
                if (answer.Error != null) why = "the client didn't take the rejoin step: " + answer.Error;
                else
                {
                    var gone = new Outcome();
                    yield return Until(() => RemotePlayer == null, 60f, gone);
                    Info($"rejoin: the client {(gone.Ok ? "left" : "did not leave")} ({gone.Seconds:F0} s)");
                    if (gone.Ok) { _partnerHello = false; _netPeer = null; }
                    if (gone.Ok && whileAway != null) yield return whileAway();
                    var inAgain = new Outcome();
                    yield return Until(() => RemotePlayer != null, timeout, inAgain);
                    if (inAgain.Ok && whenIn != null) yield return whenIn();
                    var back = new Outcome();
                    yield return Until(() => _partnerHello && RemotePlayer?.Peer != null, Math.Max(10f, timeout - (Time.realtimeSinceStartup - t0)), back);
                    ok = gone.Ok && back.Ok;
                    if (back.Ok) { _consecutiveUnanswered = 0; _partnerLostReason = null; SetPartners(RemotePlayer.Peer); yield return RefreshClientPlayers(); }
                    why = $"left {(gone.Ok ? "yes" : "no")}, in again {(inAgain.Ok ? $"after {Time.realtimeSinceStartup - t0 - back.Seconds:F0} s" : "no")}, hello {(back.Ok ? "yes" : "no")}";
                    Info($"rejoin: the client {(back.Ok ? "is back" : "didn't come back")} after {Time.realtimeSinceStartup - t0:F0} s");
                }
            }
            if (!ok && why.Length > 0) Info("rejoin: " + why);
            if (result != null) { result.Ok = ok; result.Seconds = Time.realtimeSinceStartup - t0; result.Detail = why; }
        }

        // ================================================================== helpers for cases

        /// <summary>
        /// The toolkit's ModNotify view of one of this machine's players (under the game's external canvas), or null: the
        /// objects ModNotify draws its feed lines and its "Center" text on. Reads the toolkit 0.4.5 object names.
        /// </summary>
        protected static Transform NotifyView(PlayerController pc)
        {
            var ext = pc ? pc.GetPlayerBasedUI()?.GetUIGameplayCanvas()?.GetExternalCanvas() : null;
            if (!ext) return null;
            string prefix = $"ModNotify P{pc.GetLocalPlayerid() + 1}";
            foreach (Transform t in ext.transform) if (t.name.StartsWith(prefix + " ", StringComparison.Ordinal) || t.name == prefix) return t;
            return null;
        }

        /// <summary>The ModNotify feed lines a player sees now, oldest first (visible ones only).</summary>
        protected static List<string> NotifyFeed(PlayerController pc)
        {
            var list = new List<(int i, string text)>();
            var v = NotifyView(pc);
            if (!v) return new List<string>();
            foreach (Transform t in v)
            {
                if (!t.name.StartsWith("Feed ", StringComparison.Ordinal) || !int.TryParse(t.name.Substring(5), out int i)) continue;
                var text = Visible(t);
                if (text != null) list.Add((i, text));
            }
            return list.OrderBy(x => x.i).Select(x => x.text).ToList();
        }

        /// <summary>A visible ModNotify text of a player by its object name ("Center"), or null when it isn't showing.</summary>
        protected static string NotifyText(PlayerController pc, string name)
        {
            var t = NotifyView(pc)?.Find(name);
            return t ? Visible(t) : null;
        }

        private static string Visible(Transform t)
        {
            if (!t || !t.gameObject.activeInHierarchy) return null;
            var tx = t.GetComponent<TMPro.TMP_Text>();
            return tx && tx.color.a > 0.01f ? tx.text : null;
        }

        /// <summary>A running <see cref="AnswerPrompts"/>: how many prompts it answered; Stop ends it.</summary>
        protected sealed class PromptAnswerer
        {
            internal bool Stopping;
            /// <summary>How many prompts it clicked.</summary>
            public int Clicks { get; internal set; }
            /// <summary>False once it ended (stopped or out of time).</summary>
            public bool Running { get; internal set; } = true;
            /// <summary>Ends it at the next frame.</summary>
            public void Stop() => Stopping = true;
        }

        /// <summary>
        /// Answers every basic prompt that opens for this machine's players while it runs: <paramref name="settle"/> seconds
        /// after a prompt shows, and once the button takes clicks, it clicks button <paramref name="button"/> (0 is the first:
        /// Yes in the game's travel vote). Runs for <paramref name="seconds"/> (0: until stopped), in the background.
        /// <paramref name="who"/> limits it to some players. Logs each click.
        /// </summary>
        protected PromptAnswerer AnswerPrompts(int button, float seconds = 0f, float settle = 0.4f, Func<PlayerController, bool> who = null)
        {
            var a = new PromptAnswerer();
            var host = _current ?? this;
            host.StartCoroutine(AnswerLoop(a, button, seconds, settle, who));
            return a;
        }

        private static IEnumerator AnswerLoop(PromptAnswerer a, int button, float seconds, float settle, Func<PlayerController, bool> who)
        {
            float t0 = Time.realtimeSinceStartup;
            var since = new Dictionary<int, float>();
            var clicked = new Dictionary<int, Button>();
            var saidUnready = new Dictionary<int, Button>();
            while (!a.Stopping && (seconds <= 0f || Time.realtimeSinceStartup - t0 < seconds))
            {
                List<PlayerController> pcs;
                try { pcs = LocalPcs(); } catch { pcs = new List<PlayerController>(); }
                foreach (var pc in pcs)
                {
                    try
                    {
                        if (!pc || who != null && !who(pc)) continue;
                        int k = pc.GetLocalPlayerid();
                        var p = BasicPrompt(pc);
                        if (!p || !p.IsShowing()) { since.Remove(k); clicked.Remove(k); continue; }
                        var bs = p.GetComponentsInChildren<Button>(false);
                        if (button >= bs.Length) continue;
                        if (clicked.TryGetValue(k, out var last) && last == bs[button]) continue;   // answered; wait for the next prompt
                        if (!since.TryGetValue(k, out var t)) { since[k] = Time.realtimeSinceStartup; continue; }
                        if (Time.realtimeSinceStartup - t < settle) continue;
                        if (!KitPrompts.Pressable(bs[button]))
                        {
                            if (Time.realtimeSinceStartup - t >= settle + 10f && (!saidUnready.TryGetValue(k, out var said) || said != bs[button]))
                            {
                                saidUnready[k] = bs[button];
                                Info($"prompt answerer: button {button} on player {k + 1}'s prompt didn't become pressable in 10 s, not clicked");
                            }
                            continue;
                        }
                        bs[button].onClick.Invoke();
                        clicked[k] = bs[button];
                        since.Remove(k);
                        a.Clicks++;
                        Info($"prompt answerer: clicked button {button} on player {k + 1}'s prompt");
                    }
                    catch (Exception e) { L.LogWarning($"{Prefix}prompt answerer: {e.Message}"); }
                }
                yield return null;
            }
            a.Running = false;
        }

        /// <summary>
        /// On the host: starts a prompt answerer on the client (it runs there for <paramref name="seconds"/>, clicking button
        /// <paramref name="button"/> on every prompt of each of its players). <paramref name="result"/> is ok when it started.
        /// </summary>
        protected IEnumerator ClientAnswerPrompts(int button, float seconds, Outcome result = null)
        {
            var answer = new Answer();
            if (_driverPartner) yield return Ask("", KitAnswer, $"{button}|{F(seconds)}", 0, 15f, null, answer);
            else answer.Error = "the client runs no self-test";
            if (result != null) { result.Ok = answer.Error == null && answer.Ok; result.Detail = answer.Error ?? answer.Detail; }
        }

        /// <summary>
        /// On a client: ends the prompt answerers the host started (<see cref="ClientAnswerPrompts"/>, also through
        /// <see cref="TravelAll"/>). They'd otherwise run their full time and answer a later case's prompt.
        /// </summary>
        protected static void StopClientAnswerers()
        {
            foreach (var a in _clientAnswerers) a.Stop();
            _clientAnswerers.Clear();
        }

        /// <summary>
        /// On the host: a trip between worlds for everyone, as a player would start it: the host's first player starts the
        /// game's trip (ModWorld.Travel; it refuses remote players by design), and the host and the client answer Yes on every
        /// vote prompt until it is done. Ok when this machine is in <paramref name="to"/> with a character and the client (if
        /// there is one) has a character again. A client without a self-test must vote itself (the game cancels after 20 s
        /// without an answer). Needs toolkit 0.4.5 on the host. <paramref name="result"/>'s Detail says what happened.
        /// It waits for arrival cutscenes first (until nobody has been in one for 2 s, at most 60 s) and asks up to three
        /// times, as a trip the game voted down can be asked for again.
        /// </summary>
        protected IEnumerator TravelAll(WorldKind to, Outcome result = null, float timeout = 180f, int yesButton = 0)
        {
            float t0 = Time.realtimeSinceStartup;
            var from = ModWorld.Kind;
            bool remote = RemotePlayer != null;
            // Each PC plays its own arrival cutscene, and the game votes No for a player who is still in it.
            float calm = t0;
            while (Time.realtimeSinceStartup - calm < 2f && Time.realtimeSinceStartup - t0 < 60f)
            {
                bool cutscene;
                try { cutscene = NetTravel.AnyoneInCutscene(); }
                catch (Exception) { cutscene = false; }   // toolkit 0.4.4: no ModPlayer.InCutscene
                if (cutscene) calm = Time.realtimeSinceStartup;
                yield return null;
            }
            Info($"travel to {to}: waited {Time.realtimeSinceStartup - t0:F1} s for arrival cutscenes");

            bool ok = false;
            var mine = AnswerPrompts(yesButton, timeout);
            var theirs = new Outcome();
            if (remote) yield return ClientAnswerPrompts(yesButton, timeout, theirs);
            string started = "";
            int asked = 0;
            float t1 = Time.realtimeSinceStartup, next = 0f;
            Func<bool> there = () => from != to && ModWorld.Kind == to && GameReady.LocalCharacter(0) != null
                && (!remote || RemotePlayer?.GameController is PlayerController r && r && r.GetPlayerCharacter());
            while (Time.realtimeSinceStartup - t1 <= timeout)
            {
                try { ok = there(); } catch { ok = false; }
                if (ok) break;
                // Asking again is safe: during a vote or its cutscene Travel answers NotNow, with the host's prompt open PromptOpen.
                if (asked < 3 && ModWorld.Kind == from && Time.realtimeSinceStartup >= next)
                {
                    try { started = NetTravel.Start(to); }
                    catch (Exception e) { started = $"NotAvailable ({e.GetType().Name}: this toolkit has no ModWorld.Travel?)"; }
                    if (started == "Started") { asked++; if (asked > 1) Info($"travel to {to}: the vote ended without a trip; asked again ({asked})"); }
                    else if (started != "NotNow" && started != "WaitForEveryone" && started != "PromptOpen") break;
                    next = Time.realtimeSinceStartup + 5f;
                }
                yield return null;
            }
            mine.Stop();
            string why = asked == 0 ? $"the trip didn't start: {started}"
                : $"{(ok ? "arrived" : "not arrived")} after {Time.realtimeSinceStartup - t1:F0} s; asked {asked} times; host clicks {mine.Clicks}; "
                  + (remote ? (theirs.Ok ? "the client answers its prompts" : $"the client's answerer didn't start ({theirs.Detail})") : "no client");
            Info($"travel to {to}: {why}");
            if (result != null) { result.Ok = ok; result.Seconds = Time.realtimeSinceStartup - t0; result.Detail = why; }
        }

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
        /// and then until the button takes clicks (at most 10 s more), clicks button <paramref name="button"/>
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
                float r0 = Time.realtimeSinceStartup;
                Button b = null;
                int count = 0;
                while (p)
                {
                    var buttons = p.GetComponentsInChildren<Button>(false);
                    count = buttons.Length;
                    b = button >= 0 && button < count ? buttons[button] : null;
                    if (!b || KitPrompts.Pressable(b) || Time.realtimeSinceStartup - r0 >= 10f) break;
                    yield return null;
                }
                if (KitPrompts.Pressable(b)) { b.onClick.Invoke(); clicked = true; }
                else if (!b) Info($"prompt: no button {button} (it has {count})");
                else Info($"prompt: button {button} didn't become pressable in 10 s, not clicked");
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
        private const string KitPlayers = "kit:players", KitAt = "kit:at", KitRejoin = "kit:rejoin", KitNoDelay = "kit:nodelay", KitAnswer = "kit:answer";

        // Network state lives with the driver (statics: there is one network run per game).
        private static readonly List<SelfTestPlugin> _guests = new List<SelfTestPlugin>();
        private static ModChannel _kit;
        private static bool _partnerHello, _driverPartner;
        private static ModPeer _netPeer;
        private static List<ModPlayer> _clientPlayers = new List<ModPlayer>();
        private static readonly List<PromptAnswerer> _clientAnswerers = new List<PromptAnswerer>();   // on the client: started by the host
        private static readonly Dictionary<string, (bool ok, string detail, string data)> _done = new Dictionary<string, (bool, string, string)>();
        private static readonly Queue<Go> _goes = new Queue<Go>();
        private static List<string> _failCapture;
        private static string _stepData;
        private static readonly Dictionary<string, string> _once = new Dictionary<string, string>();
        private static int _seq, _consecutiveUnanswered;
        private static string _partnerLostReason;

        private bool _guest;
        private string _directIpWhy = "";
        private bool _directIpOk;
        private bool _eosEntered;   // EOS: EosEnter passed, the host's privacy gate included

        private struct Go { public string Guid, Name, Arg; public int Player, Seq; public float Limit; }

        private sealed class Answer { public bool Ok; public string Detail = "", Data, Error; }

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
            BindEos();
        }

        private static void BecomeGuest(SelfTestPlugin t, SelfTestPlugin driver)
        {
            t._guest = true;
            if (!_guests.Contains(t)) _guests.Add(t);
            if (!driver.NetMode) L.LogInfo($"{Prefix}{t.GetType().Name} is a guest of {driver.GetType().Name}; only the driver's sections run unless it calls them");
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
            object last = null;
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
            if (NetOverEos)
            {
                // the transport, the sign-in (the save list comes with it) and crossplay
                var ready = new Outcome();
                yield return EosReady(ready);
                if (!ready.Ok) { Finish(); yield break; }
            }
            else if (NetOverConsole)
            {
                string off = KitProbe.DirectIp("off");
                Check("console: the toolkit's direct-IP commands work here", off.Length == 0, off);
                Check("console: the game starts on Steam lobbies", KitProbe.DirectIp("direct") == "false", DirectIp.TransportName() + " " + KitProbe.NetProxy("mode"));
                if (off.Length > 0) { Finish(); yield break; }
            }
            else
            {
                Check("direct IP: the transport switch applied before the network started", _directIpOk, _directIpWhy ?? "");
                string transport = DirectIp.TransportName(), manager = DirectIp.ManagerName();
                Check("direct IP: the game's transport is LiteNetworkManager", DirectIp.IsLite(), transport);
                Check("direct IP: the game's manager is the base WobblyNetworkManager", DirectIp.IsBaseManager(), manager);
                if (!DirectIp.IsLite()) { Finish(); yield break; }
            }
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

        /// <summary>A joined client's host is in the empty world (toolkit 0.9.0): no island loads there.</summary>
        private static bool InEmptyWorld
        {
            get { try { return KindIsEmpty(); } catch (Exception e) when (e is TypeLoadException || e is MissingMemberException) { return false; } }
        }

        // Its own method, so the kit still runs on a toolkit without ModWorld.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool KindIsEmpty() => ModWorld.Kind == WorldKind.Empty;

        private IEnumerator EnterOnline(bool host)
        {
            if (NetOverEos) { var r = new Outcome(); yield return EosEnter(host, r); _eosEntered = r.Ok; yield break; }
            int slot = SaveSlot.Value;
            if (host) Info($"hosting save slot {slot} online on UDP port {NetPort.Value}");
            else Info($"joining {NetHostIp.Value}:{NetPort.Value} with save slot {slot}");
            if (NetOverConsole) { yield return ConsoleEnter(host, slot); yield break; }
            try { DirectIp.Enter(host, slot, NetHostIp.Value, NetPort.Value); }
            catch (Exception e) { Check(host ? "host: hosting starts" : "client: joining starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => (IslandLoaded || (!host && InEmptyWorld)) && GameReady.LocalCharacter(0) != null, host ? 180f : 300f, o);
            Check(host ? "host: the island and a local character load, online" : "client: joins the host and the island and a local character load", o.Ok, $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            if (!host && InEmptyWorld) Info("the host is in the empty world");
            else yield return Until(() => DocksLoaded, 30f);
            yield return Wait(10f);
            yield return SkipDialogs();
            NetCheckRole(host);
        }

        /// <summary>
        /// Enters the session through the toolkit's console commands (NetTransport = console): the game is on Steam lobbies,
        /// "host" or "connect" switches the toolkit's network manager to direct IP, and the slot's tutorial question gets No as a
        /// player would.
        /// </summary>
        private IEnumerator ConsoleEnter(bool host, int slot)
        {
            string line = host ? $"host {NetPort.Value} {slot}" : $"connect {NetHostIp.Value}:{NetPort.Value} {slot}";
            Info("typing: " + line);
            try { ConsoleFeature.RunTyped(line); }
            catch (Exception e) { Check(host ? "host: the host command runs" : "client: the connect command runs", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return UntilInWorld(host ? 180f : 300f, o);
            Check(host ? "host: the island and a local character load, online, after 'host'" : "client: 'connect' joins the host and the island and a local character load", o.Ok, o.Detail ?? $"{o.Seconds:F0} s");
            if (!o.Ok) { Info("direct IP: " + KitProbe.DirectIp("state") + "; last switch: " + KitProbe.DirectIp("swap")); yield break; }
            Check("console: the toolkit's network manager is in direct mode, switched on the menu", KitProbe.DirectIp("direct") == "true", DirectIp.TransportName() + " " + KitProbe.NetProxy("mode"));
            Check("console: the game's manager is still the Steam exe's WobblyNetworkManagerSteam", DirectIp.ManagerName() == "WobblyNetworkManagerSteam", DirectIp.ManagerName());
            Info("direct IP: " + KitProbe.DirectIp("state") + "; last switch: " + KitProbe.DirectIp("swap"));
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
            if (!IslandLoaded || (NetOverEos && !_eosEntered)) yield break;
            foreach (var t in tests.Where(t => Overrides(t, nameof(HostBeforeJoin))))
                yield return t.Section(Label(t, "before the client joins", tests), t.HostBeforeJoin(), t.NetCaseLimit, false);
            if (NetOverEos)
            {
                var p = new Outcome();
                yield return EosHostPrivacy(EosInviteCode, false, p);   // option, manager and log only: no second lookup
                if (!p.Ok) yield break;
            }
            int wait = NetWaitSeconds.Value;
            Info($"{ReadyLine}: {NetReadyDetail()}; waiting up to {wait} s for the client");
            // A client with a self-test says hello once it is in the world. A client without one (toolkit only, no toolkit)
            // gets 60 s from when its player shows up; then the host drives alone. Not over EOS: the runner's client always
            // runs the kit, so a player without its hello is a stranger, and the host leaves.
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
                if (NetOverEos && Time.realtimeSinceStartup - inSince > 60f)
                {
                    Check("host: only the test client joins the EOS lobby", false,
                        $"no kit partner on the first remote player in 60 s (players {Net.Players.Count}, hello {_partnerHello}; count only)");
                    yield return EosLeaveUnsafeSession();
                    yield break;
                }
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
            if (!(IslandLoaded || InEmptyWorld) || !NetIsOnlineClient()) yield break;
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
                        yield return Wait(1f);   // let KDone flush to the host before LeaveToMenu tears down the connection
                        var back = new Outcome();
                        yield return Rejoin(go.Arg, back);
                        if (!back.Ok) yield break;
                        anyGo = false; lastHello = -10f; lastGo = Time.realtimeSinceStartup;
                        continue;
                    }
                    if (go.Name == KitPlayers) { string ids = string.Join(",", NetLocalPlayerIds()); Reply(go, true, ids, ids); lastGo = Time.realtimeSinceStartup; continue; }
                    if (go.Name == KitAt) { yield return AnswerAt(go); lastGo = Time.realtimeSinceStartup; continue; }
                    if (go.Name == KitNoDelay) { GameMove.NoLoadingDelay(); Reply(go, true, "no loading pause for 3 s"); lastGo = Time.realtimeSinceStartup; continue; }
                    if (go.Name == KitAnswer)
                    {
                        var a = go.Arg.Split('|');
                        _clientAnswerers.Add(AnswerPrompts(int.Parse(a[0]), PF(a[1])));
                        Reply(go, true, $"answering prompts with button {a[0]} for {a[1]} s");
                        lastGo = Time.realtimeSinceStartup; continue;
                    }
                    var t = TestFor(go.Guid);
                    int passBefore = _pass, failBefore = _fail;
                    var fails = new List<string>();
                    string detail = "";
                    _stepData = null;
                    if (t == null) Check($"client: runs the self-test '{go.Guid}' the host asks for", false);
                    else
                    {
                        var outer = _failCapture;
                        _failCapture = fails;
                        float limit = go.Limit > 0f ? go.Limit : t.SectionLimit;
                        try { yield return t.Section("client " + go.Name, t.ClientStep(go.Name, go.Arg, go.Player, s => detail = s), limit, false); }
                        finally { _failCapture = outer; }
                    }
                    bool ok = _fail == failBefore;
                    int checks = _pass - passBefore + _fail - failBefore;
                    if (!ok) detail = $"{_fail - failBefore} of {checks} failed there: {string.Join("; ", fails)}" + (string.IsNullOrEmpty(detail) ? "" : " | " + detail);
                    Reply(go, ok, detail, _stepData);
                    _stepData = null;
                    if (go.Name == LeaveStep && t == this) { yield return ClientLeave(); yield break; }
                    lastGo = Time.realtimeSinceStartup;
                }
                if (Time.realtimeSinceStartup - lastGo > 900f) { Check("client: the host keeps sending cases", false, "nothing for 900 s"); yield break; }
                if (!NetIsOnlineClient()) { Check("client: still connected to the host", false); yield break; }
                yield return null;
            }
        }

        private void Reply(Go go, bool ok, string detail, string data = null)
        {
            detail = detail ?? "";
            int dataBytes = data == null ? 0 : Encoding.UTF8.GetByteCount(data);
            if (dataBytes > 620) { data = Cut(data, 600); dataBytes = Encoding.UTF8.GetByteCount(data); detail = "(data cut to 600 bytes) " + detail; }
            int room = Math.Max(80, 880 - dataBytes);
            if (Encoding.UTF8.GetByteCount(detail) > room) detail = Cut(detail, room - 3) + "...";
            NetSendToHost(Frame(KDone, w => { w.Write(go.Seq); w.Write(ok); w.Write(detail); w.Write(data != null); if (data != null) w.Write(data); }));
        }

        private static string Cut(string s, int bytes)
        {
            int n = Math.Min(s.Length, bytes);
            while (n > 0 && Encoding.UTF8.GetByteCount(s.Substring(0, n)) > bytes) n--;
            return s.Substring(0, n);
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
            yield return Until(() => (pc = NetLocalController(id)) && Near(CharacterPosition(pc), target, tol), timeout, o);
            Reply(go, o.Ok, $"{(pc ? CharacterPosition(pc).ToString() : "no local player " + id)} after {o.Seconds:F1} s");
        }

        /// <summary>Client: the kit's "kit:rejoin" step: leave to the menu, wait, join the same host again.</summary>
        private IEnumerator Rejoin(string arg, Outcome result)
        {
            var parts = arg.Split('|');
            float away = PF(parts[0]);
            bool quick = parts.Length > 1 && parts[1] == "quick";
            Info($"rejoin: leaving, back in {away:F0} s");
            GameReady.LeaveToMenu();
            var menu = new Outcome();
            yield return Until(() => OnMainMenu, 120f, menu);
            if (!menu.Ok) { Check("client rejoin: back on the main menu", false, "120 s"); yield break; }
            yield return Wait(away);
            yield return Until(GameReady.SaveListKnown, 60f);
            var joining = new Outcome();
            yield return StartJoinAgain(false, joining);
            if (!joining.Ok) yield break;
            var o = new Outcome();
            yield return Until(() => (IslandLoaded || InEmptyWorld) && GameReady.LocalCharacter(0) != null && NetIsOnlineClient(), 300f, o);
            if (!o.Ok) { Check("client rejoin: joins the host again", false, $"{o.Seconds:F0} s"); yield break; }
            if (!quick)
            {
                if (!InEmptyWorld) yield return Until(() => DocksLoaded, 30f);
                yield return Wait(5f);
            }
            yield return SkipDialogs();
            yield return Until(() => NetHostToolkitKnown(), 60f);
            foreach (var t in NetTests()) t.HasPartner = NetHostHasKitChannel() && NetHostHasMod(t.TestGuid);
            Info($"rejoin: back in the host's world after {o.Seconds:F0} s");
            result.Ok = true;
        }

        /// <summary>
        /// Client, on the main menu: starts joining the same host again, the way this run joined. Ok: the join started. The
        /// address, port and slot are the driving test's. Not quiet, a failure is a failed check; quiet, it goes in Detail.
        /// </summary>
        private IEnumerator StartJoinAgain(bool quiet, Outcome result)
        {
            result.Ok = false;
            var role = RoleSource;
            if (NetOverEos)
            {
                yield return EosStartJoin(role.SaveSlot.Value, result, quiet);
                if (!result.Ok && !quiet) Check("client rejoin: joining by invite code starts", false);
                yield break;
            }
            if (NetOverConsole)
            {
                // The toolkit went back to Steam lobbies on the menu; connect switches again.
                var back = new Outcome();
                yield return Until(() => KitProbe.DirectIp("direct") == "false", 30f, back);
                string detail = $"{DirectIp.TransportName()} after {back.Seconds:F0} s";
                if (!quiet) Check("client rejoin: back on Steam lobbies on the main menu", back.Ok, detail);
                else if (!back.Ok)
                {
                    result.Detail = "client rejoin: back on Steam lobbies on the main menu: " + detail;
                    yield break;
                }
                ConsoleFeature.RunTyped($"connect {role.NetHostIp.Value}:{role.NetPort.Value} {role.SaveSlot.Value}");
            }
            else
            {
                try { DirectIp.Enter(false, role.SaveSlot.Value, role.NetHostIp.Value, role.NetPort.Value); }
                catch (Exception e)
                {
                    if (!quiet) Check("client rejoin: joining starts", false, e.ToString());
                    else result.Detail = "client rejoin: joining starts: " + e;
                    yield break;
                }
            }
            result.Ok = true;
        }

        /// <summary>
        /// On a client the host threw out (a kick, a ban): waits for the main menu and starts joining the same host again, the way
        /// this run joined (EOS by its invite code, direct IP, or the connect command). Ok means the join started, not that it
        /// worked: a banned client is refused after this, so wait for the world or the game's message yourself. Call it inside a
        /// <see cref="ClientStep(string, string, Action{string})"/> and return only once back in: the kit fails a client that isn't
        /// connected between steps. Close the game's "kicked" screen first. Starting can take minutes (the menu 120 s, the save
        /// list 60 s, the EOS search 180 s), so give the step a limit that fits. Logs no checks; Detail says why it didn't
        /// start. (0.7.0)
        /// </summary>
        protected IEnumerator JoinHostAgain(Outcome result = null)
        {
            var r = new Outcome();
            if (!IsNetClient) r.Detail = "joining again needs the client role";
            else
            {
                var menu = new Outcome();
                yield return Until(() => OnMainMenu, 120f, menu);
                if (!menu.Ok) r.Detail = "not on the main menu in 120 s";
                else
                {
                    yield return Until(GameReady.SaveListKnown, 60f);
                    yield return StartJoinAgain(true, r);
                }
            }
            if (result != null) { result.Ok = r.Ok; result.Detail = r.Detail; }
        }

        /// <summary>Host: sends a step (guid "" = the kit's own) and waits for the answer.</summary>
        private IEnumerator Ask(string guid, string name, string arg, int player, float timeout, Action whileWaiting, Answer answer, float clientLimit = -1f)
        {
            if (_partnerLostReason != null) { answer.Error = _partnerLostReason; yield break; }
            var peer = RemotePlayer?.Peer ?? _netPeer;
            if (peer != null) _netPeer = peer;
            if (peer == null || RemotePlayer == null) { answer.Error = "the client is gone"; NoteUnanswered(name, answer.Error); yield break; }
            int seq = ++_seq;
            byte[] go = Frame(KGo, w => { w.Write(seq); w.Write(guid ?? ""); w.Write(name ?? ""); w.Write(arg ?? ""); w.Write(player); w.Write(clientLimit); });
            if (go.Length > ModChannel.MaxPayload) { answer.Error = $"the step doesn't fit one message ({go.Length} bytes)"; yield break; }
            NetSendTo(peer, go);
            float t0 = Time.realtimeSinceStartup;
            string key = seq.ToString();
            while (!_done.ContainsKey(key) && Time.realtimeSinceStartup - t0 < timeout) { whileWaiting?.Invoke(); yield return null; }
            if (!_done.TryGetValue(key, out var d)) { answer.Error = $"nothing in {timeout:F0} s"; NoteUnanswered(name, answer.Error); yield break; }
            _done.Remove(key);
            _consecutiveUnanswered = 0;
            answer.Ok = d.ok; answer.Detail = d.detail; answer.Data = d.data;
        }

        private static void NoteUnanswered(string name, string err)
        {
            if (name == KitRejoin) return;
            _consecutiveUnanswered++;
            if (_consecutiveUnanswered >= 2 && _partnerLostReason == null)
            {
                _partnerLostReason = $"the client stopped answering ({_consecutiveUnanswered} unanswered steps; last '{name}': {err})";
                Check("host: the client keeps answering steps", false, _partnerLostReason);
            }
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
                        if (IsNetClient)
                        {
                            var go = new Go { Seq = r.ReadInt32(), Guid = r.ReadString(), Name = r.ReadString(), Arg = r.ReadString(), Player = r.ReadInt32(), Limit = -1f };
                            if (r.BaseStream.Position < r.BaseStream.Length) go.Limit = r.ReadSingle();
                            _goes.Enqueue(go);
                        }
                        break;
                    case KDone:
                        if (IsNetHost)
                        {
                            int seq = r.ReadInt32(); bool ok = r.ReadBoolean(); string detail = r.ReadString();
                            string data = r.BaseStream.Position < r.BaseStream.Length && r.ReadBoolean() ? r.ReadString() : null;
                            _done[seq.ToString()] = (ok, detail, data);
                        }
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

        private readonly bool _ignoreSelfTest;

        /// <summary>Starts collecting.</summary>
        public LogCapture() { BepInEx.Logging.Logger.Listeners.Add(this); _open = true; }

        /// <summary>Starts collecting; with <paramref name="ignoreSelfTest"/>, leaves out the self-tests' own "[selftest] " lines.</summary>
        public LogCapture(bool ignoreSelfTest) : this() { _ignoreSelfTest = ignoreSelfTest; }

        /// <summary>Every level (BepInEx 6's member; unused on BepInEx 5).</summary>
        public LogLevel LogLevelFilter => LogLevel.All;

        /// <summary>Called by BepInEx for each line.</summary>
        public void LogEvent(object sender, LogEventArgs e)
        {
            if (_ignoreSelfTest && e.Data is string d && d.StartsWith(SelfTestPlugin.Prefix, StringComparison.Ordinal)) return;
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

    /// <summary>Moving one of this machine's characters: the game's public calls, each in its own method.</summary>
    internal static class GameMove
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Seated(PlayerController pc)
        {
            var inter = pc ? pc.GetPlayerControllerInteractor() : null;
            return inter && inter.GetEnteredAction() != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LeaveSeat(PlayerController pc) => pc.GetPlayerControllerInteractor()?.ForceRequestExit();

        private static MethodInfo noDelay;
        private static bool noDelayLooked;

        /// <summary>The game's skip of the loading pause after a far move (1.0 and later; a public method looked up by name, so 0.9 runs too).</summary>
        internal static void NoLoadingDelay()
        {
            try
            {
                if (!noDelayLooked) { noDelayLooked = true; noDelay = typeof(GameInstance).GetMethod("ForceNoLoadingDelay", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null); }
                var gi = UnitySingleton<GameInstance>.GetRawInstance();
                if (noDelay != null && gi) noDelay.Invoke(gi, null);
            }
            catch (Exception) { }
        }
    }

    /// <summary>ModWorld.Travel (toolkit 0.4.5) in its own method, so the kit still loads on toolkit 0.4.4.</summary>
    internal static class NetTravel
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Start(WorldKind to)
        {
#if TOOLKIT_044_CHECK
            return "NotAvailable (built for toolkit 0.4.4)";
#else
            var me = Net.Players.FirstOrDefault(p => p.IsLocal && p.LocalIndex == 0);
            if (me == null) return "no local player";
            return ModWorld.Travel(me, to).ToString();
#endif
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool AnyoneInCutscene()
        {
#if TOOLKIT_044_CHECK
            return false;
#else
            return Net.Players.Any(p => p.InCutscene == true);
#endif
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
            HawkNetworkManager.HawkNetworkManagerType = GameTypes.Of(typeof(LiteNetworkManager));
            WobblyNetworkManager.HawkNetworkManagerType = GameTypes.Of(typeof(WobblyNetworkManager));
            return null;
        }

        /// <summary>
        /// The game's RichPresenceManager casts the transport to SteamP2PNetworkManager on every connect (both exes), which
        /// throws over direct IP and stops the other connect handlers: take its handler out of the transport's onConnect.
        /// Returns the delegate now in place, so the caller skips the work until it changes.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object StripRichPresence(object last)
        {
            if (!HawkNetworkManager.InstanceExists) return null;
            var m = HawkNetworkManager.DefaultInstance;
            if (!(m is LiteNetworkManager)) return last;
            return KitGame.StripRichPresence(m, last);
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
                KitGame.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot);
            }
            else
            {
                KitGame.SetActiveSlot(s =>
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
