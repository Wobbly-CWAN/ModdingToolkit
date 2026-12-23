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
        }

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
            BuiltinCommands.Register(p);   // queued like any mod's command, registered in OnToolkitStart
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
            try { ConsoleGame.Register(e.Name, (string.IsNullOrEmpty(e.Help) ? "" : e.Help + " ") + "[" + who + "]", raw => { if (e.RawRun != null) DispatchRaw(e, raw); else if (e.WordsRun != null) DispatchWords(e, raw); else Dispatch(e, raw); }); return true; }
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

        internal static bool Add(PluginBase mod, ModCommand command) => false;
        internal static bool AddOthers(PluginBase mod, ModCommand command) => false;
        internal static void Execute(PluginBase mod, ModPlayer player, string line, Action<string, bool> output) =>
            ModdingToolkitPlugin.LogSource?.LogWarning("Console: ModConsole.Execute isn't built yet");

        /// <summary>A toolkit built-in that reads the library's arguments as typed (quoted groups kept, no player argument).</summary>
        internal static bool AddRaw(PluginBase mod, string name, string help, Action<string[]> run)
            => run != null && Add(new Entry { Name = name, Help = help ?? "", Owner = mod, RawRun = run });

        /// <summary>A toolkit command that reads whole words: quoted groups kept, no comma splitting, trailing p1-p4 and "confirm".</summary>
        internal static bool AddWords(PluginBase mod, string name, string help, Action<ConsoleCall> run)
            => run != null && Add(new Entry { Name = name, Help = help ?? "", Owner = mod, WordsRun = run });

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
                var m = Regex.Match(mod.Info.Metadata.Version.ToString(), @"^(\d+)\.(\d+)\.(\d+)");
                if (!m.Success) return false;
                int Part(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
                return new Version(Part(1), Part(2), Part(3)) < new Version(0, 5, 2);
            }
            catch (Exception) { return false; }
        }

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

            Invoke(e, e.Run, new ConsoleCall(e.Name, args, player));
        }

        private static void DispatchWords(Entry e, string[] raw)
        {
            var words = new List<string>();
            foreach (var r in raw ?? new string[0])
            {
                var w = r?.Trim();
                if (!string.IsNullOrEmpty(w)) words.Add(w);
            }
            bool confirmed = false;
            int explicitIndex = -1;
            for (int pass = 0; pass < 2 && words.Count > 0; pass++)
            {
                var last = words[words.Count - 1];
                if (!confirmed && string.Equals(last, "confirm", StringComparison.OrdinalIgnoreCase)) confirmed = true;
                else if (explicitIndex < 0 && PlayerArg.IsMatch(last)) explicitIndex = last[1] - '1';
                else break;
                words.RemoveAt(words.Count - 1);
            }
            int playerIndex = explicitIndex < 0 ? 0 : explicitIndex;
            var player = LocalPlayer(playerIndex);
            if (player == null && explicitIndex >= 0) { PrintError("There is no local player p" + (playerIndex + 1)); return; }

            var call = new ConsoleCall(e.Name, Tokens(words), player) { Words = words, Confirmed = confirmed, ExplicitPlayer = explicitIndex };
            Invoke(e, e.WordsRun, call);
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
                if (index < locals.Count) return locals[index];
            }
            catch (Exception) { }
            return null;
        }

        private static void Invoke(Entry e, Action<ConsoleCall> run, ConsoleCall call)
        {
            Callbacks.Guard(e.Owner, "console command '" + e.Name + "'", () =>
            {
                try { run(call); }
                catch (Exception ex) { PrintError(e.Name + " failed: " + ex.GetType().Name + ": " + ex.Message); throw; }
            });
        }

        private static void DispatchRaw(Entry e, string[] raw)
        {
            Callbacks.Guard(e.Owner, "console command '" + e.Name + "'", () =>
            {
                try { e.RawRun(raw ?? new string[0]); }
                catch (Exception ex) { PrintError(e.Name + " failed: " + ex.GetType().Name + ": " + ex.Message); throw; }
            });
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

        internal static void Run(string line)
        {
            if (!started) { PrintError("The console isn't ready yet"); return; }
            ConsoleGame.Execute(line);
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
