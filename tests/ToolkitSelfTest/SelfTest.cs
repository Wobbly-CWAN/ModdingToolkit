// ToolkitSelfTest: throwaway in-game self-test for ModdingToolkit (0.3.0 checks here, 0.4.0 checks in SelfTest04.cs).
// Assertions go through the toolkit's public API; the game's types are used only to drive it (open menus, press rows, read labels).
// The run itself is the shared kit's (ModdingToolkit.Testing, SelfTestPlugin): main-menu checks (MenuChecks), the save slot
// (BeforeWorld prepares its files), world checks (WorldChecks), PASS/FAIL/SKIP lines, RESULT, quit. Hands-on (Auto = false):
// F10 runs the world checks where you stand. [SelfTest] Only picks sections by name (SkipSection). Never released.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    [BepInPlugin(Guid, "Toolkit SelfTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    [ModNetwork(NetworkSide.Host)]
    public partial class SelfTest : SelfTestPlugin
    {
        internal const string Guid = "cwan.toolkitselftest";

        // ---- config ([SelfTest] Auto, QuitWhenDone and SaveSlot are the kit's) ----
        private ConfigEntry<bool> _cfgToggle;
        private ConfigEntry<int> _cfgLevel;
        private ConfigEntry<string> _only;
        private ConfigEntry<string> _cfgChoice;
        private ConfigEntry<float> _cfgSlider;
        private ConfigEntry<KeyCode> _cfgEnum;
        private static readonly string[] Choices = { "Alpha", "Beta", "Gamma" };

        // ---- state touched by callbacks ----
        private bool _mToggle; private int _mChoice; private float _mStep = 1f; private int _mClicks;
        private int _menuBuilds; private bool _menuBuildSawPlayer;
        private int _secCalls, _psCalls; private ModPlayer _psPlayer;
        private ConsoleCall _echo; private bool _echoAdded;
        private int _recv, _sessionChanged, _worldChanged, _flagChanged, _levelChanged; private int _lastLevel;
        private WorldConfigFile _wc; private WorldSetting<bool> _wsFlag, _wsActive; private WorldSetting<int> _wsLevel;
        private ModChannel _chan;
        private readonly List<string> _regErrors = new List<string>();

        protected override bool AutoPatch => false;

        private void Awake()
        {
            Reg("the self-test's own components (Game Pass: class injection)", StGame.RegisterTypes);
            AwakeEdition();
            _only = BindConfig("SelfTest", "Only", "", "Run only the sections whose names contain one of these comma-separated words (empty: all). For quick iteration only: a release needs the full run.");
            _cfgToggle = BindConfig("Page", "Toggle", false, "A toggle.");
            _cfgChoice = BindConfig("Page", "Choice", "Alpha", "A choice.", new AcceptableValueList<string>(Choices));
            _cfgSlider = BindConfig("Page", "Slider", 5f, "A slider.", new AcceptableValueRange<float>(0f, 10f));
            _cfgLevel = BindConfig("Defaults", "NewWorldLevel", 3, "Default of the per-world Level for new worlds.", new AcceptableValueRange<int>(0, 10));
            _cfgEnum = BindConfig("Page", "Key", KeyCode.F4, "An enum entry, for the automatic page.");

            Net.SessionChanged += () => _sessionChanged++;

            Reg("ModSettings.AddPage", () => ModSettings.AddPage(this, "Self-test", page =>
            {
                page.Header("ST header A");
                page.Toggle("Self-test toggle", _cfgToggle);
                page.Choice("Self-test choice", _cfgChoice, Choices);
                page.Header("ST header B");
                page.Slider("Self-test slider \u2713", _cfgSlider, 0f, 10f);   // the check mark isn't in the game's font: shows as '?'
            }));
            Reg("ModSettings.AddConfig", () => ModSettings.AddConfig(this, "Self-test config"));
            Reg("ModMenu.Add", () => ModMenu.Add(this, "Self-test menu", BuildMenu));
            Reg("WorldConfig.Bind(fixed default)", () =>
            {
                _wc = WorldConfig.For(this);
                _wsFlag = _wc.Bind("SelfTest", "Flag", false, "A per-world flag.");
                _wsFlag.Changed += v => _flagChanged++;
                _wc.WorldChanged += () => _worldChanged++;
            });
            Reg("WorldConfig.Bind(defaultsFrom entry)", () =>
            {
                _wsLevel = _wc.Bind("SelfTest", "Level", _cfgLevel, "A per-world level.");
                _wsLevel.Changed += v => { _levelChanged++; _lastLevel = v; };
            });
            Reg("WorldConfigFile.UseActivation", () => _wsActive = _wc.UseActivation("ST active", "ST confirm text"));
            Reg("ModSettings.AddWorldPage", () => ModSettings.AddWorldPage(this, "Self-test world", p =>
            {
                p.Header("ST world header");
                p.Toggle("ST world flag", _wsFlag);
                p.Slider("ST world level", _wsLevel, 0, 10);
            }));
            Reg("ModConsole.Add selftest_echo", () => _echoAdded = ModConsole.Add(this, "selftest_echo", "Stores its arguments.", c => _echo = c));
            Reg("DebugScreen.AddSection", () => DebugScreen.AddSection(this, "Self-test", () => { _secCalls++; return new[] { "selftest section line" }; }));
            Reg("DebugScreen.AddPlayerSection", () => DebugScreen.AddPlayerSection(this, "Self-test player", p => { _psCalls++; _psPlayer = p; return new[] { "selftest player line " + p.Id }; }));
            Reg("Net.Channel", () => { _chan = Net.Channel(this); _chan.Received += (peer, data) => _recv++; });
            Awake04();
            Awake046();
            Awake047();
            Awake047b();
            Awake047bMisc();
            AwakeHandsOn047();
            Awake048p();
            Awake050();
            AwakeAfter070();
            foreach (var e in _regErrors) Check("registration: " + e, false);
            Check("registration: every Awake call returned without throwing", _regErrors.Count == 0, _regErrors.Count == 0 ? "" : _regErrors.Count + " threw");
            Check("registration: ModConsole.Add returned true for a new name", _echoAdded);
            Check("registration: Net.Channel returned a channel named after the GUID", _chan != null && _chan.Name == Guid, _chan?.Name);
            Check("registration: WorldConfig.Bind returned settings", _wsFlag != null && _wsLevel != null);
            Check("registration: UseActivation returned the switch, and Activation is the same", _wsActive != null && ReferenceEquals(_wc?.Activation, _wsActive));
            L.LogInfo($"[selftest] ready. Game {GameInfo.Version} ({GameInfo.Flavour}). Auto={Auto.Value} slot={SaveSlot.Value}. Hands-on: F10 runs the world checks. Shots: {System.IO.Path.Combine(Paths.GameRootPath, "ToolkitSelfTest-shots")}");
        }

        private void Reg(string what, Action a)
        {
            try { a(); } catch (Exception e) { _regErrors.Add(what + " threw " + e); }
        }

        private void BuildMenu(MenuPage m)
        {
            _menuBuilds++;
            if (m.Player != null && m.Player.IsLocal) _menuBuildSawPlayer = true;
            m.Toggle("ST Toggle", () => _mToggle, v => _mToggle = v);
            m.Choice("ST Choice", new[] { "One", "Two", "Three" }, () => _mChoice, i => _mChoice = i);
            m.Stepper("ST Stepper", () => _mStep, v => _mStep = v, 0.5f, 0.5f, 3f, "0.0", "x");
            m.Text("ST Text");
            m.SubMenu("ST Sub", s => { s.Text("ST Sub row"); s.Button("ST Sub button", () => _mClicks += 100); });
            m.Button("ST Button", () => _mClicks++);
            BuildMenu047b(m);
        }

        // ================================================================== flow (the kit's Run calls these in this order)

        protected override IEnumerator MenuChecks()
        {
            yield return Guard("0.4.8 plugin base, flavour and Guid", PluginBaseChecks048(), 60f);
            yield return Guard("after070 EOS host", After070Eos(), 900f);   // only with After070Eos set: it hosts and leaves
            yield return Guard("main menu", MainMenuChecks());
            yield return Guard("gp local saves", GpSavesMenuChecks(), 30f);
            yield return Guard("0.4 main menu", MenuChecks04());
            yield return Guard("0.4.3 map on the main menu", MenuMapChecks043());
            yield return Guard("0.4.5 cloned buttons", CloneButtonChecks045());
            yield return Guard("0.4.1 world settings sync", SyncChecks041());
            yield return Guard("0.4.7 custom game", HostSetupChecks047(), 120f);
            yield return Guard("0.4.7b main menu confirm", MainMenuConfirmChecks047b(), 90f);
            yield return Guard("0.4.9 cheats and money, main menu", CheatsMenuChecks049(), 30f);
            yield return Guard("0.4.7 input after the main-menu windows", InputAfterWindowsChecks047(), 120f);
            yield return Guard("0.5.0 hasrefs probe", HasRefsProbe050(), 60f);
            yield return Guard("0.5.0 interop: hooks", HookChecks050(), 60f);
            yield return Guard("0.5.0 interop: components", ComponentChecks050(), 60f);
            yield return Guard("0.5.0 interop: calls", CallChecks050(), 30f);
            yield return Guard("0.5.0 patchcheck", PatchCheckChecks050(), 30f);
            yield return Guard("0.5.0 keep", KeepChecks050(), 10f);
            yield return Guard("0.4.9 deleted world", DeleteHookChecks050(), 30f);
            yield return Guard("0.4.10 parser", ParserChecks0410(), 300f);
            yield return Guard("0.4.9 direct IP", DirectIpChecks049(), 600f);   // last on the menu: it hosts a world and leaves it
            yield return Guard("0.5.0 net proxy", NetProxyChecks050(), 1200f);   // with the proxy on: three hosted worlds and an offline one
        }

        protected override void BeforeWorld() => PrepareWorldFile04();

        protected override IEnumerator WorldChecks()
        {
            yield return Guard("0.5.0 keep, world", KeepWorldChecks050());   // first: the sprites' check is about this world's load
            // Before every section that shows ModNotify text, with Only too (sections run in this list's order).
            yield return Guard("0.7.2 input first", InputFirstChecks072(), 60f);
            yield return Guard("net", NetChecks());
            yield return Guard("world config", WorldConfigChecks());
            yield return Guard("mods menu", ModsMenuChecks());
            yield return Guard("0.4.6 tab menu", TabMenuChecks046(), 240f);
            yield return Guard("0.4.6 tab menu, split-screen", TabMenuSplitChecks046(), 300f);
            yield return Guard("0.4.7 windows", WindowChecks047(), 240f);
            yield return Guard("0.4.7 windows, split-screen", WindowSplitChecks047(), 300f);
            yield return Guard("0.4.7b list in a window", ListChecks047b(), 300f);
            yield return Guard("0.4.7b list grid", GridChecks047b(), 240f);
            yield return Guard("0.7.0 icongrid", IconGridChecks(), 240f);
            yield return Guard("0.7.0 colour", ColourChecks(), 240f);
            yield return Guard("0.10.0 wheel", WheelChecks100(), 240f);
            yield return Guard("0.4.7b list on the Tab menu", TabListChecks047b(), 180f);
            yield return Guard("0.4.7b list split-screen", ListSplitChecks047b(), 300f);
            yield return Guard("0.4.7b list spike", ListSpike047b(), 420f);
            yield return Guard("0.4.7b windows", WindowChecks047b(), 180f);
            yield return Guard("0.4.7b review fixes", ReviewChecks047b(), 120f);
            yield return Guard("0.4.7b text area and band", TextAreaChecks047b(), 90f);
            yield return Guard("0.4.7b money HUD, split-screen", HudChecks047b(), 300f);
            yield return Guard("0.4.7c restyle", RestyleChecks047c(), 300f);
            yield return Guard("pause menu", PauseChecks());
            yield return Guard("activation confirm", ConfirmChecks());
            yield return Guard("0.10.0 typed", TypedLeaveChecks(), 240f);
            yield return Guard("0.10.0 menu entry", MenuEntryChecks(), 120f);
            yield return Guard("console", ConsoleChecks());
            yield return Guard("debug screen", DebugChecks());
            yield return Guard("channel", ChannelChecks());
            yield return Guard("achievements", AchievementChecks());
            yield return Guard("saves and the own-world mark", SavesChecks());
            yield return Guard("gp local saves, world", GpSavesWorldChecks(), 90f);
            yield return Guard("0.4 world", WorldChecks04());
            yield return Guard("0.4.1 cameras, graphics, time", Checks042());
            yield return Guard("0.4.1 split-screen", SplitChecks042());
            yield return Guard("0.4.2 interact", InteractChecks042(), 420f);
            yield return Guard("0.4.3 map", MapChecks043());
            yield return Guard("0.4.4 map entries and filters", MapEntryChecks044(), 180f);
            yield return Guard("0.4.5 typed messages", TypedChecks045());
            yield return Guard("0.4.8 ModRpc", RpcChecks048(), 60f);
            yield return Guard("0.4.8 ModRpc, a game handler", RpcGameChecks048(), 60f);
            yield return Guard("0.4.9 cheats switch, permissions and money", CheatsChecks049(), 900f);
            yield return Guard("0.4.9 money, split-screen", CheatsSplitChecks049(), 300f);
            yield return Guard("0.4.10 commands", CommandChecks0410(), 300f);
            yield return Guard("0.4.10 money", MoneyChecks0410(), 300f);
            yield return Guard("0.4.10 binds", BindChecks0410(), 300f);
            yield return Guard("0.7.0 binds", BindChecks070b(), 120f);
            yield return Guard("0.4.10 leaving and banners", LeavingChecks0410(), 300f);
            yield return Guard("0.4.5 game exceptions keep their trace", TraceChecks045());
            yield return Guard("0.4.5 on-screen text", NotifyChecks045(), 240f);
            yield return Guard("0.4.5 on-screen text, split-screen", NotifySplitChecks045(), 240f);
            yield return Guard("0.4.5 console focus and close", ConsoleChecks045(), 60f);
            yield return Guard("0.4.5 player reads", PlayerReadChecks045());
            if (ProbeWanted) yield return Guard("notifyprobe", NotifyProbe(), 400f);   // a design probe, only with Only = notifyprobe
            yield return Guard("0.4.5 trips between worlds", TravelChecks045());
            yield return Guard("0.4.3 map in split-screen", MapSplitChecks043(), 300f);
            yield return Guard("0.4.4 map filters in split-screen", MapEntrySplitChecks044(), 300f);
            yield return Guard("0.5.0 interop: hooks, world", HookWorldChecks050(), 90f);
            yield return Guard("0.5.0 interop: calls, world", CallWorldChecks050(), 90f);
            yield return Guard("0.4 patch groups", PatchGroupChecks04());   // its failing groups change this mod's page and the debug screen
            yield return Guard("0.5.0 patchcheck, world", PatchCheckWorldChecks050());   // after 0.4 patch groups: a group that's off on Game Pass
            yield return Guard("claims: before a world load", ClaimsBeforeLoad050p());
            yield return Guard("0.4.1 time on a world load", TimeReloadChecks041(), 420f);   // last: it leaves the world and loads it again
            yield return Guard("claims: after a world load", ClaimsAfterLoad050p());
            yield return Guard("0.4.3 map after a world load", MapReloadChecks043());
            yield return Guard("0.4.4 map filters after a world load", MapEntryReloadChecks044());
            yield return Guard("0.7.0 worldobjects", WorldObjectsChecks070w(), 420f);
            yield return Guard("platformid", PlatformIdChecks060m(), 60f);
            yield return Guard("playermoves", PlayerMoveChecks060m(), 300f);
            yield return Guard("playersplit", PlayerSplitChecks060m(), 300f);
            yield return Guard("movemeetspiece", MoveMeetsPieceChecks070m(), 60f);
            yield return Guard("claims", ClaimsChecks050p(), 90f);
            yield return Guard("meter", MeterChecks050p(), 120f);
            yield return Guard("pipelinepage", PipelinePageChecks050p(), 60f);
            yield return RemoveCar050p();   // outside any Guard: --only must not leave the car behind
            yield return Traffic080(false);
            yield return Guard("0.8.0 landing", LandingChecks080(), 240f);
            yield return Guard("0.8.0 seats", SeatChecks080(), 400f);
            yield return Guard("0.8.0 take", TakeChecks080(), 60f);
            yield return Guard("spawnprepare", SpawnPrepareChecks(), 90f);
            yield return Guard("standing", StandingChecks(), 150f);
            yield return Guard("vehicle", VehicleChecks(), 150f);
            yield return Traffic080(true);
            yield return Guard("orbit", OrbitChecks(), 120f);
            yield return Guard("flysteer", FlySteerChecks(), 180f);
            yield return Guard("since", SinceChecks060p(), 120f);
            yield return Guard("helis", HeliChecks060p(), 240f);
            yield return Guard("planes", PlaneChecks060p(), 600f);   // after since and helis: it ends with the plane hooks off
            // Late: its drive once left game 0.9.6.5 with physics that weren't numbers, which failed every section after it.
            yield return Guard("camerafix", CameraChecks050p(), 120f);
            yield return RemoveCar050p();   // outside any Guard: --only must not leave the car behind
            yield return Guard("after070", After070Checks(), 120f);
            yield return Guard("0.8.0", Checks080(), 600f);
            if (EmptyShort) yield return Guard("0.9.0 emptyshort", EmptyShort090(), 600f);
            else if (EmptyWanted) yield return Guard("0.9.0 empty world", EmptyWorld090(), 1500f);   // only with Only = empty
            yield return Guard("0.9.0 squares", SquareChecks090(), 900f);
            yield return Guard("0.9.0 gamemode", GameModeChecks(), 600f);
            if (HudLookWanted) yield return Guard("0.9.0 hudlook", HudLooks090(), 600f);   // pictures, only with Only = hudlook
            yield return Guard("0.9.0 hud", HudChecks090(), 600f);
            yield return Guard("0.10.0 markers", MarkerChecks0100(), 900f);
            yield return Guard("0.10.0 stripes", StripesChecks0100(), 120f);
            if (NanProbeWanted && Old)   // a probe, only with Only = nanprobe, and only before 1.0
            {
                yield return Guard("nanprobe", NanProbe(), 120f);
                yield return RemoveCar050p();
            }
            yield return Guard("0.4.5 a death and respawn", DeathChecks045());   // last: it kills the player
        }

        // ================================================================== achievements switch-off
        // Never calls the game's Unlock: the patch's decision function (Allow) stands in for it. Marks the loaded slot for good; the run script restores the saves.
        private IEnumerator AchievementChecks()
        {
            var allow = HarmonyLib.AccessTools.Method(typeof(Achievements).Assembly.GetType("ModdingToolkit.AchievementsFeature"), "Allow", new[] { typeof(string) });
            Check("achievements: Available (the patches found their targets)", Achievements.Available);
            Check("achievements: the patch decision function was found", allow != null);
            if (!Achievements.Available || allow == null) yield break;
            if (Achievements.OffInThisWorld) { Skip("achievements: slot already marked, so the before-mark checks can't run"); yield break; }
            Check("achievements: before the mark, nothing is suppressed", Achievements.OffReason == "" && (bool)allow.Invoke(null, new object[] { "COMPLETE_JOB_JELLY" }));
            string root = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\');
            string backups = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root), "CWAN-backups");
            int slot = _wc.Slot;
            Func<string[]> found = () => Directory.Exists(backups) ? Directory.GetDirectories(backups, "SaveSlot_" + slot + "-*") : new string[0];
            int before = found().Length, changed = 0;
            Action h = () => changed++;
            Achievements.Changed += h;
            Achievements.SwitchOffInThisWorld(this, "self-test");
            Achievements.Changed -= h;
            Check("achievements: OffInThisWorld is true after SwitchOffInThisWorld", Achievements.OffInThisWorld);
            Check("achievements: OffReason names the mod and the reason", Achievements.OffReason.Contains(Guid) && Achievements.OffReason.Contains("self-test"), Achievements.OffReason);
            Check("achievements: Changed fired", changed > 0, changed + "x");
            var made = found();
            Check("achievements: one backup folder of the slot was made", made.Length == before + 1 && Directory.Exists(made.Last()) && Directory.GetFiles(made.Last(), "*", SearchOption.AllDirectories).Length > 0, string.Join(", ", made));
            Check("achievements: the backup is not inside GameSaves", made.All(m => !m.Replace('\\', '/').Contains("/GameSaves/")));
            Check("achievements: after the mark, the decision function suppresses", !(bool)allow.Invoke(null, new object[] { "COMPLETE_JOB_JELLY" }));
            string file = System.IO.Path.GetFullPath(root + "/GameSaves/SaveSlot_" + slot + "/Mods/cwan.moddingtoolkit.cfg");
            yield return WaitFor(() => File.Exists(file) && File.ReadAllText(file).Contains("OffBy"), 4f);
            string text = File.Exists(file) ? File.ReadAllText(file) : "";
            Check("achievements: the world's toolkit file holds the mark", text.Contains("OffBy") && text.Contains(Guid), file);
            Achievements.SwitchOffInThisWorld(this, "self-test again");
            Check("achievements: marking twice makes no second backup and keeps one entry", found().Length == before + 1 && Achievements.OffReason.Split(';').Length == 1, Achievements.OffReason);
        }

        // ================================================================== saves and the own-world mark (0.4.0)
        // Runs after the achievements checks, which mark the slot first. SaveNow really saves the loaded slot, and each save adds one of the
        // game's own _Backups zips. BackupMyWorld copies land in CWAN-backups, which the runner moves away afterwards. The online client's
        // writer is driven on one of those copies, never on another real slot.
        private IEnumerator SavesChecks()
        {
            string root = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\');
            int slot = _wc.Slot;
            string slotDir = System.IO.Path.GetFullPath(root + "/GameSaves/SaveSlot_" + slot);
            string slotInfo = System.IO.Path.Combine(slotDir, "SlotInfo.sav");
            string liveCfg = System.IO.Path.Combine(slotDir, "Mods", "cwan.moddingtoolkit.cfg");
            string backups = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root), "CWAN-backups");
            Func<int> count = () => Directory.Exists(backups) ? Directory.GetDirectories(backups, "SaveSlot_" + slot + "-*").Length : 0;
            Func<string, string[]> files = d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)
                .Select(f => f.Substring(d.Length).TrimStart('/', '\\').Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            // ---- BackupMyWorld ----
            string b = ModSaves.BackupMyWorld(this, "self-test backup");
            bool bOk = b != null && Directory.Exists(b);
            Check("saves: BackupMyWorld returns an existing folder", bOk, b ?? "null");
            if (bOk)
            {
                string[] want = files(slotDir), got = files(b);
                Check("saves: the backup holds the slot's files, SlotInfo.sav included", got.SequenceEqual(want) && got.Contains("SlotInfo.sav"), $"{got.Length} files, the slot has {want.Length}");
                Check("saves: the backup is CWAN-backups/SaveSlot_N-<time>, outside GameSaves",
                    System.IO.Path.GetFileName(b).StartsWith("SaveSlot_" + slot + "-") && System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(b)) == "CWAN-backups"
                    && !b.Replace('\\', '/').Contains("/GameSaves/"), b);
            }
            bool nullBackup = false, nullSave = false;
            try { ModSaves.BackupMyWorld(null, "x"); } catch (ArgumentNullException) { nullBackup = true; }
            try { ModSaves.SaveNow(null, null); } catch (ArgumentNullException) { nullSave = true; }
            Check("saves: BackupMyWorld and SaveNow refuse a null mod", nullBackup && nullSave);

            // ---- SaveNow, then a second one from inside the first's callback. The game skips a save within 10 s of the last one on
            // 0.9 and 1.0, and while the previous one finishes on 1.1 and later, so the second has to wait that out. ----
            DateTime m0 = File.GetLastWriteTimeUtc(slotInfo), m1 = default(DateTime), m2 = default(DateTime);
            int n1 = 0, n2 = 0; bool r1 = false, r2 = false;
            float a1 = Time.realtimeSinceStartup, t1 = 0f, a2 = 0f, t2 = 0f;
            Action<bool> second = ok => { n2++; r2 = ok; t2 = Time.realtimeSinceStartup; m2 = File.GetLastWriteTimeUtc(slotInfo); };
            ModSaves.SaveNow(this, ok =>
            {
                n1++; r1 = ok; t1 = Time.realtimeSinceStartup; m1 = File.GetLastWriteTimeUtc(slotInfo);
                a2 = Time.realtimeSinceStartup;
                ModSaves.SaveNow(this, second);
            });
            bool sync = n1 > 0;
            yield return WaitFor(() => n2 > 0, 70f);
            yield return new WaitForSecondsRealtime(1.5f);
            Check("saves: SaveNow never calls back inside the call", !sync);
            Check("saves: SaveNow calls back true within 30 s in a loaded world", n1 >= 1 && r1 && t1 - a1 <= 30.5f, n1 == 0 ? "no callback" : $"{r1} after {t1 - a1:F1} s");
            Check("saves: that save rewrote the slot's SlotInfo.sav", n1 >= 1 && m1 != m0, $"{m0:HH:mm:ss.fff} -> {m1:HH:mm:ss.fff}");
            Check("saves: a second SaveNow right after (from the callback) also ends true within 30 s", n2 >= 1 && r2 && t2 - a2 <= 30.5f, n2 == 0 ? "no callback" : $"{r2} after {t2 - a2:F1} s");
            Check("saves: the second is a new save (SlotInfo.sav newer again)", n2 >= 1 && m2 > m1, $"{m1:HH:mm:ss.fff} -> {m2:HH:mm:ss.fff}");
            Check("saves: each callback ran exactly once", n1 == 1 && n2 == 1, $"{n1}, {n2}");
            Info($"saves: the second save took {t2 - a2:F1} s (about 10 s expected on game 0.9 and 1.0, 1 to 2 s on 1.1 and later)");

            // ---- two requests at once share one game save; a callback that throws is logged and doesn't stop the other ----
            int n3 = 0, n4 = 0, gameSaves = 0; bool r4 = false;
            Action counter = () => gameSaves++;
            SaveGameManager.onPreSave += counter;
            Info("saves: the next SaveNow callback throws on purpose; its error line in the log is expected");
            ModSaves.SaveNow(this, ok => { n3++; throw new InvalidOperationException("self-test: a SaveNow callback that throws"); });
            ModSaves.SaveNow(this, ok => { n4++; r4 = ok; });
            yield return WaitFor(() => n3 > 0 && n4 > 0, 35f);
            yield return new WaitForSecondsRealtime(1.5f);
            SaveGameManager.onPreSave -= counter;
            Check("saves: two waiting requests both end; a throwing callback doesn't stop the other", n3 == 1 && n4 == 1 && r4, $"{n3}, {n4}, {r4}");
            Check("saves: the two requests started one game save between them", gameSaves == 1, gameSaves + " saves");

            // ---- SwitchOffInMyWorld on the host is SwitchOffInThisWorld. The achievements checks marked the slot already, and a mod's
            // second mark is a no-op, so the toolkit's own plugin stands in as a second mod. ----
            if (!Achievements.Available) Skip("own-world mark (host): achievements can't be blocked on this game", "not available");
            else
            {
                var tk = (BaseUnityPlugin)PluginInstance("cwan.moddingtoolkit");
                bool wasOff = Achievements.OffInThisWorld; string before = Achievements.OffReason; int nb = count(), changed = 0;
                Action h = () => changed++;
                Achievements.Changed += h;
                bool marked = Achievements.SwitchOffInMyWorld(tk, "self-test my world");
                Achievements.Changed -= h;
                Check("own-world mark (host): returns true and the loaded world is marked", marked && Achievements.OffInThisWorld, $"{marked}, {Achievements.OffInThisWorld}");
                Check("own-world mark (host): the reason is kept, after the earlier marks", Achievements.OffReason.Contains("cwan.moddingtoolkit: self-test my world") && Achievements.OffReason.StartsWith(before), Achievements.OffReason);
                // A Game Pass run with --keep-copy-saves leaves the slot's mod settings behind, so the mark can be there from before.
                if (before.Contains("cwan.moddingtoolkit: self-test my world")) Check("own-world mark (host): already marked by an earlier run, so Changed didn't fire", changed == 0, changed + "x");
                else Check("own-world mark (host): Changed fired", changed > 0, changed + "x");
                Check("own-world mark (host): a backup only if the world wasn't marked yet", count() == nb + (wasOff ? 0 : 1), $"{nb} -> {count()} (already marked: {wasOff})");
                yield return WaitFor(() => File.Exists(liveCfg) && File.ReadAllText(liveCfg).Contains("self-test my world"), 4f);
                Check("own-world mark (host): the world's toolkit file holds it", File.Exists(liveCfg) && File.ReadAllText(liveCfg).Contains("self-test my world"), liveCfg);
                string reason1 = Achievements.OffReason;
                bool again = Achievements.SwitchOffInMyWorld(tk, "self-test my world again");
                Check("own-world mark (host): marking again returns true and changes nothing", again && Achievements.OffReason == reason1, Achievements.OffReason);
            }

            // ---- the online client's writer, on a backup copy of the slot (the client branch itself needs two PCs) ----
            var markOnDisk = HarmonyLib.AccessTools.Method(typeof(Achievements).Assembly.GetType("ModdingToolkit.AchievementsFeature"), "MarkOnDisk",
                new[] { typeof(string), typeof(string), typeof(int), typeof(string), typeof(string), typeof(bool) });
            Check("own-world mark (client writer): the writer was found", markOnDisk != null);
            string scratch = ModSaves.BackupMyWorld(this, "self-test scratch copy for the client writer");
            Check("own-world mark (client writer): a scratch copy of the slot was made", scratch != null && File.Exists(System.IO.Path.Combine(scratch, "SlotInfo.sav")), scratch ?? "null");
            if (markOnDisk != null && scratch != null)
            {
                string tmpDir = System.IO.Path.GetDirectoryName(root);   // beside the save root, where the toolkit puts its temp files
                string cfg = System.IO.Path.Combine(scratch, "Mods", "cwan.moddingtoolkit.cfg");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cfg));
                File.AppendAllText(cfg, "\n[SelfTestSentinel]\nKeep = yes\n");
                int modsFiles = Directory.GetFiles(System.IO.Path.GetDirectoryName(cfg)).Length;
                bool hadMark = File.ReadAllText(cfg).Contains(Guid + ": self-test");   // false where achievements can't be blocked
                Func<string, string, string, bool> mark = (dir, id, why) => (bool)markOnDisk.Invoke(null, new object[] { dir, tmpDir, slot, id, why, false });

                bool w1 = mark(scratch, "cwan.toolkitselftest.client", "self-test client's \"own\" world");
                string text1 = File.ReadAllText(cfg);
                Check("own-world mark (client writer): writes the mark into the slot's toolkit file", w1 && text1.Contains("cwan.toolkitselftest.client: self-test client"), text1.Replace("\n", " | "));
                Check("own-world mark (client writer): keeps the file's other keys and the earlier marks", text1.Contains("Keep = yes") && (!hadMark || text1.Contains(Guid + ": self-test")), text1.Replace("\n", " | "));
                Check("own-world mark (client writer): no temp file left beside the save root or in the slot",
                    Directory.GetFiles(tmpDir, "*-direct.tmp").Length == 0 && Directory.GetFiles(System.IO.Path.GetDirectoryName(cfg)).Length == modsFiles);
                bool w2 = mark(scratch, "cwan.toolkitselftest.client", "a different reason");
                Check("own-world mark (client writer): the same mod again changes nothing", w2 && File.ReadAllText(cfg) == text1);
                bool w3 = mark(scratch, "cwan.toolkitselftest.client2", "second client mod");
                string text3 = File.ReadAllText(cfg);
                Check("own-world mark (client writer): another mod's mark is appended; quotes aren't escaped twice",
                    w3 && text3.Contains("cwan.toolkitselftest.client2: second client mod") && text3.Contains("cwan.toolkitselftest.client: self-test client") && !text3.Contains("\\\\"), text3.Replace("\n", " | "));
                // The first mark in a slot backs it up, unless a backup made since the game's last save exists: the scratch copy is one.
                File.WriteAllLines(cfg, File.ReadAllLines(cfg).Where(l => !l.TrimStart().StartsWith("OffBy")).ToArray());
                int nb2 = count();
                bool w6 = (bool)markOnDisk.Invoke(null, new object[] { scratch, tmpDir, slot, "cwan.toolkitselftest.client4", "first mark", true });
                text3 = File.ReadAllText(cfg);
                Check("own-world mark (client writer): a first mark reuses a backup made since the last save", w6 && text3.Contains("cwan.toolkitselftest.client4: first mark") && count() == nb2,
                    $"{w6}, backups {nb2} -> {count()}");
                File.Delete(System.IO.Path.Combine(scratch, "SlotInfo.sav"));
                bool w4 = mark(scratch, "cwan.toolkitselftest.client3", "x");
                Check("own-world mark (client writer): refuses a slot without SlotInfo.sav, writes nothing", !w4 && File.ReadAllText(cfg) == text3);
                bool w5 = mark(slotDir, "cwan.toolkitselftest.client3", "x");
                Check("own-world mark (client writer): refuses the world loaded on this machine", !w5 && !(File.Exists(liveCfg) && File.ReadAllText(liveCfg).Contains("client3")));
                try { Directory.Delete(scratch, true); } catch (Exception e) { Info("could not delete the scratch copy " + scratch + ": " + e.Message); }
            }
            Skip("own-world mark and saves on an online client: the client branch, the client's own slot, the host's mark kept for the session, the mark read when the client next loads that world; SaveNow and BackupMyWorld writing the client's slot", "needs two PCs");
        }

        /// <summary>Before the RESULT line: the window size, then the mod's own config, so a rerun starts the same.</summary>
        protected override void Restore()
        {
            RestoreWindow();
            _cfgToggle.Value = false; _cfgChoice.Value = "Alpha"; _cfgSlider.Value = 5f;
            if (_wsFlag != null && _wc != null && _wc.IsLoaded) { _wsFlag.Value = false; _wsLevel.Value = _cfgLevel.Value; if (_wsActive != null) _wsActive.Value = false; }
        }

        // ================================================================== main menu

        private IEnumerator MainMenuChecks()
        {
            Check("net (main menu): no session, no local players", !Net.InSession && !Net.IsAuthority && !Net.IsOnlineClient && Net.LocalPlayers.Count == 0,
                $"InSession {Net.InSession}, IsAuthority {Net.IsAuthority}, local players {Net.LocalPlayers.Count}");
            Check("world config (main menu): not active, slot 0", _wc != null && !_wc.IsLoaded && _wc.Slot == 0, $"active {_wc?.IsLoaded}, slot {_wc?.Slot}");
            Check("world config (main menu): Value falls back to the default", _wsLevel != null && _wsLevel.Value == _cfgLevel.Value && _wsFlag.Value == false, $"{_wsLevel?.Value} vs {_cfgLevel.Value}");
            // Game 0.9's Early Access notice over the main menu: the kit's run closed it before these checks.
            // 0.9 keeps its loading screen up over the menu for a while: the checks and screenshots below need the menu itself.
            yield return WaitFor(() => !LoadingUp(), 60f);
            Check("main menu: the loading screen is gone", !LoadingUp());

            var mm = UnityEngine.Object.FindObjectsOfType<UIMainMenu>(true).FirstOrDefault(m => m);
            var oc = UnitySingleton<UIOptionsCanvas>.Instance;
            Check("options: UIMainMenu and Options canvas found", mm && oc);
            if (!mm || !oc) yield break;
            Check("options: the game's Options screen has only its own tabs (no Mods tab)", ModsPage(oc) == null,
                string.Join(", ", oc.pages.Select(p => p ? p.name + "/" + TabText(p) : "null")));
            var w = Win();
            Check("mods window: built at startup, hidden", w && !w.gameObject.activeSelf);
            var btn = FindButton(mm.transform.root, "Mods");
            CheckMenu("main menu: a \"Mods\" button exists", btn != null,
                btn != null ? "" : "clones: " + string.Join("; ", mm.transform.root.GetComponentsInChildren<Button>(true).Where(b => b.name.EndsWith("(ModdingToolkit)"))
                    .Select(b => b.name + " active " + b.gameObject.activeInHierarchy + " text '" + (b.GetComponentInChildren<TMP_Text>(true)?.text ?? b.GetComponentInChildren<Text>(true)?.text) + "'")));
            if (btn == null)
                foreach (var b in mm.transform.root.GetComponentsInChildren<Button>(true).Where(b => b.name.StartsWith("Options") || b.name.EndsWith("(ModdingToolkit)")))
                    Info("main menu: " + ActivePath(b.transform));
            if (!btn || !w) yield break;

            // The owner saw the Mods button push the row's last button off screen (ButtonRowFit), and later sit in an odd place on
            // one build: at the copy's own window size and at common others, it must line up with the row's own buttons.
            yield return Frames(3);
            yield return Shot("main-menu");
            {
                var p0 = ButtonLineProblems(btn, true, out var d0);
                Check($"main menu at {Screen.width}x{Screen.height} (the copy's own): the Mods button lines up with the row", p0 == "", p0 + " | " + d0);
            }
            // Game Pass: after this sweep the game crashed natively later on (in UnityPlayer during the next world load, or in
            // a UI Show), and without it the same sections passed and the world loaded (laptop, 2026-12-19).
            if (StGame.GamePass)
                Skip("main menu at other window sizes: the Mods button lines up with the row", "Game Pass: changing the window size crashes the game later on");
            _origRes = new Vector2Int(Screen.width, Screen.height); _origMode = Screen.fullScreenMode; _resChanged = !StGame.GamePass;
            foreach (var size in StGame.GamePass ? new Vector2Int[0] : SweepSizes)
            {
                Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
                yield return WaitFor(() => Screen.width == size.x && Screen.height == size.y, 3f);
                yield return Frames(8);
                if (Screen.width != size.x || Screen.height != size.y) { Info($"window size {size.x}x{size.y} wasn't applied (got {Screen.width}x{Screen.height}); not checked"); continue; }
                var p = ButtonLineProblems(btn, true, out var d);
                Check($"main menu at {size.x}x{size.y}: the Mods button lines up with the row", p == "", p + " | " + d);
                yield return Shot($"main-menu-{size.x}x{size.y}");
            }
            RestoreWindow();
            yield return WaitFor(() => Screen.width == _origRes.x && Screen.height == _origRes.y, 3f);
            yield return Frames(8);

            btn.onClick.Invoke();
            yield return WaitFor(() => WinOpen(w), 3f);
            yield return Frames(3);
            Check("mods window: the main menu's Mods button opens it and hides the main menu", WinOpen(w) && !mm.IsShowing());
            Check("mods window: from the main menu, only the All worlds tab", string.Join("|", TabsOf(w)) == "All worlds", string.Join("|", TabsOf(w)));
            var mods = ModList(w);
            Check("mods window: lists our pages and the toolkit's own page last, no world pages", mods.Contains("Self-test") && mods.Contains("Self-test config")
                && mods.LastOrDefault() == "Modding Toolkit" && !mods.Contains("Self-test world"), string.Join(" | ", mods));
            yield return Shot("mods-window-main-menu");

            yield return PickMod(w, "Self-test");
            var tg = WRow<UIOptionsMenuSettingSelection>(w, "Self-test toggle");
            var ch = WRow<UIOptionsMenuSettingSelection>(w, "Self-test choice");
            var sl = WRow<UIOptionsMenuSettingSlider>(w, "Self-test slider \u2713");
            Check("mods window: choosing our mod shows its rows (toggle, choice, slider)", tg && ch && sl, string.Join(" | ", RowNames(w)));
            Check("labels: a character the game's font lacks shows as '?'", sl && sl.titleText && sl.titleText.text.StartsWith("Self-test slider ?"), sl && sl.titleText ? sl.titleText.text : "no row");
            var hdA = WHeader(w, "ST header A"); var hdB = WHeader(w, "ST header B");
            Check("mods window: headers are plain text rows, in order with the rows, never selectable",
                hdA && hdB && tg && sl && !hdA.GetComponentInChildren<Selectable>(true) && !hdB.GetComponentInChildren<Selectable>(true)
                && hdA.GetComponentInChildren<TMP_Text>().text == "ST header A"
                && hdA.transform.GetSiblingIndex() < tg.transform.GetSiblingIndex() && tg.transform.GetSiblingIndex() < hdB.transform.GetSiblingIndex()
                && hdB.transform.GetSiblingIndex() < sl.transform.GetSiblingIndex(),
                hdA && hdB ? "" : "header missing");
            Check("mods window: the controller chain skips headers", tg && ch && sl && tg.GetComponentInChildren<Selectable>(true) && !RowNames(w).Any(n => n.StartsWith("Header")) 
                && w.GetComponentsInChildren<Selectable>(false).All(x => !x.transform.IsChildOf(hdA.transform) && !x.transform.IsChildOf(hdB.transform)));
            yield return Shot("mods-window-our-mod");
            if (!tg || !ch || !sl) { yield return Press(w, "Discard Button"); yield break; }

            tg.OnSelectedIndexMoved(1);
            ch.OnSelectedIndexMoved(1);
            sl.slider.value = 8f;
            yield return Frames(2);
            Check("mods window: editing rows leaves the ConfigEntries alone until Apply", !_cfgToggle.Value && _cfgChoice.Value == "Alpha" && Mathf.Approximately(_cfgSlider.Value, 5f),
                $"toggle {_cfgToggle.Value}, choice {_cfgChoice.Value}, slider {_cfgSlider.Value}");
            yield return PickMod(w, "Modding Toolkit");
            Check("mods window: another mod's button shows that mod's rows", WRow<UIOptionsMenuSettingSelection>(w, "Self-test toggle") == null && RowNames(w).Count > 0, string.Join(" | ", RowNames(w)));
            yield return PickMod(w, "Self-test");
            tg = WRow<UIOptionsMenuSettingSelection>(w, "Self-test toggle");
            Check("mods window: edits are kept while switching mods", tg && tg.GetCurrentOption() == 1, tg ? tg.GetCurrentOption().ToString() : "no row");
            yield return Press(w, "Apply Button");
            yield return WaitFor(() => !WinOpen(w), 3f);
            yield return Frames(2);
            Check("mods window: Apply writes the ConfigEntries", _cfgToggle.Value && _cfgChoice.Value == "Beta" && Mathf.Abs(_cfgSlider.Value - 8f) < 0.01f,
                $"toggle {_cfgToggle.Value}, choice {_cfgChoice.Value}, slider {_cfgSlider.Value}");
            Check("mods window: Apply closes it and the main menu shows again", !WinOpen(w) && mm.IsShowing());

            // Cancel
            yield return OpenFromMainMenu(mm, w);
            yield return PickMod(w, "Self-test");
            tg = WRow<UIOptionsMenuSettingSelection>(w, "Self-test toggle");
            sl = WRow<UIOptionsMenuSettingSlider>(w, "Self-test slider \u2713");
            if (tg) tg.OnSelectedIndexMoved(1);   // wraps to off
            if (sl) sl.slider.value = 2f;
            yield return Frames(2);
            bool edited = tg && sl;   // the rows are destroyed when the window closes, so read this before Cancel
            yield return Press(w, "Discard Button");
            yield return WaitFor(() => !WinOpen(w), 3f);
            yield return Frames(2);
            Check("mods window: Cancel does not write the ConfigEntries", edited && _cfgToggle.Value && _cfgChoice.Value == "Beta" && Mathf.Abs(_cfgSlider.Value - 8f) < 0.01f,
                $"toggle {_cfgToggle.Value}, choice {_cfgChoice.Value}, slider {_cfgSlider.Value}");
            Check("mods window: Cancel returns to the main menu, input not paused", !WinOpen(w) && !w.bPauseInput && mm.IsShowing());

            // Default: the shown mod's rows go back to their defaults, held like any edit
            yield return OpenFromMainMenu(mm, w);
            yield return PickMod(w, "Self-test");
            yield return Press(w, "Defaults Button");
            yield return Frames(2);
            tg = WRow<UIOptionsMenuSettingSelection>(w, "Self-test toggle");
            ch = WRow<UIOptionsMenuSettingSelection>(w, "Self-test choice");
            sl = WRow<UIOptionsMenuSettingSlider>(w, "Self-test slider \u2713");
            Check("mods window: Default shows the defaults on the rows", tg && ch && sl && tg.GetCurrentOption() == 0 && ch.GetCurrentOption() == 0 && Mathf.Abs(sl.slider.value - 5f) < 0.01f,
                tg && ch && sl ? $"toggle {tg.GetCurrentOption()}, choice {ch.GetCurrentOption()}, slider {sl.slider.value}" : "rows missing");
            Check("mods window: Default writes nothing by itself", _cfgToggle.Value && _cfgChoice.Value == "Beta" && Mathf.Abs(_cfgSlider.Value - 8f) < 0.01f,
                $"toggle {_cfgToggle.Value}, choice {_cfgChoice.Value}, slider {_cfgSlider.Value}");
            yield return Press(w, "Discard Button");
            yield return WaitFor(() => !WinOpen(w), 3f);
            yield return Frames(2);
            Check("mods window: Cancel after Default keeps the saved values", _cfgToggle.Value && _cfgChoice.Value == "Beta" && !WinOpen(w) && mm.IsShowing());
            Skip("mods window: controller navigation (up/down, right into the rows, B back to the list, LB/RB tabs) and the A/Y/B glyphs", "hands-on");
            Skip("mods window: size and art at 16:9 and 4:3 (frame, mascot hand, tabs, list buttons)", "hands-on, screenshots");
        }

        private const string WindowName = "Mods window (ModdingToolkit)";
        private static UICanvas Win() => UnityEngine.Object.FindObjectsOfType<UICanvas>(true).FirstOrDefault(c => c && c.name == WindowName);
        private static bool WinOpen(UICanvas w) => w && w.gameObject.activeSelf;
        private static string Txt(Component c) { var t = c ? c.GetComponentInChildren<TMP_Text>(true) : null; return t ? t.text.Trim() : ""; }
        private static List<Button> WinButtons(UICanvas w) => w ? w.GetComponentsInChildren<Button>(false).ToList() : new List<Button>();
        private static List<string> ModList(UICanvas w) => WinButtons(w).Where(b => b.name.StartsWith("Mod: ")).Select(b => b.name.Substring(5)).ToList();
        private static List<string> TabsOf(UICanvas w) => WinButtons(w).Where(b => b.name.StartsWith("Tab ")).Select(Txt).ToList();
        private static string CurrentTab(UICanvas w) => WinButtons(w).Where(b => b.name.StartsWith("Tab ") && !b.interactable).Select(Txt).FirstOrDefault();
        private static List<string> RowNames(UICanvas w) => w ? w.GetComponentsInChildren<UIOptionsMenuSettingBase>(false).Select(r => r.name).ToList() : new List<string>();
        private static T WRow<T>(UICanvas w, string label) where T : UIOptionsMenuSettingBase => w ? w.GetComponentsInChildren<T>(false).FirstOrDefault(r => r.name == "Row: " + label) : null;
        private static Transform WHeader(UICanvas w, string text) => w ? w.GetComponentsInChildren<TMP_Text>(false).Where(t => t.name == "Header: " + text).Select(t => t.transform).FirstOrDefault() : null;
        private static TMP_Text Hint(UICanvas w) => w ? w.GetComponentsInChildren<TMP_Text>(false).FirstOrDefault(t => t.text.StartsWith("Mods menu:")) : null;

        private static IEnumerator PickMod(UICanvas w, string title)
        {
            var b = WinButtons(w).FirstOrDefault(x => x.name == "Mod: " + title);
            if (b) b.onClick.Invoke(); else Info($"mods window: no button for '{title}'");
            yield return Frames(2);
        }

        private static IEnumerator Press(UICanvas w, string button)
        {
            var b = WinButtons(w).FirstOrDefault(x => x.name == button);
            if (b) b.onClick.Invoke(); else Info($"mods window: no '{button}'");
            yield return Frames(1);
        }

        private static IEnumerator OpenFromMainMenu(UIMainMenu mm, UICanvas w)
        {
            var b = FindButton(mm.transform.root, "Mods");
            if (b) b.onClick.Invoke();
            yield return WaitFor(() => WinOpen(w), 3f);
            yield return Frames(3);
        }

        private static UIOptionsPage ModsPage(UIOptionsCanvas oc) => oc && oc.pages != null ? oc.pages.FirstOrDefault(p => p && p.tabButton && TabText(p) == "Mods") : null;
        private static string TabText(UIOptionsPage p) { var t = p.tabButton ? p.tabButton.GetComponentInChildren<TMP_Text>(true) : null; return t ? t.text.Trim() : ""; }

        private static Button FindButton(Transform root, string label)
        {
            foreach (var b in root.GetComponentsInChildren<Button>(false))
            {
                // Case-insensitive: the toolkit keeps the source button's casing ("OPTIONS" gives "MODS").
                var t = b.GetComponentInChildren<TMP_Text>(true);
                if (t && string.Equals(t.text.Trim(), label, StringComparison.OrdinalIgnoreCase) && b.gameObject.activeInHierarchy) return b;
                var u = b.GetComponentInChildren<Text>(true);
                if (u && string.Equals(u.text.Trim(), label, StringComparison.OrdinalIgnoreCase) && b.gameObject.activeInHierarchy) return b;
            }
            return null;
        }

        // ================================================================== world

        private IEnumerator NetChecks()
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            Check("net: IsAuthority, IsOffline, InSession, not an online client", Net.IsAuthority && Net.IsOffline && Net.InSession && !Net.IsOnlineClient,
                $"authority {Net.IsAuthority}, offline {Net.IsOffline}, session {Net.InSession}, client {Net.IsOnlineClient}");
            Check("net: SessionChanged fired when the world started", _sessionChanged > 0, _sessionChanged + "x");
            var lp = Net.LocalPlayers;
            Check("net: LocalPlayers has exactly 1 player", lp.Count == 1, lp.Count.ToString());
            if (lp.Count == 1)
            {
                var p = lp[0];
                Check("net: the player is local, primary, index 0, valid, CanChangeHostRules", p.IsLocal && p.IsPrimary && p.LocalIndex == 0 && p.IsValid && p.CanChangeHostRules, p.ToString());
                Check("net: GameController is the game's local PlayerController 0", p.GameController is PlayerController pc && pc == gi.GetLocalPlayerControllers()[0]);
                Check("net: Players contains the local player", Net.Players.Contains(p), Net.Players.Count + " players");
                var no = (p.GameController as PlayerController)?.networkObject;
                Check("net: NetworkId is the controller's network id", no != null && p.NetworkId == no.GetNetworkID(), $"NetworkId {p.NetworkId}, game {no?.GetNetworkID().ToString() ?? "no network object"}");
                Check("net: player Id is the NetworkId as text", p.Id == p.NetworkId.ToString(), p.Id);
                var again = Net.Players.FirstOrDefault(x => x.NetworkId == p.NetworkId);
                Check("net: a player found by NetworkId equals the local player, with the same hash", again != null && again.Equals(p) && again.GetHashCode() == p.GetHashCode(), again?.ToString());
            }
            Check("net: no peers offline", Net.Peers.Count == 0, Net.Peers.Count.ToString());
            Check("net: HostToolkit is Present on the authority", Net.HostToolkit == PeerState.Present, Net.HostToolkit.ToString());
            yield break;
        }

        private IEnumerator WorldConfigChecks()
        {
            Check("world config: IsLoaded in a world", _wc.IsLoaded);
            Check("world config: Slot matches the loaded slot", _wc.Slot == SaveSlot.Value, $"{_wc.Slot} vs {SaveSlot.Value}");
            var sgm = SaveGameManager.Instance;
            string root = sgm.GetFullSavePath();
            string file = System.IO.Path.GetFullPath(root + "/GameSaves/SaveSlot_" + _wc.Slot + "/Mods/" + Guid + ".cfg");
            bool existed = File.Exists(file);
            Info($"world config: save root '{root}'; file expected at '{file}' (existed before: {existed})");
            // The file can hold only the [Bad] section the 0.4 checks wrote before the world loaded.
            if (!existed || !File.ReadAllText(file).Contains("Level")) Check("world config: with no value in the file, Value is the global default", _wsLevel.Value == _cfgLevel.Value && !_wsFlag.Value, $"{_wsLevel.Value} vs {_cfgLevel.Value}");
            if (File.Exists(System.IO.Path.Combine(Paths.GameRootPath, "CWAN/instance.json")))
                Check("world config: the path lies in the CWAN copy's redirected save folder", root.Contains("CWAN"), root);

            int newLevel = _wsLevel.Value == 7 ? 9 : 7;
            int lc0 = _levelChanged, fc0 = _flagChanged;
            _wsLevel.Value = newLevel;
            _wsFlag.Value = true;
            yield return WaitFor(() => File.Exists(file), 3f);
            yield return Frames(2);
            Check("world config: Value returns what was set", _wsLevel.Value == newLevel && _wsFlag.Value, $"{_wsLevel.Value}, {_wsFlag.Value}");
            Check("world config: Changed fired for both settings", _levelChanged == lc0 + 1 && _lastLevel == newLevel && _flagChanged == fc0 + 1, $"level {_levelChanged - lc0}x (last {_lastLevel}), flag {_flagChanged - fc0}x");
            string text = File.Exists(file) ? File.ReadAllText(file) : "";
            Check("world config: SaveSlot_N/Mods/<guid>.cfg appears with the values", text.Contains("Level") && text.Contains(newLevel.ToString()) && text.Contains("Flag"), file + (text.Length > 0 ? "" : " (missing)"));
            Info("world config: file text\n" + text);
            Check("world config: no temp file left behind", Directory.Exists(System.IO.Path.GetDirectoryName(file)) && Directory.GetFiles(System.IO.Path.GetDirectoryName(file), Guid + "*").Length == 1,
                string.Join(", ", Directory.GetFiles(System.IO.Path.GetDirectoryName(file), Guid + "*").Select(System.IO.Path.GetFileName)));
        }

        // ================================================================== layout of the cloned Mods button

        // Window sizes the main menu is checked at: 16:9, common laptop, 720p, 5:4, 4:3, ultrawide.
        private static readonly Vector2Int[] SweepSizes =
            { new Vector2Int(1920, 1080), new Vector2Int(1366, 768), new Vector2Int(1280, 720), new Vector2Int(1280, 1024), new Vector2Int(1024, 768), new Vector2Int(2560, 1080) };
        private Vector2Int _origRes; private FullScreenMode _origMode; private bool _resChanged;

        // Unity saves the window size into the (shared) Proton prefix when the game quits: put the copy's own back first.
        private void RestoreWindow()
        {
            if (!_resChanged) return;
            _resChanged = false;
            try { Screen.SetResolution(_origRes.x, _origRes.y, _origMode); Info($"window size back to {_origRes.x}x{_origRes.y} ({_origMode})"); }
            catch (Exception e) { L.LogWarning("[selftest] could not put the window size back: " + e.Message); }
        }

        private static bool LoadingUp()
        {
            var l = UnitySingleton<UILoadingCanvas>.GetRawInstance();
            return l && l.IsShowingLoading();
        }

        /// <summary>
        /// What's wrong with where the cloned button sits, or "": on the same line as its row's (or list's) other buttons, the
        /// same size, right after the button it was cloned from, the same gap as the others, overlapping nothing, on screen.
        /// <paramref name="detail"/> lists every button's screen rect.
        /// </summary>
        private static string ButtonLineProblems(Button mods, bool horizontal, out string detail)
        {
            detail = "";
            var unit = mods.transform;   // the button, or the holder it sits alone in (as ButtonCloner clones it)
            if (unit.parent && !unit.parent.GetComponent<LayoutGroup>() && unit.parent.parent && unit.parent.parent.GetComponent<LayoutGroup>()
                && unit.parent.GetComponentsInChildren<Selectable>(true).Length == 1) unit = unit.parent;
            var row = unit.parent;
            if (!row) return "no parent";
            var canvas = mods.GetComponentInParent<Canvas>();
            var root = canvas ? canvas.rootCanvas : null;
            Camera cam = root && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
            var items = new List<(Transform t, string name, Rect r)>();
            foreach (Transform t in row)
            {
                if (!t.gameObject.activeInHierarchy || !t.GetComponentInChildren<Selectable>(false) || !(t is RectTransform rt)) continue;
                var c = StGame.Corners(rt);
                Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, c[0]), b = RectTransformUtility.WorldToScreenPoint(cam, c[2]);
                var label = t.GetComponentInChildren<TMP_Text>(true)?.text ?? t.GetComponentInChildren<Text>(true)?.text ?? t.name;
                items.Add((t, label.Trim(), Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y))));
            }
            // Only the line the source button is on (0.9's main menu keeps Play World and Play Arcade in the same parent), plus Mods.
            var src = items.FirstOrDefault(i => i.t.GetSiblingIndex() == unit.GetSiblingIndex() - 1);
            if (src.t == null) return "the button before Mods (" + (unit.GetSiblingIndex() > 0 ? row.GetChild(unit.GetSiblingIndex() - 1).name : "none") + ") isn't a visible button";
            float half = (horizontal ? src.r.height : src.r.width) / 2f;
            items = items.Where(i => i.t == unit || Mathf.Abs(horizontal ? i.r.center.y - src.r.center.y : i.r.center.x - src.r.center.x) < half).ToList();
            // visual order: left to right, or top to bottom (screen y grows upwards)
            items.Sort((p, q) => horizontal ? p.r.center.x.CompareTo(q.r.center.x) : q.r.center.y.CompareTo(p.r.center.y));
            detail = string.Join(", ", items.Select(i => $"{i.name} {i.r.xMin:0},{i.r.yMin:0} {i.r.width:0}x{i.r.height:0}"));
            int m = items.FindIndex(i => i.t == unit);
            if (items.Count < 2 || m < 0) return $"{items.Count} buttons, Mods {(m < 0 ? "not among them" : "alone")}";
            var problems = new List<string>();
            var me = items[m];
            var others = items.Where((i, k) => k != m).ToList();
            float Median(IEnumerable<float> v) { var l = v.OrderBy(x => x).ToList(); return l[l.Count / 2]; }
            float cross = Median(others.Select(i => horizontal ? i.r.center.y : i.r.center.x));
            float myCross = horizontal ? me.r.center.y : me.r.center.x;
            if (Mathf.Abs(myCross - cross) > 2f) problems.Add($"off the line by {myCross - cross:0} px");
            float w = Median(others.Select(i => i.r.width)), h = Median(others.Select(i => i.r.height));
            if (Mathf.Abs(me.r.width - w) > 2f || Mathf.Abs(me.r.height - h) > 2f) problems.Add($"size {me.r.width:0}x{me.r.height:0}, the others {w:0}x{h:0}");
            if (m == 0 || items[m - 1].t.GetSiblingIndex() != unit.GetSiblingIndex() - 1) problems.Add($"not right after {row.GetChild(Math.Max(0, unit.GetSiblingIndex() - 1)).name}");
            var gaps = new List<float>();
            for (int k = 1; k < items.Count; k++)
                gaps.Add(horizontal ? items[k].r.xMin - items[k - 1].r.xMax : items[k - 1].r.yMin - items[k].r.yMax);
            if (gaps.Any(g => g < -1f)) problems.Add("overlaps a neighbour");
            var otherGaps = gaps.Where((g, k) => k != m - 1 && k != m).ToList();   // gaps not touching Mods
            if (otherGaps.Count > 0)
            {
                float g0 = Median(otherGaps);
                if ((m > 0 && Mathf.Abs(gaps[m - 1] - g0) > 3f) || (m < gaps.Count && Mathf.Abs(gaps[m] - g0) > 3f))
                    problems.Add($"gaps around it {(m > 0 ? gaps[m - 1].ToString("0") : "-")}/{(m < gaps.Count ? gaps[m].ToString("0") : "-")} px, the others {g0:0}");
            }
            var off = items.Where(i => i.r.xMin < -1 || i.r.yMin < -1 || i.r.xMax > Screen.width + 1 || i.r.yMax > Screen.height + 1).Select(i => i.name).ToList();
            if (off.Count > 0) problems.Add("off screen: " + string.Join(", ", off));
            return string.Join("; ", problems);
        }

        private static UIPlayerBasedSandBoxMenuCanvas CanvasFor(PlayerController pc)
            => UnityEngine.Object.FindObjectsOfType<UIPlayerBasedSandBoxMenuCanvas>(true).FirstOrDefault(c => c && c.GetPlayerController() == pc && c.bOpen && c.gameObject.activeInHierarchy);

        // The mods menu's rows as drawn (kit pages make no game buttons): ModdingToolkit.Testing's KitProbe.
        private static List<KitProbeRow> Rows(ModPlayer p) => KitProbe.Rows(p).ToList();
        private static string RowsText(ModPlayer p) => string.Join(" | ", Rows(p).Select(r => r.ToString()));
        private static KitProbeRow Row(ModPlayer p, string label) => Rows(p).FirstOrDefault(r => r.Label == label);
        private static bool HasRow(ModPlayer p, string label) => Row(p, label) != null;

        private IEnumerator ModsMenuChecks()
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null) { Check("menu: a local player exists", false); yield break; }
            var pc = (PlayerController)player.GameController;
            bool in0 = gi.IsPlayerControllerInputEnabled(pc);
            Check("menu: IsOpen is false before Open", !ModMenu.IsOpen(player));
            if (_wsActive != null) _wsActive.Value = false;   // our mod is off in this world: the menu doesn't list it
            ModMenu.Open(player);
            yield return WaitFor(() => ModMenu.IsOpen(player), 8f);
            yield return new WaitForSecondsRealtime(0.8f);
            Check("menu: Open(player) makes IsOpen true", ModMenu.IsOpen(player));
            var c = CanvasFor(pc);
            Check("menu: the player's Sandbox screen is open and active", c != null);
            Check("menu: opening turns the player's gameplay input off", !gi.IsPlayerControllerInputEnabled(pc));
            if (c == null) { ModMenu.Close(player); yield break; }

            var off = Rows(player).Where(r => r.Kind != "back").ToList();
            Check("menu: a mod whose activation is off isn't listed", !HasRow(player, "Self-test menu") && !HasRow(player, "ST Toggle"), RowsText(player));
            var others = off.Where(r => r.Kind != "info").ToList();
            if (others.Count == 0)
            {
                // Option B: on a host without the toolkit the empty root says why.
                KitProbe.ForceHostLacksToolkit(true);
                ModMenu.Refresh(player);
                yield return new WaitForSecondsRealtime(0.3f);
                var lacking = Rows(player).Where(r => r.Kind == "info").Select(r => r.Label).ToList();
                KitProbe.ForceHostLacksToolkit(false);
                ModMenu.Refresh(player);
                yield return new WaitForSecondsRealtime(0.3f);
                off = Rows(player).Where(r => r.Kind != "back").ToList();
                KitProbe.ForceHostLacksToolkit(null);
                Check("menu: an empty root says so", off.Count == 1 && off[0].Label.Contains("No mods are on in this world")
                    && lacking.Count == 2 && lacking[0].Contains("No mods are on in this world") && lacking[1].Contains("This host doesn't have ModdingToolkit"),
                    RowsText(player) + " | lacking: " + string.Join(" / ", lacking));
            }
            else Info("menu: other mods are on, root rows: " + RowsText(player));
            yield return Shot("menu-activation-off");
            _wsActive.Value = true;
            yield return WaitFor(() => HasRow(player, "Self-test menu"), 4f);
            Check("menu: turning the activation on refreshes the open root to list our mod", HasRow(player, "Self-test menu"), RowsText(player));

            Info("menu: root rows: " + RowsText(player));
            Check("menu: the root lists our page as an entry", Row(player, "Self-test menu")?.Kind == "root", RowsText(player));
            KitProbe.OpenEntry(player, "Self-test menu");
            yield return Frames(3);
            Info("menu: our page rows: " + RowsText(player));
            Check("menu: our page shows every row kind (toggle, choice, stepper, text, sub menu, button)",
                new[] { "ST Toggle", "ST Choice", "ST Stepper", "ST Text", "ST Sub", "ST Button" }.All(l => HasRow(player, l)), RowsText(player));
            Check("menu: the build callback ran for the local player", _menuBuilds > 0 && _menuBuildSawPlayer, _menuBuilds + " builds");
            yield return Shot("menu-open");

            var t0 = Row(player, "ST Toggle");
            int count0 = Rows(player).Count;
            KitProbe.Press(player, "ST Toggle");
            yield return Frames(2);
            var t1 = Row(player, "ST Toggle");
            Check("menu: a Toggle press sets the value and relabels the same row in place", _mToggle && t1 != null && t0 != null && t1.Value != t0.Value
                && t1.Value == KitProbe.On && Rows(player).Count == count0 && t1.Object == t0.Object,
                $"'{t0?.Value}' -> '{t1?.Value}', value {_mToggle}");
            KitProbe.Press(player, "ST Toggle");
            yield return Frames(2);
            Check("menu: a second press turns it off again", !_mToggle, Row(player, "ST Toggle")?.ToString());

            string c0 = Row(player, "ST Choice")?.Value;
            KitProbe.Press(player, "ST Choice");
            yield return Frames(2);
            Check("menu: a Choice press cycles to the next option", _mChoice == 1 && (Row(player, "ST Choice")?.Value ?? "").Contains("Two"), $"'{c0}' -> '{Row(player, "ST Choice")?.Value}', index {_mChoice}");

            var st = Row(player, "ST Stepper");
            Check("menu: the Stepper row is an arrow row (left/right)", st?.Kind == "stepper", st?.ToString());
            if (st != null)
            {
                KitProbe.Focus(player, "ST Stepper");
                yield return Frames(2);
                string s0 = st.Value;
                KitProbe.Move(player, "ST Stepper", 1);
                yield return Frames(2);
                string s1 = Row(player, "ST Stepper")?.Value ?? "";
                Check("menu: Stepper + goes through the setter (1.0 -> 1.5) and relabels", Mathf.Abs(_mStep - 1.5f) < 0.001f && s1.Contains("1.5") && s1.Contains("x"), $"'{s0}' -> '{s1}', value {_mStep}");
                KitProbe.Move(player, "ST Stepper", -1);
                yield return Frames(2);
                Check("menu: Stepper - goes back (1.0)", Mathf.Abs(_mStep - 1f) < 0.001f, $"value {_mStep}");
            }

            KitProbe.Press(player, "ST Button");
            yield return Frames(2);
            Check("menu: a Button press runs its action", _mClicks == 1, _mClicks.ToString());

            KitProbe.Press(player, "ST Sub");
            yield return Frames(3);
            bool inSub = HasRow(player, "ST Sub row");
            KitProbe.Back(player);
            yield return Frames(3);
            Check("menu: SubMenu opens a page and Back returns to the parent", inSub && HasRow(player, "ST Toggle"), RowsText(player));

            _mToggle = true;   // changed from elsewhere
            ModMenu.Refresh(player);
            yield return Frames(3);
            Check("menu: Refresh(player) relabels from the getters", Row(player, "ST Toggle")?.Value == KitProbe.On, Row(player, "ST Toggle")?.ToString());
            _mToggle = false;
            ModMenu.Refresh(player);
            yield return Frames(2);
            yield return Shot("menu-after-presses");

            ModMenu.Close(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
            yield return WaitFor(() => gi.IsPlayerControllerInputEnabled(pc) == in0, 3f);
            yield return Frames(3);
            Check("menu: Close makes IsOpen false", !ModMenu.IsOpen(player));
            Check("menu: Close gives gameplay input back", gi.IsPlayerControllerInputEnabled(pc) == in0, $"input {gi.IsPlayerControllerInputEnabled(pc)} (baseline {in0})");
            Check("menu: the closed screen is not open or reopenable (inactive)", CanvasFor(pc) == null);
            Skip("menu: the SandboxMenu action (R3/Tab) opens the menu", "hands-on, the action can't be simulated reliably");
            Skip("menu: F2 opens the menu", "hands-on");
        }

        private IEnumerator PauseChecks()
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null) yield break;
            var pc = (PlayerController)player.GameController;
            bool in0 = gi.IsPlayerControllerInputEnabled(pc);
            var oc = UnitySingleton<UIOptionsCanvas>.Instance;
            Check("options (world): the world's Options screen has only its own tabs", ModsPage(oc) == null);
            if (_wsActive != null) _wsActive.Value = true;   // the menu checks leave it on; set here too, so these checks don't depend on them
            yield return Frames(2);
            var pm = UnitySingleton<UIPauseMenuCanvas>.Instance;
            var w = Win();
            Check("pause: pause canvas and Mods window exist", pm && w);
            if (!pm || !w) yield break;
            pm.TogglePauseMenu(pc);
            yield return WaitFor(() => pm.IsShowing(), 3f);
            yield return Frames(4);
            var btn = FindButton(pm.transform, "Mods");
            Check("pause: the pause menu has a \"Mods\" button", btn != null);
            yield return Shot("pause-menu");
            if (btn)
            {
                var pp = ButtonLineProblems(btn, false, out var pd);
                Check($"pause at {Screen.width}x{Screen.height}: the Mods button lines up with the list", pp == "", pp + " | " + pd);
            }
            if (btn)
            {
                bool flag0 = _wsFlag.Value; int level0 = _wsLevel.Value;
                btn.onClick.Invoke();
                yield return WaitFor(() => WinOpen(w), 3f);
                yield return Frames(3);
                Check("pause: the Mods button hides the pause menu and opens the Mods window (not the in-game menu)", WinOpen(w) && !pm.IsShowingPauseMenu() && !ModMenu.IsOpen(player),
                    $"window {WinOpen(w)}, pause {pm.IsShowingPauseMenu()}, menu {ModMenu.IsOpen(player)}");
                Check("mods window (world): player 1 on the authority gets This world (shown) and All worlds", string.Join("|", TabsOf(w)) == "This world|All worlds" && CurrentTab(w) == "This world",
                    $"{string.Join("|", TabsOf(w))}, current {CurrentTab(w)}");
                var mods = ModList(w);
                Check("mods window (This world): lists the world page, not the PC-wide ones", mods.Contains("Self-test world") && !mods.Contains("Self-test"), string.Join(" | ", mods));
                var hint = Hint(w);
                Check("mods window (This world): ends with the mods menu keys", hint && hint.text.Contains("F2"), hint ? hint.text : "no hint line");
                yield return PickMod(w, "Self-test world");
                var rows = RowNames(w);
                Check("mods window (This world): the activation switch is the first row, then the page's rows",
                    rows.FirstOrDefault() == "Row: ST active" && rows.Contains("Row: ST world flag") && rows.Contains("Row: ST world level"), string.Join(" | ", rows));
                var wh = WHeader(w, "ST world header");
                Check("mods window (This world): a header row shows and is not selectable", wh && !wh.GetComponentInChildren<Selectable>(true));
                var act = WRow<UIOptionsMenuSettingSelection>(w, "ST active");
                Check("mods window (This world): the switch shows that the mod is on", act && act.GetCurrentOption() == 1 && _wc.IsActivated, act ? act.GetCurrentOption().ToString() : "no row");
                yield return Shot("mods-window-this-world");

                var fr = WRow<UIOptionsMenuSettingSelection>(w, "ST world flag");
                var lr = WRow<UIOptionsMenuSettingSlider>(w, "ST world level");
                int level1 = level0 == 4 ? 6 : 4;
                if (fr) fr.OnSelectedIndexMoved(1);
                if (lr) lr.slider.value = level1;
                yield return Frames(2);
                Check("mods window (This world): editing world rows leaves the WorldSettings alone until Apply", fr && lr && _wsFlag.Value == flag0 && _wsLevel.Value == level0,
                    $"flag {_wsFlag.Value}, level {_wsLevel.Value}");
                var all = WinButtons(w).FirstOrDefault(b => b.name.StartsWith("Tab ") && Txt(b) == "All worlds");
                if (all) all.onClick.Invoke();
                yield return Frames(3);
                mods = ModList(w);
                Check("mods window: the All worlds tab lists the PC-wide pages", CurrentTab(w) == "All worlds" && mods.Contains("Self-test") && !mods.Contains("Self-test world"),
                    $"current {CurrentTab(w)}: {string.Join(" | ", mods)}");
                yield return Shot("mods-window-all-worlds");
                yield return Press(w, "Apply Button");
                yield return WaitFor(() => !WinOpen(w), 3f);
                yield return Frames(3);
                Check("mods window: Apply writes WorldSetting.Value, edits kept across tabs", _wsFlag.Value == !flag0 && _wsLevel.Value == level1, $"flag {_wsFlag.Value}, level {_wsLevel.Value} (wanted {!flag0}, {level1})");
                Check("mods window: closing goes back to the game, not to the pause menu", !WinOpen(w) && !pm.IsShowingPauseMenu());

                // the pause button closes the window and doesn't open the pause menu over it
                pm.TogglePauseMenu(pc);
                yield return WaitFor(() => pm.IsShowing(), 3f);
                yield return Frames(3);
                btn = FindButton(pm.transform, "Mods");
                if (btn) btn.onClick.Invoke();
                yield return WaitFor(() => WinOpen(w), 3f);
                yield return Frames(3);
                bool opened = WinOpen(w);
                pm.TogglePauseMenu(pc);
                yield return Frames(3);
                Check("pause: the pause button closes the Mods window without opening the pause menu", opened && !WinOpen(w) && !pm.IsShowingPauseMenu(),
                    $"opened {opened}, window {WinOpen(w)}, pause {pm.IsShowingPauseMenu()}");
            }
            if (WinOpen(w)) yield return Press(w, "Discard Button");
            if (pm.IsShowingPauseMenu()) pm.HidePauseMenu(pm.playerController);
            yield return WaitFor(() => gi.IsPlayerControllerInputEnabled(pc) == in0, 3f);
            yield return Frames(3);
            Check("pause: all closed, input back, game not paused", !WinOpen(w) && !w.bPauseInput && !pm.IsShowingPauseMenu() && !pm.bPauseInput && gi.IsPlayerControllerInputEnabled(pc) == in0,
                $"input {gi.IsPlayerControllerInputEnabled(pc)} (baseline {in0})");
            Skip("pause: player 2 (split screen) or an online client gets only All worlds", "hands-on");
        }

        // ================================================================== activation confirm dialog (Mods window)
        private static bool DialogUp(UICanvas w) => w && w.GetComponentsInChildren<Transform>(false).Any(t => t.name == "Confirm");

        private IEnumerator ConfirmChecks()
        {
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null || _wsActive == null) yield break;
            var pc = (PlayerController)player.GameController;
            var pm = UnitySingleton<UIPauseMenuCanvas>.Instance;
            var w = Win();
            if (!pm || !w) { Check("confirm: pause canvas and Mods window exist", false); yield break; }
            _wsActive.Value = false;
            yield return Frames(2);
            pm.TogglePauseMenu(pc);
            yield return WaitFor(() => pm.IsShowing(), 3f);
            yield return Frames(3);
            var btn = FindButton(pm.transform, "Mods");
            if (btn) btn.onClick.Invoke();
            yield return WaitFor(() => WinOpen(w), 3f);
            yield return Frames(3);
            yield return PickMod(w, "Self-test world");
            var act = WRow<UIOptionsMenuSettingSelection>(w, "ST active");
            Check("confirm: the activation row shows the switch off", act && act.GetCurrentOption() == 0, act ? act.GetCurrentOption().ToString() : "no row");
            if (act) act.OnSelectedIndexMoved(1);
            yield return Frames(2);
            yield return Press(w, "Apply Button");
            yield return Frames(3);
            Check("confirm: Apply with the switch pending on shows the dialog, window still open", DialogUp(w) && WinOpen(w), $"dialog {DialogUp(w)}, window {WinOpen(w)}");
            Check("confirm: nothing is applied while the dialog shows", !_wsActive.Value);
            var body = w.GetComponentsInChildren<TMP_Text>(false).FirstOrDefault(t => t.name == "Body");
            Check("confirm: the dialog shows the mod's text", body && body.text.Contains("ST confirm text"), body ? body.text : "no body");
            var cancelB = WinButtons(w).FirstOrDefault(b => b.name == "Cancel Button");
            var onB = WinButtons(w).FirstOrDefault(b => b.name == "Turn on Button");
            Check("confirm: both buttons exist, Cancel is selected", cancelB && onB && w.GetSelected() == cancelB.gameObject, $"selected {(w.GetSelected() ? w.GetSelected().name : "none")}");
            yield return Shot("confirm-dialog");
            // LB/RB and the window's Apply do nothing meanwhile
            yield return Press(w, "Apply Button");
            yield return Frames(2);
            Check("confirm: the window's own Apply does nothing under the dialog", DialogUp(w) && WinOpen(w) && !_wsActive.Value);
            if (cancelB) cancelB.onClick.Invoke();
            yield return Frames(3);
            Check("confirm: Cancel closes the dialog, keeps the window and the value off", !DialogUp(w) && WinOpen(w) && !_wsActive.Value, $"dialog {DialogUp(w)}, window {WinOpen(w)}, value {_wsActive.Value}");
            act = WRow<UIOptionsMenuSettingSelection>(w, "ST active");
            Check("confirm: the pending edit is kept (the switch still shows on)", act && act.GetCurrentOption() == 1, act ? act.GetCurrentOption().ToString() : "no row");
            yield return Press(w, "Apply Button");
            yield return Frames(3);
            Check("confirm: Apply again asks again", DialogUp(w));
            pm.TogglePauseMenu(pc);   // the pause button (Esc, Start) is the dialog's Cancel
            yield return Frames(3);
            Check("confirm: the pause button cancels the dialog only", !DialogUp(w) && WinOpen(w) && !_wsActive.Value, $"dialog {DialogUp(w)}, window {WinOpen(w)}");
            yield return Press(w, "Apply Button");
            yield return Frames(3);
            onB = WinButtons(w).FirstOrDefault(b => b.name == "Turn on Button");
            if (onB) onB.onClick.Invoke();
            yield return WaitFor(() => !WinOpen(w), 3f);
            yield return Frames(3);
            Check("confirm: Turn on applies the value and closes the window", _wsActive.Value && !WinOpen(w) && !DialogUp(w), $"value {_wsActive.Value}, window {WinOpen(w)}");

            // an Apply with the switch already on, or with other edits only, doesn't ask
            if (pm.IsShowingPauseMenu()) pm.HidePauseMenu(pm.playerController);
            yield return Frames(3);
            pm.TogglePauseMenu(pc);
            yield return WaitFor(() => pm.IsShowing(), 3f);
            yield return Frames(3);
            btn = FindButton(pm.transform, "Mods");
            if (btn) btn.onClick.Invoke();
            yield return WaitFor(() => WinOpen(w), 3f);
            yield return Frames(3);
            yield return PickMod(w, "Self-test world");
            var fr = WRow<UIOptionsMenuSettingSelection>(w, "ST world flag");
            if (fr) fr.OnSelectedIndexMoved(1);
            yield return Frames(2);
            yield return Press(w, "Apply Button");
            yield return Frames(3);
            Check("confirm: an Apply that doesn't switch the mod on goes through without the dialog", !WinOpen(w) && !DialogUp(w));

            // ConfirmChanges: with it set, changing any other world setting asks first, with "Apply" instead of "Turn on"
            bool flagBefore = _wsFlag.Value;
            _wc.ConfirmChanges("ST change text");
            if (pm.IsShowingPauseMenu()) pm.HidePauseMenu(pm.playerController);
            yield return Frames(3);
            pm.TogglePauseMenu(pc);
            yield return WaitFor(() => pm.IsShowing(), 3f);
            yield return Frames(3);
            btn = FindButton(pm.transform, "Mods");
            if (btn) btn.onClick.Invoke();
            yield return WaitFor(() => WinOpen(w), 3f);
            yield return Frames(3);
            yield return PickMod(w, "Self-test world");
            fr = WRow<UIOptionsMenuSettingSelection>(w, "ST world flag");
            if (fr) fr.OnSelectedIndexMoved(1);   // a direction: +1 cycles the two-option row
            yield return Frames(2);
            yield return Press(w, "Apply Button");
            yield return Frames(3);
            body = w.GetComponentsInChildren<TMP_Text>(false).FirstOrDefault(t => t.name == "Body");
            Check("confirm changes: changing a world setting asks, with the mod's text, nothing applied yet",
                  DialogUp(w) && body && body.text.Contains("ST change text") && _wsFlag.Value == flagBefore,
                  $"dialog {DialogUp(w)}, body '{(body ? body.text : "none")}', value {_wsFlag.Value}");
            var dlgT = w.GetComponentsInChildren<Transform>(false).FirstOrDefault(t => t.name == "Confirm");
            var dlgNames = dlgT ? dlgT.GetComponentsInChildren<Button>(false).Select(b => b.name).ToList() : new List<string>();
            Check("confirm changes: the dialog's button says Apply, not Turn on", dlgNames.Contains("Apply Button") && !dlgNames.Contains("Turn on Button"), string.Join(", ", dlgNames));
            yield return Shot("confirm-changes-dialog");
            // the dialog's buttons live under its "Confirm" root; the window has its own "Apply Button"
            var dlg = w.GetComponentsInChildren<Transform>(false).FirstOrDefault(t => t.name == "Confirm");
            var dApply = dlg ? dlg.GetComponentsInChildren<Button>(false).FirstOrDefault(b => b.name == "Apply Button") : null;
            if (dApply) dApply.onClick.Invoke();
            yield return WaitFor(() => !WinOpen(w), 3f);
            yield return Frames(3);
            Check("confirm changes: the dialog's Apply writes the value", _wsFlag.Value != flagBefore && !DialogUp(w), $"value {_wsFlag.Value}, found dialog Apply {(dApply != null)}");
            _wc.ConfirmChanges(null);
            _wsFlag.Value = false;
            if (WinOpen(w)) yield return Press(w, "Discard Button");
            if (pm.IsShowingPauseMenu()) pm.HidePauseMenu(pm.playerController);
            yield return Frames(3);
            Skip("confirm: controller (A, B, left/right) and keyboard (Enter, Esc) on the dialog; the look", "hands-on");
        }

        private IEnumerator ConsoleChecks()
        {
            var gi = UnitySingleton<GameInstance>.Instance;
            Check("console: a duplicate Add returns false", !ModConsole.Add(this, "selftest_echo", "dup", c => { }));
            _echo = null;
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");   // 2.5 must still parse as 2.5
                DebugLogConsole.ExecuteCommand("selftest_echo 1,2.5 (3 4) p1");
            }
            finally { Thread.CurrentThread.CurrentCulture = old; }
            Check("console: ExecuteCommand ran the handler", _echo != null);
            if (_echo != null)
            {
                var a = _echo.Args;
                Info("console: args [" + string.Join(" ; ", a) + $"], player {_echo.Player}, name {_echo.Name}");
                Check("console: args are 1, 2.5, 3, 4 (split on spaces and commas, parentheses dropped)", a.Count >= 4 && a[0] == "1" && a[1] == "2.5" && a[2] == "3" && a[3] == "4", string.Join(" ; ", a));
                Check("console: the trailing p1 is removed from Args and Player is local player 1", a.Count == 4 && _echo.Player != null && _echo.Player.LocalIndex == 0, $"{a.Count} args, player {_echo.Player}");
                Check("console: TryFloat parses with the invariant culture even under de-DE", _echo.TryFloat(1, out var f) && Mathf.Approximately(f, 2.5f), f.ToString(CultureInfo.InvariantCulture));
                Vector3 v3; bool okV = _echo.TryVector3(1, out v3);
                Check("console: TryInt(0) and TryVector3(1) parse", _echo.TryInt(0, out var iv) && iv == 1 && okV && v3 == new Vector3(2.5f, 3f, 4f), v3.ToString());
                Check("console: Name is the command name", _echo.Name == "selftest_echo", _echo.Name);
            }
            ModConsole.Print("[selftest] console print works");

            // The game's own F6 handler (yasirkula's popup) is skipped; the toolkit's window replaces it.
            var upd = HarmonyLib.AccessTools.Method(typeof(GameInstance), "UpdateInGameConsole");
            var patches = upd != null ? HarmonyLib.Harmony.GetPatchInfo(upd) : null;
            Check("console: the game's own F6 handler is skipped (prefix on GameInstance.UpdateInGameConsole)",
                patches != null && patches.Prefixes.Any(x => x.owner == "cwan.moddingtoolkit.console"), patches == null ? "no patches" : string.Join(", ", patches.Prefixes.Select(x => x.owner)));

            // The window is internal: driven by reflection (this test is never released).
            var tb = HarmonyLib.AccessTools.TypeByName("ModdingToolkit.ConsoleBehaviour");
            var tf = HarmonyLib.AccessTools.TypeByName("ModdingToolkit.ConsoleFeature");
            var tl = HarmonyLib.AccessTools.TypeByName("ModdingToolkit.ConsoleLog");
            var beh = tb != null ? HarmonyLib.AccessTools.Property(tb, "Instance")?.GetValue(null, null) : null;
            var run = tf != null ? HarmonyLib.AccessTools.Method(tf, "RunTyped") : null;
            Check("console: the window behaviour, RunTyped and the log exist", beh != null && run != null && tl != null);
            if (beh == null || run == null || tl == null) yield break;
            Func<bool> isOpen = () => (bool)HarmonyLib.AccessTools.Property(tb, "WindowOpen").GetValue(null, null);
            Action<string> type = line => run.Invoke(null, new object[] { line });
            Func<List<string>> lines = () =>
            {
                var res = new List<string>();
                foreach (var x in (System.Collections.IList)HarmonyLib.AccessTools.Field(tl, "Lines").GetValue(null)) res.Add(HarmonyLib.Traverse.Create(x).Field("Text").GetValue<string>());
                return res;
            };
            Func<string, List<string>> after = echo => { var l = lines(); int i = l.LastIndexOf("> " + echo); return i < 0 ? null : l.Skip(i + 1).ToList(); };

            var pc = LocalPc();
            bool in0 = gi.IsPlayerControllerInputEnabled(pc), vis0 = Cursor.visible, kb0 = Rewired.ReInput.controllers.Keyboard.enabled;
            var lock0 = Cursor.lockState;
            Info($"console: before opening: input {in0}, cursor visible {vis0}, {lock0}, Rewired keyboard {kb0}");
            HarmonyLib.AccessTools.Method(tb, "Open").Invoke(beh, null);
            yield return Frames(3);
            Check("console: Open shows the window", isOpen());
            Check("console: while open the cursor is visible and not locked", Cursor.visible && Cursor.lockState != CursorLockMode.Locked, $"visible {Cursor.visible}, {Cursor.lockState}");
            Check("console: while open player 1's gameplay input is off", !gi.IsPlayerControllerInputEnabled(pc));
            Check("console: while open Rewired's keyboard and mouse are off (typing and clicks reach no game action)",
                !Rewired.ReInput.controllers.Keyboard.enabled && !Rewired.ReInput.controllers.Mouse.enabled);

            type("pos");
            yield return Frames(2);
            var outPos = after("pos");
            Check("console: a typed command is echoed and its reply shows", outPos != null && outPos.Any(t => t.StartsWith("tp ")), outPos == null ? "no echo" : string.Join(" | ", outPos.Take(3)));

            Debug.Log("<b>selftest bold</b> <color=red>red</color> <path>");
            yield return Frames(2);
            Check("console: rich-text tags are stripped, other angle brackets kept, shown once", lines().Count(t => t == "selftest bold red <path>") == 1, string.Join(" | ", lines().Where(t => t.Contains("selftest bold"))));
            L.LogInfo("selftest bepinex line 7f3a");
            yield return Frames(2);
            Check("console: a mod's BepInEx log line shows once", lines().Count(t => t.Contains("selftest bepinex line 7f3a")) == 1, string.Join(" | ", lines().Where(t => t.Contains("7f3a"))));

            StGame.OnWorkerThread(() => Debug.Log("[selftest] logged from a worker thread"));
            yield return Frames(2);
            if (StGame.GamePass && !lines().Contains("[selftest] logged from a worker thread"))
                Skip("console: a log line from another thread shows", "Game Pass: BepInEx's IL2CPP Unity log source doesn't get Unity log lines from other threads (they reach Player.log only); BepInEx's own log works from any thread");
            else Check("console: a log line from another thread shows", lines().Contains("[selftest] logged from a worker thread"));

            type("help selftest_echo");
            yield return Frames(2);
            var outHelp = after("help selftest_echo");
            Check("console: help lists a mod's command once, with its owner and no markup",
                outHelp != null && outHelp.Count(t => t.TrimStart().StartsWith("selftest_echo")) == 1 && outHelp.Any(t => t.Contains("[Toolkit SelfTest]")) && !outHelp.Any(t => t.Contains("<b>")),
                outHelp == null ? "no echo" : string.Join(" | ", outHelp.Take(4)));
            yield return Shot("console-open");

            // config: read, write, read back, restore, on a toolkit bool.
            var tk = (BaseUnityPlugin)PluginInstance("cwan.moddingtoolkit");
            var label = tk.Config[new ConfigDefinition("Display", "ShowModdedLabel")] as ConfigEntry<bool>;
            Check("config: the toolkit's Display.ShowModdedLabel entry exists", label != null);
            if (label != null)
            {
                bool orig = label.Value;
                string On(bool v) => v ? "true" : "false";
                try
                {
                    type("config cwan.moddingtoolkit ShowModdedLabel");
                    yield return Frames(2);
                    var o1 = after("config cwan.moddingtoolkit ShowModdedLabel");
                    Check("config: <mod> <key> reads the value", o1 != null && o1.Any(t => t.StartsWith("Display.ShowModdedLabel = " + On(orig))), o1 == null ? "no echo" : string.Join(" | ", o1.Take(3)));
                    type("config ModdingToolkit Display.ShowModdedLabel " + (orig ? "off" : "on"));
                    yield return Frames(2);
                    Check("config: <name> <Section.Key> <on|off> writes the ConfigEntry", label.Value == !orig, On(label.Value));
                    type("config cwan.moddingtoolkit showmoddedlabel");
                    yield return Frames(2);
                    var o2 = after("config cwan.moddingtoolkit showmoddedlabel");
                    Check("config: reading it back shows the new value", o2 != null && o2.Any(t => t.StartsWith("Display.ShowModdedLabel = " + On(!orig))), o2 == null ? "no echo" : string.Join(" | ", o2.Take(3)));
                    type("config cwan.moddingtoolkit ShowModdedLabel maybe");
                    yield return Frames(2);
                    var o3 = after("config cwan.moddingtoolkit ShowModdedLabel maybe");
                    Check("config: a value that isn't on/off is refused and changes nothing", label.Value == !orig && o3 != null && o3.Any(t => t.Contains("use on or off")), o3 == null ? "no echo" : string.Join(" | ", o3.Take(2)));
                    type("config cwan.moddingtoolkit ShowModdedLabel " + (orig ? "on" : "off"));
                    yield return Frames(2);
                    Check("config: writing the old value restores it", label.Value == orig, On(label.Value));
                }
                finally { label.Value = orig; }
            }

            type("config cwan.toolkitselftest");
            yield return Frames(2);
            var oList = after("config cwan.toolkitselftest");
            Check("config: <mod> lists global and per-world settings, the activation with its label",
                oList != null && oList.Any(t => t.TrimStart().StartsWith("Page.Choice = ")) && oList.Any(t => t.Contains("SelfTest.Flag") && t.Contains("[this world")) && oList.Any(t => t.Contains("Toolkit.Active") && t.Contains("ST active")),
                oList == null ? "no echo" : string.Join(" | ", oList.Take(12)));
            if (_wsFlag != null && _wc.CanEdit)
            {
                bool f0 = _wsFlag.Value;
                type("config cwan.toolkitselftest SelfTest.Flag " + (f0 ? "off" : "on"));
                yield return Frames(2);
                Check("config: player 1 on the host writes a per-world setting", _wsFlag.Value == !f0, _wsFlag.Value.ToString());
                _wsFlag.Value = f0;
            }

            // The activation's confirm rule. This copy can't call UseActivation(label, confirmOn) yet: set the text by reflection.
            object state = null;
            if (_wsActive != null && _wc.CanEdit)
            {
                var byFile = HarmonyLib.AccessTools.Field(HarmonyLib.AccessTools.TypeByName("ModdingToolkit.WorldFeature"), "ByFile")?.GetValue(null) as System.Collections.IDictionary;
                state = byFile != null && byFile.Contains(_wc) ? byFile[_wc] : null;
            }
            Check("config: the activation's per-file state is reachable for the confirm checks", state != null);
            if (state != null)
            {
                bool a0 = _wsActive.Value;
                string act0 = HarmonyLib.Traverse.Create(state).Field("ActivationConfirm").GetValue<string>();
                string chg0 = HarmonyLib.Traverse.Create(state).Field("ChangesConfirm").GetValue<string>();
                try
                {
                    HarmonyLib.Traverse.Create(state).Field("ActivationConfirm").SetValue("selftest confirm text");
                    _wsActive.Value = false;
                    type("config cwan.toolkitselftest Toolkit.Active on");
                    yield return Frames(2);
                    var c1 = after("config cwan.toolkitselftest Toolkit.Active on");
                    Check("config: turning a confirm activation on without confirm is refused, with its text and the hint",
                        !_wsActive.Value && c1 != null && c1.Contains("selftest confirm text") && c1.Any(t => t.Contains("Run it again with \"confirm\" at the end to turn it on.")),
                        c1 == null ? "no echo" : string.Join(" | ", c1.Take(3)));
                    type("config cwan.toolkitselftest Toolkit.Active on confirm");
                    yield return Frames(2);
                    Check("config: with confirm at the end it turns on", _wsActive.Value);
                    type("config cwan.toolkitselftest Toolkit.Active off");
                    yield return Frames(2);
                    Check("config: turning it off needs no confirm", !_wsActive.Value);

                    HarmonyLib.Traverse.Create(state).Field("ChangesConfirm").SetValue("selftest changes text");
                    bool f1 = _wsFlag.Value;
                    type("config cwan.toolkitselftest SelfTest.Flag " + (f1 ? "off" : "on"));
                    yield return Frames(2);
                    var c2 = after("config cwan.toolkitselftest SelfTest.Flag " + (f1 ? "off" : "on"));
                    Check("config: a change to a ChangesConfirm file's setting without confirm is refused, with its text and the hint",
                        _wsFlag.Value == f1 && c2 != null && c2.Contains("selftest changes text") && c2.Any(t => t.Contains("Run it again with \"confirm\" at the end to change it.")),
                        c2 == null ? "no echo" : string.Join(" | ", c2.Take(3)));
                    type("config cwan.toolkitselftest SelfTest.Flag " + (f1 ? "off" : "on") + " confirm");
                    yield return Frames(2);
                    Check("config: with confirm at the end the change is made", _wsFlag.Value == !f1);
                    _wsFlag.Value = f1;
                }
                finally
                {
                    HarmonyLib.Traverse.Create(state).Field("ActivationConfirm").SetValue(act0);
                    HarmonyLib.Traverse.Create(state).Field("ChangesConfirm").SetValue(chg0);
                    _wsActive.Value = a0;
                }
            }

            // The achievements mark is the toolkit's own: config shows it, never writes it.
            {
                var ach = HarmonyLib.AccessTools.TypeByName("ModdingToolkit.AchievementsFeature");
                var offBy = HarmonyLib.AccessTools.Field(ach, "offBy")?.GetValue(null);
                string mark0 = offBy == null ? null : HarmonyLib.Traverse.Create(offBy).Property("Value").GetValue<string>();
                type("config cwan.moddingtoolkit Achievements.OffBy selftest");
                yield return Frames(2);
                var m1 = after("config cwan.moddingtoolkit Achievements.OffBy selftest");
                string mark1 = offBy == null ? null : HarmonyLib.Traverse.Create(offBy).Property("Value").GetValue<string>();
                Check("config: the achievements mark (Achievements.OffBy) is read-only and stays as it was",
                    offBy != null && mark1 == mark0 && m1 != null && m1.Any(t => t.Contains("can't be changed")),
                    $"before '{mark0}', after '{mark1}', echo {(m1 == null ? "none" : string.Join(" | ", m1.Take(2)))}");
            }

            // A key name in any case: BepInEx's own parser is case-sensitive and would store no key.
            {
                var key = tk.Config[new ConfigDefinition("Console", "Key")] as ConfigEntry<KeyboardShortcut>;
                if (key == null) Check("config: the toolkit's Console.Key entry exists", false);
                else
                {
                    var k0 = key.Value;
                    try
                    {
                        type("config cwan.moddingtoolkit Console.Key f7");
                        yield return Frames(2);
                        Check("config: a lowercase key name (f7) sets that key", key.Value.MainKey == KeyCode.F7, key.Value.ToString());
                        type("config cwan.moddingtoolkit Console.Key f6 + leftcontrol");
                        yield return Frames(2);
                        var kt = after("config cwan.moddingtoolkit Console.Key f6 + leftcontrol");
                        // The console library refuses more than four arguments before config runs.
                        Check("config: a value with spaces and no quotes is refused and changes nothing", key.Value.MainKey == KeyCode.F7 && kt != null && kt.Any(t => t.Contains("doesn't take")), kt == null ? "no echo" : string.Join(" | ", kt.Take(2)));
                        type("config cwan.moddingtoolkit Console.Key \"f6 + leftcontrol\"");
                        yield return Frames(2);
                        Check("config: a key with a modifier, in lowercase, sets both", key.Value.MainKey == KeyCode.F6 && key.Value.Modifiers.Contains(KeyCode.LeftControl), key.Value.ToString());
                    }
                    finally { key.Value = k0; }
                }
            }

            HarmonyLib.AccessTools.Method(tb, "Close").Invoke(beh, null);
            yield return Frames(3);
            Check("console: Close hides the window", !isOpen());
            Check("console: Close gives player 1's gameplay input back", gi.IsPlayerControllerInputEnabled(pc) == in0, $"input {gi.IsPlayerControllerInputEnabled(pc)} (baseline {in0})");
            // With player 1 alive, Close leaves the cursor as the game's own rule has it (PlayerControllerInputManager: visible only
            // on mouse and keyboard with a menu wanting it; Confined when wanted, else Locked), not as it was at open.
            {
                var im = HarmonyLib.AccessTools.Method(HarmonyLib.AccessTools.TypeByName("ModdingToolkit.ConsoleGame"), "FirstInputManager")?.Invoke(null, null) as PlayerControllerInputManager;
                bool wanted = im != null && im.IsCursorVisible();
                bool mk = im != null && im.IsUsingMouseKeyboard();
                Check("console: Close leaves the cursor as the game's rule has it", im != null && Cursor.visible == (wanted && mk) && Cursor.lockState == (wanted ? CursorLockMode.Confined : CursorLockMode.Locked),
                    $"visible {Cursor.visible}, {Cursor.lockState}; game wants {wanted}, mouse+keyboard {mk} (at open: {vis0}, {lock0})");
            }
            Check("console: Close gives Rewired's keyboard back", Rewired.ReInput.controllers.Keyboard.enabled == kb0, Rewired.ReInput.controllers.Keyboard.enabled.ToString());
            Skip("console: the real F6 key, typing (Space, Esc), mouse selection, Ctrl+C/Ctrl+V, scrolling and the font", "hands-on");
        }

        private IEnumerator DebugChecks()
        {
            DebugScreen.Visible = true;
            Check("debug: Visible reads back true", DebugScreen.Visible);
            yield return new WaitForSecondsRealtime(2f);
            Check("debug: our AddSection callback was called", _secCalls > 0, _secCalls + " calls");
            Check("debug: our AddPlayerSection callback was called with the local player", _psCalls > 0 && _psPlayer != null && _psPlayer.IsLocal, $"{_psCalls} calls, player {_psPlayer}");
            yield return Shot("debug-screen");
            DebugScreen.Visible = false;
            yield return Frames(2);
            Check("debug: Visible reads back false", !DebugScreen.Visible);
            int s = _secCalls;
            yield return new WaitForSecondsRealtime(1f);
            Check("debug: callbacks stop while hidden", _secCalls == s, $"{_secCalls - s} calls while hidden");
            Skip("debug: F3 key toggles it; F3+C copies a tp line; two split-screen panels", "hands-on");
        }

        private IEnumerator ChannelChecks()
        {
            Check("channel: HostHasChannel is Present on the authority", _chan.HostHasChannel == PeerState.Present, _chan.HostHasChannel.ToString());
            Exception err = null;
            try { _chan.SendToHost(new byte[] { 1, 2, 3 }); _chan.SendToClients(new byte[] { 4, 5, 6 }); _chan.SendToHost(new byte[0]); }
            catch (Exception e) { err = e; }
            yield return Frames(3);
            Check("channel: offline sends are no-ops and don't throw", err == null, err?.Message);
            Check("channel: nothing is delivered back offline", _recv == 0, _recv + " received");
            Check("channel: HostToolkit is Present", Net.HostToolkit == PeerState.Present);
            Skip("channel: hello and traffic between a modded host and client; vanilla peer sees nothing", "hands-on, needs two machines");
        }

        // ================================================================== [SelfTest] Only

        /// <summary>
        /// A main-menu check that the Game Pass sign-in prompt can stop: with no Xbox user signed in the game keeps the prompt
        /// over the menu and the main page's content off, so a failure then is a SKIP with that reason. A pass is a pass.
        /// </summary>
        private static void CheckMenu(string what, bool ok, string detail = "")
        {
            if (!ok && StGame.SignInPromptUp()) { Skip(what, "Game Pass: the game's sign-in prompt is over the main menu (no Xbox user signed in); " + detail); return; }
            Check(what, ok, detail);
        }

        /// <summary>A transform's path from the root, each step marked when it's inactive itself.</summary>
        private static string ActivePath(Transform t)
        {
            var parts = new List<string>();
            for (; t; t = t.parent) parts.Insert(0, t.gameObject.activeSelf ? t.name : t.name + " [off]");
            return string.Join("/", parts);
        }

        /// <summary>A game version before 1.0 (0.9.x).</summary>
        private static bool Old => GameInfo.Version != null && GameInfo.Version < new Version(1, 0);

        protected override string SkipSection(string what)
        {
            var only = _only?.Value?.Trim();
            if (string.IsNullOrEmpty(only)) return null;
            return only.Split(',').Select(w => w.Trim()).Any(w => w.Length > 0 && what.Contains(w)) ? null : "Only = " + _only.Value;
        }
    }
}
