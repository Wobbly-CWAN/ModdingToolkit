using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Console commands (G). Keeps the command table, registers raw-string overloads (0 to 4 arguments, the library's maximum)
    /// with the library, and parses the arguments itself with the invariant culture. The window is the toolkit's own
    /// (<see cref="ConsoleBehaviour"/>); the game's F6 handler, which would open yasirkula's popup, is skipped.
    /// </summary>
    internal static class ConsoleFeature
    {
        private sealed class Entry
        {
            internal string Name, Help; internal PluginBase Owner;
            internal Action<ConsoleCall> Run;
            internal Action<string[]> RawRun;   // built-ins that read the library's arguments as given (quotes kept, no p1-p4)
            internal Action<ConsoleCall> WordsRun;   // whole words (no comma splitting), with trailing p1-p4 and confirm
            internal ModCommand Command;   // added with ModConsole.Add(mod, ModCommand); the fields below are copies of it
            internal bool NeedsCheats;
            internal ModAudience Audience;
            internal ModCommandRuns Runs;
            internal float Cooldown;
            internal string Capability;
            internal bool Forwardable;   // the host runs it for a client
            internal bool NoOptions;     // every word as typed: no trailing p1-p4 or confirm
            internal Action<ConsoleCall> CommandRun;
            /// <summary>Run by the toolkit's parser; the others are library entries.</summary>
            internal bool Engine => WordsRun != null || Command != null;
        }

        // The forms of toolkit commands aimed at players on other PCs, one mod per name.
        private static readonly HashSet<string> OthersNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "money" };
        private static readonly Dictionary<string, Entry> Others = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<KeyValuePair<uint, string>, float> NextRun = new Dictionary<KeyValuePair<uint, string>, float>();
        private static readonly List<ConsoleCall> Held = new List<ConsoleCall>();   // finished handlers waiting on an answer
        private static int mainThreadId;
        private static bool cooldownsHooked, callFailedLogged, prefixRouted;

        /// <summary>Set around the engine's own calls into the console library, so the ExecuteCommand prefix lets them through.</summary>
        [ThreadStatic] private static bool inEngine;

        /// <summary>The call whose handler is running now, or null. Main thread.</summary>
        internal static ConsoleCall CurrentCall { get; private set; }

        internal const string ConfigSection = "Console";
        internal static ConfigEntry<bool> EnabledEntry { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> Key { get; private set; }
        internal static bool Enabled => EnabledEntry == null || EnabledEntry.Value;

        // Nothing touches DebugLogConsole (whose static constructor scans every loaded assembly for [ConsoleMethod]) until
        // BepInEx's Chainloader has loaded all plugins. Chainloader.Start loads them in one loop, so the toolkit's Unity
        // Start (ConsoleBehaviour.Start) runs after the last plugin's Awake. Commands added before that wait in Table
        // (so duplicate checks still see them) and in Pending, and go to the library in OnToolkitStart.
        private static readonly List<Entry> Pending = new List<Entry>();
        private static bool started;

        private static readonly Dictionary<string, Entry> Table = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "help", "sysinfo", "logs.save" };
        // Names a released Cheats Menu registered before the toolkit had them: below 0.5.2 it keeps them on that PC (D105).
        private static readonly HashSet<string> CheatsMenuNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "money", "time", "weather", "noclip", "speed", "jump", "tp", "spawn", "clearspawned" };
        private static readonly Regex PlayerArg = new Regex("^[pP][1-4]$", RegexOptions.Compiled);
        private static bool available, tried;

        /// <summary>True while the console window is open. Other hotkeys of the toolkit must be silent then.</summary>
        internal static bool InputCaptured => ConsoleBehaviour.WindowOpen;

        internal static void Init(ModdingToolkitPlugin p)
        {
            ConsoleGame.RequireLibrary();   // throws on a game without the console library: the feature stays off
            available = tried = true;
            // Bound once the library is known to be there: on a game without it, the rows don't show on the settings page.
            EnabledEntry = p.Config.Bind(ConfigSection, "Enabled", true, "Lets the console key open the console window (commands, the log and the config command).");
            Key = p.Config.Bind(ConfigSection, "Key", new KeyboardShortcut(KeyCode.F6), "Opens and closes the console window.");
            SettingsFeature.ToolkitLabels[ConfigSection + "/Enabled"] = "Console enabled";
            SettingsFeature.ToolkitLabels[ConfigSection + "/Key"] = "Console key";
            try
            {
                if (!ConsoleGame.SuppressGameConsole(ModdingToolkitPlugin.PluginGuid + ".console"))
                    ModdingToolkitPlugin.LogSource?.LogWarning("Console: this game has no GameInstance.UpdateInGameConsole; its own F6 console may open beside the toolkit's");
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Console: could not turn off the game's own F6 console: " + e.GetType().Name + ": " + e.Message); }
            p.gameObject.AddComponent<ConsoleBehaviour>();
            mainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
            BuiltinCommands.Register(p);   // queued like any mod's command, registered in OnToolkitStart
            BindsFeature.Init(p);
            try { prefixRouted = ConsoleGame.RouteExecute(ModdingToolkitPlugin.PluginGuid + ".console"); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Console: lines sent straight to the console library keep its own parser: " + e.GetType().Name + ": " + e.Message); }
        }

        internal static bool KeyDown() => Key != null && Key.Value.IsDown();
        internal static bool KeyHeld() => Key != null && Key.Value.MainKey != KeyCode.None && UnityInput.Current.GetKey(Key.Value.MainKey);

        /// <summary>The console key's name for hints ("F6").</summary>
        internal static string KeyName
        {
            get { try { var k = Key?.Value ?? KeyboardShortcut.Empty; return k.MainKey == KeyCode.None ? "Esc" : k.ToString(); } catch { return "F6"; } }
        }

        /// <summary>An IMGUI key event for the console key with exactly its modifiers.</summary>
        internal static bool IsKey(Event e)
        {
            if (Key == null || e == null || e.type != EventType.KeyDown) return false;
            var k = Key.Value;
            if (k.MainKey == KeyCode.None || e.keyCode != k.MainKey) return false;
            bool Wants(KeyCode l, KeyCode r) => System.Linq.Enumerable.Contains(k.Modifiers, l) || System.Linq.Enumerable.Contains(k.Modifiers, r);
            return Wants(KeyCode.LeftControl, KeyCode.RightControl) == e.control
                && Wants(KeyCode.LeftShift, KeyCode.RightShift) == e.shift
                && Wants(KeyCode.LeftAlt, KeyCode.RightAlt) == e.alt;
        }

        /// <summary>Called from ConsoleBehaviour.Start, after every plugin's Awake. Registers the queued commands with the library.</summary>
        internal static void OnToolkitStart()
        {
            if (started) return;
            started = true;
            var list = Pending.ToArray();
            Pending.Clear();
            foreach (var e in list)
            {
                if (!Register(e)) Table.Remove(e.Name);
            }
            try { ConsoleGame.ReplaceHelp(() => Help(null), Help); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Console: could not replace help: " + e.Message); }
        }

        private static bool Register(Entry e)
        {
            var who = Callbacks.Name(e.Owner);
            try
            {
                ConsoleGame.Register(e.Name, (string.IsNullOrEmpty(e.Help) ? "" : e.Help + " ") + "[" + who + "]", raw =>
                {
                    if (e.RawRun != null) DispatchRaw(e, raw);
                    else if (e.Engine) DispatchEngine(e, raw);
                    else Dispatch(e, raw);
                });
                return true;
            }
            catch (Exception ex)
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] console command '{e.Name}' could not be registered: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private static bool Ready()
        {
            if (available) return true;
            if (tried) return false;
            tried = true;
            try { ConsoleGame.RequireLibrary(); available = true; }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Console commands are off: " + e.GetType().Name + ": " + e.Message); }
            return available;
        }

        internal static bool Add(PluginBase mod, string name, string help, Action<ConsoleCall> run)
            => run != null && Add(new Entry { Name = name, Help = help ?? "", Owner = mod, Run = run });

        internal static bool Add(PluginBase mod, ModCommand command)
        {
            if (mod == null || command == null) { LogOnce("Console: ModConsole.Add needs a mod and a command"); return false; }
            var e = new Entry { Name = command.Name, Help = command.Help, Owner = mod, Command = command, CommandRun = command.RunAction };
            string cap = CapabilityFor(mod, command);
            if (!PermissionsFeature.ValidName(cap))
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(mod)}] console command '{command.Name}' refused: '{cap}' isn't a capability name");
                return false;
            }
            Copy(e, command, cap);
            e.Forwardable = e.Runs == ModCommandRuns.OnHost;
            if (!Add(e)) return false;
            command.Capability = cap;
            PermissionsFeature.Declare(cap, e.NeedsCheats, e.Audience, e.Name);
            if (started && e.Runs == ModCommandRuns.OnHost) CommandNet.CatalogChanged();
            return true;
        }

        internal static bool AddOthers(PluginBase mod, ModCommand command)
        {
            if (mod == null || command == null) { LogOnce("Console: ModConsole.AddOthers needs a mod and a command"); return false; }
            var name = command.Name.Trim();
            var who = Callbacks.Name(mod);
            if (!OthersNames.Contains(name))
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] console command '{name}' has no form aimed at other players");
                return false;
            }
            if (!Ready()) return false;
            if (Others.TryGetValue(name, out var have))
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] the others-form of '{name}' refused: already added by {Callbacks.Name(have.Owner)}");
                return false;
            }
            string cap = CapabilityFor(mod, command);
            if (!PermissionsFeature.ValidName(cap))
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] the others-form of '{name}' refused: '{cap}' isn't a capability name");
                return false;
            }
            var e = new Entry { Name = name, Help = command.Help, Owner = mod, Command = command, CommandRun = command.RunAction };
            Copy(e, command, cap);
            if (e.Runs != ModCommandRuns.Here) ModdingToolkitPlugin.LogSource?.LogInfo($"[{who}] AddOthers ignores Runs ('{name}' runs on the host)");
            Others[name] = e;
            command.Capability = cap;
            PermissionsFeature.Declare(cap, e.NeedsCheats, e.Audience, name);
            return true;
        }

        internal static bool IsForwardable(string name) => Table.TryGetValue(name, out var e) && e.Engine && e.Forwardable;

        /// <summary>The host's commands a client runs on the host, by name.</summary>
        internal static List<CommandNet.HostEntry> HostCommands()
        {
            var list = new List<CommandNet.HostEntry>();
            foreach (var e in Table.Values)
                if (e.Command != null && e.Runs == ModCommandRuns.OnHost)
                    list.Add(new CommandNet.HostEntry { Name = e.Name, Help = e.Help, NeedsCheats = e.NeedsCheats, HostOnly = e.Audience == ModAudience.HostOnly });
            list.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            return list;
        }

        internal static bool ForwardToHost(ConsoleCall call)
        {
            if (!Net.IsOnlineClient) return false;
            var host = Net.HostToolkit;
            var channel = GrantsNet.HostHasChannel;
            if (host == PeerState.Unknown) call.Error(PermissionsFeature.WaitingForHost);
            else if (host == PeerState.Absent) call.Error(PermissionsFeature.HostWithoutToolkit);
            else if (channel == PeerState.Absent) call.Error(PermissionsFeature.HostTooOld);
            else if (channel == PeerState.Unknown) call.Error(PermissionsFeature.WaitingForHost);
            else if (!CommandNet.CatalogKnown)
                call.Error(HostBelow(0, 4, 10) ? "The host's ModdingToolkit is too old to run commands from here (it needs 0.4.10)."
                    : "Waiting for the host; try again in a moment.");
            else CommandNet.Send(call.Player, call.LineWith(call.Confirmed), call.Sink);
            return true;
        }

        private static bool HostBelow(int major, int minor, int patch)
        {
            foreach (var peer in Net.Peers)
                if (peer.IsHost) return TryVersion(peer.ToolkitVersion, out var v) && v < new Version(major, minor, patch);
            return false;
        }

        // The leading major.minor.patch of a version text ("0.4.10-dev.1" is 0.4.10).
        private static bool TryVersion(string text, out Version version)
        {
            version = null;
            var m = Regex.Match(text ?? "", @"^(\d+)\.(\d+)\.(\d+)");
            if (!m.Success) return false;
            int Part(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
            version = new Version(Part(1), Part(2), Part(3));
            return true;
        }

        private static void Copy(Entry e, ModCommand c, string capability)
        {
            e.NeedsCheats = c.NeedsCheats;
            e.Audience = c.Audience;
            e.Runs = c.Runs;
            e.Cooldown = c.Cooldown;
            e.Capability = capability;
        }

        private static string CapabilityFor(PluginBase mod, ModCommand c)
        {
            var given = c.Capability?.Trim();
            if (!string.IsNullOrEmpty(given)) return given;
            var guid = mod.Info.Metadata.GUID;
            if (guid.StartsWith("cwan.", StringComparison.OrdinalIgnoreCase)) guid = guid.Substring(5);
            return (guid + "." + c.Name.Trim()).ToLowerInvariant();
        }

        private static void LogOnce(string text)
        {
            if (callFailedLogged) return;
            callFailedLogged = true;
            ModdingToolkitPlugin.LogSource?.LogWarning(text);
        }

        internal static void Execute(PluginBase mod, ModPlayer player, string line, Action<string, bool> output)
        {
            try
            {
                if (Environment.CurrentManagedThreadId != mainThreadId) { Say(output, "Run commands from the main thread.", true); return; }
                if (player == null || !player.IsLocal) { Say(output, "Only this PC's players can run commands.", true); return; }
                Run(line, player, output);
            }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(mod)}] Execute failed: {e}");
                Say(output, "That didn't work (see the log).", true);
            }
        }

        /// <summary>One line of output: to the sink, or to the console when there is none.</summary>
        internal static void Say(Action<string, bool> sink, string text, bool error)
        {
            if (sink != null) Callbacks.Guard(null, "a command's output", () => sink(text, error));
            else if (error) PrintError(text);
            else Print(text);
        }

        /// <summary>A toolkit built-in that reads the library's arguments as typed (quoted groups kept, no player argument).</summary>
        internal static bool AddRaw(PluginBase mod, string name, string help, Action<string[]> run)
            => run != null && Add(new Entry { Name = name, Help = help ?? "", Owner = mod, RawRun = run });

        /// <summary>A toolkit command that reads whole words: quoted groups kept, no comma splitting, trailing p1-p4 and "confirm".</summary>
        internal static bool AddWords(PluginBase mod, string name, string help, Action<ConsoleCall> run, bool forwardable = false, bool noOptions = false)
            => run != null && Add(new Entry { Name = name, Help = help ?? "", Owner = mod, WordsRun = run, Forwardable = forwardable, NoOptions = noOptions });

        private static bool Add(Entry e)
        {
            var name = e.Name;
            if (string.IsNullOrWhiteSpace(name)) return false;
            var mod = e.Owner;
            name = name.Trim();
            var who = Callbacks.Name(mod);
            if (name.IndexOfAny(new[] { ' ', '\t', '\n' }) >= 0)
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] console command '{name}' refused: names can't contain spaces");
                return false;
            }
            if (Reserved.Contains(name))
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] console command '{name}' refused: built into the console");
                return false;
            }
            if (!Ready()) return false;
            if (Table.TryGetValue(name, out var owner) && !GiveBack(owner, mod))
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] console command '{name}' refused: already added by {Callbacks.Name(owner.Owner)}");
                return false;
            }
            e.Name = name;
            Table[name] = e;
            if (!started) { Pending.Add(e); return true; }
            if (!Register(e)) { Table.Remove(name); return false; }
            return true;
        }

        /// <summary>Removes the toolkit's own queued command when an old Cheats Menu registers the same name.</summary>
        private static bool GiveBack(Entry mine, PluginBase mod)
        {
            if (started || !(mine.Owner is ModdingToolkitPlugin) || !KeepsOldName(mod, mine.Name)) return false;
            Table.Remove(mine.Name);
            Pending.Remove(mine);
            ModdingToolkitPlugin.LogSource?.LogInfo($"[console] '{mine.Name}' stays Cheats Menu {mod.Info.Metadata.Version}'s own command on this PC (Cheats Menu below 0.5.2 has its own; update it for the toolkit's {mine.Name})");
            return true;
        }

        private static bool KeepsOldName(PluginBase mod, string name)
        {
            try
            {
                if (mod.Info.Metadata.GUID != "cwan.cheatsmenu" || !CheatsMenuNames.Contains(name)) return false;
                return TryVersion(mod.Info.Metadata.Version.ToString(), out var v) && v < new Version(0, 5, 2);
            }
            catch (Exception) { return false; }
        }

        // Library entries: ModConsole.Add(mod, name, ...) and the raw built-ins. Parsing as in 0.4.9.
        private static void Dispatch(Entry e, string[] raw)
        {
            var args = Tokens(raw);
            int playerIndex = 0;
            bool explicitPlayer = false;
            if (args.Count > 0 && PlayerArg.IsMatch(args[args.Count - 1]))
            {
                playerIndex = args[args.Count - 1][1] - '1';
                explicitPlayer = true;
                args.RemoveAt(args.Count - 1);
            }
            var player = LocalPlayer(playerIndex);
            if (player == null && explicitPlayer) { PrintError("There is no local player p" + (playerIndex + 1)); return; }

            var words = raw ?? new string[0];
            if (explicitPlayer && words.Length > 0 && PlayerArg.IsMatch(words[words.Length - 1]?.Trim() ?? ""))
            {
                words = new string[words.Length - 1];
                Array.Copy(raw, words, words.Length);
            }
            var call = new ConsoleCall(e.Name, args, player) { Words = words };
            call.Line = e.Name + (call.Words.Count > 0 ? " " + string.Join(" ", call.Words) : "");
            bool threw = false;
            Callbacks.Guard(e.Owner, "console command '" + e.Name + "'", () =>
            {
                try { e.Run(call); }
                catch (Exception ex) { threw = true; call.Failure = ex.GetType().Name + ": " + ex.Message; PrintError(e.Name + " failed: " + call.Failure); throw; }
            });
            FireRan(player, null, e.Name, call.Words, null, threw ? ModCommandResult.Failed : ModCommandResult.Ran, threw ? call.Failure : call.FirstError, false, false);
        }

        private static void DispatchRaw(Entry e, string[] raw)
        {
            string failure = null;
            Callbacks.Guard(e.Owner, "console command '" + e.Name + "'", () =>
            {
                try { e.RawRun(raw ?? new string[0]); }
                catch (Exception ex) { failure = ex.GetType().Name + ": " + ex.Message; PrintError(e.Name + " failed: " + failure); throw; }
            });
            FireRan(LocalPlayer(0), null, e.Name, raw ?? new string[0], null, failure != null ? ModCommandResult.Failed : ModCommandResult.Ran, failure, false, false);
        }

        // The library's callback for an engine entry: reached only when the ExecuteCommand prefix didn't take the line.
        // Quotes the library dropped stay lost.
        private static void DispatchEngine(Entry e, string[] raw)
        {
            var words = new List<Word> { new Word(e.Name) };
            foreach (var r in raw ?? new string[0])
                if (r != null) words.Add(new Word(r.Trim()));
            var line = CommandLine.Join(words);
            words.RemoveAt(0);
            words.RemoveAll(w => w.Text.Length == 0);
            RunEngine(e, line, words, null, null, null);
        }

        /// <summary>
        /// Takes the trailing options off the words: "confirm" and p1 to p4, each at most once, unquoted words only (so
        /// money "p2" 500 names a player called p2). <paramref name="explicitIndex"/> is -1 without a player option.
        /// </summary>
        internal static void TakeOptions(List<Word> words, out bool confirmed, out int explicitIndex)
        {
            confirmed = false;
            explicitIndex = -1;
            for (int pass = 0; pass < 2 && words.Count > 0; pass++)
            {
                var last = words[words.Count - 1];
                if (last.Quoted) break;
                if (!confirmed && CommandLine.IsConfirm(last.Text)) confirmed = true;
                else if (explicitIndex < 0 && CommandLine.IsPlayerOption(last.Text)) explicitIndex = last.Text[1] - '1';
                else break;
                words.RemoveAt(words.Count - 1);
            }
        }

        private static ModPlayer LocalPlayer(int index)
        {
            try
            {
                var locals = Net.LocalPlayers;
                if (index >= 0 && index < locals.Count) return locals[index];
            }
            catch (Exception) { }
            return null;
        }

        // ---- the engine ----

        /// <summary>
        /// Runs one engine entry. <paramref name="actor"/> is Execute's player or, with <paramref name="from"/>, the client's
        /// player a forwarded line came with (the line's own p1-p4 is ignored then).
        /// </summary>
        internal static void RunEngine(string name, string line, List<Word> rest, ModPlayer actor, ModPeer from, Action<string, bool> sink,
            Action<ConsoleCall> afterFinish = null, Action<ConsoleCall> sendWait = null)
        {
            if (Table.TryGetValue(name, out var e) && e.Engine) RunEngine(e, line, rest, actor, from, sink, afterFinish, sendWait);
        }

        private static void RunEngine(Entry e, string line, List<Word> rest, ModPlayer actor, ModPeer from, Action<string, bool> sink,
            Action<ConsoleCall> afterFinish = null, Action<ConsoleCall> sendWait = null)
        {
            bool confirmed = false;
            int explicitIndex = -1;
            if (!e.NoOptions) TakeOptions(rest, out confirmed, out explicitIndex);
            ModPlayer player;
            if (from != null) player = actor;
            else if (explicitIndex >= 0)
            {
                player = LocalPlayer(explicitIndex);
                if (player == null) { Say(sink, "There is no local player p" + (explicitIndex + 1), true); return; }
            }
            else player = actor ?? LocalPlayer(0);

            var texts = new string[rest.Count];
            for (int i = 0; i < texts.Length; i++) texts[i] = rest[i].Text;
            var call = new ConsoleCall(e.Name, Tokens(texts), player)
            {
                Line = (line ?? "").Trim(), Words = texts, Typed = rest.ToArray(), Confirmed = confirmed, ExplicitPlayer = explicitIndex,
                From = from, Sink = sink, Forwarded = from != null, AfterFinish = afterFinish, SendWait = sendWait,
            };

            if (e.Command != null)
            {
                if (e.Runs == ModCommandRuns.OnHost && Net.IsOnlineClient) { call.ForwardToHost(); return; }
                if (!call.Require(e.Capability) || !CooldownOk(e, call)) { call.HandlerReturned = true; Finish(call); return; }
                call.ReportDid = Net.IsOnlineClient && (e.NeedsCheats || e.Audience == ModAudience.HostOnly);
                Invoke(e, e.CommandRun, call);
            }
            else Invoke(e, e.WordsRun, call);
        }

        // Runs the handler with the call as CurrentCall, then finishes it unless something holds it open.
        private static void Invoke(Entry e, Action<ConsoleCall> run, ConsoleCall call)
        {
            var outer = CurrentCall;
            CurrentCall = call;
            try { run(call); }
            catch (Exception ex)
            {
                ModdingToolkitPlugin.LogSource?.LogError($"[{Callbacks.Name(e.Owner)}] console command '{e.Name}' failed: {ex}");
                call.Failure = ex.GetType().Name + ": " + ex.Message;
                call.Error(call.Forwarded ? "That didn't work (see the host's log)." : "That didn't work (see the log).");
            }
            finally { CurrentCall = outer; }
            call.HandlerReturned = true;
            if (call.Holds > 0) { Held.Add(call); call.SendWait?.Invoke(call); }
            else Finish(call);
        }

        // On the authority only; a client's Here command isn't held back.
        private static bool CooldownOk(Entry e, ConsoleCall call)
        {
            if (e.Cooldown <= 0f || !Net.IsAuthority) return true;
            if (!cooldownsHooked) { cooldownsHooked = true; NetFeature.SessionChanged += NextRun.Clear; }
            var key = new KeyValuePair<uint, string>(call.Player?.NetworkId ?? 0, e.Name.ToLowerInvariant());
            float now = Time.unscaledTime;
            if (NextRun.TryGetValue(key, out var next) && now < next)
            {
                call.Error("Wait " + Mathf.CeilToInt(next - now).ToString(CultureInfo.InvariantCulture) + " s before " + e.Name + " again.");
                call.Result = ModCommandResult.TooFast;
                return false;
            }
            NextRun[key] = now + e.Cooldown;
            return true;
        }

        /// <summary>
        /// Hands a toolkit command aimed at players on other PCs to the mod that added its others-form. The inner run gates,
        /// cools down and reports to Ran with the targets; this run waits for it and reports nothing itself.
        /// </summary>
        internal static void RunOthers(ConsoleCall c, string name, IReadOnlyList<ModPlayer> targets)
        {
            if (Net.IsOnlineClient) { c.ForwardToHost(); return; }
            if (!Others.TryGetValue(name, out var e))
            {
                c.Targets = targets;
                c.Refuse("Aiming " + name + " at another player needs HostTools on the host.");
                return;
            }
            c.RanFired = true;
            c.Holds++;
            var release = Release(c);
            var inner = new ConsoleCall(c.Name, c.Args, c.Player)
            {
                Line = c.Line, Words = c.Words, Typed = c.Typed, From = c.From, Confirmed = c.Confirmed, ExplicitPlayer = c.ExplicitPlayer,
                Sink = c.Sink, Forwarded = c.Forwarded, Targets = targets, AfterFinish = i => release(i.FinalResult, i.FinalReason),
            };
            if (!inner.Require(e.Capability) || !CooldownOk(e, inner)) { inner.HandlerReturned = true; Finish(inner); }
            else Invoke(e, e.CommandRun, inner);
            // The Wait frame and the safety net are this outer call's, so they take the inner's wait.
            c.HoldSeconds = Math.Max(c.HoldSeconds, inner.HoldSeconds);
            c.HoldDeadline = Math.Max(c.HoldDeadline, inner.HoldDeadline);
        }

        /// <summary>
        /// Keeps the running call open until the returned release is called (once) with what came of it. Null outside a
        /// handler. Main thread.
        /// </summary>
        internal static Action<ModCommandResult, string> HoldCurrent(float seconds)
        {
            var call = CurrentCall;
            if (call == null) return null;
            call.Holds++;
            call.HoldSeconds = Math.Max(call.HoldSeconds, seconds);
            call.HoldDeadline = Math.Max(call.HoldDeadline, Time.unscaledTime + seconds + 5f);
            return Release(call);
        }

        private static Action<ModCommandResult, string> Release(ConsoleCall call)
        {
            bool done = false;
            return (result, reason) =>
            {
                if (done) return;
                done = true;
                if (call.HeldResult == null || Worse(result) > Worse(call.HeldResult.Value)) call.HeldResult = result;
                if (call.HeldReason == null) call.HeldReason = reason;
                call.Holds--;
                if (call.Holds == 0 && call.HandlerReturned) Finish(call);
            };
        }

        private static int Worse(ModCommandResult r) => r == ModCommandResult.Failed ? 2 : r == ModCommandResult.Refused ? 1 : 0;

        /// <summary>A safety net: ends a call whose answer never came.</summary>
        internal static void HoldsTick()
        {
            for (int i = Held.Count - 1; i >= 0; i--)
            {
                if (i >= Held.Count) continue;
                var call = Held[i];
                if (call.Holds <= 0 || Time.unscaledTime <= call.HoldDeadline) continue;
                call.Failure = "No result in time.";
                Finish(call);
            }
        }

        private static void Finish(ConsoleCall call)
        {
            if (call.Finished) return;
            call.Finished = true;
            Held.Remove(call);
            ModCommandResult result;
            string reason;
            if (call.Failure != null) { result = ModCommandResult.Failed; reason = call.Failure; }
            else if (call.RefusedReason != null) { result = ModCommandResult.Refused; reason = call.RefusedReason; }
            else if (call.Result != null) { result = call.Result.Value; reason = call.FirstError; }
            else
            {
                result = call.HeldResult ?? ModCommandResult.Ran;
                reason = result == ModCommandResult.Ran ? call.FirstError : call.HeldReason;
            }
            call.FinalResult = result;
            call.FinalReason = reason;
            if (!call.RanFired)
            {
                call.RanFired = true;
                FireRan(call.Player, call.From, call.Name, call.Words, call.Targets, result, reason, call.Forwarded, false);
            }
            if (call.ReportDid && result == ModCommandResult.Ran) GrantsNet.SendDid(call.Player, call.LineWith(call.Confirmed), call.FirstReply ?? "");
            call.AfterFinish?.Invoke(call);
        }

        /// <summary>Raises <see cref="ModConsole.Ran"/>: on the host and offline only, and only with a player to name.</summary>
        internal static void FireRan(ModPlayer player, ModPeer peer, string command, IReadOnlyList<string> words, IReadOnlyList<ModPlayer> targets,
            ModCommandResult result, string reason, bool forwarded, bool reported)
        {
            if (player == null || !Net.IsAuthority) return;
            ModConsole.RaiseRan(new ModCommandRan(player, peer, command, words, targets, result, reason, forwarded, reported));
        }

        /// <summary>The replacement for the library's help: one line per command with its owner, then the library's own commands.</summary>
        private static void Help(string filter)
        {
            filter = filter?.Trim();
            bool Wanted(string n) => string.IsNullOrEmpty(filter) || n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
            var lines = new List<KeyValuePair<string, string>>();
            var names = new List<string>(Table.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
            {
                var e = Table[n];
                if (Wanted(n)) lines.Add(new KeyValuePair<string, string>(n, (string.IsNullOrEmpty(e.Help) ? "" : e.Help + "  ") + "[" + Callbacks.Name(e.Owner) + "]"));
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var kv in ConsoleGame.LibraryCommands())
                {
                    if (kv.Key == null || Table.ContainsKey(kv.Key) || !Wanted(kv.Key)) continue;   // the toolkit's own are listed above
                    var sig = TagStrip.Replace(kv.Value ?? kv.Key, "");
                    if (!seen.Add(kv.Key + "\u0001" + sig)) continue;
                    int colon = sig.IndexOf(": ", StringComparison.Ordinal);
                    lines.Add(new KeyValuePair<string, string>(colon > 0 ? sig.Substring(0, colon) : sig, colon > 0 ? sig.Substring(colon + 2) : ""));
                }
            }
            catch (Exception ex) { ModdingToolkitPlugin.LogSource?.LogWarning("Console: listing the library's commands failed: " + ex.Message); }
            if (Net.IsOnlineClient)
            {
                var host = new List<CommandNet.HostEntry>(CommandNet.Catalog);
                host.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
                foreach (var h in host)
                    if (!Table.ContainsKey(h.Name) && Wanted(h.Name)) lines.Add(new KeyValuePair<string, string>(h.Name, h.Help + " (on the host)"));
            }
            if (lines.Count == 0) { PrintError("No command matches '" + filter + "'"); return; }
            int width = 0;
            foreach (var kv in lines) width = Math.Max(width, Math.Min(kv.Key.Length, 28));
            var sb = new StringBuilder(string.IsNullOrEmpty(filter) ? "Commands:" : "Commands matching '" + filter + "':");
            foreach (var kv in lines) sb.Append("\n  ").Append(kv.Key.PadRight(width)).Append("  ").Append(kv.Value);
            sb.Append("\nArguments are split on spaces; put one with spaces in quotes. Toolkit commands act for local player 1, or p2 to p4 when the line ends with it.");
            Print(sb.ToString());
        }

        private static readonly Regex TagStrip = new Regex("</?b>", RegexOptions.Compiled);

        /// <summary>Splits on spaces and commas, drops parentheses.</summary>
        internal static List<string> Tokens(IEnumerable<string> raw)
        {
            var res = new List<string>();
            foreach (var r in raw)
            {
                if (string.IsNullOrEmpty(r)) continue;
                var s = r.Replace('(', ' ').Replace(')', ' ').Replace(',', ' ');
                foreach (var t in s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)) res.Add(t);
            }
            return res;
        }

        internal static void Print(string text)
        {
            if (text == null) return;
            Debug.Log(text);   // the console shows Unity logs; BepInEx's Unity log listener copies them to its log
        }

        internal static void PrintError(string text)
        {
            if (text == null) return;
            Debug.LogWarning("ERROR: " + text);   // same level the library uses for its own errors
        }

        /// <summary>
        /// Runs a line: typed in the window, from Execute, a bind, or sent to the console library by other code. Toolkit
        /// commands go through the toolkit's parser; everything else to the library. Output to <paramref name="sink"/>, or the
        /// console when null.
        /// </summary>
        internal static void Run(string line, ModPlayer actor = null, Action<string, bool> sink = null)
        {
            if (!started) { Say(sink, "The console isn't ready yet", true); return; }
            var words = new List<Word>();
            if (!CommandLine.Split(line, words, out var error))
            {
                // An old command keeps the library's own parsing of an unclosed quote.
                if (Table.TryGetValue(FirstWord(line), out var mine) && mine.Engine) Say(sink, error, true);
                else ExecuteLibrary(line, sink);
                return;
            }
            if (words.Count == 0) return;
            var name = words[0].Text;
            if (Table.TryGetValue(name, out var e) && e.Engine)
            {
                words.RemoveAt(0);
                RunEngine(e, line, words, actor, null, sink);
                return;
            }
            if (!Table.ContainsKey(name) && Net.IsOnlineClient && CommandNet.HostCommand(name) != null)
            {
                words.RemoveAt(0);
                TakeOptions(words, out _, out int explicitIndex);
                var player = explicitIndex >= 0 ? LocalPlayer(explicitIndex) : actor ?? LocalPlayer(0);
                if (player == null && explicitIndex >= 0) { Say(sink, "There is no local player p" + (explicitIndex + 1), true); return; }
                CommandNet.Send(player, line, sink);
                return;
            }
            ExecuteLibrary(line, sink);
        }

        private static string FirstWord(string line)
        {
            var s = (line ?? "").TrimStart();
            int end = s.IndexOfAny(new[] { ' ', '\t' });
            return end < 0 ? s : s.Substring(0, end);
        }

        // The library's own run of a line, with what it logs on the main thread copied into the sink.
        private static void ExecuteLibrary(string line, Action<string, bool> sink)
        {
            SinkCapture capture = null;
            if (sink != null) capture = new SinkCapture(sink);
            bool was = inEngine;
            inEngine = true;
            try
            {
                if (capture != null) GameCalls.AddUnityLog(capture.On);
                ConsoleGame.Execute(line);
            }
            finally
            {
                inEngine = was;
                if (capture != null) GameCalls.RemoveUnityLog(capture.On);
            }
        }

        /// <summary>True while a sink is given a line the console library has logged itself.</summary>
        internal static bool Relaying { get; private set; }

        private sealed class SinkCapture
        {
            private readonly Action<string, bool> sink;
            private bool inside;
            internal SinkCapture(Action<string, bool> sink) { this.sink = sink; }

            internal void On(string message, string stack, LogType type)
            {
                if (inside || Environment.CurrentManagedThreadId != mainThreadId || message == null) return;
                bool error = type != LogType.Log && type != LogType.Warning;
                if (type == LogType.Warning && message.StartsWith("ERROR: ", StringComparison.Ordinal)) { error = true; message = message.Substring(7); }
                inside = true;   // a sink that logs doesn't feed itself
                Relaying = true;
                try { Say(sink, message, error); }
                finally { inside = false; Relaying = false; }
            }
        }

        /// <summary>
        /// The ExecuteCommand prefix: true when the toolkit ran the line itself (a toolkit-parsed command), so the library
        /// doesn't.
        /// </summary>
        internal static bool Intercept(string line)
        {
            if (inEngine || !started || line == null || Environment.CurrentManagedThreadId != mainThreadId) return false;
            var first = FirstWord(line);
            bool mine = Table.TryGetValue(first, out var e) ? e.Engine : Net.IsOnlineClient && CommandNet.HostCommand(first) != null;
            if (!mine) return false;
            Run(line);
            return true;
        }

        /// <summary>A line typed in the window: echoed, then run. Exceptions from library commands are shown, not thrown.</summary>
        internal static void RunTyped(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            ConsoleLog.AddInput(line.Trim());
            try { Run(line); }
            catch (Exception e)
            {
                var x = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                PrintError(x.GetType().Name + ": " + x.Message);
            }
        }

        internal static bool TryFloat(IReadOnlyList<string> args, int i, out float v)
        {
            v = 0;
            return args != null && i >= 0 && i < args.Count
                && float.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);
        }

        internal static bool TryInt(IReadOnlyList<string> args, int i, out int v)
        {
            v = 0;
            return args != null && i >= 0 && i < args.Count && int.TryParse(args[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        }

        internal static bool TryVector3(IReadOnlyList<string> args, int start, out Vector3 v)
        {
            v = default;
            if (!TryFloat(args, start, out var x) || !TryFloat(args, start + 1, out var y) || !TryFloat(args, start + 2, out var z)) return false;
            v = new Vector3(x, y, z);
            return true;
        }
    }
}
