using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    /// <summary>
    /// The console window's life: the key that opens and closes it, and what it holds while open. Open, it turns player 1's
    /// gameplay input off, keeps the cursor visible and unlocked, and turns Rewired's keyboard and mouse off so typing and
    /// clicking reach nothing in the game. All of it is given back on close, on a full scene load and on destroy.
    /// </summary>
    internal sealed partial class ConsoleBehaviour : MonoBehaviour
    {
        internal static bool WindowOpen { get; private set; }
        internal static ConsoleBehaviour Instance { get; private set; }

        private static readonly object Handle = new object();
        private readonly ConsoleWindow window = new ConsoleWindow();
        private object locked;              // player 1's PlayerControllerInputManager while we hold it, typed object on purpose
        private bool savedVisible;
        private CursorLockMode savedLock;
        private int toggledFrame = -1;
        private bool sceneClosing;          // closed by a full scene load: the cursor snapshot belongs to the old scene
        private int errors;
        private bool dropFocus;           // closed: IMGUI's focus is dropped at the next OnGUI

        private void Awake()
        {
            Instance = this;
            ConsoleLog.Start();
            SceneManager.sceneLoaded += GameDelegate.Keep<UnityAction<Scene, LoadSceneMode>>((Action<Scene, LoadSceneMode>)OnSceneLoaded);
        }

        // Unity's Start runs after BepInEx's Chainloader has loaded every plugin (it does so in one call), so the library is safe to touch now.
        private void Start()
        {
            try { ConsoleFeature.OnToolkitStart(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Console: registering commands failed: " + e); }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= GameDelegate.Keep<UnityAction<Scene, LoadSceneMode>>((Action<Scene, LoadSceneMode>)OnSceneLoaded);
            Close();
            KeyboardHold.ReleaseAll();
            ConsoleLog.Stop();
            if (Instance == this) Instance = null;
        }

        // Map chunks load additively all the time; only a full load (menu to world, world to menu) closes the window.
        private void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            sceneClosing = true;
            try { Close(); } finally { sceneClosing = false; }
        }

        private void Update()
        {
            try
            {
                ConsoleLog.Drain();
                bool enabled = ConsoleFeature.Enabled;
                if (WindowOpen && !enabled) Close();
                if (enabled && ConsoleFeature.KeyDown())
                {
                    toggledFrame = Time.frameCount;
                    if (WindowOpen) Close(); else Open();
                }
                if (WindowOpen)
                {
                    Hold();
                    if (!window.KeyReleased && !ConsoleFeature.KeyHeld()) window.KeyReleased = true;
                }
            }
            catch (Exception e) { Fail("update", e); }
        }

        // The game may hide or lock the cursor from its own Update (a gamepad press, a menu closing): put it back last.
        private void LateUpdate()
        {
            if (WindowOpen) KeepCursor();
        }

        private void OnGUI()
        {
            if (!WindowOpen)
            {
                if (dropFocus) { dropFocus = false; try { window.DropFocus(); } catch { } }
                return;
            }
            try
            {
                GUI.depth = -1000;   // above the debug screen and other IMGUI, and first to get the events
                var e = Event.current;
                // The key that opened it this frame must not reach the input line.
                if (Time.frameCount == toggledFrame && (e.type == EventType.KeyDown || e.type == EventType.KeyUp)) { e.Use(); return; }
                // Esc, the console key (also seen here, in case the frame's Update missed it) or the X.
                if (!window.Draw()) { toggledFrame = Time.frameCount; Close(); }
            }
            catch (Exception ex) { Fail("drawing", ex); Close(); }
        }

        internal void Open()
        {
            if (WindowOpen) return;
            WindowOpen = true;
            savedVisible = Cursor.visible;
            savedLock = Cursor.lockState;
            window.OnOpen();
            Hold();
        }

        internal void Close()
        {
            if (!WindowOpen) return;
            WindowOpen = false;
            dropFocus = true;
            // With a live player, Unlock sets the cursor by the game's own rule (a menu opened by a pad meanwhile keeps it);
            // with none (main menu, loading), put back the cursor as it was when the window opened.
            bool gameSetCursor = ReleasePlayer();
            if (!sceneClosing && !gameSetCursor) { Cursor.visible = savedVisible; Cursor.lockState = savedLock; }
            // Rewired gets the keyboard back once the keys that closed the window are up (KeyboardHold).
            KeyboardHold.Give(Handle);
        }

        /// <summary>Each frame while open: player 1 may appear, change or go; Rewired controllers may be turned back on.</summary>
        private void Hold()
        {
            try
            {
                var current = ConsoleGame.FirstInputManager();
                if (!ReferenceEquals(current, locked) || !Alive(locked))
                {
                    ReleasePlayer();
                    // Recorded before Lock: if Lock throws after the game added the handle, Close still takes it out, and the
                    // next frame doesn't add another copy.
                    if (current != null && Alive(current)) { locked = current; ConsoleGame.Lock(current, Handle); }
                }
            }
            catch (Exception e) { Fail("turning off player 1's input", e); }
            KeyboardHold.Take(Handle, mouse: true);
            KeepCursor();
        }

        /// <summary>Gives player 1's input back. True when a live player got it back (and the game's rule set the cursor).</summary>
        private bool ReleasePlayer()
        {
            var m = locked;
            locked = null;
            if (!Alive(m)) return false;
            try { ConsoleGame.Unlock(m, Handle); return true; }
            catch (Exception e) { Fail("giving player 1's input back", e); return false; }
        }

        private static void KeepCursor()
        {
            if (!Cursor.visible) Cursor.visible = true;
            if (Cursor.lockState == CursorLockMode.Locked) Cursor.lockState = CursorLockMode.Confined;
        }

        private static bool Alive(object o) => o != null && (!(o is UnityEngine.Object u) || u != null);

        [HideFromIl2Cpp]
        private void Fail(string what, Exception e)
        {
            if (errors++ < 5) ModdingToolkitPlugin.LogSource?.LogWarning("Console: " + what + " failed: " + e);
        }
    }
}
