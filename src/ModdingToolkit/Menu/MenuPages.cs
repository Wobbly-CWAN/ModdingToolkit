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
    /// </summary>
    internal sealed class ToolkitMenuPage : SandboxTextMenu
    {
        internal const string RootTitle = "Mods";
        internal const string NoneOn = "No mods are on in this world";
        internal const string NothingHere = "Nothing here.";

        private readonly UIPlayerBasedSandBoxMenuCanvas canvas;
        private readonly BaseUnityPlugin owner;
        private readonly PlayerController pc;
        private readonly Action<MenuPage> build;
        private readonly List<MenuFeature.Registration> listed;   // the root: the entries it was made for
        private bool building;

        internal bool IsRoot { get; }
        internal BaseUnityPlugin Owner => owner;
        /// <summary>The cursor's row (drawer and label) when another page was pushed over this one; Back puts it there again.</summary>
        internal string SavedCursor;
        /// <summary>Its lists' built-in searches, by list (kept while the page is on the menu's stack).</summary>
        internal readonly Dictionary<int, string> Queries = new Dictionary<int, string>();
        internal bool Building => building;

        internal ToolkitMenuPage(UIPlayerBasedSandBoxMenuCanvas canvas, string title, BaseUnityPlugin owner, PlayerController pc, Action<MenuPage> build)
            : base(GameFont.Clean(title))
        {
            this.canvas = canvas; this.owner = owner; this.pc = pc; this.build = build;
        }

        private ToolkitMenuPage(UIPlayerBasedSandBoxMenuCanvas canvas, PlayerController pc, List<MenuFeature.Registration> listed)
            : base(RootTitle)
        {
            this.canvas = canvas; this.pc = pc; this.listed = listed; IsRoot = true;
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

        /// <summary>The game's text menu makes no buttons for kit pages.</summary>
        public override SandboxMenuItem[] GetMenu() => new SandboxMenuItem[0];

        /// <summary>
        /// Runs the build (or lists the root's entries) and returns the rows; the text area's lines go to <paramref name="info"/>:
        /// every Info line, and the Text lines before the first row. A later Text is a note where it stands.
        /// </summary>
        internal List<RowSpec> BuildRows(List<string> info)
        {
            var rows = new List<RowSpec>();
            if (IsRoot)
            {
                var regs = listed ?? MenuFeature.ListedPages();
                var titles = new Dictionary<string, int>();
                foreach (var r in regs) { titles.TryGetValue(r.Title, out int n); titles[r.Title] = n + 1; }
                foreach (var r in regs)
                    rows.Add(new RowSpec(r.Owner, RowKind.Root)
                    {
                        Label = r.Title, Icon = r.Icon, Entry = r,
                        Value = titles[r.Title] > 1 ? Callbacks.Name(r.Owner) : null,   // two entries share a title: the mod's name tells them apart
                    });
                if (rows.Count == 0) info.Add(NoneOn);
                return rows;
            }
            if (build == null || building) { info.Add(NothingHere); return rows; }
            building = true;
            try { return KitBuild.Run(owner, Players.For(pc), title, build, null, info); }
            finally { building = false; }
        }
    }
}
