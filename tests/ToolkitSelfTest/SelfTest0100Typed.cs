// ToolkitSelfTest "0.10.0 typed" and "0.10.0 menu entry": text a field keeps when it's left (KeepOnLeave, KeepTypedText)
// and F2 entries that hide while they have nothing to show (ModMenu.Add's shown).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private string _tyValue = "";
        private int _tySets;
        private bool _tyRowKeeps;
        private Action _tyInSetter;
        private string _tySaved;
        private float _tyStep, _tyLevel;

        private void TyPage(MenuPage p)
        {
            p.AddInput("TY Name", () => _tyValue, t => { _tyValue = t; _tySets++; _tyInSetter?.Invoke(); },
                new MenuInputOptions { KeepOnLeave = _tyRowKeeps, Validate = t => t.Contains("!") ? "No '!' here." : null });
            p.AddInput("TY Other", () => "", t => { });
            p.AddButton("TY Save", () => _tySaved = _tyValue);
            p.AddStepper("TY Step", () => _tyStep, v => { _tyStep = v; _tySaved = _tyValue; }, 1f, 0f, 10f);
            p.AddSlider("TY Level", () => _tyLevel, v => { _tyLevel = v; _tySaved = _tyValue; }, 1f, 0f, 10f);
        }

        private ModWindow TyOpen(ModPlayer p, bool windowKeeps) =>
            ModUI.OpenWindow(this, p, "ST Typed", new List<ModWindowTab> { new ModWindowTab("TY One", TyPage), new ModWindowTab("TY Two", x => x.AddButton("TY There", () => { })) },
                null, new ModWindowOptions { KeepTypedText = windowKeeps });

        private static IEnumerator TyType(ModPlayer p, string text)
        {
            KitProbe.Press(p, "TY Name");
            yield return Frames(3);
            KitProbe.FeedKeys(text);
            yield return Frames(3);
        }

        private IEnumerator TypedLeaveChecks()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("typed: a local player", false); yield break; }
            KitProbe.ForcePad(false);
            if (_wsActive != null) _wsActive.Value = true;   // the mod's entries show only where it's on; don't depend on earlier sections
            string[] ways = { "another field", "another tab", "Close()", "the X button", "Esc", "B", "text that isn't valid" };
            // 0: neither option, 1: the row's, 2: the window's.
            for (int option = 0; option < 3; option++)
            {
                foreach (var way in ways)
                {
                    _tyValue = ""; _tySets = 0; _tyInSetter = null;
                    _tyRowKeeps = option == 1;
                    var w = TyOpen(p1, option == 2);
                    yield return Frames(8);
                    yield return TyType(p1, way == "text that isn't valid" ? "no!" : "abc");
                    bool opened = KitProbe.FieldOpen("TY Name");
                    switch (way)
                    {
                        case "another field": case "text that isn't valid": KitProbe.Press(p1, "TY Other"); break;
                        case "another tab": KitProbe.ClickTab(p1, 1); break;
                        case "Close()": w.Close(); break;
                        case "the X button": KitProbe.ClickClose(p1); break;
                        case "Esc": KitProbe.FeedKeys("", KeyCode.Escape); break;
                        case "B": KitProbe.FeedPad(p1, "B"); break;
                    }
                    yield return Frames(5);
                    bool keeps = option != 0 && way != "Esc" && way != "B" && way != "text that isn't valid";
                    Check($"typed: {new[] { "no option", "the row's option", "the window's option" }[option]}, {way}: {(keeps ? "kept, set once" : "dropped")}",
                        opened && !KitProbe.FieldOpen("TY Name") && (keeps ? _tyValue == "abc" && _tySets == 1 : _tyValue == "" && _tySets == 0),
                        $"opened {opened}, value '{_tyValue}', sets {_tySets}");
                    w.Close();   // also ends a field another press left open
                    yield return Frames(3);
                }
            }

            // A button pressed with the field still open gets the text the field keeps.
            foreach (var keeps in new[] { false, true })
            {
                _tyValue = ""; _tySets = 0; _tySaved = null; _tyInSetter = null; _tyRowKeeps = keeps;
                var w = TyOpen(p1, false);
                yield return Frames(8);
                yield return TyType(p1, "abc");
                KitProbe.Press(p1, "TY Save");
                yield return Frames(5);
                Check($"typed: a button with the field open, option {(keeps ? "on: it has the new text, set once" : "off: it has the old text")}",
                    keeps ? _tySaved == "abc" && _tySets == 1 : _tySaved == "" && _tySets == 0, $"saved '{_tySaved}', sets {_tySets}");
                w.Close();
                yield return Frames(3);
            }

            // An arrow click and a slider moved with the field open: the kept text is there before the row's setter runs.
            foreach (var row in new[] { "TY Step", "TY Level" })
            {
                _tyValue = ""; _tySets = 0; _tySaved = null; _tyInSetter = null; _tyRowKeeps = true; _tyStep = _tyLevel = 0f;
                var w = TyOpen(p1, false);
                yield return Frames(8);
                yield return TyType(p1, "abc");
                bool opened = KitProbe.FieldOpen("TY Name");
                // A slider drawn as an arrow row (a game without the slider) can't be dragged: its arrow then.
                bool moved = (row == "TY Level" && KitProbe.Slide(p1, row, 5f)) || KitProbe.Move(p1, row, 1);
                yield return Frames(8);
                float now = row == "TY Step" ? _tyStep : _tyLevel;
                Check($"typed: {(row == "TY Step" ? "an arrow row" : "a slider")} with the field open: the text first, set once, then the row's value",
                    opened && moved && !KitProbe.FieldOpen("TY Name") && _tySaved == "abc" && _tySets == 1 && now > 0f,
                    $"opened {opened}, moved {moved}, saved '{_tySaved}', sets {_tySets}, row value {now}");
                w.Close();
                yield return Frames(3);
            }

            _tyRowKeeps = true;
            foreach (var way in new[] { "another field", "another tab" })
            {
                _tyValue = ""; _tySets = 0;
                var w = TyOpen(p1, false);
                _tyInSetter = () => w.Close();
                yield return Frames(8);
                yield return TyType(p1, "abc");
                var log = new A070Log();
                if (way == "another tab") KitProbe.ClickTab(p1, 1); else KitProbe.Press(p1, "TY Other");
                yield return Frames(5);
                Check($"typed: a setter that closes the window, by {way}", !w.Active && _tyValue == "abc" && _tySets == 1 && !KitProbe.FieldOpen("TY Other") && !KitProbe.KeyboardHeld,
                    $"active {w.Active}, value '{_tyValue}', sets {_tySets}, keyboard held {KitProbe.KeyboardHeld}");
                var errors = log.Lines.Where(l => l.Contains("Exception")).ToList();
                log.Dispose();
                Check($"typed: a setter that closes the window, by {way}, no error in the log", errors.Count == 0, errors.FirstOrDefault() ?? "");

                _tyValue = ""; _tySets = 0;
                var r = TyOpen(p1, false);
                _tyInSetter = () => r.Refresh();
                yield return Frames(8);
                yield return TyType(p1, "abc");
                if (way == "another tab") KitProbe.ClickTab(p1, 1); else KitProbe.Press(p1, "TY Other");
                yield return Frames(5);
                Check($"typed: a setter that calls Refresh, by {way}", r.Active && _tyValue == "abc" && _tySets == 1 && r.Tab == (way == "another tab" ? 1 : 0),
                    $"value '{_tyValue}', sets {_tySets}, tab {r.Tab}");
                r.Close();
                yield return Frames(3);
            }

            // The F2 menu's pages: Back leaves the page.
            _tyInSetter = null;
            ModMenu.Add(this, "ST typed entry", null, TyPage, _ => _tyEntryShown);
            _tyEntryShown = true;
            ModMenu.Open(p1);
            yield return WaitFor(() => ModMenu.IsOpen(p1), 8f);
            yield return new WaitForSecondsRealtime(0.8f);
            foreach (var keeps in new[] { false, true })
            {
                _tyValue = ""; _tySets = 0; _tyRowKeeps = keeps;
                KitProbe.OpenEntry(p1, "ST typed entry");
                yield return Frames(8);
                yield return TyType(p1, "abc");
                bool opened = KitProbe.FieldOpen("TY Name");
                KitProbe.Back(p1);
                yield return Frames(8);
                Check($"typed: Back on a Tab menu page, option {(keeps ? "on" : "off")}", opened && (keeps ? _tyValue == "abc" && _tySets == 1 : _tyValue == "" && _tySets == 0),
                    $"opened {opened}, value '{_tyValue}', sets {_tySets}");
            }
            ModMenu.Close(p1);
            _tyEntryShown = false;
            KitProbe.ForcePad(null);
            yield return new WaitForSecondsRealtime(0.8f);
        }

        private bool _tyEntryShown;
        private bool _meFirst, _meAction, _meThrows;
        private ModPlayer _meOnlyFor;

        private static bool MeListed(ModPlayer p, string title) => KitProbe.Labels(p).Contains(title);
        private static string MeFocused(ModPlayer p) => KitProbe.Rows(p).FirstOrDefault(r => r.Focused)?.Label ?? "none";

        private void MePage(MenuPage p)
        {
            p.AddSubMenu("ME Deeper", q => q.AddButton("ME Deep", () => { }));
        }

        private IEnumerator MenuEntryChecks()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("menu entry: a local player", false); yield break; }
            KitProbe.ForcePad(false);
            if (_wsActive != null) _wsActive.Value = true;   // the mod's entries show only where it's on; don't depend on earlier sections
            _meFirst = _meAction = true; _meThrows = false; _meOnlyFor = null;
            ModMenu.Add(this, "ME Entry", null, MePage, p => _meFirst && (_meOnlyFor == null || _meOnlyFor.Equals(p)));
            ModMenu.AddAction(this, "ME Action", null, _ => { }, _ => _meThrows ? throw new InvalidOperationException("ST: shown throws (expected)") : _meAction);
            ModMenu.Add(this, "ME After", null, MePage, null);
            ModMenu.Open(p1);
            yield return WaitFor(() => ModMenu.IsOpen(p1), 8f);
            yield return new WaitForSecondsRealtime(0.8f);
            Check("menu entry: shown entries are listed", MeListed(p1, "ME Entry") && MeListed(p1, "ME Action") && MeListed(p1, "ME After"), string.Join(" | ", KitProbe.Labels(p1)));

            KitProbe.Focus(p1, "ME After");
            _meFirst = false;
            ModMenu.Refresh(p1);
            yield return Frames(8);
            Check("menu entry: Refresh takes a hidden one away", !MeListed(p1, "ME Entry") && MeListed(p1, "ME Action"), string.Join(" | ", KitProbe.Labels(p1)));
            Check("menu entry: the cursor stays on its row", MeFocused(p1) == "ME After", MeFocused(p1));
            _meFirst = true;
            yield return new WaitForSecondsRealtime(1.5f);
            Check("menu entry: it's back within about a second", MeListed(p1, "ME Entry"), string.Join(" | ", KitProbe.Labels(p1)));

            KitProbe.Focus(p1, "ME Action");
            _meAction = false;
            ModMenu.Refresh(p1);
            yield return Frames(8);
            Check("menu entry: the cursor's row gone, the one in its place has it", !MeListed(p1, "ME Action") && MeFocused(p1) == "ME After", MeFocused(p1));
            var log = new A070Log();
            _meThrows = true;
            ModMenu.Refresh(p1);
            yield return Frames(8);
            Check("menu entry: a shown that throws counts as shown", MeListed(p1, "ME Action"), string.Join(" | ", KitProbe.Labels(p1)));
            yield return new WaitForSecondsRealtime(3f);
            int said = log.Lines.Count(l => l.Contains("menu entry 'ME Action' (shown) failed"));
            log.Dispose();
            Check("menu entry: a shown that keeps throwing is logged once", said == 1, $"{said} lines");
            _meThrows = false; _meAction = true;
            yield return new WaitForSecondsRealtime(1.5f);

            // On another entry's page: nothing happens there, and the root is drawn afresh on Back.
            KitProbe.OpenEntry(p1, "ME After");
            yield return Frames(8);
            _meFirst = false;
            ModMenu.Refresh(p1);
            yield return new WaitForSecondsRealtime(1.5f);
            Check("menu entry: on another entry's page, the player stays when one hides", KitProbe.Title(p1) == "ME After", KitProbe.Title(p1));
            KitProbe.Back(p1);
            yield return Frames(8);
            Check("menu entry: Back shows the root without it, the cursor on the entry left", KitProbe.Title(p1) == "Mods" && !MeListed(p1, "ME Entry") && MeFocused(p1) == "ME After",
                $"{KitProbe.Title(p1)}, cursor {MeFocused(p1)}");
            KitProbe.OpenEntry(p1, "ME After");
            yield return Frames(8);
            _meFirst = true;
            yield return new WaitForSecondsRealtime(1.5f);
            Check("menu entry: and stays when one appears", KitProbe.Title(p1) == "ME After", KitProbe.Title(p1));
            KitProbe.Back(p1);
            yield return Frames(8);
            Check("menu entry: Back shows it", MeListed(p1, "ME Entry") && MeFocused(p1) == "ME After", $"cursor {MeFocused(p1)}");

            // On the page of the entry that hides: the page stays; Back leads to the root without it.
            foreach (var deeper in new[] { false, true })
            {
                string where = deeper ? "its sub-page" : "its page";
                KitProbe.OpenEntry(p1, "ME Entry");
                yield return Frames(8);
                if (deeper) { KitProbe.Press(p1, "ME Deeper"); yield return Frames(8); }
                _meFirst = false;
                ModMenu.Refresh(p1);
                yield return new WaitForSecondsRealtime(1.5f);
                Check($"menu entry: hidden while {where} is open, the page stays", KitProbe.Title(p1) == (deeper ? "ME Deeper" : "ME Entry"), KitProbe.Title(p1));
                if (deeper) { KitProbe.Back(p1); yield return Frames(8); }
                KitProbe.Back(p1);
                yield return Frames(8);
                Check($"menu entry: Back from {where} leads to the root without it, the cursor next to it", KitProbe.Title(p1) == "Mods" && !MeListed(p1, "ME Entry") && MeFocused(p1) == "ME Action",
                    $"{KitProbe.Title(p1)}, cursor {MeFocused(p1)}");
                _meFirst = true;
                yield return new WaitForSecondsRealtime(1.5f);
            }
            ModMenu.Close(p1);
            yield return new WaitForSecondsRealtime(0.8f);

            _meFirst = true; _meOnlyFor = p1;
            var joined = new Outcome();
            yield return JoinLocalPlayer(joined);
            var p2 = Net.LocalPlayers.Skip(1).FirstOrDefault();
            Check("menu entry: a second player joins", joined.Ok && p2 != null);
            if (p2 != null)
            {
                ModMenu.Open(p1); ModMenu.Open(p2);
                yield return WaitFor(() => ModMenu.IsOpen(p1) && ModMenu.IsOpen(p2), 8f);
                yield return new WaitForSecondsRealtime(1.5f);
                Check("menu entry: two players with different answers have different lists", MeListed(p1, "ME Entry") && !MeListed(p2, "ME Entry") && MeListed(p2, "ME After"),
                    string.Join(" | ", KitProbe.Labels(p1)) + " / " + string.Join(" | ", KitProbe.Labels(p2)));
                ModMenu.Close(p1); ModMenu.Close(p2);
                yield return new WaitForSecondsRealtime(0.8f);
            }
            yield return DropJoinedPlayers();
            // Out of the way of later sections: the entries can't be taken back, only hidden.
            _meFirst = _meAction = false; _meOnlyFor = null;
            ModMenu.Add(this, "ME After", null, MePage, _ => false);
            KitProbe.ForcePad(null);
        }
    }
}
