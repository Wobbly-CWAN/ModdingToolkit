// ToolkitSelfTest "0.10.0 wheel" (--only wheel): the bigger colour wheel in a wide window, a docked Small one, split screen
// for two and four, with the mouse's captions and the pad's. Clicks go through the probe into the block's own hit tests, so
// the layout's rects are what is tested; Tab and Y step through the last colours. The pictures are judged against the
// mock-up the owner chose (colour-wheel-1.png, variant A).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static readonly Color32[] WhRecent =
        {
            new Color32(232, 112, 58, 255), new Color32(64, 170, 190, 255), new Color32(250, 226, 150, 255), new Color32(120, 70, 150, 255),
            new Color32(196, 226, 96, 255), new Color32(255, 150, 170, 255), new Color32(42, 60, 110, 255), new Color32(150, 96, 60, 255),
        };
        private static readonly Color32 WhBefore = new Color32(132, 214, 90, 255);

        private Color32? _whTaken;
        private int _whBacks;

        private void WhRoot(MenuPage p)
        {
            p.AddSubMenu("ST Wheel", w => w.AddColorWheel("st100", WhBefore, c => { }, c => _whTaken = c, () => _whBacks++,
                new MenuColorWheelOptions { Recent = WhRecent, Name = c => $"ST colour #{c.r:X2}{c.g:X2}{c.b:X2}" }));
            p.AddSubMenu("ST Plain wheel", w => w.AddColorWheel("st100plain", WhBefore, c => { }, c => _whTaken = c, () => _whBacks++));
        }

        /// <summary>A number out of the wheel's line ("disc=660 cells=8 ..."), -1 without it.</summary>
        private static float WhNumber(ModPlayer p, string name)
        {
            var word = (KitProbe.WheelState(p) ?? "").Split(' ').FirstOrDefault(w => w.StartsWith(name + "=", StringComparison.Ordinal));
            return word != null && float.TryParse(word.Substring(name.Length + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : -1f;
        }

        private IEnumerator WhOpen(ModPlayer p, string row = "ST Wheel")
        {
            KitProbe.Press(p, row);
            yield return Frames(10);
        }

        private IEnumerator WhShots(ModPlayer p, string name)
        {
            KitProbe.ForcePad(false);
            yield return Frames(8);
            yield return Shot($"100-wheel-{name}-mouse");
            KitProbe.ForcePad(true);
            yield return Frames(8);
            yield return Shot($"100-wheel-{name}-pad");
            KitProbe.ForcePad(null);
            yield return Frames(3);
        }

        private ModWindow WhWindow(ModPlayer p, ModWindowSize size, ModWindowPlacement placement = ModWindowPlacement.Centered) =>
            ModUI.OpenWindow(this, p, "Paint", WhRoot, null, new ModWindowOptions { Size = size, Placement = placement, TabCloses = true });

        private IEnumerator WheelChecks100()
        {
            var p1 = Net.LocalPlayers.FirstOrDefault();
            if (p1 == null) { Check("wheel: a local player", false); yield break; }
            _whTaken = null; _whBacks = 0;
            try
            {
                // ---- the wide window ----
                var w = WhWindow(p1, ModWindowSize.ExtraWide);
                yield return Frames(10);
                yield return WhOpen(p1);
                Info($"wheel wide: {KitProbe.WheelState(p1)}, screen {Screen.width}x{Screen.height}");
                Check("wheel wide: a disc of 500 or more and eight last colours", WhNumber(p1, "disc") >= 500f && WhNumber(p1, "cells") == 8f, KitProbe.WheelState(p1));
                yield return WhShots(p1, "wide");

                Check("wheel: a click on the bar's middle", KitProbe.WheelClick(p1, "bar", 0.5f));
                Check("wheel: a click on the disc's right rim", KitProbe.WheelClick(p1, "disc", 0.999f, 0f));
                yield return Frames(3);
                var red = KitProbe.WheelColor(p1);
                Check("wheel: the two clicks make red", red is Color32 r && r.r >= 250 && r.g <= 12 && r.b <= 12, ClHex(red));
                Check("wheel: a click on the second cell takes that colour", KitProbe.WheelClick(p1, "cell", 1f) && ClHex(KitProbe.WheelColor(p1)) == ClHex(WhRecent[1]), ClHex(KitProbe.WheelColor(p1)));
                yield return ClKey(KeyCode.Tab);
                Check("wheel: Tab takes the next one and the window stays", w.Active && ClHex(KitProbe.WheelColor(p1)) == ClHex(WhRecent[2]), $"{w.Active} {ClHex(KitProbe.WheelColor(p1))}");
                KitProbe.FeedPad(p1, "Y");
                yield return Frames(3);
                Check("wheel: and Y the one after", ClHex(KitProbe.WheelColor(p1)) == ClHex(WhRecent[3]), ClHex(KitProbe.WheelColor(p1)));
                yield return ClFeed(p1, Vector2.zero, -1f, ClAfter(0.3f));
                Check("wheel: the left trigger darkens it", KitProbe.WheelColor(p1) is Color32 dark && dark.b < WhRecent[3].b, ClHex(KitProbe.WheelColor(p1)));
                float ms = WhNumber(p1, "ms");
                Check("wheel: one redraw of the disc takes 8 ms at most", ms >= 0f && ms <= 8f, $"{ms} ms");

                var chosen = KitProbe.WheelColor(p1);
                Check("wheel: a click on Use", KitProbe.WheelClick(p1, "use"));
                yield return Frames(5);
                Check("wheel: takes the colour and goes back", ClHex(_whTaken) == ClHex(chosen) && KitProbe.WheelColor(p1) == null && w.Active, $"{ClHex(_whTaken)} of {ClHex(chosen)}");
                yield return WhOpen(p1);
                Check("wheel: a click on Back", KitProbe.WheelClick(p1, "back"));
                yield return Frames(5);
                Check("wheel: goes back without taking", _whBacks == 1 && KitProbe.WheelColor(p1) == null && w.Active, $"backs {_whBacks}");
                yield return WhOpen(p1);
                Check("wheel: the buttons are rows for a self-test", KitProbe.Rows(p1).Any(x => x.Label == "Use this colour") && KitProbe.Press(p1, "Back"));
                yield return Frames(5);
                Check("wheel: and a press of Back leaves", _whBacks == 2 && KitProbe.WheelColor(p1) == null, $"backs {_whBacks}");

                // The five-argument call, as mods built against older versions make it.
                yield return WhOpen(p1, "ST Plain wheel");
                Check("wheel: the released call has the new look without last colours", WhNumber(p1, "disc") >= 500f && WhNumber(p1, "cells") == 0f, KitProbe.WheelState(p1));
                yield return Shot("100-wheel-wide-plain");
                yield return ClKey(KeyCode.Tab);
                yield return Frames(5);
                Check("wheel: without last colours Tab closes the window as before", !w.Active);
                w.Close();
                yield return Frames(3);

                // ---- a narrow window ----
                var docked = WhWindow(p1, ModWindowSize.Small, ModWindowPlacement.DockedRight);
                yield return Frames(10);
                yield return WhOpen(p1);
                Info($"wheel narrow: {KitProbe.WheelState(p1)}");
                Check("wheel narrow: the disc is 240 or more, with the cells", WhNumber(p1, "disc") >= 239f && WhNumber(p1, "cells") == 8f, KitProbe.WheelState(p1));
                yield return WhShots(p1, "narrow");
                Check("wheel narrow: a click on a cell", KitProbe.WheelClick(p1, "cell", 4f) && ClHex(KitProbe.WheelColor(p1)) == ClHex(WhRecent[4]), ClHex(KitProbe.WheelColor(p1)));
                docked.Close();
                yield return Frames(3);

                // ---- split screen for two: the view shrinks while the wheel is open ----
                var wide = WhWindow(p1, ModWindowSize.ExtraWide);
                yield return Frames(10);
                yield return WhOpen(p1);
                KitProbe.WheelClick(p1, "cell", 5f);
                var kept = KitProbe.WheelColor(p1);
                var joined = new Outcome();
                yield return JoinLocalPlayer(joined);
                yield return Wait(2f);
                var p2 = Net.LocalPlayers.Skip(1).FirstOrDefault();
                Check("wheel split 2: a second player joins", joined.Ok && p2 != null);
                if (p2 != null)
                {
                    Check("wheel split 2: player 1's wheel is still open on its colour", wide.Active && ClHex(KitProbe.WheelColor(p1)) == ClHex(kept), $"{ClHex(KitProbe.WheelColor(p1))} of {ClHex(kept)}");
                    var other = WhWindow(p2, ModWindowSize.ExtraWide);
                    yield return Frames(10);
                    yield return WhOpen(p2);
                    Info($"wheel split 2: player 1 {KitProbe.WheelState(p1)}; player 2 {KitProbe.WheelState(p2)}");
                    Check("wheel split 2: each player's disc is 240 or more", WhNumber(p1, "disc") >= 239f && WhNumber(p2, "disc") >= 239f);
                    yield return WhShots(p1, "split2");
                    KitProbe.FeedPad(p2, "Y");
                    yield return Frames(3);
                    Check("wheel split 2: Y on player 2's pad changes player 2's colour only", ClHex(KitProbe.WheelColor(p2)) == ClHex(WhRecent[0]) && ClHex(KitProbe.WheelColor(p1)) == ClHex(kept),
                        $"p1 {ClHex(KitProbe.WheelColor(p1))}, p2 {ClHex(KitProbe.WheelColor(p2))}");

                    // ---- four players: quarters, no last colours ----
                    bool more = true;
                    while (LocalPcs().Count < 4 && more)
                    {
                        var o = new Outcome();
                        yield return JoinLocalPlayer(o);
                        more = o.Ok;
                    }
                    yield return Wait(2f);
                    if (more)
                    {
                        Info($"wheel quarter: {KitProbe.WheelState(p1)}");
                        Check("wheel quarter: no last colours, the disc 240 or more", WhNumber(p1, "cells") == 0f && WhNumber(p1, "disc") >= 239f, KitProbe.WheelState(p1));
                        yield return WhShots(p1, "quarter");
                    }
                    else Check($"wheel quarter: local players join ({LocalPcs().Count} of 4)", false);
                    other.Close();
                }
                wide.Close();
                yield return Frames(3);
            }
            finally { KitProbe.ForcePad(null); }
            yield return DropJoinedPlayers();
        }
    }
}
