using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ModdingToolkit
{
    /// <summary>
    /// Keys bound to console lines: bind, unbind and binds, saved in config/ModdingToolkit/binds.txt, one
    /// "bind &lt;key&gt; &lt;line&gt;" per line. A bound line runs as local player 1 unless it ends with p2 to p4.
    /// </summary>
    internal static class BindsFeature
    {
        private const int Max = 50;
        private const string Use = "Use: bind <key> <line>, bind <key>, unbind <key> or binds.";

        private sealed class Bind
        {
            internal string Key;    // canonical: ctrl+shift+alt+Name
            internal bool Ctrl, Shift, Alt;
            internal KeyCode Code;
            internal string Stored; // as written after the key
            internal string Line;   // what runs
        }

        private static readonly List<Bind> Bound = new List<Bind>();
        private static ModdingToolkitPlugin toolkit;
        private static bool fieldWarned;

        internal static string FilePath => Path.Combine(Paths.ConfigPath, "ModdingToolkit", "binds.txt");

        internal static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[binds] " + s);

        internal static void Register(ModdingToolkitPlugin p)
        {
            ConsoleFeature.AddWords(p, "bind", "bind <key> <line> runs a console line when the key is pressed; bind <key> shows it.", Set, noOptions: true);
            ConsoleFeature.AddWords(p, "unbind", "unbind <key> removes a key's line.", Unbind, noOptions: true);
            ConsoleFeature.AddWords(p, "binds", "Lists the bound keys.", ListAll, noOptions: true);
        }

        internal static void Init(ModdingToolkitPlugin p)
        {
            toolkit = p;
            Load();
        }

        // ---- commands ----

        private static void Set(ConsoleCall c)
        {
            var words = c.Typed;
            if (words.Length == 0) { c.Error(Use); return; }
            var bind = ParseKey(words[0].Text);
            if (bind == null) { c.Error(NotAKey(words[0].Text)); return; }
            if (words.Length == 1)
            {
                var have = Find(bind.Key);
                if (have == null) c.Reply(bind.Key + " isn't bound.");
                else c.Reply(Written(have));
                return;
            }
            if (Refused(bind.Code)) { c.Error(bind.Key + " is the toolkit's own key."); return; }
            if (IsModifier(bind.Code)) { c.Error(bind.Key + " can't be bound on its own; use it with another key, like ctrl+K."); return; }
            Fill(bind, words.Skip(1).ToList());
            if (bind.Line.Trim().Length == 0) { c.Error(Use); return; }
            int at = Bound.FindIndex(b => b.Key == bind.Key);
            if (at >= 0) Bound[at] = bind;
            else if (Bound.Count >= Max) { c.Error("There are " + Max.ToString(CultureInfo.InvariantCulture) + " binds already; unbind one first."); return; }
            else Bound.Add(bind);
            if (!Save()) c.Error("The bind works, but it couldn't be saved (see the log).");
            c.Reply(Written(bind));
            var uses = BindKeys.Uses(bind.Code, bind.Ctrl, bind.Shift, bind.Alt);
            foreach (var use in uses) c.Reply(bind.Key + " is also used by " + use + "; both happen.");
            if (bind.Code == KeyCode.F8 && !uses.Any(u => u.Replace(" ", "").IndexOf("HostTools", StringComparison.OrdinalIgnoreCase) >= 0))
                c.Reply("F8 also opens HostTools' window.");
            if (bind.Code.ToString().StartsWith("Joystick", StringComparison.Ordinal))
                c.Reply("Controller buttons aren't really supported: any controller's button runs this, as player 1.");
        }

        private static void Unbind(ConsoleCall c)
        {
            var words = c.Typed;
            if (words.Length != 1) { c.Error(Use); return; }
            var key = ParseKey(words[0].Text);
            if (key == null) { c.Error(NotAKey(words[0].Text)); return; }
            if (Bound.RemoveAll(b => b.Key == key.Key) == 0) { c.Error(key.Key + " isn't bound."); return; }
            if (!Save()) c.Error("The key is unbound, but that couldn't be saved (see the log).");
            c.Reply(key.Key + " unbound.");
        }

        private static void ListAll(ConsoleCall c)
        {
            if (Bound.Count == 0) { c.Reply("Nothing is bound."); return; }
            foreach (var b in Bound) c.Reply(Written(b));
        }

        private static string Written(Bind b) => "bind " + b.Key + " " + b.Stored;

        // The line is the rest of the words; a single quoted word is the whole line.
        private static void Fill(Bind b, List<Word> rest)
        {
            b.Stored = CommandLine.Join(rest);
            b.Line = rest.Count == 1 && rest[0].Quoted ? rest[0].Text : b.Stored;
        }

        private static string NotAKey(string text) => "'" + text + "' isn't a key name (use Unity's names: F7, K, Alpha1, Keypad5).";

        private static Bind ParseKey(string text)
        {
            var b = new Bind();
            var rest = (text ?? "").Trim();
            bool Take(string prefix)
            {
                if (!rest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
                rest = rest.Substring(prefix.Length);
                return true;
            }
            b.Ctrl = Take("ctrl+");
            b.Shift = Take("shift+");
            b.Alt = Take("alt+");
            if (rest.Length == 1 && rest[0] >= '0' && rest[0] <= '9') rest = "Alpha" + rest;
            // By name only: Enum.Parse would take a number too.
            var name = Enum.GetNames(typeof(KeyCode)).FirstOrDefault(n => string.Equals(n, rest, StringComparison.OrdinalIgnoreCase));
            if (name == null || name == "None") return null;
            b.Code = (KeyCode)Enum.Parse(typeof(KeyCode), name);
            b.Key = (b.Ctrl ? "ctrl+" : "") + (b.Shift ? "shift+" : "") + (b.Alt ? "alt+" : "") + name;
            return b;
        }

        // By main key, whatever the modifiers.
        private static bool Refused(KeyCode code) =>
            code == KeyCode.Escape || code == KeyCode.F2 || code == KeyCode.F3 || code == KeyCode.F6
            || (ConsoleFeature.Key != null && code == ConsoleFeature.Key.Value.MainKey)
            || (DebugFeature.Toggle != null && code == DebugFeature.Toggle.Value.MainKey);

        private static bool IsModifier(KeyCode code) =>
            code == KeyCode.LeftControl || code == KeyCode.RightControl || code == KeyCode.LeftShift || code == KeyCode.RightShift
            || code == KeyCode.LeftAlt || code == KeyCode.RightAlt;

        private static Bind Find(string key) => Bound.Find(b => b.Key == key);

        // ---- the file ----

        private static void Load()
        {
            Bound.Clear();
            try
            {
                if (!File.Exists(FilePath)) return;
                var lines = File.ReadAllLines(FilePath);
                var words = new List<Word>();
                for (int i = 0; i < lines.Length; i++)
                {
                    var text = lines[i].Trim();
                    if (text.Length == 0 || text[0] == '#') continue;
                    Bind b = null;
                    if (CommandLine.Split(text, words, out _) && words.Count >= 3 && string.Equals(words[0].Text, "bind", StringComparison.OrdinalIgnoreCase))
                        b = ParseKey(words[1].Text);
                    if (b != null) Fill(b, words.GetRange(2, words.Count - 2));
                    if (b == null || Refused(b.Code) || b.Line.Trim().Length == 0 || Find(b.Key) != null || Bound.Count >= Max)
                    {
                        Warn("line " + (i + 1).ToString(CultureInfo.InvariantCulture) + " of binds.txt was skipped: " + text);
                        continue;
                    }
                    Bound.Add(b);
                }
            }
            catch (Exception e) { Warn("binds.txt couldn't be read: " + e.GetType().Name + ": " + e.Message); }
        }

        private static bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var temp = FilePath + ".tmp";
                File.WriteAllLines(temp, Bound.Select(Written).ToArray());
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
                else File.Move(temp, FilePath);
                return true;
            }
            catch (Exception e)
            {
                Warn("binds.txt couldn't be written: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        // ---- the keys ----

        internal static void Tick()
        {
            if (Bound.Count == 0) return;
            if (ConsoleFeature.InputCaptured || ModNotify.IsTyping || GameFieldFocused() || !Net.InSession) return;
            var locals = Net.LocalPlayers;
            if (locals.Count == 0 || locals[0].Position == null) return;
            bool ctrl = Held(KeyCode.LeftControl, KeyCode.RightControl), shift = Held(KeyCode.LeftShift, KeyCode.RightShift), alt = Held(KeyCode.LeftAlt, KeyCode.RightAlt);
            Bind hit = null;
            foreach (var b in Bound)
                if (b.Ctrl == ctrl && b.Shift == shift && b.Alt == alt && Input.GetKeyDown(b.Code)) { hit = b; break; }
            if (hit != null) Pressed(hit, locals);
        }

        // What a detected key does: nothing while the keyboard's player has the keys taken.
        private static void Pressed(Bind hit, IReadOnlyList<ModPlayer> locals)
        {
            if (!KeysTaken(locals)) Run(hit, locals[0]);
        }

        private static bool Held(KeyCode left, KeyCode right) => Input.GetKey(left) || Input.GetKey(right);

        /// <summary>The keyboard's player flies the fly camera (the keys are its buttons) or has a menu up.</summary>
        private static bool KeysTaken(IReadOnlyList<ModPlayer> locals)
        {
            try
            {
                foreach (var player in locals)
                {
                    var pc = player.GameController as PlayerController ?? ModInterop.As<PlayerController>(player.GameController);
                    if (!pc || pc.GetPlayerControllerInputManager()?.GetRewiredPlayer()?.controllers.hasKeyboard != true) continue;
                    if (FlyCameraFeature.Flies(player) || MenuFeature.IsOpen(player) || KitWindows.HasWindow(pc) || KitStack.Covered(pc)) return true;
                }
            }
            catch (Exception e)
            {
                if (!menuWarned) { menuWarned = true; Warn("the open menus couldn't be checked: " + e.GetType().Name + ": " + e.Message); }
            }
            return false;
        }

        private static bool menuWarned;

        /// <summary>Runs a key's line as the key would, for the self-test.</summary>
        internal static void Fire(string key)
        {
            var parsed = ParseKey(key);
            var b = parsed == null ? null : Find(parsed.Key);
            var locals = Net.LocalPlayers;
            if (b != null && locals.Count > 0) Run(b, locals[0]);
        }

        private static void Run(Bind b, ModPlayer player)
        {
            ConsoleFeature.Run(b.Line, player, (text, error) =>
            {
                if (error) ModNotify.Show(toolkit, player, ModNotifyPlace.Feed, text);
                // A library command's own output is in the console already.
                else if (!ConsoleFeature.Relaying) ConsoleFeature.Print(text);
            });
        }

        /// <summary>A key's press as <see cref="Tick"/> handles it once detected, for the self-test.</summary>
        internal static void Press(string key)
        {
            var parsed = ParseKey(key);
            var b = parsed == null ? null : Find(parsed.Key);
            var locals = Net.LocalPlayers;
            if (b != null && locals.Count > 0) Pressed(b, locals);
        }

        private static bool GameFieldFocused()
        {
            try { return FieldFocused(); }
            catch (Exception e)
            {
                if (!fieldWarned) { fieldWarned = true; Warn("the focused text field couldn't be checked: " + e.GetType().Name + ": " + e.Message); }
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool FieldFocused()
        {
            var events = EventSystem.current;
            var go = events != null ? events.currentSelectedGameObject : null;
            if (go == null) return false;
            var tmp = go.GetComponent<TMPro.TMP_InputField>();
            if (tmp != null && tmp.enabled && tmp.isFocused) return true;
            var field = go.GetComponent<UnityEngine.UI.InputField>();
            return field != null && field.enabled && field.isFocused;
        }
    }
}
