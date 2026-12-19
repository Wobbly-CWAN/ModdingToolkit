// ToolkitSelfTest: checks for ModdingToolkit 0.4.6's Tab menu (knowledge/ui-kit.md, section 0): the root list with several
// entries per mod, AddGamePage, the text area and the new row kinds, row handles, icons, read-only rows, Toggle and arrow
// semantics, the keyboard hold and what's on top, the pad's pause button, row reuse, and screenshots in single and split
// screen. Rows are read through ModdingToolkit.Testing's KitProbe, the same objects a player's input reaches.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string KitEntry = "ST Kit page", GameEntry = "ST Game page";
        private int _kBuilds, _kClicks, _kConfirmed, _kChoice, _kSubClicks;
        private bool _kToggle, _kReadOnly = true;
        private float _kStep;
        private MenuRow _hBtn, _hToggle, _hChoice, _hConfirm, _hNote;
        private ModIcon _iconPng, _iconGame, _iconMissing, _iconSprite, _iconNoFile, _iconNoResource, _iconResource, _iconFile;
        private const string IconFileName = "st-icon-file.png", LongArrowLabel = "ST Spawn rare fish";   // 18 characters: the shortest a real arrow-row label must show whole
        private string _iconFilePath;
        private readonly List<MenuRow> _oldHandles = new List<MenuRow>();

        private void Awake046()
        {
            _iconPng = Reg046("ModIcon.FromPng", () => ModIcon.FromPng(StarPng()));
            _iconGame = Reg046("ModIcon.Game", () => ModIcon.Game("Fish Icons_Clown Fish"));
            _iconMissing = Reg046("ModIcon.Game (missing)", () => ModIcon.Game("ST no such sprite"));
            _iconNoFile = Reg046("ModIcon.FromFile", () => ModIcon.FromFile(typeof(SelfTest).Assembly, "st-no-such-icon.png"));
            _iconNoResource = Reg046("ModIcon.FromResource", () => ModIcon.FromResource(typeof(SelfTest).Assembly, "ToolkitSelfTest.no-such-icon.png"));
            _iconResource = Reg046("ModIcon.FromResource (embedded)", () => ModIcon.FromResource(typeof(SelfTest).Assembly, "ToolkitSelfTest.st-icon.png"));
            // FromFile: a PNG next to this DLL, written from the embedded one now and deleted once its row has drawn.
            _iconFile = Reg046("ModIcon.FromFile (beside the DLL)", () =>
            {
                var asm = typeof(SelfTest).Assembly;
                _iconFilePath = Path.Combine(Path.GetDirectoryName(asm.Location) ?? "", IconFileName);
                using (var src = asm.GetManifestResourceStream("ToolkitSelfTest.st-icon.png"))
                using (var dst = File.Create(_iconFilePath))
                    src.CopyTo(dst);
                return ModIcon.FromFile(asm, IconFileName);
            });
            Reg("ModMenu.Add(icon)", () => ModMenu.Add(this, KitEntry, _iconPng, BuildKitPage));
            Reg("ModMenu.AddGamePage", () => ModMenu.AddGamePage(this, GameEntry,
                p => new SandboxTextMenu(GameEntry, new SandboxMenuItemText("ST game item", null), new SandboxMenuItemText("ST game item 2", null))));
        }

        private T Reg046<T>(string what, Func<T> make) where T : class
        {
            try { return make(); }
            catch (Exception e) { _regErrors.Add(what + " threw " + e); return null; }
        }

        /// <summary>A 32x32 yellow disc, as PNG bytes (a mod's own icon file).</summary>
        private static byte[] StarPng()
        {
            var t = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(16f, 16f));
                    t.SetPixel(x, y, d < 14f ? new Color(1f, 0.78f, 0.1f, 1f) : new Color(0f, 0f, 0f, 0f));
                }
            t.Apply();
            byte[] bytes = ImageConversion.EncodeToPNG(t);
            UnityEngine.Object.Destroy(t);
            return bytes;
        }

        private void BuildKitPage(MenuPage m)
        {
            _kBuilds++;
            if (_hBtn != null) _oldHandles.Add(_hBtn);
            if (_iconSprite == null && _iconPng?.Sprite) _iconSprite = ModIcon.FromSprite(_iconPng.Sprite);
            m.Info("ST info line one");
            m.Info("ST info line two");
            m.Text("ST leading text");   // before every row: a text-area line
            m.AddHeader("ST Header");
            _hBtn = m.AddButton("ST Kit button", _iconPng, () => _kClicks++);
            _hBtn.Help = "ST button help";
            _hToggle = m.AddToggle("ST Kit toggle", _iconGame, () => _kToggle, v => _kToggle = v);
            m.AddToggle("ST Plain toggle", () => _kToggle, v => _kToggle = v);
            m.AddToggle("ST Read-only toggle", () => _kReadOnly, v => _kReadOnly = v, readOnly: true);
            _hChoice = m.AddChoice("ST Kit choice", new[] { "Ant", "Bee", "Cat" }, () => _kChoice, i => _kChoice = i);
            _hChoice.Help = "ST choice help";
            m.AddChoice(LongArrowLabel, _iconResource, new[] { "Off", "Some", "Lots" }, () => _kChoice, i => _kChoice = i);
            m.AddStepper("ST Plain stepper", () => _kStep, v => _kStep = v, 1f, 0f, 2f);
            m.AddStepper("ST Kit stepper", _iconSprite, () => _kStep, v => _kStep = v, 1f, 0f, 2f, "0", " km");
            _hNote = m.AddNote("ST note: a paragraph long enough to wrap onto a second line in the menu's column, as mods explain things.");
            m.AddSeparator();
            m.AddTextView(string.Join("\n", Enumerable.Range(1, 14).Select(i => $"ST text view line {i}: read-only text that scrolls.")), 4);
            _hConfirm = m.AddButton("ST Confirm button", () => _kConfirmed++);
            _hConfirm.Confirm = "ST really do it?";
            m.Text("ST later text");     // after a row: a note where it stands
            m.AddSubMenu("ST Kit sub", _iconGame, s => { s.Info("ST sub info"); s.AddButton("ST sub button", () => _kSubClicks++); });
            m.AddGamePage("ST Kit game page", _iconPng, p => new SandboxTextMenu("ST Kit game page", new SandboxMenuItemText("ST inner game item", null)));
            m.AddSubMenu("ST Plain sub", s => s.AddButton("ST plain sub button", () => { }));
            m.AddGamePage("ST Plain game page", p => new SandboxTextMenu("ST Plain game page", new SandboxMenuItemText("ST plain game item", null)));
            m.AddButton("ST File icon", _iconFile, () => { });
            m.AddButton("ST Missing icon", _iconMissing, () => { });
            m.AddButton("ST Badge row", () => { }).Badge = "NEW";
            for (int i = 1; i <= 4; i++) m.AddButton("ST Filler " + i, () => { });
        }

        private static List<string> GameRows(UIPlayerBasedSandBoxMenuCanvas c)
            => c && c.textMenu ? StGame.Items(c.textMenu.menuButtons).Where(b => b && b.gameObject.activeInHierarchy).Select(b => b.titleText ? b.titleText.text : "").ToList() : new List<string>();

        private IEnumerator OpenMenu(ModPlayer player)
        {
            if (!ModMenu.IsOpen(player)) ModMenu.Open(player);
            yield return WaitFor(() => ModMenu.IsOpen(player) && KitProbe.Rows(player).Count > 0, 8f);
            yield return new WaitForSecondsRealtime(0.3f);
        }

        private IEnumerator CloseMenu(ModPlayer player)
        {
            ModMenu.Close(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 4f);
            yield return Frames(3);
        }

        private static bool Near(float a, float b, float tol = 3f) => Mathf.Abs(a - b) <= tol;

        /// <summary>KitProbe.InfoGap's "33 button" is of kind <paramref name="kind"/> and within [min, max].</summary>
        private static bool GapIn(string gap, string kind, float min, float max)
        {
            var parts = (gap ?? "").Split(' ');
            return parts.Length == 2 && parts[1] == kind && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float g)
                && g >= min && g <= max;
        }

        private IEnumerator TabMenuChecks046()
        {
            var player = Net.LocalPlayers.FirstOrDefault();
            if (player == null) { Check("tab menu: a local player exists", false); yield break; }
            var pc = (PlayerController)player.GameController;
            if (_wsActive != null) _wsActive.Value = true;
            if (ModMenu.IsOpen(player)) yield return CloseMenu(player);
            yield return OpenMenu(player);
            if (!ModMenu.IsOpen(player)) { Check("tab menu: the menu opens", false); yield break; }

            // ---- the root list
            Info("tab menu: root rows: " + RowsText(player));
            Check("tab menu: the root is a list even with this mod's three entries (Add, Add with an icon, AddGamePage)",
                new[] { "Self-test menu", KitEntry, GameEntry }.All(t => Row(player, t)?.Kind == "root"), RowsText(player));
            Check("tab menu: the root's title is Mods", KitProbe.Title(player) == "Mods", KitProbe.Title(player));
            Check("tab menu: a root entry with an icon draws it", Row(player, KitEntry)?.HasIcon == true && Row(player, "Self-test menu")?.HasIcon == false, RowsText(player));
            Check("tab menu: Back is the last row", Rows(player).LastOrDefault()?.Kind == "back");
            ModMenu.Add(this, KitEntry, BuildKitPage);   // the same entry again, now without its icon: the root shown redraws
            yield return Frames(3);
            bool iconGone = Row(player, KitEntry)?.HasIcon == false;
            ModMenu.Add(this, KitEntry, _iconPng, BuildKitPage);
            yield return Frames(3);
            Check("tab menu: Add again with the same title replaces the entry, and the open root redraws it (icon off, then on)",
                iconGone && Row(player, KitEntry)?.HasIcon == true && Rows(player).Count(r => r.Label == KitEntry) == 1, RowsText(player));

            // ---- AddGamePage: one of the game's own menus, Back returns to the root
            KitProbe.OpenEntry(player, GameEntry);
            yield return Frames(3);
            var gameRows = GameRows(CanvasFor(pc));
            Check("tab menu: AddGamePage shows the game's own menu (its buttons, no kit rows)",
                gameRows.Contains("ST game item") && gameRows.Contains("ST game item 2") && KitProbe.Rows(player).Count == 0,
                $"game rows: {string.Join(" | ", gameRows)}; kit rows: {RowsText(player)}");
            yield return Shot("046-game-page");
            CanvasFor(pc)?.Back(null);
            yield return Frames(3);
            Check("tab menu: Back from the game's menu returns to the root list", Row(player, GameEntry)?.Kind == "root", RowsText(player));

            // ---- a kit page: the text area and every row kind
            int builds0 = _kBuilds;
            KitProbe.OpenEntry(player, KitEntry);
            yield return Frames(3);
            var rows = Rows(player);
            Info("tab menu: kit page rows: " + RowsText(player));
            Check("tab menu: the page's build ran once to show it", _kBuilds == builds0 + 1, $"{_kBuilds - builds0} builds");
            Check("tab menu: the page's title is the entry's", KitProbe.Title(player) == KitEntry, KitProbe.Title(player));
            var info = rows.Where(r => r.Kind == "info").Select(r => r.Label).ToList();
            Check("tab menu: Info lines and leading Text lines go to the text area, one probe entry per line, in order",
                info.SequenceEqual(new[] { "ST info line one", "ST info line two", "ST leading text" }) && rows.Take(3).All(r => r.Kind == "info"), string.Join(" | ", info));
            Check("tab menu: AddHeader, AddNote, AddSeparator and AddTextView draw their kinds",
                Row(player, "ST Header")?.Kind == "header" && rows.Any(r => r.Kind == "note" && r.Label.StartsWith("ST note")) && rows.Any(r => r.Kind == "separator")
                && rows.Any(r => r.Kind == "textview" && r.Label.Contains("ST text view line 14")), RowsText(player));
            Check("tab menu: a Text line after a row is a note where it stands",
                Row(player, "ST later text")?.Kind == "note" && rows.FindIndex(r => r.Label == "ST later text") > rows.FindIndex(r => r.Label == "ST Confirm button"), RowsText(player));
            Check("tab menu: AddButton, AddToggle, AddChoice, AddStepper, AddSubMenu and AddGamePage draw their kinds",
                Row(player, "ST Kit button")?.Kind == "button" && Row(player, "ST Kit toggle")?.Kind == "toggle" && Row(player, "ST Kit choice")?.Kind == "choice"
                && Row(player, "ST Kit stepper")?.Kind == "stepper" && Row(player, "ST Kit sub")?.Kind == "submenu" && Row(player, "ST Kit game page")?.Kind == "gamepage", RowsText(player));
            Check("tab menu: the cursor starts on the first row", rows.FirstOrDefault(r => r.Focused)?.Label == "ST Kit button", RowsText(player));
            Check("tab menu: a badge shows on its row", Row(player, "ST Badge row")?.Badge == "NEW");
            Check("tab menu: AddChoice with an icon, AddStepper, AddSubMenu and MenuPage.AddGamePage without one draw their kinds",
                Row(player, LongArrowLabel)?.Kind == "choice" && Row(player, LongArrowLabel)?.HasIcon == true
                && Row(player, "ST Plain stepper")?.Kind == "stepper" && Row(player, "ST Plain stepper")?.HasIcon == false
                && Row(player, "ST Plain sub")?.Kind == "submenu" && Row(player, "ST Plain sub")?.HasIcon == false
                && Row(player, "ST Plain game page")?.Kind == "gamepage" && Row(player, "ST Plain game page")?.HasIcon == false, RowsText(player));
            var arrows = rows.Where(r => r.Kind == "toggle" || r.Kind == "choice" || r.Kind == "stepper").ToList();
            var longRow = Row(player, LongArrowLabel);
            Check($"tab menu: an 18-character label shows whole on an arrow row with an icon ('{LongArrowLabel}')", longRow?.LabelFits == true,
                $"{longRow}: text {longRow?.LabelWidth:0}, room {longRow?.LabelRoom:0}");
            Info("tab menu: label text/room per arrow row: " + string.Join(" | ", rows.Where(r => r.Kind == "toggle" || r.Kind == "choice" || r.Kind == "stepper").Select(r => $"{r.Label} {r.LabelWidth:0}/{r.LabelRoom:0}")));
            Check("tab menu: every arrow row's label shows whole", arrows.Count >= 6 && arrows.All(r => r.LabelFits), string.Join(" | ", arrows.Where(r => !r.LabelFits).Select(r => r.Label)));
            Check("tab menu: every button's label shows whole", rows.Where(r => r.Kind == "button" || r.Kind == "submenu" || r.Kind == "gamepage").All(r => r.LabelFits),
                string.Join(" | ", rows.Where(r => !r.LabelFits).Select(r => r.Label)));
            Check("tab menu: ModIcon.FromResource and FromFile load their PNGs and draw them",
                _iconResource?.Sprite && _iconFile?.Sprite && Row(player, "ST File icon")?.HasIcon == true,
                $"resource '{_iconResource?.Error}', file '{_iconFile?.Error}'");
            try { if (_iconFilePath != null && File.Exists(_iconFilePath)) File.Delete(_iconFilePath); } catch (Exception e) { Info("tab menu: couldn't delete the icon file: " + e.Message); }
            string gapHeader = KitProbe.InfoGap(player);
            Check("tab menu: a small gap between the text area and a first-row header's letters (the gaps don't stack)",
                GapIn(gapHeader, "header", 2f, 18f), gapHeader);
            yield return Shot("046-kit-page");

            // ---- icons and the shared left inset
            var btn = Row(player, "ST Kit button"); var tog = Row(player, "ST Kit toggle"); var plainTog = Row(player, "ST Plain toggle");
            var plainBtn = Row(player, "ST Confirm button"); var hdr = Row(player, "ST Header"); var missing = Row(player, "ST Missing icon");
            Check("tab menu: a button and an arrow row draw their icons (PNG and game sprite)", btn?.HasIcon == true && tog?.HasIcon == true, $"{btn} / {tog}");
            Check("tab menu: icons start at the shared left inset (24) and labels after them, past the icon's padding",
                btn != null && tog != null && Near(btn.IconLeft, 24f) && Near(tog.IconLeft, 24f) && btn.LabelLeft >= 24f + 44f + 10f && Near(btn.LabelLeft, tog.LabelLeft),
                $"button icon {btn?.IconLeft:0} label {btn?.LabelLeft:0}; toggle icon {tog?.IconLeft:0} label {tog?.LabelLeft:0}");
            Check("tab menu: without icons, buttons, arrow rows and headers share one left inset",
                plainBtn != null && plainTog != null && hdr != null && Near(plainBtn.LabelLeft, 24f) && Near(plainTog.LabelLeft, 24f) && Near(hdr.LabelLeft, 24f),
                $"button {plainBtn?.LabelLeft:0}, toggle {plainTog?.LabelLeft:0}, header {hdr?.LabelLeft:0}");
            Check("tab menu: a game sprite that isn't there says why in Error and keeps its slot",
                _iconMissing != null && !_iconMissing.Sprite && !string.IsNullOrEmpty(_iconMissing.Error) && missing != null && Near(missing.LabelLeft, btn?.LabelLeft ?? -1f),
                $"error '{_iconMissing?.Error}', label {missing?.LabelLeft:0}");
            Check("tab menu: ModIcon.Game finds a loaded sprite by name, FromPng makes one", _iconGame?.Sprite && _iconPng?.Sprite, $"game '{_iconGame?.Error}', png '{_iconPng?.Error}'");
            Check("tab menu: ModIcon.FromFile and FromResource that aren't there give no sprite and say why",
                _iconNoFile != null && !_iconNoFile.Sprite && !string.IsNullOrEmpty(_iconNoFile.Error) && _iconNoResource != null && !_iconNoResource.Sprite && !string.IsNullOrEmpty(_iconNoResource.Error),
                $"file '{_iconNoFile?.Error}', resource '{_iconNoResource?.Error}'");
            Check("tab menu: ModIcon.FromSprite draws the sprite it was given (the icon overloads of AddStepper, AddSubMenu and AddGamePage)",
                _iconSprite?.Sprite == _iconPng?.Sprite && Row(player, "ST Kit stepper")?.HasIcon == true && Row(player, "ST Kit sub")?.HasIcon == true && Row(player, "ST Kit game page")?.HasIcon == true,
                RowsText(player));

            // ---- read-only: focusable, greyed, presses and moves ignored
            var ro = Row(player, "ST Read-only toggle");
            Check("tab menu: a read-only row is greyed and reads as not enabled", ro != null && ro.Greyed && !ro.Enabled, ro?.ToString());
            Check("tab menu: a read-only row takes the cursor", KitProbe.Focus(player, "ST Read-only toggle") && Row(player, "ST Read-only toggle")?.Focused == true);
            KitProbe.Press(player, "ST Read-only toggle");
            KitProbe.Move(player, "ST Read-only toggle", -1);
            yield return Frames(2);
            Check("tab menu: a read-only row ignores presses and left/right", _kReadOnly, $"value {_kReadOnly}");

            // ---- Toggle: left is Off, right is On, A flips
            _kToggle = false; ModMenu.Refresh(player); yield return Frames(2);
            KitProbe.Focus(player, "ST Kit toggle");
            KitProbe.Move(player, "ST Kit toggle", -1); yield return Frames(2);
            bool afterLeftOff = _kToggle;
            KitProbe.Move(player, "ST Kit toggle", 1); yield return Frames(2);
            bool afterRight = _kToggle;
            KitProbe.Move(player, "ST Kit toggle", 1); yield return Frames(2);
            bool afterRightAgain = _kToggle;
            string onLabel = Row(player, "ST Kit toggle")?.Value;
            KitProbe.Move(player, "ST Kit toggle", -1); yield return Frames(2);
            bool afterLeft = _kToggle;
            Check("tab menu: Toggle left sets Off and right sets On (never flips)", !afterLeftOff && afterRight && afterRightAgain && !afterLeft,
                $"left from off {afterLeftOff}, right {afterRight}, right again {afterRightAgain}, left {afterLeft}");
            string on = KitProbe.On, offNow = Row(player, "ST Kit toggle")?.Value;
            Check("tab menu: a Toggle shows the game's On/Off in the value slot and Checked in the probe",
                !string.IsNullOrEmpty(on) && onLabel == on && offNow == KitProbe.Off && offNow != on && Row(player, "ST Kit toggle")?.Checked == false, $"on '{onLabel}' (game '{on}'), off '{offNow}' (game '{KitProbe.Off}')");
            KitProbe.Press(player, "ST Kit toggle"); yield return Frames(2);
            Check("tab menu: A on a Toggle flips it", _kToggle);
            _kToggle = false;

            // ---- A cycles: Choice wraps, Stepper wraps to min at max; left/right on a Stepper clamp
            _kChoice = 0; ModMenu.Refresh(player); yield return Frames(2);
            var seen = new List<int>();
            for (int i = 0; i < 3; i++) { KitProbe.Press(player, "ST Kit choice"); yield return Frames(1); seen.Add(_kChoice); }
            Check("tab menu: A on a Choice cycles and wraps (Ant -> Bee -> Cat -> Ant)", seen.SequenceEqual(new[] { 1, 2, 0 }), string.Join(",", seen));
            KitProbe.Move(player, "ST Kit choice", -1); yield return Frames(1);
            Check("tab menu: left on a Choice at the first option wraps to the last", _kChoice == 2 && Row(player, "ST Kit choice")?.Value == "Cat", $"{_kChoice} '{Row(player, "ST Kit choice")?.Value}'");
            _kStep = 0f; ModMenu.Refresh(player); yield return Frames(2);
            var steps = new List<float>();
            for (int i = 0; i < 3; i++) { KitProbe.Press(player, "ST Kit stepper"); yield return Frames(1); steps.Add(_kStep); }
            Check("tab menu: A on a Stepper steps up and wraps to min at max (0 -> 1 -> 2 -> 0)", steps.SequenceEqual(new[] { 1f, 2f, 0f }), string.Join(",", steps));
            KitProbe.Move(player, "ST Kit stepper", -1); yield return Frames(1);
            Check("tab menu: left on a Stepper at min stays at min", _kStep == 0f, _kStep.ToString());
            Check("tab menu: the Stepper's value shows format and suffix", Row(player, "ST Kit stepper")?.Value == "0 km", Row(player, "ST Kit stepper")?.Value);

            // ---- help and hints
            KitProbe.Focus(player, "ST Kit choice"); yield return Frames(2);
            Check("tab menu: the help line shows the selected row's help", KitProbe.Help(player) == "ST choice help", $"'{KitProbe.Help(player)}'");
            string hints = KitProbe.Hints(player) ?? "";
            Check("tab menu: the hints line shows the controls (keyboard: key names on key-caps)", hints.Contains("Enter") && hints.Contains("Esc") && hints.Contains("<mark="), hints);
            Check("tab menu: the hints line (with the arrows' hint) fits its band", KitProbe.HintsFit(player), hints);

            // ---- row reuse keeps the cursor
            var choiceObj = Row(player, "ST Kit choice")?.Object;
            int b1 = _kBuilds;
            ModMenu.Refresh(player);
            ModMenu.Refresh(player);   // queued: one rebuild however often it's asked
            yield return Frames(3);
            var choiceAfter = Row(player, "ST Kit choice");
            Check("tab menu: Refresh rebuilds once at the end of the frame", _kBuilds == b1 + 1, $"{_kBuilds - b1} builds");
            Check("tab menu: a rebuild reuses the rows and keeps the cursor on the same row", choiceAfter != null && choiceAfter.Object == choiceObj && choiceAfter.Focused, choiceAfter?.ToString());

            // ---- handles: Active, Label, Value, Help, Enabled, Badge, Focus, Confirm
            var old = _oldHandles.LastOrDefault();
            Check("tab menu: a handle from an earlier build isn't Active; the latest is", old != null && !old.Active && _hBtn.Active, $"old {old?.Active}, new {_hBtn?.Active}");
            old.Label = "ST stale label";   // an ended handle does nothing
            _hBtn.Label = "ST Renamed button";
            _hBtn.Value = "42";
            yield return Frames(1);
            Check("tab menu: Label and Value on a handle redraw the row at once (no rebuild)", Row(player, "ST Renamed button")?.Value == "42" && !HasRow(player, "ST stale label"), RowsText(player));
            _hBtn.Enabled = false;
            yield return Frames(1);
            int clicks0 = _kClicks;
            KitProbe.Press(player, "ST Renamed button"); yield return Frames(1);
            Check("tab menu: Enabled = false greys the row and ignores presses", Row(player, "ST Renamed button")?.Greyed == true && _kClicks == clicks0, Row(player, "ST Renamed button")?.ToString());
            _hBtn.Enabled = true; yield return Frames(1);
            KitProbe.Press(player, "ST Renamed button"); yield return Frames(1);
            Check("tab menu: Enabled = true takes presses again", _kClicks == clicks0 + 1, _kClicks.ToString());
            _hBtn.Help = "ST new help"; _hBtn.Focus();
            yield return Frames(2);
            Check("tab menu: Focus moves the cursor to the row, and Help changes its help line", Row(player, "ST Renamed button")?.Focused == true && KitProbe.Help(player) == "ST new help", $"'{KitProbe.Help(player)}'");
            _hBtn.Icon = _iconGame; _hBtn.BadgeColor = new Color(0.8f, 0.1f, 0.1f, 1f); _hBtn.Badge = "HOT";
            yield return Frames(1);
            var hot = Row(player, "ST Renamed button");
            Check("tab menu: Icon, Badge and BadgeColor on a handle redraw the row", hot?.HasIcon == true && hot.Badge == "HOT" && hot.BadgeColor == new Color(0.8f, 0.1f, 0.1f, 1f),
                $"{hot} colour {hot?.BadgeColor}");
            _hNote.Label = "ST short note"; yield return Frames(1);
            Check("tab menu: a note's handle relabels it", HasRow(player, "ST short note"));
            Check("tab menu: the keyboard is held while the menu is on top (keys read by the menu)", KitProbe.KeyboardHeld && KitProbe.OnTop(player), $"held {KitProbe.KeyboardHeld}, on top {KitProbe.OnTop(player)}");

            // ---- Confirm: a prompt over the menu; the menu lets go of the keyboard while it's up
            KitProbe.Press(player, "ST Confirm button");
            yield return WaitFor(() => !KitProbe.OnTop(player), 3f);
            yield return Frames(2);
            Check("tab menu: Confirm asks first (a prompt is over the menu, nothing ran yet)", !KitProbe.OnTop(player) && _kConfirmed == 0);
            Check("tab menu: the keyboard is let go while a prompt is over the menu", !KitProbe.KeyboardHeld);
            yield return Shot("046-confirm-prompt");
            var r = new Outcome();
            yield return ClickPrompt(pc, 1, r);   // Cancel
            yield return Frames(3);
            Check("tab menu: Cancel on the confirm prompt runs nothing and the menu stays open", r.Ok && _kConfirmed == 0 && ModMenu.IsOpen(player), $"clicked {r.Ok}, ran {_kConfirmed}");
            Check("tab menu: the keyboard is held again once the prompt is gone", KitProbe.KeyboardHeld && KitProbe.OnTop(player), $"held {KitProbe.KeyboardHeld}");
            // Yes, with a second press and a Refresh while the question is up: the press is ignored, the rebuild waits.
            KitProbe.Press(player, "ST Confirm button");
            yield return WaitFor(() => !KitProbe.OnTop(player), 3f);
            yield return Frames(2);
            KitProbe.Press(player, "ST Confirm button");   // a second press (a mouse click on the row behind the prompt)
            int b2 = _kBuilds;
            ModMenu.Refresh(player);
            yield return Frames(3);
            int buildsCovered = _kBuilds - b2;
            yield return ClickPrompt(pc, 0, r);   // Yes
            yield return Frames(3);
            Check("tab menu: a Refresh while the confirm prompt is up waits for the menu to be on top again",
                buildsCovered == 0 && _kBuilds == b2 + 1, $"{buildsCovered} builds while covered, {_kBuilds - b2} after");
            Check("tab menu: Yes on the confirm prompt runs the action once (a second press while it's up is ignored)", r.Ok && _kConfirmed == 1, $"clicked {r.Ok}, ran {_kConfirmed}");
            yield return Frames(3);
            Check("tab menu: no second prompt was queued by the second press", KitProbe.OnTop(player) && _kConfirmed == 1, $"on top {KitProbe.OnTop(player)}, ran {_kConfirmed}");
            // The page goes away under the question: Yes runs nothing.
            KitProbe.Press(player, "ST Confirm button");
            yield return WaitFor(() => !KitProbe.OnTop(player), 3f);
            KitProbe.Back(player);
            yield return Frames(3);
            yield return ClickPrompt(pc, 0, r);   // Yes
            yield return Frames(3);
            Check("tab menu: Yes after the confirm's page went away runs nothing", r.Ok && _kConfirmed == 1 && Row(player, KitEntry)?.Kind == "root", $"clicked {r.Ok}, ran {_kConfirmed}; {RowsText(player)}");
            KitProbe.OpenEntry(player, KitEntry);
            yield return Frames(3);

            // ---- sub menu and Back keeps the cursor
            KitProbe.Focus(player, "ST Kit sub");
            KitProbe.Press(player, "ST Kit sub"); yield return Frames(3);
            Check("tab menu: AddSubMenu opens its page", HasRow(player, "ST sub button") && KitProbe.Title(player) == "ST Kit sub", RowsText(player));
            Check("tab menu: a sub page's Info shows in its text area", Row(player, "ST sub info")?.Kind == "info");
            string gapButton = KitProbe.InfoGap(player);
            Check("tab menu: a small gap (about 10) between the text area and a first-row button", GapIn(gapButton, "button", 4f, 16f), gapButton);
            yield return Shot("046-sub-page");
            KitProbe.Back(player); yield return Frames(3);
            Check("tab menu: Back returns to the page with the cursor on the row that opened the sub page", Row(player, "ST Kit sub")?.Focused == true, RowsText(player));
            KitProbe.Press(player, "ST Kit game page"); yield return Frames(3);
            Check("tab menu: a row's AddGamePage shows the game's menu", GameRows(CanvasFor(pc)).Contains("ST inner game item") && KitProbe.Rows(player).Count == 0, string.Join(" | ", GameRows(CanvasFor(pc))));
            yield return Frames(2);
            Check("tab menu: the keyboard stays held on the game's own page (Esc can't reach the pause menu)", KitProbe.KeyboardHeld, $"held {KitProbe.KeyboardHeld}, page '{KitProbe.Page(player)}'");
            bool escaped = KitProbe.KeyEscape(player);
            yield return Frames(3);
            Check("tab menu: Esc on the game's own page goes Back to the kit page and keeps the menu open",
                escaped && ModMenu.IsOpen(player) && HasRow(player, "ST Kit stepper") && !UnitySingleton<UIPauseMenuCanvas>.Instance.IsShowingPauseMenu(), $"esc {escaped}, open {ModMenu.IsOpen(player)}; {RowsText(player)}");
            yield return Shot("046-kit-page-after");

            // ---- the pad's pause button closes the menu instead of pausing
            var pm = UnitySingleton<UIPauseMenuCanvas>.Instance;
            pm.TogglePauseMenu(pc);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 3f);
            pm.TogglePauseMenu(pc);   // the same press seen again right after: still not the pause menu
            yield return Frames(3);
            bool paused = pm.IsShowingPauseMenu();
            Check("tab menu: the pause button on the open menu closes it and doesn't pause", !ModMenu.IsOpen(player) && !paused, $"open {ModMenu.IsOpen(player)}, paused {paused}");
            if (paused) { pm.TogglePauseMenu(pc); yield return Frames(3); }
            yield return new WaitForSecondsRealtime(0.4f);
            Check("tab menu: closed, the menu lets go of the keyboard", !KitProbe.KeyboardHeld);
            Check("tab menu: closing ends every handle", !_hBtn.Active && !_hToggle.Active);
            // The Sandbox key closes from a game page too.
            yield return OpenMenu(player);
            KitProbe.OpenEntry(player, GameEntry); yield return Frames(3);
            bool closed = KitProbe.KeyClose(player);
            yield return WaitFor(() => !ModMenu.IsOpen(player), 3f);
            yield return new WaitForSecondsRealtime(0.4f);
            Check("tab menu: the Sandbox key closes the menu from a game page and the keyboard is let go", closed && !ModMenu.IsOpen(player) && !KitProbe.KeyboardHeld,
                $"key {closed}, open {ModMenu.IsOpen(player)}, held {KitProbe.KeyboardHeld}");
            Skip("tab menu: the real arrow keys, Enter, Esc and Tab drive the menu", "hands-on: Unity's Input can't be simulated (Esc and Tab's handlers are checked above)");
        }

        private IEnumerator TabMenuSplitChecks046()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) yield break;
            if (_wsActive != null) _wsActive.Value = true;
            yield return OpenMenu(p1);
            KitProbe.OpenEntry(p1, KitEntry); yield return Frames(3);
            KitProbe.Focus(p1, "ST Kit choice"); yield return Frames(2);
            yield return Shot("046-single");
            yield return CloseMenu(p1);

            foreach (int n in new[] { 2, 4 })
            {
                bool joined = true;
                while (LocalPcs().Count < n && joined)
                {
                    var r = new Outcome();
                    yield return JoinLocalPlayer(r);
                    joined = r.Ok;
                }
                if (!joined) { Check($"tab menu split: local players join ({LocalPcs().Count} of {n})", false); break; }
                var players = Net.LocalPlayers.ToList();
                foreach (var p in players) yield return OpenMenu(p);
                foreach (var p in players) KitProbe.OpenEntry(p, KitEntry);
                yield return Frames(3);
                foreach (var p in players) KitProbe.Focus(p, "ST Kit choice");   // the longest hints line (with the arrows')
                yield return Frames(3);
                Check($"tab menu split: every player's hints line fits its band ({n} players)", players.All(p => KitProbe.HintsFit(p)),
                    string.Join(" | ", players.Select(p => KitProbe.Hints(p))));
                var counts = players.Select(p => KitProbe.Rows(p).Count(r => r.Kind != "back")).ToList();
                Check($"tab menu split: {n} players each have their own menu showing the kit page", players.Count == n && counts.All(c => c > 10), string.Join(",", counts));
                yield return Shot($"046-split-{n}");
                if (players.Count > 1)
                {
                    _kToggle = false;
                    KitProbe.Press(players[1], "ST Kit toggle"); yield return Frames(2);
                    Check($"tab menu split: a press in player 2's menu runs its row ({n} players)", _kToggle, $"{_kToggle}");
                    _kToggle = false;
                }
                foreach (var p in players) yield return CloseMenu(p);
            }
            yield return DropJoinedPlayers();
        }
    }
}
