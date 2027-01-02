using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// One page of the mods menu on the game's Sandbox screen: the root (one entry per registration of a mod that's on in this
    /// world) or a mod's page, built for one player. It gives the game's text menu no buttons: the kit (<see cref="KitPageView"/>)
    /// draws its rows into the same list after the game has shown the page, and the build callback runs each time the page
    /// is shown or refreshed. Text goes through <see cref="GameFont.Clean"/>.
    /// <para>The game sees a plain <c>SandboxTextMenu</c> with no items (<see cref="Menu"/>); the page is found from it through a
    /// table keyed on the game object (<see cref="Of"/>). Composition, not a subclass: on Game Pass a subclass of the game's
    /// generic menu class would need class injection. The table keeps only the pages a Sandbox screen can still show.</para>
    /// </summary>
    internal sealed class ToolkitMenuPage
    {
        internal const string RootTitle = "Mods";
        internal const string NoneOn = "No mods are on in this world";
        internal const string NothingNow = "Nothing to show here right now.";
        internal const string NothingHere = "Nothing here.";
        internal const string HostWithoutToolkit = "This host doesn't have ModdingToolkit, so mods can't be switched on here.";

        internal static bool? ForceHostLacksToolkit;   // KitProbe only
        internal static bool HostLacksToolkit() => ForceHostLacksToolkit ?? (NetFeature.IsOnlineClient() && NetFeature.HostToolkit() == PeerState.Absent);

        private static readonly Dictionary<object, ToolkitMenuPage> pages = new Dictionary<object, ToolkitMenuPage>();

        /// <summary>What the game shows and keeps in its history: a text menu with no items, titled as the page.</summary>
        internal readonly SandboxTextMenu Menu;
        internal string Title => Menu.title;

        private readonly UIPlayerBasedSandBoxMenuCanvas canvas;
        private readonly PluginBase owner;
        private readonly PlayerController pc;
        private readonly Action<MenuPage> build;
        private readonly List<MenuFeature.Registration> listed;   // the root: the entries it was made for
        private bool building;
        private List<MenuFeature.Registration> drawn;                // the root: those of them its last draw showed
        /// <summary>The root: the entry last opened from it, until the next draw puts the cursor by it.</summary>
        internal MenuFeature.Registration CursorEntry;

        internal bool IsRoot { get; }
        internal PluginBase Owner => owner;
        /// <summary>The cursor's row (drawer and label) when another page was pushed over this one; Back puts it there again.</summary>
        internal string SavedCursor;
        /// <summary>Its lists' built-in searches, by list (kept while the page is on the menu's stack).</summary>
        internal readonly Dictionary<int, string> Queries = new Dictionary<int, string>();
        internal bool Building => building;
        /// <summary>Where the cursor was in the page's grid and in its side rows.</summary>
        internal readonly KitSideCursor Side = new KitSideCursor();

        internal ToolkitMenuPage(UIPlayerBasedSandBoxMenuCanvas canvas, string title, PluginBase owner, PlayerController pc, Action<MenuPage> build)
        {
            Menu = new SandboxTextMenu(GameFont.Clean(title));
            this.canvas = canvas; this.owner = owner; this.pc = pc; this.build = build;
            Add(this);
        }

        private ToolkitMenuPage(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc, List<MenuFeature.Registration> listed)
        {
            Menu = new SandboxTextMenu(RootTitle);
            this.canvas = canvas; this.pc = pc; this.listed = listed; IsRoot = true;
            Add(this);
        }

        /// <summary>The kit page a game menu stands for, or null for the game's own menus.</summary>
        internal static ToolkitMenuPage Of(SandboxMenuBase menu)
            => menu != null && pages.TryGetValue(GameRef.Key(menu), out var page) ? page : null;

        // A new page drops the pages no Sandbox screen shows or keeps in its history any more, so the table stays small.
        private static void Add(ToolkitMenuPage page)
        {
            if (pages.Count > 0)
            {
                var live = new HashSet<object>();
                foreach (var m in MenuCanvases.ShownMenus()) live.Add(GameRef.Key(m));
                var gone = new List<object>();
                foreach (var k in pages.Keys) if (!live.Contains(k)) gone.Add(k);
                foreach (var k in gone) pages.Remove(k);
            }
            pages[GameRef.Key(page.Menu)] = page;
        }

        /// <summary>The root list: always shown, even with one entry.</summary>
        internal static ToolkitMenuPage Root(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc) => new ToolkitMenuPage(canvas, pc, MenuFeature.ListedPages());

        /// <summary>
        /// After an activation change: true when this root would list other entries now, or this mod's page belongs to a mod
        /// that's no longer on. The menu then goes back to a fresh root.
        /// </summary>
        internal bool Stale()
        {
            if (!IsRoot) return owner != null && !MenuFeature.Listed(owner);
            var now = MenuFeature.ListedPages();
            if (now.Count != listed.Count) return true;
            for (int i = 0; i < now.Count; i++) if (!ReferenceEquals(now[i], listed[i])) return true;
            return false;
        }

        /// <summary>The root: its entries' shown callbacks answer differently from its last draw.</summary>
        internal bool ShownChanged() => IsRoot && drawn != null && MenuEntryRules.Changed(drawn, MenuFeature.Shown(listed, Players.For(pc)));

        /// <summary>
        /// Runs the build (or lists the root's entries) and returns the rows; the text area's lines go to <paramref name="info"/>:
        /// every Info line, and the Text lines before the first row. A later Text is a note where it stands.
        /// </summary>
        internal List<RowSpec> BuildRows(List<string> info)
        {
            var rows = new List<RowSpec>();
            if (IsRoot)
            {
                // Without this line a cheat mod's rows would go without a word.
                var mode = GameModeFeature.State;
                if (mode != null)
                    info.Add(Net.IsOnlineClient ? GameModeTexts.MenuJoined(mode.Name)
                        : ModCheats.On ? GameModeTexts.MenuHostCheatsOn(mode.Name, mode.OwnerName)
                        : GameModeTexts.RunningLine(mode.Name, mode.OwnerName));
                var regs = drawn = MenuFeature.Shown(listed, Players.For(pc));
                // Back from the page of an entry that has hidden since: the cursor goes to its neighbour.
                var nearest = CursorEntry == null ? null : MenuEntryRules.Nearest(listed, regs, CursorEntry);
                CursorEntry = null;
                var titles = new Dictionary<string, int>();
                foreach (var r in regs) { titles.TryGetValue(r.Title, out int n); titles[r.Title] = n + 1; }
                foreach (var r in regs)
                    rows.Add(new RowSpec(r.Owner, RowKind.Root)
                    {
                        Label = r.Title, Icon = r.Icon, Entry = r,
                        Value = titles[r.Title] > 1 ? Callbacks.Name(r.Owner) : null,   // two entries share a title: the mod's name tells them apart
                    });
                if (nearest != null && KitHost.BuildingHost != null) KitHost.BuildingHost.FocusNext = rows[regs.IndexOf(nearest)];
                // Mods that are on and only hide their entries aren't "none on".
                if (rows.Count == 0) info.Add(listed.Count > 0 ? NothingNow : NoneOn);
                if (listed.Count == 0 && HostLacksToolkit())
                    info.Add(HostWithoutToolkit);
                return rows;
            }
            if (build == null || building) { info.Add(NothingHere); return rows; }
            building = true;
            try { return KitBuild.Run(owner, Players.For(pc), Title, build, null, info); }
            finally { building = false; }
        }
    }
}
