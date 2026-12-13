using System;
using System.Collections.Generic;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// The in-game mods menu: one per local player, on the game's Sandbox menu screen, in free-roam worlds only (never in arcade).
    /// Opens with the game's SandboxMenu action (R3 on a controller, Tab on the keyboard) or F2 (both set in the toolkit's config).
    /// The root lists the mods that added a page and are on in this world (see <see cref="WorldConfigFile.UseActivation(string)"/>);
    /// it's skipped when only one is listed. Labels are drawn with the game's font: characters it lacks show as '?'.
    /// </summary>
    public static class ModMenu
    {
        /// <summary>Adds a mod's page. <paramref name="build"/> runs each time the page is shown, for the player who opened it.</summary>
        public static void Add(BaseUnityPlugin mod, string title, Action<MenuPage> build) => MenuFeature.Add(mod, title, build);

        public static bool IsOpen(ModPlayer player) => MenuFeature.IsOpen(player);
        public static void Open(ModPlayer player) => MenuFeature.Open(player);
        public static void Close(ModPlayer player) => MenuFeature.Close(player);

        /// <summary>
        /// Rebuilds the open page from its build callback (for a player, or everyone), so rows can appear or go, for example
        /// when host rules change. The cursor stays on the same row: matched by label, else the same position. Use it after
        /// state changed from elsewhere; a row's own press already relabels the page.
        /// </summary>
        public static void Refresh(ModPlayer player = null) => MenuFeature.Refresh(player);
    }

    /// <summary>
    /// The rows of a menu page, built for one player. Decide visibility and read-only state in the build callback from
    /// <see cref="Player"/> (for example <c>page.Player.CanChangeHostRules</c>). Getters relabel rows in place after a change.
    /// </summary>
    public sealed class MenuPage
    {
        internal MenuPage(BaseUnityPlugin owner, ModPlayer player, string title) { Owner = owner; Player = player; Title = title; }
        internal BaseUnityPlugin Owner { get; }
        internal readonly List<MenuRow> Rows = new List<MenuRow>();

        /// <summary>The player this page is built for.</summary>
        public ModPlayer Player { get; }
        public string Title { get; }

        public void Button(string label, Action onClick) => Rows.Add(new MenuRow(MenuRowKind.Button) { Label = label, OnClick = onClick });

        /// <summary>"Label: ON/OFF". Read-only rows show the value and ignore presses.</summary>
        public void Toggle(string label, Func<bool> get, Action<bool> set, bool readOnly = false)
            => Rows.Add(new MenuRow(MenuRowKind.Toggle) { Label = label, GetBool = get, SetBool = set, ReadOnly = readOnly });

        /// <summary>"Label: option", cycling through the options.</summary>
        public void Choice(string label, IList<string> options, Func<int> get, Action<int> set, bool readOnly = false)
            => Rows.Add(new MenuRow(MenuRowKind.Choice) { Label = label, Options = new List<string>(options), GetInt = get, SetInt = set, ReadOnly = readOnly });

        /// <summary>"Label: 1.5x" with − and + (left/right on a controller), clamped to [min, max].</summary>
        public void Stepper(string label, Func<float> get, Action<float> set, float step, float min, float max, string format = "0.0", string suffix = "", bool readOnly = false)
            => Rows.Add(new MenuRow(MenuRowKind.Stepper) { Label = label, GetFloat = get, SetFloat = set, Step = step, Min = min, Max = max, Format = format, Suffix = suffix, ReadOnly = readOnly });

        /// <summary>A plain line of text.</summary>
        public void Text(string label) => Rows.Add(new MenuRow(MenuRowKind.Text) { Label = label });

        /// <summary>Opens a sub-page; Back returns here.</summary>
        public void SubMenu(string label, Action<MenuPage> build) => Rows.Add(new MenuRow(MenuRowKind.SubMenu) { Label = label, Build = build });

        /// <summary>
        /// Advanced: pushes one of the game's own Sandbox menus (a SandboxMenuBase from Sandbox.dll), made by <paramref name="make"/>
        /// for this player. Typed object so toolkit-only mods don't need the game DLLs. The Cheats Menu uses it for the spawner grid.
        /// </summary>
        public void GamePage(string label, Func<ModPlayer, object> make) => Rows.Add(new MenuRow(MenuRowKind.GamePage) { Label = label, MakeGamePage = make });
    }

    internal enum MenuRowKind { Button, Toggle, Choice, Stepper, Text, SubMenu, GamePage }

    internal sealed class MenuRow
    {
        internal MenuRow(MenuRowKind kind) { Kind = kind; }
        internal MenuRowKind Kind;
        internal string Label, Format, Suffix;
        internal bool ReadOnly;
        internal Action OnClick;
        internal Func<bool> GetBool; internal Action<bool> SetBool;
        internal List<string> Options; internal Func<int> GetInt; internal Action<int> SetInt;
        internal Func<float> GetFloat; internal Action<float> SetFloat; internal float Step, Min, Max;
        internal Action<MenuPage> Build;
        internal Func<ModPlayer, object> MakeGamePage;
    }
}
