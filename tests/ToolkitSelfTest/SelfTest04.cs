// ToolkitSelfTest: checks for the members added in ModdingToolkit 0.4.0 (patch groups, ModSafe and LogOnce, ModWorld,
// ModScope, ActiveHere, player and peer lookups, and loaded per-world values the setting doesn't accept).
// The patch-group checks run last: their failing groups add a note to this mod's settings page and a debug screen section,
// which the earlier checks read.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using IngameDebugConsole;
using ModdingToolkit;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string PaeGuid = "cwan.playableareaexpansion";
        private static readonly string[] BadLines = { "OutOfRange = 50", "Garbage = notanumber", "NotInList = Delta", "LateBound = 50", "InRange = 7" };

        private readonly List<string> _worldEvents = new List<string>();
        private readonly List<string> _kindInUnloading = new List<string>();
        private string _kindInMenuUndo;
        private WorldSetting<int> _wsOutOfRange, _wsGarbage, _wsInRange;
        private WorldSetting<string> _wsNotInList;
        private ModScope _menuScope; private int _menuScopeUndos; private int _menuScopeEndedAt = -1;
        private int _activeTrue, _activeFalse;
        private bool _islandDocksAtLoaded;
        private int _islandScenesAtLoaded = -1, _islandScenesLater = -1;

        private IEnumerator CountIslandScenesLater() { yield return new WaitForSecondsRealtime(3f); _islandScenesLater = IslandExtraScenes(); }

        private static int IslandExtraScenes()
        {
            int n = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var sc = SceneManager.GetSceneAt(i);
                if (sc.isLoaded && sc.name.StartsWith("WobblyIsland_") && !sc.name.Contains(",")) n++;   // not map chunks
            }
            return n;
        }

        private void Awake04()
        {
            Reg("ModWorld events", () =>
            {
                ModWorld.Loaded += k =>
                {
                    if (k == WorldKind.Island)
                    {
                        var d = SceneManager.GetSceneByName("WobblyIsland_Docks"); _islandDocksAtLoaded = d.IsValid() && d.isLoaded;
                        _islandScenesAtLoaded = IslandExtraScenes();
                        StartCoroutine(CountIslandScenesLater());
                    }
                    _worldEvents.Add("Loaded " + k);
                    Info($"ModWorld.Loaded {k} t={Time.realtimeSinceStartup:F1}");
                };
                ModWorld.Unloading += k => { _worldEvents.Add("Unloading " + k); _kindInUnloading.Add(k + " saw " + ModWorld.Kind); Info($"ModWorld.Unloading {k} t={Time.realtimeSinceStartup:F1}, Kind reads {ModWorld.Kind}"); };
            });
            Reg("WorldConfig.Bind(acceptable values)", () =>
            {
                _wsOutOfRange = _wc.Bind("Bad", "OutOfRange", 5, "Out of range in the file.", new AcceptableValueRange<int>(0, 10));
                _wsGarbage = _wc.Bind("Bad", "Garbage", 3, "Not a number in the file.");
                _wsInRange = _wc.Bind("Bad", "InRange", 5, "A good value in the file: shows the file was read.", new AcceptableValueRange<int>(0, 10));
                _wsNotInList = _wc.Bind("Bad", "NotInList", "Alpha", "Not one of the choices in the file.", new AcceptableValueList<string>(Choices));
                _wc.ActiveHereChanged += v => { if (v) _activeTrue++; else _activeFalse++; };
            });
        }

        /// <summary>Values the settings don't accept, put into the world's file by PrepareWorldFile04, as they load.</summary>
        private IEnumerator WorldFileValueChecks04()
        {
            string file = System.IO.Path.GetFullPath(SaveGameManager.Instance.GetFullSavePath() + "/GameSaves/SaveSlot_" + SaveSlot.Value + "/Mods/" + Guid + ".cfg");
            Check("world values: a good value in the same section loads from the file (so the checks below read it)", _wsInRange.Value == 7, _wsInRange.Value.ToString());
            Check("world values: an out-of-range value in the file loads as the default, not clamped", _wsOutOfRange.Value == 5, _wsOutOfRange.Value.ToString());
            Check("world values: an unreadable value loads as the default", _wsGarbage.Value == 3, _wsGarbage.Value.ToString());
            Check("world values: a value not in the list loads as the default", _wsNotInList.Value == "Alpha", _wsNotInList.Value);
            var late2 = _wc.Bind("Bad", "LateBound", 5, "Bound after the world loaded.", new AcceptableValueRange<int>(0, 10));
            Check("world values: a setting bound in a loaded world checks the file's value too", late2.Value == 5, late2.Value.ToString());
            _wsOutOfRange.Value = 50;
            Check("world values: setting a value out of range still clamps", _wsOutOfRange.Value == 10, _wsOutOfRange.Value.ToString());
            _wsOutOfRange.Value = 5;
            yield return new WaitForSecondsRealtime(1.5f);
            string text = File.Exists(file) ? File.ReadAllText(file) : "";
            Check("world values: the file got the value that was set, and values that weren't set stay as they were",
                text.Contains("OutOfRange = 5") && !text.Contains("OutOfRange = 50") && text.Contains("Garbage = notanumber") && text.Contains("NotInList = Delta") && text.Contains("LateBound = 50"), file);

        }

        /// <summary>Before the world loads: puts values the settings don't accept into the slot's file, as a hand edit would.</summary>
        private void PrepareWorldFile04()
        {
            try
            {
                string root = SaveGameManager.Instance.GetFullSavePath();
                string dir = System.IO.Path.GetFullPath(root + "/GameSaves/SaveSlot_" + SaveSlot.Value + "/Mods");
                string file = System.IO.Path.Combine(dir, Guid + ".cfg");
                string text = File.Exists(file) ? File.ReadAllText(file) : "";
                if (text.Contains("[Bad]")) { Info("0.4: the world file already has a [Bad] section"); return; }
                Directory.CreateDirectory(dir);
                File.WriteAllText(file, text + (text.Length == 0 || text.EndsWith("\n") ? "" : "\n") + "[Bad]\n" + string.Join("\n", BadLines) + "\n");
                Info("0.4: wrote values the settings don't accept into " + file);
            }
            catch (Exception e) { Check("0.4: writing the bad values into the world file", false, e.Message); }
        }

        // ================================================================== main menu

        private IEnumerator MenuChecks04()
        {
            Check("ModWorld: Available", ModWorld.Available);
            yield return WaitFor(() => ModWorld.Kind == WorldKind.MainMenu, 10f);
            Check("ModWorld: Kind is MainMenu on the main menu", ModWorld.Kind == WorldKind.MainMenu, ModWorld.Kind.ToString());
            Check("ModWorld: not free roam and not freemode on the main menu", !ModWorld.IsFreeRoam && !ModWorld.IsFreemode);
            Check("ModWorld: Loaded(MainMenu) fired once from boot", _worldEvents.Count(e => e == "Loaded MainMenu") == 1, string.Join(", ", _worldEvents));

            // A scope begun here ends when the main menu unloads; checked in the world.
            _menuScope = ModScope.Begin(this, "main menu scope");
            _menuScope.OnEnd(() => { _menuScopeUndos++; _menuScopeEndedAt = _worldEvents.Count; _kindInMenuUndo = ModWorld.Kind.ToString(); });

            // ModSafe and LogOnce
            Check("ModSafe.Run returns true when the action works", ModSafe.Run(this, "st ok", () => { }));
            Check("ModSafe.Run returns false and doesn't throw when it throws", !ModSafe.Run(this, "st throw", () => throw new InvalidOperationException("st")));
            ModSafe.Run(this, "st throw", () => throw new InvalidOperationException("st"));
            Check("ModSafe.FailureCount counts every failure", ModSafe.FailureCount(this, "st throw") == 2, ModSafe.FailureCount(this, "st throw").ToString());
            ModSafe.Report(this, "st report", new InvalidOperationException("st"));
            ModSafe.Report(this, "st report", null);
            Check("ModSafe.Report counts like Run and doesn't throw, even without an exception", ModSafe.FailureCount(this, "st report") == 2, ModSafe.FailureCount(this, "st report").ToString());
            Check("ModSafe.Get returns the value, or the fallback when it throws",
                ModSafe.Get(this, "st get", () => 7, -1) == 7 && ModSafe.Get<int>(this, "st get fail", () => throw new Exception("st"), -1) == -1);
            Check("LogOnce logs the first time only", Log.LogOnce("st key", "[selftest] LogOnce line") && !Log.LogOnce("st key", "[selftest] LogOnce line again"));
            Log.ResetOnce("st key");
            Check("ResetOnce lets the key log again", Log.LogOnce("st key", "[selftest] LogOnce line after reset", LogLevel.Info));
        }

        // ================================================================== in the world

        private IEnumerator WorldChecks04()
        {
            // ModWorld and its events
            Check("ModWorld: Kind is Island in the world", ModWorld.Kind == WorldKind.Island, ModWorld.Kind.ToString());
            Check("ModWorld: free roam on the island", ModWorld.IsFreeRoam);
            yield return WaitFor(() => ModWorld.IsFreemode, 3f);
            Check("ModWorld: freemode on the island", ModWorld.IsFreemode);
            Check("ModWorld: SaveSlot is the loaded slot", ModWorld.SaveSlot == SaveSlot.Value, $"{ModWorld.SaveSlot} vs {SaveSlot.Value}");
            int um = _worldEvents.IndexOf("Unloading MainMenu"), li = _worldEvents.IndexOf("Loaded Island");
            Check("ModWorld: inside Unloading, Kind still reads the world that's ending", _kindInUnloading.Contains("MainMenu saw MainMenu") && _kindInUnloading.All(x => x.Split(' ')[0] == x.Split(' ')[2]), string.Join(", ", _kindInUnloading));
            Check("ModWorld: a scope's undo at unload still sees the world that's ending", _kindInMenuUndo == "MainMenu", _kindInMenuUndo);
            // Since the last main menu: earlier sections (direct IP hosts a world and leaves it) add their own pairs before.
            var sinceMenu = _worldEvents.Skip(_worldEvents.LastIndexOf("Loaded MainMenu") + 1).ToList();
            Check("ModWorld: from the main menu, Unloading(MainMenu), then Loaded(Island), each once", sinceMenu.SequenceEqual(new[] { "Unloading MainMenu", "Loaded Island" }), string.Join(", ", _worldEvents));
            var docks = SceneManager.GetSceneByName("WobblyIsland_Docks");
            if (docks.IsValid() && docks.isLoaded) Check("ModWorld: Loaded(Island) came once the Docks scene was in", _islandDocksAtLoaded);
            else Info("0.4: no Docks scene on this build; Loaded(Island) came after the island's loading settled");
            Check("ModWorld: Loaded(Island) came once all the island's extra scenes were in (none arrived in the 3 s after)", _islandScenesAtLoaded > 0 && _islandScenesAtLoaded == _islandScenesLater, $"{_islandScenesAtLoaded} at Loaded, {_islandScenesLater} 3 s later");
            Check("ModScope: a scope begun on the main menu ended at its Unloading, once", _menuScope != null && _menuScope.Ended && _menuScopeUndos == 1 && _menuScopeEndedAt == um + 1, $"undos {_menuScopeUndos}, at event {_menuScopeEndedAt} (unloading was {um})");
            Skip("ModWorld: Kind in Space, the arcade lobby and arcade games");

            // ModScope by hand
            var order = new List<int>();
            var s = ModScope.Begin(this, "plain");
            var go = s.Add(new GameObject("st-scope-object"));
            s.OnEnd(() => order.Add(1)); s.OnEnd(() => order.Add(2));
            Check("ModScope: not ended before End", !s.Ended && go != null);
            s.End(); s.End();
            yield return Frames(2);
            Check("ModScope: End runs the undos newest first, once, and destroys what was added", s.Ended && order.SequenceEqual(new[] { 2, 1 }) && go == null, string.Join(",", order));
            int late = 0; s.OnEnd(() => late++);
            var go2 = s.Add(new GameObject("st-scope-late"));
            yield return Frames(2);
            Check("ModScope: what's added to an ended scope is undone at once", late == 1 && go2 == null);

            // ActiveHere and a scope tied to it
            bool wasActive = _wsActive.Value;
            if (wasActive) { _wsActive.Value = false; yield return WaitFor(() => !_wc.ActiveHere, 2f); yield return new WaitForSecondsRealtime(0.5f); }
            int t0 = _activeTrue;
            _wsActive.Value = true;
            yield return WaitFor(() => _wc.ActiveHere, 2f);
            Check("ActiveHere: true when loaded, switched on and in free roam", _wc.ActiveHere && _wc.IsActivated && ModWorld.IsFreeRoam);
            yield return WaitFor(() => _activeTrue > t0, 2f);
            Check("ActiveHereChanged: raised true once when switched on", _activeTrue == t0 + 1, $"{_activeTrue - t0}x");
            var order2 = new List<int>();
            var hs = ModScope.Begin(_wc, "while active");
            var go3 = hs.Add(new GameObject("st-scope-active"));
            hs.OnEnd(() => order2.Add(1));
            int f0 = _activeFalse;
            _wsActive.Value = false;
            yield return WaitFor(() => _activeFalse > f0, 2f);
            yield return Frames(2);
            Check("ActiveHere: false once the mod is switched off in the world", !_wc.ActiveHere);
            Check("ActiveHereChanged: raised false when switched off", _activeFalse == f0 + 1, $"{_activeFalse - f0}x");
            Check("ModScope: a scope begun with the file ends when it stops being active here", hs.Ended && order2.Count == 1 && go3 == null);
            Check("ModScope: Begin(file) while not active here starts ended", ModScope.Begin(_wc, "inactive").Ended);
            _wsActive.Value = wasActive;
            yield return Frames(2);

            // Values the settings don't accept, loaded from the file. On Game Pass the toolkit replaced the file at the load: a
            // slot folder without SlotInfo.sav reads as an abandoned world's (the world is in the Xbox cloud until step 8).
            if (StGame.GamePass)
            {
                Skip("world values: values the settings don't accept load from the world's file as the default, and a value set is written back",
                    "Game Pass: the world is in the Xbox cloud, so the slot folder has no SlotInfo.sav and the toolkit replaces the world's file at every load, until step 8's local saves");
                _wsOutOfRange.Value = 50;
                Check("world values: setting a value out of range still clamps", _wsOutOfRange.Value == 10, _wsOutOfRange.Value.ToString());
                _wsOutOfRange.Value = 5;
            }
            else yield return WorldFileValueChecks04();

            // Players and peers
            var me = Net.LocalPlayers.FirstOrDefault();
            var pc = LocalPc();
            Check("Net.PlayerFor: the local controller gives local player 1", me != null && pc != null && Equals(Net.PlayerFor(pc), me), $"{Net.PlayerFor(pc)} vs {me}");
            Check("Net.PlayerFor: null and non-controllers give null", Net.PlayerFor(null) == null && Net.PlayerFor("not a controller") == null);
            Check("Net.PlayerById: finds the player by NetworkId", me != null && Equals(Net.PlayerById(me.NetworkId), me));
            Check("Net.PlayerById: an unknown id gives null", Net.PlayerById(uint.MaxValue - 7) == null);
            Check("ModPlayer.Peer: null for this machine's player", me != null && me.Peer == null);
            Check("ModPlayer.HasMod: this machine's player has the self-test and the toolkit, and not a made-up mod",
                me != null && me.HasMod(Guid) && me.HasMod("cwan.moddingtoolkit") && !me.HasMod("cwan.no-such-mod"));
            Check("Net.HostHasMod: offline, this machine is the host", Net.HostHasMod(Guid) && !Net.HostHasMod("cwan.no-such-mod") && !Net.HostHasMod(null));
            Skip("ModPeer.HasMod, ModPlayer.Peer and Net.HostHasMod for remote machines", "two-PC test");
        }

        // ================================================================== patch groups (last)

        [MethodImpl(MethodImplOptions.NoInlining)] private static int T1() => 1;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int T2() => 2;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int T3() => 3;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int T4() => 4;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int T5() => 5;
        [MethodImpl(MethodImplOptions.NoInlining)] private static int T6() => 6;
        private static void Plus100(ref int __result) => __result += 100;

        private static void PatchPlus(PatchGroup g, string target) =>
            g.Harmony.Patch(g.Method(typeof(SelfTest), target), postfix: new HarmonyMethod(typeof(SelfTest), nameof(Plus100)));

        private IEnumerator PatchGroupChecks04()
        {
            Check("PatchesActive: true for a mod with AutoPatch off", PatchesActive);

            var good = ModPatches.Group(this, "ST good", g => PatchPlus(g, nameof(T1)));
            Check("ModPatches.Group: a working group is on and its patch works", good.Active && good.Error == null && T1() == 101, $"T1 {T1()}, {good}");
            Check("ModPatches.Group: its Harmony id is <guid>.<name>", good.Harmony.Id == Guid + ".st-good", good.Harmony.Id);

            var bad = ModPatches.Group(this, "ST bad", g => { PatchPlus(g, nameof(T2)); g.Method(typeof(SelfTest), "NoSuchMethod"); });
            Check("ModPatches.Group: a group with a missing method is off, with the reason", !bad.Active && bad.Error != null && bad.Error.Contains("NoSuchMethod"), bad.Error);
            Check("ModPatches.Group: the failed group's earlier patch was removed", T2() == 2 && !bad.Harmony.GetPatchedMethods().Any(), $"T2 {T2()}");
            Check("ModPatches.Group: the working group is untouched by the failure", good.Active && T1() == 101);

            var parent = ModPatches.Group(this, "ST parent", g => { PatchPlus(g, nameof(T3)); g.Optional("ST child", c => c.Type("No.Such.Type")); });
            var child = parent.Children.FirstOrDefault();
            Check("PatchGroup.Optional: a failing child is off and the parent stays on", parent.Active && child != null && !child.Active && T3() == 103, $"{parent}; {child}");
            Check("PatchGroup.Optional: the child's id is under the parent's", child != null && child.Harmony.Id == Guid + ".st-parent.st-child", child?.Harmony.Id);

            PatchGroup child2 = null;
            var parent2 = ModPatches.Group(this, "ST parent2", g => { child2 = g.Optional("ST child2", c => PatchPlus(c, nameof(T4))); throw new InvalidOperationException("st boom"); });
            Check("PatchGroup.Optional: a parent that fails after its child takes the child down", !parent2.Active && child2 != null && !child2.Active && T4() == 4, $"{parent2}; {child2}; T4 {T4()}");

            var names = ModPatches.Of(this).Select(g => g.Name).Where(n => !n.StartsWith("ST5 ", StringComparison.Ordinal)).ToList();   // 0.5.0's own groups
            Check("ModPatches.Of: lists the groups in order", names.SequenceEqual(new[] { "ST good", "ST bad", "ST parent", "ST child", "ST parent2", "ST child2" }), string.Join(", ", names));

            var lateChild = parent2.Optional("ST late child", c => PatchPlus(c, nameof(T4)));
            Check("PatchGroup.Optional: a child added after its parent failed starts off and never runs", !lateChild.Active && (lateChild.Error ?? "").Contains("is off") && T4() == 4, $"{lateChild}; T4 {T4()}");
            string Dup(string name) { try { ModPatches.Group(this, name, g => { }); return null; } catch (ArgumentException e) { return e.Message; } }
            var dup1 = Dup("ST good"); var dup2 = Dup("st GOOD");
            Check("ModPatches.Group: a second group with the same name (any case) is refused", dup1 != null && dup2 != null, dup1 ?? "accepted");
            PatchGroup dotted = null; string dottedErr = null;
            try { dotted = ModPatches.Group(this, "ST parent.ST child", g => { }); } catch (Exception e) { dottedErr = e.GetType().Name + ": " + e.Message; }
            Check("ModPatches.Group: a dotted name doesn't take a child's Harmony id", dotted != null && dotted.Active && dotted.Harmony.Id != child.Harmony.Id, dottedErr ?? dotted.Harmony.Id);
            bool ranDup = false; PatchGroup dupChild = null; string dupErr = null;
            try { dupChild = parent.Optional("ST child", c => ranDup = true); } catch (Exception e) { dupErr = e.GetType().Name + ": " + e.Message; }
            Check("PatchGroup.Optional: a second child with the same name is off and never runs, and its parent stays on",
                dupChild != null && !dupChild.Active && !ranDup && (dupChild.Error ?? "").Contains("Harmony id") && parent.Active && !parent.Children.Contains(dupChild),
                dupErr ?? $"{dupChild}; error '{dupChild?.Error}'; parent {parent.Active}");
            // Another owner already patching with the id the group would get (another mod's Harmony instance).
            var foreign = new Harmony(Guid + ".st-foreign");
            bool ranForeign = false; PatchGroup clashed = null; string clashErr = null; int t3During = 0;
            try
            {
                foreign.Patch(AccessTools.Method(typeof(SelfTest), nameof(T6)), postfix: new HarmonyMethod(typeof(SelfTest), nameof(Plus100)));
                try { clashed = ModPatches.Group(this, "ST foreign", g => ranForeign = true); } catch (Exception e) { clashErr = e.GetType().Name + ": " + e.Message; }
                t3During = T6();
            }
            finally { foreign.UnpatchSelf(); }
            Check("ModPatches.Group: an id that already has another owner's patches gives an off group that never runs",
                clashed != null && !clashed.Active && !ranForeign && (clashed.Error ?? "").Contains("already has patches") && clashed.Harmony.Id != Guid + ".st-foreign"
                && !ModPatches.Of(this).Contains(clashed), clashErr ?? $"{clashed}; error '{clashed?.Error}'; id {clashed?.Harmony.Id}");
            Check("ModPatches.Group: the other owner's patch was left alone, and is gone after it unpatched", t3During == 106 && T6() == 6, $"during {t3During}, after {T6()}");

            // The automatic patches' group, through the internal entry ToolkitMod uses (all-or-nothing on the given instance).
            var def = AccessTools.Method(typeof(ModPatches), "Default");
            var dg = def?.Invoke(null, new object[] { this, new Harmony(Guid + ".defaulttest"), (Action<Harmony>)(h =>
            {
                h.Patch(AccessTools.Method(typeof(SelfTest), nameof(T5)), postfix: new HarmonyMethod(typeof(SelfTest), nameof(Plus100)));
                throw new InvalidOperationException("st default fails");
            }) }) as PatchGroup;
            Check("ToolkitMod's automatic patches: one failure removes all of them", dg != null && !dg.Active && T5() == 5 && dg.Harmony.Id == Guid + ".defaulttest", $"{dg}; T5 {T5()}");

            // A released mod on the default group: PAE 1.0.0, deployed beside the self-test by the run script.
            if (PluginInstance(PaeGuid) is ToolkitMod paeMod)
            {
                var groups = ModPatches.Of(paeMod);
                Check("released PAE: its automatic patches are one group that's on", groups.Count == 1 && groups[0].Active && paeMod.PatchesActive, string.Join("; ", groups));
                Check("released PAE: its patches keep the GUID as the Harmony id", Harmony.GetAllPatchedMethods().Any(m => Harmony.GetPatchInfo(m)?.Owners.Contains(PaeGuid) == true));
                string log = ReadLog();
                Check("released PAE: no 'border stays vanilla' line", log != null && !log.Contains("border stays vanilla"), log == null ? "log unreadable" : "");
            }
            else Skip("released PAE beside the toolkit", "PAE not deployed in this run");

            // The status shows up in the console's mods command.
            var lines = new List<string>();
            var grab = StGame.HookUnityLog((msg, st, type) => lines.Add(msg));
            try { DebugLogConsole.ExecuteCommand("mods"); } finally { StGame.UnhookUnityLog(grab); }
            string all = string.Join("\n", lines);
            Check("mods command: lists the groups that are off, with the reason", all.Contains("off: ST bad") && all.Contains("NoSuchMethod") && all.Contains("off: ST parent > ST child"), all.Length > 600 ? all.Substring(0, 600) : all);
            Check("mods command: doesn't list groups that are on", !all.Contains("off: ST good") && !all.Contains("off: ST parent ("));
            yield return Shot("patch-groups-debug");
        }

        private static string ReadLog()
        {
            try
            {
                var path = System.IO.Path.Combine(Paths.BepInExRootPath, "LogOutput.log");
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs)) return r.ReadToEnd();
            }
            catch { return null; }
        }
    }
}
