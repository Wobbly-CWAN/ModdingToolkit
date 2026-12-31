using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;

namespace ModdingToolkit
{
    /// <summary>
    /// Mod settings pages in the toolkit's Mods window, drawn with the game's own Options art and rows.
    /// "All worlds" pages (<see cref="AddPage"/>, <see cref="AddConfig"/>) hold settings for this PC: main menu, "Mods".
    /// "This world" pages (<see cref="AddWorldPage"/>) hold the loaded world's settings: pause menu, "Mods", for local player 1
    /// on the host only. Edits are held until Apply; Cancel and Default behave as on the game's own Options screen.
    /// Labels are plain text drawn with the game's font, which has ASCII and Latin-1 characters only: anything else shows as '?'.
    /// </summary>
    public static class ModSettings
    {
        /// <summary>Adds a settings page for your mod to the Mods window, where <paramref name="build"/> creates the rows.</summary>
        /// <remarks>
        /// <para>
        /// Call it in <c>Awake</c>. The page is under "All worlds" and holds settings for this PC, so each player changes their own.
        /// For settings that belong to a world and to its host, use <see cref="AddWorldPage"/>.
        /// </para>
        /// <para>
        /// <paramref name="build"/> runs on the main thread each time the page is shown, so the rows can depend on the current state.
        /// If it throws, the error is logged and the rows added before it stay.
        /// Changes are saved when the player presses Apply; leaving with Cancel drops them.
        /// </para>
        /// </remarks>
        /// <param name="mod">Your plugin.</param>
        /// <param name="title">The name in the window's mod list. Null or empty uses your plugin's name. Adding the same title again replaces the page.</param>
        /// <param name="build">Adds the rows to the page it gets.</param>
        /// <exception cref="System.ArgumentNullException"><paramref name="mod"/> or <paramref name="build"/> is null.</exception>
        /// <example><code>
        /// var sounds = BindConfig("General", "Sounds", true, "Plays the mod's sounds.");
        /// var volume = BindConfig("General", "Volume", 0.8f, "How loud the sounds are, 0 to 1.");
        /// ModSettings.AddPage(this, "My Mod", page =&gt;
        /// {
        ///     page.Toggle("Sounds", sounds);
        ///     page.Slider("Volume", volume, 0f, 1f);
        /// });
        /// </code></example>
        public static void AddPage(PluginBase mod, string title, Action<SettingsPage> build) => SettingsFeature.AddPage(mod, title, build);

        /// <summary>A page built from the mod's BepInEx config: bool, enum, and int/float entries with an AcceptableValueRange or AcceptableValueList.</summary>
        public static void AddConfig(PluginBase mod, string title = null) => SettingsFeature.AddConfig(mod, title);

        /// <summary>
        /// A "This world" page, built each time it's shown. Bind its rows to <see cref="WorldSetting{T}"/>s from <see cref="WorldConfig"/>.
        /// If the mod uses <see cref="WorldConfigFile.UseActivation(string)"/>, its switch is the page's first row, added by the toolkit; a mod
        /// that uses activation but adds no world page gets a page with just that switch.
        /// </summary>
        public static void AddWorldPage(PluginBase mod, string title, Action<SettingsPage> build) => SettingsFeature.AddWorldPage(mod, title, build);
    }

    /// <summary>The rows of one mod's settings page. Labels are plain text (no localization).</summary>
    public sealed class SettingsPage
    {
        internal SettingsPage(PluginBase owner) { Owner = owner; }
        internal PluginBase Owner { get; }
        internal readonly List<SettingsRow> Rows = new List<SettingsRow>();

        /// <summary>
        /// A section heading: a line of text in the game's font that groups the rows added after it, until the next header.
        /// Not a setting: nothing to edit, and the controller cursor skips it. Works on "All worlds" and "This world" pages.
        /// </summary>
        public void Header(string text) => Rows.Add(new SettingsRow(SettingsRowKind.Header, text, null, null, 0, 0));

        /// <summary>
        /// A short paragraph of plain text (wraps), for a warning or an explanation. Not a setting; the controller cursor skips it.
        /// Works on "All worlds" and "This world" pages.
        /// </summary>
        public void Note(string text) => Rows.Add(new SettingsRow(SettingsRowKind.Note, text, null, null, 0, 0));

        /// <summary>Adds an on/off row for a config entry.</summary>
        /// <remarks>
        /// The entry gets the new value, and saves it to the config file, when the player presses Apply.
        /// React to it with the entry's <c>SettingChanged</c> event, or read <c>Value</c> when you need it.
        /// </remarks>
        /// <param name="label">The row's text. Null shows an empty label.</param>
        /// <param name="entry">The setting to edit. A row with a null entry isn't shown.</param>
        /// <example><code>
        /// var sounds = BindConfig("General", "Sounds", true, "Plays the mod's sounds.");
        /// ModSettings.AddPage(this, "My Mod", page =&gt; page.Toggle("Sounds", sounds));
        /// </code></example>
        public void Toggle(string label, ConfigEntry<bool> entry) => Rows.Add(new SettingsRow(SettingsRowKind.Toggle, label, entry, null, 0, 0));

        /// <summary>Adds a row that steps through a list of values for a config entry.</summary>
        /// <remarks>
        /// The entry is changed and saved when the player presses Apply.
        /// A current value that isn't in the list, for example one typed into the config file, is shown as an extra choice.
        /// </remarks>
        /// <param name="label">The row's text.</param>
        /// <param name="entry">The setting to edit. A row with a null entry isn't shown.</param>
        /// <param name="values">The choices, in the order shown. They are copied. Don't pass null.</param>
        /// <param name="format">The text shown for a value. Null shows the value itself; numbers use a dot as the decimal mark.</param>
        /// <example><code>
        /// var size = BindConfig("General", "Size", 2, "Size of the marker, 1 to 3.");
        /// ModSettings.AddPage(this, "My Mod", page =&gt;
        ///     page.Choice("Marker size", size, new[] { 1, 2, 3 }, v =&gt; v == 1 ? "Small" : v == 2 ? "Medium" : "Large"));
        /// </code></example>
        public void Choice<T>(string label, ConfigEntry<T> entry, IList<T> values, Func<T, string> format = null)
        {
            var boxed = new List<object>(); foreach (var v in values) boxed.Add(v);
            Rows.Add(new SettingsRow(SettingsRowKind.Choice, label, entry, boxed, 0, 0) { Format = format == null ? null : (Func<object, string>)(o => format((T)o)) });
        }

        /// <summary>Adds a slider for a decimal number setting.</summary>
        /// <remarks>
        /// The entry is changed and saved when the player presses Apply. The chosen value is rounded to about a hundredth of the slider's range:
        /// two decimals for 0 to 1, whole numbers for 0 to 1000. A value range declared on the entry still applies, so give the slider limits inside that range.
        /// </remarks>
        /// <param name="label">The row's text. The current value is shown with it.</param>
        /// <param name="entry">The setting to edit. A row with a null entry isn't shown.</param>
        /// <param name="min">The lowest value of the slider.</param>
        /// <param name="max">The highest value of the slider.</param>
        /// <example><code>
        /// var volume = BindConfig("General", "Volume", 0.8f, "How loud the sounds are, 0 to 1.");
        /// ModSettings.AddPage(this, "My Mod", page =&gt; page.Slider("Volume", volume, 0f, 1f));
        /// </code></example>
        public void Slider(string label, ConfigEntry<float> entry, float min, float max) => Rows.Add(new SettingsRow(SettingsRowKind.Slider, label, entry, null, min, max));

        /// <summary>Adds a slider for a whole number setting.</summary>
        /// <remarks>Works like the decimal slider: the entry is changed and saved when the player presses Apply.</remarks>
        /// <param name="label">The row's text. The current value is shown with it.</param>
        /// <param name="entry">The setting to edit. A row with a null entry isn't shown.</param>
        /// <param name="min">The lowest value of the slider.</param>
        /// <param name="max">The highest value of the slider.</param>
        /// <example><code>
        /// var count = BindConfig("General", "Count", 5, "How many markers to show.");
        /// ModSettings.AddPage(this, "My Mod", page =&gt; page.Slider("Markers", count, 1, 20));
        /// </code></example>
        public void Slider(string label, ConfigEntry<int> entry, int min, int max) => Rows.Add(new SettingsRow(SettingsRowKind.Slider, label, entry, null, min, max));

        /// <summary>Adds an on/off row for a per-world setting. Use it on a page added with <see cref="ModSettings.AddWorldPage"/>.</summary>
        /// <remarks>The setting is changed and saved in the world when the player presses Apply. The row is greyed out when the value can't be changed here.</remarks>
        /// <param name="label">The row's text.</param>
        /// <param name="setting">From <see cref="WorldConfigFile.Bind{T}(string, string, T, string)"/>.</param>
        public void Toggle(string label, WorldSetting<bool> setting) => Rows.Add(new SettingsRow(SettingsRowKind.Toggle, label, null, null, 0, 0) { World = setting });

        /// <summary>Adds a row that steps through a list of values for a per-world setting.</summary>
        /// <param name="label">The row's text.</param>
        /// <param name="setting">From <see cref="WorldConfigFile.Bind{T}(string, string, T, string)"/>. Changed when the player presses Apply.</param>
        /// <param name="values">The choices, in the order shown. They are copied. Don't pass null.</param>
        /// <param name="format">The text shown for a value. Null shows the value itself.</param>
        public void Choice<T>(string label, WorldSetting<T> setting, IList<T> values, Func<T, string> format = null)
        {
            var boxed = new List<object>(); foreach (var v in values) boxed.Add(v);
            Rows.Add(new SettingsRow(SettingsRowKind.Choice, label, null, boxed, 0, 0) { World = setting, Format = format == null ? null : (Func<object, string>)(o => format((T)o)) });
        }

        /// <summary>Adds a slider for a per-world decimal number. It is saved in the world when the player presses Apply.</summary>
        /// <param name="label">The row's text. The current value is shown with it.</param>
        /// <param name="setting">From <see cref="WorldConfigFile.Bind{T}(string, string, T, string)"/>.</param>
        /// <param name="min">The lowest value of the slider.</param>
        /// <param name="max">The highest value of the slider.</param>
        public void Slider(string label, WorldSetting<float> setting, float min, float max) => Rows.Add(new SettingsRow(SettingsRowKind.Slider, label, null, null, min, max) { World = setting });

        /// <summary>Adds a slider for a per-world whole number. It is saved in the world when the player presses Apply.</summary>
        /// <param name="label">The row's text. The current value is shown with it.</param>
        /// <param name="setting">From <see cref="WorldConfigFile.Bind{T}(string, string, T, string)"/>.</param>
        /// <param name="min">The lowest value of the slider.</param>
        /// <param name="max">The highest value of the slider.</param>
        public void Slider(string label, WorldSetting<int> setting, int min, int max) => Rows.Add(new SettingsRow(SettingsRowKind.Slider, label, null, null, min, max) { World = setting });
    }

    internal enum SettingsRowKind { Toggle, Choice, Slider, Header, Note }

    internal sealed class SettingsRow
    {
        internal SettingsRow(SettingsRowKind kind, string label, ConfigEntryBase entry, List<object> values, float min, float max)
        { Kind = kind; Label = label; Entry = entry; Values = values; Min = min; Max = max; }
        internal SettingsRowKind Kind;
        internal string Label;
        internal ConfigEntryBase Entry;      // an "All worlds" row: a BepInEx config entry
        internal IWorldSetting World;        // a "This world" row: a per-world setting (Entry is null)
        internal List<object> Values;
        internal Func<object, string> Format;
        internal float Min, Max;
    }
}
