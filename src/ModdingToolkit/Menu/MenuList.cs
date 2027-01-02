using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// One item of a list (<see cref="MenuPage.AddList"/>): a row <c>[icon] [checkbox] label … columns [badge] value</c>. A
    /// plain data object the mod fills in its build; change it and call <see cref="ModMenu.Refresh"/> or
    /// <see cref="ModWindow.Refresh"/> to show the change. (0.4.7)
    /// </summary>
    public sealed class MenuListItem
    {
        private string key;

        public MenuListItem(string label) { Label = label ?? ""; }

        public string Label { get; set; }

        /// <summary>Stable id for the cursor and row reuse. Defaults to <see cref="Label"/>; set it when labels repeat (player names).</summary>
        public string Key
        {
            get => string.IsNullOrEmpty(key) ? Label : key;
            set => key = value;
        }

        /// <summary>The right slot: status and numbers only ("12/40", a price).</summary>
        public string Value { get; set; }

        /// <summary>Extra columns between the label and the value, matched to <see cref="MenuListOptions.Columns"/>. In a narrow view (the Tab menu, a docked window, split-screen) they show on the help line instead.</summary>
        public List<string> Columns { get; } = new List<string>();

        public ModIcon Icon { get; set; }
        public string Badge { get; set; }
        public Color? BadgeColor { get; set; }

        /// <summary>Dimmed with a "Locked" badge; presses are ignored.</summary>
        public bool Locked { get; set; }

        /// <summary>The mod's own "owned" mark: "Owned" in the value slot when the value is empty.</summary>
        public bool Owned { get; set; }

        /// <summary>The mod's selection, drawn highlighted (not the cursor).</summary>
        public bool Selected { get; set; }

        /// <summary>A small grey cross in a grid cell's top left corner, for something that doesn't work. Lists don't draw it. (0.7.0)</summary>
        public bool CrossMark { get; set; }

        /// <summary>Null: no checkbox. Otherwise a checkbox before the label; a press flips it, then onPick runs.</summary>
        public bool? Checked { get; set; }

        /// <summary>The help line's text while the item has the cursor or the mouse.</summary>
        public string Help { get; set; }

        /// <summary>A press opens this page (a "&gt;" in the value slot); Back returns to the list.</summary>
        public Action<MenuPage> SubPage { get; set; }

        /// <summary>Anything the mod wants to find again in onPick.</summary>
        public object Tag { get; set; }

        public override string ToString() => $"list item '{Label}'";
    }

    /// <summary>How a list shows (<see cref="MenuPage.AddList"/>). (0.4.7)</summary>
    public sealed class MenuListOptions
    {
        /// <summary>Header labels for the items' columns; empty: no header row.</summary>
        public List<string> Columns { get; } = new List<string>();

        /// <summary>
        /// Built-in search over label, columns and value: a field above the list that filters it as the player types (every
        /// word must match somewhere), with no rebuild of the page. Y on a pad opens it. Null: on from 30 items.
        /// </summary>
        public bool? Search { get; set; }

        /// <summary>The help text of the built-in search field. Null: "Type to search"; "": none. (0.9.0)</summary>
        public string SearchHelp { get; set; }

        /// <summary>The line shown when the list has no items.</summary>
        public string Empty { get; set; } = "Nothing here.";
    }

    /// <summary>How <see cref="MenuPage.AddIconGrid"/> draws its cells and what it reports. (0.7.0)</summary>
    public sealed class MenuIconGridOptions
    {
        /// <summary>Cells on a line; 0 fits as many as the width takes, and a larger number is cut to what fits.</summary>
        public int Columns { get; set; }

        /// <summary>
        /// In an <see cref="ModWindowSize.ExtraWide"/> window: up to this many cells on a line, made smaller than
        /// <see cref="CellSize"/> while they stay big enough to see, past the view's own limit of 6 (4 in a half of the screen).
        /// Never fewer than without it, and never more than <see cref="Columns"/> where that is set. 0 (the default): the view's
        /// own limit. Other windows ignore it. (0.8.0)
        /// </summary>
        public int MostColumns { get; set; }

        /// <summary>A cell's width and height, 60 to 300 (to 400 in an <see cref="ModWindowSize.ExtraWide"/> window, where each view has its own cap).</summary>
        public float CellSize { get; set; } = 150f;

        /// <summary>
        /// 0 (the default): off. Else cells are sized so that at least this many whole lines fill the view, never a part of
        /// one, with <see cref="CellSize"/> the largest they get. A view too short for them at 96 wide shows fewer; in split
        /// screen (a Wide window) at least two are asked.
        /// </summary>
        public int FitLines { get; set; }

        /// <summary>The cursor came to another item (not the mouse).</summary>
        public Action<MenuListItem> OnFocus { get; set; }

        /// <summary>X on a pad or F on the keyboard with the cursor on an item, or a right click on one.</summary>
        public Action<MenuListItem> OnOptions { get; set; }

        /// <summary>What the hints line calls <see cref="OnOptions"/>. (0.7.0)</summary>
        public string OptionsText { get; set; } = "Options";

        /// <summary>What an <see cref="ModWindowSize.ExtraWide"/> window's hint calls a press on a picture. (0.7.0)</summary>
        public string PickText { get; set; } = "Select";

        /// <summary>
        /// An <see cref="ModWindowSize.ExtraWide"/> window's name line while neither the mouse nor the cursor is on a cell; null
        /// (the default): empty. (0.7.0)
        /// </summary>
        public string RestText { get; set; }

        /// <summary>An item's picture, asked only when its cell is drawn and by <see cref="ModWindow.RedrawCells"/>. Null, or a null answer: the item's own <see cref="MenuListItem.Icon"/>.</summary>
        public Func<MenuListItem, ModIcon> Icon { get; set; }
    }

    /// <summary>What <see cref="MenuPage.AddSide"/> shows where its rows are on a page of their own. (0.8.0)</summary>
    public sealed class MenuSideOptions
    {
        /// <summary>The text of the row that opens the page in split screen, for example "Its colours". (0.8.0)</summary>
        public string Label { get; set; }

        /// <summary>In that row's right slot, for example the chosen paint's name. (0.8.0)</summary>
        public string Name { get; set; }

        /// <summary>The row's small picture. (0.8.0)</summary>
        public ModIcon Icon { get; set; }

        /// <summary>The panel's width beside the grid, 300 to 560, in the window's units. (0.8.0)</summary>
        public float Width { get; set; } = 420f;
    }

    /// <summary>What <see cref="MenuPage.AddColorWheel(string, UnityEngine.Color32, System.Action{UnityEngine.Color32}, System.Action{UnityEngine.Color32}, System.Action, MenuColorWheelOptions)"/> can show besides the wheel. (0.10.0)</summary>
    public sealed class MenuColorWheelOptions
    {
        /// <summary>The last colours, newest first, as squares to click; the pad's Y and the keyboard's Tab step through them. Up to 8, the rest is ignored. A quarter of the screen has no room for them. (0.10.0)</summary>
        public IList<Color32> Recent { get; set; }

        /// <summary>The line under the wheel for a colour, asked when the colour changes. Null, or a null answer: the hex code. (0.10.0)</summary>
        public Func<Color32, string> Name { get; set; }

        /// <summary>Over the colour the wheel started on. (0.10.0)</summary>
        public string BeforeText { get; set; } = "Before";

        /// <summary>Over the colour of now. (0.10.0)</summary>
        public string NowText { get; set; } = "Now";

        /// <summary>The button that takes the colour. (0.10.0)</summary>
        public string UseText { get; set; } = "Use this colour";

        /// <summary>The button that goes back without it. (0.10.0)</summary>
        public string BackText { get; set; } = "Back";
    }

    /// <summary>One chip of <see cref="MenuPage.AddChips"/> or of a search line. (0.7.0)</summary>
    public sealed class MenuChip
    {
        /// <summary><paramref name="id"/> null or empty: the text.</summary>
        public MenuChip(string id, string text)
        {
            Text = text ?? "";
            Id = string.IsNullOrEmpty(id) ? Text : id;
        }

        /// <summary>Stable id: the chip is reused by it, so the cursor stays on it.</summary>
        public string Id { get; }
        public string Text { get; set; }
        public ModIcon Icon { get; set; }
        /// <summary>A small number after the text; null: none.</summary>
        public int? Count { get; set; }
        /// <summary>Drawn filled: chosen.</summary>
        public bool On { get; set; }
        /// <summary>False: faint, and the cursor and presses pass it by.</summary>
        public bool Enabled { get; set; } = true;
        /// <summary>A small cross after the text: a press takes it away (the mod's doing).</summary>
        public bool Cross { get; set; }
        /// <summary>A press opens this page; Back returns to the chip.</summary>
        public Action<MenuPage> SubPage { get; set; }
        /// <summary>Anything the mod wants to find again in onPick.</summary>
        public object Tag { get; set; }

        public override string ToString() => $"chip '{Text}'";
    }

    /// <summary>How a text field behaves (<see cref="MenuPage.AddInput"/>). (0.4.7)</summary>
    public sealed class MenuInputOptions
    {
        public int MaxLength { get; set; } = 120;

        /// <summary>Digits, one leading '-' and one '.' only.</summary>
        public bool NumbersOnly { get; set; }

        /// <summary>Grey text in the empty field.</summary>
        public string Placeholder { get; set; }

        /// <summary>Returns an error for the help line, or null when the text is fine. set isn't called while there's an error.</summary>
        public Func<string, string> Validate { get; set; }

        /// <summary>Keeps valid text when the player leaves the field another way than Enter: another field, a press on another row, another page, the window closing. Esc and B still drop it, and so does text Validate refuses. With the game's on-screen keyboard only where its text can be read (1.2, in a world). (0.10.0)</summary>
        public bool KeepOnLeave { get; set; }
    }
}
