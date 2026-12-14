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
// PASS means no check failed. Skips never fail a run.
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
    public abstract class SelfTestPlugin : ToolkitMod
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
            if (_current != null)
            {
                _refused = true;
                Log.LogError($"{Prefix}two self-tests are installed ({_current.GetType().Name} and {GetType().Name}); only the first one runs");
                return;
            }
            _current = this;
            L = Log;
            _shotDir = Path.Combine(Paths.GameRootPath, GetType().Assembly.GetName().Name + "-shots");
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
            yield return Wait(3f);
            yield return CloseEarlyAccessNotice();
            yield return Guard("main menu", MenuChecks(), WorldLimit);
            var world = new Outcome();
            yield return EnterWorld(SaveSlot.Value, world, BeforeWorld);
            if (!world.Ok) { Finish(); yield break; }
            yield return Guard("world", WorldChecks(), WorldLimit);
            Finish();
        }

        // ================================================================== flow

        /// <inheritdoc />
        protected sealed override void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (_refused) return;
            bool chunk = scene.name.Contains("_") && scene.name.Contains(",");   // map chunk scenes
            if (!chunk) L.LogInfo($"{Prefix}scene '{scene.name}' mode {mode} t={Time.realtimeSinceStartup:F1}");
            if (scene.name == "MainMenu") { OnMainMenu = true; IslandLoaded = DocksLoaded = false; }
            else if (mode == LoadSceneMode.Single) OnMainMenu = false;
            if (scene.name == "WobblyIsland") IslandLoaded = true;
            if (scene.name == "WobblyIsland_Docks") DocksLoaded = true;
            try { SceneLoaded(scene, mode); }
            catch (Exception e) { Check($"scene handler for '{scene.name}' runs without exceptions", false, e.ToString()); }
            if (!_keyWatch) { _keyWatch = true; StartCoroutine(WatchKey()); }
            if (scene.name == "MainMenu" && !_started && Auto.Value)
            {
                _started = true;
                L.LogInfo($"{Prefix}automatic run: game {GameInfo.Version} ({GameInfo.Flavour}), slot {SaveSlot.Value}");
                StartCoroutine(Top(Run()));
            }
        }

        private IEnumerator Top(IEnumerator run)
        {
            Running = true;
            ResetCounts();
            yield return Guard("run", run, float.MaxValue);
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
                    yield return Guard("hands-on", HandsOn(), WorldLimit);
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
            try { Restore(); }
            catch (Exception e) { L.LogWarning($"{Prefix}restore failed: {e}"); }
            L.LogInfo($"{Prefix}RESULT {(_fail == 0 ? "PASS" : "FAIL")}: {_pass} passed, {_fail} failed, {_skip} skipped");
            if (QuitWhenDone.Value && Auto.Value) StartCoroutine(QuitSoon());
        }

        private static IEnumerator QuitSoon() { yield return Wait(3f); Application.Quit(); }

        // ================================================================== results

        /// <summary>Logs a PASS or FAIL line and counts it.</summary>
        protected static void Check(string what, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            L.Log(ok ? LogLevel.Info : LogLevel.Error, $"{Prefix}{(ok ? "PASS" : "FAIL")} {what}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
        }

        /// <summary>Logs a SKIP line: a check this run can't make (hands-on, needs two PCs, not on this build).</summary>
        protected static void Skip(string what, string why = "hands-on") { _skip++; L.LogWarning($"{Prefix}SKIP ({why}) {what}"); }

        /// <summary>Logs an information line with the prefix.</summary>
        protected static new void Info(string msg) => L.LogInfo(Prefix + msg);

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
        /// sections use <see cref="WorldLimit"/>.
        /// </summary>
        protected IEnumerator Guard(string what, IEnumerator e, float limit = -1f)
        {
            if (limit < 0f) limit = SectionLimit;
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
            yield return Until(() => IslandLoaded && GameReady.LocalCharacter(0) != null, 180f, o);
            if (!o.Ok) { Check("the island and a local character load", false, "180 s"); yield break; }
            yield return Until(() => DocksLoaded, 30f);
            Info($"island and player in ({o.Seconds:F0} s), settling {SettleSeconds:F0} s");
            yield return Wait(SettleSeconds);
            yield return SkipDialogs();
            result.Ok = true;
        }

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

        /// <summary>The i-th local player's controller (a PlayerController), or null.</summary>
        protected static PlayerController LocalPc(int i = 0) => GameReady.LocalPc(i);
    }

    /// <summary>The kit's game calls, each in its own method so a member missing on one build fails only that call.</summary>
    internal static class GameReady
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SaveListKnown() => SaveGameManager.Instance != null && SaveGameManager.Instance.GetSaveInfoData() != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LoadSlot(int slot) =>
            SaveGameManager.Instance.SetActiveSlot(s => UnitySingleton<GameInstance>.Instance.Play(false, LoadScene.WobblyIsland, WobblyNetworkFilter.Game), slot);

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

        // Pressing continue sets these two on a dialog; the picture pages end on their last page. All private.
        private static AccessTools.FieldRef<UIPlayerBasedMissionDialog, bool> _finishedTyping, _nextRequested;
        private static AccessTools.FieldRef<UIMissionCutscenePages, int> _pageIndex;
        private static AccessTools.FieldRef<UIMissionCutscenePages, UIMissionCutscenePage[]> _pages;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int PressContinue()
        {
            if (_finishedTyping == null)
            {
                _finishedTyping = AccessTools.FieldRefAccess<UIPlayerBasedMissionDialog, bool>("bFinishedTyping");
                _nextRequested = AccessTools.FieldRefAccess<UIPlayerBasedMissionDialog, bool>("bNextRequested");
                _pageIndex = AccessTools.FieldRefAccess<UIMissionCutscenePages, int>("currentPageIndex");
                _pages = AccessTools.FieldRefAccess<UIMissionCutscenePages, UIMissionCutscenePage[]>("pages");
            }
            var open = UnityEngine.Object.FindObjectsOfType<UIPlayerBasedMissionDialog>().Where(d => d && d.gameObject.activeInHierarchy && d.IsShowing()).ToList();
            var pages = UnityEngine.Object.FindObjectsOfType<UIMissionCutscenePages>().Where(c => c && c.gameObject.activeInHierarchy && c.IsShowing()).ToList();
            foreach (var d in open) { _finishedTyping(d) = true; _nextRequested(d) = true; }
            foreach (var c in pages) { _pageIndex(c) = _pages(c)?.Length ?? 0; c.Hide(); }
            return open.Count + pages.Count;
        }
    }
}
