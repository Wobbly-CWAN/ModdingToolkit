using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ModdingToolkit
{
    /// <summary>
    /// One page of the mods menu on the game's Sandbox screen: the root (one row per mod that's on in this world) or a
    /// mod's page, built for one player. The Sandbox text menu calls GetMenu on every display (open, Back, Refresh), so
    /// the mod's build callback runs each time the page is shown. Values change by relabelling rows in place: the
    /// game's Refresh() would rebuild and move the cursor to the first row. Text goes through <see cref="GameFont.Clean"/>.
    /// </summary>
    internal sealed class ToolkitMenuPage : SandboxTextMenu
    {
        internal const string RootTitle = "Mods";
        private const string NoneOn = "No mods are on in this world";

        private readonly UIPlayerBasedSandBoxMenuCanvas canvas;
        private readonly BaseUnityPlugin owner;
        private readonly ModPlayer player;
        private readonly Action<MenuPage> build;
        private readonly bool isRoot;
        private readonly List<MenuFeature.Registration> listed;   // the top page (root, or the only mod's page): what it was made for
        private readonly List<MenuRow> rows = new List<MenuRow>();
        private readonly List<BaseUnityPlugin> owners = new List<BaseUnityPlugin>();
        private bool building, rebuilding;
        private static readonly HashSet<string> logged = new HashSet<string>();

        internal ToolkitMenuPage(UIPlayerBasedSandBoxMenuCanvas canvas, string title, BaseUnityPlugin owner, ModPlayer player, Action<MenuPage> build,
                                 bool isRoot, List<MenuFeature.Registration> listed = null)
            : base(GameFont.Clean(title))
        {
            this.canvas = canvas; this.owner = owner; this.player = player; this.build = build; this.isRoot = isRoot; this.listed = listed;
        }

        internal static ToolkitMenuPage Root(UIPlayerBasedSandBoxMenuCanvas canvas, ModPlayer player)
        {
            var regs = MenuFeature.ListedPages();
            // One mod on: its page is the root.
            if (regs.Count == 1) return new ToolkitMenuPage(canvas, regs[0].Title, regs[0].Owner, player, regs[0].Build, false, regs);
            return new ToolkitMenuPage(canvas, RootTitle, null, player, null, true, regs);
        }

        /// <summary>
        /// After an activation change: true when this top page would list other mods now, or this mod's page belongs to a
        /// mod that's no longer on. The menu then goes back to a fresh root.
        /// </summary>
        internal bool Stale()
        {
            if (listed == null) return owner != null && !MenuFeature.Listed(owner);
            var now = MenuFeature.ListedPages();
            if (now.Count != listed.Count) return true;
            for (int i = 0; i < now.Count; i++) if (!ReferenceEquals(now[i], listed[i])) return true;
            return false;
        }

        public override SandboxMenuItem[] GetMenu()
        {
            building = true;
            try { return BuildItems(); }
            finally { building = false; }
        }

        private SandboxMenuItem[] BuildItems()
        {
            rows.Clear(); owners.Clear();
            if (isRoot)
            {
                foreach (var reg in listed ?? MenuFeature.ListedPages())
                {
                    rows.Add(new MenuRow(MenuRowKind.SubMenu) { Label = reg.Title, Build = reg.Build });
                    owners.Add(reg.Owner);
                }
            }
            else if (build != null)
            {
                var page = new MenuPage(owner, player, title);
                Callbacks.Guard(owner, $"menu page '{title}'", () => build(page));
                foreach (var r in page.Rows) if (r != null) { rows.Add(r); owners.Add(owner); }
            }
            if (rows.Count == 0)
            {
                rows.Add(new MenuRow(MenuRowKind.Text) { Label = isRoot ? NoneOn : "Nothing here." });
                owners.Add(owner);
            }
            var items = new SandboxMenuItem[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                int k = i;
                items[i] = new SandboxMenuItemText(LabelOf(k), pc => Press(k));
            }
            return items;
        }

        private string LabelOf(int k) => GameFont.Clean(RawLabel(k));

        private string RawLabel(int k)
        {
            var r = rows[k]; var o = owners[k];
            string label = r.Label ?? "";
            switch (r.Kind)
            {
                case MenuRowKind.Toggle:
                    return label + ": " + (Callbacks.Guard(o, What(r), () => r.GetBool != null && r.GetBool(), false) ? "ON" : "OFF");
                case MenuRowKind.Choice:
                {
                    int n = r.Options?.Count ?? 0;
                    if (n == 0) return label;
                    int i = Mathf.Clamp(Callbacks.Guard(o, What(r), () => r.GetInt != null ? r.GetInt() : 0, 0), 0, n - 1);
                    return label + ": " + r.Options[i];
                }
                case MenuRowKind.Stepper:
                {
                    float v = Callbacks.Guard(o, What(r), () => r.GetFloat != null ? r.GetFloat() : 0f, 0f);
                    string text;
                    try { text = v.ToString(string.IsNullOrEmpty(r.Format) ? "0.0" : r.Format, CultureInfo.InvariantCulture); }
                    catch (FormatException) { text = v.ToString(CultureInfo.InvariantCulture); }
                    return label + ": " + text + (r.Suffix ?? "");
                }
                case MenuRowKind.SubMenu:
                case MenuRowKind.GamePage:
                    return label + "  >";
                default:
                    return label;
            }
        }

        private static string What(MenuRow r) => $"menu row '{r.Label}'";

        /// <summary>A press (pad A, mouse click). Read-only rows and text lines ignore it.</summary>
        private void Press(int k)
        {
            try
            {
                if (k < 0 || k >= rows.Count) return;
                var r = rows[k]; var o = owners[k];
                switch (r.Kind)
                {
                    case MenuRowKind.Button:
                        if (r.OnClick != null) Callbacks.Guard(o, What(r), r.OnClick);
                        RelabelAll();
                        break;
                    case MenuRowKind.Toggle:
                        if (r.ReadOnly || r.SetBool == null) return;
                        bool on = Callbacks.Guard(o, What(r), () => r.GetBool != null && r.GetBool(), false);
                        Callbacks.Guard(o, What(r), () => r.SetBool(!on));
                        RelabelAll();
                        break;
                    case MenuRowKind.Choice:
                        Move(k, 1);
                        break;
                    case MenuRowKind.Stepper:
                        // A mouse can only press, so a press at the top wraps to the bottom.
                        if (r.ReadOnly) return;
                        Step(r, o, 1, true);
                        RelabelAll();
                        break;
                    case MenuRowKind.SubMenu:
                        DisplayMenu(new ToolkitMenuPage(canvas, r.Label, o, player, r.Build, false));
                        break;
                    case MenuRowKind.GamePage:
                    {
                        var made = Callbacks.Guard<object>(o, What(r), () => r.MakeGamePage?.Invoke(player), null);
                        if (made is SandboxMenuBase menu) DisplayMenu(menu);
                        else if (made != null && logged.Add("gamepage " + r.Label))
                            ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(o)}] GamePage '{r.Label}' returned a {made.GetType().FullName}, not a SandboxMenuBase");
                        break;
                    }
                }
            }
            catch (Exception e) { Once("press", "A mods menu row failed: " + e); }
        }

        /// <summary>Left/right on a Choice or Stepper row (from <see cref="MenuRowMove"/>), or a press on a Choice.</summary>
        internal void Move(int k, int dir)
        {
            if (k < 0 || k >= rows.Count || dir == 0) return;
            var r = rows[k]; var o = owners[k];
            if (r.ReadOnly) return;
            if (r.Kind == MenuRowKind.Choice)
            {
                int n = r.Options?.Count ?? 0;
                if (n == 0 || r.SetInt == null) return;
                int cur = Callbacks.Guard(o, What(r), () => r.GetInt != null ? r.GetInt() : 0, 0);
                int next = ((cur + dir) % n + n) % n;
                Callbacks.Guard(o, What(r), () => r.SetInt(next));
            }
            else if (r.Kind == MenuRowKind.Stepper) Step(r, o, dir, false);
            else return;
            RelabelAll();
        }

        private static void Step(MenuRow r, BaseUnityPlugin o, int dir, bool wrap)
        {
            if (r.SetFloat == null) return;
            float min = Math.Min(r.Min, r.Max), max = Math.Max(r.Min, r.Max), step = Math.Abs(r.Step);
            if (step <= 0f) return;
            float v = Callbacks.Guard(o, What(r), () => r.GetFloat != null ? r.GetFloat() : min, min);
            float next = wrap && dir > 0 && v >= max - step * 0.001f ? min : Mathf.Clamp(v + dir * step, min, max);
            // Snap to the step grid from min (0.1 steps would drift), except at the ends.
            if (next > min && next < max) next = Mathf.Clamp(min + Mathf.Round((next - min) / step) * step, min, max);
            if (next != v) Callbacks.Guard(o, What(r), () => r.SetFloat(next));
        }

        /// <summary>
        /// ModMenu.Refresh: runs the build callback again (rows may come and go) and puts the cursor back on the row it
        /// was on, found by label, else at the same position, clamped. The game's own Refresh() selects the first row.
        /// </summary>
        internal void Rebuild()
        {
            // Not from inside the build callback (it would rebuild forever), nor twice at once.
            if (building || rebuilding || !canvas || !MenuCanvases.IsShowing(canvas, this)) return;
            rebuilding = true;
            try
            {
                var selected = canvas.GetSelected();
                var buttons = MenuCanvases.ButtonsOf(canvas);
                int oldIndex = -1;
                if (selected && buttons != null)
                    for (int i = 0; i < buttons.Count; i++) if (buttons[i] && buttons[i].gameObject == selected) { oldIndex = i; break; }
                string oldLabel = oldIndex >= 0 && oldIndex < rows.Count ? rows[oldIndex].Label : null;

                Refresh();   // SandboxMenuBase: DisplayMenu(this) again, which calls GetMenu and selects the first row

                if (oldIndex < 0)
                {
                    // The cursor was on the Back button, or nowhere: put it back as it was.
                    if (selected && selected.activeInHierarchy) canvas.SetSelected(selected);
                    return;
                }
                buttons = MenuCanvases.ButtonsOf(canvas);
                int n = Math.Min(buttons?.Count ?? 0, rows.Count);
                if (n == 0) return;
                int target = -1, distance = int.MaxValue;
                for (int i = 0; i < n; i++)
                    if (rows[i].Label == oldLabel && Math.Abs(i - oldIndex) < distance) { target = i; distance = Math.Abs(i - oldIndex); }
                if (target < 0) target = Mathf.Clamp(oldIndex, 0, n - 1);
                if (buttons[target]) canvas.SetSelected(buttons[target].gameObject);
            }
            finally { rebuilding = false; }
        }

        /// <summary>Rewrites every row's text from its getter, keeping the cursor where it is.</summary>
        internal void RelabelAll()
        {
            if (!canvas || !MenuCanvases.IsShowing(canvas, this)) return;
            var buttons = MenuCanvases.ButtonsOf(canvas);
            if (buttons == null) return;
            for (int i = 0; i < buttons.Count && i < rows.Count; i++) MenuCanvases.SetButtonText(buttons[i], LabelOf(i));
        }

        /// <summary>Text rows have no IUIMove; Choice and Stepper rows get one after every display (rows are new each time).</summary>
        internal void AttachMoves()
        {
            var buttons = MenuCanvases.ButtonsOf(canvas);
            if (buttons == null) return;
            for (int i = 0; i < buttons.Count && i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.ReadOnly || (r.Kind != MenuRowKind.Choice && r.Kind != MenuRowKind.Stepper) || !buttons[i]) continue;
                var go = buttons[i].gameObject;
                var move = go.GetComponent<MenuRowMove>();
                if (!move) move = go.AddComponent<MenuRowMove>();
                move.Page = this;
                move.Index = i;
            }
        }

        private static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }

    /// <summary>Left/right on a Choice or Stepper row: the player's event system sends IUIMove to the selected row's components.</summary>
    internal sealed class MenuRowMove : MonoBehaviour, IUIMove
    {
        internal ToolkitMenuPage Page;
        internal int Index;

        public void OnUIMove(AxisEventData axisEvent)
        {
            try
            {
                if (axisEvent == null || Page == null) return;
                int d = axisEvent.moveDir == MoveDirection.Right ? 1 : axisEvent.moveDir == MoveDirection.Left ? -1 : 0;
                if (d != 0) Page.Move(Index, d);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu left/right failed: " + e); }
        }

        public UIMoveDirectionHold GetHoldingButtonDirection() => UIMoveDirectionHold.None;
    }
}
