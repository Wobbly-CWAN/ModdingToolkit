using System;
using System.Text;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// <see cref="ModNotify.Input"/>: one text line at a time on this machine, for local player 1 (Rewired gives the keyboard
    /// to player 0 alone). Open, it turns that player's gameplay input off (movement, camera, map, emotes, interact) and holds
    /// Rewired's keyboard (<see cref="KeyboardHold"/>; Esc ignores the gameplay flag), and reads keys from IMGUI events
    /// (legacy input is live in the game). Key events in the frame it opened are dropped, so the key a mod opened it with
    /// isn't typed. While the console window is open it takes no keys. <see cref="NotifyView"/> draws it under the feed.
    /// </summary>
    internal static class NotifyInput
    {
        internal static bool Ready;
        private static Line open;

        internal sealed class Line
        {
            internal BaseUnityPlugin Mod;
            internal ModPlayer Player;
            internal object Controller;
            internal string Label;
            internal readonly StringBuilder Text = new StringBuilder();
            internal int MaxLength;
            internal Action<ModInputAnswer> Done;
            internal ModTextInput Handle;
            internal bool Ended;
            internal ModInputEnd How;
            internal int OpenedFrame;
            internal float LastKey;
            internal readonly object InputHandle = new object();
            internal bool GameplayOff;
        }

        internal static bool IsOpen => open != null;
        internal static bool IsOpenFor(object controller) => open != null && ReferenceEquals(open.Controller, controller);
        internal static Line LineFor(object controller) => IsOpenFor(controller) ? open : null;

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            plugin.gameObject.AddComponent<NotifyInputBehaviour>();
            Ready = true;
            WorldEvents.UnloadingHandlers += _ => { if (open != null) End(open, ModInputEnd.WorldUnloaded, null); };
        }

        internal static ModTextInput Open(BaseUnityPlugin mod, ModPlayer player, string label, Action<ModInputAnswer> done, ModInputOptions o)
        {
            var line = new Line { Mod = mod, Player = player, Done = done, Label = NotifyFeature.Cut(mod, "input label", label, 40) };
            var handle = new ModTextInput(mod, player, line);
            line.Handle = handle;
            if (!NetFeature.OnMain)
            {
                NotifyFeature.Once("thread", "ModNotify was called from another thread; it works on the main thread only");
                return NotShown(line, "called from another thread");
            }
            try
            {
                if (!Ready || !NotifyFeature.Ready) return NotShown(line, "the input line is off on this game version");
                if (player == null || !player.IsLocal || !player.IsValid) return NotShown(line, "only a local player can type here");
                if (NotifyGame.LocalId(player.GameController) != 0) return NotShown(line, "only local player 1 has the keyboard");
                if (open != null) return NotShown(line, "another input line is open");
                line.MaxLength = Mathf.Clamp(o?.MaxLength ?? 120, 1, 500);
                foreach (var ch in o?.Text ?? "") if (line.Text.Length < line.MaxLength && Typeable(ch)) line.Text.Append(ch);
                line.Controller = player.GameController;
                line.OpenedFrame = Time.frameCount;
                line.LastKey = Time.unscaledTime;
                open = line;
                Hold(line);
                return handle;
            }
            catch (Exception e) { NotifyFeature.Fail("opening the input line", e); return NotShown(line, e.Message); }
        }

        internal static void Close(ModTextInput handle)
        {
            var line = handle?.Line;
            if (line == null || line.Ended) return;
            if (!NetFeature.OnMain) return;   // documented: main thread only
            End(line, ModInputEnd.Closed, null);
        }

        private static ModTextInput NotShown(Line line, string error)
        {
            line.Handle.Error = error;
            line.Ended = true;
            line.How = ModInputEnd.NotShown;
            var d = line.Done;
            if (d != null)
            {
                var answer = new ModInputAnswer(line.Player, null, ModInputEnd.NotShown);
                NotifyInputBehaviour.Later(() => Callbacks.Guard(line.Mod, "the input line's done", () => d(answer)));
            }
            return line.Handle;
        }

        private static void End(Line line, ModInputEnd how, string text)
        {
            if (line.Ended) return;
            line.Ended = true;
            line.How = how;
            if (open == line) open = null;
            Release(line);
            if (line.Done == null) return;
            var answer = new ModInputAnswer(line.Player, text, how);
            Callbacks.Guard(line.Mod, "the input line's done", () => line.Done(answer));
        }

        private static void Hold(Line line)
        {
            if (!line.GameplayOff)
            {
                try { NotifyGame.DisableGameplay(line.Controller, line.InputHandle); line.GameplayOff = true; }
                catch (Exception e) { NotifyFeature.Fail("turning the player's game input off", e); }
            }
            KeyboardHold.Take(line.InputHandle, mouse: false);
        }

        private static void Release(Line line)
        {
            if (line.GameplayOff)
            {
                line.GameplayOff = false;
                try { NotifyGame.EnableGameplay(line.Controller, line.InputHandle); }
                catch (Exception e) { NotifyFeature.Fail("giving the player's game input back", e); }
            }
            KeyboardHold.Give(line.InputHandle);
        }

        /// <summary>Each frame: the player may have gone; the game may have switched the keyboard back on.</summary>
        internal static void Tick()
        {
            var line = open;
            if (line == null) return;
            if (!NotifyGame.Alive(line.Controller)) { End(line, ModInputEnd.PlayerLeft, null); return; }
            Hold(line);
        }

        /// <summary>One IMGUI event while a line is open.</summary>
        internal static void OnKey(Event e)
        {
            var line = open;
            if (line == null || e == null) return;
            if (e.type != EventType.KeyDown) return;
            if (ConsoleFeature.InputCaptured) return;   // the console window has the keys
            if (Time.frameCount == line.OpenedFrame) { e.Use(); return; }
            line.LastKey = Time.unscaledTime;
            switch (e.keyCode)
            {
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    e.Use();
                    End(line, ModInputEnd.Submitted, line.Text.ToString());
                    return;
                case KeyCode.Escape:
                    e.Use();
                    End(line, ModInputEnd.Cancelled, null);
                    return;
                case KeyCode.Backspace:
                    e.Use();
                    if (line.Text.Length > 0)
                    {
                        if (e.control || e.command) { while (line.Text.Length > 0 && line.Text[line.Text.Length - 1] == ' ') line.Text.Length--; while (line.Text.Length > 0 && line.Text[line.Text.Length - 1] != ' ') line.Text.Length--; }
                        else line.Text.Length--;
                    }
                    return;
                case KeyCode.V when e.control || e.command:
                    e.Use();
                    string clip = "";
                    try { clip = GUIUtility.systemCopyBuffer ?? ""; } catch { }
                    foreach (var ch in clip.Replace("\r", "").Replace('\n', ' ').Replace('\t', ' '))
                        if (line.Text.Length < line.MaxLength && Typeable(ch)) line.Text.Append(ch);
                    return;
            }
            char c = e.character;
            if (c == '\0' || c == '\n' || c == '\r' || c == '\t') { if (e.keyCode != KeyCode.None) e.Use(); return; }
            e.Use();
            if (line.Text.Length < line.MaxLength && Typeable(c)) line.Text.Append(c);
        }

        private static bool Typeable(char c) => c != '\n' && !char.IsControl(c) && GameFont.Has(c);
    }

    /// <summary>Gets IMGUI's key events for the input line, and runs deferred callbacks.</summary>
    internal sealed class NotifyInputBehaviour : MonoBehaviour
    {
        private static readonly System.Collections.Generic.List<Action> Pending = new System.Collections.Generic.List<Action>();
        private static readonly object Lock = new object();

        internal static void Later(Action a) { lock (Lock) Pending.Add(a); }

        private void Update()
        {
            Action[] run = null;
            lock (Lock) if (Pending.Count > 0) { run = Pending.ToArray(); Pending.Clear(); }
            if (run != null) foreach (var a in run) { try { a(); } catch { } }
            try { NotifyInput.Tick(); } catch (Exception e) { NotifyFeature.Fail("the input line", e); }
        }

        private void OnGUI()
        {
            if (!NotifyInput.IsOpen) return;
            try { NotifyInput.OnKey(Event.current); }
            catch (Exception e) { NotifyFeature.Fail("typing", e); }
        }
    }
}
