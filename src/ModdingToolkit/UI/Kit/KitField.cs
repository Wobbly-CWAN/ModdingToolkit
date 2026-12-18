using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Typing into a kit input row, one field at a time. A keyboard player types into the kit's own buffer (the keys read
    /// from <c>Input.inputString</c> while <see cref="KeyboardHold"/> keeps them from the game): Enter keeps the text, Esc
    /// drops it, Backspace deletes. A pad player gets the game's on-screen keyboard: their own (UIPlayerBasedPromptKeyboard,
    /// game 1.2) in a world, the shared one (UIPromptsCanvas) on the main menu; a game without it logs once and the field
    /// takes the keyboard only. A text the row's Validate refuses stays in the field with the reason on the help line.
    /// No MonoBehaviour: ticked by the window host. Main thread.
    /// </summary>
    internal static class KitField
    {
        private static readonly object Hold = new object();
        private static readonly StringBuilder buffer = new StringBuilder();
        private static int startedFrame = -1;
        private static bool padKeyboard;          // the game's on-screen keyboard is up for this field
        private static object padPrompt;          // the per-player keyboard showing, or null for the shared one
        private static int padToken;              // which edit the keyboard's answer is for

        internal static KitHost EditingHost { get; private set; }
        internal static RowSpec EditingSpec { get; private set; }
        internal static InputRowView EditingView { get; private set; }
        internal static string Buffer => buffer.ToString();
        internal static bool CaretOn => ((int)(Time.unscaledTime * 2f) & 1) == 0;
        /// <summary>A field is being typed in with the keyboard (the kit's keys and the game's keyboard actions wait).</summary>
        internal static bool Typing => EditingSpec != null && !padKeyboard;
        internal static bool Editing => EditingSpec != null;
        /// <summary>The frame the on-screen keyboard last closed (its B mustn't also go back a page).</summary>
        internal static int PadClosedFrame = -10;

        /// <summary>Starts typing into <paramref name="view"/>'s field: the pad keyboard for a pad player where the game has one, else the keys.</summary>
        internal static void Begin(KitHost host, InputRowView view)
        {
            var s = view?.Spec;
            if (s == null || s.Expired || !s.Enabled || s.SetString == null) return;
            if (EditingSpec != null) End(false);
            EditingHost = host; EditingSpec = s; EditingView = view;
            buffer.Length = 0;
            buffer.Append(Limit(KitValues.GetString(s), s.InputOptions));
            s.Error = null;
            startedFrame = Time.frameCount;
            padKeyboard = false; padPrompt = null;
            if (host.PadActive() && ShowPadKeyboard(host, s)) padKeyboard = true;
            else KeyboardHold.Take(Hold, mouse: false);
            view.Relabel();
        }

        /// <summary>Ends typing: <paramref name="keep"/> sets the text when Validate accepts it (else the field stays open with the reason).</summary>
        internal static bool End(bool keep)
        {
            var s = EditingSpec;
            if (s == null) return true;
            if (keep && !s.Expired)
            {
                string text = buffer.ToString();
                var opt = s.InputOptions;
                string reason = opt?.Validate == null ? null : Callbacks.Guard(s.Owner, s.What + " (validate)", () => opt.Validate(text), null);
                if (!string.IsNullOrEmpty(reason))
                {
                    s.Error = reason;
                    EditingView?.Relabel();
                    return false;
                }
                Callbacks.Guard(s.Owner, s.What, () => s.SetString(text));
            }
            s.Error = null;
            var host = EditingHost;
            var view = EditingView;
            Stop();
            try { view?.Relabel(); } catch { }
            host?.RelabelAll();
            return true;
        }

        private static void Stop()
        {
            if (padKeyboard) { HidePadKeyboard(); PadClosedFrame = Time.frameCount; }
            padKeyboard = false; padPrompt = null; padToken++;
            EditingHost = null; EditingSpec = null; EditingView = null;
            buffer.Length = 0;
            KeyboardHold.Give(Hold);
        }

        /// <summary>Every frame while a field is open: its keys, and the end of the field when its row or window went away.</summary>
        internal static void Tick()
        {
            var s = EditingSpec;
            if (s == null) return;
            if (s.Expired || EditingView == null || !EditingView.Root || !EditingView.Root.gameObject.activeInHierarchy) { Stop(); return; }
            if (padKeyboard)
            {
                if (!PadKeyboardShowing()) { Stop(); EditingView?.Relabel(); }   // closed with B: nothing changes
                return;
            }
            KeyboardHold.Take(Hold, mouse: false);
            if (Time.frameCount == startedFrame) { EditingView.Relabel(); return; }   // the Enter that opened it
            if (Input.GetKeyDown(KeyCode.Escape)) { End(false); return; }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { End(true); return; }
            bool changed = false;
            foreach (char c in Input.inputString)
            {
                if (c == '\b') { if (buffer.Length > 0) { buffer.Length--; changed = true; } continue; }
                if (c == '\n' || c == '\r' || char.IsControl(c)) continue;
                if (!Allowed(c, s.InputOptions)) continue;
                int max = s.InputOptions?.MaxLength ?? 120;
                if (max > 0 && buffer.Length >= max) continue;
                buffer.Append(c);
                changed = true;
            }
            if (changed) s.Error = null;
            EditingView.Relabel();   // the caret blinks
        }

        private static bool Allowed(char c, MenuInputOptions opt)
        {
            if (opt == null || !opt.NumbersOnly) return true;
            return char.IsDigit(c) || c == '-' || c == '.' || c == ',';
        }

        private static string Limit(string s, MenuInputOptions opt)
        {
            s = s ?? "";
            int max = opt?.MaxLength ?? 120;
            return max > 0 && s.Length > max ? s.Substring(0, max) : s;
        }

        // ---- the test seam: types a whole text as a player would, then Enter ----

        /// <summary>Opens <paramref name="view"/>'s field, replaces its text with <paramref name="text"/> and presses Enter. Returns the validate reason, or null when it was kept.</summary>
        internal static string TypeForTest(KitHost host, InputRowView view, string text)
        {
            Begin(host, view);
            if (EditingSpec == null) return "not editable";
            if (padKeyboard) { HidePadKeyboard(); padKeyboard = false; KeyboardHold.Take(Hold, mouse: false); }
            buffer.Length = 0;
            foreach (char c in text ?? "")
            {
                if (!Allowed(c, EditingSpec.InputOptions)) continue;
                int max = EditingSpec.InputOptions?.MaxLength ?? 120;
                if (max > 0 && buffer.Length >= max) break;
                buffer.Append(c);
            }
            var spec = EditingSpec;
            if (End(true)) return null;
            string reason = spec.Error;
            End(false);
            return reason ?? "refused";
        }

        // =====================================================================================================
        // the game's on-screen keyboards (reflection: the per-player one is 1.2 only)
        // =====================================================================================================

        private static bool looked;
        private static MethodInfo getKeyboard, playerShow, playerHide, sharedShow, sharedHide;
        private static Type playerDelegate, sharedDelegate;
        private static FieldInfo sharedPromptField;
        private static readonly MethodInfo onText = AccessTools.Method(typeof(KitField), nameof(OnPadText));
        private static readonly System.Collections.Generic.HashSet<string> logged = new System.Collections.Generic.HashSet<string>();

        private static void Look()
        {
            if (looked) return;
            looked = true;
            try
            {
                getKeyboard = AccessTools.Method(typeof(UIPlayerBasedPromptCanvas), "GetKeyboardPrompt", Type.EmptyTypes);
                var t = AccessTools.TypeByName("UIPlayerBasedPromptKeyboard");
                playerDelegate = t?.GetNestedType("OnKeyboardCompleted");
                if (t != null && playerDelegate != null)
                {
                    playerShow = AccessTools.Method(t, "ShowKeyboard", new[] { playerDelegate, typeof(int), typeof(string) });
                    playerHide = AccessTools.Method(t, "HideKeyboard", Type.EmptyTypes);
                }
            }
            catch { getKeyboard = null; }
            try
            {
                var k = AccessTools.TypeByName("UIKeyboardPrompt");
                sharedDelegate = k?.GetNestedType("OnKeyboardCompleted");
                if (sharedDelegate != null)
                {
                    sharedShow = AccessTools.Method(typeof(UIPromptsCanvas), "ShowKeyboard", new[] { sharedDelegate, typeof(int), typeof(string) });
                    sharedHide = AccessTools.Method(typeof(UIPromptsCanvas), "HideKeyboard", Type.EmptyTypes);
                    sharedPromptField = AccessTools.Field(typeof(UIPromptsCanvas), "keyboardPrompt");
                }
            }
            catch { sharedShow = null; }
        }

        private static bool ShowPadKeyboard(KitHost host, RowSpec s)
        {
            Look();
            int limit = s.InputOptions?.MaxLength ?? 120;
            if (limit <= 0) limit = int.MaxValue;
            string text = buffer.ToString();
            int token = ++padToken;
            try
            {
                if (host.Pc)
                {
                    if (getKeyboard == null || playerShow == null) { Log("player", "Kit input: this game has no per-player on-screen keyboard; a pad can't type in a world window (the keyboard can)"); return false; }
                    var canvas = host.Pc.GetPlayerBasedUI()?.GetUIPromptCanvas();
                    var kb = canvas ? getKeyboard.Invoke(canvas, null) : null;
                    if (kb == null) { Log("player none", "Kit input: the player's on-screen keyboard isn't there; the field takes the keyboard"); return false; }
                    var d = Delegate.CreateDelegate(playerDelegate, new PadAnswer(token), onText);
                    playerShow.Invoke(kb, new object[] { d, limit, text });
                    padPrompt = kb;
                    return true;
                }
                if (sharedShow == null) { Log("shared", "Kit input: the game's on-screen keyboard wasn't found; the field takes the keyboard"); return false; }
                var prompts = UnitySingleton<UIPromptsCanvas>.Instance;
                if (!prompts) return false;
                var sd = Delegate.CreateDelegate(sharedDelegate, new PadAnswer(token), onText);
                sharedShow.Invoke(prompts, new object[] { sd, limit, text });
                padPrompt = null;
                return true;
            }
            catch (Exception e) { Log("show", "Kit input: showing the on-screen keyboard failed (" + e.Message + "); the field takes the keyboard"); return false; }
        }

        private static void HidePadKeyboard()
        {
            try
            {
                if (padPrompt != null) { if (padPrompt is UnityEngine.Object o && o) playerHide?.Invoke(padPrompt, null); }
                else { var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance(); if (prompts) sharedHide?.Invoke(prompts, null); }
            }
            catch { }
        }

        private static bool PadKeyboardShowing()
        {
            try
            {
                if (padPrompt != null) return padPrompt is UIPlayerBasedCanvas c && c && c.IsShowing();
                var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
                var kb = prompts && sharedPromptField != null ? sharedPromptField.GetValue(prompts) as UICanvas : null;
                return kb && kb.IsShowing();
            }
            catch { return false; }
        }

        /// <summary>The shared keyboard is up for a kit field (KitStack: the main-menu window is covered).</summary>
        internal static bool SharedKeyboardShowing => EditingSpec != null && padKeyboard && padPrompt == null && PadKeyboardShowing();

        /// <summary>The token of the edit a keyboard was shown for (the answer of an older one is dropped).</summary>
        private sealed class PadAnswer
        {
            internal readonly int Token;
            internal PadAnswer(int token) { Token = token; }
        }

        // An open delegate over a PadAnswer target: (PadAnswer self, string text).
        private static void OnPadText(PadAnswer self, string text)
        {
            try
            {
                if (self == null || self.Token != padToken || EditingSpec == null) return;
                buffer.Length = 0;
                buffer.Append(Limit(text, EditingSpec.InputOptions));
                padKeyboard = false; padPrompt = null;   // it's closing itself
                PadClosedFrame = Time.frameCount;
                if (!End(true))
                {
                    // Refused: the field stays open on the keys, the reason on the help line.
                    KeyboardHold.Take(Hold, mouse: false);
                }
            }
            catch (Exception e) { Log("answer", "Kit input: taking the on-screen keyboard's text failed: " + e); }
        }

        private static void Log(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogInfo(message);
        }
    }
}
