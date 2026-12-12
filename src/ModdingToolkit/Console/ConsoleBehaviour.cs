using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// Wires the game's own F6 console (fills its null prefab), and when that is impossible runs the toolkit's own IMGUI console
    /// window on F6. The window turns player 1's gameplay input off while open.
    /// </summary>
    internal sealed class ConsoleBehaviour : MonoBehaviour
    {
        internal static bool WindowOpen { get; private set; }
        /// <summary>True while the game's own console window is shown and we hold player 1's input off for it.</summary>
        internal static bool GameWindowOpen { get; private set; }

        private static readonly object GameHandle = new object();
        private object gameLocked;      // the input manager we disabled for the game's console, or null
        private bool gameErrored;

        private static readonly object InputHandle = new object();
        private static readonly List<string> Out = new List<string>();
        private static ConsoleBehaviour instance;

        private object lockedInput;     // PlayerControllerInputManager, typed object on purpose
        private string input = "";
        private bool focusPending;
        private bool wired;
        private int wireTries;
        private float nextWire;
        private int errors;

        private void Awake()
        {
            instance = this;
            Application.logMessageReceived += OnLog;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (WindowOpen) Close();
            ReleaseGame();
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m) { if (!wired) TryWire(); }

        private void Update()
        {
            TrackGameConsole();
            // The game instance may not exist yet at plugin start; look again every few seconds until it does.
            if (wired || wireTries >= 20 || Time.realtimeSinceStartup < nextWire) return;
            nextWire = Time.realtimeSinceStartup + 3f;
            TryWire();
        }

        // Polled each frame: survives the console instance being destroyed and recreated.
        private void TrackGameConsole()
        {
            if (gameErrored) return;
            try
            {
                bool visible = ConsoleGame.GameConsoleVisible();
                if (!visible) { ReleaseGame(); return; }
                var current = ConsoleGame.FirstInputManager();
                if (GameWindowOpen && !SameLive(current, gameLocked)) ReleaseGame();   // player 1 changed or died
                if (GameWindowOpen) return;
                GameWindowOpen = true;
                if (current != null) { ConsoleGame.DisableInput(current, GameHandle); gameLocked = current; }
            }
            catch (Exception e)
            {
                gameErrored = true;
                ReleaseGame();
                ModdingToolkitPlugin.LogSource?.LogWarning("Tracking the game's console failed, input blocking for it is off: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool SameLive(object a, object b) => ReferenceEquals(a, b) && (a == null || !(a is UnityEngine.Object o) || o != null);

        private void ReleaseGame()
        {
            var m = gameLocked;
            gameLocked = null;
            GameWindowOpen = false;
            try { if (m != null && (!(m is UnityEngine.Object o) || o != null)) ConsoleGame.EnableInput(m, GameHandle); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Could not give game input back after the game's console: " + e.Message); }
        }

        private void TryWire()
        {
            string r;
            try { r = ConsoleGame.Wire(); }
            catch (Exception e) { wired = true; ModdingToolkitPlugin.LogSource?.LogWarning("Could not wire the game's console: " + e.GetType().Name + ": " + e.Message); return; }
            if (r == "no game instance") return;
            wireTries++;
            if (r == "wired" || r == "already set")
            {
                wired = true;
                ModdingToolkitPlugin.LogSource?.LogInfo(r == "wired" ? "Console: filled the game's console prefab; F6 opens the game's own console" : "Console: the game's own console prefab is set");
            }
            else if (r == "field missing") { wired = true; ModdingToolkitPlugin.LogSource?.LogInfo("Console: this game has no console prefab field; F6 uses the toolkit's own window"); }
            else if (wireTries == 1) ModdingToolkitPlugin.LogSource?.LogInfo("Console: the console prefab asset isn't loaded yet; will look again after scene loads");
        }

        private static void OnLog(string msg, string stack, LogType type)
        {
            if (msg == null) return;
            string tag = type == LogType.Warning ? "[w] " : type == LogType.Error || type == LogType.Exception || type == LogType.Assert ? "[e] " : "";
            foreach (var line in msg.Split('\n'))
            {
                if (Out.Count >= 200) Out.RemoveAt(0);
                Out.Add(tag + line);
            }
        }

        private void Open()
        {
            if (WindowOpen) return;
            WindowOpen = true; input = ""; focusPending = true;
            try
            {
                lockedInput = ConsoleGame.FirstInputManager();
                if (lockedInput != null) ConsoleGame.DisableInput(lockedInput, InputHandle);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Console window: could not turn off game input: " + e.Message); lockedInput = null; }
        }

        private void Close()
        {
            if (!WindowOpen) return;
            WindowOpen = false;
            try { if (lockedInput != null && (!(lockedInput is UnityEngine.Object o) || o != null)) ConsoleGame.EnableInput(lockedInput, InputHandle); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Console window: could not give game input back: " + e.Message); }
            lockedInput = null;
        }

        private void OnGUI()
        {
            try
            {
                var e = Event.current;
                if (e == null) return;
                if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F6 && (WindowOpen || OwnWindowNeeded()))
                {
                    if (WindowOpen) Close(); else Open();
                    e.Use();
                }
                if (WindowOpen) Draw(e);
            }
            catch (Exception ex)
            {
                if (errors++ < 3) ModdingToolkitPlugin.LogSource?.LogWarning("Console window failed: " + ex);
                if (WindowOpen) Close();
            }
        }

        private static bool OwnWindowNeeded()
        {
            try { return ConsoleGame.GamePrefabNull(); } catch (Exception) { return false; }
        }

        private void Submit(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            OnLog("> " + line, null, LogType.Log);
            try { ConsoleFeature.Run(line); }
            catch (Exception e) { OnLog("exception: " + e.GetType().Name + " " + (e.InnerException?.Message ?? e.Message), null, LogType.Error); }
        }

        private void Draw(Event e)
        {
            bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                         && GUI.GetNameOfFocusedControl() == "toolkit_console_input";
            if (enter) { var l = input; input = ""; Submit(l); e.Use(); }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { Close(); e.Use(); return; }

            var savedMatrix = GUI.matrix;
            var savedColor = GUI.color;
            try
            {
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(Screen.width / 1920f, Screen.height / 1080f, 1f));
                var r = new Rect(300, 600, 1320, 330);
                GUI.color = new Color(0, 0, 0, 0.85f);
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = Color.white;
                var st = new GUIStyle(GUI.skin.label) { fontSize = 16 };
                st.normal.textColor = Color.white;
                int shown = Mathf.Min(10, Out.Count);
                for (int i = 0; i < shown; i++)
                    GUI.Label(new Rect(r.x + 8, r.y + 6 + i * 24, r.width - 16, 24), Out[Out.Count - shown + i], st);
                GUI.SetNextControlName("toolkit_console_input");
                input = GUI.TextField(new Rect(r.x + 8, r.yMax - 40, r.width - 16, 32), input, new GUIStyle(GUI.skin.textField) { fontSize = 18 });
                if (focusPending) { GUI.FocusControl("toolkit_console_input"); if (e.type == EventType.Repaint) focusPending = false; }
            }
            finally { GUI.matrix = savedMatrix; GUI.color = savedColor; }
        }
    }
}
