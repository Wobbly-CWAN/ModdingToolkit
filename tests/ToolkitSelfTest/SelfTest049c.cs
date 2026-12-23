// ToolkitSelfTest: the cheats switch, permissions and money (toolkit 0.4.9), on the main menu, offline and split-screen. What
// takes a second PC (a client's lists and reports) is in tests/TwoPcTest. With a Cheats Menu below 0.5.2 loaded, "money" is its
// own command, so the money command's checks are skipped. [SelfTest] Space = true also travels to Space (it saves the world).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using HawkNetworking;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string Money049 = "moddingtoolkit.money", Take049 = "moddingtoolkit.money.take", Cheats049 = "moddingtoolkit.cheats";

        // The one policy this test adds (policies can't be removed): every flag off means no opinion.
        private bool _polAdded, _polDenyTake, _polThrowOnMoney, _polDenyCheats, _polAllowMoney, _polAllowCheatsP2, _polDenyTakeP2;
        private ModPermissionAsk _polAsk;

        private void Policy049()
        {
            if (_polAdded) return;
            _polAdded = true;
            ModPermissions.AddPolicy(this, ask =>
            {
                _polAsk = ask;
                if (_polThrowOnMoney && ask.Capability == Money049) throw new InvalidOperationException("ST: a policy that throws");
                if (_polDenyTake && ask.Capability == Take049) return ModVerdict.Deny("ST: no taking");
                if (_polDenyTakeP2 && ask.Capability == Take049 && ask.Player.LocalIndex == 1) return ModVerdict.Deny("ST: no taking for p2");
                if (_polDenyCheats && ask.Capability == Cheats049) return ModVerdict.Deny("ST: no switching");
                if (_polAllowMoney && ask.Capability == Money049) return ModVerdict.Allow;
                if (_polAllowCheatsP2 && ask.Capability == Cheats049 && ask.Player.LocalIndex == 1) return ModVerdict.Allow;
                return ModVerdict.Abstain;
            });
        }

        /// <summary>Types a console line and returns what it printed.</summary>
        private static string Cmd049(string line)
        {
            var lines = new List<string>();
            var grab = StGame.HookUnityLog((msg, st, type) => lines.Add(msg));
            try { DebugLogConsole.ExecuteCommand(line); }
            finally { StGame.UnhookUnityLog(grab); }
            var all = string.Join("\n", lines.ToArray());
            Info("cheats: typed '" + line + "': " + all.Replace("\n", " / "));
            return all;
        }

        // A command's refusal: an error that says so.
        private static void Refused049(string what, string line, string expect)
        {
            var o = Cmd049(line);
            Check(what, o.Contains("ERROR: ") && o.Contains(expect), o);
        }

        private IEnumerator CheatsMenuChecks049()
        {
            if (OldCheatsMenu049()) Skip("cheats: on the main menu, money says there's no free-roam world", "Cheats Menu below 0.5.2 has money");
            else Refused049("cheats: on the main menu, money says there's no free-roam world", "money 5", "Not in a free-roam world.");
            Refused049("cheats: on the main menu, cheats on asks for a world", "cheats on", "Cheats are switched per world: load a world first.");
            Check("cheats: ModCheats.On is false on the main menu", !ModCheats.On);
            var can = ModPermissions.Can(null, Money049);
            Check("permissions: Can(null) is No", can.State == ModPermissionState.No, can.ToString());
            var grants = KitProbe.GrantsSelfCheck();
            Check("permissions: the list's encoding and parts (GrantsSelfCheck)", grants == "ok", grants);
            yield break;
        }

        private static string LogFile049()
        {
            try
            {
                using (var f = new FileStream(Path.Combine(Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new StreamReader(f)) return r.ReadToEnd();
            }
            catch (Exception e) { return "unreadable: " + e.Message; }
        }

        private static bool OldCheatsMenu049()
        {
            var v = PluginVersion("cwan.cheatsmenu");
            return v != null && Version.TryParse(v, out var parsed) && parsed < new Version(0, 5, 2);
        }

        private static int SaveMoney049(ModPlayer p) => ((PlayerController)p.GameController).GetPlayerPersistentData().MiscData.money;

        private IEnumerator CheatsChecks049()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("cheats: a local player", false); yield break; }
            yield return WaitFor(() => me.Money.HasValue, 30f);
            if (!me.Money.HasValue) { Check("cheats: player 1's money can be read", false); yield break; }
            var off = KitProbe.AchievementsMark();
            string mark = off.Value;
            bool wasOn = ModCheats.On;
            int money0 = me.Money.Value;
            bool oldCm = OldCheatsMenu049();
            Policy049();
            try
            {
                // 1. who owns the names
                var help = Cmd049("help money");
                var line = help.Split('\n').FirstOrDefault(l => l.StartsWith("  money ")) ?? "";
                if (oldCm)
                {
                    Check("cheats: with Cheats Menu below 0.5.2, money stays its command", line.TrimEnd().EndsWith("[Cheats Menu]"), line);
                    Check("cheats: the log says why", LogFile049().Contains("stays Cheats Menu"));
                }
                else Check("cheats: money is the toolkit's", line.TrimEnd().EndsWith("[ModdingToolkit]"), line);
                var cheatsLine = Cmd049("help cheats").Split('\n').FirstOrDefault(l => l.StartsWith("  cheats ")) ?? "";
                Check("cheats: cheats is the toolkit's", cheatsLine.TrimEnd().EndsWith("[ModdingToolkit]"), cheatsLine);
                Check("cheats: another mod can't take money or cheats", !ModConsole.Add(this, "money", "x", c => { }) && !ModConsole.Add(this, "cheats", "x", c => { }));

                // 2. one switch per file
                bool threw = false;
                try { _wc.UseCheatsSwitch(); } catch (InvalidOperationException) { threw = true; }
                Check("cheats: UseCheatsSwitch after UseActivation throws", threw);

                // 3. cheats off
                if (ModCheats.On) Cmd049("cheats off");
                Check("cheats: off", !ModCheats.On);
                var can = ModPermissions.Can(me, Money049);
                Check("permissions: money is No while cheats are off", can.State == ModPermissionState.No && can.Reason.Contains("Cheats are off"), can.ToString());
                can = ModPermissions.Can(me, Cheats049);
                Check("permissions: player 1 may switch cheats", can.State == ModPermissionState.Yes, can.ToString());
                can = ModPermissions.Can(me, "nope.x");
                Check("permissions: an unknown capability is No", can.State == ModPermissionState.No && can.Reason.Contains("No such capability"), can.ToString());
                if (!oldCm)
                {
                    int before = me.Money.Value;
                    Refused049("money: refused while cheats are off", "money 1234", "Cheats are off");
                    Check("money: and the balance is unchanged", me.Money == before, $"{before} -> {me.Money}");
                    var shown = Cmd049("money");
                    Check("money: alone, it shows the balance with cheats off", shown.Contains(before.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)), shown);
                }
                var state = Cmd049("cheats");
                Check("cheats: the state says off", state.Contains("Cheats are off"), state);

                // 4. unmarked: two steps
                if (!Achievements.Available) Skip("cheats: the confirm and the mark", "this version's achievements can't be blocked");
                else
                {
                    off.Value = "";
                    string root = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\');
                    string backups = Path.Combine(Path.GetDirectoryName(root), "CWAN-backups");
                    int slot = _wc.Slot;
                    Func<int> count = () => Directory.Exists(backups) ? Directory.GetDirectories(backups, "SaveSlot_" + slot + "-*").Length : 0;
                    int b0 = count(), cheatsChanged = 0, permsChanged = 0;
                    Action ch = () => cheatsChanged++, ph = () => permsChanged++;
                    var o = Cmd049("cheats on");
                    Check("cheats: in an unmarked world, cheats on asks first", o.Contains("for good") && o.Contains("Type cheats confirm") && !ModCheats.On && off.Value == "" && count() == b0,
                        $"{o}; on {ModCheats.On}, mark '{off.Value}', backups {b0} -> {count()}");
                    ModCheats.Changed += ch;
                    yield return Frames(3);
                    ModPermissions.Changed += ph;
                    try
                    {
                        Cmd049("cheats confirm");
                        Check("cheats: confirm switches on and marks the world", ModCheats.On && Achievements.OffReason.Contains("cwan.moddingtoolkit: cheats were turned on"), Achievements.OffReason);
                        Check("cheats: with one new backup", count() == b0 + 1, $"{b0} -> {count()}");
                        yield return WaitFor(() => permsChanged > 0, 1f);
                        Check("cheats: ModCheats.Changed fired once", cheatsChanged == 1, cheatsChanged + "x");
                        Check("permissions: Changed fired within 1 s", permsChanged > 0, permsChanged + "x");
                    }
                    finally { ModCheats.Changed -= ch; ModPermissions.Changed -= ph; }
                    o = Cmd049("cheats confirm");
                    Check("cheats: confirm when already on says so", o.Contains("already on"), o);
                    Cmd049("cheats off");
                    Check("cheats: off again, the mark stays", !ModCheats.On && off.Value != "", $"on {ModCheats.On}, mark '{off.Value}'");
                    Refused049("cheats: confirm with nothing pending", "cheats confirm", "Nothing to confirm");
                    o = Cmd049("cheats on");
                    Check("cheats: in a marked world, on at once", ModCheats.On && !o.Contains("Type cheats confirm"), o);
                    o = Cmd049("cheats on");
                    Check("cheats: on twice says already on", o.Contains("already on"), o);

                    // 5. the confirm runs out
                    off.Value = "";
                    KitProbe.CheatsConfirmSeconds = 1f;
                    Cmd049("cheats off");
                    Cmd049("cheats on");
                    yield return new WaitForSecondsRealtime(1.5f);
                    Refused049("cheats: a late confirm is refused", "cheats confirm", "too long ago");
                    Check("cheats: and they stay off", !ModCheats.On);
                    Cmd049("cheats on confirm");
                    Check("cheats: cheats on confirm does both", ModCheats.On && off.Value != "", $"on {ModCheats.On}, mark '{off.Value}'");
                    KitProbe.CheatsConfirmSeconds = 60f;
                }
                if (!ModCheats.On) Cmd049("cheats on confirm");
                Check("cheats: on for the money checks", ModCheats.On);

                // 6 and 7. the command
                if (oldCm) Skip("money: the command's checks", "Cheats Menu below 0.5.2 has money");
                else
                {
                    var o = Cmd049("money 1234");
                    Check("money: N sets", me.Money == 1234 && o.Contains("1,234"), $"{me.Money}; {o}");
                    Cmd049("money +100");
                    Check("money: +N adds", me.Money == 1334, $"{me.Money}");
                    Cmd049("money -34");
                    Check("money: -N takes", me.Money == 1300, $"{me.Money}");
                    o = Cmd049("money -999999");
                    Check("money: a take stops at 0 and says so", me.Money == 0 && o.Contains("took all 1,300"), $"{me.Money}; {o}");
                    Cmd049("money 10,000");
                    Check("money: 10,000", me.Money == 10000, $"{me.Money}");
                    Cmd049("money 1_000");
                    Check("money: 1_000", me.Money == 1000, $"{me.Money}");
                    Cmd049("money \"" + me.Name + "\" 77");
                    Check("money: by my own name", me.Money == 77, $"{me.Money}");

                    int before = me.Money.Value;
                    foreach (var bad in new[] { new[] { "money abc", "money 500" }, new[] { "money 1.5", "money 500" }, new[] { "money +", "money 500" },
                        new[] { "money +0", "Nothing to change" }, new[] { "money 99999999999", "At most" }, new[] { "money Nobody 5", "No player 'Nobody'" },
                        new[] { "money 5 p3", "There is no local player p3" } })
                        Refused049("money: '" + bad[0] + "' is refused", bad[0], bad[1]);
                    Check("money: refusals leave the balance", me.Money == before, $"{before} -> {me.Money}");
                }

                // 8. the API
                ModMoneyResult r = null;
                int calls = 0;
                Action<ModMoneyResult> done = x => { r = x; calls++; };
                me.SetMoney(this, int.MaxValue - 10, done);
                calls = 0;
                me.AddMoney(this, 100, done);
                Check("money API: an add stops at int.MaxValue, done once before the call returns", calls == 1 && r.Status == ModMoneyStatus.Done && r.Before == int.MaxValue - 10 && r.After == int.MaxValue,
                    $"{calls}x {r}");
                me.SetMoney(this, -1, done);
                Check("money API: a negative set is Failed", r.Status == ModMoneyStatus.Failed, r.ToString());
                r = null;
                bool apiThrew = false;
                try { me.AddMoney(null, 5, done); } catch (Exception e) { apiThrew = true; Info("money API: " + e); }
                Check("money API: a null mod is Failed, not an exception", !apiThrew && r != null && r.Status == ModMoneyStatus.Failed, r?.ToString() ?? "no result");
                me.AddMoney(this, 0, done);
                Check("money API: adding 0 is Unchanged", r.Status == ModMoneyStatus.Unchanged, r.ToString());
                Check("money API: Money is the save's money", me.Money == SaveMoney049(me), $"{me.Money} vs {SaveMoney049(me)}");

                // 9. the counter. The HUD plays each change as its own +N/-N popup, one after another, and sets the number
                // when that popup ends (UIPlayerBasedGameplayMoney queues them; about 1 s each). Steps 6-8 queued about ten
                // in one frame, so let it catch up first, then time one change on its own.
                // Cheats Menu's Infinite money draws ∞ instead of the number for local players, so there is nothing to read.
                Func<bool> drawn = () => CounterText049()?.Contains("∞") == true;
                const string OtherCounter = "another mod draws the money counter (∞)";
                string queued = me.Money.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                yield return WaitFor(() => drawn() || Digits049(CounterText049()) == queued, 30f);
                if (drawn()) Skip("money: the counter catches up with the earlier changes", OtherCounter);
                else Check("money: the counter catches up with the earlier changes", Digits049(CounterText049()) == queued, $"counter '{CounterText049()}', money {queued}");
                me.SetMoney(this, 4321);
                float t9 = Time.realtimeSinceStartup;
                yield return WaitFor(() => drawn() || Digits049(CounterText049()) == "4321", 5f);
                if (drawn()) Skip("money: the counter shows the new value", OtherCounter);
                else Check("money: the counter shows the new value", Digits049(CounterText049()) == "4321", $"counter '{CounterText049()}' after {Time.realtimeSinceStartup - t9:F1} s");

                // 10. the policy
                me.SetMoney(this, 100);
                _polDenyTake = true;
                can = ModPermissions.Can(me, Take049);
                Check("permissions: a policy's Deny is No with its reason", can.State == ModPermissionState.No && can.Reason == "ST: no taking", can.ToString());
                if (!oldCm)
                {
                    Refused049("permissions: money -5 refused by the policy", "money -5", "ST: no taking");
                    Refused049("permissions: money 0 is a take too", "money 0", "ST: no taking");
                    Cmd049("money +5");
                    Check("permissions: money +5 still works", me.Money == 105, $"{me.Money}");
                }
                _polDenyTake = false;

                _polThrowOnMoney = true;
                using (var log = new LogCapture(true))
                {
                    var a = ModPermissions.Can(me, Money049);
                    var b = ModPermissions.Can(me, Money049);
                    int n = log.Lines.Count(l => l.Contains("permission policy failed"));
                    Check("permissions: a throwing policy is no opinion, logged once", a.State == ModPermissionState.Yes && b.State == ModPermissionState.Yes && n == 1, $"{a}, {b}, {n} lines");
                }
                _polThrowOnMoney = false;

                _polDenyCheats = true;
                can = ModPermissions.Can(me, Cheats049);
                Check("permissions: a policy can't stop the host's player 1 switching cheats", can.State == ModPermissionState.Yes, can.ToString());
                _polDenyCheats = false;

                ModPermissions.Can(me, Money049);
                var ask = _polAsk;
                Check("permissions: what a policy is asked", ask != null && ask.Player.Equals(me) && ask.Capability == Money049 && ask.NeedsCheats && ask.Audience == ModAudience.Everyone && ask.Targets.Count == 0,
                    ask == null ? "never asked" : $"{ask.Player}, {ask.Capability}, cheats {ask.NeedsCheats}, {ask.Audience}, {ask.Targets.Count} targets");

                _polAllowMoney = true;
                Cmd049("cheats off");
                can = ModPermissions.Can(me, Money049);
                Check("permissions: no policy overrides cheats off", can.State == ModPermissionState.No, can.ToString());
                _polAllowMoney = false;
                Cmd049("cheats on confirm");

                int nulls = 0;
                try { ModPermissions.AddPolicy(null, a => ModVerdict.Abstain); } catch (ArgumentNullException) { nulls++; }
                try { ModPermissions.AddPolicy(this, null); } catch (ArgumentNullException) { nulls++; }
                Check("permissions: AddPolicy refuses nulls", nulls == 2, nulls + " of 2");

                // 11. Space
                var space = BindConfig("SelfTest", "Space", false, "Also check money in Space (needs a world with the astronaut training done; travelling saves it).");
                if (space.Value) yield return SpaceMoney049(oldCm);
            }
            finally
            {
                _polDenyTake = _polThrowOnMoney = _polDenyCheats = _polAllowMoney = false;
                KitProbe.CheatsConfirmSeconds = 60f;
                me = Net.LocalPlayers.FirstOrDefault();
                if (me != null) me.SetMoney(this, money0);
                if (ModCheats.On != wasOn) Cmd049(wasOn ? "cheats on confirm" : "cheats off");
                off.Value = mark;
            }
        }

        private IEnumerator SpaceMoney049(bool oldCm)
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (!ModWorld.CanTravel(me, WorldKind.Space)) { Skip("money: in Space", "no trip to Space from here"); yield break; }
            yield return TripAndWait049(me, WorldKind.Space);
            if (ModWorld.Kind != WorldKind.Space) yield break;
            me = Net.LocalPlayers.FirstOrDefault();
            yield return WaitFor(() => me.Money.HasValue, 30f);
            if (!ModCheats.On) Cmd049("cheats on confirm");
            int before = me.Money ?? 0;
            if (!oldCm)
            {
                var o = Cmd049("money +100");
                Check("money: in Space, +100 changes the Space balance and says so", me.Money == before + 100 && o.Contains("Space money"), $"{before} -> {me.Money}; {o}");
                me.SetMoney(this, before);
                SpaceMoney0410();
            }
            yield return TripAndWait049(me, WorldKind.Island);
        }

        // Every gate the toolkit's Travel (Travel.cs Blocked/Ready) and the game's local-player join
        // (LocalPlayerManager.IsLocalPlayerAbleToJoin, ClientRequestLocalPlayerJoin) look at; "" when none holds.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string TripBlockers049()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            var pc = me?.GameController as PlayerController;
            if (pc == null) return "no local player";
            var b = new List<string>();
            var ch = pc.GetPlayerCharacter();
            if (!ch) b.Add("no character");
            else
            {
                if (ch.IsDead()) b.Add("dead");
                var rag = ch.GetRagdollController();
                if (rag && rag.IsKnockedout()) b.Add("knocked out");
            }
            if (me.InCutscene == true) b.Add("character in a cutscene");
            if (!pc.IsAllowedToRespawn()) b.Add("not allowed to respawn");
            var wm = UnitySingleton<WorldMissionManager>.GetRawInstance();
            if (wm && wm.IsPlayingCutscene(pc)) b.Add("mission cutscene for player 1");
            if (wm && wm.IsACutscenePlaying()) b.Add("a mission cutscene is playing (no joins)");
            var net = HawkNetworkManager.DefaultInstance;
            if (net != null && !net.IsJoinable()) b.Add("session not joinable");
            var emp = pc.GetPlayerControllerEmployment();
            if (emp && !emp.CanWork() && !emp.IsAlreadyOnAJob()) b.Add("employment: can't work, not on a job");
            var t = UnityEngine.Object.FindObjectOfType<WobblySceneTransition>();
            if (!t) b.Add("no scene transition"); else if (t.networkObject == null) b.Add("transition not on the network");
            var ui = pc.GetPlayerBasedUI();
            if (!ui || !ui.GetUIPromptCanvas()) b.Add("no prompt canvas");
            return string.Join(", ", b.ToArray());
        }

        // After a trip: 5 s for chunks, then up to 180 s until no gate holds (logged every 10 s), then 5 s more.
        private IEnumerator SettleAfterTrip049(WorldKind to)
        {
            float t0 = Time.realtimeSinceStartup, nextLog = 0f;
            yield return new WaitForSecondsRealtime(5f);
            string why = TripBlockers049();
            while (why.Length > 0 && Time.realtimeSinceStartup - t0 < 180f)
            {
                if (Time.realtimeSinceStartup >= nextLog) { Info($"money: in {to}, waiting for the game ({Time.realtimeSinceStartup - t0:0} s): {why}"); nextLog = Time.realtimeSinceStartup + 10f; }
                yield return new WaitForSecondsRealtime(1f);
                why = TripBlockers049();
            }
            Info($"money: in {to}, the game settled after {Time.realtimeSinceStartup - t0:0} s" + (why.Length > 0 ? "; still: " + why : ""));
            yield return new WaitForSecondsRealtime(5f);
        }

        // The toolkit's trip: the game asks Yes/No first.
        private IEnumerator TripAndWait049(ModPlayer me, WorldKind to)
        {
            var result = ModWorld.Travel(me, to);
            float tr = Time.realtimeSinceStartup;
            while (result == ModTravelResult.NotNow && Time.realtimeSinceStartup - tr < 90f)
            {
                yield return new WaitForSecondsRealtime(3f);
                me = Net.LocalPlayers.FirstOrDefault();
                result = ModWorld.Travel(me, to);
            }
            if (Time.realtimeSinceStartup - tr > 1f) Info($"money: the trip to {to} answered {result} after {Time.realtimeSinceStartup - tr:0} s of NotNow");
            Check($"money: the trip to {to} starts", result == ModTravelResult.Started, result == ModTravelResult.Started ? "Started" : $"{result}; holding it back: {TripBlockers049()}");
            if (result != ModTravelResult.Started) yield break;
            Func<UnityEngine.UI.Button> yes = () => UnityEngine.Object.FindObjectsOfType<UIPlayerBasedPromptBasicPrompt>()
                .SelectMany(p => p.GetComponentsInChildren<UnityEngine.UI.Button>()).FirstOrDefault(b => b && b.isActiveAndEnabled && b.interactable);
            yield return WaitFor(() => yes() != null, 10f);
            var button = yes();
            Check($"money: the trip to {to} asks first", button != null);
            if (button == null) yield break;
            button.onClick.Invoke();
            yield return WaitFor(() => ModWorld.Kind == to && ModWorld.IsFreeRoam && Net.LocalPlayers.Count > 0, 180f);
            Check($"money: arrived in {to}", ModWorld.Kind == to && ModWorld.IsFreeRoam, ModWorld.Kind.ToString());
            yield return SettleAfterTrip049(to);
        }

        private static string Digits049(string s) => s == null ? "" : new string(s.Where(char.IsDigit).ToArray());

        // The top-right money counter of local player 1.
        private static string CounterText049()
        {
            foreach (var h in Resources.FindObjectsOfTypeAll<UIPlayerBasedGameplayMoney>())
            {
                if (!h || !h.gameObject.scene.IsValid()) continue;
                var owner = h.playerController;
                if (owner == null || !owner.IsLocal() || owner.GetLocalPlayerid() != 0) continue;
                var t = h.moneyText;
                return t ? t.text : null;
            }
            return null;
        }

        private IEnumerator CheatsSplitChecks049()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("money split-screen: a local player", false); yield break; }
            var off = KitProbe.AchievementsMark();
            string mark = off.Value;
            bool wasOn = ModCheats.On;
            int? money0 = p1.Money;
            int? money2 = null;
            bool oldCm = OldCheatsMenu049();
            Policy049();
            var joined = new Outcome();
            try
            {
                yield return JoinLocalPlayer(joined);
                Check("money split-screen: a second local player joins", joined.Ok, ViewportRects());
                if (!joined.Ok) yield break;
                yield return WaitFor(() => Net.LocalPlayers.Count > 1 && Net.LocalPlayers[1].Money.HasValue, 30f);
                var p2 = Net.LocalPlayers.Count > 1 ? Net.LocalPlayers[1] : null;
                if (p2 == null || !p2.Money.HasValue) { Check("money split-screen: player 2's money can be read", false); yield break; }
                p1 = Net.LocalPlayers[0];
                money2 = p2.Money;
                if (!ModCheats.On) Cmd049("cheats on confirm");

                if (!oldCm)
                {
                    var list = Cmd049("money");
                    Check("money split-screen: money lists both", list.Contains("(p1)") && list.Contains("(p2)"), list);
                    int before1 = p1.Money.Value;
                    Cmd049("money 777 p2");
                    Check("money split-screen: money 777 p2 sets player 2 only", p2.Money == 777 && p1.Money == before1, $"p1 {before1} -> {p1.Money}, p2 {p2.Money}");
                    if (!string.Equals(p1.Name, p2.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        var o = Cmd049("money \"" + p2.Name + "\" 770");
                        Check("money split-screen: by name from player 1", p2.Money == 770, $"{p2.Money}; {o}");
                    }
                    else Refused049("money split-screen: two players of one name", "money \"" + p1.Name + "\" 5", "matches 2 players");
                }

                var can = ModPermissions.Can(p2, Cheats049);
                Check("permissions split-screen: player 2 may not switch cheats", can.State == ModPermissionState.No && can.Reason == "Only the host's player 1 can do that.", can.ToString());
                Refused049("permissions split-screen: cheats off p2 is refused", "cheats off p2", "Only the host's player 1 can do that.");
                _polAllowCheatsP2 = true;
                can = ModPermissions.Can(p2, Cheats049);
                Check("permissions split-screen: a policy can allow player 2", can.State == ModPermissionState.Yes, can.ToString());
                _polAllowCheatsP2 = false;

                if (!oldCm)
                {
                    p1.SetMoney(this, 500);
                    p2.SetMoney(this, 500);
                    _polDenyTakeP2 = true;
                    Refused049("permissions split-screen: money -1 p2 is refused", "money -1 p2", "ST: no taking for p2");
                    Cmd049("money -1");
                    Check("permissions split-screen: money -1 works for player 1", p1.Money == 499 && p2.Money == 500, $"p1 {p1.Money}, p2 {p2.Money}");
                    _polDenyTakeP2 = false;
                }
            }
            finally
            {
                _polAllowCheatsP2 = _polDenyTakeP2 = false;
                var locals = Net.LocalPlayers;
                if (locals.Count > 1 && money2.HasValue) locals[1].SetMoney(this, money2.Value);
                if (locals.Count > 0 && money0.HasValue) locals[0].SetMoney(this, money0.Value);
                if (ModCheats.On != wasOn) Cmd049(wasOn ? "cheats on confirm" : "cheats off");
                off.Value = mark;
            }
            yield return DropJoinedPlayers();
        }
    }
}
