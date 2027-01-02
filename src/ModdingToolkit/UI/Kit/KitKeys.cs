using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The keyboard on the Tab menu and kit windows (D85): while the keyboard owner's kit UI is on top, the kit holds Rewired's keyboard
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
        /// it's on top and settled; <paramref name="close"/> closes it, on <paramref name="closeKey"/>.
        /// </summary>
        internal static void Tick(KitHost kit, bool active, Action close, KeyCode closeKey)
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
            // A kit field takes the keys (KitField reads them), and the Esc or Enter that ended it this frame is spent.
            if (KitField.Typing || KitField.KeyEndedFrame == Time.frameCount) { held = KeyCode.None; return; }
            try { Keys(kit, close, closeKey); errors = 0; }
            catch (Exception e) { if (errors++ < 3) ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu keys failed: " + e); }
        }

        /// <summary>Lets go of the keyboard now (the menu went away).</summary>
        internal static void Release()
        {
            if (Holding) { KeyboardHold.Give(Hold); Holding = false; }
            held = KeyCode.None;
        }

        private static void Keys(KitHost kit, Action close, KeyCode closeKey)
        {
            var mouse = Input.mousePosition;
            if ((mouse - lastMouse).sqrMagnitude > 4f && lastMouse != Vector3.zero && kit.KeyboardNav)
            {
                // The mouse took over: no keyboard highlight until the next key.
                kit.KeyboardNav = false;
                var sel = kit.Selected;
                if (sel && !kit.PadActive()) ExecuteEvents.Execute(sel, new BaseEventData(EventSystem.current), ExecuteEvents.deselectHandler);
            }
            lastMouse = mouse;

            // On a wheel with last colours, Tab steps through them and doesn't close the window.
            if (close != null && KitInput.Down(closeKey) && !(closeKey == KeyCode.Tab && kit.Wheel != null && kit.Wheel.HasCells)) { close(); return; }
            if (kit.Wheel != null) { kit.Wheel.Keys(); return; }   // arrows, Q / E, Enter and Esc are the wheel's
            if (KitInput.Down(KeyCode.Escape)) { kit.Escape(); return; }
            if (kit.HasTabs && KitInput.Down(KeyCode.Q)) { kit.SwitchTab(-1); return; }
            if (kit.HasTabs && KitInput.Down(KeyCode.E)) { kit.SwitchTab(1); return; }
            if (KitInput.Down(KeyCode.F)) kit.CellOptions(kit.SelectedView);
            if (Input.GetKey(KeyCode.PageUp)) kit.ScrollText(1f);
            if (Input.GetKey(KeyCode.PageDown)) kit.ScrollText(-1f);

            if (KitInput.Down(KeyCode.Return) || KitInput.Down(KeyCode.KeypadEnter))
            {
                var go = Current(kit);
                if (!kit.KeyboardNav) { kit.KeyboardNav = true; kit.HighlightCursor(); }
                if (go) ExecuteEvents.Execute(go, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                return;
            }

            KeyCode key = KeyCode.None;
            foreach (var k in Arrows) if (KitInput.Down(k)) { key = k; held = k; nextRepeat = Time.unscaledTime + RepeatDelay; break; }
            if (key == KeyCode.None && held != KeyCode.None)
            {
                if (!Input.GetKey(held)) held = KeyCode.None;
                else if (Time.unscaledTime >= nextRepeat) { key = held; nextRepeat = Time.unscaledTime + RepeatEvery; }
            }
            if (key == KeyCode.None) return;
            if (!kit.KeyboardNav) { kit.KeyboardNav = true; kit.HighlightCursor(); }
            Move(kit, key);
        }

        /// <summary>The selected object, or the page's first row when nothing usable is selected (a keyboard player often has none).</summary>
        private static GameObject Current(KitHost kit)
        {
            var go = kit.Selected;
            if (go && go.activeInHierarchy) return go;
            var target = kit.FirstSelectable();
            if (target) kit.Select(target);
            return null;
        }

        private static void Move(KitHost kit, KeyCode key)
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
                go = kit.Selected;
                if (!go) return;
            }
            // A kit slider steps by its step on the keys (the game's own move would nudge it by a frame's worth).
            var view = kit.ViewOf(go);
            if (view is SliderRowView && (dir == MoveDirection.Left || dir == MoveDirection.Right))
            {
                kit.Move(view, dir == MoveDirection.Left ? -1 : 1);
                return;
            }
            // The row's own left/right, as the game's event system sends it for a pad.
            moves.Clear();
            moves.AddRange(GameList.InParent<IUIMove>(go, false));
            var e = new AxisEventData(EventSystem.current) { moveDir = dir, moveVector = v };
            foreach (var m in moves) m.OnUIMove(e);
        }
    }
}
