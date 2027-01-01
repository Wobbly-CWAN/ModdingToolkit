// TwoPcTest's 0.4.10 cases (Only = commands): lines forwarded from the client to the host, gifts and takes (D109), the
// others-form of money, the re-upload, a split-screen guest, banners and leaving. The host drives; the client's parts are the
// "cmd-" steps. Every HostTools check needs cwan.hosttools on the host and says so when it isn't there.
// PeerMode = oldclient (host side): the client runs tests/NetPartner with a released 0.4.9.
#if !OLDCLIENT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace TwoPcTest
{
    public partial class TwoPc
    {
        private const string HostTools = "cwan.hosttools", HostOnlyText = "Only the host's player 1 can do that.";
        // Both PCs are "Developer" over the game's direct-IP transport, so a name couldn't aim at either one.
        private const string HostName = "TpcHost", ClientName = "TpcClient";

        // host side
        private readonly List<ModCommandRan> _rans = new List<ModCommandRan>();
        private (ModPeer from, string line, ModPlayer player) _echo;
        private string _staffCap;
        private bool _allowStaff, _testMoney, _kicked;
        // client side
        private readonly List<(string text, float at)> _banners = new List<(string, float)>();
        private bool _expectKick;

        private static bool HostToolsLoaded => BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(HostTools);
        private static ModPlayer RemoteFirst => Net.Players.FirstOrDefault(p => !p.IsLocal && p.LocalPlayerId == 0) ?? Remote;

        private static void NamePlayers()
        {
            var m = AccessTools.DeclaredMethod(typeof(LiteNetworkManager), "GetMyPlayerName");
            if (m == null) { Check("commands: the direct-IP player name can be set", false, "no LiteNetworkManager.GetMyPlayerName"); return; }
            new Harmony("cwan.twopctest.names").Patch(m, postfix: new HarmonyMethod(typeof(TwoPc), nameof(NamePostfix)));
        }

        private static string _myName;
        private static void NamePostfix(ref string __result) => __result = _myName;

        private void SetUpCommands()
        {
            _myName = IsNetHost ? HostName : ClientName;
            NamePlayers();
            if (!IsNetHost) return;
            ModConsole.Ran += e => _rans.Add(e);
            ModPermissions.AddPolicy(this, ask => _allowStaff && !ask.Player.IsLocal && ask.Capability == _staffCap ? ModVerdict.Allow : ModVerdict.Abstain);
            var echo = new ModCommand("tpc.echo", "TwoPc: says its words back.", c =>
            {
                _echo = (c.From, c.Line, c.Player);
                c.Reply(string.Join("|", c.Words.ToArray()));
            }) { Runs = ModCommandRuns.OnHost };
            var staff = new ModCommand("tpc.staffonly", "TwoPc: for staff.", c => c.Reply("tpc staff ran")) { Runs = ModCommandRuns.OnHost, Audience = ModAudience.HostOnly };
            var gift = new ModCommand("tpc.giftme", "TwoPc: a gift of 1 to whoever types it.",
                c => c.Player.ExchangeMoney(this, false, 1, r => c.Reply("tpc gift: " + r.Outcome))) { Runs = ModCommandRuns.OnHost };
            bool added = ModConsole.Add(this, echo) & ModConsole.Add(this, staff) & ModConsole.Add(this, gift);
            _staffCap = staff.Capability;
            Check("commands: the host adds its test commands", added);
            if (_peerMode.Value != "oldclient") _testMoney = AddMoneyForm();
        }

        /// <summary>The test's "money <player> <amount>", when no HostTools has taken it.</summary>
        private bool AddMoneyForm()
        {
            bool mine = ModConsole.AddOthers(this, new ModCommand("money", "TwoPc: money for another player.", MoneyOthers));
            Info("commands: the others-form of money is " + (mine ? "the test's" : "taken by another mod (HostTools loaded " + HostToolsLoaded + ")"));
            return mine;
        }

        private void MoneyOthers(ConsoleCall c)
        {
            if (!c.Player.IsLocal) { c.Error("tpc: only the host"); return; }
            var word = c.Words[c.Words.Count - 1];
            if (!int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount)) { c.Error("tpc: not a number"); return; }
            bool set = word[0] != '+' && word[0] != '-';
            c.Targets[0].ExchangeMoney(this, set, amount, r => c.Reply(r.Reason ?? r.ToString()));
        }

        // ================================================================== typed lines

        private sealed class Said
        {
            private readonly List<string> _lines = new List<string>();
            public void Add(string text, bool error) => _lines.Add(text);
            public string Text => string.Join("\n", _lines.ToArray());
            public int Count(string part) => _lines.Count(l => l.Contains(part));
        }

        /// <summary>Runs a line through the engine and waits until no forwarded line waits for the host, then 0.5 s.</summary>
        private static IEnumerator TypeAndWait(string line, float seconds, Said said)
        {
            KitProbe.RunLine(line, said.Add);
            yield return Until(() => KitProbe.CommandPending() == 0, seconds);
            yield return Wait(0.5f);
            Info("commands: typed '" + line + "': " + said.Text.Replace("\n", " / "));
        }

        /// <summary>Host: one typed line and the Ran entries it made (waits for the first one, then 0.5 s for any second).</summary>
        private sealed class HostLineResult
        {
            public readonly Said Said = new Said();
            public List<ModCommandRan> Rans = new List<ModCommandRan>();
            public ModCommandRan Ran => Rans.Count == 1 ? Rans[0] : null;
            public string Detail => string.Join("; ", Rans.Select(r => r.Command + " " + r.Result + " '" + r.Reason + "'").ToArray()) + " | " + Said.Text;
        }

        private IEnumerator HostLine(string line, HostLineResult r, float seconds = 15f)
        {
            int mark = _rans.Count;
            KitProbe.RunLine(line, r.Said.Add);
            yield return Until(() => _rans.Skip(mark).Any(e => e.Command == "money"), seconds);
            yield return Wait(0.5f);
            r.Rans = _rans.Skip(mark).Where(e => e.Command == "money").ToList();
            Info("commands: host typed '" + line + "': " + r.Detail);
        }

        private static void CheckRefused(string what, HostLineResult r, string text) =>
            Check(what, r.Ran != null && r.Ran.Result == ModCommandResult.Refused && (r.Ran.Reason ?? "").Contains(text), r.Detail);

        // Her PC never answered: Failed, not Refused (plan-slice2 6.2 step 5; PlayerMoney.cs:249), so no refusal is logged for her.
        private static void CheckFailed(string what, HostLineResult r, string text) =>
            Check(what, r.Ran != null && r.Ran.Result == ModCommandResult.Failed && (r.Ran.Reason ?? "").Contains(text), r.Detail);

        private static void CheckRan(string what, HostLineResult r) => Check(what, r.Ran != null && r.Ran.Result == ModCommandResult.Ran, r.Detail);

        // ================================================================== client state, for the host's checks

        private sealed class Int { public int Value; }

        private IEnumerator ClientMoney(Int result)
        {
            var c = new StepCall { Arg = "" };
            yield return Step("cmd-state", c);
            result.Value = int.TryParse(c.Data, out var v) ? v : -1;
        }

        private IEnumerator ClientHasMoney(int expected) => Step("cmd-money", expected.ToString(CultureInfo.InvariantCulture));
        private IEnumerator Seam(string what, string value = "") => Step("cmd-seam", what + "|" + value);

        // ================================================================== host: commands (cases 1 to 10)

        private IEnumerator HostCommandCases()
        {
            bool ht = HostToolsLoaded;
            Info("commands: HostTools " + (ht ? "loaded" : "not loaded") + " on the host");
            var said = new Said();
            yield return TypeAndWait("cheats on", 8f, said);
            if (said.Text.Contains("cheats confirm")) yield return TypeAndWait("cheats confirm", 8f, said);
            Check("commands: cheats are on", ModCheats.On, said.Text);
            var client = RemoteFirst;
            var me = Me;
            Check("commands: both PCs have their test names", me?.Name == HostName && client?.Name == ClientName, $"{me?.Name}, {client?.Name}");

            yield return Step("cmd-catalog", ht ? "ht" : "");
            _echo = default;
            _rans.Clear();
            yield return Step("cmd-forward");
            yield return Wait(0.5f);
            var echoRan = _rans.LastOrDefault(e => e.Command == "tpc.echo");
            Check("commands: the host runs the client's line as the client",
                echoRan != null && echoRan.Forwarded && echoRan.Peer == client.Peer && echoRan.Player == client,
                echoRan == null ? "no Ran" : $"{echoRan.Player}, forwarded {echoRan.Forwarded}");
            Check("commands: the handler saw From and the forwarded line",
                _echo.from == client.Peer && (_echo.line ?? "").Contains("tpc.echo") && _echo.line.Contains("\"a, b\""), $"{_echo.from}, '{_echo.line}'");

            yield return Step("cmd-say", "tpc.staffonly|" + HostOnlyText);
            _allowStaff = true;
            yield return Step("cmd-say", "tpc.staffonly|tpc staff ran");
            _allowStaff = false;
            yield return Step("cmd-say", "cheats off|" + HostOnlyText);
            Check("commands: cheats stay on after the client's 'cheats off'", ModCheats.On);
            if (ht)
            {
                _rans.Clear();
                yield return Step("cmd-type", "kick " + me.Name + " test");
                yield return Step("cmd-type", "players");
                yield return Wait(0.5f);
                Check("commands: the host refuses the client's kick and players",
                    _rans.Any(e => e.Command == "kick" && e.Result == ModCommandResult.Refused) && _rans.Any(e => e.Command == "players" && e.Result == ModCommandResult.Refused),
                    string.Join(", ", _rans.Select(e => e.Command + " " + e.Result).ToArray()));
            }
            else Skip("commands: kick and players are refused", "HostTools not loaded: skipped");

            _rans.Clear();
            float t0 = Time.realtimeSinceStartup;
            yield return Step("cmd-rate");
            float spent = Time.realtimeSinceStartup - t0;
            int fast = _rans.Count(e => e.Result == ModCommandResult.TooFast);
            Check("commands: the host reports TooFast at most once a second", fast >= 1 && fast <= (int)spent + 1, $"{fast} in {spent:F1} s");
            yield return Wait(2f);

            _rans.Clear();
            yield return Step("cmd-unknown");
            yield return Wait(0.5f);
            Check("commands: a name the host doesn't have is Unknown there", _rans.Any(e => e.Command == "tpc.clientonly" && e.Result == ModCommandResult.Unknown),
                string.Join(", ", _rans.Select(e => e.Command + " " + e.Result).ToArray()));

            yield return HostGifts(client);
            yield return HostOthersForwarded(me, ht);
            yield return HostApi(client);
            yield return HostTake(client);
            yield return HostUpload(client);
            yield return HostGuest();
        }

        // ---- 0.8.0: all or nothing; the balance is read on their PC

        private IEnumerator HostTake(ModPlayer client)
        {
            ModMoneyResult set = null, r = null, second = null;
            var money = new Int();
            yield return ClientMoney(money);
            int was = money.Value;
            client.ExchangeMoney(this, true, 100, x => set = x);
            yield return Until(() => set != null, 30f);
            yield return ClientHasMoney(100);

            Check("take: CanTakeMoney is true for a player with the toolkit", client.CanTakeMoney);
            client.TakeMoney(this, 60, x => r = x);
            yield return Until(() => r != null, 15f);
            Check("take: enough is taken", r?.Status == ModMoneyStatus.Done && r.Before == 100 && r.After == 40 && r.Outcome == ModMoneyOutcome.Applied, $"{r}");
            yield return ClientHasMoney(40);

            r = null;
            client.TakeMoney(this, 41, x => r = x);
            yield return Until(() => r != null, 15f);
            Check("take: not enough takes nothing", r?.Status == ModMoneyStatus.NotEnough && r.Reason != null && r.After == 40, $"{r} {r?.Reason}");
            yield return ClientHasMoney(40);

            r = null;
            client.TakeMoney(this, 40, x => r = x);
            client.TakeMoney(this, 40, x => second = x);
            yield return Until(() => r != null && second != null, 15f);
            Check("take: of two in one frame on money for one, the second gets NotEnough",
                r?.Status == ModMoneyStatus.Done && second?.Status == ModMoneyStatus.NotEnough, $"{r}; {second}");
            yield return ClientHasMoney(0);

            KitProbe.MoneyForceNoTake(true);
            r = null;
            Check("take: CanTakeMoney is false without the channel", !client.CanTakeMoney);
            client.TakeMoney(this, 1, x => r = x);
            KitProbe.MoneyForceNoTake(false);
            Check("take: without the channel nothing is sent", r?.Outcome == ModMoneyOutcome.NoToolkit && r.Status == ModMoneyStatus.Unavailable, $"{r} {r?.Reason}");

            set = null;
            client.ExchangeMoney(this, true, was, x => set = x);
            yield return Until(() => set != null, 30f);
            yield return ClientHasMoney(was);
        }

        // ---- case 6: gifts and takes

        private IEnumerator HostGifts(ModPlayer client)
        {
            string c = client.Name, host = Me.Name;
            KitProbe.MoneyPromptSeconds(5f);
            yield return Seam("unmarked", "1");
            var money = new Int();

            // a: refused, then quiet
            yield return ClientMoney(money);
            int start = money.Value, mark = _rans.Count;
            var a = new Said();
            KitProbe.RunLine($"money {c} +100", a.Add);
            yield return Step("cmd-prompt", $"{host}|100|achievements off");
            Check("gifts a: no Ran before she answers", _rans.Count == mark, $"{_rans.Count - mark}");
            yield return Step("cmd-answer", "1");
            yield return Until(() => _rans.Count > mark, 8f);
            yield return Wait(0.5f);
            var ran = _rans.Skip(mark).Where(e => e.Command == "money").ToList();
            Check("gifts a: one Ran, Refused, aimed at the client", ran.Count == 1 && ran[0].Result == ModCommandResult.Refused && ran[0].Targets.Count == 1 && ran[0].Targets[0] == client,
                string.Join(", ", ran.Select(e => e.Result + " '" + e.Reason + "'").ToArray()));
            Check("gifts a: the host is told she said no", a.Text.Contains(c + " said no to the gift."), a.Text);
            yield return ClientHasMoney(start);
            var r = new HostLineResult();
            yield return HostLine($"money {c} +100", r);
            CheckRefused("gifts a: a gift right after a refusal is turned away", r, c + " just turned a gift down; try again in a moment.");
            yield return Step("cmd-noprompt");
            yield return ClientHasMoney(start);
            yield return Seam("quiet", "0");

            // a2: a gift by set
            r = new HostLineResult();
            mark = _rans.Count;
            KitProbe.RunLine($"money {c} {start + 40}", r.Said.Add);
            yield return Step("cmd-prompt", $"{host}|+40");
            yield return Step("cmd-answer", "1");
            yield return Until(() => _rans.Count > mark, 8f);
            yield return ClientHasMoney(start);

            // b: a second gift and a timeout, then the quiet time after it
            var first = new Said(); var second = new Said();
            mark = _rans.Count;
            KitProbe.RunLine($"money {c} +100", first.Add);
            KitProbe.RunLine($"money {c} +50", second.Add);
            yield return Until(() => _rans.Skip(mark).Count(e => e.Command == "money") >= 2, 20f);
            yield return Wait(0.5f);
            ran = _rans.Skip(mark).Where(e => e.Command == "money").ToList();
            Check("gifts b: one is told a gift is waiting, the other times out",
                ran.Count == 2 && ran.All(e => e.Result == ModCommandResult.Refused)
                && ran.Count(e => (e.Reason ?? "").Contains(c + " already has a gift waiting.")) == 1
                && ran.Count(e => (e.Reason ?? "").Contains(c + " didn't answer within 5 s, so nothing changed.")) == 1,
                string.Join(", ", ran.Select(e => e.Result + " '" + e.Reason + "'").ToArray()));
            yield return ClientHasMoney(start);
            yield return Seam("quiet", "30");
            r = new HostLineResult();
            yield return HostLine($"money {c} +100", r);
            CheckRefused("gifts b: a gift right after a timeout is turned away", r, c + " just turned a gift down; try again in a moment.");
            yield return Step("cmd-noprompt");
            yield return Seam("quiet", "0");

            // c (with c2): accepted; while a set prompt is open a take applies at once, and the set value stands
            mark = _rans.Count;
            var set = new Said();
            KitProbe.RunLine($"money {c} {start + 40}", set.Add);
            yield return Step("cmd-prompt", $"{host}|+40");
            var take = new HostLineResult();
            yield return HostLine($"money {c} -10", take);
            CheckRan("gifts c2: a take applies while her gift waits", take);
            yield return Step("cmd-answer", "0|backup");
            yield return Until(() => _rans.Skip(mark).Count(e => e.Command == "money") >= 2, 10f);
            yield return ClientHasMoney(start + 40);
            yield return Step("cmd-marked", "1");

            var feed = new Said();
            yield return ClientMoney(money);
            start = money.Value;
            mark = _rans.Count;
            KitProbe.RunLine($"money {c} +100", feed.Add);
            yield return Step("cmd-prompt", $"{host}|100");
            yield return Step("cmd-answer", "0|feed|" + host + " gave you 100");
            yield return Until(() => _rans.Count > mark, 8f);
            yield return Wait(0.5f);
            ran = _rans.Skip(mark).Where(e => e.Command == "money").ToList();
            Check("gifts c: accepted, one Ran, Ran", ran.Count == 1 && ran[0].Result == ModCommandResult.Ran && (_testMoney ? feed.Text.Contains("Accepted") : feed.Text.Contains(c + " accepted: ")),
                string.Join(", ", ran.Select(e => e.Result + " '" + e.Reason + "'").ToArray()) + " | " + feed.Text);
            yield return ClientHasMoney(start + 100);

            // d: already marked
            yield return Seam("unmarked", "0");
            r = new HostLineResult();
            yield return HostLine($"money {c} +10", r);
            CheckRan("gifts d: a marked player gets it at once", r);
            if (_testMoney) Check("gifts d: outcome Applied", r.Said.Text.Contains("Applied"), r.Said.Text);
            else Check("gifts d: HostTools says it gave", r.Said.Text.Contains("Gave " + c + " 10"), r.Said.Text);
            yield return Step("cmd-noprompt");
            yield return ClientHasMoney(start + 110);

            // e: takes, by minus and by set
            var mine = new Int();
            yield return ClientMoney(mine);
            r = new HostLineResult();
            yield return HostLine($"money {c} -30", r);
            CheckRan("gifts e: a take needs no answer", r);
            if (_testMoney) Check("gifts e: the take is exact", r.Said.Text.Contains($"{mine.Value} -> {mine.Value - 30}") && !r.Said.Text.Contains("estimated"), r.Said.Text);
            else Check("gifts e: HostTools says it took", r.Said.Text.Contains("Took 30 from " + c), r.Said.Text);
            yield return Step("cmd-noprompt");
            yield return ClientHasMoney(mine.Value - 30);
            yield return Step("cmd-marked", "1");
            r = new HostLineResult();
            yield return HostLine($"money {c} {mine.Value - 35}", r);
            CheckRan("gifts e: a set that takes needs no answer", r);
            yield return ClientHasMoney(mine.Value - 35);

            // f: a PC without the toolkit (seam)
            yield return ClientMoney(money);
            start = money.Value;
            KitProbe.MoneyForceGamePath(true);
            r = new HostLineResult();
            yield return HostLine($"money {c} +100", r);
            CheckRefused("gifts f: no gift without the toolkit", r, c + " can't accept gifts without ModdingToolkit.");
            yield return ClientHasMoney(start);
            r = new HostLineResult();
            yield return HostLine($"money {c} -20", r);
            CheckRan("gifts f: a take works without the toolkit", r);
            if (_testMoney) Check("gifts f: Done, Estimated", r.Said.Text.Contains("Done") && r.Said.Text.Contains("(estimated)"), r.Said.Text);
            else Check("gifts f: HostTools says estimated", r.Said.Text.Contains("(estimated: " + c + " has no ModdingToolkit)"), r.Said.Text);
            KitProbe.MoneyForceGamePath(false);
            yield return ClientHasMoney(start - 20);

            // g: her PC never answers
            yield return Seam("drop");
            r = new HostLineResult();
            yield return HostLine($"money {c} -1", r, 30f);
            CheckFailed("gifts g: no answer is reported once", r, "No answer from " + c + "'s PC; the money may still change.");

            // h: a forwarded line that waits past the first deadline
            KitProbe.MoneyPromptSeconds(20f);
            yield return Seam("unmarked", "1");
            yield return Seam("quiet", "0");
            mark = _rans.Count;
            yield return Step("cmd-giftme", "", 90f);
            yield return Wait(0.5f);
            ran = _rans.Skip(mark).Where(e => e.Command == "tpc.giftme").ToList();
            Check("gifts h: one Ran for the waiting line, after the accept", ran.Count == 1 && ran[0].Forwarded && ran[0].Result == ModCommandResult.Ran,
                string.Join(", ", ran.Select(e => e.Result + " forwarded " + e.Forwarded).ToArray()));
            KitProbe.MoneyPromptSeconds(5f);
            yield return Seam("unmarked", "0");
        }

        // ---- case 7: the others-form, forwarded

        private IEnumerator HostOthersForwarded(ModPlayer me, bool ht)
        {
            int before = me.Money ?? -1;
            var call = new StepCall { Arg = "money " + me.Name + " 500" };
            yield return Step("cmd-type", call);
            var text = call.Data ?? "";
            if (_testMoney)
                Check("others: the test's handler refuses the client", text.Contains("tpc: only the host"), text);
            else
            {
                Check("others: the other mod's handler refuses the client with its own text", text.Length > 0 && !text.Contains("needs HostTools"), text);
                var want = _htRefusal.Value;
                if (want.Length == 0) Skip("others: the exact HostTools refusal", "[TwoPc] HostToolsRefusal is empty");
                else Check("others: the exact HostTools refusal", text.Contains(want), $"'{text}', expected '{want}'");
            }
            Check("others: the host's money is unchanged", (me.Money ?? -1) == before, $"{before} -> {me.Money}");
        }

        // ---- case 8: the API

        private IEnumerator HostApi(ModPlayer client)
        {
            ModMoneyResult result = null;
            bool returned = false, after = false;
            client.ExchangeMoney(this, false, -50, r => { result = r; after = returned; });
            returned = true;
            yield return Until(() => result != null, 15f);
            Check("api: ExchangeMoney takes, exactly, and answers later",
                result != null && result.Outcome == ModMoneyOutcome.Applied && !result.Estimated && after, result == null ? "no answer" : result.ToString());
            result = null; returned = false; after = true;
            client.AddMoney(this, -50, r => { result = r; after = returned; });
            returned = true;
            Check("api: AddMoney on a remote player stays Unavailable, answered before it returns",
                result != null && result.Status == ModMoneyStatus.Unavailable && !after, result == null ? "no answer" : result.ToString());
        }

        // ---- case 9: the re-upload and the report

        private IEnumerator HostUpload(ModPlayer client)
        {
            _rans.Clear();
            var call = new StepCall { Arg = "" };
            yield return Step("cmd-upload", call);
            var parts = (call.Data ?? "").Split('|');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var balance) || !int.TryParse(parts[1], out var uploads)) { Check("upload: the client answers", false, call.Data); yield break; }
            yield return Until(() => client.Money == balance, 3f);
            Check("upload: the host sees the client's balance", client.Money == balance, $"{client.Money} / {balance}");
            Check("upload: five quick changes send the save once or twice", uploads >= 1 && uploads <= 2, $"{uploads}");
            Check("upload: the client's own lines are reported, not forwarded", _rans.Any(e => e.Command == "money" && e.ReportedByClient && !e.Forwarded),
                string.Join(", ", _rans.Select(e => e.Command + " reported " + e.ReportedByClient + " forwarded " + e.Forwarded).ToArray()));
        }

        // ---- case 10: a split-screen guest

        private IEnumerator HostGuest()
        {
            var join = new StepCall { Arg = "", Timeout = 200f };
            yield return Step("cmd-join", join);
            yield return Until(() => Net.Players.Count == 3, 30f);
            var guest = Net.Players.FirstOrDefault(p => !p.IsLocal && p.LocalPlayerId > 0);
            if (join.Data != "1" || guest == null) { Skip("guest: guest drop untested", "the client couldn't join a guest"); yield break; }
            _rans.Clear();
            yield return Step("cmd-type", "tpc.echo x p2");
            yield return Wait(0.5f);
            Check("guest: a forwarded line typed for p2 runs as the guest", _rans.Any(e => e.Command == "tpc.echo" && e.Player == guest),
                string.Join(", ", _rans.Select(e => e.Command + " " + e.Player).ToArray()));
            var seen = new List<ModDisconnecting>(); Action<ModDisconnecting> h = seen.Add; Net.Disconnecting += h;
            var d = guest.Disconnect(this, null, onlyThisPlayer: true);
            Check("guest: Disconnect on the guest alone is Done", d == ModDisconnectResult.Done, $"{d}");
            Check("guest: Disconnecting once, only this player, by the test", seen.Count == 1 && seen[0].Player == guest && seen[0].OnlyThisPlayer && seen[0].Mod == (object)this && seen[0].Message == null, $"{seen.Count}");
            Net.Disconnecting -= h;
            yield return Until(() => Net.Players.Count == 2, 3f);
            Check("guest: the guest is gone, the client's first player stays", Net.Players.Count == 2 && RemoteFirst != null, $"players {Net.Players.Count}");
            yield return Step("cmd-guest-gone");
        }

        // ================================================================== case 11: banners, a gift cut short, leaving

        private IEnumerator HostCommandLeave()
        {
            var client = RemoteFirst;
            var me = Me;
            if (client == null) { Check("leaving: the client is still there", false); yield break; }
            // The cheats section ends with cheats off (off-again); money aimed at another player needs cheats on (D105).
            if (!ModCheats.On)
            {
                var on = new Said();
                yield return TypeAndWait("cheats on", 8f, on);
                if (on.Text.Contains("cheats confirm")) yield return TypeAndWait("cheats confirm", 8f, on);
                Check("leaving: cheats are on again for the gift", ModCheats.On, on.Text);
            }
            yield return Step("cmd-banner-arm");
            var s = ModNotify.Banner(this, client, "tpc banner");
            Check("leaving: Banner to the client is queued", s == ModSendResult.Queued, $"{s}");
            yield return Step("cmd-banner", "tpc banner");
            s = ModNotify.BannerToAll(this, "tpc all");
            Check("leaving: BannerToAll is queued", s == ModSendResult.Queued, $"{s}");
            yield return Step("cmd-banner", "tpc all");
            var self = me.Disconnect(this);
            Check("leaving: Disconnect on the host's own player is ThisMachine", self == ModDisconnectResult.ThisMachine, $"{self}");

            KitProbe.MoneyPromptSeconds(30f);
            yield return Seam("unmarked", "1");
            yield return Seam("quiet", "0");
            int mark = _rans.Count;
            var gift = new Said();
            KitProbe.RunLine($"money {client.Name} +7", gift.Add);
            yield return Step("cmd-prompt", me.Name + "|7");
            var c = new StepCall { Arg = "kick", Timeout = 20f };
            yield return Step(LeaveStep, c);   // the client now waits to be sent out (ClientKicked)
            if (!c.Ok) yield break;
            _kicked = true;
            yield return Wait(1f);

            var kickName = client.Name;
            var seen = new List<ModDisconnecting>(); Action<ModDisconnecting> h = seen.Add; Net.Disconnecting += h;
            if (HostToolsLoaded) ModConsole.Execute(this, me, "kick " + kickName + " \"tpc reason\" --say \"tpc bye\"", gift.Add);
            else
            {
                var d = client.Disconnect(this, "tpc bye");
                Check("leaving: Disconnect with a message is Done", d == ModDisconnectResult.Done, $"{d}");
            }
            var slept = new Slept();
            if (_slowKick.Value) StartCoroutine(SleepUntilGone(slept));
            yield return Wait(0.5f);
            var again = client.Disconnect(this);
            Check("leaving: a second Disconnect is AlreadyLeaving", again == ModDisconnectResult.AlreadyLeaving, $"{again}");
            Check("leaving: Disconnecting once for the client, whole PC, with the message", seen.Count == 1 && seen[0].Player.NetworkId == client.NetworkId && !seen[0].OnlyThisPlayer && seen[0].Message == "tpc bye" && seen[0].Mod.Info.Metadata.GUID == (HostToolsLoaded ? HostTools : ((BepInEx.BaseUnityPlugin)this).Info.Metadata.GUID), $"{seen.Count}");
            Net.Disconnecting -= h;
            yield return Until(() => Net.Players.Count == 1, 20f);
            if (_slowKick.Value)
            {
                yield return Until(() => slept.Done, 5f);
                Check("leaving: the host slept 300 ms every frame from the kick until the client was gone",
                    slept.Done && slept.Gone && slept.Frames >= 5, $"{slept.Frames} frames in {slept.Seconds:F1} s, client gone {slept.Gone}");
            }
            Check("leaving: the host is alone again: one player, no peers", Net.Players.Count == 1 && Net.Peers.Count == 0, $"players {Net.Players.Count}, peers {Net.Peers.Count}");
            yield return Wait(1f);
            var ran = _rans.Skip(mark).Where(e => e.Command == "money").ToList();
            Check("leaving: the waiting gift ends with one Ran when she leaves",
                ran.Count == 1 && (ran[0].Reason ?? "").Contains(kickName + " left before answering."), string.Join(", ", ran.Select(e => e.Result + " '" + e.Reason + "'").ToArray()) + " | " + gift.Text);
            if (HostToolsLoaded)
                Check("leaving: HostTools' kick has one Ran, aimed at the client", _rans.Skip(mark).Count(e => e.Command == "kick" && e.Result == ModCommandResult.Ran && e.Targets.Count == 1) == 1,
                    string.Join(", ", _rans.Skip(mark).Select(e => e.Command + " " + e.Result).ToArray()));
            KitProbe.MoneyPromptSeconds(5f);
        }

        private sealed class Slept { public int Frames; public float Seconds; public bool Gone, Done; }

        /// <summary>[TwoPc] SlowKick: long frames while a kick is pending. Gives up after 60 s when the client stays.</summary>
        private static IEnumerator SleepUntilGone(Slept slept)
        {
            float t0 = Time.realtimeSinceStartup;
            while (Net.Players.Count > 1 && Time.realtimeSinceStartup - t0 < 60f)
            {
                System.Threading.Thread.Sleep(300);
                slept.Frames++;
                yield return null;
            }
            slept.Seconds = Time.realtimeSinceStartup - t0;
            slept.Gone = Net.Players.Count <= 1;
            slept.Done = true;
        }

        // ================================================================== PeerMode = oldclient (host side, t3)

        private IEnumerator HostOldClient()
        {
            var client = RemoteFirst;
            if (client == null) { Check("old client: the client is in", false); yield break; }
            var said = new Said();
            yield return TypeAndWait("cheats on", 8f, said);
            if (said.Text.Contains("cheats confirm")) yield return TypeAndWait("cheats confirm", 8f, said);
            string c = client.Name;
            yield return Until(() => client.Money.HasValue, 30f);
            // The laptop copy's player may have 0 money, and then a take of 20 is Unchanged. Seed it through the game alone: on the host,
            // UpdateMoney on her controller changes the host's copy and sends RPC_CLIENT_UPDATE_MONEY to her PC
            // (PlayerControllerEmployment.UpdateMoney, decompiled 1.0.0.3 :152-161); no toolkit call, so nothing is marked or reported.
            if (client.Money.HasValue && client.Money.Value < 50)
            {
                RawMoney(client, 100 - client.Money.Value);
                yield return Until(() => client.Money >= 50, 5f);
            }
            Check("old client: there is money to take", client.Money >= 50, $"{client.Money}");

            var r = new HostLineResult();
            yield return HostLine($"money {c} +1", r);
            CheckRefused("old client: without a handler, aiming needs HostTools", r, "Aiming money at another player needs HostTools on the host. Host from World, Custom Game.");
            _testMoney = AddMoneyForm();
            r = new HostLineResult();
            yield return HostLine($"money {c} +100", r);
            CheckRefused("old client: no gift for a 0.4.9 toolkit", r, c + "'s ModdingToolkit is too old to accept gifts (it needs 0.4.10).");
            r = new HostLineResult();
            yield return HostLine($"money {c} -20", r);
            CheckRan("old client: a take works", r);
            if (_testMoney) Check("old client: Done, Estimated", r.Said.Text.Contains("Done") && r.Said.Text.Contains("(estimated)"), r.Said.Text);
            ModMoneyResult result = null;
            client.AddMoney(this, -1, x => result = x);
            Check("old client: AddMoney stays Unavailable", result != null && result.Status == ModMoneyStatus.Unavailable, result == null ? "no answer" : result.ToString());
            var b = ModNotify.Banner(this, client, "tpc old");
            Check("old client: Banner is queued", b == ModSendResult.Queued, $"{b}");
            yield return Wait(3f);
        }

        // ================================================================== client

        private IEnumerator ClientCommands(string name, string[] parts, Action<string> detail)
        {
            var me = Me;
            yield return Until(() => (me = Me) != null && me.Money.HasValue, 30f);
            if (me == null || !me.Money.HasValue) { Check($"client {name}: own money can be read", false); yield break; }
            switch (name)
            {
                case "cmd-state":
                    StepData(me.Money.Value.ToString(CultureInfo.InvariantCulture));
                    break;
                case "cmd-money":
                {
                    int want = int.Parse(parts[0], CultureInfo.InvariantCulture);
                    yield return WaitFor(() => Me.Money == want, 3f);
                    Check("client: the balance", Me.Money == want, $"{Me.Money}, expected {want}");
                    break;
                }
                case "cmd-marked":
                {
                    var mark = KitProbe.MyWorldMark();
                    // The toolkit marks under its own name through Host Tools; without it the test's own `money` command does.
                    Check("client: the own world is marked", mark != null && (mark.StartsWith("cwan.moddingtoolkit: money added", StringComparison.Ordinal)
                        || mark.StartsWith("cwan.twopctest: money added", StringComparison.Ordinal)), $"'{mark}'");
                    break;
                }
                case "cmd-seam":
                    if (parts[0] == "unmarked") KitProbe.MoneyForceUnmarked(parts[1] == "1");
                    else if (parts[0] == "quiet") KitProbe.MoneyQuietSeconds(float.Parse(parts[1], CultureInfo.InvariantCulture));
                    else if (parts[0] == "drop") KitProbe.MoneyDropNextApply();
                    else Check("client: knows the seam " + parts[0], false);
                    break;
                case "cmd-catalog":
                {
                    var names = new List<string> { "tpc.echo", "tpc.staffonly" };
                    if (parts[0] == "ht") names.AddRange(new[] { "players", "kick" });
                    yield return WaitFor(() => KitProbe.CatalogKnown() && KitProbe.HostCatalog().Contains("tpc.echo"), 5f);
                    var said = new Said();
                    yield return TypeAndWait("help", 8f, said);
                    var lines = said.Text.Split('\n');
                    foreach (var n in names)
                        Check($"client catalog: help lists '{n}' as on the host", KitProbe.CatalogKnown() && lines.Any(l => l.Contains(n) && l.Contains("(on the host)")),
                            string.Join(" / ", lines.Where(l => l.Contains(n)).ToArray()));
                    break;
                }
                case "cmd-forward":
                {
                    var said = new Said();
                    yield return TypeAndWait("tpc.echo \"a, b\" c", 8f, said);
                    Check("client forward: the host's answer comes back", said.Text.Contains("a, b|c"), said.Text);
                    break;
                }
                case "cmd-say":
                {
                    var said = new Said();
                    yield return TypeAndWait(parts[0], 8f, said);
                    Check($"client: '{parts[0]}' answers '{parts[1]}'", said.Text.Contains(parts[1]), said.Text);
                    break;
                }
                case "cmd-type":
                {
                    var said = new Said();
                    yield return TypeAndWait(string.Join("|", parts), 8f, said);
                    var text = said.Text;
                    StepData(text.Length > 500 ? text.Substring(0, 500) : text);
                    break;
                }
                case "cmd-rate":
                {
                    var said = new Said();
                    float t0 = Time.realtimeSinceStartup;
                    for (int i = 0; i < 15; i++) KitProbe.RunLine("tpc.echo x", said.Add);
                    yield return Until(() => KitProbe.CommandPending() == 0, 12f);
                    yield return Wait(1f);
                    int told = said.Count("Too many commands; wait a moment.");
                    float spent = Time.realtimeSinceStartup - t0;
                    Check("client rate: a burst is told to wait, at most once a second", told >= 1 && told <= (int)spent + 1, $"{told} in {spent:F1} s; {said.Text.Replace("\n", " / ")}");
                    break;
                }
                case "cmd-unknown":
                {
                    ModConsole.Add(this, new ModCommand("tpc.clientonly", "TwoPc: only the client has it.", c => c.Reply("ran here")) { Runs = ModCommandRuns.OnHost });
                    var said = new Said();
                    yield return TypeAndWait("tpc.clientonly", 8f, said);
                    Check("client unknown: the host doesn't have it", said.Text.Contains("The host has no command 'tpc.clientonly' that runs from another PC."), said.Text);
                    break;
                }
                case "cmd-prompt":
                {
                    string title = null, text = null;
                    yield return Until(() => KitProbe.GiftPromptOpen(Me, out title, out text), 3f);
                    Check("client: the gift prompt opens", title != null, $"'{title}'");
                    if (title == null) break;
                    Check("client: the prompt is from the host's player", title == "A gift from " + parts[0], $"'{title}'");
                    foreach (var want in parts.Skip(1)) Check($"client: the prompt's text has '{want}'", text.Contains(want), text);
                    break;
                }
                case "cmd-noprompt":
                {
                    yield return Wait(1.5f);
                    Check("client: no gift prompt", !KitProbe.GiftPromptOpen(Me, out var title, out _), title);
                    break;
                }
                case "cmd-answer":
                {
                    int choice = int.Parse(parts[0], CultureInfo.InvariantCulture);
                    var what = parts.Length > 1 ? parts[1] : "";
                    using (var log = new LogCapture(true))
                    {
                        var o = new Outcome();
                        yield return Until(() => KitProbe.AnswerGiftPrompt(Me, choice), 10f, o);
                        Check("client: the gift prompt is answered", o.Ok);
                        if (what == "backup")
                        {
                            yield return WaitFor(() => log.Lines.Any(l => l.Contains("backed up")), 8f);
                            Check("client: the own slot has a backup before the mark", log.Lines.Any(l => l.Contains("backed up")),
                                string.Join(" | ", log.Lines.Where(l => l.Contains("backup")).ToArray()));
                        }
                        else if (what == "feed")
                        {
                            yield return WaitFor(() => FeedShown(LocalPc(0)).Any(l => l.Contains(parts[2])), 3f);
                            Check($"client: the feed says '{parts[2]}'", FeedShown(LocalPc(0)).Any(l => l.Contains(parts[2])), string.Join(" / ", FeedShown(LocalPc(0)).ToArray()));
                        }
                        else yield return Wait(1f);
                    }
                    break;
                }
                case "cmd-giftme":
                {
                    var said = new Said();
                    KitProbe.RunLine("tpc.giftme", said.Add);
                    string title = null;
                    yield return Until(() => KitProbe.GiftPromptOpen(Me, out title, out _), 8f);
                    Check("client giftme: the gift prompt opens", title != null);
                    yield return Wait(10f);
                    var o = new Outcome();
                    yield return Until(() => KitProbe.AnswerGiftPrompt(Me, 0), 8f, o);
                    Check("client giftme: the prompt is answered after 10 s", o.Ok);
                    yield return WaitFor(() => said.Text.Contains("tpc gift:"), 10f);
                    yield return Wait(0.5f);
                    Check("client giftme: the answer arrives, never 'The host didn't answer.'", said.Text.Contains("tpc gift: Accepted") && !said.Text.Contains("The host didn't answer."), said.Text);
                    break;
                }
                case "cmd-upload":
                {
                    if (Me.Money.Value < 5) RawMoney(Me, 5 - Me.Money.Value);
                    yield return Wait(3f);
                    int sent = KitProbe.UploadsSent();
                    var said = new Said();
                    for (int i = 0; i < 5; i++) { KitProbe.RunLine("money -1", said.Add); yield return Wait(0.2f); }
                    yield return Wait(3f);
                    Info("commands: five takes: " + said.Text.Replace("\n", " / "));
                    StepData(Me.Money.Value.ToString(CultureInfo.InvariantCulture) + "|" + (KitProbe.UploadsSent() - sent).ToString(CultureInfo.InvariantCulture));
                    break;
                }
                case "cmd-join":
                {
                    var o = new Outcome();
                    yield return JoinLocalPlayer(o);
                    StepData(o.Ok ? "1" : "0");
                    break;
                }
                case "cmd-guest-gone":
                {
                    yield return WaitFor(() => LocalPcs().Count == 1, 5f);
                    Check("client guest: the guest is gone, player 1 stays", LocalPcs().Count == 1, $"{LocalPcs().Count}");
                    break;
                }
                case "cmd-banner-arm":
                {
                    bool armed = ModRpc.Guard<NotificationManager>("ClientRecievePrompt", (n, call) =>
                    {
                        _banners.Add((call.Payload.ReadString(), Time.realtimeSinceStartup));
                        return true;
                    });
                    Check("client: the banner can be read", armed);
                    break;
                }
                case "cmd-banner":
                {
                    yield return WaitFor(() => _banners.Any(b => b.text == parts[0]), 5f);
                    Check($"client: the banner '{parts[0]}' arrives", _banners.Any(b => b.text == parts[0]), string.Join(" / ", _banners.Select(b => b.text).ToArray()));
                    break;
                }
                default:
                    Check($"client: knows the case '{name}'", false);
                    break;
            }
        }

        /// <summary>The client's LeaveStep in the leaving case: the host sends this PC out; check the banner and the timing.</summary>
        private IEnumerator ClientKicked()
        {
            var o = new Outcome();
            yield return Until(() => _banners.Any(b => b.text == "tpc bye"), 30f, o);
            Check("client leaving: the goodbye banner arrives", o.Ok);
            float shown = o.Ok ? _banners.Last(b => b.text == "tpc bye").at : Time.realtimeSinceStartup;
            yield return Until(() => !Net.IsOnlineClient, 20f, o);
            float after = Time.realtimeSinceStartup - shown;
            Check("client leaving: the session ends 3.5 to 6 s after the banner", o.Ok && after >= 3.5f && after <= 6f, $"{after:F1} s");
            yield return Until(() => OnMainMenu, 120f, o);
            Check("client leaving: back on the main menu", o.Ok, $"{o.Seconds:F0} s");
        }
    }
}
#endif
