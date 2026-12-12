using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;

namespace ModdingToolkit
{
    /// <summary>
    /// Mod settings pages on a "Mods" tab of the game's own Options screen (main menu: the "Mods" button; in game: pause, Options).
    /// The tab's first row picks the mod; the rows below are that mod's page. Edits are held until Apply and written to the
    /// mod's ConfigEntries then; Cancel and Default behave as on the game's own tabs.
    /// </summary>
    public static class ModSettings
    {
        /// <summary>A page built by code. <paramref name="build"/> runs each time the page is shown.</summary>
        public static void AddPage(BaseUnityPlugin mod, string title, Action<SettingsPage> build) => SettingsFeature.AddPage(mod, title, build);

        /// <summary>A page built from the mod's BepInEx config: bool, enum, and int/float entries with an AcceptableValueRange or AcceptableValueList.</summary>
        public static void AddConfig(BaseUnityPlugin mod, string title = null) => SettingsFeature.AddConfig(mod, title);
    }

    /// <summary>The rows of one mod's settings page. Labels are plain text (no localization).</summary>
    public sealed class SettingsPage
    {
        internal SettingsPage(BaseUnityPlugin owner) { Owner = owner; }
        internal BaseUnityPlugin Owner { get; }
        internal readonly List<SettingsRow> Rows = new List<SettingsRow>();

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
    }

    internal enum SettingsRowKind { Toggle, Choice, Slider }

    internal sealed class SettingsRow
    {
        internal SettingsRow(SettingsRowKind kind, string label, ConfigEntryBase entry, List<object> values, float min, float max)
        { Kind = kind; Label = label; Entry = entry; Values = values; Min = min; Max = max; }
        internal SettingsRowKind Kind;
        internal string Label;
        internal ConfigEntryBase Entry;
        internal List<object> Values;
        internal Func<object, string> Format;
        internal float Min, Max;
    }
}
