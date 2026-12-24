// TwoPcTest's cheats and money cases: the client types on its own PC, joined to the host. The host switches cheats and stands in
// for house rules with its own policy. PeerMode = oldhost or vanillahost: the client drives alone against a host that runs
// tests/NetPartner with toolkit 0.4.8, or with no toolkit.
#if !OLDCLIENT
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace TwoPcTest
{
    public partial class TwoPc
    {
        private const string MoneyCap = "moddingtoolkit.money", TakeCap = "moddingtoolkit.money.take", CmdChannel = "cwan.moddingtoolkit.cmd";

        private bool _denyTakeForClient;   // host
        private DateTime _savedAt, _slotWritten;   // client, from saved-set to saved-check

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SetUpCheats()
        {
            ModPermissions.AddPolicy(this, ask => _denyTakeForClient && Net.IsAuthority && !ask.Player.IsLocal && ask.Capability == TakeCap
                ? ModVerdict.Deny("TwoPc: no taking")
                : ModVerdict.Abstain);
        }

        /// <summary>Types a console line and returns what it printed.</summary>
        private static string Type(string line)
        {
            var lines = new List<string>();
            Application.LogCallback grab = (msg, st, type) => lines.Add(msg);
            Application.logMessageReceived += grab;
            try { DebugLogConsole.ExecuteCommand(line); }
            finally { Application.logMessageReceived -= grab; }
            var all = string.Join("\n", lines.ToArray());
            Info("cheats: typed '" + line + "': " + all.Replace("\n", " / "));
            return all;
        }

        /// <summary>Test setup: changes this PC's player's money through the game alone (no command, so no mark and no report).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RawMoney(ModPlayer p, int delta) => ((PlayerController)p.GameController).GetPlayerControllerEmployment().UpdateMoney(delta);

        private static string SlotInfoPath() =>
            SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\') + "/GameSaves/SaveSlot_" + ModWorld.SaveSlot + "/SlotInfo.sav";

        // ================================================================== host

        private IEnumerator HostCheats()
        {
            Type("cheats off");
            Check("cheats: off on the host", !ModCheats.On);
            yield return Step("cheats-off");

            if (Type("cheats on").Contains("Type cheats confirm")) Type("cheats confirm");
            Check("cheats: on on the host", ModCheats.On);
            using (var log = new LogCapture(true))
            {
                yield return Step("allowed");
                Func<bool> reported = () => log.Lines.Exists(l => l.Contains("reported by") && l.Contains("money -500"));
                yield return WaitFor(reported, 3f);
                Check("cheats: the host logs the client's report", reported(), string.Join(" | ", log.Lines.FindAll(l => l.Contains("[cmd]")).ToArray()));
            }

            _denyTakeForClient = true;
            yield return Step("refused");
            _denyTakeForClient = false;

            yield return Step("add-confirm");
            yield return Step("saved-set");
            var o = new Outcome();
            yield return ClientRejoin(o, 10f);
            Check("cheats: the client rejoins", o.Ok, $"{o.Seconds:F0} s");
            yield return Step("saved-check", "", 90f);

            Type("cheats off");
            Check("cheats: off again on the host", !ModCheats.On);
            yield return Step("off-again");
        }

        // ================================================================== client

        private IEnumerator ClientCheats(string name)
        {
            var o = new Outcome();
            yield return Until(() => Me != null && Me.Money.HasValue, 30f, o);
            var me = Me;
            if (me == null || !me.Money.HasValue) { Check($"client {name}: own money can be read", false); yield break; }
            switch (name)
            {
                case "cheats-off":
                {
                    // The host's cheats off comes through the world settings (flushed every 0.2 s), after this step's message; until then the
                    // commands section's Yes stands.
                    yield return WaitFor(() => !ModCheats.On && ModPermissions.Can(me, MoneyCap).State == ModPermissionState.No, 10f);
                    var can = ModPermissions.Can(me, MoneyCap);
                    Check("client cheats-off: money is No", can.State == ModPermissionState.No && can.Reason.Contains("Cheats are off"), can.ToString());
                    int m0 = me.Money.Value;
                    var text = Type("money -500");
                    Check("client cheats-off: money -500 is refused", text.Contains("Cheats are off") && me.Money == m0, $"{m0} -> {me.Money}; {text}");
                    var said = new Said();
                    yield return TypeAndWait("cheats on", 8f, said);
                    Check("client cheats-off: only the host can switch", said.Text.Contains(HostOnlyText), said.Text);
                    break;
                }
                case "allowed":
                {
                    yield return WaitFor(() => ModCheats.On && ModPermissions.Can(me, MoneyCap).State == ModPermissionState.Yes, 10f);
                    var can = ModPermissions.Can(me, MoneyCap);
                    Check("client allowed: cheats on and money Yes", ModCheats.On && can.State == ModPermissionState.Yes, $"{ModCheats.On}, {can}");
                    // A known balance to take from, below the game's 1,000-in-the-bank achievement; a raw game change, so the
                    // own world stays unmarked for add-confirm and nothing is reported to the host.
                    int start = me.Money.Value;
                    if (start < 600) RawMoney(me, 600 - start);
                    int m0 = me.Money.Value;
                    string mark0 = KitProbe.MyWorldMark();
                    Check("client allowed: there is money to take", m0 >= 600, $"{start} -> {m0}");
                    var text = Type("money -500");
                    Check("client allowed: money -500 takes from this PC's player", me.Money == Math.Max(0, m0 - 500) && text.Contains("\u2192"), $"{m0} -> {me.Money}; {text}");
                    Check("client allowed: taking never marks the own world", KitProbe.MyWorldMark() == mark0, $"'{mark0}' -> '{KitProbe.MyWorldMark()}'");
                    break;
                }
                case "refused":
                {
                    yield return WaitFor(() => ModPermissions.Can(me, TakeCap).State == ModPermissionState.No, 5f);
                    int m0 = me.Money.Value;
                    var text = Type("money -1");
                    Check("client refused: the host's rule refuses taking", text.Contains("TwoPc: no taking") && me.Money == m0, $"{m0} -> {me.Money}; {text}");
                    break;
                }
                case "add-confirm":
                {
                    string mark0 = KitProbe.MyWorldMark();
                    bool marked = !string.IsNullOrEmpty(mark0);
                    int m0 = me.Money.Value;
                    if (marked)
                    {
                        Skip("client add-confirm: the ask and the mark", "the own world was already marked");
                        Type("money +50");
                        Check("client add-confirm: money +50 adds", me.Money == m0 + 50, $"{m0} -> {me.Money}");
                    }
                    else
                    {
                        var text = Type("money +50");
                        Check("client add-confirm: money +50 asks first", text.Contains("To go ahead: money +50 confirm") && me.Money == m0 && KitProbe.MyWorldMark() == mark0, $"{m0} -> {me.Money}; {text}");
                        Type("money +50 confirm");
                        var mark = KitProbe.MyWorldMark();
                        Check("client add-confirm: confirm adds and marks the own world", me.Money == m0 + 50 && mark != null && mark.Contains("cwan.moddingtoolkit"), $"{m0} -> {me.Money}, mark '{mark}'");
                    }
                    var again = Type("money +5");
                    Check("client add-confirm: money +5 adds with no second ask", me.Money == m0 + 55 && !again.Contains("To go ahead"), $"{me.Money}; {again}");
                    break;
                }
                case "saved-set":
                {
                    var path = SlotInfoPath();
                    _savedAt = DateTime.UtcNow;
                    _slotWritten = File.GetLastWriteTimeUtc(path);
                    Type("money 4321");
                    Check("client saved-set: money 4321", me.Money == 4321, $"{me.Money}");
                    break;
                }
                case "saved-check":
                {
                    Check("client saved-check: the money is there after a rejoin", me.Money == 4321, $"{me.Money}");
                    int? disk = null;
                    bool read = false;
                    KitProbe.SlotMoneyOnDisk(ModWorld.SaveSlot, v => { disk = v; read = true; });
                    yield return WaitFor(() => read, 20f);
                    Check("client saved-check: the own slot on disk holds it", disk == 4321, read ? (disk.HasValue ? disk.Value.ToString() : "null") : "no answer");
                    var written = File.GetLastWriteTimeUtc(SlotInfoPath());
                    Check("client saved-check: SlotInfo.sav was written since", written > _slotWritten, $"{_slotWritten:O} -> {written:O}, set at {_savedAt:O}");
                    break;
                }
                case "off-again":
                {
                    yield return WaitFor(() => ModPermissions.Can(me, MoneyCap).State == ModPermissionState.No, 5f);
                    int m0 = me.Money.Value;
                    var text = Type("money -1");
                    Check("client off-again: refused once cheats are off", text.Contains("Cheats are off") && me.Money == m0, $"{m0} -> {me.Money}; {text}");
                    break;
                }
            }
        }

        // ================================================================== a client's own marked world (0.5.0, D109)

        private byte[] _ownCfg;   // client: the own slot's toolkit file before the test mark; null if there was none
        private bool _ownCfgKept;

        private IEnumerator HostOwnMark()
        {
            if (Achievements.OffInThisWorld) { Skip("ownmark: a client's own marked world", "the host's world is marked already"); yield break; }
            yield return Step("ownmark-clear");
            yield return Step("ownmark-set");
            // The join is what reads the mark from disk: the toolkit drops its cached value when the session changes.
            var o = new Outcome();
            yield return ClientRejoin(o, 10f);
            Check("ownmark: the client rejoins with its own slot marked", o.Ok, $"{o.Seconds:F0} s");
            yield return Step("ownmark-blocked", "", 90f);
            yield return Step("ownmark-restore");   // the commands and cheats cases need the client's slot unmarked
        }

        private static string OwnSlotCfg() => Path.Combine(Path.GetDirectoryName(SlotInfoPath()), "Mods", "cwan.moddingtoolkit.cfg");

        private static Type Feature(string name) => HarmonyLib.AccessTools.TypeByName("ModdingToolkit." + name);

        private static bool AllowHere(string name) =>
            (bool)HarmonyLib.AccessTools.Method(Feature("AchievementsFeature"), "Allow", new[] { typeof(string) }).Invoke(null, new object[] { name });

        private IEnumerator ClientOwnMark(string step)
        {
            const string Name = "COMPLETE_JOB_JELLY";   // only the decision is asked: nothing is granted
            if (step == "ownmark-set")
            {
                var cfg = OwnSlotCfg();
                _ownCfg = File.Exists(cfg) ? File.ReadAllBytes(cfg) : null;
                _ownCfgKept = true;
                var save = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\');
                var mark = HarmonyLib.AccessTools.Method(Feature("AchievementsFeature"), "MarkOnDisk",
                    new[] { typeof(string), typeof(string), typeof(int), typeof(string), typeof(string), typeof(bool) });
                bool wrote = (bool)mark.Invoke(null, new object[] { Path.GetDirectoryName(SlotInfoPath()), Path.GetDirectoryName(save), ModWorld.SaveSlot, Guid, "two-PC test", false });
                Check("client ownmark: the own slot is marked on disk", wrote && (KitProbe.MyWorldMark() ?? "").Contains(Guid), $"{wrote}, '{KitProbe.MyWorldMark()}'");
                yield break;
            }
            if (step == "ownmark-restore")
            {
                if (!_ownCfgKept) yield break;
                var cfg = OwnSlotCfg();
                if (_ownCfg != null) File.WriteAllBytes(cfg, _ownCfg);
                else if (File.Exists(cfg)) File.Delete(cfg);
                HarmonyLib.AccessTools.Method(Feature("AchievementsFeature"), "ForgetMine").Invoke(null, null);
                Check("client ownmark: the own slot's toolkit file is as before", !(KitProbe.MyWorldMark() ?? "").Contains(Guid), $"'{KitProbe.MyWorldMark()}'");
                yield break;
            }

            var waiting = HarmonyLib.AccessTools.Method(Feature("WorldFeature"), "WaitingForHost");
            yield return WaitFor(() => !(bool)waiting.Invoke(null, null), 30f);
            if (step == "ownmark-clear")
            {
                var mark = KitProbe.MyWorldMark();
                if (mark != "") { Skip("client ownmark: an unmarked slot on an unmarked host earns", mark == null ? "the own slot can't be read" : "the own slot is marked already: " + mark); yield break; }
                Check("client ownmark: an unmarked slot on an unmarked host earns", !Achievements.OffInThisWorld && AllowHere(Name), $"host's world off {Achievements.OffInThisWorld}");
                yield break;
            }

            using (var log = new LogCapture(true))
            {
                bool allowed = AllowHere(Name);
                Check("client ownmark: a marked slot blocks on an unmarked host", !allowed && !Achievements.OffInThisWorld, $"allowed {allowed}, host's world off {Achievements.OffInThisWorld}");
                var line = $"suppressed {Name}: this machine's own world is marked";
                Check("client ownmark: the log says it is the own world's mark", log.Lines.Exists(l => l.Contains(line)), string.Join(" | ", log.Lines.FindAll(l => l.Contains("[achievements]")).ToArray()));
            }
            var reads = HarmonyLib.AccessTools.Field(Feature("AchievementsFeature"), "MineReads");
            HarmonyLib.AccessTools.Method(Feature("AchievementsFeature"), "ForgetMine").Invoke(null, null);
            int before = (int)reads.GetValue(null);
            bool first = AllowHere(Name), second = AllowHere(Name);
            int added = (int)reads.GetValue(null) - before;
            Check("client ownmark: two checks read the slot once", !first && !second && added == 1, $"allowed {first}, {second}; reads +{added}");
        }

        // ================================================================== a host without console cheats

        protected override IEnumerator ClientCases()
        {
            var mode = _peerMode.Value;
            if (mode == "oldhost") return OldHost("The host's ModdingToolkit is too old for console cheats (it needs 0.4.9).", PeerState.Present);   // 0.4.9 hosts: OldRunHost
            if (mode == "vanillahost") return OldHost("This host doesn't have ModdingToolkit, so cheats are off.", PeerState.Absent);
            return base.ClientCases();
        }

        private IEnumerator OldHost(string reason, PeerState toolkit)
        {
            var cmd = Net.Channel(this, CmdChannel);   // the toolkit's own channel, by name
            yield return WaitFor(() => Net.HostToolkit == toolkit && cmd.HostHasChannel != PeerState.Unknown && Me != null && Me.Money.HasValue, 30f);
            var me = Me;
            Check($"old host: the host's toolkit is {toolkit}", Net.HostToolkit == toolkit, $"{Net.HostToolkit}, channel {cmd.HostHasChannel}");
            // A 0.4.9 host has console cheats but takes no forwarded lines.
            if (toolkit == PeerState.Present && cmd.HostHasChannel == PeerState.Present) { yield return OldRunHost(me); yield break; }
            if (me == null || !me.Money.HasValue) { Check("old host: own money can be read", false); yield break; }
            var can = ModPermissions.Can(me, MoneyCap);
            Check("old host: money is No and says why", can.State == ModPermissionState.No && can.Reason.Contains(reason), can.ToString());
            int m0 = me.Money.Value;
            var text = Type("money -500");
            Check("old host: money -500 says why and changes nothing", text.Contains(reason) && me.Money == m0, $"{m0} -> {me.Money}; {text}");
            text = Type("cheats");
            Check("old host: cheats says why", text.Contains(reason), text);
        }

        private IEnumerator OldRunHost(ModPlayer me)
        {
            const string Old = "The host's ModdingToolkit is too old to run commands from here (it needs 0.4.10).";
            yield return Wait(5f);
            yield return WaitFor(() => ModPermissions.Can(me, MoneyCap).State != ModPermissionState.Unknown, 15f);
            var can = ModPermissions.Can(me, MoneyCap);
            Check("old host: a 0.4.9 host's answer arrives (money is Yes or No, not Unknown)", can.State != ModPermissionState.Unknown, can.ToString());
            Check("old host: the host sends no command catalog", !KitProbe.CatalogKnown());
            var host = Net.Players.FirstOrDefault(p => !p.IsLocal);
            foreach (var line in new[] { "cheats on", "money " + host?.Name + " 5" })
            {
                var said = new Said();
                float t0 = Time.realtimeSinceStartup;
                KitProbe.RunLine(line, said.Add);
                Check($"old host: '{line}' says the host is too old, at once", said.Text.Contains(Old) && Time.realtimeSinceStartup - t0 < 1f, said.Text);
                yield return null;
            }
        }
    }
}
#endif
