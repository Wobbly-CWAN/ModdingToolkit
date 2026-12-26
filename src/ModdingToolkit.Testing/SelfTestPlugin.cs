// SelfTestPlugin: the shared skeleton of an in-game self-test (a BepInEx plugin that drives the game and logs PASS/FAIL).
// A mod's self-test derives from it, adds [BepInPlugin] and [BepInDependency("cwan.moddingtoolkit")], and overrides
// WorldChecks (plus MenuChecks, BeforeWorld, Restore or the whole Run when it needs to).
//
// Auto mode ([SelfTest] Auto = true, which the runner writes): on the main menu it closes the 0.9 Early Access notice,
// runs MenuChecks, loads [SelfTest] SaveSlot (solo, offline), waits for the island and a local character, settles,
// runs WorldChecks, logs the RESULT line and quits. Hands-on (Auto = false): the hands-on key (F10) runs HandsOn.
//
// Log lines, all with the "[selftest] " prefix the runners read:
//   PASS <what>[: detail]    FAIL <what>[: detail]    SKIP (<why>) <what>    --- <section> ---
//   RESULT PASS|FAIL: N passed, M failed, K skipped        (auto runs only; hands-on runs log "hands-on result: ...")
// PASS means no check failed. Skips never fail a run. The automatic run's counts include checks made before it starts
// (in Awake, or a scene handler that threw), so a failure there can't end in RESULT PASS.
//
// Split-screen: JoinLocalPlayer adds a local player without a pad (up to four), DropLocalPlayer takes one out again.
//
// Network mode ([SelfTest] NetRole = host or client): two machines, one self-test on each, or this one beside a partner that
// doesn't run it; over the game's hidden direct-IP transport (SelfTestPlugin.Net.cs) or, with NetTransport = eos, over EOS
// with the host's invite code (SelfTestPlugin.Eos.cs: the Crossplay exe and Game Pass).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit.Testing
{
    /// <summary>Base class of an in-game self-test plugin. See the file header for the flow and the log format.</summary>
    public abstract partial class SelfTestPlugin : ToolkitMod
    {
        /// <summary>The log line prefix the runners read.</summary>
        public const string Prefix = "[selftest] ";

        /// <summary>The running self-test's logger.</summary>
        protected static ManualLogSource L { get; private set; }

        private static SelfTestPlugin _current;
        private static int _pass, _fail, _skip, _shot;
        private static string _shotDir;

        /// <summary>[SelfTest] Auto: run everything by itself from the main menu, then quit.</summary>
        protected ConfigEntry<bool> Auto { get; }
        /// <summary>[SelfTest] QuitWhenDone: quit the game after an automatic run.</summary>
        protected ConfigEntry<bool> QuitWhenDone { get; }
        /// <summary>[SelfTest] SaveSlot: the save slot the automatic run loads (1 to 5).</summary>
        protected ConfigEntry<int> SaveSlot { get; }

        /// <summary>The key that runs <see cref="HandsOn"/> when Auto is off.</summary>
        protected virtual KeyCode HandsOnKey => KeyCode.F10;
        /// <summary>Seconds to wait after the island and a local character are in, for chunks and the game's own startup.</summary>
        protected virtual float SettleSeconds => 15f;
        /// <summary>The default time limit of one <see cref="Guard"/> section.</summary>
        protected virtual float SectionLimit => 300f;
        /// <summary>
        /// The time limit of the whole of <see cref="MenuChecks"/>, <see cref="WorldChecks"/> or <see cref="HandsOn"/>. Every
        /// section inside stops when this does, whatever its own limit, so keep it above their sum.
        /// </summary>
        protected virtual float WorldLimit => 1800f;

        /// <summary>True between the island scene loading and the next main menu.</summary>
        protected bool IslandLoaded { get; private set; }
        /// <summary>True once WobblyIsland_Docks has loaded in the current world.</summary>
        protected bool DocksLoaded { get; private set; }
        /// <summary>True while the main menu scene is the active one.</summary>
        protected bool OnMainMenu { get; private set; }
        /// <summary>True while an automatic or hands-on run is going.</summary>
        protected bool Running { get; private set; }

        private bool _started, _keyWatch, _refused, _finished;

        /// <summary>Binds the [SelfTest] entries. Derived classes keep their own Awake for registration.</summary>
        protected SelfTestPlugin()
        {
            Auto = BindConfig("SelfTest", "Auto", false, "Run every check by itself from the main menu, then quit. Loads a save slot and changes it: use a copy.");
            QuitWhenDone = BindConfig("SelfTest", "QuitWhenDone", true, "Quit the game after the automatic run.");
            SaveSlot = BindConfig("SelfTest", "SaveSlot", 5, "Save slot the automatic run loads (1-5).", new AcceptableValueRange<int>(1, 5));
            BindNet();
            bool drives = Auto.Value && NetMode;
            if (_current != null)
            {
                // Several self-tests in one game: the one with Auto on drives, the others (Auto off) are guests. In network mode
                // it runs their network cases; offline it can run a guest's sections itself. Two with Auto on, or none: only
                // the first one runs.
                if (_current.Auto.Value && !Auto.Value) { BecomeGuest(this, _current); return; }
                if (Auto.Value && !_current.Auto.Value) BecomeGuest(_current, this);
                else
                {
                    _refused = true;
                    Log.LogError($"{Prefix}two self-tests are installed ({_current.GetType().Name} and {GetType().Name}); only the first one runs");
                    return;
                }
            }
            _current = this;
            L = Log;
            _shotDir = Path.Combine(Paths.GameRootPath, GetType().Assembly.GetName().Name + "-shots");
            // As early as possible: the game's network singletons read their transport type the first time they're touched.
            // Over EOS the game's own transport stays.
            // Over the console commands the game starts on Steam and the toolkit switches it live.
            if (drives && !IsEos(this) && !IsConsole(this)) SwitchToDirectIp();
        }

        // ================================================================== hooks

        /// <summary>Checks on the main menu, before a world loads. The Early Access notice is already closed.</summary>
        protected virtual IEnumerator MenuChecks() { yield break; }

        /// <summary>Called after the save list is known and before the slot loads: prepare the slot's files here.</summary>
        protected virtual void BeforeWorld() { }

        /// <summary>The checks to run once the world is in and settled.</summary>
        protected abstract IEnumerator WorldChecks();

        /// <summary>Put the mod's settings back before the RESULT line, so a rerun starts the same. Exceptions are logged.</summary>
        protected virtual void Restore() { }

        /// <summary>What the hands-on key runs. Defaults to <see cref="WorldChecks"/> where you stand.</summary>
        protected virtual IEnumerator HandsOn() => WorldChecks();

        /// <summary>Scene events for the derived class. The base tracks the main menu, island and docks itself.</summary>
        protected virtual void SceneLoaded(Scene scene, LoadSceneMode mode) { }

        /// <summary>
        /// The automatic run. Override it to change the order (several worlds, modes); the pieces it uses
        /// (<see cref="EnterWorld"/>, <see cref="Guard"/>, <see cref="Finish"/>) are all available.
        /// </summary>
        protected virtual IEnumerator Run()
        {
            if (NetMode) { yield return NetRun(); yield break; }
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            var signIn = new Outcome();
            yield return WaitForSignIn(signIn);
            if (!signIn.Ok) { Finish(); yield break; }
            yield return WaitForSaveList(SaveListSeconds);
            yield return Section("main menu", MenuChecks(), WorldLimit, false);
            var world = new Outcome();
            yield return EnterWorld(SaveSlot.Value, world, BeforeWorld);
            if (!world.Ok) { Finish(); yield break; }
            yield return Section("world", WorldChecks(), WorldLimit, false);
            Finish();
        }

        // ================================================================== flow

        /// <inheritdoc />
        protected sealed override void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (_refused) return;
            bool chunk = scene.name.Contains("_") && scene.name.Contains(",");   // map chunk scenes
            if (!chunk && !_guest) L.LogInfo($"{Prefix}scene '{scene.name}' mode {mode} t={Time.realtimeSinceStartup:F1}");
            if (scene.name == "MainMenu") { OnMainMenu = true; IslandLoaded = DocksLoaded = false; }
            else if (mode == LoadSceneMode.Single) OnMainMenu = false;
            if (scene.name == "WobblyIsland") IslandLoaded = true;
            if (scene.name == "WobblyIsland_Docks") DocksLoaded = true;
            try { SceneLoaded(scene, mode); }
            catch (Exception e) { Check($"scene handler for '{scene.name}' runs without exceptions", false, e.ToString()); }
            if (_guest) return;   // the driver runs the guest's cases
            if (!_keyWatch)
            {
                _keyWatch = true;
                StartCoroutine(WatchKey());
                if (NetMode && Auto.Value && !NetOverEos && !NetOverConsole) StartCoroutine(KeepRichPresenceOff());   // the toolkit's own patch covers it over console
            }
            if (scene.name == "MainMenu" && !_started && Auto.Value)
            {
                _started = true;
                L.LogInfo($"{Prefix}automatic run: game {GameInfo.Version} ({GameInfo.Flavour}), slot {SaveSlot.Value}");
                StartCoroutine(Top(Run()));
            }
        }

        private IEnumerator Top(IEnumerator run)
        {
            // No ResetCounts here: checks made before the run (registration in Awake, a scene handler) count in its RESULT.
            Running = true;
            yield return Section("run", run, float.MaxValue, false);
            if (!_finished) Finish();   // the run threw, or ended without calling Finish
            Running = false;
        }

        private IEnumerator WatchKey()
        {
            while (true)
            {
                if (!Auto.Value && !Running && Input.GetKeyDown(HandsOnKey))
                {
                    Running = true;
                    ResetCounts();
                    yield return Section("hands-on", HandsOn(), WorldLimit, false);
                    L.LogInfo($"{Prefix}hands-on result: {_pass} passed, {_fail} failed, {_skip} skipped");
                    Running = false;
                }
                yield return null;
            }
        }

        private static void ResetCounts() { _pass = _fail = _skip = 0; }

        /// <summary>Puts the settings back (<see cref="Restore"/>), logs the RESULT line and, in auto mode, quits.</summary>
        protected void Finish()
        {
            if (_finished) return;
            _finished = true;
            NetRestore();
            try { Restore(); }
            catch (Exception e) { L.LogWarning($"{Prefix}restore failed: {e}"); }
            foreach (var g in _guests)
            {
                try { g.Restore(); }
                catch (Exception e) { L.LogWarning($"{Prefix}restore of {g.GetType().Name} failed: {e}"); }
            }
            L.LogInfo($"{Prefix}RESULT {(_fail == 0 ? "PASS" : "FAIL")}: {_pass} passed, {_fail} failed, {_skip} skipped");
            if (QuitWhenDone.Value && Auto.Value) StartCoroutine(QuitSoon());
        }

        private static IEnumerator QuitSoon() { yield return Wait(3f); Application.Quit(); }

        // ================================================================== results

        /// <summary>Logs a PASS or FAIL line and counts it.</summary>
        protected static void Check(string what, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            if (!ok) _failCapture?.Add(string.IsNullOrEmpty(detail) ? what : what + ": " + detail);
            L.Log(ok ? LogLevel.Info : LogLevel.Error, $"{Prefix}{(ok ? "PASS" : "FAIL")} {what}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
        }

        /// <summary>Logs a SKIP line: a check this run can't make (hands-on, needs two PCs, not on this build).</summary>
        protected static void Skip(string what, string why = "hands-on") { _skip++; L.LogWarning($"{Prefix}SKIP ({why}) {what}"); }

        /// <summary>Logs an information line with the prefix.</summary>
        protected static new void Info(string msg) => L.LogInfo(Prefix + msg);
        /// <summary><see cref="Info"/> for the kit's classes outside the plugin.</summary>
        internal static void KitInfo(string msg) => Info(msg);

        /// <summary>Counts so far in this run.</summary>
        protected static int Passed => _pass;
        /// <inheritdoc cref="Passed"/>
        protected static int Failed => _fail;
        /// <inheritdoc cref="Passed"/>
        protected static int Skipped => _skip;

        /// <summary>
        /// Runs a section: unrolls nested IEnumerators, turns an exception into one FAIL line, and stops the section after
        /// <paramref name="limit"/> seconds (default <see cref="SectionLimit"/>). Either way the caller carries on. A Guard
        /// inside another stops when the outer one does, so the outer limit caps the inner one: the automatic run's outer
        /// sections use <see cref="WorldLimit"/>. A section <see cref="SkipSection"/> leaves out logs its line and doesn't run.
        /// </summary>
        protected IEnumerator Guard(string what, IEnumerator e, float limit = -1f) => Section(what, e, limit, true);

        /// <summary>
        /// Whether <see cref="Guard"/> runs a section: null runs it, a reason leaves it out ("--- name --- (not run: reason)").
        /// For a quick run of a few sections (an "Only" setting of the test's own); the kit's outer sections (the run, main
        /// menu, world, hands-on) always run. Default: every section runs.
        /// </summary>
        protected virtual string SkipSection(string what) => null;

        private IEnumerator Section(string what, IEnumerator e, float limit, bool filtered)
        {
            if (limit < 0f) limit = SectionLimit;
            string skip = null;
            if (filtered)
            {
                try { skip = SkipSection(what); }
                catch (Exception ex) { L.LogWarning($"{Prefix}SkipSection(\"{what}\") threw, so the section runs: {ex.Message}"); }
            }
            if (skip != null) { L.LogInfo($"{Prefix}--- {what} --- (not run: {skip})"); (e as IDisposable)?.Dispose(); yield break; }
            if (limit < float.MaxValue) L.LogInfo($"{Prefix}--- {what} ---");
            float t0 = Time.realtimeSinceStartup;
            var stack = new Stack<IEnumerator>();
            stack.Push(e);
            try
            {
                while (stack.Count > 0)
                {
                    var top = stack.Peek();
                    bool more;
                    try { more = top.MoveNext(); }
                    catch (Exception ex) { Check($"{what}: runs without exceptions", false, ex.ToString()); yield break; }
                    if (!more) { stack.Pop(); continue; }
                    if (Time.realtimeSinceStartup - t0 > limit) { Check($"{what}: finishes within {limit:F0} s", false); yield break; }
                    if (top.Current is IEnumerator nested) { stack.Push(nested); continue; }
                    yield return top.Current;
                }
            }
            finally
            {
                // A section stopped early (timeout, exception, or this Guard itself abandoned by an outer one): dispose what's
                // left, innermost first, so the tests' finally blocks run their cleanup (a spawned object, the time of day).
                while (stack.Count > 0)
                {
                    var left = stack.Pop();
                    try { (left as IDisposable)?.Dispose(); }
                    catch (Exception ex) { Check($"{what}: cleanup after stopping runs without exceptions", false, ex.ToString()); }
                }
            }
        }

        // ================================================================== waiting

        /// <summary>Whether a wait ended because its condition held, and how long it took.</summary>
        protected sealed class Outcome
        {
            /// <summary>True when the condition held before the timeout.</summary>
            public bool Ok;
            /// <summary>Seconds waited.</summary>
            public float Seconds;
            /// <summary>What happened, for the check's detail (set by the network helpers; null from a plain wait).</summary>
            public string Detail;
            /// <summary>Data a client step sent back with <see cref="StepData"/> (null if none).</summary>
            public string Data;
        }

        /// <summary>Waits until <paramref name="cond"/> holds (a throwing condition counts as false) or the timeout passes.</summary>
        protected static IEnumerator Until(Func<bool> cond, float timeout, Outcome result = null)
        {
            float t0 = Time.realtimeSinceStartup;
            bool ok;
            while (true)
            {
                try { ok = cond(); } catch { ok = false; }
                if (ok || Time.realtimeSinceStartup - t0 > timeout) break;
                yield return null;
            }
            if (result != null) { result.Ok = ok; result.Seconds = Time.realtimeSinceStartup - t0; }
        }

        /// <summary>The same as <see cref="Until"/> without a result.</summary>
        protected static IEnumerator WaitFor(Func<bool> cond, float timeout) => Until(cond, timeout);

        /// <summary>Waits real seconds (unaffected by the game's time scale).</summary>
        protected static IEnumerator Wait(float seconds)
        {
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < seconds) yield return null;
        }

        /// <summary>Waits a number of frames.</summary>
        protected static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        /// <summary>Saves a screenshot as &lt;game&gt;/&lt;assembly&gt;-shots/NN-name.png.</summary>
        protected static IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(_shotDir);
            var file = Path.Combine(_shotDir, $"{++_shot:00}-{name}.png");
            ScreenCapture.CaptureScreenshot(file);
            yield return null; yield return null;
            Info("screenshot " + file);
        }

        // ================================================================== driving the game

        /// <summary>
        /// From the main menu: waits for the save list (60 s), calls <paramref name="before"/>, loads the slot solo and
        /// offline, waits for the island and a local character (180 s), then for docks (up to 30 s more) and
        /// <see cref="SettleSeconds"/>, and closes mission dialogs. A timeout logs a FAIL; <paramref name="result"/> says
        /// whether the world is in.
        /// </summary>
        protected IEnumerator EnterWorld(int slot, Outcome result, Action before = null)
        {
            result.Ok = false;
            var o = new Outcome();
            yield return Until(GameReady.SaveListKnown, 60f, o);
            if (!o.Ok) { Check("the save list loads", false, "60 s"); yield break; }
            if (before != null)
            {
                try { before(); }
                catch (Exception e) { Check("preparing the save slot runs without exceptions", false, e.ToString()); }
            }
            Info($"loading save slot {slot}");
            try { GameReady.LoadSlot(slot); }
            catch (Exception e) { Check("loading the save slot starts", false, e.ToString()); yield break; }
            yield return UntilInWorld(180f, o);
            if (!o.Ok) { Check("the island and a local character load", false, o.Detail ?? "180 s"); yield break; }
            yield return Until(() => DocksLoaded, 30f);
            Info($"island and player in ({o.Seconds:F0} s), settling {SettleSeconds:F0} s");
            yield return Wait(SettleSeconds);
            yield return SkipDialogs();
            result.Ok = true;
        }

        private const float SaveListSeconds = 300f;

        /// <summary>
        /// Steam: waits for the game's save list before the main-menu checks (Steam started after the game: the toolkit's
        /// SteamWait loads the saves once it connects; until then the game's slot picker can't show). Logs "save list: ..."
        /// every 30 s while waiting; a timeout is a FAIL and the run goes on, as before. No line when it's already known.
        /// </summary>
        protected IEnumerator WaitForSaveList(float limit)
        {
            if (GameReady.SaveListKnown()) yield break;
            float t0 = Time.realtimeSinceStartup, lastNote = -100f;
            while (!GameReady.SaveListKnown() && Time.realtimeSinceStartup - t0 < limit)
            {
                if (Time.realtimeSinceStartup - lastNote > 30f) { Info($"save list: waiting (Steam not connected yet?) ({Time.realtimeSinceStartup - t0:F0} s)"); lastNote = Time.realtimeSinceStartup; }
                yield return Wait(0.5f);
            }
            if (GameReady.SaveListKnown()) Info($"save list: known after {Time.realtimeSinceStartup - t0:F0} s");
            else Check("the save list loads before the main-menu checks", false, $"{limit:F0} s");
        }

        /// <summary>
        /// Game Pass: waits up to NetSignInSeconds for the Xbox sign-in and the save list, logging "sign-in: ..." lines: the
        /// runner's sign-in watcher (tools/selftest/win/signin-watch.ps1) reads them to click through the title screen and the
        /// Xbox window's "Let's go". Ok at once on Steam, and when the game is already signed in.
        /// </summary>
        protected IEnumerator WaitForSignIn(Outcome result)
        {
            result.Ok = true;
            if (GameInfo.Flavour != BuildFlavour.GamePass) yield break;
            int limit = NetSignInSeconds.Value;
            float t0 = Time.realtimeSinceStartup, lastNote = -100f;
            string state = null;
            bool waited = false;
            while (Time.realtimeSinceStartup - t0 < limit)
            {
                string now;
                try
                {
                    now = KitPrompts.SignInShowing() ? "waiting at the title screen (Game Pass: press a key, then the Xbox window's Let's go)"
                        : KitPrompts.LoadingSaveData() ? "loading the save data"
                        : !GameReady.SaveListKnown() ? "waiting for the save list"
                        : null;
                }
                catch (Exception e) { now = "the sign-in state can't be read: " + e.GetType().Name + ": " + e.Message; }
                if (now == null) break;
                waited = true;
                if (now != state || Time.realtimeSinceStartup - lastNote > 30f)
                {
                    Info($"sign-in: {now} ({Time.realtimeSinceStartup - t0:F0} s)");
                    state = now; lastNote = Time.realtimeSinceStartup;
                }
                yield return Wait(0.5f);
            }
            bool ok = state == null || (GameReady.SaveListKnown() && !KitPrompts.SignInShowing());
            if (!ok)
            {
                result.Ok = false;
                Check("Game Pass: signed in to Xbox and the save list loaded", false,
                    $"not in {limit} s; last state: {state} (tools/selftest/run signs in with --gp-signin, its default on Game Pass)");
                yield break;
            }
            Info(waited ? $"sign-in: done ({Time.realtimeSinceStartup - t0:F0} s)" : "sign-in: done (already signed in)");
        }

        /// <summary>
        /// Until the island and a local character are in. A slot that asks "do you want the tutorial?" gets No, as a player who
        /// skips it; any other prompt of the game's on the main menu ends the wait with its text as the reason.
        /// On a new world the island's intro pages hold back the character until they're closed; they get continue, as a player
        /// would.
        /// </summary>
        protected IEnumerator UntilInWorld(float timeout, Outcome result)
        {
            result.Ok = false; result.Detail = null;
            float t0 = Time.realtimeSinceStartup;
            bool answeredTutorial = false;
            var watch = new TutorialWatch();
            bool pressedIntro = false;
            float lastPress = -10f;
            while (Time.realtimeSinceStartup - t0 < timeout)
            {
                if (IslandLoaded && GameReady.LocalCharacter(0) != null) { result.Ok = true; break; }
                if (IslandLoaded && Time.realtimeSinceStartup - lastPress >= 1f)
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
                    if (!answeredTutorial && buttons == 2 && text.IndexOf("tutorial", StringComparison.OrdinalIgnoreCase) >= 0)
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
            if (!result.Ok && result.Detail == null) result.Detail = $"{timeout:F0} s";
        }

        /// <summary>The game's generic prompt on the main menu (its title, text and buttons, joined with " | "), or null when none shows.</summary>
        protected static string MenuPromptText()
        {
            try { return KitPrompts.GenericShowing() ? KitPrompts.GenericText() : null; }
            catch (Exception e) { L.LogWarning($"{Prefix}reading the game's prompt failed: {e.Message}"); return null; }
        }

        /// <summary>Clicks button <paramref name="i"/> (0 is the first) of the game's generic prompt; false when there's none.</summary>
        protected static bool ClickMenuPrompt(int i)
        {
            try { return KitPrompts.GenericShowing() && KitPrompts.ClickGeneric(i); }
            catch (Exception e) { L.LogWarning($"{Prefix}clicking the game's prompt failed: {e.Message}"); return false; }
        }

        /// <summary>
        /// While <paramref name="cond"/> is false (up to <paramref name="timeout"/>): answers the game's "do you want the
        /// tutorial?" with No, as a player who skips it. Other prompts are left alone.
        /// </summary>
        protected static IEnumerator UntilAnsweringTutorial(Func<bool> cond, float timeout, Outcome result = null)
        {
            float t0 = Time.realtimeSinceStartup;
            bool ok = false, answered = false;
            var watch = new TutorialWatch();
            while (Time.realtimeSinceStartup - t0 < timeout)
            {
                try { ok = cond(); } catch { ok = false; }
                if (ok) break;
                watch.Look(_current != null && _current.OnMainMenu);
                string text = answered ? null : MenuPromptText();
                if (text != null && text.IndexOf("tutorial", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    watch.Asked = true;
                    var clicked = new Outcome();
                    yield return AnswerTutorialNo(text, "", clicked);
                    // A prompt still up without a click is given up on; one that closed by itself may be asked again.
                    answered = clicked.Ok || MenuPromptText() != null;
                    continue;
                }
                yield return null;
            }
            if (result != null) { result.Ok = ok; result.Seconds = Time.realtimeSinceStartup - t0; }
        }

        /// <summary>
        /// Answers the tutorial question on screen with No, once that button takes clicks (at most 10 s of real time). The game
        /// keeps a new prompt's buttons off for 0.3 s of game time, which is longer in real time when frames are slow, and a
        /// click through onClick in that time closes the prompt without an answer. <paramref name="result"/> is ok when it clicked.
        /// </summary>
        private static IEnumerator AnswerTutorialNo(string text, string tail, Outcome result = null)
        {
            float t0 = Time.realtimeSinceStartup;
            bool ready = false, gone = false, clicked = false;
            string error = null;
            while (true)
            {
                try { gone = !KitPrompts.GenericShowing(); ready = !gone && KitPrompts.GenericReady(1); }
                catch (Exception e) { error = e.Message; }
                if (ready || gone || error != null || Time.realtimeSinceStartup - t0 >= 10f) break;
                yield return null;
            }
            if (ready)
            {
                try { clicked = KitPrompts.ClickGeneric(1); }
                catch (Exception e) { error = e.Message; }
            }
            string how = clicked ? "answered No" + tail
                : error != null ? "answering it failed: " + error
                : gone ? "the prompt closed before the kit could answer"
                : ready ? "not answered (the click failed)"
                : "not answered: the No button didn't become pressable in 10 s, so it wasn't clicked";
            Info($"the slot asks for the tutorial ('{text}'): {how}");
            if (result != null) result.Ok = clicked;
        }

        /// <summary>Says once when the tutorial prompt is closed but the game stays on the main menu with nothing loading for 10 s.</summary>
        private sealed class TutorialWatch
        {
            internal bool Asked;
            private float _idleSince = -1f;
            private bool _said;

            internal void Look(bool onMainMenu)
            {
                if (!Asked || _said) return;
                bool idle = false;
                try { idle = onMainMenu && !KitPrompts.GenericShowing() && !KitPrompts.LoadingSaveData() && !KitPrompts.LoadingScreen(); }
                catch (Exception e) { _said = true; Info("watching the world load failed: " + e.Message); }
                if (!idle) { _idleSince = -1f; return; }
                if (_idleSince < 0f) { _idleSince = Time.realtimeSinceStartup; return; }
                if (Time.realtimeSinceStartup - _idleSince < 10f) return;
                _said = true;
                Info("the tutorial prompt has closed but the world isn't loading: on the main menu for 10 s with no prompt and no loading screen");
            }
        }

        /// <summary>Leaves the world (or a game being joined) for the main menu, as the pause menu's Quit does.</summary>
        protected static void LeaveToMainMenu() => GameReady.LeaveToMenu();

        /// <summary>Leaves the world for the main menu (120 s), then enters the same slot again.</summary>
        protected IEnumerator ReloadWorld(Outcome result)
        {
            result.Ok = false;
            try { GameReady.LeaveToMenu(); }
            catch (Exception e) { Check("leaving the world starts", false, e.ToString()); yield break; }
            var o = new Outcome();
            yield return Until(() => OnMainMenu, 120f, o);
            if (!o.Ok) { Check("the main menu loads", false, "120 s"); yield break; }
            yield return Wait(3f);
            yield return EnterWorld(SaveSlot.Value, result);
        }

        /// <summary>
        /// Presses continue on the game's mission dialogs and picture pages ("Press X to continue") until none is showing,
        /// for up to <paramref name="seconds"/>.
        /// </summary>
        protected static IEnumerator SkipDialogs(float seconds = 30f)
        {
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < seconds)
            {
                int n;
                try { n = GameReady.PressContinue(); }
                catch (Exception e) { L.LogWarning($"{Prefix}closing mission dialogs failed: {e.Message}"); yield break; }
                if (n == 0) yield break;
                Info($"pressed continue on {n} mission dialog(s)");
                yield return Wait(1f);
            }
        }

        /// <summary>Closes the Early Access notice game 0.9 opens over the main menu, as a player would. Nothing on later builds.</summary>
        protected static IEnumerator CloseEarlyAccessNotice()
        {
            bool closed = false;
            try { closed = GameReady.CloseEarlyAccess(); }
            catch (Exception e) { L.LogWarning($"{Prefix}closing the Early Access notice failed: {e.Message}"); }
            if (closed) { Info("closed the game's Early Access notice (0.9)"); yield return Frames(2); }
        }

        /// <summary>Whether BepInEx has the plugin with this GUID in its table (BepInEx 5's Chainloader, 6's IL2CPPChainloader).</summary>
        protected static bool PluginLoaded(string guid) => guid != null && PluginTable.TryGet(guid, out _);

        /// <summary>The loaded plugin's instance (a BaseUnityPlugin or BasePlugin), or null.</summary>
        protected static object PluginInstance(string guid) => guid != null && PluginTable.TryGet(guid, out var i) ? PluginTable.Instance(i) : null;

        /// <summary>The loaded plugin's version as its [BepInPlugin] gives it, or null.</summary>
        protected static string PluginVersion(string guid) => guid != null && PluginTable.TryGet(guid, out var i) ? i.Metadata.Version?.ToString() : null;

        /// <summary>The i-th local player's controller (a PlayerController), or null.</summary>
        protected static PlayerController LocalPc(int i = 0) => GameReady.LocalPc(i);

        // ================================================================== split-screen

        /// <summary>The most local players the game takes on one machine.</summary>
        protected const int MaxLocalPlayers = 4;

        private static readonly List<PlayerController> _joined = new List<PlayerController>();

        /// <summary>This machine's player controllers, in the game's order. Empty when there's no game instance.</summary>
        protected static List<PlayerController> LocalPcs() => SplitScreen.LocalPcs();

        /// <summary>The game's gameplay cameras, one per local player (the order isn't the players' order).</summary>
        protected static List<GameplayCamera> LocalCameras() => SplitScreen.Cameras();

        /// <summary>Every gameplay camera's viewport, as "[x,y wxh] ...", for a check's detail.</summary>
        protected static string ViewportRects() => SplitScreen.Rects();

        /// <summary>The local players <see cref="JoinLocalPlayer"/> added and nobody dropped yet, oldest first.</summary>
        protected static IReadOnlyList<PlayerController> JoinedPlayers
        {
            get { _joined.RemoveAll(p => !p); return _joined.AsReadOnly(); }
        }

        /// <summary>The local player <see cref="JoinLocalPlayer"/> added last and still in, or null.</summary>
        protected static PlayerController LastJoined => JoinedPlayers.Count > 0 ? _joined[_joined.Count - 1] : null;

        /// <summary>
        /// Adds a local player the way the game does when a pad presses join, without a pad: the next free local id, its
        /// Rewired player, a player profile other than player 1's, then the join request. Up to <see cref="MaxLocalPlayers"/>
        /// in all. Waits for the new controller and camera (60 s), for the viewports to split (30 s; 0.9.6.5 shows a loading
        /// screen first), for every camera to render again (60 s) and, where ModCameras works, for it to list every camera
        /// (10 s). <paramref name="result"/> is true once the new player is in with its own viewport; <see cref="LastJoined"/>
        /// is that player. A missing game member, no free id or no new player logs a FAIL.
        /// </summary>
        protected static IEnumerator JoinLocalPlayer(Outcome result)
        {
            result.Ok = false;
            float t0 = Time.realtimeSinceStartup;
            var before = LocalPcs();
            if (before.Count >= MaxLocalPlayers)
            {
                Check("split-screen: a free local id and its Rewired player", false, $"already {before.Count} local players");
                yield break;
            }
            int cams0 = LocalCameras().Count;
            string failed, detail;
            try { SplitScreen.RequestJoin(out failed, out detail); }
            catch (Exception e) { failed = "split-screen: the join request runs without exceptions"; detail = e.ToString(); }
            if (failed != null) { Check(failed, false, detail); yield break; }
            yield return WaitFor(() => LocalPcs().Count > before.Count && LocalCameras().Count > cams0, 60f);
            var pc = LocalPcs().FirstOrDefault(p => !before.Contains(p));
            if (pc == null)
            {
                Check("split-screen: a local player joins without a pad", false, $"{LocalPcs().Count} players, {LocalCameras().Count} cameras");
                yield break;
            }
            _joined.Add(pc);
            // The viewports split once the settings apply (0.9.6.5 waits on a loading screen first).
            yield return WaitFor(SplitScreen.ViewportsSplit, 30f);
            result.Ok = SplitScreen.ViewportsSplit();
            // A new camera shows a loading screen until it has focus, which switches every camera off: wait it out.
            float t1 = Time.realtimeSinceStartup;
            yield return WaitFor(SplitScreen.AllRendering, 60f);
            Info($"split-screen: local id {SplitScreen.LocalId(pc)} joined; {ViewportRects()}; cameras rendering after {Time.realtimeSinceStartup - t1:0.0} s");
            if (ModCameras.Available) yield return WaitFor(() => ModCameras.All.Count == LocalCameras().Count, 10f);
            result.Seconds = Time.realtimeSinceStartup - t0;
        }

        /// <summary>
        /// Takes a local player out again, as the game's drop-out does: <paramref name="pc"/>, or <see cref="LastJoined"/>
        /// when null. Never local player 1. Waits for one controller and one camera fewer (60 s); <paramref name="result"/>
        /// says whether they went. Nothing to drop, or the game's drop-out member missing, ends with false and no line.
        /// </summary>
        protected static IEnumerator DropLocalPlayer(Outcome result, PlayerController pc = null)
        {
            result.Ok = false;
            float t0 = Time.realtimeSinceStartup;
            if (pc == null) pc = LastJoined;
            if (!pc || pc == LocalPc(0)) yield break;
            int pcs = LocalPcs().Count, cams = LocalCameras().Count;
            bool asked;
            try { asked = SplitScreen.RequestDropout(pc); }
            catch (Exception e) { Check("split-screen: the drop-out request runs without exceptions", false, e.ToString()); asked = false; }
            _joined.Remove(pc);
            if (!asked) yield break;
            yield return WaitFor(() => LocalPcs().Count == pcs - 1 && LocalCameras().Count == cams - 1, 60f);
            result.Ok = LocalPcs().Count == pcs - 1 && LocalCameras().Count == cams - 1;
            result.Seconds = Time.realtimeSinceStartup - t0;
        }

        /// <summary>Drops every player <see cref="JoinLocalPlayer"/> added, newest first. For cleanup after a split-screen section.</summary>
        protected static IEnumerator DropJoinedPlayers()
        {
            while (LastJoined != null)
            {
                var pc = LastJoined;
                yield return DropLocalPlayer(new Outcome(), pc);
                _joined.Remove(pc);
                yield return Frames(2);
            }
        }
    }

    /// <summary>
    /// The split-screen helpers' game calls. LocalPlayerManager's members are private on some builds (the join request on
    /// 0.9.6.5), so its methods go through reflection (on Game Pass the interop has them by name too) and its profile table
    /// through KitGame; the rest is public on every build.
    /// </summary>
    internal static class SplitScreen
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<PlayerController> LocalPcs()
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return new List<PlayerController>();
            var all = UnitySingleton<GameInstance>.Instance.GetPlayerControllers();
            return KitGame.Items(all).Where(p => p && p.IsLocal()).ToList();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<GameplayCamera> Cameras()
        {
            var m = UnitySingleton<GameplayCameraManager>.Instance;
            return m ? KitGame.Items(m.GetCameras()).Where(c => c).ToList() : new List<GameplayCamera>();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Rects() =>
            string.Join(" ", Cameras().Select(c => { var r = c.GetCamera().rect; return $"[{r.x:0.##},{r.y:0.##} {r.width:0.##}x{r.height:0.##}]"; }));

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool ViewportsSplit()
        {
            var cams = Cameras();
            return cams.Select(c => c.GetCamera().rect).Distinct().Count() == cams.Count;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool AllRendering() =>
            !UnitySingleton<UILoadingCanvas>.Instance.IsShowingLoading() && Cameras().All(c => c.GetCamera().enabled);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int LocalId(PlayerController pc) => pc ? pc.GetLocalPlayerid() : -1;

        /// <summary>Starts a join. When it can't, <paramref name="failed"/> is the FAIL line's check and <paramref name="detail"/> its detail.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RequestJoin(out string failed, out string detail)
        {
            failed = detail = null;
            var lpmType = typeof(LocalPlayerManager);
            var lpm = UnitySingleton<LocalPlayerManager>.Instance;
            var getId = AccessTools.Method(lpmType, "GetAvaliableLocalId");
            var join = AccessTools.Method(lpmType, "ClientRequestLocalPlayerJoin");
            if (!lpm || getId == null || join == null)
            {
                failed = "split-screen: the game's join members exist";
                detail = $"lpm {(bool)lpm}, id {getId != null}, join {join != null}";
                return;
            }
            int id = (int)getId.Invoke(lpm, null);
            var rp = id > 0 ? Rewired.ReInput.players.GetPlayer(id) : null;
            if (id <= 0 || rp == null) { failed = "split-screen: a free local id and its Rewired player"; detail = $"id {id}"; return; }
            PlatformInstance.Instance.SetRewiredPlayerByLocalID(id, rp);
            int last = SaveGameManager.Instance.GetLastSelectedPlayerSlot();
            KitGame.SetPlayerSelect(id, last == 0 ? 1 : 0);   // another profile than player 1's
            join.Invoke(lpm, new object[] { rp });
        }

        /// <summary>Asks the game to drop a local player out; false when its drop-out member is missing.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool RequestDropout(PlayerController pc)
        {
            var dropout = AccessTools.Method(typeof(LocalPlayerManager), "ClientRequestLocalPlayerDropout");
            if (dropout == null) return false;
            dropout.Invoke(UnitySingleton<LocalPlayerManager>.Instance, new object[] { pc });
            return true;
        }
    }

    /// <summary>The kit's game calls, each in its own method so a member missing on one build fails only that call.</summary>
    internal static class GameReady
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SaveListKnown() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LoadSlot(int slot) =>
            KitGame.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(false, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot);

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LeaveToMenu()
        {
            WobblyNetworkManager.Instance?.Disconnect();
            UnitySingleton<GameInstance>.Instance.Load(LoadScene.MainMenu);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static PlayerController LocalPc(int i)
        {
            if (!UnitySingleton<GameInstance>.InstanceExists) return null;
            var l = UnitySingleton<GameInstance>.Instance.GetLocalPlayerControllers();
            return l != null && l.Count > i ? l[i] : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object LocalCharacter(int i)
        {
            var pc = LocalPc(i);
            return pc ? pc.GetPlayerCharacter() : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool CloseEarlyAccess()
        {
            var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
            var showing = typeof(UIPromptsCanvas).GetMethod("IsShowingEarlyAccessPrompt", Type.EmptyTypes);
            var hide = typeof(UIPromptsCanvas).GetMethod("HideEarlyAccessPrompt", new[] { typeof(bool) });
            if (!prompts || showing == null || hide == null || !(bool)showing.Invoke(prompts, null)) return false;
            hide.Invoke(prompts, new object[] { true });
            return true;
        }

        // Pressing continue sets these two on a dialog; the picture pages end on their last page. All private: the toolkit's
        // field adapter (Harmony on Steam, the interop's property on Game Pass).
        private static GameField<UIPlayerBasedMissionDialog, bool> _finishedTyping, _nextRequested;
        private static GameField<UIMissionCutscenePages, int> _pageIndex;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int PressContinue()
        {
            if (_pageIndex == null)
            {
                _finishedTyping = new GameField<UIPlayerBasedMissionDialog, bool>("bFinishedTyping");
                _nextRequested = new GameField<UIPlayerBasedMissionDialog, bool>("bNextRequested");
                _pageIndex = new GameField<UIMissionCutscenePages, int>("currentPageIndex");
            }
            var open = UnityEngine.Object.FindObjectsOfType<UIPlayerBasedMissionDialog>().Where(d => d && d.gameObject.activeInHierarchy && d.IsShowing()).ToList();
            var pages = UnityEngine.Object.FindObjectsOfType<UIMissionCutscenePages>().Where(c => c && c.gameObject.activeInHierarchy && c.IsShowing()).ToList();
            foreach (var d in open) { _finishedTyping[d] = true; _nextRequested[d] = true; }
            foreach (var c in pages) { _pageIndex[c] = KitGame.PageCount(c); c.Hide(); }
            return open.Count + pages.Count;
        }
    }
}
