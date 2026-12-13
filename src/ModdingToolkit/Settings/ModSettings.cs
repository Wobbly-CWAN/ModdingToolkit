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
        /// <summary>A page built by code. <paramref name="build"/> runs each time the page is shown.</summary>
        public static void AddPage(BaseUnityPlugin mod, string title, Action<SettingsPage> build) => SettingsFeature.AddPage(mod, title, build);

        /// <summary>A page built from the mod's BepInEx config: bool, enum, and int/float entries with an AcceptableValueRange or AcceptableValueList.</summary>
        public static void AddConfig(BaseUnityPlugin mod, string title = null) => SettingsFeature.AddConfig(mod, title);

        /// <summary>
        /// A "This world" page, built each time it's shown. Bind its rows to <see cref="WorldSetting{T}"/>s from <see cref="WorldConfig"/>.
        /// If the mod uses <see cref="WorldConfigFile.UseActivation(string)"/>, its switch is the page's first row, added by the toolkit; a mod
        /// that uses activation but adds no world page gets a page with just that switch.
        /// </summary>
        public static void AddWorldPage(BaseUnityPlugin mod, string title, Action<SettingsPage> build) => SettingsFeature.AddWorldPage(mod, title, build);
    }

    /// <summary>The rows of one mod's settings page. Labels are plain text (no localization).</summary>
    public sealed class SettingsPage
    {
        internal SettingsPage(BaseUnityPlugin owner) { Owner = owner; }
        internal BaseUnityPlugin Owner { get; }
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

        /// <summary>On/off row.</summary>
        public void Toggle(string label, ConfigEntry<bool> entry) => Rows.Add(new SettingsRow(SettingsRowKind.Toggle, label, entry, null, 0, 0));

        /// <summary>A row that cycles through values (shown with <paramref name="format"/>, or ToString).</summary>
        public void Choice<T>(string label, ConfigEntry<T> entry, IList<T> values, Func<T, string> format = null)
        {
            var boxed = new List<object>(); foreach (var v in values) boxed.Add(v);
            Rows.Add(new SettingsRow(SettingsRowKind.Choice, label, entry, boxed, 0, 0) { Format = format == null ? null : (Func<object, string>)(o => format((T)o)) });
        }

        /// <summary>A slider for a float between min and max.</summary>
        public void Slider(string label, ConfigEntry<float> entry, float min, float max) => Rows.Add(new SettingsRow(SettingsRowKind.Slider, label, entry, null, min, max));

        /// <summary>A slider for a whole number between min and max.</summary>
        public void Slider(string label, ConfigEntry<int> entry, int min, int max) => Rows.Add(new SettingsRow(SettingsRowKind.Slider, label, entry, null, min, max));

        /// <summary>On/off row for a per-world setting.</summary>
        public void Toggle(string label, WorldSetting<bool> setting) => Rows.Add(new SettingsRow(SettingsRowKind.Toggle, label, null, null, 0, 0) { World = setting });

        /// <summary>A row that cycles through values of a per-world setting.</summary>
        public void Choice<T>(string label, WorldSetting<T> setting, IList<T> values, Func<T, string> format = null)
        {
            var boxed = new List<object>(); foreach (var v in values) boxed.Add(v);
            Rows.Add(new SettingsRow(SettingsRowKind.Choice, label, null, boxed, 0, 0) { World = setting, Format = format == null ? null : (Func<object, string>)(o => format((T)o)) });
        }

        /// <summary>A slider for a per-world float between min and max.</summary>
        public void Slider(string label, WorldSetting<float> setting, float min, float max) => Rows.Add(new SettingsRow(SettingsRowKind.Slider, label, null, null, min, max) { World = setting });

        /// <summary>A slider for a per-world whole number between min and max.</summary>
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
