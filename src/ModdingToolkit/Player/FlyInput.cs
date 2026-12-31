using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Rewired;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The fly camera's input. Movement and look go through the GameplayCamera's own getters, which give nothing while a
    /// window or prompt has the input. The buttons are read from the pad (Rewired actions, only while a pad is the player's
    /// last active controller: Space is also Jump) and from the keyboard and mouse (only for the player who has them), and
    /// count only while the game would let the camera take input.
    /// </summary>
    internal static class FlyInput
    {
        internal struct Frame
        {
            internal Vector3 Move;   // sideways, up, forward
            internal bool Boost;
            internal float LookX, LookY;
            internal bool Allowed;   // the game would let the camera take input
            internal bool WheelFine;   // the wheel's notch came with Shift: turn a little
            internal int ArrowX, ArrowY;   // what's down on the D-pad or the arrow keys, -1 to 1
            internal int KeyArrowX, KeyArrowY;   // the arrow keys alone: they may move the camera too
        }

        private sealed class Fed
        {
            internal readonly bool[] Buttons = new bool[FlyButtonState.Count];
            internal Vector3 Move;
            internal Vector2 Look;
            internal Vector2Int Arrow;
            internal bool HasWheel, Shift, Ctrl;
            internal float Wheel;
        }

        private static readonly Dictionary<uint, Fed> Feeds = new Dictionary<uint, Fed>();
        private static readonly int[] ids = new int[FlyButtonState.Count];
        private static bool idsRead;
        private static GameField<GameplayCamera, bool> inputAllowed;

        [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint type);
        // Unity 2022 builds have Use Physical Keys on: a KeyCode names a place on a US keyboard, not the letter on the key.
        private static readonly bool Physical = !(Application.unityVersion.StartsWith("2019") || Application.unityVersion.StartsWith("2020") || Application.unityVersion.StartsWith("2021"));
        private static KeyCode undoKey, redoKey;   // None until Ctrl goes down

        /// <summary>The key labelled Z or Y on this keyboard layout.</summary>
        private static KeyCode Labelled(char letter, KeyCode us)
        {
            if (!Physical) return us;
            try
            {
                switch (FlyKeys.PlaceOf(MapVirtualKeyW(letter, 0)))   // virtual key to scan code
                {
                    case 'Z': return KeyCode.Z;
                    case 'Y': return KeyCode.Y;
                    case 'W': return KeyCode.W;
                }
            }
            catch { }
            return us;
        }

        /// <summary>Throws on a game without what it reads: the fly camera stays off.</summary>
        internal static void Init() => inputAllowed = new GameField<GameplayCamera, bool>("bInputAllowed");

        /// <summary>The test seam: <paramref name="button"/> is down for this player in the next update.</summary>
        internal static void Feed(ModPlayer player, ModFlyButton button)
        {
            if ((uint)button < FlyButtonState.Count) FedFor(player).Buttons[(int)button] = true;   // Move and Arrows are no buttons
        }

        /// <summary>The test seam: movement (sideways, up, forward) and look axes for this player in the next update.</summary>
        internal static void FeedMove(ModPlayer player, Vector3 move, Vector2 look)
        {
            var f = FedFor(player);
            f.Move = move;
            f.Look = look;
        }

        /// <summary>The test seam: the D-pad is held this way for this player in the next update.</summary>
        internal static void FeedArrow(ModPlayer player, Vector2Int arrow) => FedFor(player).Arrow = arrow;

        /// <summary>
        /// The test seam: the wheel turned by this much for this player in the next update, with Shift or Ctrl down. It
        /// stands for the real wheel and keys in the notch and in <c>WheelFine</c> only.
        /// </summary>
        internal static void FeedWheel(ModPlayer player, float notch, bool shift, bool ctrl)
        {
            var f = FedFor(player);
            f.HasWheel = true;
            f.Wheel = notch;
            f.Shift = shift;
            f.Ctrl = ctrl;
        }

        private static Fed FedFor(ModPlayer player)
        {
            if (!Feeds.TryGetValue(player.NetworkId, out var f)) Feeds[player.NetworkId] = f = new Fed();
            return f;
        }

        private static readonly WheelSwipes swipes = new WheelSwipes();

        internal static void Forget(ModPlayer player) => Feeds.Remove(player.NetworkId);

        internal static Frame Read(PlayerController controller, GameplayCamera camera, ModPlayer player, FlyButtonState state, bool[] pressed, float now)
        {
            if (Feeds.TryGetValue(player.NetworkId, out var fed)) Feeds.Remove(player.NetworkId);
            var frame = new Frame();
            Array.Clear(pressed, 0, pressed.Length);
            if (!inputAllowed[camera]) { state.Disarm(); return frame; }
            frame.Allowed = true;

            var rp = controller.GetPlayerControllerInputManager()?.GetRewiredPlayer();
            bool usedLast = rp != null && GameInput.LastActive(rp)?.type == ControllerType.Joystick;
            bool pad = rp != null && state.ReadPad(usedLast, !usedLast && state.Pad && AnyPadButton(rp));

            float sideways = camera.GetAxisNonRelative("FreeCameraSideward"), forward = camera.GetAxisNonRelative("FreeCameraForward");
            frame.Move = new Vector3(
                sideways,
                pad ? camera.GetAxisNonRelative("VehicleHeight")
                    : (camera.GetButton("FreeCameraUp") ? 1f : 0f) - (FlyKeys.Down(camera.GetButton("FreeCameraDown"), CtrlHeld(rp), Input.GetKey(KeyCode.Q)) ? 1f : 0f),
                forward);
            if (pad)
            {
                if (camera.GetButton("Sprint")) state.Fast = true;
                if (sideways * sideways + forward * forward < 0.2f * 0.2f) state.Fast = false;
                frame.Boost = state.Fast;
            }
            else frame.Boost = camera.GetButton("FreeCameraBoost");
            frame.LookX = camera.GetAxisDeltaX();
            frame.LookY = camera.GetAxisDeltaY();
            if (fed != null)
            {
                frame.Move += fed.Move;
                frame.LookX += fed.Look.x;
                frame.LookY += fed.Look.y;
            }

            bool keys = HasKeys(rp);
            float wheel = keys ? Input.mouseScrollDelta.y : 0f;
            bool shift = keys && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            bool ctrl = CtrlHeld(rp);
            if (keys)
            {
                if (!ctrl) undoKey = redoKey = KeyCode.None;
                else if (undoKey == KeyCode.None) { undoKey = Labelled('Z', KeyCode.Z); redoKey = Labelled('Y', KeyCode.Y); }
            }
            if (keys)
            {
                frame.KeyArrowX = (Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
                frame.KeyArrowY = (Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
                frame.ArrowX = frame.KeyArrowX;
                frame.ArrowY = frame.KeyArrowY;
            }
            if (pad) ReadDPad(rp, ref frame.ArrowX, ref frame.ArrowY);
            if (fed != null)
            {
                if (fed.Arrow.x != 0) frame.ArrowX = fed.Arrow.x;
                if (fed.Arrow.y != 0) frame.ArrowY = fed.Arrow.y;
            }
            // Ctrl+Z and Ctrl+Y are undo and redo only: on some layouts (AZERTY) Z also moves.
            if (ctrl && !pad && (Input.GetKey(undoKey) || Input.GetKey(redoKey))) frame.Move = fed != null ? fed.Move : Vector3.zero;
            float turned = wheel;
            bool fineKey = shift, raiseKey = ctrl;
            if (fed != null && fed.HasWheel) { turned = fed.Wheel; fineKey = fed.Shift; raiseKey = fed.Ctrl; }
            int modifier = raiseKey ? 2 : fineKey ? 1 : 0;
            int notch = state.Wheel.Step(turned, modifier, now);
            var notched = FlyKeys.Notch(notch, raiseKey);
            frame.WheelFine = notch != 0 && modifier == 1;
            // The real wheel only: a fed one would use up the five lines.
            if (keys && (fed == null || !fed.HasWheel) && swipes.Step(wheel, notch, now) is string swipe) ModdingToolkitPlugin.LogSource?.LogInfo(swipe);
            for (int i = 0; i < FlyButtonState.Count; i++)
            {
                var b = (ModFlyButton)i;
                bool down = fed != null && fed.Buttons[i];
                if (pad) down |= ActionDown(rp, i);
                if (keys) down |= KeyDown(b, ctrl, undoKey, redoKey);
                // A click let go and made again within one frame would otherwise read as held.
                bool again = keys && Again(b) && !(fed != null && fed.Buttons[i]);
                pressed[i] = again ? state.StepAgain(b, notched == b, now) : state.Step(b, down, notched == b, now);
            }
            return frame;
        }

        // The D-pad's four elements by the names the game's pad definitions give them. Not the game's actions: on a
        // PlayStation or Nintendo pad no action has D-pad up.
        private static readonly string[] DPadNames = { "D-Pad Left", "D-Pad Right", "D-Pad Down", "D-Pad Up" };
        private static readonly Dictionary<int, int[]> dpads = new Dictionary<int, int[]>();   // joystick id → element ids (-1: none)

        private static void ReadDPad(Player rp, ref int x, ref int y)
        {
            foreach (var j in GameList.Items(rp.controllers.Joysticks))
            {
                if (j == null) continue;
                if (!dpads.TryGetValue(j.id, out var ids4))
                {
                    ids4 = new[] { -1, -1, -1, -1 };
                    foreach (var e in GameList.Items(j.ButtonElementIdentifiers))
                    {
                        int n = e == null ? -1 : Array.IndexOf(DPadNames, e.name);
                        if (n >= 0) ids4[n] = e.id;
                    }
                    dpads[j.id] = ids4;
                }
                bool Down(int n) => ids4[n] >= 0 && j.GetButtonById(ids4[n]);
                int side = (Down(1) ? 1 : 0) - (Down(0) ? 1 : 0), up = (Down(3) ? 1 : 0) - (Down(2) ? 1 : 0);
                if (side != 0) x = side;
                if (up != 0) y = up;
            }
        }

        private static bool HasKeys(Player rp) => rp != null && rp.controllers.hasKeyboard && !ModNotify.IsTyping;

        private static bool CtrlHeld(Player rp) => HasKeys(rp) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));

        private static bool ActionDown(Player rp, int button)
        {
            if (!ReadIds()) return false;
            // Delete and Menu by the pad's own button: their actions are on a key too (Tab), and Tab would delete.
            if (button == (int)ModFlyButton.Raise || button == (int)ModFlyButton.Delete || button == (int)ModFlyButton.Menu)
                return PadButton(rp, ids[button]);
            if (button == (int)ModFlyButton.Undo) return PadSide(rp, ids[button], Pole.Negative);
            if (button == (int)ModFlyButton.Redo) return PadSide(rp, ids[button], Pole.Positive);
            return ids[button] >= 0 && rp.GetButton(ids[button]);
        }

        // The pad buttons mapped to one side of an axis action (UIHorizontal: D-pad left and right). The action's own negative
        // button would count the stick and the keys too.
        private static bool PadSide(Player rp, int action, Pole side)
        {
            if (action < 0 || noSides) return false;
            try
            {
                GameInput.ButtonMaps(rp, action, sideMaps);
                foreach (var map in sideMaps)
                {
                    if (map == null || map.axisContribution != side) continue;
                    foreach (var j in GameList.Items(rp.controllers.Joysticks))
                        if (j != null && j.GetButtonById(map.elementIdentifierId)) return true;
                }
            }
            catch (Exception e)
            {
                noSides = true;   // a game build without the call: undo and redo stay on the keyboard
                ModdingToolkitPlugin.LogSource?.LogWarning("Fly camera: D-pad left and right can't be read on this game: " + e.Message);
            }
            return false;
        }

        private static readonly List<ActionElementMap> sideMaps = new List<ActionElementMap>();
        private static bool noSides;

        private static bool ReadIds()
        {
            if (idsRead) return true;
            if (!ReInput.isReady) return false;
            for (int i = 0; i < ids.Length; i++) ids[i] = ReInput.mapping.GetActionId(FlyPad.Actions[i]);
            return idsRead = true;
        }

        // The first button a pad has mapped to the action (UIVertical's is D-pad up; as an action it's the left stick too).
        // Only the pad's: no key or mouse button counts.
        private static bool PadButton(Player rp, int action)
        {
            if (action < 0) return false;
            var map = rp.controllers.maps.GetFirstButtonMapWithAction(ControllerType.Joystick, action, true);
            if (map == null) return false;
            foreach (var j in GameList.Items(rp.controllers.Joysticks))
                if (j != null && j.GetButtonById(map.elementIdentifierId)) return true;
            return false;
        }

        private static bool AnyPadButton(Player rp)
        {
            if (!ReadIds()) return false;
            for (int i = 0; i < ids.Length; i++)
            {
                if (i == (int)ModFlyButton.Undo || i == (int)ModFlyButton.Redo) { if (ActionDown(rp, i)) return true; }
                else if (PadButton(rp, ids[i])) return true;
            }
            return false;
        }

        // Down now, or down and up again since the last frame: a short click or tap reads as up in both frames otherwise.
        private static bool Mouse(int n) => Input.GetMouseButton(n) || Input.GetMouseButtonDown(n);

        private static bool Held(KeyCode k) => Input.GetKey(k) || Input.GetKeyDown(k);

        // Let go and pressed again within one frame: the mouse's buttons only.
        private static bool Again(ModFlyButton b)
        {
            if (b != ModFlyButton.Use && b != ModFlyButton.Back) return false;
            int n = b == ModFlyButton.Use ? 0 : 1;
            return Input.GetMouseButtonUp(n) && Input.GetMouseButtonDown(n);
        }

        private static bool KeyDown(ModFlyButton b, bool ctrl, KeyCode undo, KeyCode redo)
        {
            switch (b)
            {
                case ModFlyButton.Use: return Mouse(0);
                case ModFlyButton.Back: return Mouse(1);
                case ModFlyButton.Extra1: return Held(KeyCode.F);
                case ModFlyButton.Extra2: return Held(KeyCode.C);
                case ModFlyButton.TurnRight: return Held(KeyCode.R);
                case ModFlyButton.Undo: return ctrl && Held(undo);
                case ModFlyButton.Redo: return ctrl && Held(redo);
                // Ctrl+X is no delete, and Alt+Tab leaves the game. X by its place: there on QWERTY, QWERTZ and AZERTY.
                case ModFlyButton.Delete: return !ctrl && (Held(KeyCode.X) || Held(KeyCode.Delete));
                case ModFlyButton.Menu: return Held(KeyCode.Tab) && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt);
                default: return false;
            }
        }
    }
}
