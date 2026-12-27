// The game fixes, the command cooldown and the clocks (--only after070). One source for both editions.
// In the offline world: the fixes' switches, a command run by nobody against a player's cooldown, and the clocks over long
// frames. With [SelfTest] After070Eos set (the Crossplay exe or Game Pass), also from the main menu: a friends-only host
// over EOS with only the saved option set, and the Epic hosting fix's proof on that session, which sends nothing to Epic.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using BepInEx.Configuration;
using BepInEx.Logging;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string A070HostTools = "cwan.hosttools";
        private const string A070FriendsLine = "friends-only from the start: the game would have opened this lobby to everyone first; it starts friends-only";
        private const BindingFlags A070Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private ConfigEntry<string> _a070Eos;

        private void AwakeAfter070() => _a070Eos = BindConfig("SelfTest", "After070Eos", "",
            "after070: also host friends-only over EOS and prove the Epic hosting fix (the Crossplay exe or Game Pass). hosttools: with HostTools loaded; alone: without it; empty: no hosting.",
            new AcceptableValueList<string>("", "hosttools", "alone"));

        /// <summary>The game's (Unity's) log lines and every plugin's, in the order they were written.</summary>
        private sealed class A070Log : ILogListener
        {
            private readonly List<string> _lines = new List<string>(), _game = new List<string>();
            private object _unity;

            public A070Log()
            {
                _unity = StGame.HookUnityLog((msg, st, type) => { Add(msg); lock (_lines) _game.Add(msg); });
                BepInEx.Logging.Logger.Listeners.Add(this);
            }

            public LogLevel LogLevelFilter => LogLevel.All;

            // Unity's lines come through the hook above, whatever BepInEx's own setting for them says.
            public void LogEvent(object sender, LogEventArgs e)
            {
                if ((sender as ILogSource)?.SourceName?.StartsWith("Unity", StringComparison.Ordinal) == true) return;
                Add(e.Data?.ToString());
            }

            private void Add(string line) { if (line != null) lock (_lines) _lines.Add(line); }

            public List<string> Lines { get { lock (_lines) return _lines.ToList(); } }

            /// <summary>The game's (Unity's) lines only: the plugins' own lines can quote them, later (the kit's echo does).</summary>
            public List<string> Game { get { lock (_lines) return _game.ToList(); } }

            public bool Has(string part) => Lines.Any(l => l.Contains(part));

            public void Dispose()
            {
                if (_unity == null) return;
                BepInEx.Logging.Logger.Listeners.Remove(this);
                StGame.UnhookUnityLog(_unity);
                _unity = null;
            }
        }

        // ================================================================== the offline world

        private IEnumerator After070Checks()
        {
            A070Switches();
            yield return A070Cooldown();
            yield return A070Clocks();
        }

        private void A070Switches()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("after070: a local player for the commands", false); return; }
            bool steam = GameInfo.Flavour == BuildFlavour.Steam;
            string epicOn = steam ? "Epic hosting crash: not needed: the Steam exe doesn't host through Epic" : "Epic hosting crash: on";
            const string friendsOn = "friends-only from the start: on";
            var list = Exec410(me, "fixes").Split('\n');
            Check("after070: fixes lists the Epic fix " + (steam ? "as not needed" : "as on") + " and the friends-only fix as on",
                list.Contains(epicOn) && list.Contains(friendsOn), string.Join(" / ", list));
            string off = Exec410(me, "fixes friendsonly off"), on = Exec410(me, "fixes friendsonly on");
            Check("after070: the friends-only fix switches off and on",
                A070Line(off, "friends-only from the start: off (setting)") && A070Line(on, friendsOn), off + " / " + on);
            off = Exec410(me, "fixes epiccrash off");
            on = Exec410(me, "fixes epiccrash on");
            Check("after070: the Epic fix's switch", A070Line(off, steam ? epicOn : "Epic hosting crash: off (setting)") && A070Line(on, epicOn), off + " / " + on);
            var errors = new List<bool>();
            string bad = Exec410(me, "fixes nosuchfix on", errors);
            Check("after070: an unknown fix is an error that names the three", errors.Contains(true) && bad.Contains("vehiclecamera|epiccrash|friendsonly"), bad);
        }

        private static bool A070Line(string said, string line) => said.Split('\n').Contains(line);

        // The toolkit's own gate, with a call no player made: the console always has a player in a world, so none of the
        // public ways to run a command reaches that case here.
        private static bool A070NoPlayerCooldownOk(string command)
        {
            var feature = typeof(ModConsole).Assembly.GetType("ModdingToolkit.ConsoleFeature", true);
            var table = (IDictionary)feature.GetField("Table", A070Any).GetValue(null);
            var ctor = typeof(ConsoleCall).GetConstructors(A070Any).Single(c => c.GetParameters().Length == 3);
            var call = ctor.Invoke(new object[] { command, new string[0], null });
            return (bool)feature.GetMethod("CooldownOk", A070Any).Invoke(null, new[] { table[command], call });
        }

        private IEnumerator A070Cooldown()
        {
            Commands410();
            var me = Net.LocalPlayers.FirstOrDefault();
            if (me == null) { Check("after070: a local player for the cooldown", false); yield break; }
            yield return Wait(2.5f);   // an earlier section may have run it
            string first = Exec410(me, "stest.cool");
            bool nobody = A070NoPlayerCooldownOk("stest.cool");
            string second = Exec410(me, "stest.cool");
            bool nobodyAgain = A070NoPlayerCooldownOk("stest.cool");
            Check("after070: a command run by nobody right after the player's runs", first == "cool" && nobody, $"player '{first}', nobody {nobody}");
            Check("after070: the player's second run says Wait", second.Contains("before stest.cool again."), second);
            Check("after070: nobody waits for its own earlier run", !nobodyAgain);
        }

        // Information only: which clocks keep up with real time over long frames.
        private IEnumerator A070Clocks()
        {
            yield return null;
            float real = Time.realtimeSinceStartup, unscaled = Time.unscaledTime, game = Time.time;
            for (int i = 0; i < 12; i++)
            {
                Thread.Sleep(350);
                yield return null;
            }
            Info($"after070 clocks: 12 frames with a 350 ms sleep: real {Time.realtimeSinceStartup - real:F2} s, unscaledTime {Time.unscaledTime - unscaled:F2} s, "
                + $"Time.time {Time.time - game:F2} s (maximumDeltaTime {Time.maximumDeltaTime:F3}, timeScale {Time.timeScale:F2})");
        }

        // ================================================================== the EOS host (the main menu)

        private IEnumerator After070Eos()
        {
            string mode = _a070Eos.Value.Trim();
            if (mode.Length == 0) { Info("after070: no EOS host in this run ([SelfTest] After070Eos is empty)"); yield break; }
            if (GameInfo.Flavour == BuildFlavour.Steam) { Check("after070: the EOS host needs the Crossplay exe or Game Pass", false, "this is the Steam exe"); yield break; }
            bool hostTools = mode == "hosttools";
            bool loaded = PluginLoaded(A070HostTools);
            Check(hostTools ? "after070: HostTools is loaded" : "after070: HostTools isn't loaded", loaded == hostTools, $"loaded {loaded}");
            if (loaded != hostTools) yield break;
            if (hostTools && !A070HostToolsReady()) yield break;

            var log = new A070Log();
            try
            {
                var hosted = new Outcome();
                yield return HostEosAlone(true, hosted);
                if (hosted.Ok)
                {
                    Check("after070: EOS's own lookup of the session says friends-only", log.Has("EOS self-lookup FriendsOnly"),
                        log.Lines.LastOrDefault(l => l.Contains("EOS self-lookup")) ?? "no lookup line");
                    if (hostTools) Info($"after070: the toolkit's friends-only line is {(log.Has(A070FriendsLine) ? "there" : "absent (HostTools set it first)")}");
                    else Check("after070: the toolkit's fix says the lobby starts friends-only", log.Has(A070FriendsLine));

                    if (A070EpicProof(log))
                    {
                        int frames = Time.frameCount;
                        yield return Wait(10f);
                        Check("after070 epic: the game still runs 10 s later", Time.frameCount - frames > 30 && !OnMainMenu, $"{Time.frameCount - frames} frames");
                    }
                    else yield return Wait(10f);
                    A070NeverPublic(log);
                }
                if (!OnMainMenu || OptionOnlyHostRefused) LeaveToMainMenu();
                var back = new Outcome();
                yield return Until(() => OnMainMenu, 120f, back);
                Check("after070: back on the main menu after the EOS host", back.Ok, $"{back.Seconds:F0} s");
            }
            finally { log.Dispose(); if (!OnMainMenu) LeaveToMainMenu(); }
        }

        /// <summary>HostTools as a player has it (not treating every host as its own), with its Steam lobby patch on.</summary>
        private static bool A070HostToolsReady()
        {
            try
            {
                var asm = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "HostTools");
                var every = (ConfigEntry<bool>)asm.GetType("HostTools.Settings", true).GetField("TreatEveryHostAsCustom", A070Any).GetValue(null);
                var group = asm.GetType("HostTools.Privacy", true).GetField("LobbyPatches", A070Any).GetValue(null);
                bool active = (bool)group.GetType().GetProperty("Active", A070Any).GetValue(group, null);
                Check("after070: HostTools' TreatEveryHostAsCustom is off", !every.Value);
                Check("after070: HostTools' 'Steam lobby not public first' group is on", active);
                return !every.Value && active;
            }
            catch (Exception e) { Check("after070: HostTools' settings and groups can be read", false, e.ToString()); return false; }
        }

        // Looks at what was logged, not at a count: with HostTools loaded its patch closes the lobby before the toolkit's.
        // The one public line allowed is the kit's own, before the host call: nothing after the first friends-only line.
        private static void A070NeverPublic(A070Log log)
        {
            var lines = log.Game;
            int friends = lines.FindIndex(l => l.Contains("PublicType changed: FriendsOnly"));
            int publicBefore = friends < 0 ? 0 : lines.Take(friends).Count(l => l.Contains("PublicType changed: Public"));
            int publicAfter = lines.Skip(friends + 1).Count(l => l.Contains("PublicType changed: Public"));
            Check("after070: no public type after the host call", friends >= 0 && publicBefore <= 1 && publicAfter == 0,
                $"first friends-only line {friends} of {lines.Count}, 'PublicType changed: Public' {publicBefore} before it and {publicAfter} after");
            int attributeFalse = lines.Count(l => l.Contains("FRIENDS_ONLY attribute to False"));
            Check("after070: the session's FRIENDS_ONLY attribute is never set to False", friends >= 0 && attributeFalse == 0,
                $"{attributeFalse} line(s) to False, {lines.Count(l => l.Contains("FRIENDS_ONLY attribute to True"))} to True");
        }

        // ================================================================== the Epic proof (while hosting)

        /// <summary>
        /// Calls the game's own lobby-update callback with a real handle, as Epic does when it retries. Every stop is a
        /// return: without the fix a second call would release the same handle again and damage memory. All calls are made
        /// in one frame, so nothing else touches the counters. True when all three calls were made.
        /// </summary>
        private bool A070EpicProof(A070Log log)
        {
            try
            {
                // 1. the fix is on
                var me = Net.LocalPlayers.FirstOrDefault();
                string said = me == null ? "no local player" : Exec410(me, "fixes");
                bool on = said.Split('\n').Contains("Epic hosting crash: on") && KitProbe.GameFixState("epiccrash") == "on";
                Check("after070 epic: fixes says the Epic fix is on", on, said.Replace("\n", " / "));
                if (!on) return false;

                var fix = typeof(ModConsole).Assembly.GetType("ModdingToolkit.EpicHostingFix", true);
                var releasedField = fix.GetField("Released", A070Any);
                var skippedField = fix.GetField("Skipped", A070Any);

                // 2. a real handle (a local call) and the game's own callback object
                var sessions = Type.GetType("EOSSessionManager, EOS", true);
                var handle = sessions.GetMethod("GetSesssionModification", A070Any).Invoke(null, null);
                Check("after070 epic: the game gives a session modification handle", handle != null && A070Handle(handle) != IntPtr.Zero);
                if (handle == null || A070Handle(handle) == IntPtr.Zero) return false;
                var closure = sessions.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                    .Single(t => t.GetMethods(A070Any).Any(A070IsUpdateCallback));
                var callback = closure.GetMethods(A070Any).Single(A070IsUpdateCallback);
                var target = Activator.CreateInstance(closure, true);
                var field = closure.GetField("sessionModification", A070Any);
                if (field != null) field.SetValue(target, handle);
                else closure.GetProperty("sessionModification", A070Any).SetValue(target, handle, null);

                var infoType = callback.GetParameters()[0].ParameterType;
                if (infoType.IsByRef) infoType = infoType.GetElementType();
                var resultCode = infoType.GetProperty("ResultCode", A070Any);
                void Call(string result)
                {
                    var info = Activator.CreateInstance(infoType);
                    resultCode.SetValue(info, Enum.Parse(resultCode.PropertyType, result), null);
                    callback.Invoke(target, new[] { info });
                }

                int released = (int)releasedField.GetValue(null), skipped = (int)skippedField.GetValue(null);

                // 3. the first retry: the handle must be zero now
                Call("OperationWillRetry");
                IntPtr after = A070Handle(handle);
                Check("after070 epic: the handle is zero after the first release", after == IntPtr.Zero, after == IntPtr.Zero ? "" : "not zero: no more calls");
                if (after != IntPtr.Zero) return false;

                // 4. a second retry, then success
                Call("OperationWillRetry");
                Call("Success");
                released = (int)releasedField.GetValue(null) - released;
                skipped = (int)skippedField.GetValue(null) - skipped;
                Check("after070 epic: one release let through and two skipped", released == 1 && skipped == 2, $"Released +{released}, Skipped +{skipped}");
                Check("after070 epic: the skip is in the log", log.Has("Epic hosting crash: Epic retried a lobby update and the game released it again; skipped"));
                return true;
            }
            catch (Exception e)
            {
                Check("after070 epic: the proof runs without exceptions", false, e.ToString());
                return false;
            }
        }

        /// <summary>FriendsOnlyFix.LobbiesClosed: the Steam lobbies the toolkit's fix itself made friends-only.</summary>
        private static int A070ToolkitLobbies() =>
            (int)typeof(ModConsole).Assembly.GetType("ModdingToolkit.FriendsOnlyFix", true).GetField("LobbiesClosed", A070Any).GetValue(null);

        private static bool A070IsUpdateCallback(MethodInfo m) => m.Name.Contains("UpdateSession") && m.Name.Contains("b__");

        private static IntPtr A070Handle(object o) => (IntPtr)o.GetType().GetProperty("InnerHandle", A070Any).GetValue(o, null);
    }
}
