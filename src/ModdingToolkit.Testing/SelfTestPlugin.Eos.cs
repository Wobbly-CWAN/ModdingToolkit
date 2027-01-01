// SelfTestPlugin's network mode over Epic Online Services ([SelfTest] NetTransport = eos): the game's own transport on the
// Crossplay (EOS) exe and on Game Pass, so a Steam EOS-exe machine and a Game Pass machine can meet. The direct-IP mode
// (SelfTestPlugin.Net.cs) can't do that: those builds' transport is an EOSNetworkManager, and Game Pass has no Steam.
//
// What a player does, and what the kit does instead:
//   host    Main menu > Host (pick a slot) > the pause menu's Multiplayer page shows the invite code
//           (UIMultiplayerMenuCanvas: EOSSessionManager.InviteCode). The kit sets the session friends-only (out of
//           strangers' lobby lists; the code still finds it), hosts [SelfTest] SaveSlot online with GameInstance.Play,
//           answers the tutorial question with No when the slot asks it, reads EOSSessionManager.InviteCode and logs it in
//           the ready line: "TWOPC READY: hosting over EOS, invite code ABC234; ...". The runner reads it from there.
//   client  Main menu > Join (pick a slot) > the lobby list's "join with code" field (LobbySelectCanvas.OnJoinButtonClicked:
//           EOSNetworkManager.JoinLobbyByInviteCode(code.ToUpper())). The kit first looks the code up itself
//           (EOSSessionManager.FindSessionByInviteCode, retried while the host's session isn't found yet), refuses a
//           session this machine's own Epic user owns, then sets [SelfTest] SaveSlot active and makes the same call.
// Both sides first wait for the sign-in (Game Pass: "Press any key", then the Xbox window's "Let's go"; the EOS exe: the
// Steam ticket), the save list and the Epic user, logging "sign-in: waiting at the title screen" and "sign-in: done" (the
// runner's sign-in watcher reads those), and check that crossplay is on (the kit doesn't turn it on: on Game Pass it can
// follow the Xbox account's privacy settings).
//
// One Steam account can't make an EOS pair: the EOS exe signs in to Epic with a Steam ticket, so both machines get the same
// Epic ProductUserId, and EOS P2P addresses peers by that ID (the host would even take the client for itself). The client
// checks for it and fails with that reason.
//
// Settings ([SelfTest]): NetTransport (direct | eos), NetInviteCode (client), NetSignInSeconds (how long to wait for the
// sign-in and the Epic user, default 600). EOS-only game calls are in Mono/KitEos.Mono.cs (reflection: the kit compiles
// against the Steam exe's libraries, which have no EOSNetworkManager) and Il2Cpp/KitEos.Il2Cpp.cs (the interop).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Runtime.ExceptionServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HawkNetworking;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit.Testing
{
    public abstract partial class SelfTestPlugin
    {
        /// <summary>The words before the code in the host's ready line ("... invite code ABC234; ..."); the runner reads it.</summary>
        public const string InviteMarker = "invite code ";

        /// <summary>[SelfTest] NetTransport: "direct" (the hidden direct-IP transport from the start, default), "console" (the same
        /// transport, switched live by the toolkit's host and connect commands, toolkit 0.4.9) or "eos" (the game's EOS transport).</summary>
        protected ConfigEntry<string> NetTransport { get; private set; }
        /// <summary>[SelfTest] NetInviteCode: the host's invite code (client, EOS only).</summary>
        protected ConfigEntry<string> NetInviteCode { get; private set; }
        /// <summary>[SelfTest] NetSignInSeconds: how long an EOS run waits for the sign-in, the save list and the Epic user.</summary>
        protected ConfigEntry<int> NetSignInSeconds { get; private set; }

        /// <summary>True when this network run plays over the game's EOS transport (<c>NetTransport = eos</c>).</summary>
        protected bool NetOverEos => IsEos(RoleSource);

        /// <summary>In an EOS run: the host's invite code (on the host once it's hosting, on a client the one it joins with).</summary>
        protected static string EosInviteCode { get; private set; }

        private static bool IsEos(SelfTestPlugin t) => string.Equals(t.NetTransport?.Value?.Trim(), "eos", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this network run switches to direct IP live, through the toolkit's console commands (<c>NetTransport = console</c>).</summary>
        protected bool NetOverConsole => IsConsole(RoleSource);

        private static bool IsConsole(SelfTestPlugin t) => string.Equals(t.NetTransport?.Value?.Trim(), "console", StringComparison.OrdinalIgnoreCase);

        private static readonly Regex CodeShape = new Regex("^[A-Z0-9]{4,16}$");
        private static bool _eosTutorialAsked;
        private static EosLogEcho _eosEcho;

        private void BindEos()
        {
            NetTransport = BindConfig("SelfTest", "NetTransport", "direct",
                "Network mode: direct (the game's hidden direct-IP transport from the start; one Steam account can drive both PCs), console (the same transport, switched live on the main menu by the toolkit's host and connect commands: the Steam exe) or eos (the game's own EOS transport, joined by invite code: the Crossplay exe and Game Pass).",
                new AcceptableValueList<string>("direct", "console", "eos"));
            NetInviteCode = BindConfig("SelfTest", "NetInviteCode", "", "Network mode over EOS: the host's invite code (client only; the runner passes it).");
            NetSignInSeconds = BindConfig("SelfTest", "NetSignInSeconds", 600, "Network mode over EOS: how long to wait for the sign-in (Game Pass: the Xbox account), the save list and the Epic user (seconds).",
                new AcceptableValueRange<int>(30, 3600));
        }

        // ================================================================== before the world

        /// <summary>
        /// The EOS run's first checks, from the main menu: the transport is EOS-based, the machine is signed in (the save list
        /// and the Epic user are there) and crossplay is on. <paramref name="result"/> is ok when every check passed.
        /// </summary>
        private IEnumerator EosReady(Outcome result)
        {
            result.Ok = false;
            if (_eosEcho == null) { _eosEcho = new EosLogEcho(); StartCoroutine(_eosEcho.Flush()); }
            int limit = NetSignInSeconds.Value;
            float t0 = Time.realtimeSinceStartup, lastNote = -100f;
            string state = null;
            bool ok = false, notEos = false;
            while (Time.realtimeSinceStartup - t0 < limit)
            {
                string now;
                try
                {
                    // the transport exists from the main menu on; Game Pass may only make it after the sign-in
                    notEos = HawkNetworkManager.InstanceExists && !KitEos.IsEosManager();
                    now = notEos ? null
                        : KitPrompts.SignInShowing() ? "waiting at the title screen (Game Pass: press a key, then the Xbox window's Let's go)"
                        : KitPrompts.LoadingSaveData() ? "loading the save data"
                        : !GameReady.SaveListKnown() ? "waiting for the save list"
                        : !HawkNetworkManager.InstanceExists ? "waiting for the game's transport"
                        : !KitEos.UserConnected() ? "waiting for the Epic user to connect"
                        : null;
                }
                catch (Exception e) { now = "the sign-in state can't be read: " + e.GetType().Name + ": " + e.Message; }
                if (now == null) { ok = !notEos; break; }
                if (now != state || Time.realtimeSinceStartup - lastNote > 30f)
                {
                    Info($"sign-in: {now} ({Time.realtimeSinceStartup - t0:F0} s)");
                    state = now; lastNote = Time.realtimeSinceStartup;
                }
                yield return Wait(0.5f);
            }
            if (notEos)
            {
                Check("EOS: the game's transport is EOS-based (the Crossplay exe or Game Pass)", false,
                    $"{KitEos.ManagerName()}; game {GameInfo.Flavour} (the Steam exe has no EOS transport: run Wobbly Life_EOS.exe)");
                yield break;
            }
            Check("EOS: the game's transport is EOS-based (the Crossplay exe or Game Pass)", KitEos.IsEosManager(), KitEos.ManagerName());
            string user = $"'{KitEos.UserName()}' {KitEos.UserId()}";
            Check("EOS: signed in, the save list loaded and the Epic user connected", ok,
                ok ? $"{Time.realtimeSinceStartup - t0:F0} s; Epic user {user}" : $"not in {limit} s; last state: {state}");
            if (!ok) yield break;
            Info($"sign-in: done (Epic user {user})");

            bool optionOn = KitEos.CrossplayOption(), managerOn = KitEos.Crossplay();
            Check("EOS: crossplay is on (the Steam and Game Pass editions only meet with it)", optionOn && managerOn,
                $"options {optionOn}, transport {managerOn}" + (optionOn && managerOn ? "" : ": turn Cross-play on in the game's options (on Game Pass the Xbox privacy setting may hold it off)"));
            if (!(optionOn && managerOn)) yield break;

            // both roles: a host makes a Steam lobby on the Crossplay exe, and so does a client joining a Game Pass host
            string closed = KitLobby.Close();
            Check("EOS: the Steam lobby is made friends-only from the start", closed == null, closed ?? "");
            if (closed != null) yield break;
            result.Ok = true;
        }

        // ================================================================== a test that hosts over Steam by itself

        /// <summary>How many Steam lobbies the kit has made friends-only at creation in this process.</summary>
        protected static int FriendsOnlyLobbies => KitLobby.Closed;

        /// <summary>
        /// Call before hosting over Steam lobbies outside the kit's network mode: the next lobby is friends-only from its
        /// creation, and the saved option and the manager say so too (<see cref="Finish"/> puts the option back). Null when
        /// ready, else why not, and then nothing may be hosted.
        /// </summary>
        protected static string PrepareFriendsOnlyHost()
        {
            string closed = KitLobby.Close();
            if (closed != null) return closed;
            try { KitPrompts.HostFriendsOnly(); }
            catch (Exception e) { return e.GetBaseException().Message; }
            bool? option = KitPrompts.FriendsOnlyOption(), manager = KitPrompts.ManagerFriendsOnly();
            return option == true && manager == true ? null
                : $"friends-only isn't set: option {option?.ToString() ?? "unreadable"}, manager {(manager == null ? "unreadable" : manager.Value ? "FriendsOnly" : "not FriendsOnly")}";
        }

        // ================================================================== hosting with only the option set

        private static bool _hostGuarded, _hostRefused;

        /// <summary>True once the guard of <see cref="PrepareOptionOnlyHost"/> has refused to host.</summary>
        protected static bool OptionOnlyHostRefused => _hostRefused;

        /// <summary>
        /// The situation the game's friends-only bug needs: the saved option says friends-only, the manager still says public.
        /// Arms a guard on the transport's HostServer first, which hosts nothing unless the manager says FriendsOnly by then,
        /// so nothing is ever hosted openly. Null when ready, else why not, and then nothing may be hosted.
        /// </summary>
        protected static string PrepareOptionOnlyHost()
        {
            string closed = KitLobby.Close();
            if (closed != null) return closed;
            _hostRefused = false;
            try
            {
                KitPrompts.OptionOnlyFriends();
                if (!_hostGuarded)
                {
                    var target = KitLobby.HostServerTarget();
                    if (target == null) return "the transport's HostServer(int) isn't there";
                    // Last: after the toolkit's own prefix on the same method.
#pragma warning disable CWAN002
                    new Harmony("cwan.moddingtoolkit.testing.hostguard").Patch(target,
                        prefix: new HarmonyMethod(typeof(SelfTestPlugin), nameof(HostGuard)) { priority = Priority.Last });
#pragma warning restore CWAN002
                    _hostGuarded = true;
                }
            }
            catch (Exception e) { return e.GetBaseException().Message; }
            return null;
        }

        private static bool HostGuard()
        {
            bool closed = false;
            try { closed = KitPrompts.ManagerFriendsOnly() == true; }
            catch (Exception) { }
            if (!closed) _hostRefused = true;
            return closed;
        }

        /// <summary>
        /// A host over EOS by itself, friends-only. With <paramref name="optionOnly"/> only the saved option is set, so the
        /// lobby is friends-only from its first moment only if the toolkit's fix (or another mod) makes it so.
        /// </summary>
        protected IEnumerator HostEosAlone(bool optionOnly, Outcome result)
        {
            result.Ok = false;
            var ready = new Outcome();
            yield return EosReady(ready);
            if (!ready.Ok) yield break;
            yield return EosEnter(true, result, optionOnly);
        }

        // ================================================================== entering the session

        /// <summary>Host: hosts the slot online over EOS and reads the invite code. Client: joins with [SelfTest] NetInviteCode.</summary>
        private IEnumerator EosEnter(bool host, Outcome result, bool optionOnly = false)
        {
            result.Ok = false;
            int slot = SaveSlot.Value;
            if (host)
            {
                Info($"hosting save slot {slot} online over EOS, friends-only (out of strangers' lobby lists; the invite code still finds it)");
                try
                {
                    if (optionOnly)
                    {
                        string why = PrepareOptionOnlyHost();
                        if (why != null) { Check("host: hosting starts", false, why); yield break; }
                    }
                    else
                    {
                        bool was = KitPrompts.HostFriendsOnly();
                        Info($"the saved friends-only option was {was}; True for this run");
                    }
                    KitGame.SetActiveSlot(s =>
                    {
                        var game = UnitySingleton<GameInstance>.Instance;
                        _eosTutorialAsked = !game.IsTutorialCompleted();   // Play asks "do you want the tutorial?" first
                        game.Play(true, LoadScene.WobblyIsland, WobblyNetworkFilter.Game);
                    }, slot);
                }
                catch (Exception e) { Check("host: hosting starts", false, e.ToString()); yield break; }
            }
            else
            {
                var started = new Outcome();
                yield return EosStartJoin(slot, started);
                if (!started.Ok) yield break;
            }
            var o = new Outcome();
            yield return EosUntilInWorld(host ? 300f : 420f, host, o);
            if (optionOnly && _hostRefused)
            {
                Check("host: the lobby is friends-only when the game starts hosting", false, "the manager still said public, so nothing was hosted");
                yield break;
            }
            Check(host ? "host: the island and a local character load, online over EOS" : "client: joins the host by invite code and the island and a local character load",
                o.Ok, o.Detail ?? $"{o.Seconds:F0} s");
            if (!o.Ok) yield break;
            Info($"Steam lobbies made friends-only at creation: {KitLobby.Closed}");
            if (host)
            {
                string code = null;
                var c = new Outcome();
                yield return Until(() => !string.IsNullOrEmpty(code = KitEos.InviteCode()), 60f, c);
                bool shaped = code != null && CodeShape.IsMatch(code);
                Check("host: the EOS session has an invite code (EOSSessionManager.InviteCode)", c.Ok && shaped, c.Ok ? code : "none after 60 s");
                if (!(c.Ok && shaped)) yield break;
                EosInviteCode = code;   // read once: a session search on this machine (the lobby list) would overwrite it
                Info($"host: Epic user {KitEos.UserId()}, transport {KitEos.ManagerName()}");
                var p = new Outcome();
                yield return EosHostPrivacy(code, true, p);
                if (!p.Ok) yield break;
            }
            else Info($"client: in the host's session; host Epic user {KitEos.HostUserId()}, own {KitEos.UserId()}");
            result.Ok = true;
        }

        /// <summary>
        /// Host: <see cref="EosHostPrivacyGate"/>, leaving the session first if anything in it throws. The exception then
        /// goes on to the section, which fails the run with it.
        /// </summary>
        private IEnumerator EosHostPrivacy(string code, bool lookup, Outcome result)
        {
            // Driven by hand: C# has no yield inside a try with a catch, and the gate's waits are nested enumerators.
            var gate = new Stack<IEnumerator>();
            gate.Push(EosHostPrivacyGate(code, lookup, result));
            ExceptionDispatchInfo thrown = null;
            while (gate.Count > 0)
            {
                var top = gate.Peek();
                bool more;
                try { more = top.MoveNext(); }
                catch (Exception e) { thrown = ExceptionDispatchInfo.Capture(e); break; }
                if (!more) { gate.Pop(); continue; }
                if (top.Current is IEnumerator nested) { gate.Push(nested); continue; }
                yield return top.Current;
            }
            if (thrown == null) yield break;
            result.Ok = false;
            Info("host: leaving the session now: the privacy check threw, so the invite code isn't handed out");
            yield return EosLeaveUnsafeSession();
            thrown.Throw();
        }

        /// <summary>
        /// Host: is the lobby friends-only, read after the game re-applied its saved option? The option, the manager and the
        /// game's last PublicType line must agree; with <paramref name="lookup"/> the host also looks its own invite code up in
        /// EOS (a False answer is asked again once after 5 s, as the attribute update is asynchronous; once EOS has said
        /// Public, only a FriendsOnly answer clears it). Logs the result; a FAIL row only when it fails, or when
        /// <paramref name="lookup"/> is set (the one PASS row of the run). On a fail the host leaves the session.
        /// </summary>
        private IEnumerator EosHostPrivacyGate(string code, bool lookup, Outcome result)
        {
            result.Ok = false;
            var state = KitPrivacy.Lookup.NotRun;
            string note = "not asked";
            if (lookup)
            {
                int publicAnswers = 0;
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 60f)
                {
                    var look = new EosSessionLookup();
                    string notStarted;
                    try { notStarted = KitEos.FindByCode(code, KitEos.Crossplay(), look); }
                    catch (Exception e) { notStarted = e.GetType().Name + ": " + e.Message; }
                    if (notStarted != null) { note = "can't run here: " + notStarted; break; }
                    yield return Until(() => look.Done, 30f);
                    bool retry = false, last = false;
                    string miss = null;
                    if (!look.Done) { miss = "no answer in 30 s"; retry = true; }
                    else if (!look.Success || look.Count == 0) { miss = "own session not found (EOS may not list a host its own session)"; retry = true; }
                    else if (look.HasDetails && look.SessionId == null) { miss = "the search skipped its entry (full, or crossplay)"; retry = true; }
                    else if (!look.HasDetails) { miss = "details not readable"; last = true; }
                    else if (look.Owner != null && KitEos.UserId().Length > 0 && !string.Equals(look.Owner, KitEos.UserId(), StringComparison.OrdinalIgnoreCase))
                    { miss = "a session of another owner has this code"; last = true; }
                    else if (look.FriendsOnly) { state = KitPrivacy.Lookup.FriendsOnly; note = look.Describe(); last = true; }
                    else
                    {
                        publicAnswers++;
                        state = KitPrivacy.Lookup.Public;
                        note = look.Describe();
                        if (publicAnswers >= 2) last = true; else retry = true;
                    }
                    if (miss != null)
                    {
                        // a miss never downgrades a Public answer
                        if (publicAnswers == 0) { state = KitPrivacy.Lookup.NotFound; note = miss; }
                        else note += "; then " + miss;
                    }
                    if (last) break;
                    if (retry) yield return Wait(5f);
                }
                // The search rewrote EOSSessionManager.InviteCode with the same code; EosInviteCode was read before it.
            }
            // read after the lookup, so the final values count
            bool? opt = KitPrompts.FriendsOnlyOption(), man = KitPrompts.ManagerFriendsOnly();
            string logged = EosLogEcho.LastPublicType;
            string why = KitPrivacy.HostRefusal(opt, man, logged, state);
            string Show(bool? v) => v == null ? "unreadable" : v.Value ? "True" : "False";
            string detail = $"option {Show(opt)}, manager {(man == null ? "unreadable" : man.Value ? "FriendsOnly" : "not FriendsOnly")}, "
                + $"last logged {logged ?? "none"}, EOS self-lookup {state}: {note}";
            const string row = "host: the lobby is friends-only (the saved option, the manager, the game's log, EOS)";
            if (why == null)
            {
                if (lookup) Check(row, true, detail);
                else Info("host: still friends-only before the ready line: " + detail);
                result.Ok = true;
                yield break;
            }
            Check(row, false, why + "; " + detail);
            Info("host: leaving the session now: it isn't friends-only, so the invite code isn't handed out");
            yield return EosLeaveUnsafeSession();
        }

        /// <summary>Host: leaves a session that must not stay up; quits the game, Auto or not, when the menu doesn't come.</summary>
        private IEnumerator EosLeaveUnsafeSession()
        {
            EosInviteCode = null;
            try { GameReady.LeaveToMenu(); }
            catch (Exception e) { L.LogWarning($"{Prefix}leaving the session failed: {e.Message}"); }
            var back = new Outcome();
            yield return Until(() => OnMainMenu, 120f, back);
            Check("host: left the session after the privacy check failed", back.Ok, $"{back.Seconds:F0} s");
            if (!back.Ok) Application.Quit();
        }

        /// <summary>
        /// Client: looks the code up (retrying while the host's session isn't found yet), refuses a session of this machine's
        /// own Epic user, then sets the slot active and joins by code as the lobby list's join button does.
        /// </summary>
        private IEnumerator EosStartJoin(int slot, Outcome result, bool quiet = false)
        {
            result.Ok = false;
            void Say(string what, bool ok, string detail)
            {
                if (!quiet) Check(what, ok, detail);
                else if (!ok) result.Detail = what + ": " + detail;
            }
            string raw = RoleSource.NetInviteCode?.Value ?? "", code = raw.Trim().ToUpperInvariant();
            if (!CodeShape.IsMatch(code)) { Say("client: an invite code to join with ([SelfTest] NetInviteCode)", false, $"'{raw}'"); yield break; }
            EosInviteCode = code;
            bool cross = KitEos.Crossplay();
            float t0 = Time.realtimeSinceStartup;
            EosSessionLookup found = null;
            string lastWhy = null;
            int tries = 0;
            while (Time.realtimeSinceStartup - t0 < 180f)
            {
                tries++;
                var look = new EosSessionLookup();
                string notStarted;
                try { notStarted = KitEos.FindByCode(code, cross, look); }
                catch (Exception e) { notStarted = e.GetType().Name + ": " + e.Message; }
                if (notStarted != null) { Info($"EOS: the kit's own lookup can't run here ({notStarted}); joining without it (the host checked its lobby is friends-only)"); break; }
                yield return Until(() => look.Done, 30f);
                if (look.Done && look.Count > 0 && (!look.HasDetails || look.SessionId != null)) { found = look; break; }
                lastWhy = !look.Done ? "no answer in 30 s" : !look.Success ? "the search failed"
                    : look.Count == 0 ? "no session has that code (yet)"
                    : "a session has the code but the search skipped it (full, or the host's crossplay is off)";
                if (tries == 1 || tries % 6 == 0) Info($"EOS: invite code {code}: {lastWhy}; looking again every 5 s");
                yield return Wait(5f);
            }
            if (found == null && lastWhy != null)
            {
                Say("client: the host's session is found by its invite code", false, $"{code}: {lastWhy} after {Time.realtimeSinceStartup - t0:F0} s ({tries} searches)");
                yield break;
            }
            if (found != null)
            {
                Say("client: the host's session is found by its invite code", true, $"{code} after {Time.realtimeSinceStartup - t0:F0} s; {found.Describe()}");
                string me = KitEos.UserId();
                if (found.Owner != null && me.Length > 0 && string.Equals(found.Owner, me, StringComparison.OrdinalIgnoreCase))
                {
                    Say("client: the host is another Epic user than this machine's", false,
                        $"both are {me}: one Steam account signs both machines in to the same Epic user, and EOS can't connect a user to itself; use two accounts (a Steam and an Xbox one, or two Steam ones)");
                    yield break;
                }
                string refuse = KitPrivacy.ClientRefusal(true, found.HasDetails, found.FriendsOnly);
                if (refuse != null)
                {
                    Say("client: the host's lobby is friends-only", false, refuse + "; " + found.Describe());
                    yield break;
                }
            }
            Info($"joining with invite code {code}, save slot {slot}");
            try { KitGame.SetActiveSlot(s => KitEos.JoinByCode(code), slot); }
            catch (Exception e) { Say("client: joining by invite code starts", false, e.ToString()); yield break; }
            result.Ok = true;
        }

        /// <summary>
        /// Waits for the island and a local character. While the main menu is still up, the game's questions and errors show as
        /// its generic prompt: the tutorial question on a fresh slot is answered No (host), anything else ends the wait with
        /// the prompt's text as the reason ("You are offline on Steam", "Lobby not found").
        /// </summary>
        private IEnumerator EosUntilInWorld(float timeout, bool host, Outcome result)
        {
            float t0 = Time.realtimeSinceStartup;
            bool answeredTutorial = false;
            var watch = new TutorialWatch();
            bool pressedIntro = false;
            float lastPress = -10f;
            while (Time.realtimeSinceStartup - t0 < timeout)
            {
                if ((IslandLoaded || (!host && InEmptyWorld)) && GameReady.LocalCharacter(0) != null) { result.Ok = true; break; }
                if (host && IslandLoaded && Time.realtimeSinceStartup - lastPress >= 1f)
                {
                    lastPress = Time.realtimeSinceStartup;
                    int n = 0;
                    try { n = GameReady.PressContinue(); }
                    catch (Exception e) { L.LogWarning($"{Prefix}pressing continue before the character spawned failed: {e.Message}"); }
                    if (n > 0)
                    {
                        if (!pressedIntro) Info($"the world shows {n} mission page(s)/dialog(s) before the character spawns (a new world's intro): pressed continue, as a player would");
                        pressedIntro = true;
                        yield return Wait(1f);
                        continue;
                    }
                }
                string text = null; int buttons = 0;
                try { if (OnMainMenu && KitPrompts.GenericShowing()) { text = KitPrompts.GenericText(); buttons = KitPrompts.GenericButtons(); } }
                catch (Exception e) { L.LogWarning($"{Prefix}reading the game's prompt failed: {e.Message}"); }
                watch.Look(OnMainMenu);
                if (text != null)
                {
                    if (host && !answeredTutorial && buttons == 2 && (_eosTutorialAsked || text.IndexOf("tutorial", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        answeredTutorial = true;
                        watch.Asked = true;
                        yield return AnswerTutorialNo(text, ", as a player who skips it");
                        yield return Wait(1f);
                        continue;
                    }
                    yield return Wait(0.5f);
                    result.Detail = $"the game showed '{text}' after {Time.realtimeSinceStartup - t0:F0} s";
                    break;
                }
                yield return Wait(0.25f);
            }
            result.Seconds = Time.realtimeSinceStartup - t0;
            if (!result.Ok && result.Detail == null) result.Detail = $"not in {timeout:F0} s (on the main menu: {OnMainMenu}; transport {KitEos.ManagerName()})";
            if (!result.Ok) yield break;
            yield return Until(() => DocksLoaded, 30f);
            yield return Wait(10f);
            yield return SkipDialogs();
            NetCheckRole(host);
        }

        /// <summary>The ready line's words after <see cref="ReadyLine"/> for this transport.</summary>
        private string NetReadyDetail() => NetOverEos ? $"hosting over EOS, {InviteMarker}{EosInviteCode}" : $"hosting on UDP {NetPort.Value}";

        /// <summary>The end of a network run: the EOS log echo stops and the friends-only option goes back.</summary>
        private static void NetRestore()
        {
            try { _eosEcho?.Dispose(); } catch (Exception) { }
            try { string r = KitPrompts.RestoreFriendsOnly(); if (r != null) Info(r); }
            catch (Exception e) { L.LogWarning($"{Prefix}putting the friends-only option back failed: {e.Message}"); }
        }

        /// <summary>
        /// The game's own log lines about EOS, sessions, lobbies and sign-in, copied into the BepInEx log with the kit's prefix
        /// (BepInEx doesn't write Unity's lines to LogOutput.log): the reason a host never got online is then in the run's
        /// log. Lines queue here and are written from a coroutine, never from inside the logger.
        /// </summary>
        private sealed class EosLogEcho : ILogListener
        {
            private static readonly Regex Wanted = new Regex(@"EOS|Epic|Session|Lobby|P2P|STEAM|Steam|offline|connect|invite|Xbox|XUser|privilege|crossplay|Failed|Hosting|Joining|kicked|PublicType|Server Created|SERVER: Created",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private readonly Queue<string> _lines = new Queue<string>();
            private bool _open = true;
            private int _count;

            /// <summary>The value in the game's last "PublicType changed:" line (null: none seen).</summary>
            internal static volatile string LastPublicType;

            public EosLogEcho() { BepInEx.Logging.Logger.Listeners.Add(this); }

            public LogLevel LogLevelFilter => LogLevel.All;

            public void LogEvent(object sender, LogEventArgs e)
            {
                string src = (sender as ILogSource)?.SourceName ?? "";
                if (!src.StartsWith("Unity", StringComparison.Ordinal)) return;
                string text = e.Data?.ToString() ?? "";
                // before the filter and the line cap, which the gate must not depend on
                const string pt = "PublicType changed: ";
                int at = text.IndexOf(pt, StringComparison.Ordinal);
                if (at >= 0)
                {
                    var words = text.Substring(at + pt.Length).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length > 0) LastPublicType = words[0];
                }
                if (text.Length == 0 || !Wanted.IsMatch(text)) return;
                lock (_lines) { if (_count++ < 400) _lines.Enqueue(text.Length > 400 ? text.Substring(0, 400) + "..." : text); }
            }

            public IEnumerator Flush()
            {
                while (_open)
                {
                    List<string> now;
                    lock (_lines) { now = _lines.ToList(); _lines.Clear(); }
                    foreach (var l in now) Info("game: " + l.Replace('\n', ' ').Replace('\r', ' '));
                    yield return null;
                }
            }

            public void Dispose()
            {
                if (!_open) return;
                _open = false;
                BepInEx.Logging.Logger.Listeners.Remove(this);
            }
        }
    }

    /// <summary>A session lookup by invite code: filled by KitEos.FindByCode's callback.</summary>
    internal sealed class EosSessionLookup
    {
        public volatile bool Done;
        public bool Success;
        public int Count;
        /// <summary>
        /// The first session's ID; null with <see cref="HasDetails"/> when the search skipped it (the game leaves an empty
        /// entry for a full session, or one without crossplay when this side has it on).
        /// </summary>
        public string SessionId;
        /// <summary>The first session's owner (its Epic ProductUserId), or null when the details couldn't be read.</summary>
        public string Owner;
        public string Platform, Version;
        public int Players, Max;
        public bool Cross, FriendsOnly;
        public bool HasDetails;

        public string Describe() => !HasDetails ? $"{Count} session(s) (details not readable)"
            : $"session {SessionId}, owner {Owner}, platform {Platform}, crossplay {Cross}, players {Players}/{Max}, friends-only {FriendsOnly}, version {Version}";
    }

    /// <summary>
    /// The game's prompts on the main menu (the sign-in, the save loading, the generic question and error prompt) and its
    /// hosting options. Public members on every build, so one source for both editions.
    /// </summary>
    internal static class KitPrompts
    {
        private static UIPromptsCanvas Canvas() => UnitySingleton<UIPromptsCanvas>.GetRawInstance();

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SignInShowing() { var c = Canvas(); return c && c.IsShowingSignInPrompt(); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool LoadingSaveData() { var c = Canvas(); return c && c.IsShowingLoadingSaveDataPrompt(); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool GenericShowing() { var c = Canvas(); return c && c.IsShowingGeneric(); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool LoadingScreen() { var c = UnitySingleton<UILoadingCanvas>.GetRawInstance(); return c && c.IsShowingLoading(); }

        private static UIGenericPrompt Generic() { var c = Canvas(); return c ? c.GetComponentInChildren<UIGenericPrompt>(true) : null; }

        /// <summary>The generic prompt's visible texts (title, description, buttons), joined with " | ".</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string GenericText()
        {
            var g = Generic();
            if (!g) return "";
            var parts = new List<string>();
            foreach (var t in g.GetComponentsInChildren<TMPro.TMP_Text>(false))
            {
                if (!t) continue;
                string s = Regex.Replace(t.text ?? "", @"\s+", " ").Trim();
                if (s.Length > 0 && !parts.Contains(s)) parts.Add(s);
            }
            return string.Join(" | ", parts);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int GenericButtons() { var g = Generic(); return g ? g.GetComponentsInChildren<Button>(false).Length : 0; }

        /// <summary>True when the generic prompt's button <paramref name="i"/> is there and takes a player's click.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool GenericReady(int i)
        {
            var g = Generic();
            if (!g) return false;
            var bs = g.GetComponentsInChildren<Button>(false);
            return i >= 0 && i < bs.Length && Pressable(bs[i]);
        }

        /// <summary>
        /// True when a player could press the button. A new prompt's buttons stay off for 0.3 s of game time, which is longer
        /// in real time when frames are slow; onClick on one of those closes the prompt without an answer.
        /// </summary>
        internal static bool Pressable(Button b) => b && b.isActiveAndEnabled && b.IsInteractable();

        /// <summary>Clicks the generic prompt's button <paramref name="i"/> (0 is the first); false when there's no such button.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ClickGeneric(int i)
        {
            var g = Generic();
            if (!g) return false;
            var bs = g.GetComponentsInChildren<Button>(false);
            if (i < 0 || i >= bs.Length) return false;
            bs[i].onClick.Invoke();
            return true;
        }

        private static GameField<HawkNetworkManager, HawkPublicType> _publicType;

        private static SaveOptionsData Options() => SaveGameManager.Instance != null ? SaveGameManager.Instance.GetOptionsData() : null;

        /// <summary>
        /// The next hosted session is friends-only, as the game's own friends-only toggles make it: the saved option
        /// (SaveOptionsData.bOnlyFriends, which the game re-applies once the server is created) and the manager. The option's old
        /// value is remembered once and put back by RestoreFriendsOnly at the end of the run; a run outside the runners that
        /// dies first may leave the option True. Returns the value before this write. Throws when the options aren't loaded.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool HostFriendsOnly()
        {
            var o = Options() ?? throw new InvalidOperationException("no options data (SaveGameManager.GetOptionsData): can't host friends-only");
            bool was = o.bOnlyFriends;
            KitPrivacy.Remember(was);
            o.bOnlyFriends = true;
            HawkNetworkManager.DefaultInstance.SetPublicType(HawkPublicType.FriendsOnly);
            return was;
        }

        /// <summary>The saved option friends-only, the manager public. The option is put back like <see cref="HostFriendsOnly"/>'s.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void OptionOnlyFriends()
        {
            var o = Options() ?? throw new InvalidOperationException("no options data (SaveGameManager.GetOptionsData): can't host friends-only");
            KitPrivacy.Remember(o.bOnlyFriends);
            o.bOnlyFriends = true;
            HawkNetworkManager.DefaultInstance.SetPublicType(HawkPublicType.Public);
        }

        /// <summary>The saved friends-only option; null when the options aren't loaded.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool? FriendsOnlyOption() { var o = Options(); return o == null ? (bool?)null : o.bOnlyFriends; }

        /// <summary>Whether the manager's publicType is FriendsOnly; null when there's no manager or the field can't be read.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool? ManagerFriendsOnly()
        {
            if (!HawkNetworkManager.InstanceExists) return null;
            try
            {
                _publicType ??= new GameField<HawkNetworkManager, HawkPublicType>("publicType");
                return _publicType[HawkNetworkManager.DefaultInstance] == HawkPublicType.FriendsOnly;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Puts the option back as it was before HostFriendsOnly; null when there was nothing to put back, else what it did.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string RestoreFriendsOnly()
        {
            if (!KitPrivacy.TakeRestore(out bool was)) return null;
            var o = Options();
            if (o == null) return "the friends-only option wasn't put back: no options data";
            o.bOnlyFriends = was;
            return $"the friends-only option is back to {was} (a session still running stays friends-only until it ends)";
        }
    }
}
