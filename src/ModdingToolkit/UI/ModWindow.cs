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
        internal readonly bool IconTabbed;   // its tabs are Options.IconTabs
        private string title;
        private bool ended;

        internal ModWindow(PluginBase mod, ModPlayer player, string title, IList<ModWindowTab> tabs, Action<ModWindow> done, ModWindowOptions options)
        {
            Mod = mod; Player = player; this.title = title ?? "";
            Tabs = new List<ModWindowTab>();
            Options = options ?? new ModWindowOptions();
            if (Options.IconTabs != null)
                foreach (var t in Options.IconTabs)
                    if (t != null) Tabs.Add(new ModWindowTab(t.Title, t.Build, t.Icon) { Id = t.Id, Dim = t.Dim });
            IconTabbed = Tabs.Count > 0;
            if (!IconTabbed && tabs != null) foreach (var t in tabs) if (t != null) Tabs.Add(t);
            Done = done;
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

        /// <summary>
        /// The <see cref="ModIconTab.Id"/> of the tab showing, to remember it and to come back to it (null with text tabs).
        /// Setting it works as <see cref="Tab"/>; an id no tab has does nothing. (0.7.0)
        /// </summary>
        public string TabId
        {
            get { int i = Tab; return i >= 0 && i < Tabs.Count ? Tabs[i].Id : null; }
            set
            {
                if (value == null) return;
                for (int i = 0; i < Tabs.Count; i++) if (Tabs[i].Id == value) { Tab = i; return; }
            }
        }

        /// <summary>Builds the page showing again (queued and coalesced to the end of the frame). Rows are reused.</summary>
        public void Refresh() { if (Active) View?.MarkDirty(); }

        /// <summary>
        /// Asks <see cref="MenuIconGridOptions.Icon"/> again for the icon cells drawn now, without a rebuild, so the cursor stays:
        /// all of them, or with a <paramref name="tag"/> those of items whose <see cref="MenuListItem.Tag"/> equals it. (0.7.0)
        /// </summary>
        public void RedrawCells(object tag = null) { if (Active) View?.RedrawCells(tag); }

        /// <summary>Closes it (<see cref="How"/> = Closed). Safe to call again or after it closed.</summary>
        public void Close() => End(ModWindowEnd.Closed, null);

        /// <summary>
        /// Takes the text being typed in this window, as Enter does: closing a window drops it otherwise, unless the field
        /// or the window keeps it (<see cref="MenuInputOptions.KeepOnLeave"/>, <see cref="ModWindowOptions.KeepTypedText"/>). False: the text isn't
        /// valid, and the field stays open. True when there was nothing to take. With the game's on-screen keyboard up, its
        /// text is taken when it's valid and the field ends either way.
        /// </summary>
        public bool KeepTyped() => View == null || KitField.KeepTyped(View);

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
            // Closed by the mod or the player: text a field keeps on leaving is taken while the window is still whole.
            if ((how == ModWindowEnd.Closed || how == ModWindowEnd.ClosedByPlayer) && View != null && KitField.EditingHost == View) KitField.Leave();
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
        internal string Id;   // an icon tab's
        internal Func<bool> Dim;
    }

    /// <summary>One icon tab of a window (<see cref="ModWindowOptions.IconTabs"/>). (0.7.0)</summary>
    public sealed class ModIconTab
    {
        /// <summary>A tab with the picture <paramref name="icon"/>, built by <paramref name="build"/>. <paramref name="id"/> null: the title.</summary>
        public ModIconTab(string id, string title, ModIcon icon, Action<MenuPage> build)
        {
            Title = title ?? "";
            Id = string.IsNullOrEmpty(id) ? Title : id;
            Icon = icon;
            Build = build;
        }

        public string Id { get; }
        /// <summary>Shown under the row of pictures while the tab is chosen.</summary>
        public string Title { get; }
        public ModIcon Icon { get; }
        public Action<MenuPage> Build { get; }

        /// <summary>
        /// Asked after each build of the page showing: while true the tab is drawn faint and LB/RB (Q/E) pass it by; a click
        /// still opens it. Null (the default): never. Set before opening. (0.7.0)
        /// </summary>
        public Func<bool> Dim { get; set; }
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
        /// quarter of a split screen the name only. (0.7.0)
        /// </summary>
        public bool FocusLine { get; set; }

        /// <summary>
        /// A row of square picture tabs instead of text tabs, with the chosen one's title under it. LB/RB and Q/E switch them,
        /// going round at the ends; when they don't all fit, the row slides to keep the chosen one in view. With these, the
        /// window is built from them: the build or tabs passed to <c>OpenWindow</c> may be null and aren't used. (0.7.0)
        /// </summary>
        public IList<ModIconTab> IconTabs { get; set; }

        /// <summary>What an <see cref="ModWindowSize.ExtraWide"/> window's hint calls Q/E and LB/RB. (0.7.0)</summary>
        public string TabsText { get; set; } = "Tabs";

        /// <summary>Tab closes it, except while the player types. (0.7.0)</summary>
        public bool TabCloses { get; set; }

        /// <summary>
        /// The share of the view's height left free under an <see cref="ModWindowSize.ExtraWide"/> window, 0 (the default) to
        /// 0.35; the keys' pill stands above it and the window takes no clicks there. A view too low for it leaves less. Read
        /// when the window lays out (it opens, or the view changes size). Other windows ignore it. (0.8.0)
        /// </summary>
        public float FreeBottom { get; set; }

        /// <summary><see cref="MenuInputOptions.KeepOnLeave"/> for every text field of this window. Search fields aren't meant. (0.10.0)</summary>
        public bool KeepTypedText { get; set; }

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
        /// <summary>Room for five 150 wide cells; in split screen as wide as Small, with icon grids at three columns. (0.7.0)</summary>
        Wide,
        /// <summary>
        /// For picture catalogues, with <see cref="ModWindowOptions.IconTabs"/>. A plate of the toolkit's own, nearly as high as
        /// the view and 1,520 wide at most (94 % of a split screen's view): the title, the search field with its chips and an x
        /// in one header line, the tabs, pinned chips, the pictures, the chosen one's name and help on a line under them, and
        /// the keys of the device in use on a pill below the window. Cells are sized to the view, at most
        /// <see cref="MenuIconGridOptions.CellSize"/> and the view's cap (200 and six across in a whole screen, 380 and four in a
        /// half, up to 280 and as many across as fit in a wide, low half, 240 and six in a quarter); the last line may be cut off. The cursor starts on the first picture. A docked window
        /// ignores it. (0.7.0)
        /// </summary>
        ExtraWide,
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
