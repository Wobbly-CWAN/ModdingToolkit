using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// Console commands (G). Keeps the command table, registers raw-string overloads (0 to 4 arguments, the library's maximum)
    /// with the library, and parses the arguments itself with the invariant culture.
    /// </summary>
    internal static class ConsoleFeature
    {
        private sealed class Entry { internal string Name, Help; internal BaseUnityPlugin Owner; internal Action<ConsoleCall> Run; }

        // Nothing touches DebugLogConsole (whose static constructor scans every loaded assembly for [ConsoleMethod]) until
        // BepInEx's Chainloader has loaded all plugins. Chainloader.Start loads them in one loop, so the toolkit's Unity
        // Start (ConsoleBehaviour.Start) runs after the last plugin's Awake. Commands added before that wait in Table
        // (so duplicate checks still see them) and in Pending, and go to the library in OnToolkitStart.
        private static readonly List<Entry> Pending = new List<Entry>();
        private static bool started;

        private static readonly Dictionary<string, Entry> Table = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "help", "sysinfo", "logs.save" };
        private static readonly Regex PlayerArg = new Regex("^[pP][1-4]$", RegexOptions.Compiled);
        private static bool available, tried;

        /// <summary>True while a console window is open (the toolkit's own or the game's). Other hotkeys of the toolkit must be silent then.</summary>
        internal static bool InputCaptured => ConsoleBehaviour.WindowOpen || ConsoleBehaviour.GameWindowOpen;

        internal static void Init(ModdingToolkitPlugin p)
        {
            ConsoleGame.RequireLibrary();   // throws on a game without the console library: the feature stays off
            available = tried = true;
            p.gameObject.AddComponent<ConsoleBehaviour>();
            BuiltinCommands.Register(p);   // queued like any mod's command, registered in OnToolkitStart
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
        }

        private static bool Register(Entry e)
        {
            var who = Callbacks.Name(e.Owner);
            try { ConsoleGame.Register(e.Name, (string.IsNullOrEmpty(e.Help) ? "" : e.Help + " ") + "[" + who + "]", raw => Dispatch(e, raw)); return true; }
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

        internal static bool Add(BaseUnityPlugin mod, string name, string help, Action<ConsoleCall> run)
        {
            if (run == null || string.IsNullOrWhiteSpace(name)) return false;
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
            if (Table.TryGetValue(name, out var owner))
            {
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{who}] console command '{name}' refused: already added by {Callbacks.Name(owner.Owner)}");
                return false;
            }
            var e = new Entry { Name = name, Help = help ?? "", Owner = mod, Run = run };
            Table[name] = e;
            if (!started) { Pending.Add(e); return true; }
            if (!Register(e)) { Table.Remove(name); return false; }
            return true;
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
            ModPlayer player = null;
            try
            {
                var locals = Net.LocalPlayers;
                if (playerIndex < locals.Count) player = locals[playerIndex];
            }
            catch (Exception) { }
            if (player == null && explicitPlayer) { PrintError("There is no local player p" + (playerIndex + 1)); return; }

            var call = new ConsoleCall(e.Name, args, player);
            Callbacks.Guard(e.Owner, "console command '" + e.Name + "'", () =>
            {
                try { e.Run(call); }
                catch (Exception ex) { PrintError(e.Name + " failed: " + ex.GetType().Name + ": " + ex.Message); throw; }
            });
        }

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

        internal static void Run(string line) { if (started) ConsoleGame.Execute(line); }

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
