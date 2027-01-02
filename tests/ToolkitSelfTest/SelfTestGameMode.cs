// 0.9.0, the game mode switch (Only = gamemode). This PC is the host or plays alone, starts on the island, and has Cheats
// Menu 0.6.1 installed for the boost rows (skipped without it). The two trips to the empty world need a game that has it.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private string _gmText = "";
        private int _gmSets;

        private static ModGameModeOptions Gm(string name, params string[] leaveOn) =>
            new ModGameModeOptions { Pack = "st", Mode = name.ToLowerInvariant(), Name = name, LeaveOn = leaveOn };

        private IEnumerator GameModeChecks()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null || !Net.IsAuthority || ModWorld.Kind != WorldKind.Island) { Skip("gamemode", "needs a local player on the island, on the authority"); yield break; }
            var active = _wc.Activation;
            bool wasActive = active.Value;
            active.Value = true;
            _wc.StepBackInGameModes("self-test");
            yield return Wait(1.5f);   // the world's file is written, the change of ActiveHere raised
            Check("gamemode: free roam to start with", !ModGameMode.Running && ModGameMode.Current == null && ModGameMode.Allows("cheats") && ModGameMode.WhyOff("cheats") == null);
            Check("gamemode: the self-test's file is active here", _wc.ActiveHere);

            var changed = new List<string>();
            var here = new List<bool>();
            Action onChanged = () => changed.Add($"{ModGameMode.Running}:{ModGameMode.Current?.Name}:{ModWorld.Kind}");
            Action<bool> onHere = v => here.Add(v);
            ModGameMode.Changed += onChanged;
            _wc.ActiveHereChanged += onHere;
            ModGameModeHold hold = null;
            try
            {
                byte[] file = WorldFileBytes();
                string why;
                hold = ModGameMode.Begin(this, Gm("Race", "disasters"), out why);
                bool hereNow = _wc.ActiveHere;
                Check("gamemode: Begin gives an active hold", hold != null && hold.Active && why == null, why ?? "");
                if (hold == null) yield break;
                Check("gamemode: ActiveHere is false in the same frame, and said so", !hereNow && here.SequenceEqual(new[] { false }), $"{hereNow}, {string.Join(",", here)}");
                var now = ModGameMode.Current;
                Check("gamemode: Current is the mode", ModGameMode.Running && now != null && now.Name == "Race" && now.Pack == "st" && now.Mode == "race" && now.Owner == Guid && now.OwnerName.Length > 0, $"{now?.Name}, {now?.Owner}, {now?.OwnerName}");
                Check("gamemode: Changed came once", changed.Count == 1 && changed[0].StartsWith("True:Race"), string.Join(" ", changed));
                Check("gamemode: Allows and WhyOff", ModGameMode.Allows("disasters") && !ModGameMode.Allows("cheats") && !ModGameMode.Allows("building")
                    && ModGameMode.WhyOff("cheats") == "Cheats are off while Race is running." && ModGameMode.WhyOff("building") == "Off while Race is running."
                    && ModGameMode.WhyOff("disasters") == null);
                Check("gamemode: a second Begin is refused and names the holder", ModGameMode.Begin(this, Gm("Tag"), out why) == null
                    && why == now.OwnerName + " already has control (Race).", why);
                Check("gamemode: Available stays true when Begin says no for now", ModGameMode.Available);

                changed.Clear(); here.Clear();
                hold.Change(Gm("Tag"));
                Check("gamemode: Change goes on without free roam", ModGameMode.Current?.Name == "Tag" && changed.SequenceEqual(new[] { "True:Tag:Island" }) && here.Count == 0, string.Join(" ", changed));

                changed.Clear(); here.Clear();
                hold.Dispose();
                Check("gamemode: Dispose is free roam, ActiveHere true again", !hold.Active && !ModGameMode.Running && _wc.ActiveHere && here.SequenceEqual(new[] { true }) && changed.Count == 1, string.Join(" ", changed));
                hold.Dispose();
                hold.Change(Gm("Late"));
                Check("gamemode: Dispose twice and Change after the end do nothing", !ModGameMode.Running && changed.Count == 1);

                yield return Wait(1.5f);
                byte[] after = WorldFileBytes();
                if (file == null || after == null) Skip("gamemode: the world's file is byte for byte the same", "the file can't be read on this edition");
                else Check("gamemode: the world's file is byte for byte the same", file.SequenceEqual(after), $"{file.Length} -> {after.Length} bytes");

                // Dispose inside Changed, then inside ActiveHereChanged: the last value raised has to be the real one.
                ModGameModeHold inner = null;
                string refusedInside = null;
                Action disposes = () =>
                {
                    if (!ModGameMode.Running) ModGameMode.Begin(this, Gm("Inside"), out refusedInside);   // the free-roam round
                    else inner?.Dispose();
                };
                changed.Clear(); here.Clear();
                inner = ModGameMode.Begin(this, Gm("One"), out why);
                ModGameMode.Changed += disposes;
                inner.Change(Gm("Two"));
                ModGameMode.Changed -= disposes;
                Check("gamemode: Dispose inside Changed is carried out after the round", !inner.Active && !ModGameMode.Running && _wc.ActiveHere
                    && changed.Count > 0 && changed[changed.Count - 1].StartsWith("False") && here.Count > 0 && here[here.Count - 1], $"{string.Join(" ", changed)}; here {string.Join(",", here)}");
                Check("gamemode: Begin inside Changed is refused", refusedInside == "Not from inside a Changed handler: try again in the next update.", refusedInside ?? "not asked");
                changed.Clear(); here.Clear();
                ModGameModeHold second = null;
                Action<bool> lets = v => { if (!v) second?.Dispose(); };
                _wc.ActiveHereChanged += lets;
                // Left on at first, so ActiveHere goes false only at the Change, when the hold is there to dispose.
                second = ModGameMode.Begin(this, Gm("Three", "self-test"), out why);
                second.Change(Gm("Four"));
                _wc.ActiveHereChanged -= lets;
                Check("gamemode: Dispose inside ActiveHereChanged is carried out after the round", !second.Active && !ModGameMode.Running && _wc.ActiveHere
                    && changed.Count > 0 && changed[changed.Count - 1].StartsWith("False") && here.SequenceEqual(new[] { false, true }), $"{string.Join(" ", changed)}; here {string.Join(",", here)}");

                bool threw = false;
                try { ModGameMode.Begin(null, null, out why); } catch (ArgumentNullException) { threw = true; }
                bool badName = false;
                try { _wc.StepBackInGameModes("two words"); } catch (ArgumentException) { badName = true; }
                Check("gamemode: Begin without a mod and a bad feature name throw", threw && badName);
                ModGameMode.CarriesOn(this);

                var holder = MakeHolder();
                if (holder == null) Skip("gamemode: a destroyed mod's hold ends", "a plugin can't be destroyed on this edition");
                else
                {
                    var theirs = ModGameMode.Begin(holder, null, out why);
                    Check("gamemode: no options count as empty ones, named after the mod", theirs != null && ModGameMode.Current.Name == "Self-test holder" && ModGameMode.Current.Pack == "", why ?? ModGameMode.Current?.Name);
                    DestroyHolder(holder);
                    yield return Wait(0.5f);
                    Check("gamemode: a destroyed mod's hold ends within half a second", theirs != null && !theirs.Active && !ModGameMode.Running);
                }

                yield return GameModeUnloads(changed, here);
            }
            finally
            {
                ModGameMode.Changed -= onChanged;
                _wc.ActiveHereChanged -= onHere;
                hold?.Dispose();
            }
            yield return GameModeKeepTyped();
            yield return GameModeCheats();
            active.Value = wasActive;
        }

        private const string GmMod = "Toolkit SelfTest", GmKick = "cwan.toolkitselftest.kick";

        // Users' cheats off during a mode: the permission check, the cheats command, the texts, and Cheats Menu's boost.
        private IEnumerator GameModeCheats()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null || ModWorld.Kind != WorldKind.Island) { Skip("gamemode: cheats", "needs a local player on the island"); yield break; }
            yield return WaitFor(() => me.Money.HasValue, 30f);
            var mark = KitProbe.AchievementsMark();
            string markWas = mark.Value;
            bool wasOn = ModCheats.On;
            ModPermissions.Declare(this, GmKick, false, ModAudience.HostOnly, "kicking");
            ModGameModeHold hold = null;
            try
            {
                if (!ModCheats.On) Cmd049("cheats on");
                if (!ModCheats.On) Cmd049("cheats confirm");
                Check("gamemode: cheats are on before the mode", ModCheats.On);
                yield return Wait(1f);

                bool cm = PluginVersion("cwan.cheatsmenu") != null;
                Func<float> speed = () => Pm6Character(me).GetPlayerCharacterMovement().GetSpeedMultiplier();
                if (!cm) Skip("gamemode: Cheats Menu's speed boost goes and comes back", "Cheats Menu isn't installed");
                else
                {
                    Cmd049("speed 2");
                    yield return WaitFor(() => Mathf.Approximately(speed(), 2f), 5f);
                    Check("gamemode: speed 2x before the mode (Cheats Menu " + PluginVersion("cwan.cheatsmenu") + ")", Mathf.Approximately(speed(), 2f), speed().ToString("F2"));
                }

                var feed = new List<string>();
                var grab = StGame.HookUnityLog((msg, st, type) => { if (msg.Contains("Off while")) feed.Add(msg); });
                string why;
                try { hold = ModGameMode.Begin(this, Gm("Race"), out why); }
                finally { StGame.UnhookUnityLog(grab); }
                Check("gamemode: the host's feed line names the mod and what's off", feed.Any(l => l.Contains("Off while Race is running (" + GmMod + "): cheats, " + GmMod + ".")), string.Join(" / ", feed));

                if (cm)
                {
                    yield return WaitFor(() => Mathf.Approximately(speed(), 1f), 5f);
                    Check("gamemode: speed 1x during the mode", Mathf.Approximately(speed(), 1f), speed().ToString("F2"));
                    var o = Cmd049("speed 2");
                    yield return Wait(1f);
                    Check("gamemode: speed is refused during the mode", o.Contains("ERROR: ") && Mathf.Approximately(speed(), 1f), o);
                }

                Check("gamemode: ModCheats.On stays true on the host", ModCheats.On);
                var can = ModPermissions.Can(me, Money049);
                Check("gamemode: money is refused with the mode's name", can.State == ModPermissionState.No && can.Reason == "Cheats are off while Race is running.", can.ToString());
                Refused049("gamemode: money typed is refused", "money +5", "Cheats are off while Race is running.");
                Refused049("gamemode: money for a player is refused", "money \"" + me.Name + "\" +5", "Cheats are off while Race is running.");
                int had = me.Money ?? 0;
                var bound = new List<string>();
                var boundGrab = StGame.HookUnityLog((msg, st, type) => bound.Add(msg));
                try { Cmd049("bind ctrl+F7 \"money +1\""); KitProbe.FireBind("ctrl+F7"); }
                finally { StGame.UnhookUnityLog(boundGrab); }
                yield return Wait(1f);
                Cmd049("unbind ctrl+F7");
                Check("gamemode: a bound key is refused too", bound.Any(l => l.Contains("Cheats are off while Race is running.")) && (me.Money ?? 0) == had, string.Join(" / ", bound));
                can = ModPermissions.Can(me, GmKick);
                Check("gamemode: moderation, which isn't a cheat, is allowed", can.State == ModPermissionState.Yes, can.ToString());

                var state = Cmd049("cheats");
                Check("gamemode: cheats names the mode and the mod", state.Contains("Cheats are on in this world. Race is running (" + GmMod + "): players' cheats are off until it ends."), state);
                yield return GameModeMenuLine(me, "Race is running (" + GmMod + "). Cheats are off until it ends.");
                var debug = string.Join(" / ", KitProbe.DebugSection("Game mode"));
                Check("gamemode: the debug screen names the mode and the mod", debug == "game mode: Race (st:race), " + GmMod, debug);

                Cmd049("cheats off");
                Check("gamemode: cheats off works during a mode", !ModCheats.On);
                state = Cmd049("cheats");
                Check("gamemode: cheats with cheats off says a mode is running", state.Contains("Cheats are off in this world") && state.Contains("Race is running (" + GmMod + ")."), state);
                yield return GameModeMenuLine(me, "Race is running (" + GmMod + ").");
                var on = Cmd049("cheats on");
                if (!ModCheats.On) on += " / " + Cmd049("cheats confirm");
                Check("gamemode: cheats on works during a mode and says when players can use them", ModCheats.On && on.Contains("Cheats are on in this world. Players can use them when Race is over."), on);
                on = Cmd049("cheats on");
                Check("gamemode: the same when they're on already", on.Contains("Players can use them when Race is over."), on);

                hold.Change(new ModGameModeOptions());
                state = Cmd049("cheats");
                Check("gamemode: without a name the mod's is used, once", state.Contains(GmMod + " is running: players' cheats"), state);
                debug = string.Join(" / ", KitProbe.DebugSection("Game mode"));
                Check("gamemode: and the debug screen has it", debug == "game mode: " + GmMod + " (:), " + GmMod, debug);
                yield return GameModeMenuLine(me, GmMod + " is running. Cheats are off until it ends.");

                hold.Dispose();
                can = ModPermissions.Can(me, Money049);
                Check("gamemode: money is allowed again afterwards", can.State == ModPermissionState.Yes, can.ToString());
                if (cm)
                {
                    // cheats off during the mode: Cheats Menu 0.6.1 keeps the stored boost, so it comes back here too.
                    yield return WaitFor(() => Mathf.Approximately(speed(), 2f), 5f);
                    Check("gamemode: speed 2x again after the mode", Mathf.Approximately(speed(), 2f), speed().ToString("F2"));
                    Cmd049("speed 1");
                }
            }
            finally
            {
                hold?.Dispose();
                if (ModCheats.On != wasOn) Cmd049(wasOn ? "cheats on" : "cheats off");
                mark.Value = markWas;
            }
        }

        private IEnumerator GameModeMenuLine(ModPlayer p, string line)
        {
            yield return OpenMenu(p);
            var info = KitProbe.Rows(p).Where(r => r.Kind == "info").Select(r => r.Label).ToList();
            Check("gamemode: the Mods menu says \"" + line + "\"", info.Contains(line), string.Join(" / ", info));
            yield return CloseMenu(p);
        }

        private byte[] WorldFileBytes()
        {
            try
            {
                string root = SaveGameManager.Instance.GetFullSavePath().TrimEnd('/', '\\');
                var path = Path.GetFullPath(root + "/GameSaves/SaveSlot_" + _wc.Slot + "/Mods/" + Guid + ".cfg");
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch { return null; }
        }

        private IEnumerator GmTrip(bool leave)
        {
            var to = leave ? WorldKind.Island : WorldKind.Empty;
            yield return WaitFor(() => HawkSceneManager.HasFinishedAllSceneAsyncLoading(), 30f);
            var started = leave ? ModEmptyWorld.Leave(this) : ModEmptyWorld.Go(this);
            Check("gamemode: the trip to " + to + " started", started.Started, $"{started.Status}, {started.Reason}");
            if (!started.Started) yield break;
            yield return WaitFor(() => ModWorld.Kind == to, 120f);
            yield return WaitFor(() => Net.LocalPlayers.FirstOrDefault()?.Position.HasValue == true, 30f);
            yield return Wait(3f);
        }

        // Two unloads with a mode running: once with the hold open, once let go in an Unloading handler.
        private IEnumerator GameModeUnloads(List<string> changed, List<bool> here)
        {
            yield return WaitFor(() => ModEmptyWorld.Available, 30f);
            if (!ModEmptyWorld.Available) { Skip("gamemode: world unload", "this game has no empty world to travel to"); yield break; }
            for (int round = 1; round <= 2; round++)
            {
                bool letGo = round == 2;
                string what = "gamemode: unload " + (letGo ? "(let go in Unloading)" : "(hold open)");
                string why, inLoaded = null;
                var hold = ModGameMode.Begin(this, Gm("Trip"), out why);
                Check(what + ": held before the trip", hold != null, why ?? "");
                if (hold == null) yield break;
                var during = new List<string>();
                Action<WorldKind> unloading = k =>
                {
                    if (letGo) hold.Dispose();
                    string refused;
                    ModGameMode.Begin(this, Gm("Late"), out refused);
                    hold.Change(Gm("Late"));
                    during.Add($"{k} running {ModGameMode.Running} active {hold.Active} name {ModGameMode.Current?.Name} here {_wc.ActiveHere}; {refused}");
                };
                Action<WorldKind> loaded = k => ModGameMode.Begin(this, Gm("Early"), out inLoaded);
                ModWorld.Unloading += unloading;
                ModWorld.Loaded += loaded;
                changed.Clear(); here.Clear();
                try { yield return GmTrip(false); }
                finally { ModWorld.Unloading -= unloading; ModWorld.Loaded -= loaded; }
                // Let go in the handler: Active is false there. Left open: still true, and the toolkit drops it.
                var me = ModGameMode.Running ? "still running" : "free";
                Check(what + ": in Unloading the mode still runs, Begin is refused, Change does nothing", during.Count == 1
                    && during[0].Contains("running True") && during[0].Contains("active " + !letGo) && during[0].Contains("name Trip here False")
                    && (during[0].EndsWith(letGo ? "No world is loaded." : "already has control (Trip).")), string.Join(" | ", during));
                Check(what + ": afterwards free roam, the hold ended", !hold.Active && !ModGameMode.Running, me);
                Check(what + ": one Changed, with no world, and no ActiveHere true while the old world was there", changed.SequenceEqual(new[] { "False::None" }) && !here.Contains(true),
                    $"{string.Join(" ", changed)}; here {string.Join(",", here)}");
                Check(what + ": Begin inside Loaded is refused", inLoaded == "Not from inside a Loaded handler: try again in the next update.", inLoaded ?? "not asked");
                if (ModWorld.Kind != WorldKind.Empty) yield break;
                yield return GmTrip(true);
                if (ModWorld.Kind != WorldKind.Island) yield break;
                yield return Wait(2f);
                Check(what + ": back on the island the file is active here again", _wc.ActiveHere);
            }
        }

        private void GmPage(MenuPage p) =>
            p.AddInput("ST gm text", () => _gmText, t => { _gmText = t; _gmSets++; }, new MenuInputOptions { Validate = t => t == "bad" ? "ST not that" : null });

        private IEnumerator GameModeKeepTyped()
        {
            var p = Net.LocalPlayers.FirstOrDefault();
            if (p == null) yield break;
            _gmText = ""; _gmSets = 0;
            var w = ModUI.OpenWindow(this, p, "ST game mode", GmPage);
            yield return Frames(3);
            Check("gamemode: KeepTyped with nothing typed answers true", w.Active && w.KeepTyped() && _gmSets == 0, w.Error);
            KitProbe.Press(p, "ST gm text");
            yield return Frames(2);
            yield return Type047b("kept");
            bool open = KitProbe.FieldOpen("ST gm text");
            bool took = w.KeepTyped();
            Check("gamemode: KeepTyped takes a good text as Enter does", open && took && _gmText == "kept" && !KitProbe.FieldOpen("ST gm text"), $"open {open}, {took}, '{_gmText}'");
            _gmText = "";
            yield return Frames(2);
            KitProbe.Press(p, "ST gm text");
            yield return Frames(2);
            yield return Type047b("bad");
            took = w.KeepTyped();
            Check("gamemode: KeepTyped leaves a refused text in the open field", !took && _gmText == "" && KitProbe.FieldOpen("ST gm text"), $"{took}, '{_gmText}'");
            w.Close();
            yield return Frames(3);
            Check("gamemode: KeepTyped on a closed window answers true", w.KeepTyped());
        }
    }
}
