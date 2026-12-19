// Hands-on only (Auto = false): a Tab menu entry, "ST Windows", whose buttons open the 0.4.7 windows the automatic sections
// open, so the owner can try them with a real pad and keyboard: rows (checkbox, slider, input), a long recycled list with search,
// a grid, a docked window and a custom block. Nothing here is checked; the automatic run never registers it.
using System.Collections.Generic;
using ModdingToolkit;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private const string HandsOnEntry = "ST Windows";

        private void AwakeHandsOn047()
        {
            if (Auto.Value) return;
            Reg("ModMenu.Add (hands-on windows)", () => ModMenu.Add(this, HandsOnEntry, BuildHandsOnPage047));
            StartInputWatch047();   // SelfTestInput047.cs: logs what decides mouse and keyboard input as it changes; F12 dumps it
        }

        private void BuildHandsOnPage047(MenuPage p)
        {
            var pl = p.Player;
            p.Info("Each button opens a window for you. B or Esc goes back, then closes it.");
            p.AddButton("Rows window (checkbox, slider, input)", () => ModUI.OpenWindow(this, pl, "ST Window",
                new List<ModWindowTab> { new ModWindowTab("ST Rows", WindowRowsTab), new ModWindowTab("ST List", WindowListTab, _iconPng) }));
            p.AddButton("Lists window (500 rows, search, picker)", () =>
            {
                if (_lItems == null) _lItems = SpikeItems047b(500, "ST Player ");
                ModUI.OpenWindow(this, pl, "ST Lists", new List<ModWindowTab>
                {
                    new ModWindowTab("ST Long", BuildLongList047b), new ModWindowTab("ST Small", BuildSmallLists047b),
                    new ModWindowTab("ST Mod search", BuildModSearch047b), new ModWindowTab("ST Choice", BuildChoice047b),
                });
            });
            p.AddButton("Grid window (600 cells)", () =>
            {
                var big = SpikeItems047b(600, "ST Big ");
                for (int i = 0; i < big.Count; i++) { big[i].Icon = _iconPng; if (i % 4 == 1) big[i].Value = "$" + (i * 10); if (i % 9 == 3) big[i].Locked = true; }
                ModUI.OpenWindow(this, pl, "ST Grid", p2 => p2.AddGrid(big, it => { }));
            });
            p.AddButton("Docked window", () => ModUI.OpenWindow(this, pl, "ST Docked", WindowRowsTab, null,
                new ModWindowOptions { Placement = ModWindowPlacement.DockedRight }));
            p.AddButton("Custom block window", () => ModUI.OpenWindow(this, pl, "ST Custom window", CustomPage047b));
        }
    }
}
