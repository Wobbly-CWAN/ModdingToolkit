using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The in-game mods menu: one per local player, on the game's Sandbox menu screen, in free-roam worlds only (never in arcade).
    /// Opens with the game's SandboxMenu action (R3 on a controller, Tab on the keyboard) or F2 (both set in the toolkit's config).
    /// It starts at a root list of entries: one per <see cref="Add(PluginBase, string, Action{MenuPage})"/> or
    /// <see cref="AddGamePage"/> call of each mod that's on in this world (see <see cref="WorldConfigFile.UseActivation(string)"/>).
    /// The root always shows, even with one entry. Back always goes up a page, and Back at the root closes the menu. On the
    /// keyboard the arrows move and change values, Enter presses, Page Up/Down scroll the text, Esc goes back (on the game's
    /// own pages too; at the root it closes), and the Sandbox key (Tab unless the player rebound it) or F2 closes. Labels are drawn with
    /// the game's font: characters it lacks show as '?'.
    /// </summary>
    public static class ModMenu
    {
        /// <summary>
        /// Adds a root entry. <paramref name="build"/> runs each time its page is shown, for the player who opened it. A mod can
        /// add several entries; one with the same mod and title replaces the earlier one.
        /// </summary>
        public static void Add(PluginBase mod, string title, Action<MenuPage> build) => MenuFeature.Add(mod, title, null, build, null);

        /// <summary>A root entry with an icon on its left (make the icon once, in a static field).</summary>
        public static void Add(PluginBase mod, string title, ModIcon icon, Action<MenuPage> build) => MenuFeature.Add(mod, title, icon, build, null);

        /// <summary>
        /// A root entry that's only listed while <paramref name="shown"/> says so: for a page that has nothing to show at times.
        /// shown is asked for the player whose list is drawn, again at <see cref="Refresh"/> and about once a second while their
        /// root list is on screen. A page already open stays when its entry hides (say there that there's nothing to show);
        /// Back leads to the list without it. Null: always shown. An error counts as shown. Keep it quick. (0.10.0)
        /// </summary>
        public static void Add(PluginBase mod, string title, ModIcon icon, Action<MenuPage> build, Func<ModPlayer, bool> shown)
            => MenuFeature.Add(mod, title, icon, build, null, shown);

        /// <summary>
        /// A root entry that does something instead of opening a page: a press closes the menu, then <paramref name="run"/>
        /// is called for the player who pressed it once the menu is gone. A null <paramref name="icon"/> draws the toolkit's
        /// default one. An entry with the same mod and title replaces the earlier one.
        /// </summary>
        public static void AddAction(PluginBase mod, string title, ModIcon icon, Action<ModPlayer> run)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            MenuFeature.AddAction(mod, title, icon, run);
        }

        /// <summary>
        /// <see cref="AddAction(PluginBase, string, ModIcon, Action{ModPlayer})"/> for an entry that's only listed while
        /// <paramref name="shown"/> says so. shown is asked for the player whose list is drawn, again at <see cref="Refresh"/>
        /// and about once a second while their root list is on screen. Null: always shown. An error counts as shown. Keep it quick. (0.10.0)
        /// </summary>
        public static void AddAction(PluginBase mod, string title, ModIcon icon, Action<ModPlayer> run, Func<ModPlayer, bool> shown)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            MenuFeature.AddAction(mod, title, icon, run, shown);
        }

        /// <summary>
        /// Advanced: a root entry that pushes one of the game's own Sandbox menus (a SandboxMenuBase from Sandbox.dll), made by
        /// <paramref name="make"/> for the player who pressed it. Typed object, so toolkit-only mods don't need the game DLLs.
        /// </summary>
        public static void AddGamePage(PluginBase mod, string title, Func<ModPlayer, object> make, ModIcon icon = null)
        {
            if (make == null) throw new ArgumentNullException(nameof(make));
            MenuFeature.Add(mod, title, icon, null, make);
        }

        public static bool IsOpen(ModPlayer player) => MenuFeature.IsOpen(player);
        public static void Open(ModPlayer player) => MenuFeature.Open(player);
        public static void Close(ModPlayer player) => MenuFeature.Close(player);

        /// <summary>
        /// Rebuilds the open page from its build callback (for a player, or everyone) at the end of this frame, so rows can
        /// appear or go, for example when host rules change. Rows are reused and the cursor stays on the same row: matched by
        /// label, else the same position. Use it after state changed from elsewhere; a row's own press already relabels the
        /// page. Calls from inside a build are ignored.
        /// </summary>
        public static void Refresh(ModPlayer player = null) => MenuFeature.Refresh(player);
    }

    /// <summary>
    /// The rows of a menu page, built for one player. Decide visibility and read-only state in the build callback from
    /// <see cref="Player"/> (for example <c>page.Player.CanChangeHostRules</c>). Getters relabel rows in place after a change.
    /// <para>
    /// A row is <c>[icon] [label] … [value]</c>: the label is always on the left, the right slot holds only status and numbers.
    /// The <c>Add…</c> members return a <see cref="MenuRow"/> handle for the label, value, icon, help line, badge, read-only
    /// state and a confirm question. A leading run of <see cref="Text"/> lines goes to the text area at the top of the page,
    /// as <see cref="Info"/> does; a later <see cref="Text"/> is a note where it stands.
    /// </para>
    /// </summary>
    public sealed class MenuPage
    {
        internal MenuPage(PluginBase owner, ModPlayer player, string title) { Owner = owner; Player = player; Title = title; }
        internal MenuPage(PluginBase owner, ModPlayer player, string title, ModWindow window) : this(owner, player, title) { Window = window; }
        internal PluginBase Owner { get; }
        internal readonly List<RowSpec> Rows = new List<RowSpec>();

        /// <summary>The player this page is built for; null on the main menu (the Custom Multiplayer Game window).</summary>
        public ModPlayer Player { get; }
        public string Title { get; }

        /// <summary>The window this page is in; null on the Tab menu and on the main menu's Custom Multiplayer Game window. (0.4.7)</summary>
        public ModWindow Window { get; }

        // ---- the rows every toolkit since 0.3 has (signatures never change) ----

        public void Button(string label, Action onClick) => AddButton(label, onClick);

        /// <summary>An arrow row "Label ‹ On ›": left sets Off, right sets On, a press flips it. Read-only rows are greyed and ignore presses.</summary>
        public void Toggle(string label, Func<bool> get, Action<bool> set, bool readOnly = false) => AddToggle(label, get, set, readOnly);

        /// <summary>An arrow row "Label ‹ option ›": left and right step and wrap, a press steps on.</summary>
        public void Choice(string label, IList<string> options, Func<int> get, Action<int> set, bool readOnly = false) => AddChoice(label, options, get, set, readOnly);

        /// <summary>An arrow row "Label ‹ 1.5x ›": left and right step, clamped to [min, max]; a press steps up and wraps to min at max.</summary>
        public void Stepper(string label, Func<float> get, Action<float> set, float step, float min, float max, string format = "0.0", string suffix = "", bool readOnly = false)
            => AddStepper(label, get, set, step, min, max, format, suffix, readOnly);

        /// <summary>A plain line of text: in the text area when it comes before every row, else a note where it stands.</summary>
        public void Text(string label) => Add(new RowSpec(this, RowKind.Text) { Label = label });

        /// <summary>Opens a sub-page; Back returns here.</summary>
        public void SubMenu(string label, Action<MenuPage> build) => AddSubMenu(label, build);

        /// <summary>
        /// Advanced: pushes one of the game's own Sandbox menus (a SandboxMenuBase from Sandbox.dll), made by <paramref name="make"/>
        /// for this player. Typed object so toolkit-only mods don't need the game DLLs. The Cheats Menu uses it for the spawner grid.
        /// </summary>
        public void GamePage(string label, Func<ModPlayer, object> make) => AddGamePage(label, make);

        // ---- 0.4.6 ----

        /// <summary>
        /// A line for the text area at the top of the page; each call adds a line. The area is as tall as its lines (a page
        /// without them has none), up to the space the rows leave or about a third of the page. When it's longer, the right
        /// stick scrolls it from any row (Back too), and so do Page Up/Down and the mouse wheel over it.
        /// </summary>
        public void Info(string text) => Add(new RowSpec(this, RowKind.Info) { Label = text ?? "" });

        /// <summary>A section heading: bold, with a rule under it. The cursor skips it.</summary>
        public MenuRow AddHeader(string text) => Add(new RowSpec(this, RowKind.Header) { Label = text });

        /// <summary>A wrapping paragraph where it stands. The cursor skips it.</summary>
        public MenuRow AddNote(string text) => Add(new RowSpec(this, RowKind.Note) { Label = text });

        /// <summary>A thin rule between rows. The cursor skips it.</summary>
        public MenuRow AddSeparator() => Add(new RowSpec(this, RowKind.Separator) { Label = "" });

        /// <summary>Long read-only text, <paramref name="lines"/> lines tall (2 to 20). The cursor stops on it; with the cursor there the right stick and Page Up/Down scroll it, and the wheel does over it.</summary>
        public MenuRow AddTextView(string text, int lines = 6) => Add(new RowSpec(this, RowKind.TextView) { Label = text, Lines = Mathf.Clamp(lines, 2, 20) });

        /// <summary>A button. Its right slot (<see cref="MenuRow.Value"/>) is empty unless you set it.</summary>
        public MenuRow AddButton(string label, Action onClick) => AddButton(label, null, onClick);

        /// <summary>A button with an icon before its label.</summary>
        public MenuRow AddButton(string label, ModIcon icon, Action onClick) => Add(new RowSpec(this, RowKind.Button) { Label = label, Icon = icon, OnClick = onClick });

        /// <summary>An arrow row "Label ‹ On ›": left sets Off, right sets On, a press flips it. <paramref name="readOnly"/> starts it greyed (<see cref="MenuRow.Enabled"/> false).</summary>
        public MenuRow AddToggle(string label, Func<bool> get, Action<bool> set, bool readOnly = false) => AddToggle(label, null, get, set, readOnly);

        public MenuRow AddToggle(string label, ModIcon icon, Func<bool> get, Action<bool> set, bool readOnly = false)
            => Add(new RowSpec(this, RowKind.Toggle) { Label = label, Icon = icon, GetBool = get, SetBool = set, Enabled = !readOnly });

        /// <summary>An arrow row "Label ‹ option ›": left and right step and wrap, a press steps on.</summary>
        public MenuRow AddChoice(string label, IList<string> options, Func<int> get, Action<int> set, bool readOnly = false) => AddChoice(label, null, options, get, set, readOnly);

        public MenuRow AddChoice(string label, ModIcon icon, IList<string> options, Func<int> get, Action<int> set, bool readOnly = false)
            => Add(new RowSpec(this, RowKind.Choice) { Label = label, Icon = icon, Options = options != null ? new List<string>(options) : new List<string>(), GetInt = get, SetInt = set, Enabled = !readOnly });

        /// <summary>An arrow row "Label ‹ 1.5x ›": left and right step, clamped to [min, max]; a press steps up and wraps to min at max.</summary>
        public MenuRow AddStepper(string label, Func<float> get, Action<float> set, float step, float min, float max,
                                  string format = "0.0", string suffix = "", bool readOnly = false)
            => AddStepper(label, null, get, set, step, min, max, format, suffix, readOnly);

        public MenuRow AddStepper(string label, ModIcon icon, Func<float> get, Action<float> set, float step, float min, float max,
                                  string format = "0.0", string suffix = "", bool readOnly = false)
            => Add(new RowSpec(this, RowKind.Stepper)
            {
                Label = label, Icon = icon, GetFloat = get, SetFloat = set, Step = step, Min = min, Max = max, Format = format, Suffix = suffix, Enabled = !readOnly,
            });

        /// <summary>Opens a sub-page (a "&gt;" in the right slot, after any <see cref="MenuRow.Value"/>); Back returns here.</summary>
        public MenuRow AddSubMenu(string label, Action<MenuPage> build) => AddSubMenu(label, null, build);

        public MenuRow AddSubMenu(string label, ModIcon icon, Action<MenuPage> build) => Add(new RowSpec(this, RowKind.SubMenu) { Label = label, Icon = icon, Build = build });

        /// <summary>Advanced: pushes one of the game's own Sandbox menus, as <see cref="GamePage"/>.</summary>
        public MenuRow AddGamePage(string label, Func<ModPlayer, object> make) => AddGamePage(label, null, make);

        public MenuRow AddGamePage(string label, ModIcon icon, Func<ModPlayer, object> make) => Add(new RowSpec(this, RowKind.GamePage) { Label = label, Icon = icon, MakeGamePage = make });


        // ---- 0.4.7 ----

        /// <summary>A checkbox row "[icon] Label … [x]": a press flips it. <paramref name="readOnly"/> starts it greyed.</summary>
        public MenuRow AddCheckbox(string label, Func<bool> get, Action<bool> set, bool readOnly = false) => AddCheckbox(label, null, get, set, readOnly);

        public MenuRow AddCheckbox(string label, ModIcon icon, Func<bool> get, Action<bool> set, bool readOnly = false)
            => Add(new RowSpec(this, RowKind.Checkbox) { Label = label, Icon = icon, GetBool = get, SetBool = set, Enabled = !readOnly });

        /// <summary>
        /// A slider snapped to <paramref name="step"/> from <paramref name="min"/>. step, min, max are in AddStepper's order. With
        /// <paramref name="commitOnRelease"/> the bar previews while held and <paramref name="set"/> runs once, with the snapped
        /// value, on release (the stick or arrow key let go, the mouse button up, or the cursor leaving the row); without it,
        /// set runs at most 10 times a second and only on a new step. On the keyboard the arrows step by one step.
        /// </summary>
        public MenuRow AddSlider(string label, Func<float> get, Action<float> set, float step, float min, float max,
                                 string format = "0.0", string suffix = "", bool readOnly = false, bool commitOnRelease = true)
            => AddSlider(label, null, get, set, step, min, max, format, suffix, readOnly, commitOnRelease);

        public MenuRow AddSlider(string label, ModIcon icon, Func<float> get, Action<float> set, float step, float min, float max,
                                 string format = "0.0", string suffix = "", bool readOnly = false, bool commitOnRelease = true)
            => Add(new RowSpec(this, RowKind.Slider)
            {
                Label = label, Icon = icon, GetFloat = get, SetFloat = set, Step = step, Min = min, Max = max, Format = format, Suffix = suffix,
                Enabled = !readOnly, CommitOnRelease = commitOnRelease,
            });

        /// <summary>
        /// A one-line text field "[icon] Label … [text]". A press starts typing: on the keyboard type, Enter keeps the text and
        /// Esc drops it; a pad opens the game's on-screen keyboard where the game has one for this view (the per-player one
        /// from game 1.2; the shared one on the main menu). <paramref name="set"/> runs only when
        /// <see cref="MenuInputOptions.Validate"/> passes; its error shows on the help line.
        /// </summary>
        public MenuRow AddInput(string label, Func<string> get, Action<string> set, MenuInputOptions options = null)
            => Add(new RowSpec(this, RowKind.Input) { Label = label, GetString = get, SetString = set, InputOptions = options ?? new MenuInputOptions() });

        /// <summary>
        /// Item rows, all of them, in order, with a header row for <see cref="MenuListOptions.Columns"/>. A press on an item:
        /// a locked item does nothing; a checkbox item flips <see cref="MenuListItem.Checked"/> first; an item with a
        /// <see cref="MenuListItem.SubPage"/> opens it; then <paramref name="onPick"/> runs (null: a read-only list, presses
        /// only open sub-pages). The handle's <see cref="MenuRow.Help"/> is the help of items without their own, and
        /// <see cref="MenuRow.Enabled"/> false greys every item. Long lists are shown in full: over 60 items only the rows
        /// in view are drawn and they're reused as the list scrolls, with the cursor kept on its item (by
        /// <see cref="MenuListItem.Key"/>) across scrolling and refreshes.
        /// </summary>
        public MenuRow AddList(IList<MenuListItem> items, Action<MenuListItem> onPick, MenuListOptions options = null)
            => Add(new RowSpec(this, RowKind.List)
            {
                Label = "", Items = items != null ? new List<MenuListItem>(items) : new List<MenuListItem>(), OnPick = onPick, ListOptions = options ?? new MenuListOptions(),
            });

        /// <summary>
        /// A search field the mod filters with itself, in its build (for example over data the host keeps). A press starts
        /// typing as in <see cref="AddInput"/>; <paramref name="set"/> runs with the text on Enter (or when the pad's
        /// on-screen keyboard completes), then the page rebuilds. A search that is the page's first row stays above the
        /// scrolling rows. Lists have their own built-in search (<see cref="MenuListOptions.Search"/>), which filters as
        /// the player types without a rebuild.
        /// </summary>
        public MenuRow AddSearch(Func<string> get, Action<string> set, string placeholder = "Search")
            => Add(new RowSpec(this, RowKind.Search)
            {
                Label = string.IsNullOrEmpty(placeholder) ? "Search" : placeholder, GetString = get, SetString = set,
                InputOptions = new MenuInputOptions { Placeholder = string.IsNullOrEmpty(placeholder) ? "Search" : placeholder, MaxLength = 60 },
            });

        /// <summary>
        /// As <see cref="AddSearch(Func{string}, Action{string}, string)"/>, with up to four <paramref name="chips"/> at the right
        /// of the field, on its line (more are left out). Left and right go from the field to them. (0.7.0)
        /// </summary>
        public MenuRow AddSearch(Func<string> get, Action<string> set, string placeholder, IList<MenuChip> chips, Action<MenuChip> onPick)
        {
            var row = AddSearch(get, set, placeholder);
            var spec = Rows[Rows.Count - 1];
            spec.ChipList = chips?.Where(c => c != null).Take(KitChips.MostOnSearch).ToList() ?? new List<MenuChip>();
            spec.OnChip = onPick;
            return row;
        }

        /// <summary>
        /// A line of chips: small buttons with a text, and if set a picture, a number and a cross, after a
        /// <paramref name="label"/> (null or empty: none). One line 48 high that slides to keep the cursor's chip in view, or
        /// with <paramref name="wrap"/> as many lines as they take. A press opens the chip's <see cref="MenuChip.SubPage"/>,
        /// else runs <paramref name="onPick"/>. Chips are reused by <see cref="MenuChip.Id"/>, so the cursor stays on its chip
        /// over a refresh. <paramref name="key"/> tells the page's chip lines apart, as in <see cref="AddCustom"/>. Lines of
        /// chips that have only pinned rows above them and a grid after them stay above the scrolling rows. (0.7.0)
        /// </summary>
        public MenuRow AddChips(string key, string label, IList<MenuChip> chips, Action<MenuChip> onPick, bool wrap = false)
        {
            var spec = new RowSpec(this, RowKind.Custom) { Label = key ?? "", CustomKey = "chips:" + key, CustomHeight = KitChipMath.Height, Chips = true, ChipLabel = label, ChipWrap = wrap };
            KitChips.Wire(spec, label, chips?.Where(c => c != null).ToList() ?? new List<MenuChip>(), onPick, wrap);
            return Add(spec);
        }

        /// <summary>
        /// Icon cells, 150x150 with 10 between them (the Sandbox menu's icon grid): the icon, the label under it,
        /// <see cref="MenuListItem.Value"/> as a price band at the top (or "Owned" for an owned item with no value), the
        /// badge in the top corner. <paramref name="columns"/> 0 fits as many as the width takes. Arrows and the pad move in
        /// two directions. A press works as on a list item (Locked does nothing, Checked flips, SubPage opens, then
        /// <paramref name="onPick"/>). Long grids recycle their lines as lists do. <paramref name="options"/>: the
        /// <see cref="MenuListOptions.Empty"/> line; a grid has no search field and no column header yet (Search and Columns are ignored).
        /// </summary>
        public MenuRow AddGrid(IList<MenuListItem> items, Action<MenuListItem> onPick, int columns = 0, MenuListOptions options = null)
            => Add(new RowSpec(this, RowKind.Grid)
            {
                Label = "", Items = items != null ? new List<MenuListItem>(items) : new List<MenuListItem>(), OnPick = onPick, ListOptions = options ?? new MenuListOptions { Search = false },
                GridColumns = Math.Max(0, columns),
            });

        /// <summary>
        /// A grid of pictures without labels, for long sets: as <see cref="AddGrid"/>, but only the cells in view are ever drawn.
        /// Several on one page (a header each) work as one: up and down go from grid to grid in the same column. The locked
        /// state, badge, value and checkbox of an item show as in a grid. (0.7.0)
        /// </summary>
        public MenuRow AddIconGrid(IList<MenuListItem> items, Action<MenuListItem> onPick, MenuIconGridOptions options = null)
        {
            var o = options ?? new MenuIconGridOptions();
            return Add(new RowSpec(this, RowKind.Grid)
            {
                Label = "", Items = items != null ? new List<MenuListItem>(items) : new List<MenuListItem>(), OnPick = onPick, ListOptions = new MenuListOptions { Search = false },
                GridColumns = Math.Max(0, o.Columns), IconOptions = o,
            });
        }

        /// <summary>
        /// The mod's own Unity UI in a block <paramref name="height"/> tall, across the row's full width. <paramref name="create"/>
        /// runs once with the block's RectTransform and stays drawn while a row with this <paramref name="key"/> stays on the
        /// page (rebuilds reuse it); <paramref name="update"/>, if given, runs on every build after that. Selectables the mod
        /// adds take the cursor: up and down lead in and out of the block in reading order, left and right move along a line
        /// (a Selectable the mod set to Explicit navigation keeps its own). No Canvas inside: the game's navigation stays
        /// within one canvas, so a Canvas the mod adds is removed (logged once). <see cref="MenuRow.Enabled"/> false greys the
        /// block and the cursor skips it. (0.4.7)
        /// </summary>
        public MenuRow AddCustom(string key, float height, Action<RectTransform> create, Action<RectTransform> update = null)
            => Add(new RowSpec(this, RowKind.Custom)
            {
                Label = key ?? "", CustomKey = key ?? "", CustomHeight = float.IsNaN(height) ? 1f : Mathf.Clamp(height, 1f, 4000f), CustomCreate = create, CustomUpdate = update,
            });

        /// <summary>
        /// A grid of colour squares to pick from, with the pad, keys or mouse. <paramref name="onPick"/> gets the index of the
        /// colour pressed. The square with the cursor (or the mouse) has a white frame, and the one
        /// <see cref="MenuSwatchOptions.Selected"/> names has a tick, read every frame, so no rebuild is needed after a pick.
        /// <paramref name="key"/> tells the page's swatch rows apart, as in <see cref="AddCustom"/>. <see cref="MenuSwatchOptions.Side"/>
        /// puts up to three buttons beside the squares. (0.7.0)
        /// </summary>
        public MenuRow AddSwatches(string key, IList<Color32> colors, Action<int> onPick, MenuSwatchOptions options = null)
        {
            var o = options ?? new MenuSwatchOptions();
            var list = colors != null ? new List<Color32>(colors) : new List<Color32>();
            int columns = Mathf.Clamp(o.Columns, 1, 16), lines = Math.Max(1, (list.Count + columns - 1) / columns);
            var side = o.Side?.Where(a => a != null).Take(KitSwatches.MostSide).ToList() ?? new List<MenuSwatchAction>();
            var spec = new RowSpec(this, RowKind.Custom) { Label = key ?? "", CustomKey = "swatches:" + key, CustomHeight = KitSwatches.Height(lines, side.Count) };
            KitSwatches.Wire(spec, list, onPick, o, side);
            return Add(spec);
        }

        /// <summary>
        /// A colour wheel with a light bar, for a page of its own, in a window (<see cref="ModUI"/>; on the Tab menu a note says
        /// so instead). It holds its player's input from the moment the page shows: the left stick or D-pad (arrows) moves the
        /// dot, LT / RT or LB / RB (Q / E) change the light, the mouse drags either. <paramref name="change"/> runs each time the
        /// colour changes; A (Enter, "Use this colour") runs <paramref name="take"/>; B (Esc, "Back") runs
        /// <paramref name="back"/>. After either the window goes back a page, as B does; a mod that shows something else on the
        /// same page instead calls <see cref="ModWindow.Refresh"/> in the callback. It starts at <paramref name="before"/>,
        /// shown beside the colour of now. It's as big as the page lets it be. Other players' windows go on working. (0.7.0)
        /// </summary>
        public MenuRow AddColorWheel(string key, Color32 before, Action<Color32> change, Action<Color32> take, Action back)
            => AddColorWheel(key, before, change, take, back, null);

        /// <summary>
        /// <see cref="AddColorWheel(string, Color32, Action{Color32}, Action{Color32}, Action)"/> with the last colours, a name
        /// line and the block's texts in <paramref name="options"/> (null: none of them). (0.10.0)
        /// </summary>
        public MenuRow AddColorWheel(string key, Color32 before, Action<Color32> change, Action<Color32> take, Action back, MenuColorWheelOptions options)
        {
            if (!(KitHost.BuildingHost is KitWindowView)) return AddNote("The colour wheel opens in a window.");
            if (inSide || sidePage) return RefuseSide("AddColorWheel");
            var spec = new RowSpec(this, RowKind.Custom) { Label = key ?? "", CustomKey = "wheel:" + key, CustomHeight = KitColourWheel.Height };
            KitColourWheel.Wire(spec, KitHost.BuildingHost, before, change, take, back, options ?? new MenuColorWheelOptions());
            return Add(spec);
        }

        /// <summary>
        /// Rows that go with the page's grid, built by <paramref name="build"/>. In an <see cref="ModWindowSize.ExtraWide"/> window
        /// with the whole screen to itself they're in a panel right of the grid,
        /// <see cref="MenuSideOptions.Width"/> wide; elsewhere (split screen, other windows, the Tab menu) a row labelled
        /// <see cref="MenuSideOptions.Label"/> opens them on a page of their own, and Back returns. Buttons, sub-menu rows,
        /// headers, notes, swatches, chips and custom blocks can be there; any other row becomes a note saying it can't.
        /// Call it after the page's texts: a text added later moves from the text area to a note in split screen.
        /// One call a page; a second one is ignored. (0.8.0)
        /// </summary>
        public void AddSide(MenuSideOptions options, Action<MenuPage> build)
        {
            if (sideAdded)
            {
                if (sideLogged.Add(Callbacks.Name(Owner) + "/" + Title))
                    ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(Owner)}] the page '{Title}' called AddSide twice; the second call is ignored");
                return;
            }
            if (build == null) return;
            sideAdded = true;
            var o = options ?? new MenuSideOptions();
            var host = KitHost.BuildingHost;
            if (host != null && host.SideRoom)
            {
                inSide = true;
                sideWidth = Mathf.Clamp(o.Width, 300f, 560f);
                try { Callbacks.Guard(Owner, $"the side rows of '{Title}'", () => build(this)); }
                finally { inSide = false; }
                return;
            }
            var row = AddSubMenu(o.Label ?? "", o.Icon, p =>
            {
                p.sidePage = true; p.sideAdded = true;   // its own page takes the same rows as the panel
                build(p);
            });
            row.Value = o.Name;
            var door = Rows[Rows.Count - 1];
            door.SideDoor = true;
            door.Pinned = host != null && host.SidePins;
        }

        private bool inSide, sidePage;
        private float sideWidth;

        private MenuRow RefuseSide(string what)
        {
            if (sideLogged.Add(Callbacks.Name(Owner) + "/" + Title + "/" + what))
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(Owner)}] the page '{Title}': {what} can't be in the side panel; a note is there instead");
            return Add(new RowSpec(this, RowKind.Note) { Label = "This row can't be in the side panel." });
        }

        private bool sideAdded;
        private static readonly HashSet<string> sideLogged = new HashSet<string>();

        private MenuRow Add(RowSpec spec)
        {
            if (inSide || sidePage)
            {
                var k = spec.Kind;
                if (k != RowKind.Button && k != RowKind.SubMenu && k != RowKind.Header && k != RowKind.Note && k != RowKind.Custom) return RefuseSide("a " + k + " row");
                if (inSide) { spec.Side = true; spec.SideWidth = sideWidth; }
            }
            Rows.Add(spec);
            return spec.Handle;
        }
    }

    internal enum RowKind { Button, Toggle, Choice, Stepper, Text, SubMenu, GamePage, Header, Note, Separator, TextView, Root, Info, Checkbox, Slider, Input, List, Item, ListHeader,
        Search, Grid, Cell, ListBody, Custom }

    /// <summary>What a build asked for, one per row. The public handle (<see cref="MenuRow"/>) reads and writes it.</summary>
    /// <summary>How <see cref="MenuPage.AddSwatches"/> looks and answers. (0.7.0)</summary>
    public sealed class MenuSwatchOptions
    {
        /// <summary>Squares on a line, 1 to 16. In a narrow view they get smaller, not fewer.</summary>
        public int Columns { get; set; } = 8;

        /// <summary>The index of the colour in use (it gets a tick), -1 for none. Asked every frame.</summary>
        public Func<int> Selected { get; set; }

        /// <summary>The cursor or the mouse came to the colour with this index.</summary>
        public Action<int> OnFocus { get; set; }

        /// <summary>Neither the cursor nor the mouse is on a colour any more (also when the row goes).</summary>
        public Action OnLeave { get; set; }

        /// <summary>
        /// Buttons in a column beside the squares, at most three (more are left out); null: none. The squares are narrower
        /// then, and the cursor goes right from a line's last square to the button beside it. (0.7.0)
        /// </summary>
        public IList<MenuSwatchAction> Side { get; set; }
    }

    /// <summary>One button of <see cref="MenuSwatchOptions.Side"/>: a picture and a label. (0.7.0)</summary>
    public sealed class MenuSwatchAction
    {
        /// <summary>The text on it, on at most two lines.</summary>
        public string Label { get; set; }

        /// <summary>The picture left of the text.</summary>
        public ModIcon Icon { get; set; }

        /// <summary>Runs on a press, when <see cref="SubPage"/> is null.</summary>
        public Action OnPress { get; set; }

        /// <summary>A press opens this page, titled <see cref="Label"/>, as a sub-menu row does.</summary>
        public Action<MenuPage> SubPage { get; set; }
    }

    internal sealed class RowSpec
    {
        internal RowSpec(MenuPage page, RowKind kind) : this(page?.Owner, kind) { }

        internal RowSpec(PluginBase owner, RowKind kind)
        {
            Owner = owner; Kind = kind;
            Handle = new MenuRow(this);
        }

        internal readonly PluginBase Owner;
        internal RowKind Kind;
        internal readonly MenuRow Handle;
        internal string Label, Value, Help, Badge, Confirm, Format, Suffix;
        internal Color? BadgeColor;
        internal ModIcon Icon;
        internal bool Enabled = true;
        internal int Lines;
        internal Action OnClick;
        internal Func<bool> GetBool; internal Action<bool> SetBool;
        internal List<string> Options; internal Func<int> GetInt; internal Action<int> SetInt;
        internal Func<float> GetFloat; internal Action<float> SetFloat; internal float Step, Min, Max;
        internal Action<MenuPage> Build;
        internal Func<ModPlayer, object> MakeGamePage;
        internal MenuFeature.Registration Entry;   // a root entry
        internal bool Asking;                      // a Confirm question is up
        internal RowSpec Next;                     // this row on its page's next rebuild, while its question was up
        // ---- 0.4.7 ----
        internal bool CommitOnRelease;             // a slider
        internal Func<string> GetString; internal Action<string> SetString; internal MenuInputOptions InputOptions;   // an input
        internal List<MenuListItem> Items; internal Action<MenuListItem> OnPick; internal MenuListOptions ListOptions;   // a list
        internal MenuListItem Item; internal RowSpec ListSpec;   // an item, and the list it came from
        internal List<string> Columns;             // a list's header row, or an item's columns
        internal string Error;                     // an input's last validation error (the help line shows it)
        // ---- 0.4.7 phase B ----
        internal int GridColumns;                  // a grid: its columns, 0 to fit the width
        internal MenuIconGridOptions IconOptions;  // an icon grid (a Grid with these)
        internal KitListState ListState;           // a list's or grid's body and its built-in search (KitList.cs)
        internal Action<string> Live;              // a search field: runs on every change while typing (the built-in search)
        internal bool Pinned;                      // a first-row search field, or chips before a grid: drawn above the scrolling rows
        internal bool Chips;                       // a line of chips (a custom block)
        // ---- 0.8.0 ----
        internal bool Side;                        // a row of the side panel (MenuPage.AddSide)
        internal float SideWidth;                  // and the panel's width
        internal bool SideDoor;                    // the row that opens the side rows' page where there's no panel
        internal string ChipLabel; internal bool ChipWrap;   // its name and whether it takes as many lines as it needs
        internal List<MenuChip> ChipList; internal Action<MenuChip> OnChip;   // a search line's chips
        internal string CustomKey; internal float CustomHeight; internal Action<RectTransform> CustomCreate, CustomUpdate;   // a custom block
        internal Action<KitHost, RectTransform, bool> CustomTick;   // every frame: the host, the block, nothing is over the page
        internal KitBlockState CustomState;                          // carried over to the next build's spec with the block

        /// <summary>Set while drawn: the row view (KitRowView) that shows this spec. Typed object so this class needs no kit types.</summary>
        internal object View;
        /// <summary>True once the page was built again or left: the handle's setters do nothing from then on.</summary>
        internal bool Expired;

        internal string What => $"menu row '{Label}'";

        /// <summary>The key rows are matched by between builds and the cursor is kept on: the label, or an item's Key.</summary>
        internal string ReuseLabel => (Kind == RowKind.Item || Kind == RowKind.Cell) && Item != null ? KitCursorKey.Item.ToString() + Item.Key : Kind == RowKind.Custom ? KitCursorKey.Custom.ToString() + CustomKey : Label;
    }
}
