using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit.Testing
{
    /// <summary>
    /// Reads and drives a local player's open Tab menu (the mods menu) the way a player would: the rows as drawn, and
    /// presses, left/right and Back through the same objects the pad, the keys and the mouse reach. Tests use it instead
    /// of reading the game's menu buttons, which kit pages don't make. Every call is for an open menu: open it with
    /// ModMenu.Open and wait for the open animation (about 0.3 s) first. Main thread.
    /// </summary>
    public static partial class KitProbe
    {
        /// <summary>
        /// The page on screen, top to bottom: one "info" entry per text-area line (Info, and Text lines before the first row),
        /// then the rows (kinds: header, note, separator, textview, button, submenu, gamepage, toggle, choice, stepper, root),
        /// then "back". Empty while the menu is closed or shows one of the game's own menus.
        /// </summary>
        public static IReadOnlyList<KitProbeRow> Rows(ModPlayer player)
        {
            var list = new List<KitProbeRow>();
            foreach (var r in InWindow(player) ? KitWindowProbe.Rows(player) : MenuFeature.ProbeRows(player))
                list.Add(new KitProbeRow
                {
                    Index = r.Index, Kind = r.Kind, Label = r.Label ?? "", Value = r.Value ?? "", Help = r.Help, Badge = r.Badge,
                    Enabled = r.Enabled, Focused = r.Focused, Checked = r.Checked, Greyed = r.Greyed, HasIcon = r.HasIcon,
                    LabelLeft = r.LabelLeft, IconLeft = r.IconLeft, LabelFits = r.LabelFits, LabelWidth = r.LabelWidth, LabelRoom = r.LabelRoom, BadgeColor = r.BadgeColor, Object = r.Object as GameObject,
                });
            return list;
        }

        /// <summary>The labels of <see cref="Rows"/>, for checks that only read text.</summary>
        public static List<string> Labels(ModPlayer player)
        {
            var list = new List<string>();
            foreach (var r in Rows(player)) list.Add(r.Label);
            return list;
        }

        /// <summary>Goes to the root list and presses the entry titled <paramref name="title"/>. False when the menu isn't open or has no such entry.</summary>
        public static bool OpenEntry(ModPlayer player, string title) => MenuFeature.Probe(player, "open", title, 0);

        /// <summary>Presses the first row labelled <paramref name="label"/> (pad A, Enter or a click: the same path). False when there's none.</summary>
        public static bool Press(ModPlayer player, string label) => InWindow(player) ? KitWindowProbe.Act(player, "press", label, 0) : MenuFeature.Probe(player, "press", label, 0);

        /// <summary>Left (<paramref name="dir"/> &lt; 0) or right on the first row labelled <paramref name="label"/>, as the pad's stick sends it.</summary>
        public static bool Move(ModPlayer player, string label, int dir) => InWindow(player) ? KitWindowProbe.Act(player, "move", label, dir) : MenuFeature.Probe(player, "move", label, dir);

        /// <summary>The Back button: up a page, or closes the menu at the root. In a window: B, back a page or closed at a tab's top page.</summary>
        public static bool Back(ModPlayer player) => InWindow(player) ? KitWindowProbe.Act(player, "back", null, 0) : MenuFeature.Probe(player, "back", null, 0);

        /// <summary>Puts the cursor on the first row labelled <paramref name="label"/>. False when there's none or it can't take the cursor.</summary>
        public static bool Focus(ModPlayer player, string label) => InWindow(player) ? KitWindowProbe.Act(player, "focus", label, 0) : MenuFeature.Probe(player, "focus", label, 0);

        /// <summary>
        /// The mouse pointer of the player's top window, made up: over the row or cell labelled <paramref name="label"/> (null:
        /// over nothing), at the place <paramref name="at"/>. It rests there, whatever the real mouse does, until fed again;
        /// another <paramref name="at"/> is a move. A negative one gives the real mouse back. False without a window or that row.
        /// </summary>
        public static bool FeedPointer(ModPlayer player, string label, int at) => InWindow(player) && KitWindowProbe.Act(player, "pointer", label, at);

        /// <summary>LB (<paramref name="dir"/> &lt; 0) or RB on the player's top window (0.4.7). The Tab menu has no tabs: false there.</summary>
        public static bool SwitchTab(ModPlayer player, int dir) => InWindow(player) && KitWindowProbe.Act(player, "tab", null, dir);

        /// <summary>The page's title as shown, or null when the menu isn't showing a kit page.</summary>
        public static string Title(ModPlayer player) => InWindow(player) ? KitWindowProbe.Text(player, "page") : MenuFeature.ProbeText(player, "title");

        /// <summary>The help line under the rows (the hovered or selected row's help), or null.</summary>
        public static string Help(ModPlayer player) => InWindow(player) ? KitWindowProbe.Text(player, "help") : MenuFeature.ProbeText(player, "help");

        /// <summary>The hints line at the bottom, or null.</summary>
        public static string Hints(ModPlayer player) => InWindow(player) ? KitWindowProbe.Text(player, "hints") : MenuFeature.ProbeText(player, "hints");

        /// <summary>True when the hints line shows whole in its band (no ellipsis).</summary>
        public static bool HintsFit(ModPlayer player) => (InWindow(player) ? KitWindowProbe.Text(player, "hintsfit") : MenuFeature.ProbeText(player, "hintsfit")) == "true";

        /// <summary>
        /// The gap between the text area and the first row as drawn, in the menu's units, and that row's kind ("header" measures
        /// to its letters' top): e.g. "33 button". "-1" when the page has no text area.
        /// </summary>
        public static string InfoGap(ModPlayer player) => InWindow(player) ? KitWindowProbe.Text(player, "infogap") : MenuFeature.ProbeText(player, "infogap");

        /// <summary>True when nothing (a prompt, the pause menu, the Mods window, typing) is over the player's open menu.</summary>
        public static bool OnTop(ModPlayer player) => (InWindow(player) ? KitWindowProbe.Text(player, "ontop") : MenuFeature.ProbeText(player, "ontop")) == "true";

        /// <summary>The toggle value strings the menu shows: On (the game's localized "On") and Off.</summary>
        public static string On => MenuFeature.ProbeText(null, "on");
        public static string Off => MenuFeature.ProbeText(null, "off");

        /// <summary>The title of the page showing, a kit page or one of the game's own (null when the menu is shut).</summary>
        public static string Page(ModPlayer player) => MenuFeature.ProbeText(player, "page");

        /// <summary>
        /// Esc as the menu reads it while it holds the keyboard: Back, on kit pages and the game's own pages. False when the
        /// menu isn't holding the keyboard (a real Esc would then reach the game).
        /// </summary>
        public static bool KeyEscape(ModPlayer player) => MenuFeature.Probe(player, "key", "escape", 0);

        /// <summary>The Sandbox key (Tab) as the menu reads it while it holds the keyboard: closes the menu.</summary>
        public static bool KeyClose(ModPlayer player) => MenuFeature.Probe(player, "key", "close", 0);

        /// <summary>True while the menu holds Rewired's keyboard (its keys are read by the menu, not the game).</summary>
        public static bool KeyboardHeld => MenuFeature.ProbeText(null, "held") == "true";

        // ================================================================== kit windows (0.4.7)
        // While a player has a window open, the calls above read and drive their top window instead of the Tab menu. Pass a
        // null player for the main menu's window (the custom game window).

        private static bool InWindow(ModPlayer player) => KitWindowProbe.Has(player);

        /// <summary>
        /// The direct-IP console commands (toolkit 0.4.9): "off" why they refuse here (empty when they work), "lite" true while
        /// the transport is direct IP, "busy" the command running (empty when none), "autorevert" true while the toolkit will
        /// switch back to Steam lobbies on the main menu, "swap" the last switch's summary, "settled" why the transport can't be switched now (empty when it can), "state" the transport now (its type,
        /// prefab and event-subscriber counts, whether WobblyNetworkManager and GameInstance hold it, how many exist).
        /// </summary>
        public static string DirectIp(string what)
        {
            switch (what)
            {
                case "off": return DirectIpFeature.Off ?? "";
                case "lite": case "direct": return DirectIpFeature.IsDirect() ? "true" : "false";   // "lite": its name before 0.5.0
                case "busy": return DirectIpFeature.BusyWith ?? "";
                case "autorevert": return DirectIpFeature.AutoRevert ? "true" : "false";
                case "swap": return DirectIpFeature.LastSwap ?? "";
                case "settled": try { return DirectIpGame.Settled() ?? ""; } catch (System.Exception e) { return e.GetType().Name + ": " + e.Message; }
                case "state": try { return DirectIpGame.Fingerprint(); } catch (System.Exception e) { return e.GetType().Name + ": " + e.Message; }
                default: return "unknown: " + what;
            }
        }

        /// <summary>
        /// The toolkit's network manager: "off" (why it isn't the game's manager, "" when it is), "mode" (Native or
        /// Direct), "state" (key=value words: type, mode, connected, server, offline, objects and its counters).
        /// </summary>
        public static string NetProxy(string what)
        {
            switch (what)
            {
                case "off": return TransportProxy.Off ?? "";
                case "mode": return TransportProxy.Current.ToString();
                case "state": return TransportProxy.Describe();
                default: return "unknown: " + what;
            }
        }

        /// <summary>Does what the Steam invite's join does to the toolkit's network manager (back to Steam lobbies, at once on the
        /// menu or after the direct-IP game ends). Null when done, else why not.</summary>
        public static string NetProxyInvite() => TransportProxy.InviteForTest();

        /// <summary>True when the Steam invite's join carries the toolkit's network-manager prefix.</summary>
        public static bool NetProxyInvitePatched => TransportProxy.InvitePatched();

        /// <summary>Switches the toolkit's network manager to direct IP (true) or Steam lobbies. Null when done, else why not.</summary>
        public static string NetProxyDirect(bool direct)
            => TransportProxy.SetMode(direct ? TransportProxy.Mode.Direct : TransportProxy.Mode.Native, "by the self-test");

        /// <summary>How long connect waits for the host's answer (20 s); a test of the failure shortens it.</summary>
        public static float DirectIpConnectSeconds { get => DirectIpFeature.ConnectSeconds; set => DirectIpFeature.ConnectSeconds = value; }

        /// <summary>The player's top open window (null: the main menu's), or null.</summary>
        public static ModWindow Window(ModPlayer player) => KitWindowProbe.Window(player);

        /// <summary>The top window's tab showing (0-based), or -1.</summary>
        public static int Tab(ModPlayer player) => int.TryParse(KitWindowProbe.Text(player, "tab"), out int t) ? t : -1;

        /// <summary>How many pages deep the top window's tab is (1 at its top page), or 0.</summary>
        public static int Depth(ModPlayer player) => int.TryParse(KitWindowProbe.Text(player, "depth"), out int d) ? d : 0;

        /// <summary>Clicks tab <paramref name="index"/> on the top window's tab strip.</summary>
        public static bool ClickTab(ModPlayer player, int index) => KitWindowProbe.Act(player, "clicktab", null, index);

        /// <summary>Clicks the top window's Close button.</summary>
        public static bool ClickClose(ModPlayer player) => KitWindowProbe.Act(player, "close", null, 0);

        /// <summary>
        /// Types <paramref name="text"/> into the top window's input row labelled <paramref name="label"/> and presses Enter, as
        /// a keyboard player would (the row's MaxLength and NumbersOnly apply). Null when the text was kept; else the row's
        /// Validate reason (the field closes again), or why it couldn't type.
        /// </summary>
        public static string Type(ModPlayer player, string label, string text) => KitWindowProbe.Type(player, label, text);

        /// <summary>
        /// Answers the top window's input row labelled <paramref name="label"/> as the game's on-screen keyboard would, with
        /// <paramref name="text"/> (the row's MaxLength and NumbersOnly apply to it too). Null when kept; else the Validate reason.
        /// </summary>
        public static string PadType(ModPlayer player, string label, string text) => KitWindowProbe.PadType(player, label, text);

        /// <summary>
        /// Feeds keys to the kit for this frame, read where the real keys are (an open input field, the menu's and windows' keys):
        /// <paramref name="typed"/> as typed text and <paramref name="keys"/> as pressed. Call it from a coroutine, before LateUpdate.
        /// </summary>
        public static void FeedKeys(string typed, params KeyCode[] keys) => KitWindowProbe.FeedKeys(typed, keys);

        /// <summary>True when the row or tile labelled <paramref name="label"/> in the player's top window lies wholly inside the view of the rows, so it shows without scrolling.</summary>
        public static bool InView(ModPlayer player, string label) => KitWindowProbe.InView(player, label);

        /// <summary>Feeds a pad button for this frame ("B", "LB", "RB", "Y": a list's search, "A" and "X": the colour wheel's and a cell's) on <paramref name="player"/>'s pad (null: the main menu's), read where the real pad is.</summary>
        public static void FeedPad(ModPlayer player, string button) => KitWindowProbe.FeedPad(player, button);

        /// <summary>
        /// The mouse comes to colour <paramref name="index"/> of the swatch row <paramref name="key"/> in the player's top window
        /// (-1: leaves them all), and clicks it with <paramref name="press"/>. It stays there until fed again or the real mouse
        /// moves. False without such a row or colour.
        /// </summary>
        public static bool Swatch(ModPlayer player, string key, int index, bool press) => KitWindowProbe.Swatch(player, key, index, press);

        /// <summary>
        /// The colour wheel of the player's top window gets this stick and light (1 the right trigger held, -1 the left) for this
        /// frame. Its A, B, LB and RB go through <see cref="FeedPad"/>.
        /// </summary>
        public static void Wheel(ModPlayer player, Vector2 stick, float light) => KitWindowProbe.Wheel(player, stick, light);

        /// <summary>The colour the wheel in the player's top window is on, or null without a wheel.</summary>
        public static Color32? WheelColor(ModPlayer player) => KitWindowProbe.WheelColor(player);

        /// <summary>
        /// A click on the colour wheel in the player's top window: "disc" (<paramref name="x"/> and <paramref name="y"/> from its
        /// middle, 1 the rim, y up), "bar" (<paramref name="x"/> the light, 0 to 1), "cell" (number <paramref name="x"/>), "use" or
        /// "back". False without a wheel or without that part.
        /// </summary>
        public static bool WheelClick(ModPlayer player, string part, float x = 0f, float y = 0f) => KitWindowProbe.WheelClick(player, part, x, y);

        /// <summary>The wheel's layout and its slowest redraw of the disc in a line ("disc=660 cells=8 ... ms=4.2"), or null without a wheel.</summary>
        public static string WheelState(ModPlayer player) => KitWindowProbe.WheelState(player);

        /// <summary>True while the input row labelled <paramref name="label"/> is open for typing.</summary>
        public static bool FieldOpen(string label) => KitWindowProbe.FieldOpen(label);

        /// <summary>Drags the top window's slider labelled <paramref name="label"/> to <paramref name="value"/>; it commits the snapped value once let go, a few frames later.</summary>
        public static bool Slide(ModPlayer player, string label, float value) => KitWindowProbe.Slide(player, label, value);

        /// <summary>True when the window's view is narrow enough that list columns show on the help line.</summary>
        public static bool Narrow(ModPlayer player) => KitWindowProbe.Text(player, "narrow") == "true";

        /// <summary>The top window's frame on screen in pixels: "x y width height", or null.</summary>
        public static string Frame(ModPlayer player) => KitWindowProbe.Text(player, "frame");

        /// <summary>The row <paramref name="label"/> of the top window on screen in pixels: "x y width height", or null (0.4.7).</summary>
        public static string RowRect(ModPlayer player, string label) => KitWindowProbe.Text(player, "rect:" + label);

        /// <summary>The top window's title letters' centre on screen, in pixels (x), or -1 without a window.</summary>
        public static float TitleCentre(ModPlayer player) => float.TryParse(KitWindowProbe.Text(player, "titlecentre"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : -1f;

        /// <summary>The top window's close button's label ("Close", or "Cancel" beside a footer action), or null.</summary>
        public static string CloseLabel(ModPlayer player) => KitWindowProbe.Text(player, "closelabel");

        /// <summary>How many times a pad's left/right on a kit row had its scroll put back (the game centres the row on every move).</summary>
        public static int MovesKept => KitHost.MovesKept;

        /// <summary>
        /// The page's list or grid number <paramref name="index"/> (0: the first) in the player's top kit UI (window, else
        /// Tab menu), as drawn (0.4.7): its items, how many its search shows, how many rows are drawn now, whether they
        /// recycle, and the search text. Null when there's no such list.
        /// </summary>
        public static KitProbeList List(ModPlayer player, int index = 0)
        {
            var b = KitWindowProbe.Body(player, index);
            return b == null ? null : new KitProbeList
            {
                Items = b.Total, Shown = b.ShownCount, Drawn = b.Drawn, Recycles = b.Recycles, Grid = b.IsGrid, Columns = b.Columns, Query = b.Query,
            };
        }

        // ================================================================== 0.4.7 phase B

        /// <summary>
        /// The text area above the rows as laid out: its height and the height its whole text wants, in the menu's units
        /// ("0 0" when the page has none). Tab menu or the top window.
        /// </summary>
        public static string InfoHeight(ModPlayer player) => InWindow(player) ? KitWindowProbe.Text(player, "infoheight") : MenuFeature.ProbeText(player, "infoheight");

        /// <summary>The bottom band's height (help line and hints line, or the hints line alone on a page without help), in the menu's units.</summary>
        public static float BandHeight(ModPlayer player) =>
            float.TryParse(InWindow(player) ? KitWindowProbe.Text(player, "band") : MenuFeature.ProbeText(player, "band"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : -1f;

        /// <summary>
        /// The keys beside the top window's tab strip as shown: "pad glyphs" (the pad's LB/RB glyphs), "pad LB RB" (caps, for a
        /// pad without glyphs), "keys Q E", or "" when there are none (a single tab).
        /// </summary>
        public static string TabKeys(ModPlayer player) => KitWindowProbe.Text(player, "tabkeys");

        /// <summary>Clicks the key left (<paramref name="dir"/> &lt; 0) or right of the top window's tab strip.</summary>
        public static bool ClickTabKey(ModPlayer player, int dir) => KitWindowProbe.Act(player, "clicktabkey", null, dir);

        /// <summary>"shown" or "hidden": the top window's tab strip.</summary>
        public static string TabStrip(ModPlayer player) => KitWindowProbe.Text(player, "bar");

        /// <summary>What a single-tab window folded of its tab strip (the page's top inset before and after), or "".</summary>
        public static string StripFolded(ModPlayer player) => KitWindowProbe.Text(player, "strip");

        /// <summary>The top of the top window's rows page on screen, in pixels from the bottom.</summary>
        public static float RowsTop(ModPlayer player) => float.TryParse(KitWindowProbe.Text(player, "pagetop"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : -1f;

        /// <summary>The player's money HUD on screen in pixels ("x y width height"), as the top window reads it; "" when it has none.</summary>
        public static string MoneyHud(ModPlayer player) => KitWindowProbe.Text(player, "hud");

        /// <summary>How far the top window's frame top came down to keep clear of the money HUD (window units), "0" when it didn't.</summary>
        public static string HudInset(ModPlayer player) => KitWindowProbe.Text(player, "hudinset");

        /// <summary>
        /// Every kit host reads "a pad is driving it" as <paramref name="on"/> (null: back to the players' real last controller),
        /// for the hints line and the tab keys.
        /// </summary>
        public static void ForcePad(bool? on) => KitWindowProbe.ForcePad(on);

        /// <summary>
        /// The screen's root canvases while the top window shows, "name|mode|order" each ("overlay", "camera" or "world"),
        /// "; "-separated; the window's own is marked " ours", other kit windows " kit", and the game's canvases that must
        /// show over a main-menu window (prompts, the on-screen keyboard, the save slot picker, the constant overlay, the loading screen) " over".
        /// </summary>
        public static string Canvases(ModPlayer player) => KitWindowProbe.Text(player, "canvases");

        /// <summary>The top window's confirm box and its frame, "w h of w h" in window units; null without a question.</summary>
        public static string ConfirmBox(ModPlayer player) => KitWindowProbe.Text(player, "confirmbox");

        /// <summary>The sprite the last confirm box was drawn with ("none": a plain panel).</summary>
        public static string ConfirmArt(ModPlayer player) => KitWindowProbe.Text(player, "confirmart");

        /// <summary>The text of the top window's own confirm question (the main menu's Yes / Cancel), or null when none is up.</summary>
        public static string Confirm(ModPlayer player) => KitWindowProbe.Text(player, "confirm");

        /// <summary>Clicks Yes (<paramref name="yes"/>) or Cancel on the top window's confirm question.</summary>
        public static bool AnswerConfirm(ModPlayer player, bool yes) => KitWindowProbe.Act(player, "answer", null, yes ? 1 : 0);

        /// <summary>Puts the cursor on Yes or Cancel of the top window's confirm question.</summary>
        public static bool FocusConfirm(ModPlayer player, bool yes) => KitWindowProbe.Act(player, "confirmfocus", null, yes ? 1 : 0);

        /// <summary>"yes", "cancel" or "other": where the cursor is with the confirm question up; null without one.</summary>
        public static string ConfirmFocus(ModPlayer player) => KitWindowProbe.Text(player, "confirmfocus");

        /// <summary>The RectTransform a custom row keyed <paramref name="key"/> gave its create callback, in the top window; null when there's none.</summary>
        public static RectTransform CustomBlock(ModPlayer player, string key) => KitWindowProbe.CustomBlock(player, key);

        /// <summary>How many Canvas components the kit removed from custom blocks so far.</summary>
        public static int CustomCanvasesRemoved => KitWindowProbe.CanvasesStripped;

        /// <summary>The selected object of the top window's player (null: the main menu's), for checks inside custom blocks.</summary>
        public static GameObject Selected(ModPlayer player) => KitWindowProbe.Selected(player);

        /// <summary>
        /// Everything of the toolkit's that takes or holds mouse and keyboard input now, "; "-separated (the keyboard hold, the
        /// kit's keys, a kit field, ModNotify's input line, the console, the Mods window, open kit windows, the window the keys
        /// drive, muted Tab menus). "" when nothing does: the game has its mouse and keyboard back.
        /// </summary>
        public static string InputCapture => KitWindowProbe.InputCapture();

        /// <summary>The open kit windows, bottom to top, "title [main menu|player N, ...]", ", "-separated; "" when none.</summary>
        public static string OpenWindows => KitWindowProbe.OpenWindows();

        /// <summary>True when the World page shows the "Custom Game" button (some mod added a ModHostSetup section).</summary>
        public static bool HostSetupButtonShown => KitWindowProbe.HostButtonShown;

        /// <summary>Presses the World page's "Custom Game" button (opens the custom game window).</summary>
        public static bool PressHostSetupButton() => KitWindowProbe.PressHostButton();

        /// <summary>How many times the custom game window's Start has opened the game's slot picker.</summary>
        public static int HostSetupPickerOpened => KitWindowProbe.PickerCalls;

        /// <summary>
        /// Runs what the slot picker runs after a pick, without hosting: BeforeHost with the active slot, then
        /// ModHostSetup.Current. True when no handler cancelled.
        /// </summary>
        public static bool HostSetupSlotChosenNoPlay() => KitWindowProbe.SlotChosenNoPlay();
    }

    /// <summary>A list or grid as <see cref="KitProbe.List"/> reads it.</summary>
    public sealed class KitProbeList
    {
        /// <summary>The list's items, and how many of them its search shows.</summary>
        public int Items, Shown;
        /// <summary>The item rows (or cells) drawn now: all the shown ones up to the recycling threshold, else those in view and a few more.</summary>
        public int Drawn;
        public bool Recycles, Grid;
        /// <summary>A grid's columns (1 for a list).</summary>
        public int Columns;
        public string Query;

        public override string ToString() => $"{Items} items, {Shown} shown, {Drawn} drawn{(Recycles ? ", recycling" : "")}{(Grid ? ", grid of " + Columns : "")}, search '{Query}'";
    }

    /// <summary>One row of <see cref="KitProbe.Rows"/>.</summary>
    public sealed class KitProbeRow
    {
        public int Index;
        /// <summary>info, header, note, separator, textview, button, submenu, gamepage, toggle, choice, stepper, root, back; in 0.4.7 also checkbox, slider, input, item, columns, search, cell, custom (Label is its key); tile: a button beside a swatch grid.</summary>
        public string Kind;
        public string Label, Value, Help, Badge;
        /// <summary>False for a read-only row (drawn greyed, still takes the cursor).</summary>
        public bool Enabled;
        public bool Focused;
        public bool Greyed;
        public bool HasIcon;
        /// <summary>False when the row's label is cut short (drawn with an ellipsis).</summary>
        public bool LabelFits;
        /// <summary>The label's text width and the room the row gives it, in the row's units (-1 when unknown).</summary>
        public float LabelWidth, LabelRoom;
        /// <summary>A toggle's or checkbox's state, or a list item's checkbox; null for other rows.</summary>
        public bool? Checked;
        /// <summary>The badge's colour as the mod set it (null for the default).</summary>
        public Color? BadgeColor;
        /// <summary>Where the label's text starts and where the icon starts, from the row's left edge (-1 when unknown or no icon).</summary>
        public float LabelLeft, IconLeft;
        /// <summary>The row's game object (for screenshots and layout checks).</summary>
        public GameObject Object;

        public override string ToString() => $"{Index} {Kind} '{Label}'" + (string.IsNullOrEmpty(Value) ? "" : $" = '{Value}'") + (Enabled ? "" : " (read-only)") + (Focused ? " *" : "");
    }
}
