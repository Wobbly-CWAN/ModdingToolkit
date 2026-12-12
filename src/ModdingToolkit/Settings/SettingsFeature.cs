using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The Mods settings tab (feature A): the page registry and the pending edits. No game types in here, so
    /// <see cref="ModSettings"/> works on any game version; the game hooks live in <see cref="OptionsTab"/>.
    /// </summary>
    internal static class SettingsFeature
    {
        internal sealed class Registration
        {
            internal BaseUnityPlugin Owner;
            internal string Title;
            internal Action<SettingsPage> Build;
            internal bool IsToolkit;
            internal bool IsWorld;   // a "This world" page (AddWorldPage) rather than an "All worlds" one
        }

        private sealed class Pending
        {
            internal BaseUnityPlugin Owner;
            internal object Value;
        }

        private const string ToolkitPageTitle = "Modding Toolkit";

        private static readonly List<Registration> registrations = new List<Registration>();
        private static readonly Dictionary<ConfigEntryBase, Pending> pending = new Dictionary<ConfigEntryBase, Pending>();

        /// <summary>Row labels for the toolkit's own config entries, by "Section/Key". Other features add theirs.</summary>
        internal static readonly Dictionary<string, string> ToolkitLabels = new Dictionary<string, string>
        {
            { "Display/ShowModdedLabel", "\"Modded\" label on the main menu" },
            { "Debug screen/Toggle", "Debug screen key" },
        };

        /// <summary>Keys offered for the toolkit's KeyboardShortcut entries. F1 (ConfigurationManager), F5 and F6 (game) are left out.</summary>
        private static readonly KeyCode[] ShortcutKeys =
            { KeyCode.F2, KeyCode.F3, KeyCode.F4, KeyCode.F7, KeyCode.F8, KeyCode.F9, KeyCode.F10, KeyCode.F11, KeyCode.F12 };

        internal static ModdingToolkitPlugin Plugin { get; private set; }

        /// <summary>True once the game hooks are in (the tab exists).</summary>
        internal static bool Enabled { get; private set; }

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Plugin = plugin;
            // The toolkit's own page reads the plugin's config each time it's shown, so entries other features bind later show up.
            registrations.Add(new Registration { Owner = plugin, Title = ToolkitPageTitle, IsToolkit = true, Build = page => AddConfigRows(page, plugin.Config, true) });
            InstallHooks(plugin);
            Enabled = true;
        }

        // Separate and not inlined: on a game without the types OptionsTab needs, only this call fails (inside Features' try).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallHooks(ModdingToolkitPlugin plugin) => OptionsTab.Install(plugin);

        internal static void AddPage(BaseUnityPlugin mod, string title, Action<SettingsPage> build)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (build == null) throw new ArgumentNullException(nameof(build));
            if (string.IsNullOrEmpty(title)) title = Callbacks.Name(mod);
            foreach (var r in registrations)
                if (!r.IsWorld && r.Owner == mod && r.Title == title) { r.Build = build; return; }
            registrations.Add(new Registration { Owner = mod, Title = title, Build = build });
        }

        internal static void AddWorldPage(BaseUnityPlugin mod, string title, Action<SettingsPage> build)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (build == null) throw new ArgumentNullException(nameof(build));
            if (string.IsNullOrEmpty(title)) title = Callbacks.Name(mod);
            foreach (var r in registrations)
                if (r.IsWorld && r.Owner == mod && r.Title == title) { r.Build = build; return; }
            registrations.Add(new Registration { Owner = mod, Title = title, Build = build, IsWorld = true });
        }

        internal static void AddConfig(BaseUnityPlugin mod, string title)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            // Read at build time, so entries bound after this call are on the page too.
            AddPage(mod, title, page => AddConfigRows(page, mod.Config, false));
        }

        /// <summary>The pages in the order of the "Mod:" row: mods in registration order, the toolkit's own page last.</summary>
        internal static List<Registration> ListPages()
        {
            var list = new List<Registration>(registrations.Count);
            foreach (var r in registrations) if (!r.IsToolkit && !r.IsWorld) list.Add(r);
            foreach (var r in registrations) if (r.IsToolkit) list.Add(r);
            return list;
        }

        internal static bool HasPages => registrations.Count > 0;

        internal static SettingsPage BuildPage(Registration r)
        {
            var page = new SettingsPage(r.Owner);
            Callbacks.Guard(r.Owner, $"settings page '{r.Title}'", () => r.Build(page));
            return page;
        }

        // ---- pending edits, held per ConfigEntry until the Options screen's Apply ----

        internal static object Current(ConfigEntryBase entry) =>
            pending.TryGetValue(entry, out var p) ? p.Value : entry.BoxedValue;

        internal static void SetPending(BaseUnityPlugin owner, ConfigEntryBase entry, object value)
        {
            if (entry == null) return;
            if (Equals(entry.BoxedValue, value)) pending.Remove(entry);
            else pending[entry] = new Pending { Owner = owner, Value = value };
        }

        internal static void CommitAll()
        {
            if (pending.Count == 0) return;
            var list = new List<KeyValuePair<ConfigEntryBase, Pending>>(pending);
            pending.Clear();
            // Setting BoxedValue saves the mod's .cfg and raises its SettingChanged handlers (mod code, so guarded).
            foreach (var kv in list)
            {
                var entry = kv.Key; var value = kv.Value.Value;
                Callbacks.Guard(kv.Value.Owner, $"saving setting {entry.Definition.Section}.{entry.Definition.Key}", () => entry.BoxedValue = value);
            }
        }

        internal static void DiscardAll() => pending.Clear();

        /// <summary>The Default button on the Mods tab: the shown page's rows go back to their defaults, as pending edits.</summary>
        internal static void ResetToDefaults(BaseUnityPlugin owner, SettingsPage shown)
        {
            if (shown == null) return;
            foreach (var row in shown.Rows)
                if (row?.Entry != null) SetPending(owner, row.Entry, row.Entry.DefaultValue);
        }

        // ---- rows from a BepInEx config (AddConfig, and the toolkit's own page) ----

        private static void AddConfigRows(SettingsPage page, ConfigFile config, bool shortcuts)
        {
            if (config == null) return;
            foreach (var entry in ((IDictionary<ConfigDefinition, ConfigEntryBase>)config).Values)
            {
                if (entry == null || !Browsable(entry)) continue;
                var row = RowFor(entry, Label(entry, shortcuts), shortcuts);
                if (row != null) page.Rows.Add(row);
            }
        }

        private static SettingsRow RowFor(ConfigEntryBase entry, string label, bool shortcuts)
        {
            var type = entry.SettingType;
            var acceptable = entry.Description?.AcceptableValues;
            if (type == typeof(bool)) return new SettingsRow(SettingsRowKind.Toggle, label, entry, null, 0, 0);

            var listed = ListedValues(acceptable);
            if (listed != null && listed.Count > 0) return new SettingsRow(SettingsRowKind.Choice, label, entry, listed, 0, 0);

            if (type.IsEnum && !type.IsDefined(typeof(FlagsAttribute), false))
            {
                var values = new List<object>();
                foreach (var v in Enum.GetValues(type)) values.Add(v);
                return values.Count == 0 ? null : new SettingsRow(SettingsRowKind.Choice, label, entry, values, 0, 0);
            }

            if ((type == typeof(int) || type == typeof(float)) && Range(acceptable, out var min, out var max))
                return new SettingsRow(SettingsRowKind.Slider, label, entry, null, min, max);

            if (shortcuts && type == typeof(KeyboardShortcut))
            {
                var values = new List<object>();
                foreach (var k in ShortcutKeys) values.Add(new KeyboardShortcut(k));
                values.Add(KeyboardShortcut.Empty);
                return new SettingsRow(SettingsRowKind.Choice, label, entry, values, 0, 0);
            }
            return null;   // strings, unbounded numbers and other types have no game row
        }

        private static List<object> ListedValues(AcceptableValueBase acceptable)
        {
            if (acceptable == null) return null;
            var t = acceptable.GetType();
            while (t != null && !(t.IsGenericType && t.GetGenericTypeDefinition() == typeof(AcceptableValueList<>))) t = t.BaseType;
            if (t == null) return null;
            if (!(t.GetProperty("AcceptableValues")?.GetValue(acceptable, null) is Array array)) return null;
            var list = new List<object>(array.Length);
            foreach (var v in array) list.Add(v);
            return list;
        }

        private static bool Range(AcceptableValueBase acceptable, out float min, out float max)
        {
            min = max = 0;
            if (acceptable == null) return false;
            var t = acceptable.GetType();
            while (t != null && !(t.IsGenericType && t.GetGenericTypeDefinition() == typeof(AcceptableValueRange<>))) t = t.BaseType;
            if (t == null) return false;
            try
            {
                min = Convert.ToSingle(t.GetProperty("MinValue")?.GetValue(acceptable, null), CultureInfo.InvariantCulture);
                max = Convert.ToSingle(t.GetProperty("MaxValue")?.GetValue(acceptable, null), CultureInfo.InvariantCulture);
                return max > min;
            }
            catch { return false; }
        }

        // ConfigurationManager's convention: a tag with Browsable = false hides the entry, DispName renames it.
        private static bool Browsable(ConfigEntryBase entry) => !(Tag(entry, "Browsable") is bool b) || b;

        private static string Label(ConfigEntryBase entry, bool toolkit)
        {
            if (Tag(entry, "DispName") is string name && name.Length > 0) return name;
            if (toolkit && ToolkitLabels.TryGetValue(entry.Definition.Section + "/" + entry.Definition.Key, out var known)) return known;
            return Prettify(entry.Definition.Key);
        }

        private static object Tag(ConfigEntryBase entry, string member)
        {
            var tags = entry.Description?.Tags;
            if (tags == null) return null;
            foreach (var tag in tags)
            {
                if (tag == null) continue;
                var t = tag.GetType();
                try
                {
                    var f = t.GetField(member, BindingFlags.Instance | BindingFlags.Public);
                    if (f != null) return f.GetValue(tag);
                    var p = t.GetProperty(member, BindingFlags.Instance | BindingFlags.Public);
                    if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(tag, null);
                }
                catch { }
            }
            return null;
        }

        /// <summary>"CeilingHeight" becomes "Ceiling height"; acronyms stay ("FOVScale" becomes "FOV scale").</summary>
        internal static string Prettify(string key)
        {
            if (string.IsNullOrEmpty(key)) return key ?? "";
            var words = new List<string>();
            var sb = new StringBuilder();
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                if (c == '_' || c == ' ' || c == '-') { Flush(); continue; }
                if (sb.Length > 0 && char.IsUpper(c))
                {
                    char prev = key[i - 1];
                    bool nextLower = i + 1 < key.Length && char.IsLower(key[i + 1]);
                    if (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && nextLower)) Flush();
                }
                sb.Append(c);
            }
            Flush();
            for (int i = 0; i < words.Count; i++)
            {
                var w = words[i];
                bool acronym = w.Length > 1 && w.ToUpperInvariant() == w;
                if (i == 0) words[i] = char.ToUpperInvariant(w[0]) + (acronym ? w.Substring(1) : w.Substring(1).ToLowerInvariant());
                else if (!acronym) words[i] = w.ToLowerInvariant();
            }
            return string.Join(" ", words.ToArray());

            void Flush() { if (sb.Length > 0) { words.Add(sb.ToString()); sb.Length = 0; } }
        }

        internal static string FormatValue(object v)
        {
            if (v is KeyboardShortcut ks) return ks.MainKey == KeyCode.None ? "Off" : ks.ToString();
            if (v is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);
            return v?.ToString() ?? "";
        }

        internal static IEnumerator NextFrame(Action a)
        {
            yield return null;
            a();
        }
    }
}
