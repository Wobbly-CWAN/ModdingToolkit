using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ModdingToolkit
{
    /// <summary>
    /// The test seam for kit windows (ModdingToolkit.Testing's KitProbe): the top window of a player (null: the main menu's),
    /// its rows as drawn, and presses, moves, Back, tabs, typing and sliding through the same objects a player's input
    /// reaches. Also the custom-game window's button and its slot-picker callback. Main thread.
    /// </summary>
    internal static class KitWindowProbe
    {
        internal static KitWindowView Top(ModPlayer p)
        {
            var pc = p?.GameController as PlayerController;
            if (p != null && !pc) return null;
            var v = KitWindows.Top(pc);
            return v != null && v.Window.Active ? v : null;
        }

        internal static bool Has(ModPlayer p) => Top(p) != null;

        internal static ModWindow Window(ModPlayer p) => Top(p)?.Window;

        internal static List<KitProbeInfo> Rows(ModPlayer p)
        {
            var list = new List<KitProbeInfo>();
            var w = Top(p);
            if (w == null) return list;
            foreach (var line in w.InfoLines)
                list.Add(new KitProbeInfo { Index = list.Count, Kind = "info", Label = GameFont.Clean(line), Value = "", Enabled = true });
            var selected = w.Selected;
            foreach (var v in w.AllViews())
            {
                var info = MenuCanvases.RowInfo(v, selected, list.Count);
                if (info == null) continue;
                list.Add(info);
                // The colour wheel's two buttons, each as a row of its own.
                if (v is CustomRowView && v.Spec.CustomState is KitColourWheel wheel)
                    foreach (var label in new[] { wheel.UseText, wheel.BackText })
                        list.Add(new KitProbeInfo { Index = list.Count, Kind = "button", Label = GameFont.Clean(label), Value = "", Enabled = v.Spec.Enabled, Greyed = !v.Spec.Enabled });
                // The buttons beside a swatch grid, each as a row of its own.
                if (v is CustomRowView && v.Spec.CustomState is KitSwatches s)
                    foreach (var tile in s.Tiles)
                        if (tile.Root) list.Add(TileInfo(tile, selected, list.Count));
            }
            // The footer's main action (the custom game's Start), after the rows, as the Tab menu's Back is.
            var fb = w.FooterButton;
            if (fb && fb.gameObject.activeInHierarchy)
                list.Add(new KitProbeInfo
                {
                    Index = list.Count, Kind = "footer", Label = GameFont.Clean(w.FooterLabel ?? ""), Value = "", Enabled = w.FooterEnabled, Greyed = !w.FooterEnabled,
                    Focused = selected && selected == fb.gameObject, Object = fb.gameObject,
                });
            return list;
        }

        private static KitRowView Named(KitWindowView w, string label) => w.ViewLabelled(label);

        private static KitProbeInfo TileInfo(KitSwatches.Tile tile, GameObject selected, int index)
        {
            var text = tile.Text;
            float room = text.rectTransform.rect.width;
            float line = text.GetPreferredValues("A", room, 0f).y;
            bool wordFits = true;
            foreach (var word in tile.Label.Split(' ')) if (text.GetPreferredValues(word).x > room + 0.5f) wordFits = false;
            return new KitProbeInfo
            {
                Index = index, Kind = "tile", Label = GameFont.Clean(tile.Label), Value = "", Enabled = tile.Button && tile.Button.IsInteractable(),
                Focused = selected && selected == tile.Root.gameObject, HasIcon = tile.Icon.enabled, Object = tile.Root.gameObject,
                LabelWidth = text.GetPreferredValues(tile.Label).x, LabelRoom = room,
                // On two lines at most, no word wider than the room.
                LabelFits = wordFits && text.GetPreferredValues(tile.Label, room, 0f).y <= line * 2.5f,
            };
        }

        private static KitSwatches.Tile FindTile(KitWindowView w, string label)
        {
            string wanted = GameFont.Clean(label ?? "");
            foreach (var v in w.AllViews())
                if (v is CustomRowView && v.Spec?.CustomState is KitSwatches s)
                    foreach (var tile in s.Tiles)
                        if (tile.Root && GameFont.Clean(tile.Label) == wanted) return tile;
            return null;
        }

        /// <summary>The row or tile labelled so lies wholly inside the view of the rows (1 unit of slack).</summary>
        internal static bool InView(ModPlayer p, string label)
        {
            var w = Top(p);
            var view = w?.RowsScroll ? w.RowsScroll.viewport : null;
            if (!view) return false;
            string wanted = GameFont.Clean(label ?? "");
            foreach (var row in Rows(p))
            {
                if (row.Label != wanted || !(row.Object is GameObject go)) continue;
                var rt = ModInterop.As<RectTransform>(go.transform);
                if (rt == null) return false;
                var corners = new Vector3[4];
                GameArrays.WorldCorners(rt, corners);
                var r = view.rect;
                foreach (var corner in corners)
                {
                    var at = view.InverseTransformPoint(corner);
                    if (at.x < r.xMin - 1f || at.x > r.xMax + 1f || at.y < r.yMin - 1f || at.y > r.yMax + 1f) return false;
                }
                return true;
            }
            return false;
        }

        /// <summary>The kit UI the test seam reads for <paramref name="p"/>: their top window, else their open Tab menu (null player: the main menu's window).</summary>
        internal static KitHost Host(ModPlayer p)
        {
            var w = Top(p);
            if (w != null) return w;
            var pc = p?.GameController as PlayerController;
            return pc ? MenuCanvases.OpenKitOf(pc) : null;
        }

        /// <summary>The page's list or grid number <paramref name="index"/> (0: the first) as drawn: "total shown drawn recycles columns query", or null.</summary>
        internal static ListBodyView Body(ModPlayer p, int index)
        {
            var h = Host(p);
            if (h == null) return null;
            int k = 0;
            foreach (var b in h.Bodies()) if (k++ == index) return b;
            return null;
        }

        internal static bool Act(ModPlayer p, string action, string label, int dir)
        {
            var w = Top(p);
            if (w == null) return false;
            switch (action)
            {
                case "back": w.Escape(); return true;
                case "tab": w.SwitchTab(dir); return true;
                case "pointer":
                    w.FedPointerAt = dir < 0 ? (int?)null : dir;
                    w.FedHover = dir < 0 || label == null ? null : Named(w, label);
                    w.Hovered = w.FedHover;
                    return dir < 0 || label == null || w.FedHover != null;
                case "clicktab":
                    if (dir < 0 || dir >= w.TabButtons.Count || !w.TabButtons[dir]) return false;
                    w.TabButtons[dir].onClick.Invoke();
                    return true;
                case "close":
                    if (!w.CloseButton) return false;
                    w.CloseButton.onClick.Invoke();
                    return true;
                case "clicktabkey":
                {
                    var b = w.TabKeyButton(dir);
                    if (!b || !b.gameObject.activeInHierarchy) return false;
                    b.onClick.Invoke();
                    return true;
                }
                case "answer":
                {
                    var b = dir > 0 ? w.ConfirmYes : w.ConfirmCancel;
                    if (!b) return false;
                    b.onClick.Invoke();
                    return true;
                }
                case "confirmfocus":
                {
                    var b = dir > 0 ? w.ConfirmYes : w.ConfirmCancel;
                    if (!b) return false;
                    w.Select(b.gameObject);
                    return w.Selected == b.gameObject;
                }
            }
            var view = Named(w, label);
            if (view == null && w.FooterButton && w.FooterLabel != null && GameFont.Clean(w.FooterLabel) == GameFont.Clean(label ?? ""))
            {
                // The footer's action: a press is a click on it, a focus puts the cursor there.
                if (action == "press") { w.FooterButton.onClick.Invoke(); return true; }
                if (action == "focus") { w.Select(w.FooterButton.gameObject); return w.Selected == w.FooterButton.gameObject; }
                return false;
            }
            if (view == null && action == "press" && w.Wheel != null)
            {
                string wanted = GameFont.Clean(label ?? "");
                if (wanted == GameFont.Clean(w.Wheel.UseText)) { w.Wheel.Leave(true); return true; }
                if (wanted == GameFont.Clean(w.Wheel.BackText)) { w.Wheel.Leave(false); return true; }
            }
            if (view == null)
            {
                var tile = FindTile(w, label);
                if (tile == null) return false;
                if (action == "press") { tile.Button.onClick.Invoke(); return true; }
                if (action == "focus") { w.Select(tile.Root.gameObject); return w.Selected == tile.Root.gameObject; }
                return false;
            }
            switch (action)
            {
                case "press": MenuCanvases.PressView(w, view); return true;
                case "focus":
                    if (!view.Sel) return false;
                    w.Select(view.Go);
                    return w.Selected == view.Go;
                case "move":
                    if (view is SliderRowView) { w.Move(view, dir); return true; }
                    if (view is ArrowRowView)
                    {
                        var e = new AxisEventData(EventSystem.current) { moveDir = dir < 0 ? MoveDirection.Left : MoveDirection.Right, moveVector = new Vector2(dir < 0 ? -1f : 1f, 0f) };
                        var moves = new List<IUIMove>();
                        moves.AddRange(GameList.InParent<IUIMove>(view.Go, false));
                        foreach (var m in moves) m.OnUIMove(e);
                        return true;
                    }
                    w.Move(view, dir);
                    return true;
            }
            return false;
        }

        /// <summary>Types <paramref name="text"/> into the input row labelled <paramref name="label"/> and presses Enter: null when kept, else why not.</summary>
        internal static string Type(ModPlayer p, string label, string text)
        {
            var w = Top(p);
            if (w == null) return "no window";
            if (!(Named(w, label) is InputRowView iv)) return "no input row '" + label + "'";
            return KitField.TypeForTest(w, iv, text);
        }

        /// <summary>The on-screen keyboard's answer for the input row labelled <paramref name="label"/>, as the game gives it.</summary>
        internal static string PadType(ModPlayer p, string label, string text)
        {
            var w = Top(p);
            if (w == null) return "no window";
            if (!(Named(w, label) is InputRowView iv)) return "no input row '" + label + "'";
            return KitField.PadTextForTest(w, iv, text);
        }

        /// <summary>Keys for this frame: <paramref name="typed"/> as typed text, <paramref name="keys"/> as pressed.</summary>
        internal static void FeedKeys(string typed, KeyCode[] keys) => KitInput.Feed(typed, keys);

        /// <summary>A pad button for this frame ("B", "LB", "RB"), on <paramref name="p"/>'s pad (null: the main menu's).</summary>
        internal static void FeedPad(ModPlayer p, string button) => KitInput.FeedPad(p?.GameController as PlayerController, button);

        private static KitSwatches SwatchRow(ModPlayer p, string key)
        {
            var w = Top(p);
            if (w == null) return null;
            foreach (var v in w.Views)
                if (v is CustomRowView cv && v.Spec?.CustomState is KitSwatches s && v.Spec.Label == key) return s;
            return null;
        }

        internal static bool Swatch(ModPlayer p, string key, int index, bool press)
        {
            var row = SwatchRow(p, key);
            if (row == null) return false;
            KitInput.FeedHover(p?.GameController as PlayerController, key, index);
            return !press || row.Press(index);
        }

        internal static void Wheel(ModPlayer p, Vector2 stick, float light) => KitInput.FeedWheel(p?.GameController as PlayerController, stick, light);

        internal static Color32? WheelColor(ModPlayer p)
        {
            var w = Top(p)?.Wheel;
            return w != null ? w.Now : (Color32?)null;
        }

        internal static bool WheelClick(ModPlayer p, string part, float x, float y) => Top(p)?.Wheel?.Click(part, x, y) ?? false;

        internal static string WheelState(ModPlayer p) => Top(p)?.Wheel?.Describe();

        /// <summary>The input row's field is open for typing.</summary>
        internal static bool FieldOpen(string label) => KitField.EditingSpec != null && KitField.EditingSpec.Label == label;

        /// <summary>Drags the slider labelled <paramref name="label"/> to <paramref name="value"/>, as a mouse would; it commits once let go (two frames later).</summary>
        internal static bool Slide(ModPlayer p, string label, float value)
        {
            var w = Top(p);
            if (w == null || !(Named(w, label) is SliderRowView sv)) return false;
            sv.Drag(value);
            return true;
        }

        internal static string Text(ModPlayer p, string what)
        {
            var w = Top(p);
            if (w == null) return null;
            switch (what)
            {
                case "title": return w.Window.Title;
                case "page": return w.PageTitle;
                case "tab": return w.TabIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case "depth": return w.Depth.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case "help": return w.HelpText;
                case "hints": return w.HintsText;
                case "hintsfit": return w.HintsFit ? "true" : "false";
                case "ontop": return KitStack.OnTop(w) ? "true" : "false";
                case "narrow": return w.Narrow ? "true" : "false";
                case "frame":
                {
                    var r = w.FrameOnScreen();
                    return $"{r.xMin:0} {r.yMin:0} {r.width:0} {r.height:0}";
                }
                case "editing": return KitField.Editing ? "true" : "false";
                case "tabkeys": return w.TabKeysText;
                case "canvases": return w.CanvasesText();
                case "confirmbox": return w.ConfirmBox;
                case "confirmart": return w.AskArtName;
                case "infoheight": return KitHost.InfoText(w.InfoRoot, w);
                case "infogap": return KitHost.InfoGapText(w.InfoRoot, w);
                case "band": return w.BandShown.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                case "strip": return w.StripFolded;
                case "hud": return w.HudOnScreen();
                case "hudinset": return w.HudInset.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                case "confirm": return w.ConfirmText;
                case "confirmfocus":
                {
                    var sel = w.Selected;
                    return !w.ConfirmOpen ? null : sel && w.ConfirmYes && sel == w.ConfirmYes.gameObject ? "yes" : sel && w.ConfirmCancel && sel == w.ConfirmCancel.gameObject ? "cancel" : "other";
                }
                case "bar":
                {
                    var b = w.TabBar;
                    return b && b.gameObject.activeInHierarchy ? "shown" : "hidden";
                }
                case "closelabel": if (w.Extra != null) return "x"; { var t = w.CloseButton ? w.CloseButton.GetComponentInChildren<TMPro.TMP_Text>(true) : null; return t ? t.text : null; }
                case "titlecentre": return w.TitleTextCentre().ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                case "pagetop":
                {
                    // The rows' scroll view's top and the frame's top on screen, in pixels (the strip's height shows between them).
                    var r = w.RowsTopOnScreen();
                    return r.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            if (what.StartsWith("rect:", System.StringComparison.Ordinal))
            {
                if (w.FooterButton && w.FooterLabel == what.Substring(5)) { var fr = KitHost.OnScreen((RectTransform)w.FooterButton.transform); return $"{fr.xMin:0} {fr.yMin:0} {fr.width:0} {fr.height:0}"; }
                if (what == "rect:#close" && w.CloseButton) { var cr = KitHost.OnScreen((RectTransform)w.CloseButton.transform); return $"{cr.xMin:0} {cr.yMin:0} {cr.width:0} {cr.height:0}"; }
                if (what == "rect:#title" && w.TitleRect) { var tr = KitHost.OnScreen(w.TitleRect); return $"{tr.xMin:0} {tr.yMin:0} {tr.width:0} {tr.height:0}"; }
                var v = w.ViewLabelled(what.Substring(5));
                if (v == null || !v.Root) return null;
                var r = KitHost.OnScreen(v.Root);
                return $"{r.xMin:0} {r.yMin:0} {r.width:0} {r.height:0}";
            }
            return null;
        }

        /// <summary>The block of the custom row keyed <paramref name="key"/> in the player's top window, or null.</summary>
        internal static RectTransform CustomBlock(ModPlayer p, string key)
        {
            var w = Top(p);
            if (w == null) return null;
            foreach (var v in w.Views)
                if (v is CustomRowView cv && v.Spec != null && v.Spec.CustomKey == key && v.Root && v.Root.gameObject.activeSelf) return cv.Block;
            return null;
        }

        internal static void ForcePad(bool? on) => KitInput.ForcedPad = on;

        internal static GameObject Selected(ModPlayer p) => Top(p)?.Selected;

        internal static int CanvasesStripped => CustomRowView.StrippedCount;

        /// <summary>
        /// Everything of the toolkit's that takes or holds mouse and keyboard input now, "; "-separated: the keyboard hold, the
        /// kit's keys, a kit field, ModNotify's input line, the console, the Mods window, open kit windows, the window the keys
        /// drive, muted Tab menus. "" when nothing does.
        /// </summary>
        internal static string InputCapture()
        {
            var parts = new List<string>();
            string hold = KeyboardHold.Describe();
            if (hold.Length > 0) parts.Add(hold);
            if (KitKeys.Holding) parts.Add("kit keys hold the keyboard");
            if (KitField.Editing)
            {
                var host = KitField.EditingHost as KitWindowView;
                parts.Add($"kit field '{KitField.EditingSpec?.Label}' typing ({(KitField.Typing ? "keys" : "on-screen keyboard")}) in {(host != null ? "window '" + host.Window.Title + "'" : "the Tab menu")}");
            }
            if (NotifyInput.IsOpen) parts.Add("ModNotify input line open");
            if (ConsoleFeature.InputCaptured) parts.Add("console window open");
            if (SettingsFeature.WindowShowing) parts.Add("Mods window open");
            string windows = OpenWindows();
            if (windows.Length > 0) parts.Add("kit windows: " + windows);
            var keys = KitWindows.KeysHost as KitWindowView;
            if (keys != null) parts.Add($"keys drive window '{keys.Window.Title}'");
            if (KitWindowView.MuteCount > 0) parts.Add($"{KitWindowView.MuteCount} Tab menu(s) muted");
            return string.Join("; ", parts);
        }

        /// <summary>The open kit windows, bottom to top: "title [main menu|player N, objects gone, asking]", ", "-separated; "" when none.</summary>
        internal static string OpenWindows()
        {
            var parts = new List<string>();
            foreach (var w in KitWindows.Open)
            {
                var v = w.View;
                string where = v == null ? "no view" : v.MainMenu ? "main menu" : "player " + (v.Pc ? v.Pc.GetLocalPlayerid() + 1 : 0);
                string state = v == null ? "" : (v.Destroyed ? ", objects gone" : !v.Alive ? ", hidden" : "") + (v.ConfirmOpen ? ", asking" : "");
                parts.Add($"{w.Title} [{where}{(w.Active ? "" : ", ended")}{state}]");
            }
            return string.Join(", ", parts);
        }

        // ---- the custom game window ----

        internal static bool HostButtonShown => HostSetupFeature.Available && HostSetupGame.ButtonObject;

        internal static bool PressHostButton()
        {
            var b = HostSetupGame.ButtonObject;
            if (!b) return false;
            b.onClick.Invoke();
            return true;
        }

        internal static int PickerCalls => HostSetupGame.PickerCalls;

        /// <summary>Runs the slot picker's callback as after a pick, without hosting: BeforeHost, then Current. True when no one cancelled.</summary>
        internal static bool SlotChosenNoPlay()
        {
            HostSetupGame.TestNoPlay = true;
            try { HostSetupGame.OnSlotChosen(); }
            finally { HostSetupGame.TestNoPlay = false; }
            return HostSetupFeature.Current != null;
        }
    }
}
