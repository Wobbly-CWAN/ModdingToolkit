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
        private static RowSpec refusedSpec;       // a pad keyboard's text Validate refused: the next edit of that row starts from it
        private static string refusedText;
        private static string liveStart, liveShown;   // a live search: its text when the field opened, and the last text it was given
        /// <summary>The test seam: fields open on the keys even when the last input was a pad.</summary>
        internal static bool TestKeys;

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
        /// <summary>The frame Esc or Enter ended a field (the kit's keys skip that frame, so the key doesn't also go back or press).</summary>
        internal static int KeyEndedFrame = -10;

        /// <summary>Starts typing into <paramref name="view"/>'s field: the pad keyboard for a pad player where the game has one, else the keys.</summary>
        internal static void Begin(KitHost host, InputRowView view)
        {
            var s = view?.Spec;
            if (s == null || s.Expired || !s.Enabled || s.SetString == null) return;
            if (EditingSpec != null)
            {
                Leave();
                // The setter it may have run can have closed the window or rebuilt the page.
                if (s.Expired || view.Spec != s || !view.Root) return;
            }
            EditingHost = host; EditingSpec = s; EditingView = view;
            SetBuffer(Limit(KitValues.GetString(s), s.InputOptions), s.InputOptions);
            s.Error = null;
            startedFrame = Time.frameCount;
            padKeyboard = false; padPrompt = null;
            if (refusedSpec != null && (refusedSpec == s || (refusedSpec.Label == s.Label && refusedSpec.Owner == s.Owner))) SetBuffer(refusedText, s.InputOptions);
            liveStart = liveShown = buffer.ToString();
            refusedSpec = null; refusedText = null;
            if (host.PadActive() && !TestKeys)
            {
                if (ShowPadKeyboard(host, s)) padKeyboard = true;
                else
                {
                    // No on-screen keyboard for this pad: the field doesn't open (it would hold the shared keyboard and trap the pad).
                    EditingHost = null; EditingSpec = null; EditingView = null; buffer.Length = 0;
                    s.Error = "Type with a keyboard: there's no on-screen keyboard here.";
                    view.Relabel();
                    host.RelabelAll();
                    return;
                }
            }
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
            else if (!keep && !s.Expired && s.Live != null && liveShown != liveStart) Live(s, liveStart);   // Esc or B: the search as it was
            s.Error = null;
            var host = EditingHost;
            var view = EditingView;
            Stop();
            try { view?.Relabel(); } catch { }
            host?.RelabelAll();
            // A search the mod filters itself: the page builds again with the new text.
            if (keep && s.Kind == RowKind.Search && s.Live == null && host != null) host.Dirty = true;
            return true;
        }

        /// <summary>The field being typed in keeps valid text when it's left (its own option or its window's).</summary>
        internal static bool Keeps
        {
            get
            {
                var s = EditingSpec;
                return s != null && s.Kind == RowKind.Input && !s.Expired
                    && (s.InputOptions?.KeepOnLeave == true || (EditingHost is KitWindowView w && w.Window.Options.KeepTypedText));
            }
        }

        /// <summary>
        /// The field is left another way than Enter, Esc or B: a field that <see cref="Keeps"/> takes its valid text, any other
        /// drops it. The field is closed before the mod's setter runs, so a setter that closes the window or opens a page
        /// finds no open field.
        /// </summary>
        internal static void Leave()
        {
            var s = EditingSpec;
            if (s == null) return;
            if (!Keeps) { End(false); return; }
            if (padKeyboard)
            {
                string typed = PadText();
                if (typed == null) { End(false); return; }
                SetBuffer(typed, s.InputOptions);
            }
            string text = buffer.ToString();
            var opt = s.InputOptions;
            string reason = opt?.Validate == null ? null : Callbacks.Guard(s.Owner, s.What + " (validate)", () => opt.Validate(text), null);
            if (EditingSpec != s) return;
            if (!string.IsNullOrEmpty(reason)) { End(false); return; }
            var host = EditingHost;
            var view = EditingView;
            s.Error = null;
            Stop();
            Callbacks.Guard(s.Owner, s.What, () => s.SetString(text));
            try { view?.Relabel(); } catch { }
            host?.RelabelAll();
        }

        private static void Stop()
        {
            if (padKeyboard) { HidePadKeyboard(); PadClosedFrame = Time.frameCount; }
            padKeyboard = false; padPrompt = null; padToken++;
            EditingHost = null; EditingSpec = null; EditingView = null;
            buffer.Length = 0;
            KeyboardHold.Give(Hold);
        }

        /// <summary>ModWindow.KeepTyped, for the field being typed in <paramref name="host"/>.</summary>
        internal static bool KeepTyped(KitHost host)
        {
            var s = EditingSpec;
            if (s == null || EditingHost != host) return true;
            if (!padKeyboard) return End(true);
            // The on-screen keyboard closes with the field: a text that isn't valid can't stay there to be corrected.
            string t = PadText();
            if (t == null) { End(false); return true; }
            SetBuffer(t, s.InputOptions);
            if (!End(true)) End(false);
            return true;
        }

        /// <summary>Every frame while a field is open: its keys, and the end of the field when its row or window went away.</summary>
        internal static void Tick()
        {
            var s = EditingSpec;
            if (s == null) return;
            if (s.Expired || EditingView == null || !EditingView.Root || !EditingView.Root.gameObject.activeInHierarchy) { Stop(); return; }
            if (padKeyboard)
            {
                if (!PadKeyboardShowing())
                {
                    // Closed with B: nothing changes (a live search goes back to what it was).
                    if (s.Live != null && liveShown != liveStart) Live(s, liveStart);
                    var v = EditingView;
                    Stop();
                    v?.Relabel();
                    return;
                }
                if (s.Live != null && padPrompt != null)
                {
                    // A live search follows the on-screen keyboard's text as it's typed.
                    string t = PadText();
                    if (t != null && t != liveShown) Live(s, t);
                }
                return;
            }
            KeyboardHold.Take(Hold, mouse: false);
            if (Time.frameCount == startedFrame) { EditingView.Relabel(); return; }   // the Enter that opened it
            if (KitInput.Down(KeyCode.Escape) || PadCancel()) { KeyEndedFrame = Time.frameCount; End(false); return; }
            bool changed = false;
            foreach (char c in KitInput.Typed)
            {
                if (c == '\b') { if (buffer.Length > 0) { buffer.Length--; changed = true; } continue; }
                if (c == '\n' || c == '\r' || char.IsControl(c)) continue;
                changed |= Add(c, s.InputOptions);
            }
            if (KitInput.Down(KeyCode.Return) || KitInput.Down(KeyCode.KeypadEnter)) { KeyEndedFrame = Time.frameCount; End(true); return; }
            if (changed) { s.Error = null; if (s.Live != null) Live(s, buffer.ToString()); }
            EditingView.Relabel();   // the caret blinks
        }

        /// <summary>Adds <paramref name="c"/> to the buffer when the options take it: MaxLength, and for NumbersOnly digits, one leading '-' and one '.'.</summary>
        private static bool Add(char c, MenuInputOptions opt)
        {
            int max = opt?.MaxLength ?? 120;
            if (max > 0 && buffer.Length >= max) return false;
            if (opt != null && opt.NumbersOnly && !char.IsDigit(c))
            {
                if (c == '-') { if (buffer.Length > 0) return false; }
                else if (c == '.') { for (int i = 0; i < buffer.Length; i++) if (buffer[i] == '.') return false; }
                else return false;
            }
            buffer.Append(c);
            return true;
        }

        /// <summary><paramref name="text"/> as the field takes it, character by character (the on-screen keyboard's text too).</summary>
        private static void SetBuffer(string text, MenuInputOptions opt)
        {
            buffer.Length = 0;
            foreach (char c in text ?? "") if (!char.IsControl(c)) Add(c, opt);
        }

        /// <summary>B on the editing player's pad ends a field typed with the keyboard (a pad player mustn't be stuck in it).</summary>
        private static bool PadCancel()
        {
            var host = EditingHost;
            if (host == null) return false;
            if (KitInput.PadFed(host.Pc, "B")) return true;
            try
            {
                if (!Rewired.ReInput.isReady) return false;
                int id = Rewired.ReInput.mapping.GetActionId("UICancel");
                if (id < 0) return false;
                if (host.Pc)
                {
                    var rp = host.Pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    return rp != null && rp.GetButtonDown(id) && GameInput.LastActive(rp)?.type == Rewired.ControllerType.Joystick;
                }
                foreach (var p in GameList.Items(Rewired.ReInput.players.Players))
                    if (p != null && p.GetButtonDown(id) && GameInput.LastActive(p)?.type == Rewired.ControllerType.Joystick) return true;
            }
            catch { }
            return false;
        }

        /// <summary>Gives a live search field's text to its list (the list filters at once).</summary>
        private static void Live(RowSpec s, string text)
        {
            liveShown = text;
            try { s.Live?.Invoke(text); }
            catch (Exception e) { Log("live", "Kit search: filtering failed: " + e); }
        }

        private static MethodInfo playerGetText;

        /// <summary>The per-player on-screen keyboard's text now, or null.</summary>
        private static string PadText()
        {
            try
            {
                if (!(padPrompt is UnityEngine.Object o) || !o) return null;
                if (playerGetText == null) playerGetText = AccessTools.Method(padPrompt.GetType(), "GetText", Type.EmptyTypes);
                return playerGetText?.Invoke(padPrompt, null) as string;
            }
            catch { return null; }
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
            bool keys = TestKeys;
            TestKeys = true;
            try { Begin(host, view); }
            finally { TestKeys = keys; }
            if (EditingSpec == null) return "not editable";
            if (padKeyboard) { HidePadKeyboard(); padKeyboard = false; KeyboardHold.Take(Hold, mouse: false); }
            SetBuffer(text, EditingSpec.InputOptions);
            var spec = EditingSpec;
            if (End(true)) return null;
            string reason = spec.Error;
            End(false);
            return reason ?? "refused";
        }

        /// <summary>The test seam: the on-screen keyboard's answer <paramref name="text"/> for <paramref name="view"/>'s field, as the game gives it. Returns the validate reason, or null when kept.</summary>
        internal static string PadTextForTest(KitHost host, InputRowView view, string text)
        {
            bool keys = TestKeys;
            TestKeys = true;
            try { Begin(host, view); }
            finally { TestKeys = keys; }
            if (EditingSpec == null) return "not editable";
            var spec = EditingSpec;
            KeyboardHold.Give(Hold);
            padKeyboard = true; padPrompt = null;
            OnPadText(new PadAnswer(padToken), text);
            if (EditingSpec == spec) { End(false); return "still open"; }
            string reason = spec.Error;
            if (reason != null) { refusedSpec = null; refusedText = null; spec.Error = null; }
            return reason;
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
                var t = GameTypes.ByName("UIPlayerBasedPromptKeyboard");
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
                var k = GameTypes.ByName("UIKeyboardPrompt");
                sharedDelegate = k?.GetNestedType("OnKeyboardCompleted");
                if (sharedDelegate != null)
                {
                    sharedShow = AccessTools.Method(typeof(UIPromptsCanvas), "ShowKeyboard", new[] { sharedDelegate, typeof(int), typeof(string) });
                    sharedHide = AccessTools.Method(typeof(UIPromptsCanvas), "HideKeyboard", Type.EmptyTypes);
                    sharedPromptField = GameMembers.Field(typeof(UIPromptsCanvas), "keyboardPrompt");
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
                var spec = EditingSpec;
                SetBuffer(text, spec.InputOptions);
                string kept = buffer.ToString();
                padKeyboard = false; padPrompt = null;   // it's closing itself
                PadClosedFrame = Time.frameCount;
                if (!End(true))
                {
                    // Refused: the field closes with the reason on the help line (a pad can't type into the kit's own field);
                    // the next edit of the row starts from the refused text.
                    string reason = spec.Error;
                    var view = EditingView;
                    var host = EditingHost;
                    Stop();
                    spec.Error = reason;
                    refusedSpec = spec; refusedText = kept;
                    try { view?.Relabel(); } catch { }
                    host?.RelabelAll();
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
