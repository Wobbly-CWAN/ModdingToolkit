using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// A kit window: built from the same rows as the Tab menu (<see cref="MenuPage"/>), drawn in one local player's view
    /// (<see cref="ModUI.OpenWindow(PluginBase, ModPlayer, string, Action{MenuPage}, Action{ModWindow}, ModWindowOptions)"/>).
    /// LB/RB (Q/E, or a click on a tab) switch tabs; B (Esc) goes back a page, and on a tab's top page closes the window.
    /// Main thread.
    /// </summary>
    public sealed class ModWindow : IDisposable
    {
        internal readonly List<ModWindowTab> Tabs;
        internal readonly ModWindowOptions Options;
        internal readonly Action<ModWindow> Done;
        internal KitWindowView View;
        internal int WantTab = -1;
        private string title;
        private bool ended;

        internal ModWindow(PluginBase mod, ModPlayer player, string title, IList<ModWindowTab> tabs, Action<ModWindow> done, ModWindowOptions options)
        {
            Mod = mod; Player = player; this.title = title ?? "";
            Tabs = new List<ModWindowTab>();
            if (tabs != null) foreach (var t in tabs) if (t != null) Tabs.Add(t);
            Done = done;
            Options = options ?? new ModWindowOptions();
            Active = true;
        }

        /// <summary>The mod that opened it.</summary>
        public PluginBase Mod { get; }
        /// <summary>The player whose view it's in; null for the main menu's window.</summary>
        public ModPlayer Player { get; }

        /// <summary>The title at the top. Setting it redraws the title only.</summary>
        public string Title
        {
            get => title;
            set { title = value ?? ""; View?.SetTitle(); }
        }

        /// <summary>True while it's open.</summary>
        public bool Active { get; private set; }
        /// <summary>Why it closed, once <see cref="Active"/> is false.</summary>
        public ModWindowEnd How { get; private set; }
        /// <summary>Why it couldn't open (with <see cref="How"/> = NotShown), else null.</summary>
        public string Error { get; private set; }

        /// <summary>The tab showing (0-based). Setting it switches tabs at the end of the frame and clears that tab's history.</summary>
        public int Tab
        {
            get => View != null ? View.TabIndex : Math.Max(0, WantTab);
            set { if (Active && Tabs.Count > 0) { WantTab = Math.Max(0, Math.Min(Tabs.Count - 1, value)); View?.MarkDirty(); } }
        }

        /// <summary>Builds the page showing again (queued and coalesced to the end of the frame). Rows are reused.</summary>
        public void Refresh() { if (Active) View?.MarkDirty(); }

        /// <summary>
        /// Asks <see cref="MenuIconGridOptions.Icon"/> again for the icon cells drawn now, without a rebuild, so the cursor stays:
        /// all of them, or with a <paramref name="tag"/> those of items whose <see cref="MenuListItem.Tag"/> equals it. (0.5.0)
        /// </summary>
        public void RedrawCells(object tag = null) { if (Active) View?.RedrawCells(tag); }

        /// <summary>Closes it (<see cref="How"/> = Closed). Safe to call again or after it closed.</summary>
        public void Close() => End(ModWindowEnd.Closed, null);

        /// <summary>Same as <see cref="Close"/>.</summary>
        public void Dispose() => Close();

        /// <summary>Ends it once: the view goes, then the mod's done runs (guarded).</summary>
        internal void End(ModWindowEnd how, string error)
        {
            if (ended) return;
            ended = true;
            Active = false;
            How = how;
            if (error != null) Error = error;
            KitWindows.Forget(this);   // first: the view's Destroy looks at the windows still open
            try { View?.Destroy(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Closing a kit window failed: " + e); }
            View = null;
            if (Done != null) Callbacks.Guard(Mod, $"window '{title}' done", () => Done(this));
        }
    }

    /// <summary>One tab of a window: a title (and an icon) on the tab strip, and its top page's build.</summary>
    public sealed class ModWindowTab
    {
        /// <summary>A tab with <paramref name="title"/>, built by <paramref name="build"/>.</summary>
        public ModWindowTab(string title, Action<MenuPage> build, ModIcon icon = null)
        {
            Title = title ?? "";
            Build = build;
            Icon = icon;
        }

        public string Title { get; }
        public Action<MenuPage> Build { get; }
        public ModIcon Icon { get; }
    }

    /// <summary>How a window opens. Set before opening; later changes aren't read.</summary>
    public sealed class ModWindowOptions
    {
        /// <summary>Where it sits in the player's view (centred by default).</summary>
        public ModWindowPlacement Placement { get; set; } = ModWindowPlacement.Centered;
        /// <summary>A centred window's size; a docked one is the Tab menu's size.</summary>
        public ModWindowSize Size { get; set; } = ModWindowSize.Large;
        /// <summary>The tab it opens on (0-based).</summary>
        public int Tab { get; set; }
        /// <summary>Rebuilds the page showing this often, in seconds; 0 (the default): only on <see cref="ModWindow.Refresh"/> and the rows' own changes.</summary>
        public float RefreshSeconds { get; set; }
        /// <summary>
        /// A fixed band under the rows with the chosen grid cell's <see cref="MenuListItem.Label"/> large and its
        /// <see cref="MenuListItem.Help"/> under it (the help line stays empty for cells). On pages with a grid; in a
        /// quarter of a split screen the name only. (0.5.0)
        /// </summary>
        public bool FocusLine { get; set; }

        /// <summary>The window's main action, in the footer beside the close button (which then reads "Cancel"). Toolkit-only for now (the custom game's Start).</summary>
        internal KitFooterAction Footer;
    }

    /// <summary>A window's main action in its footer: a button sized to its label, left of Cancel, at the end of the cursor's round through the rows.</summary>
    internal sealed class KitFooterAction
    {
        internal string Label;
        internal Action Press;
        /// <summary>Why it can't act now (it shows greyed, its help is the reason, a press does nothing), or null.</summary>
        internal Func<string> Reason;
        /// <summary>Its help line while it can act.</summary>
        internal string Help;
    }

    /// <summary>Where a window sits in the player's view. This enum may gain values.</summary>
    public enum ModWindowPlacement
    {
        /// <summary>In the middle of the view, over the world.</summary>
        Centered,
        /// <summary>At the right edge, where the Tab menu sits.</summary>
        DockedRight,
    }

    /// <summary>A centred window's size. This enum may gain values.</summary>
    public enum ModWindowSize
    {
        Large,
        Medium,
        Small,
    }

    /// <summary>Why a window closed. Later toolkits may add reasons.</summary>
    public enum ModWindowEnd
    {
        /// <summary>Not closed, or closed by an error.</summary>
        Failed = 0,
        /// <summary>The player closed it (B or Esc on a tab's top page, the pause button).</summary>
        ClosedByPlayer,
        /// <summary>The mod closed it.</summary>
        Closed,
        /// <summary>The game took the view away (the player's UI went, a cutscene).</summary>
        ClosedByGame,
        /// <summary>The player left (split-screen drop-out).</summary>
        PlayerLeft,
        /// <summary>The world unloaded.</summary>
        WorldUnloaded,
        /// <summary>It couldn't open (see <see cref="ModWindow.Error"/>).</summary>
        NotShown,
    }
}
