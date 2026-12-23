// ToolkitSelfTest: the 0.4.10 console engine, gifts on this PC, binds, leaving and banners (offline and split-screen). What
// takes a second PC (forwarding, gifts to another PC, leaving) is in tests/TwoPcTest.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using IngameDebugConsole;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        // ---- shared ----

        private readonly List<ModCommandRan> _rans410 = new List<ModCommandRan>();
        private bool _ran410Hooked, _pol410Added, _cmds410Added, _polDenyTargetsP2;
        private ModPermissionAsk _polAsk410;
        private ModPlayer _p2410;

        // What the last stest.echo run saw.
        private sealed class Seen410
        {
            internal string Line, Words;
            internal bool Confirmed, Forwarded;
            internal ModPlayer Player;
            internal ModPeer From;
        }

        private Seen410 _seen410;
        private ModCommand _echo410;
        private bool _addedEcho, _addedEchoAgain, _addedMoney, _addedOthersTime, _addedOthers, _addedOthersAgain, _declaredSub, _declaredBad;
        private string _askConfirmed410;

        private void Hook410()
        {
            if (_ran410Hooked) return;
            _ran410Hooked = true;
            ModConsole.Ran += _rans410.Add;
        }

        private void Policy410()
        {
            if (_pol410Added) return;
            _pol410Added = true;
            ModPermissions.AddPolicy(this, ask =>
            {
                if (ask.Targets.Count > 0) _polAsk410 = ask;
                if (_polDenyTargetsP2 && _p2410 != null && ask.Targets.Contains(_p2410)) return ModVerdict.Deny("ST: not at p2");
                return ModVerdict.Abstain;
            });
        }

        // Commands can't be removed, so they're added once, by whichever section runs first.
        private void Commands410()
        {
            if (_cmds410Added) return;
            _cmds410Added = true;
            _echo410 = new ModCommand("stest.echo", "Echoes its words", c =>
            {
                _seen410 = new Seen410 { Line = c.Line, Words = string.Join("|", c.Words.ToArray()), Confirmed = c.Confirmed, Player = c.Player, From = c.From, Forwarded = c.ForwardToHost() };
                c.Reply(_seen410.Words);
            });
            _addedEcho = ModConsole.Add(this, _echo410);
            _addedEchoAgain = ModConsole.Add(this, new ModCommand("stest.echo", "again", c => { }));
            _addedMoney = ModConsole.Add(this, new ModCommand("money", "x", c => { }));
            _addedOthersTime = ModConsole.AddOthers(this, new ModCommand("time", "x", c => { }));
            _addedOthers = ModConsole.AddOthers(this, new ModCommand("money", "x", c => c.Reply("ST: others")));
            _addedOthersAgain = ModConsole.AddOthers(this, new ModCommand("money", "x", c => { }));
            ModConsole.Add(this, new ModCommand("stest.cheat", "Needs cheats", c => c.Reply("cheated")) { NeedsCheats = true });
            ModConsole.Add(this, new ModCommand("stest.cool", "Cools down", c => c.Reply("cool")) { Cooldown = 2f });
            ModConsole.Add(this, new ModCommand("stest.throw", "Throws", c => throw new InvalidOperationException("ST boom")));
            ModConsole.Add(this, new ModCommand("stest.err", "Only an error", c => c.Error("ST only an error")));
            ModConsole.Add(this, new ModCommand("stest.refuse", "Refuses", c => c.Refuse("stest refused")));
            ModConsole.Add(this, new ModCommand("stest.ask", "Asks to confirm", c =>
            {
                if (!c.Confirmed) c.AskConfirm("ST sure?");
                else { _askConfirmed410 = string.Join("|", c.Words.ToArray()); c.Reply("confirmed"); }
            }));
            ModConsole.Add(this, new ModCommand("stest.aim", "Aims at p2", c => { if (c.Require("stest.aim", new[] { _p2410 })) c.Reply("aimed"); }));
            ModConsole.Add(this, new ModCommand("stest.sub", "A finer capability", c => c.Reply(c.Require("stest.sub") ? "sub yes" : "sub no")));
            ModPermissions.Declare(this, "stest.aim", false, ModAudience.Everyone, "aim");
            _declaredSub = ModPermissions.Declare(this, "stest.sub", false, ModAudience.Everyone, "x");
            _declaredBad = ModPermissions.Declare(this, "stest bad", false, ModAudience.Everyone, "x");
        }

        private string Exec410(ModPlayer player, string line, List<bool> errors = null)
        {
            var lines = new List<string>();
            ModConsole.Execute(this, player, line, (text, error) => { lines.Add(text); errors?.Add(error); });
            var all = string.Join("\n", lines.ToArray());
            Info("0.4.10: Execute '" + line + "': " + all.Replace("\n", " / "));
            return all;
        }

        // The one Ran of the last line, or null when it didn't raise exactly one since `from`.
        private ModCommandRan One410(int from) => _rans410.Count == from + 1 ? _rans410[from] : null;

        private static string Describe410(ModCommandRan r) => r == null ? "no single Ran"
            : $"{r.Command} [{string.Join("|", r.Words.ToArray())}] {r.Result} '{r.Reason}' {r.Player} targets {r.Targets.Count}";

        // ---- the parser (main menu) ----

        private static string[] Words410(string line) => KitProbe.Split(line).texts.Skip(1).ToArray();

        private IEnumerator ParserChecks0410()
        {
            var table = new[]
            {
                new[] { "money 10,000", "10,000" },
                new[] { "kick Anna \"bad words, really\"", "Anna", "bad words, really" },
                new[] { "say \"a \\\"b\\\"\"", "a \"b\"" },
                new[] { "x ab\"c d\"", "abc d" },
                new[] { "x \"\"", "" },
            };
            foreach (var row in table)
            {
                var got = Words410(row[0]);
                Check("parser: " + row[0], got.SequenceEqual(row.Skip(1)), string.Join("|", got));
                var s = KitProbe.Split(row[0]);
                var again = KitProbe.Split(KitProbe.Join(s.texts, s.quoted));
                Check("parser: Join round-trips " + row[0], again.error == null && again.texts.SequenceEqual(s.texts), KitProbe.Join(s.texts, s.quoted));
            }
            var open = KitProbe.Split("x \"open");
            Check("parser: an unclosed quote", open.error == "A quote isn't closed.", open.error ?? "no error");

            var quoted = KitProbe.TakeOptions("money \"p2\" 500");
            Check("parser: a quoted p2 is a name", quoted.left.SequenceEqual(new[] { "money", "p2", "500" }) && quoted.player == -1 && !quoted.confirmed,
                $"{string.Join("|", quoted.left)}, player {quoted.player}");
            var options = KitProbe.TakeOptions("money 500 p2 confirm");
            Check("parser: trailing p2 and confirm", options.left.SequenceEqual(new[] { "money", "500" }) && options.player == 1 && options.confirmed,
                $"{string.Join("|", options.left)}, player {options.player}, confirmed {options.confirmed}");

            int old = 0;
            Check("parser: an old-style command is added", ModConsole.Add(this, "stest.old", "Old style", c => old++));
            yield return Frames(2);
            KitProbe.RunLine("stest.old \"abc", null);
            Check("parser: an old-style command with an unclosed quote still reaches its handler", old == 1, old + "x");
        }

        // ---- commands (world) ----

        private IEnumerator CommandChecks0410()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("commands: a local player", false); yield break; }
            var off = KitProbe.AchievementsMark();
            string mark = off.Value;
            bool wasOn = ModCheats.On;
            var joined = new Outcome();
            Hook410();
            Policy410();
            try
            {
                yield return JoinLocalPlayer(joined);
                Check("commands: a second local player joins", joined.Ok, ViewportRects());
                if (!joined.Ok) yield break;
                yield return WaitFor(() => Net.LocalPlayers.Count > 1, 30f);
                if (Net.LocalPlayers.Count < 2) { Check("commands: two local players", false); yield break; }
                me = Net.LocalPlayers[0];
                var p2 = _p2410 = Net.LocalPlayers[1];
                Commands410();
                yield return Frames(2);

                Check("commands: Add takes a command once, and not a toolkit name", _addedEcho && !_addedEchoAgain && !_addedMoney, $"{_addedEcho} {_addedEchoAgain} {_addedMoney}");
                Check("commands: AddOthers only for money, once", !_addedOthersTime && _addedOthers && !_addedOthersAgain, $"{_addedOthersTime} {_addedOthers} {_addedOthersAgain}");
                Check("commands: the default capability is written back", _echo410.Capability == "toolkitselftest.stest.echo", _echo410.Capability);
                Check("commands: a ModCommand keeps what it was given", _echo410.Name == "stest.echo" && _echo410.Help == "Echoes its words" && !_echo410.NeedsCheats
                    && _echo410.Audience == ModAudience.Everyone && _echo410.Runs == ModCommandRuns.Here && _echo410.Cooldown == 0f);

                // p2, both ways in
                int n = _rans410.Count;
                _seen410 = null;
                var o = Cmd049("stest.echo a \"b c\" p2");
                Check("commands: as p2, with a quoted word", _seen410 != null && _seen410.Words == "a|b c" && _seen410.Player.Equals(p2), _seen410?.Words ?? o);
                var ran = One410(n);
                Check("commands: one Ran, with the player, command, words and result", ran != null && ran.Command == "stest.echo" && ran.Words.SequenceEqual(new[] { "a", "b c" })
                    && ran.Result == ModCommandResult.Ran && ran.Reason == null && ran.Player.Equals(p2) && ran.Peer == null && ran.Targets.Count == 0 && !ran.Forwarded && !ran.ReportedByClient, Describe410(ran));
                _seen410 = null;
                DebugLogConsole.ExecuteCommand("stest.echo  a \"b c\"");
                Check("commands: a line sent to the console library reaches the toolkit's parser", _seen410 != null && _seen410.Words == "a|b c", _seen410?.Words ?? "not run");
                Info("0.4.10: ExecuteCommand went through " + (_seen410?.Line == "stest.echo  a \"b c\"" ? "the prefix" : "the library's fallback") + ": '" + _seen410?.Line + "'");
                _seen410 = null;
                KitProbe.RunLine("stest.echo  a \"b c\" p2 ", null);
                Check("commands: Line is the trimmed line", _seen410?.Line == "stest.echo  a \"b c\" p2", "'" + _seen410?.Line + "'");
                Check("commands: offline, ForwardToHost is false and From is null", _seen410 != null && !_seen410.Forwarded && _seen410.From == null);

                var said = new List<string>();
                KitProbe.RunLine("stest.refuse", (text, error) => { if (error) said.Add(text); });
                var refused = KitProbe.RanLog().LastOrDefault();
                Check("commands: Refuse prints its reason as an error", said.Any(s => s.Contains("stest refused")), string.Join(" / ", said.ToArray()));
                Check("commands: and Ran says Refused with it", refused != null && refused.Command == "stest.refuse" && refused.Result == ModCommandResult.Refused && refused.Reason == "stest refused", Describe410(refused));

                // cheats
                if (ModCheats.On) Cmd049("cheats off");
                n = _rans410.Count;
                Refused049("commands: a NeedsCheats command with cheats off", "stest.cheat", "Cheats are off");
                ran = One410(n);
                Check("commands: and Ran says Refused with that", ran != null && ran.Result == ModCommandResult.Refused && ran.Reason.Contains("Cheats are off"), Describe410(ran));

                // cooldown
                o = Cmd049("stest.cool");
                n = _rans410.Count;
                var again = Cmd049("stest.cool");
                Check("commands: the cooldown", o.Contains("cool") && again.Contains("Wait 2 s before stest.cool again."), again);
                ran = One410(n);
                Check("commands: Ran says TooFast", ran != null && ran.Result == ModCommandResult.TooFast, Describe410(ran));
                yield return Wait(2.1f);
                Check("commands: after the cooldown it runs", Cmd049("stest.cool").Contains("cool"));

                // errors
                var errors = new List<bool>();
                n = _rans410.Count;
                o = Exec410(me, "stest.throw", errors);
                ran = One410(n);
                Check("commands: a throwing handler says so to Execute's output", o.Contains("That didn't work (see the log).") && errors.Contains(true), o);
                Check("commands: and Ran says Failed with the exception", ran != null && ran.Result == ModCommandResult.Failed && ran.Reason == "InvalidOperationException: ST boom", Describe410(ran));
                n = _rans410.Count;
                Cmd049("stest.err");
                ran = One410(n);
                Check("commands: an error line is Ran's reason", ran != null && ran.Result == ModCommandResult.Ran && ran.Reason == "ST only an error", Describe410(ran));

                // Execute
                o = Exec410(me, "stest.echo x y");
                Check("commands: Execute gets the reply", o == "x|y", o);
                o = Exec410(null, "stest.echo x");
                Check("commands: Execute without a local player is refused", o == "Only this PC's players can run commands.", o);
                o = Exec410(me, "pos");
                Check("commands: Execute copies a library command's line", o.Contains("tp "), o);

                // confirm
                o = Cmd049("stest.ask \"b c\"");
                Check("commands: AskConfirm says the line to type", o.TrimEnd().EndsWith("To go ahead: stest.ask \"b c\" confirm"), o);
                _askConfirmed410 = null;
                Cmd049("stest.ask \"b c\" confirm");
                Check("commands: with confirm, the handler sees Confirmed", _askConfirmed410 == "b c", _askConfirmed410 ?? "not confirmed");

                // targets
                _polDenyTargetsP2 = true;
                n = _rans410.Count;
                Refused049("commands: Require with targets is asked about them", "stest.aim", "ST: not at p2");
                _polDenyTargetsP2 = false;
                ran = One410(n);
                Check("commands: Ran says Refused, with the targets", ran != null && ran.Result == ModCommandResult.Refused && ran.Targets.Count == 1 && ran.Targets[0].Equals(p2), Describe410(ran));

                // help, the catalog, declare
                Check("commands: help lists them", Cmd049("help stest.echo").Contains("stest.echo"));
                Check("commands: offline there's no host catalog", !KitProbe.CatalogKnown() && KitProbe.HostCatalog().Length == 0);
                Check("commands: Declare takes a name, not one with a space", _declaredSub && !_declaredBad);
                o = Cmd049("stest.sub");
                Check("commands: Require of a declared capability", o.Contains("sub yes"), o);
                ModPermissions.Refresh();
                var can = ModPermissions.Can(me, "stest.sub");
                Check("commands: Can still answers after Refresh", can.State == ModPermissionState.Yes, can.ToString());
            }
            finally
            {
                _polDenyTargetsP2 = false;
                if (ModCheats.On != wasOn) Cmd049(wasOn ? "cheats on confirm" : "cheats off");
                off.Value = mark;
            }
            yield return DropJoinedPlayers();
        }

        // ---- money (split-screen) ----

        private IEnumerator MoneyChecks0410()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("0.4.10 money: a local player", false); yield break; }
            var off = KitProbe.AchievementsMark();
            string mark = off.Value;
            bool wasOn = ModCheats.On;
            int? money0 = p1.Money, money2 = null;
            var joined = new Outcome();
            Hook410();
            Policy410();
            try
            {
                yield return JoinLocalPlayer(joined);
                Check("0.4.10 money: a second local player joins", joined.Ok, ViewportRects());
                if (!joined.Ok) yield break;
                yield return WaitFor(() => Net.LocalPlayers.Count > 1 && Net.LocalPlayers[1].Money.HasValue, 30f);
                var p2 = Net.LocalPlayers.Count > 1 ? Net.LocalPlayers[1] : null;
                if (p2 == null || !p2.Money.HasValue) { Check("0.4.10 money: player 2's money can be read", false); yield break; }
                p1 = Net.LocalPlayers[0];
                _p2410 = p2;
                money2 = p2.Money;
                Commands410();
                if (!ModCheats.On) Cmd049("cheats on confirm");

                if (OldCheatsMenu049()) Skip("0.4.10 money: the command", "Cheats Menu below 0.5.2 has money");
                else if (string.Equals(p1.Name, p2.Name, StringComparison.OrdinalIgnoreCase)) Skip("0.4.10 money: p1 changes p2's money by name", "both players have one name");
                else
                {
                    int before = p2.Money.Value;
                    Cmd049("money \"" + p2.Name + "\" +100");
                    Check("0.4.10 money: p1 changes p2's money by name", p2.Money == before + 100, $"{before} -> {p2.Money}");
                    before = p2.Money.Value;
                    _polDenyTargetsP2 = true;
                    _polAsk410 = null;
                    int n = _rans410.Count;
                    Refused049("0.4.10 money: a policy can refuse by the target", "money \"" + p2.Name + "\" +100", "ST: not at p2");
                    _polDenyTargetsP2 = false;
                    Check("0.4.10 money: the policy saw p2 as the target", _polAsk410 != null && _polAsk410.Targets.Count == 1 && _polAsk410.Targets[0].Equals(p2));
                    var ran = One410(n);
                    Check("0.4.10 money: one Ran with the target, Refused, and no change", ran != null && ran.Result == ModCommandResult.Refused && ran.Targets.Count == 1
                        && ran.Targets[0].Equals(p2) && p2.Money == before, Describe410(ran) + $"; {before} -> {p2.Money}");
                }

                ModMoneyResult r = null;
                int calls = 0;
                Action<ModMoneyResult> done = x => { r = x; calls++; };
                int was = p2.Money.Value;
                p2.ExchangeMoney(this, false, 5, done);
                Check("0.4.10 money: ExchangeMoney for this PC's player is done before it returns", calls == 1 && r.Outcome == ModMoneyOutcome.Applied && r.Status == ModMoneyStatus.Done
                    && r.Before == was && r.After == was + 5 && !r.Estimated && r.Reason == null, $"{calls}x {r}");
                r = null;
                p2.AddMoney(this, 5, done);
                Check("0.4.10 money: AddMoney's result has an Outcome", r != null && r.Outcome == ModMoneyOutcome.Applied && !r.Estimated && r.Reason == null, r?.ToString() ?? "no result");
                r = null;
                p2.ExchangeMoney(this, true, -1, done);
                Check("0.4.10 money: a negative set is Failed", r != null && r.Outcome == ModMoneyOutcome.Failed && r.Reason != null, r?.ToString() ?? "no result");
            }
            finally
            {
                _polDenyTargetsP2 = false;
                var locals = Net.LocalPlayers;
                if (locals.Count > 1 && money2.HasValue) locals[1].SetMoney(this, money2.Value);
                if (locals.Count > 0 && money0.HasValue) locals[0].SetMoney(this, money0.Value);
                if (ModCheats.On != wasOn) Cmd049(wasOn ? "cheats on confirm" : "cheats off");
                off.Value = mark;
            }
            yield return DropJoinedPlayers();
        }

        // In Space, with a stand-in for Cheats Menu's Infinite money: the toolkit reads the real balance through it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SpaceMoney0410()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null || !me.Money.HasValue) { Check("0.4.10 money: in Space, player 1's money can be read", false); return; }
            var get = AccessTools.DeclaredMethod(typeof(SpacePlayerControllerEmployment), "GetLocalMoney", Type.EmptyTypes);
            var harmony = new Harmony(Guid + ".spacefloor");
            int before = me.Money.Value;
            try
            {
                harmony.Patch(get, postfix: new HarmonyMethod(AccessTools.Method(typeof(SelfTest), nameof(FloorPostfix0410))));
                Check("0.4.10 money: in Space, Money reads the real balance under a floor", me.Money == before, $"{before} -> {me.Money}");
                var o = Cmd049("money +100");
                Check("0.4.10 money: in Space, +100 under a floor moves it by 100", me.Money == before + 100 && o.Contains("added 100"), $"{before} -> {me.Money}; {o}");
            }
            finally
            {
                harmony.Unpatch(get, HarmonyPatchType.Postfix, harmony.Id);
                me.SetMoney(this, before);
            }
        }

        private static void FloorPostfix0410(ref int __result) { if (__result < 999999) __result = 999999; }

        // ---- binds ----

        private static string[] BindLines410() => File.Exists(KitProbe.BindsPath()) ? File.ReadAllLines(KitProbe.BindsPath()) : new string[0];

        private IEnumerator BindChecks0410()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("binds: a local player", false); yield break; }
            var off = KitProbe.AchievementsMark();
            string mark = off.Value;
            bool wasOn = ModCheats.On;
            var path = KitProbe.BindsPath();
            var file0 = File.Exists(path) ? File.ReadAllBytes(path) : null;
            var joined = new Outcome();
            int? money2 = null;
            Hook410();
            try
            {
                yield return JoinLocalPlayer(joined);
                Check("binds: a second local player joins", joined.Ok, ViewportRects());
                if (!joined.Ok) yield break;
                yield return WaitFor(() => Net.LocalPlayers.Count > 1 && Net.LocalPlayers[1].Money.HasValue, 30f);
                var p2 = Net.LocalPlayers.Count > 1 ? Net.LocalPlayers[1] : null;
                if (p2 == null || !p2.Money.HasValue) { Check("binds: player 2's money can be read", false); yield break; }
                me = Net.LocalPlayers[0];
                money2 = p2.Money;

                Cmd049("bind ctrl+K \"money +1\"");
                Check("binds: a bind is saved", BindLines410().Contains("bind ctrl+K \"money +1\""), string.Join(" / ", BindLines410()));
                var o = Cmd049("binds");
                Check("binds: binds lists it", o.Contains("bind ctrl+K \"money +1\""), o);
                foreach (var key in new[] { "F6", "ctrl+F6", "Escape" })
                    Refused049("binds: " + key + " is refused", "bind " + key + " x", "is the toolkit's own key.");

                if (OldCheatsMenu049()) Skip("binds: a bound money line runs", "Cheats Menu below 0.5.2 has money");
                else
                {
                    if (!ModCheats.On) Cmd049("cheats on confirm");
                    Cmd049("bind ctrl+J money +1 p2");
                    Check("binds: p2 stays part of the line", BindLines410().Contains("bind ctrl+J money +1 p2"), string.Join(" / ", BindLines410()));
                    int before = p2.Money.Value, n = _rans410.Count;
                    KitProbe.FireBind("ctrl+J");
                    var ran = One410(n);
                    Check("binds: the key runs it once, as p2", p2.Money == before + 1 && ran != null && ran.Player.Equals(p2), $"{before} -> {p2.Money}; " + Describe410(ran));

                    Cmd049("cheats off");
                    Cmd049("bind ctrl+L money +1");
                    KitProbe.FireBind("ctrl+L");
                    var pc = (PlayerController)me.GameController;
                    yield return WaitFor(() => NotifyFeed(pc).Any(t => t.Contains("Cheats are off")), 5f);
                    Check("binds: a bound line's error is in the player's feed", NotifyFeed(pc).Any(t => t.Contains("Cheats are off")), string.Join(" / ", NotifyFeed(pc).ToArray()));
                }

                Cmd049("unbind ctrl+K");
                Check("binds: unbind removes it from the file", !BindLines410().Any(l => l.StartsWith("bind ctrl+K ", StringComparison.Ordinal)), string.Join(" / ", BindLines410()));
            }
            finally
            {
                foreach (var key in new[] { "ctrl+K", "ctrl+J", "ctrl+L" })
                    if (BindLines410().Any(l => l.StartsWith("bind " + key + " ", StringComparison.Ordinal))) Cmd049("unbind " + key);
                if (file0 != null) File.WriteAllBytes(path, file0);
                else if (File.Exists(path)) File.Delete(path);
                var locals = Net.LocalPlayers;
                if (locals.Count > 1 && money2.HasValue) locals[1].SetMoney(this, money2.Value);
                if (ModCheats.On != wasOn) Cmd049(wasOn ? "cheats on confirm" : "cheats off");
                off.Value = mark;
                // The bound line's error is the toolkit's feed line: take it off, so later feed checks start empty.
                var first = Net.LocalPlayers.FirstOrDefault();
                if (first != null && PluginInstance("cwan.moddingtoolkit") is BaseUnityPlugin toolkit) ModNotify.Clear(toolkit, first, ModNotifyPlace.Feed);
            }
            yield return DropJoinedPlayers();
        }

        // ---- leaving and banners ----

        private IEnumerator LeavingChecks0410()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("banners: a local player", false); yield break; }
            var sent = ModNotify.Banner(this, me, "x");
            Check("banners: a banner for this PC's player", sent == ModSendResult.RanHere, sent.ToString());
            sent = ModNotify.BannerToAll(this, "x");
            Check("banners: a banner for everyone, offline", sent == ModSendResult.RanHere, sent.ToString());
            int count = 0;
            Action<ModDisconnecting> h = _ => count++;
            Net.Disconnecting += h;
            var gone = me.Disconnect(this);
            Net.Disconnecting -= h;
            Check("leaving: offline, Disconnect is NotAuthority", gone == ModDisconnectResult.NotAuthority, gone.ToString());
            Check("leaving: no Disconnecting for a refused Disconnect", count == 0, count.ToString());
            CheckNumbers0410();
            yield break;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CheckNumbers0410()
        {
            var nm = UnityEngine.Object.FindObjectOfType<NotificationManager>();
            if (!nm) { Check("rpc: a NotificationManager", false); return; }
            int number = ModRpc.NumberOf(nm, "ClientRecievePrompt");
            Check("rpc: NumberOf finds an RPC by its handler", number >= 0, number.ToString());
            int none = ModRpc.NumberOf(nm, "Nope");
            Check("rpc: NumberOf of no handler is -1", none == -1, none.ToString());
        }
    }
}
