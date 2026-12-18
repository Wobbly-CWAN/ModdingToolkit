using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The keyboard on the Tab menu (D85): while the keyboard owner's menu is on top, the kit holds Rewired's keyboard
    /// (<see cref="KeyboardHold"/>, so Esc can't reach the game's pause and Tab can't reach the Sandbox screen's own Update)
    /// and reads the keys itself: the arrows move and change values, Enter presses, Esc goes back, Page Up/Down scroll the
    /// text, and the Sandbox key (Tab) closes; F2 closes through the toolkit's hotkey. Up/down follow the rows' navigation
    /// and left/right go to the row's IUIMove, exactly as the game's PlayerEventSystem does for a pad, and Enter is a submit
    /// on the selected object, so every row event keeps one owner. The hold is let go as soon as something else is on top
    /// (<see cref="KitStack"/>), and KeyboardHold gives the keyboard back once the closing keys are up. Main thread.
    /// </summary>
    internal static class KitKeys
    {
        private const float RepeatDelay = 0.4f, RepeatEvery = 0.09f;
        private static readonly object Hold = new object();
        private static readonly KeyCode[] Arrows = { KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.LeftArrow, KeyCode.RightArrow };
        private static readonly List<IUIMove> moves = new List<IUIMove>();
        private static KeyCode held = KeyCode.None;
        private static float nextRepeat;
        private static Vector3 lastMouse;
        private static int errors;

        /// <summary>True while the kit holds the keyboard (for the test seam).</summary>
        internal static bool Holding { get; private set; }

        /// <summary>True when <see cref="Tick"/> ran this frame (the menu's upkeep lets go of the keyboard when it didn't).</summary>
        internal static bool TickedThisFrame => tickedFrame == Time.frameCount;
        private static int tickedFrame = -1;

        /// <summary>
        /// Every frame. <paramref name="kit"/> is the keyboard owner's open Tab menu and <paramref name="active"/> says whether
        /// it's on top and settled; <paramref name="close"/> closes it.
        /// </summary>
        internal static void Tick(KitPageView kit, bool active, Action close)
        {
            tickedFrame = Time.frameCount;
            if (!active || kit == null)
            {
                if (Holding) { KeyboardHold.Give(Hold); Holding = false; }
                held = KeyCode.None;
                return;
            }
            KeyboardHold.Take(Hold, mouse: false);
            Holding = true;
            try { Keys(kit, close); errors = 0; }
            catch (Exception e) { if (errors++ < 3) ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu keys failed: " + e); }
        }

        /// <summary>Lets go of the keyboard now (the menu went away).</summary>
        internal static void Release()
        {
            if (Holding) { KeyboardHold.Give(Hold); Holding = false; }
            held = KeyCode.None;
        }

        private static void Keys(KitPageView kit, Action close)
        {
            var mouse = Input.mousePosition;
            if ((mouse - lastMouse).sqrMagnitude > 4f && lastMouse != Vector3.zero && kit.KeyboardNav)
            {
                // The mouse took over: no keyboard highlight until the next key.
                kit.KeyboardNav = false;
                var sel = kit.Canvas.GetSelected();
                if (sel && !kit.PadActive()) ExecuteEvents.Execute(sel, new BaseEventData(EventSystem.current), ExecuteEvents.deselectHandler);
            }
            lastMouse = mouse;

            if (Input.GetKeyDown(MenuCanvases.SandboxKey())) { close(); return; }
            if (Input.GetKeyDown(KeyCode.Escape)) { Escape(kit); return; }
            if (Input.GetKey(KeyCode.PageUp)) kit.ScrollText(1f);
            if (Input.GetKey(KeyCode.PageDown)) kit.ScrollText(-1f);

            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                var go = Current(kit);
                if (!kit.KeyboardNav) { kit.KeyboardNav = true; kit.HighlightCursor(); }
                if (go) ExecuteEvents.Execute(go, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                return;
            }

            KeyCode key = KeyCode.None;
            foreach (var k in Arrows) if (Input.GetKeyDown(k)) { key = k; held = k; nextRepeat = Time.unscaledTime + RepeatDelay; break; }
            if (key == KeyCode.None && held != KeyCode.None)
            {
                if (!Input.GetKey(held)) held = KeyCode.None;
                else if (Time.unscaledTime >= nextRepeat) { key = held; nextRepeat = Time.unscaledTime + RepeatEvery; }
            }
            if (key == KeyCode.None) return;
            if (!kit.KeyboardNav) { kit.KeyboardNav = true; kit.HighlightCursor(); }
            Move(kit, key);
        }

        /// <summary>Esc: the game's Back, on a kit page or one of the game's own pages (up a page, or closed at the root).</summary>
        internal static void Escape(KitPageView kit)
        {
            var back = KitPrefabs.CanvasBack(kit.Canvas);
            if (back && back.gameObject.activeInHierarchy && back.interactable) back.onClick.Invoke();
        }

        /// <summary>The selected object, or the page's first row when nothing usable is selected (a keyboard player often has none).</summary>
        private static GameObject Current(KitPageView kit)
        {
            var go = kit.Canvas.GetSelected();
            if (go && go.activeInHierarchy) return go;
            var back = kit.Back;
            var first = back ? back.navigation.selectOnDown : null;
            var target = first ? first.gameObject : back ? back.gameObject : null;
            if (target) kit.Select(target);
            return null;
        }

        private static void Move(KitPageView kit, KeyCode key)
        {
            var go = Current(kit);
            if (!go) return;
            var sel = go.GetComponent<Selectable>();
            if (!sel) return;
            MoveDirection dir; Vector2 v; Selectable next;
            switch (key)
            {
                case KeyCode.UpArrow: dir = MoveDirection.Up; v = Vector2.up; next = sel.FindSelectableOnUp(); break;
                case KeyCode.DownArrow: dir = MoveDirection.Down; v = Vector2.down; next = sel.FindSelectableOnDown(); break;
                case KeyCode.LeftArrow: dir = MoveDirection.Left; v = Vector2.left; next = sel.FindSelectableOnLeft(); break;
                default: dir = MoveDirection.Right; v = Vector2.right; next = sel.FindSelectableOnRight(); break;
            }
            if (next && next != sel && next.gameObject.activeInHierarchy && next.IsInteractable())
            {
                kit.Select(next.gameObject);
                go = kit.Canvas.GetSelected();
                if (!go) return;
            }
            // The row's own left/right, as the game's event system sends it for a pad.
            moves.Clear();
            go.GetComponentsInParent(false, moves);
            var e = new AxisEventData(EventSystem.current) { moveDir = dir, moveVector = v };
            foreach (var m in moves) m.OnUIMove(e);
        }
    }
}
