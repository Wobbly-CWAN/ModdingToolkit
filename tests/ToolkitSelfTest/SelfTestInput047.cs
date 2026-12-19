// Mouse and keyboard on the main menu around the toolkit's windows. The owner's pass of 2026-12-19 (desktop, 1.2 Steam, a PS3
// pad through Proton) ended on the World page with the mouse only confirming and the keyboard doing nothing, after the custom
// game window and the Mods window; the steps aren't known.
// - Hands-on only (Auto = false): a watcher. At the end of every frame it logs one "[input]" line for each thing that changed
//   among what decides mouse and keyboard input (the cursor, Rewired's controllers and last active ones, the event systems and
//   their selection, the toolkit's holds and windows, the main menu's canvases); F12 logs all of it with what the mouse is over
//   and the pads' live elements. It also says when the mouse moves while a pad stays the last active controller (the game's
//   ConstantEventSystem then turns the mouse off). Cheap reads every frame, the canvases every 30 frames.
// - Automatic: "0.4.7 input after the main-menu windows" drives the Mods window, the World page, the custom game window (rows,
//   the confirm question, the search, Esc, Close, B) and the menu moves between them, then checks that nothing of the toolkit's
//   still takes input, the cursor is as before, the event system is unlocked, and a click on the main menu's Play reaches it.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using ModdingToolkit;
using ModdingToolkit.Testing;
using Rewired;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        // ================================================================== the hands-on watcher

        private readonly Dictionary<string, string> _iwLast = new Dictionary<string, string>();
        private readonly Dictionary<string, int> _iwLines = new Dictionary<string, int>();     // lines this second, per key
        private readonly Dictionary<string, int> _iwHeld = new Dictionary<string, int>();      // changes not logged this second
        private float _iwSecond, _iwNoiseLogged = -10f;
        private int _iwFrame, _iwErrors, _iwMoved, _iwMovedPad;
        private Vector3 _iwMouse;
        private const int IwLinesPerSecond = 6;

        private void StartInputWatch047()
        {
            if (Auto.Value) return;
            StartCoroutine(InputWatch047());
            L.LogInfo("[input] watcher on: one line per change of the cursor, controllers, event systems, the toolkit's holds and the main menu's canvases; F12 logs everything");
            _iwMapsPending = true;
        }

        private IEnumerator InputWatch047()
        {
            var eof = new WaitForEndOfFrame();
            while (true)
            {
                yield return eof;
                try { InputWatchFrame047(); }
                catch (Exception e) { if (_iwErrors++ < 3) L.LogWarning("[input] watcher failed: " + e); }
            }
        }

        private bool _iwMapsPending;

        private void InputWatchFrame047()
        {
            _iwFrame++;
            if (_iwMapsPending && ReInput.isReady && ReInput.players.playerCount > 0 && _iwFrame > 120)
            {
                _iwMapsPending = false;
                L.LogInfo("[input] Rewired's UI maps at start:\n    " + UiMaps047());
            }
            bool dump = Input.GetKeyDown(KeyCode.F12);
            var state = new List<KeyValuePair<string, string>>();
            InputStateFast047(state);
            if (dump || _iwFrame % 30 == 0) InputStateSlow047(state);
            foreach (var kv in state) Note047(kv.Key, kv.Value);
            PadNoise047();
            if (Time.unscaledTime - _iwSecond >= 1f)
            {
                _iwSecond = Time.unscaledTime;
                foreach (var kv in _iwHeld.Where(h => h.Value > 0).ToList())
                    L.LogInfo($"[input] {kv.Key}: {kv.Value} more changes in the last second; now {(_iwLast.TryGetValue(kv.Key, out var v) ? v : "?")}");
                _iwHeld.Clear(); _iwLines.Clear();
            }
            if (dump) Dump047(state);
        }

        /// <summary>Logs <paramref name="value"/> when it changed, at most <see cref="IwLinesPerSecond"/> lines a second per key.</summary>
        private void Note047(string key, string value)
        {
            if (_iwLast.TryGetValue(key, out var old) && old == value) return;
            _iwLast[key] = value;
            _iwLines.TryGetValue(key, out int n);
            if (n >= IwLinesPerSecond) { _iwHeld.TryGetValue(key, out int h); _iwHeld[key] = h + 1; return; }
            _iwLines[key] = n + 1;
            L.LogInfo($"[input] f{Time.frameCount} {key}: {value}");
        }

        private void Dump047(List<KeyValuePair<string, string>> state)
        {
            var sb = new StringBuilder($"[input] F12 dump, frame {Time.frameCount}, mouse at {Input.mousePosition.x:0},{Input.mousePosition.y:0} of {Screen.width}x{Screen.height}:");
            foreach (var kv in state) sb.Append("\n  ").Append(kv.Key).Append(": ").Append(kv.Value);
            sb.Append("\n  under the mouse: ").Append(Hits047(Input.mousePosition, 6));
            sb.Append("\n  pads: ").Append(PadElements047(true));
            sb.Append("\n  UI maps: ").Append(UiMaps047());
            L.LogInfo(sb.ToString());
        }

        // ---- the reads ----

        /// <summary>Every frame: the cursor, Rewired, the event systems, the toolkit.</summary>
        private static void InputStateFast047(List<KeyValuePair<string, string>> s)
        {
            s.Add(Kv("cursor", $"visible {Cursor.visible}, {Cursor.lockState}, window focused {Application.isFocused}"));
            Try047(s, "rewired", () =>
            {
                if (!ReInput.isReady) return "not ready";
                var kb = ReInput.controllers.Keyboard; var ms = ReInput.controllers.Mouse;
                return $"keyboard {(kb != null ? (kb.enabled ? "on" : "OFF") : "none")}, mouse {(ms != null ? (ms.enabled ? "on" : "OFF") : "none")}, last active {Ctl047(ReInput.controllers.GetLastActiveController())}";
            });
            Try047(s, "players", () =>
            {
                if (!ReInput.isReady) return "-";
                var parts = new List<string>();
                foreach (var p in StGame.Items(ReInput.players.Players))
                {
                    if (p == null || (p.controllers.joystickCount == 0 && !p.controllers.hasKeyboard && !p.controllers.hasMouse)) continue;
                    parts.Add($"{p.id}: last {Ctl047(LastActive(p))} (kb {p.controllers.hasKeyboard}, mouse {p.controllers.hasMouse}, pads {p.controllers.joystickCount})");
                }
                return parts.Count == 0 ? "none with a controller" : string.Join("; ", parts);
            });
            Try047(s, "event system", () =>
            {
                var es = EventSystem.current;
                if (!es) return "none";
                return $"{es.name}{(es.isActiveAndEnabled ? "" : " (DISABLED)")}, navigation events {es.sendNavigationEvents}, module {(es.currentInputModule ? es.currentInputModule.GetType().Name : "none")}, selected {Path047(es.currentSelectedGameObject)}";
            });
            Try047(s, "game event system", ConstantEs047);
            Try047(s, "toolkit", () => { var c = KitProbe.InputCapture; return c.Length == 0 ? "nothing held" : c; });
            Try047(s, "local players", LocalPlayers047);
        }

        /// <summary>Every 30 frames and on F12: the main menu's canvases, the event systems, the toolkit's canvases.</summary>
        private void InputStateSlow047(List<KeyValuePair<string, string>> s)
        {
            Try047(s, "main menu canvases", MenuCanvases047);
            Try047(s, "event systems", () =>
            {
                var all = UnityEngine.Object.FindObjectsOfType<EventSystem>();
                return $"{all.Length} active: " + string.Join(", ", all.Select(e => e.name + (e.enabled ? "" : " (off)")));
            });
            Try047(s, "toolkit canvases", () =>
            {
                var ours = UnityEngine.Object.FindObjectsOfType<Canvas>().Where(c => c && c.isRootCanvas && (c.name.Contains("(ModdingToolkit)") || c.name.StartsWith("Kit window:"))).ToList();
                return ours.Count == 0 ? "none showing" : string.Join(", ", ours.Select(c => $"{c.name} order {c.sortingOrder}{(c.GetComponent<GraphicRaycaster>() ? " takes clicks" : "")}"));
            });
        }

        private static KeyValuePair<string, string> Kv(string k, string v) => new KeyValuePair<string, string>(k, v);

        private static void Try047(List<KeyValuePair<string, string>> s, string key, Func<string> read)
        {
            string v;
            try { v = read(); } catch (Exception e) { v = "read failed: " + e.GetType().Name + " " + e.Message; }
            s.Add(Kv(key, v));
        }

        private static readonly System.Reflection.MethodInfo LastActiveMethod = HarmonyLib.AccessTools.Method("ModdingToolkit.GameInput:LastActive");

        /// <summary>A player's last active controller through the toolkit's GameInput (Game Pass: Rewired's own call has no code).</summary>
        private static Controller LastActive(Player p) => p == null || LastActiveMethod == null ? null : (Controller)LastActiveMethod.Invoke(null, new object[] { p });

        private static string Ctl047(Controller c) => c == null ? "none" : $"{c.type} '{c.name}'";

        private static string Path047(GameObject go)
        {
            if (!go) return "none";
            var names = new List<string>();
            for (var t = go.transform; t && names.Count < 4; t = t.parent) names.Add(t.name);
            names.Reverse();
            return string.Join("/", names) + (go.activeInHierarchy ? "" : " (inactive)");
        }

        private static PropertyInfo _allowMouse;

        /// <summary>The game's ConstantEventSystem (the main menu's): its selection, input locks and whether its module takes the mouse.</summary>
        private static string ConstantEs047()
        {
            var ces = UnitySingleton<ConstantEventSystem>.GetRawInstance();
            if (!ces) return "none";
            var module = ces.GetComponent<BaseInputModule>();
            string mouse = "?";
            if (module)
            {
                if (_allowMouse == null) _allowMouse = module.GetType().GetProperty("allowMouseInput", BindingFlags.Public | BindingFlags.Instance);
                if (_allowMouse != null) mouse = _allowMouse.GetValue(module, null)?.ToString() ?? "?";
            }
            return $"selected {Path047(ces.GetSelected())}, input locks {CesLocks047(ces)}, module {(module ? (module.enabled ? "on" : "OFF") : "none")}, mouse input {mouse}";
        }

        private static string CesLocks047(ConstantEventSystem ces)
        {
            try { return CesLockCount047(ces).ToString(); } catch { return "?"; }
        }

        private static int CesLockCount047(ConstantEventSystem ces) => ces.lockInputHandles == null ? 0 : StGame.Items(ces.lockInputHandles).Count(h => h != null);

        private static string LocalPlayers047()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            var list = gi ? gi.GetLocalPlayerControllers() : null;
            if (list == null || list.Count == 0) return "none";
            var parts = new List<string>();
            foreach (var pc in list)
            {
                if (!pc) continue;
                var im = pc.GetPlayerControllerInputManager();
                parts.Add(im ? $"P{pc.GetLocalPlayerid() + 1} cursor wanted {im.IsCursorVisible()}, mouse+keyboard {im.IsUsingMouseKeyboard()}" : $"P{pc.GetLocalPlayerid() + 1} no input manager");
            }
            return string.Join("; ", parts);
        }

        private UIMainMenu _iwMain;
        private UIMainMenuWorldCanvas _iwWorld;
        private UICanvas _iwArcade, _iwMods;
        private float _iwFindAt = -10f;

        /// <summary>The main menu's pages are found once per main menu (a search of inactive objects is slow); the Mods window every 5 s until found.</summary>
        private void FindMenus047()
        {
            if (Time.unscaledTime - _iwFindAt < 5f) return;
            bool need = OnMainMenu && (!_iwMain || !_iwWorld);
            if (!need && _iwMods) return;
            _iwFindAt = Time.unscaledTime;
            if (OnMainMenu && !_iwMain) _iwMain = UnityEngine.Object.FindObjectsOfType<UIMainMenu>(true).FirstOrDefault(m => m);
            if (OnMainMenu && !_iwWorld) _iwWorld = UnityEngine.Object.FindObjectsOfType<UIMainMenuWorldCanvas>(true).FirstOrDefault(m => m);
            if (OnMainMenu && !_iwArcade) { try { _iwArcade = FindArcade047(); } catch { } }
            if (!_iwMods) _iwMods = UnityEngine.Object.FindObjectsOfType<UICanvas>(true).FirstOrDefault(c => c && c.name == WindowName);
        }

        private static UICanvas FindArcade047() => UnityEngine.Object.FindObjectsOfType<UIMainMenuArcadeCanvas>(true).FirstOrDefault(m => m);   // not on every game version

        private string MenuCanvases047()
        {
            FindMenus047();
            var parts = new List<string>();
            void Add(string label, UIElement c, bool showing)
            {
                if (!c) return;
                parts.Add(label + " " + (showing ? "on" + Group047(c.gameObject) : "off"));
            }
            if (OnMainMenu)
            {
                Add("main", _iwMain, _iwMain && _iwMain.IsShowing());
                Add("world", _iwWorld, _iwWorld && _iwWorld.IsShowing());
                Add("arcade", _iwArcade, _iwArcade && _iwArcade.IsShowing());
            }
            var oc = UnitySingleton<UIOptionsCanvas>.GetRawInstance();
            if (oc) Add("options", oc, oc.IsShowing());
            if (_iwMods) Add("mods window", _iwMods, _iwMods.gameObject.activeSelf);
            var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
            if (prompts) parts.Add("prompt " + (prompts.IsShowingGeneric() ? "on" : "off"));
            var saves = UnitySingleton<UISaveSystemCanvas>.GetRawInstance();
            if (saves) Add("save picker", saves, saves.saveSystemLoad && saves.saveSystemLoad.IsShowing());
            return parts.Count == 0 ? "none found" : string.Join(", ", parts);
        }

        /// <summary>" (alpha a, not interactable, no clicks)" from the CanvasGroups above <paramref name="go"/>; "" when it takes input normally.</summary>
        private static string Group047(GameObject go)
        {
            float alpha = 1f; bool inter = true, blocks = true;
            foreach (var g in go.GetComponentsInParent<CanvasGroup>(true))
            {
                alpha *= g.alpha;
                if (!g.interactable) inter = false;
                if (!g.blocksRaycasts) blocks = false;
                if (g.ignoreParentGroups) break;
            }
            var flags = new List<string>();
            if (alpha < 0.99f) flags.Add("alpha " + alpha.ToString("0.0"));
            if (!inter) flags.Add("not interactable");
            if (!blocks) flags.Add("no clicks");
            return flags.Count == 0 ? "" : " (" + string.Join(", ", flags) + ")";
        }

        /// <summary>The top raycast hits at a screen point: "path [raycaster, order n]", " > "-separated.</summary>
        private static string Hits047(Vector2 point, int max)
        {
            var hits = Raycast047(point);
            if (hits == null) return "no event system";
            if (hits.Count == 0) return "nothing";
            return string.Join(" > ", hits.Take(max).Select(h => $"{Path047(h.gameObject)} [{(h.module ? h.module.name : "?")}, order {h.sortingOrder}]"));
        }

        private static List<RaycastResult> Raycast047(Vector2 point)
        {
            var es = EventSystem.current;
            if (!es) return null;
            return StGame.RaycastAll(es, new PointerEventData(es) { position = point });
        }

        /// <summary>Every pad's elements away from rest (axes past 0.1, buttons down); <paramref name="all"/> lists every pad, else only active ones.</summary>
        private static string PadElements047(bool all)
        {
            if (!ReInput.isReady) return "Rewired not ready";
            var parts = new List<string>();
            foreach (var j in StGame.Items(ReInput.controllers.Joysticks))
            {
                if (j == null) continue;
                var live = new List<string>();
                for (int i = 0; i < j.axisCount; i++) { float v = j.GetAxis(i); if (Mathf.Abs(v) > 0.1f) live.Add($"axis {i} {v:0.00}"); }
                for (int i = 0; i < j.buttonCount; i++) if (j.GetButton(i)) live.Add($"button {i}");
                if (!all && live.Count == 0) continue;
                parts.Add($"'{j.name}' id {j.id}{(j.enabled ? "" : " (off)")}{(j.isConnected ? "" : " (gone)")}: {(live.Count == 0 ? "at rest" : string.Join(", ", live))}");
            }
            return parts.Count == 0 ? (all ? "none" : "") : string.Join("; ", parts);
        }

        /// <summary>
        /// Which keys, mouse buttons and pad elements Rewired maps to the game's UI actions (UISubmit, UICancel, UIVertical...) for
        /// each player with a controller: "player 0 keyboard [category, on]: UISubmit=Return, ...". The game's main menu moves
        /// its cursor from these actions only while a pad is the last active controller (PlayerEventSystem.UpdateInput).
        /// </summary>
        private static string UiMaps047()
        {
            if (!ReInput.isReady) return "Rewired not ready";
            var parts = new List<string>();
            foreach (var p in StGame.Items(ReInput.players.Players))
            {
                if (p == null) continue;
                foreach (var type in new[] { ControllerType.Keyboard, ControllerType.Mouse, ControllerType.Joystick })
                    foreach (var map in StGame.Items(p.controllers.maps.GetAllMaps(type)))
                    {
                        if (map == null) continue;
                        var ui = new List<string>();
                        foreach (var a in StGame.Items(map.AllMaps))
                        {
                            var act = ReInput.mapping.GetAction(a.actionId);
                            if (act == null || !act.name.StartsWith("UI", StringComparison.Ordinal)) continue;
                            ui.Add($"{act.name}{(a.axisContribution == Pole.Negative ? "-" : "")}={a.elementIdentifierName}{(a.enabled ? "" : " (off)")}");
                        }
                        var cat = ReInput.mapping.GetMapCategory(map.categoryId);
                        parts.Add($"player {p.id} {type} [{cat?.name ?? map.categoryId.ToString()}, {(map.enabled ? "on" : "off")}]: {(ui.Count == 0 ? "no UI actions" : string.Join(", ", ui))}");
                    }
            }
            return parts.Count == 0 ? "no maps" : string.Join("\n    ", parts);
        }

        /// <summary>The mouse moving while a pad stays the last active controller: the game's main menu ignores the mouse then.</summary>
        private void PadNoise047()
        {
            var m = Input.mousePosition;
            bool moved = (m - _iwMouse).sqrMagnitude > 1f;
            _iwMouse = m;
            if (moved)
            {
                _iwMoved++;
                if (ReInput.isReady)
                {
                    bool pad = false, kbm = false;
                    foreach (var p in StGame.Items(ReInput.players.Players))
                    {
                        var c = LastActive(p);
                        if (c == null) continue;
                        if (c.type == ControllerType.Joystick) pad = true;
                        else if (c.type == ControllerType.Mouse || c.type == ControllerType.Keyboard) kbm = true;
                    }
                    if (pad && !kbm) _iwMovedPad++;
                }
            }
            if (Time.unscaledTime - _iwSecond < 1f) return;
            if (_iwMovedPad >= 5 && Time.unscaledTime - _iwNoiseLogged > 3f)
            {
                _iwNoiseLogged = Time.unscaledTime;
                L.LogInfo($"[input] the mouse moved on {_iwMoved} frames in the last second, and a pad stayed the last active controller on {_iwMovedPad} of them (the game takes no mouse input then). Pads: {PadElements047(true)}");
            }
            _iwMoved = _iwMovedPad = 0;
        }

        // ================================================================== automatic: input after the main-menu windows

        private int _realClicks;
        private bool _countClicks;

        /// <summary>Real mouse clicks on this PC while the section runs (the laptop is shared): they can press the game's own buttons.</summary>
        private IEnumerator CountClicks047()
        {
            while (_countClicks)
            {
                if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) _realClicks++;
                yield return null;
            }
        }

        /// <summary>True (and a skip) when real clicks came in, which can open the game's slot picker over the page.</summary>
        private bool ClickedByHand047(string what)
        {
            if (_realClicks == 0) return false;
            Skip(what, $"{_realClicks} real mouse click(s) on this PC during the section");
            return true;
        }

        private IEnumerator InputAfterWindowsChecks047()
        {
            _realClicks = 0; _countClicks = true;
            StartCoroutine(CountClicks047());
            try
            {
                var e = InputAfterWindowsCore047();
                while (e.MoveNext()) yield return e.Current;
            }
            finally { _countClicks = false; }
        }

        private IEnumerator InputAfterWindowsCore047()
        {
            var mm = UnityEngine.Object.FindObjectsOfType<UIMainMenu>(true).FirstOrDefault(m => m);
            var wc = UnityEngine.Object.FindObjectsOfType<UIMainMenuWorldCanvas>(true).FirstOrDefault(c => c);
            var mods = Win();
            if (!mm || !wc || !mods || !ModHostSetup.Available) { Skip("input after the main-menu windows", "not on this game"); yield break; }
            yield return WaitFor(() => !LoadingUp(), 60f);
            yield return BackToMainPage047(mm, wc);
            Check("input: the main page is on screen to start from", Shown047(mm) && !Shown047(wc), $"main {Shown047(mm)}, world {Shown047(wc)}");
            bool vis0 = Cursor.visible; var lock0 = Cursor.lockState;
            Info("input before the windows: " + InputSummary047());
            Info("input: Rewired's UI maps:\n    " + UiMaps047());

            // The Mods window from the main page, cancelled.
            yield return OpenFromMainMenu(mm, mods);
            CheckMenu("input: the Mods window opens from the main page", WinOpen(mods), WinOpen(mods) ? "" : $"Mods button {(FindButton(mm.transform.root, "Mods") ? "found" : "not on screen")}, main page {Shown047(mm)}");
            yield return Press(mods, "Discard Button");
            yield return WaitFor(() => !WinOpen(mods), 3f);
            yield return Frames(3);

            // Play: the camera moves to the World page, which the game shows from its animator's state callback.
            mm.OnPlayButtonClicked();
            yield return WaitFor(() => Shown047(wc), 8f);
            yield return Wait(2f);
            var clone = wc.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.name.EndsWith("(ModdingToolkit)"));
            Transform unit = clone ? clone.transform : null;
            while (unit && unit.parent && !unit.name.EndsWith("(ModdingToolkit)")) unit = unit.parent;
            var leftover = unit ? unit.GetComponentsInChildren<Component>(true).Where(c => c && c.GetType().Name.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) >= 0).Select(c => c.GetType().Name).ToList() : new List<string>();
            string label = clone ? clone.GetComponentInChildren<TMPro.TMP_Text>(true)?.text : null;
            Check("input: the Custom Game button has no localizer left on it and reads Custom Game", clone && leftover.Count == 0 && label == "Custom Game",
                $"button {(bool)clone}, localizers [{string.Join(", ", leftover)}], label '{label}'");

            // The custom game window: its rows, the confirm question, the search; Esc at its top page closes it.
            Check("input: the custom game window opens", KitProbe.PressHostSetupButton());
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(3);
            KitProbe.Press(null, "ST Friendly fire"); yield return Frames(2);
            KitProbe.Slide(null, "ST Max players", 5f); yield return Frames(4);
            KitProbe.Type(null, "ST Server name", "ST input check"); yield return Frames(2);
            KitProbe.FeedKeys("", KeyCode.DownArrow); yield return Frames(2);
            KitProbe.FeedKeys("", KeyCode.UpArrow); yield return Frames(2);
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            KitProbe.FeedKeys("", KeyCode.LeftArrow); yield return Frames(2);
            KitProbe.FeedKeys("", KeyCode.Return); yield return Frames(3);
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            KitProbe.FeedKeys("", KeyCode.Escape); yield return Frames(3);
            KitProbe.Press(null, ConfirmRow); yield return Frames(3);
            KitProbe.AnswerConfirm(null, false); yield return Frames(3);
            KitProbe.FeedPad(null, "Y"); yield return Frames(3);
            KitProbe.FeedKeys("ab"); yield return Frames(2);
            KitProbe.FeedKeys("", KeyCode.Escape); yield return Frames(3);
            Check("input: the window's search field closed again", !KitProbe.FieldOpen(MainSearch));
            Check("input: the window's question is down", KitProbe.Confirm(null) == null);
            Info("input with the custom game window open: " + InputSummary047());
            KitProbe.FeedKeys("", KeyCode.Escape); yield return Frames(4);
            Check("input: Esc at the window's top page closes it and the World page shows", KitProbe.Window(null) == null && Shown047(wc), KitProbe.OpenWindows);
            yield return Frames(3);
            if (!ClickedByHand047("input (after Esc): the World page takes input")) WorldPageTakesInput047(wc, "after Esc");

            // Again, closed with its Close button (a click), then with a pad's B.
            KitProbe.PressHostSetupButton();
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(3);
            KitProbe.ClickClose(null); yield return Frames(4);
            Check("input: the Close button closes the window", KitProbe.Window(null) == null && Shown047(wc), KitProbe.OpenWindows);
            KitProbe.PressHostSetupButton();
            yield return WaitFor(() => KitProbe.Window(null) != null, 5f);
            yield return Frames(3);
            KitProbe.FeedPad(null, "B"); yield return Frames(4);
            Check("input: a pad's B closes the window", KitProbe.Window(null) == null && Shown047(wc), KitProbe.OpenWindows);
            yield return Frames(3);
            if (!ClickedByHand047("input (after B): the World page takes input")) WorldPageTakesInput047(wc, "after B");

            // Back to the main page, the Mods window again, Play and Back once more.
            if (!mm || !wc) { Skip("input: the rest of the section", "the main menu went away (a game started)"); yield break; }
            yield return BackToMainPage047(mm, wc);
            if (!mm) { Skip("input: the rest of the section", "the main menu went away (a game started)"); yield break; }
            yield return OpenFromMainMenu(mm, mods);
            yield return Press(mods, "Discard Button");
            yield return WaitFor(() => !WinOpen(mods), 3f);
            if (!mm || !wc) { Skip("input: the rest of the section", "the main menu went away (a game started)"); yield break; }
            mm.OnPlayButtonClicked();
            yield return WaitFor(() => !wc || Shown047(wc), 8f);
            yield return Wait(2f);
            if (!mm || !wc) { Skip("input: the rest of the section", "the main menu went away (a game started)"); yield break; }
            yield return BackToMainPage047(mm, wc);
            yield return Frames(10);
            if (!mm) { Skip("input: the checks after the windows", "the main menu went away (a game started)"); yield break; }

            Info("input after the windows: " + InputSummary047());
            string capture = KitProbe.InputCapture;
            Check("input: nothing of the toolkit's holds input after the windows closed (keyboard hold, kit keys, fields, windows, mutes)", capture.Length == 0, capture);
            bool kb = ReInput.isReady && ReInput.controllers.Keyboard != null && ReInput.controllers.Keyboard.enabled;
            bool ms = ReInput.isReady && ReInput.controllers.Mouse != null && ReInput.controllers.Mouse.enabled;
            Check("input: Rewired's keyboard and mouse are on", kb && ms, $"keyboard {kb}, mouse {ms}");
            Check("input: the cursor is as it was before the windows", Cursor.visible == vis0 && Cursor.lockState == lock0,
                $"now visible {Cursor.visible} {Cursor.lockState}, before {vis0} {lock0}");
            var ces = UnitySingleton<ConstantEventSystem>.GetRawInstance();
            int locks = -1;
            try { locks = ces ? CesLockCount047(ces) : -1; } catch { }
            CheckMenu("input: the game's main-menu event system has no input lock", locks == 0, locks.ToString());
            var es = EventSystem.current;
            Check("input: the current event system is the game's, enabled", es && ces && es.gameObject == ces.gameObject && es.isActiveAndEnabled, es ? es.name : "none");
            Check("input: no kit window's objects are left", !UnityEngine.Object.FindObjectsOfType<Canvas>(true).Any(c => c && c.name.StartsWith("Kit window:")),
                string.Join(", ", UnityEngine.Object.FindObjectsOfType<Canvas>(true).Where(c => c && c.name.StartsWith("Kit window:")).Select(c => c.name)));
            var play = mm.GetComponentsInChildren<Button>(false).FirstOrDefault(b => Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i => b.onClick.GetPersistentMethodName(i) == "OnPlayButtonClicked"));
            if (!ClickedByHand047("input: the main page shows and takes input"))
                Check("input: the main page shows and takes input (no group muted)", Shown047(mm) && Group047(mm.gameObject) == "", Group047(mm.gameObject));
            if (ClickedByHand047("input: a click on the main page's Play reaches it")) { }
            else if (play) ClickReaches047(play, "the main page's Play");
            else Info("input: the main page's Play button wasn't found; the click check is skipped");

            // The hands-on watcher's reads (it only runs with Auto off): all of them, and the F12 dump, once.
            var state = new List<KeyValuePair<string, string>>();
            InputStateFast047(state);
            InputStateSlow047(state);
            var failed = state.Where(kv => kv.Value.StartsWith("read failed")).Select(kv => kv.Key + ": " + kv.Value).ToList();
            bool dumped = true;
            try { Dump047(state); } catch (Exception e) { dumped = false; failed.Add("dump: " + e.Message); }
            Check("input: the hands-on watcher reads everything and dumps it (F12)", failed.Count == 0 && dumped && state.Count >= 10, string.Join(" | ", failed));
        }

        /// <summary>
        /// On screen: the object and its parents are active. The game's IsShowing is only the object's own flag, and the main
        /// menu's pages sit under canvases its camera animator shows and hides (MainMenuAnimationStateMachine).
        /// </summary>
        internal static bool Shown047(UIElement e) => e && e.gameObject.activeInHierarchy;

        /// <summary>
        /// The main page as a player gets there: the World page's Back (MainMenuCamera.GoToMain; the game's animator then shows
        /// the main page and hides the World page). If a section showed a page by hand while the camera was already on the main
        /// page, Back moves nothing, and the pages are swapped by hand instead (logged).
        /// </summary>
        internal static IEnumerator BackToMainPage047(UIMainMenu mm, UIMainMenuWorldCanvas wc)
        {
            bool Done() => !mm || (Shown047(mm) && !Shown047(wc));
            if (!mm || Done()) yield break;
            if (wc) wc.OnBackButtonClicked();
            yield return WaitFor(Done, 8f);
            if (!Done())
            {
                Info($"main page: the World page's Back didn't bring it (main {Shown047(mm)}, world {Shown047(wc)}); swapping the pages by hand");
                if (wc) wc.Hide();
                var canvas = UnityEngine.Object.FindObjectsOfType<UIMainMenuCanvas>(true).FirstOrDefault(c => c);
                if (canvas) canvas.Show();
                if (mm) mm.Show();
                yield return WaitFor(Done, 3f);
            }
            yield return Wait(1f);   // the fades
        }

        /// <summary>After a window closed: the World page shows with input, its cursor on an active button, and a click on it reaches it.</summary>
        private static void WorldPageTakesInput047(UIMainMenuWorldCanvas wc, string when)
        {
            Check($"input ({when}): the World page takes input (no group muted)", Shown047(wc) && Group047(wc.gameObject) == "", Group047(wc.gameObject));
            var ces = UnitySingleton<ConstantEventSystem>.GetRawInstance();
            var sel = ces ? ces.GetSelected() : null;
            Check($"input ({when}): the main menu's cursor is on an active button of the World page", sel && sel.activeInHierarchy && sel.transform.IsChildOf(wc.transform), Path047(sel));
            var target = sel ? sel.GetComponent<Button>() : null;
            if (target) ClickReaches047(target, $"the World page's selected button ({when})");
        }

        /// <summary>A click at the centre of <paramref name="b"/> would reach it: it's the top raycast hit there.</summary>
        private static void ClickReaches047(Selectable b, string what)
        {
            var rt = (RectTransform)b.transform;
            var corners = StGame.Corners(rt);
            var canvas = b.GetComponentInParent<Canvas>();
            var root = canvas ? canvas.rootCanvas : null;
            Camera cam = root && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
            var point = RectTransformUtility.WorldToScreenPoint(cam, (corners[0] + corners[2]) / 2f);
            var hits = Raycast047(point);
            var top = hits != null && hits.Count > 0 ? hits[0].gameObject : null;
            CheckMenu($"input: a click on {what} reaches it (nothing over it)", top && top.transform.IsChildOf(b.transform), $"at {point}: {Hits047(point, 4)}");
        }

        private static string InputSummary047()
        {
            var s = new List<KeyValuePair<string, string>>();
            InputStateFast047(s);
            return string.Join(" | ", s.Select(kv => kv.Key + ": " + kv.Value));
        }
    }
}
