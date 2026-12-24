// ToolkitSelfTest "colour": swatch rows, the colour wheel and the hints' colour square (0.5.0). Swatches by keys (as a pad
// moves) and mouse; the wheel walked to red, its light, A and B, with a second player's window working meanwhile; the
// square and the ring in a single view and in 4-way split.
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
        private static readonly Color32 ClGreen = new Color32(45, 183, 103, 255), ClWhite = new Color32(255, 255, 255, 255);

        private readonly List<int> _clPicked = new List<int>(), _clFocused = new List<int>();
        private int _clLeft, _clChosen, _clChanges, _clBacks;
        private Color32? _clChange, _clTaken;

        private static List<Color32> ClColours() =>
            Enumerable.Range(0, 40).Select(i => (Color32)Color.HSVToRGB(i % 8 / 8f, 1f, 1f - i / 8 * 0.15f)).ToList();

        private void ClPage(MenuPage p)
        {
            p.AddSwatches("st", ClColours(), i => { _clPicked.Add(i); _clChosen = i; },
                new MenuSwatchOptions { Selected = () => _clChosen, OnFocus = _clFocused.Add, OnLeave = () => _clLeft++ });
            p.AddSubMenu("ST More colours", w => w.AddColourWheel("stwheel", ClWhite,
                c => { _clChange = c; _clChanges++; }, c => _clTaken = c, () => _clBacks++));
        }

        private static string ClHex(Color32? c) => c is Color32 v ? $"#{v.r:x2}{v.g:x2}{v.b:x2}" : "none";

        private IEnumerator ClKey(KeyCode key)
        {
            KitProbe.FeedKeys("", key);
            yield return Frames(3);
        }

        /// <summary>The wheel fed this stick and light until <paramref name="done"/>, at most 3 seconds (a radius takes 1.2).</summary>
        private IEnumerator ClFeed(ModPlayer p, Vector2 stick, float light, Func<bool> done)
        {
            float until = Time.unscaledTime + 3f;
            while (Time.unscaledTime < until && !done()) { KitProbe.Wheel(p, stick, light); yield return null; }
            yield return Frames(2);
        }

        private static Func<bool> ClAfter(float seconds)
        {
            float until = Time.unscaledTime + seconds;
            return () => Time.unscaledTime >= until;
        }

        private IEnumerator ColourChecks()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("colour: a local player", false); yield break; }
            _clPicked.Clear(); _clFocused.Clear();
            _clLeft = _clChanges = _clBacks = 0; _clChosen = -1; _clChange = _clTaken = null;

            // Swatches by keys and mouse.
            var w = ModUI.OpenWindow(this, p1, "ST Colour", ClPage, null);
            yield return Frames(10);
            Check("colour: the cursor starts on the first swatch and OnFocus names it", _clFocused.LastOrDefault() == 0 && _clFocused.Count > 0, string.Join(" ", _clFocused));
            yield return ClKey(KeyCode.RightArrow);
            yield return ClKey(KeyCode.DownArrow);
            Check("colour: right and down move along the squares", _clFocused.LastOrDefault() == 9, string.Join(" ", _clFocused));
            yield return ClKey(KeyCode.Return);
            Check("colour: Enter picks the square with the cursor", _clPicked.LastOrDefault() == 9 && _clPicked.Count == 1, string.Join(" ", _clPicked));
            Check("colour: the mouse on a square moves the focus there", KitProbe.Swatch(p1, "st", 20, false));
            yield return Frames(3);
            Check("colour: and OnFocus names it", _clFocused.LastOrDefault() == 20, string.Join(" ", _clFocused));
            KitProbe.Swatch(p1, "st", -1, false);
            yield return Frames(3);
            Check("colour: the mouse gone, the focus is the cursor's again", _clFocused.LastOrDefault() == 9 && _clLeft == 0, $"{string.Join(" ", _clFocused)}, left {_clLeft}");
            Check("colour: a click picks", KitProbe.Swatch(p1, "st", 17, true));
            yield return Frames(3);
            Check("colour: the click's colour was picked", _clPicked.LastOrDefault() == 17, string.Join(" ", _clPicked));
            KitProbe.Swatch(p1, "st", -1, false);
            yield return Frames(3);
            yield return Shot("colour-swatches");
            KitProbe.Focus(p1, "ST More colours");
            yield return Frames(3);
            Check("colour: the cursor off the squares calls OnLeave", _clLeft == 1, $"left {_clLeft}");

            // The wheel.
            KitProbe.Press(p1, "ST More colours");
            yield return Frames(5);
            Check("colour: the wheel starts on the colour before", ClHex(KitProbe.WheelColour(p1)) == "#ffffff" && _clChanges == 0, $"{ClHex(KitProbe.WheelColour(p1))}, {_clChanges} changes");
            var before = KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label;
            yield return ClKey(KeyCode.DownArrow);
            var after = KitProbe.Rows(p1).FirstOrDefault(r => r.Focused)?.Label;
            Check("colour: the cursor stays on the wheel", before == "stwheel" && after == "stwheel", $"'{before}' then '{after}'");
            yield return ClFeed(p1, Vector2.right, 0f, ClAfter(1.6f));
            yield return ClFeed(p1, Vector2.zero, -1f, () => KitProbe.WheelColour(p1) is Color32 c && c.g <= 10 && c.b <= 10);
            var red = KitProbe.WheelColour(p1);
            Check("colour: stick to the right and the left trigger walk to red", red is Color32 r0 && r0.r >= 250 && r0.g <= 10 && r0.b <= 10 && ClHex(_clChange) == ClHex(red),
                $"{ClHex(red)}, change said {ClHex(_clChange)}");
            KitProbe.FeedPad(p1, "LB");
            yield return Frames(3);
            var darker = KitProbe.WheelColour(p1);
            KitProbe.FeedPad(p1, "RB");
            yield return Frames(3);
            var again = KitProbe.WheelColour(p1);
            Check("colour: LB darkens a step and RB lightens it", darker?.r < red?.r && again?.r > darker?.r, $"{ClHex(red)} {ClHex(darker)} {ClHex(again)}");
            yield return Shot("colour-wheel");

            // Another player's window goes on working meanwhile.
            var r = new Outcome();
            yield return JoinLocalPlayer(r);
            var p2 = Net.LocalPlayers.Skip(1).FirstOrDefault();
            Check("colour: a second player joins", r.Ok && p2 != null);
            if (p2 != null)
            {
                var other = ModUI.OpenWindow(this, p2, "ST Colour 2", new List<ModWindowTab> { new ModWindowTab("ST One", ClPage), new ModWindowTab("ST Two", x => x.AddButton("ST There", () => { })) }, null);
                yield return Frames(10);
                int picks = _clPicked.Count;
                Check("colour: player 2 picks while player 1 is on the wheel", KitProbe.Swatch(p2, "st", 3, true));
                yield return Frames(3);
                KitProbe.FeedPad(p2, "RB");
                yield return Frames(3);
                Check("colour: and switches tabs", _clPicked.Count == picks + 1 && other.Tab == 1, $"{_clPicked.Count - picks} picks, tab {other.Tab}");
                Check("colour: player 1's wheel kept its colour", ClHex(KitProbe.WheelColour(p1)) == ClHex(again), ClHex(KitProbe.WheelColour(p1)));
                other.Close();
                yield return Frames(3);
            }
            yield return DropJoinedPlayers();

            // B goes back without the colour, A takes it.
            KitProbe.FeedPad(p1, "B");
            yield return Frames(5);
            Check("colour: B calls back, takes nothing and shows the squares again", _clBacks == 1 && _clTaken == null && KitProbe.WheelColour(p1) == null && w.Active
                && KitProbe.Rows(p1).Any(x => x.Label == "ST More colours"), $"backs {_clBacks}, taken {ClHex(_clTaken)}");
            KitProbe.Press(p1, "ST More colours");
            yield return Frames(5);
            yield return ClFeed(p1, Vector2.up, 0f, ClAfter(1.6f));
            yield return ClFeed(p1, Vector2.zero, -1f, () => KitProbe.WheelColour(p1) is Color32 c && c.b <= 10);
            var chosen = KitProbe.WheelColour(p1);
            KitProbe.FeedPad(p1, "A");
            yield return Frames(5);
            Check("colour: A takes the colour and goes back", ClHex(_clTaken) == ClHex(chosen) && KitProbe.WheelColour(p1) == null && w.Active && _clBacks == 1,
                $"taken {ClHex(_clTaken)} of {ClHex(chosen)}");
            w.Close();
            yield return Frames(3);

            // The hints' square and ring, alone and in 4-way split.
            ModHints.SetSwatch(this, p1, ClGreen);
            yield return Frames(5);
            var said = KitProbe.FlyHints(p1);
            Check("colour: the square and the ring show", said != null && said.Contains("swatch 2db767"), said);
            yield return Shot("colour-square");
            ModHints.SetSwatch(this, p1, null);
            yield return Frames(3);
            Check("colour: null takes the square away", KitProbe.FlyHints(p1)?.Contains("swatch") != true, KitProbe.FlyHints(p1));
            bool joined = true;
            while (LocalPcs().Count < 4 && joined)
            {
                var o = new Outcome();
                yield return JoinLocalPlayer(o);
                joined = o.Ok;
            }
            if (joined)
            {
                var players = Net.LocalPlayers.ToList();
                foreach (var x in players) ModHints.SetSwatch(this, x, ClGreen);
                yield return Frames(10);
                Check("colour split: each of 4 players has the square", players.All(x => KitProbe.FlyHints(x)?.Contains("swatch 2db767") == true),
                    string.Join(" | ", players.Select(x => KitProbe.FlyHints(x) ?? "none")));
                yield return Shot("colour-square-4");
                foreach (var x in players) ModHints.Clear(this, x);
            }
            else Check($"colour split: local players join ({LocalPcs().Count} of 4)", false);
            yield return DropJoinedPlayers();
            ModHints.Clear(this, p1);
        }
    }
}
