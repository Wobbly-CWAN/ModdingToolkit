using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The Mods window (feature A, D41): the page registry, the pages each tab lists and the pending edits. No game
    /// types in here, so <see cref="ModSettings"/> works on any game version; the game side is <see cref="ModsWindow"/>.
    /// </summary>
    internal static class SettingsFeature
    {
        internal sealed class Registration
        {
            internal PluginBase Owner;
            internal string Title;
            internal Action<SettingsPage> Build;
            internal bool IsToolkit;
            internal bool IsWorld;   // a "This world" page (AddWorldPage) rather than an "All worlds" one
        }

        /// <summary>One entry of a tab's mod list. A "This world" entry may carry the mod's activation switch (shown first).</summary>
        internal sealed class Entry
        {
            internal PluginBase Owner;
            internal string Title;
            internal Action<SettingsPage> Build;     // null: a mod that uses activation but added no world page
            internal bool IsToolkit, IsWorld;
            internal WorldSetting<bool> Activation;
            internal string ActivationLabel;
        }

        private sealed class Pending
        {
            internal PluginBase Owner;
            internal object Value;
        }

        private const string ToolkitPageTitle = "Modding Toolkit";

        private static readonly List<Registration> registrations = new List<Registration>();
        // Keyed by the row's ConfigEntryBase or IWorldSetting; held until the window's Apply.
        private static readonly Dictionary<object, Pending> pending = new Dictionary<object, Pending>();

        /// <summary>Row labels for the toolkit's own config entries, by "Section/Key". Other features add theirs.</summary>
        internal static readonly Dictionary<string, string> ToolkitLabels = new Dictionary<string, string>
        {
            { "Display/ShowModdedLabel", "\"Modded\" label on the main menu" },
            { "Debug screen/Toggle", "Debug screen key" },
            { "Game fixes/VehicleCamera", "Fix the vehicle camera at high frame rates" },
            { "Game fixes/EpicHostingCrash", "Fix the crash when the internet drops while hosting" },
            { "Game fixes/FriendsOnlyFromStart", "Keep strangers out of friends-only games from the start" },
        };

        /// <summary>
        /// Keys offered for the toolkit's KeyboardShortcut entries. F1 (ConfigurationManager) and F5 (the game's debug overlay)
        /// are left out. F6 is in: the toolkit's console replaces the game's F6 console.
        /// </summary>
        private static readonly KeyCode[] ShortcutKeys =
            { KeyCode.F2, KeyCode.F3, KeyCode.F4, KeyCode.F6, KeyCode.F7, KeyCode.F8, KeyCode.F9, KeyCode.F10, KeyCode.F11, KeyCode.F12 };

        internal static ModdingToolkitPlugin Plugin { get; private set; }

        /// <summary>True once the game hooks are in (the window and its buttons exist).</summary>
        internal static bool Enabled { get; private set; }

        /// <summary>True while the Mods window is open. Read by the in-game mods menu's hotkeys.</summary>
        internal static bool WindowShowing { get; set; }

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            Plugin = plugin;
            // The toolkit's own page reads the plugin's config each time it's shown, so entries other features bind later show up.
            registrations.Add(new Registration { Owner = plugin, Title = ToolkitPageTitle, IsToolkit = true, Build = page => { AddConfigRows(page, plugin.Config, true); PlaneFlightPick.AddRow(page); } });
            InstallHooks(plugin);
            Enabled = true;
        }

        // Separate and not inlined: on a game without the types ModsWindow needs, only this call fails (inside Features' try).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallHooks(ModdingToolkitPlugin plugin) => ModsWindow.Install(plugin);

        internal static void AddPage(PluginBase mod, string title, Action<SettingsPage> build)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (build == null) throw new ArgumentNullException(nameof(build));
            if (string.IsNullOrEmpty(title)) title = Callbacks.Name(mod);
            foreach (var r in registrations)
                if (!r.IsWorld && r.Owner == mod && r.Title == title) { r.Build = build; return; }
            registrations.Add(new Registration { Owner = mod, Title = title, Build = build });
        }

        internal static void AddWorldPage(PluginBase mod, string title, Action<SettingsPage> build)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (build == null) throw new ArgumentNullException(nameof(build));
            if (string.IsNullOrEmpty(title)) title = Callbacks.Name(mod);
            foreach (var r in registrations)
                if (r.IsWorld && r.Owner == mod && r.Title == title) { r.Build = build; return; }
            registrations.Add(new Registration { Owner = mod, Title = title, Build = build, IsWorld = true });
        }

        internal static void AddConfig(PluginBase mod, string title)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            // Read at build time, so entries bound after this call are on the page too.
            AddPage(mod, title, page => AddConfigRows(page, mod.Config, false));
        }

        /// <summary>The "All worlds" tab: mods in registration order, the toolkit's own page last.</summary>
        internal static List<Entry> AllWorldsEntries()
        {
            var list = new List<Entry>(registrations.Count);
            foreach (var r in registrations) if (!r.IsToolkit && !r.IsWorld) list.Add(new Entry { Owner = r.Owner, Title = r.Title, Build = r.Build });
            foreach (var r in registrations) if (r.IsToolkit) list.Add(new Entry { Owner = r.Owner, Title = r.Title, Build = r.Build, IsToolkit = true });
            return list;
        }

        /// <summary>
        /// The "This world" tab: every AddWorldPage page in registration order (a mod's activation switch on its first one),
        /// then the mods that use activation but added no world page, each with a page holding only the switch.
        /// </summary>
        internal static List<Entry> ThisWorldEntries()
        {
            var list = new List<Entry>();
            var withPage = new HashSet<PluginBase>();
            foreach (var r in registrations)
            {
                if (!r.IsWorld) continue;
                var e = new Entry { Owner = r.Owner, Title = r.Title, Build = r.Build, IsWorld = true };
                if (withPage.Add(r.Owner)) AttachActivation(e);
                list.Add(e);
            }
            try
            {
                foreach (var info in PluginTable.All)
                {
                    var mod = PluginTable.Instance(info);
                    if (mod == null || withPage.Contains(mod)) continue;
                    var e = new Entry { Owner = mod, Title = Callbacks.Name(mod), IsWorld = true };
                    if (AttachActivation(e)) list.Add(e);
                }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Listing the mods that use per-world activation failed: " + e.Message); }
            return list;
        }

        private static bool AttachActivation(Entry e)
        {
            var file = WorldFeature.Find(e.Owner);
            var act = file?.Activation;
            if (act == null) return false;
            e.Activation = act;
            e.ActivationLabel = WorldFeature.ActivationLabel(file);
            if (string.IsNullOrEmpty(e.ActivationLabel)) e.ActivationLabel = "Active in this world";
            return true;
        }

        /// <summary>The entry's rows: the activation switch first (added by the toolkit), then the mod's own build, guarded.</summary>
        internal static SettingsPage BuildPage(Entry e)
        {
            var page = new SettingsPage(e.Owner);
            // Parts of the mod that are off on this game version, said where the player would look for them.
            foreach (var g in ModPatches.Of(e.Owner))
                if (!g.Active && (g.Parent == null || g.Parent.Active))
                    page.Rows.Add(new SettingsRow(SettingsRowKind.Note, ModPatches.OffText(g), null, null, 0, 0));
            // Only on a page that has something to change there: another mod's rows are greyed, and nothing of theirs is undone.
            if (e.IsWorld && EmptyWorld.Protected() && WorldFeature.SettingsOf(e.Owner).Exists(s => s.CanEdit))
                page.Rows.Add(new SettingsRow(SettingsRowKind.Note, "Changes here last until you leave the empty world.", null, null, 0, 0));
            if (e.Activation != null)
                page.Rows.Add(new SettingsRow(SettingsRowKind.Toggle, e.ActivationLabel, null, null, 0, 0) { World = e.Activation });
            if (e.Build != null) Callbacks.Guard(e.Owner, $"settings page '{e.Title}'", () => e.Build(page));
            return page;
        }

        // ---- pending edits, held per row's ConfigEntry or WorldSetting until the window's Apply ----

        private static object Key(SettingsRow row) => (object)row?.Entry ?? row?.World;

        /// <summary>The value saved now: the ConfigEntry's, or the world setting's for the loaded world.</summary>
        internal static object Saved(SettingsRow row) => row.Entry != null ? row.Entry.BoxedValue : row.World?.BoxedValue;

        /// <summary>The value a row shows: its pending edit, else the saved value.</summary>
        internal static object Current(SettingsRow row)
        {
            var key = Key(row);
            return key != null && pending.TryGetValue(key, out var p) ? p.Value : Saved(row);
        }

        internal static void SetPending(PluginBase owner, SettingsRow row, object value)
        {
            var key = Key(row);
            if (key == null) return;
            if (Equals(Saved(row), value)) pending.Remove(key);
            else pending[key] = new Pending { Owner = owner, Value = value };
        }

        internal static bool HasPending => pending.Count > 0;

        /// <summary>Apply: writes every held edit, on every page of both tabs.</summary>
        internal static void CommitAll()
        {
            if (pending.Count == 0) return;
            var list = new List<KeyValuePair<object, Pending>>(pending);
            pending.Clear();
            // Setting a ConfigEntry saves the mod's .cfg and raises SettingChanged; setting a WorldSetting saves the
            // world's file and raises Changed. Both run mod code, so each is guarded.
            foreach (var kv in list)
            {
                var value = kv.Value.Value;
                if (kv.Key is ConfigEntryBase entry)
                    Callbacks.Guard(kv.Value.Owner, $"saving setting {entry.Definition.Section}.{entry.Definition.Key}", () => entry.BoxedValue = value);
                else if (kv.Key is IWorldSetting world)
                    Callbacks.Guard(kv.Value.Owner, $"saving world setting {world.Section}.{world.Key}", () => world.BoxedValue = value);
            }
        }

        internal static void DiscardAll() => pending.Clear();

        /// <summary>Drops the held edits of per-world settings.</summary>
        internal static void DiscardWorld()
        {
            foreach (var key in new List<object>(pending.Keys))
                if (key is IWorldSetting) pending.Remove(key);
        }

        /// <summary>A mod to ask about before Apply: its name and its <see cref="WorldConfigFile.UseActivation(string, string)"/> text.</summary>
        internal sealed class Confirmation { internal string Name, Text; internal bool TurnsOn; }

        /// <summary>
        /// The mods whose activation switch goes from off to on with this Apply, that have a confirm text, in a world whose
        /// file can be edited. Empty: Apply goes ahead without asking.
        /// </summary>
        internal static List<Confirmation> PendingConfirmations()
        {
            // One entry per world file: switching the mod on (UseActivation(label, confirmOn)) and changing its other
            // settings (ConfirmChanges) each add their text; a file with both shows both.
            var byFile = new Dictionary<WorldConfigFile, (Confirmation c, string on, string change)>();
            foreach (var kv in pending)
            {
                if (!(kv.Key is IWorldSetting ws)) continue;
                var file = ws.File;
                if (file == null || !ws.CanEdit) continue;
                bool isActivation = ReferenceEquals(file.Activation, ws);
                string on = null, change = null;
                if (isActivation)
                {
                    if (!(kv.Value.Value is bool turnOn) || !turnOn || (ws.BoxedValue is bool was && was)) continue;
                    on = WorldFeature.ActivationConfirm(file);
                    if (string.IsNullOrEmpty(on)) continue;
                }
                else
                {
                    change = WorldFeature.ChangesConfirm(file);
                    if (string.IsNullOrEmpty(change) || Equals(kv.Value.Value, ws.BoxedValue)) continue;
                }
                if (!byFile.TryGetValue(file, out var e)) e = (new Confirmation { Name = Callbacks.Name(kv.Value.Owner) }, null, null);
                if (on != null) { e.on = on; e.c.TurnsOn = true; }
                if (change != null) e.change = change;
                byFile[file] = e;
            }
            var list = new List<Confirmation>();
            foreach (var e in byFile.Values)
            {
                e.c.Text = e.on != null && e.change != null ? e.on + "\n\n" + e.change : e.on ?? e.change;
                list.Add(e.c);
            }
            return list;
        }

        /// <summary>
        /// The Default button: the shown page's rows go back to their defaults, as pending edits. The activation switch
        /// is left alone: turning a mod off in this world isn't a default setting.
        /// </summary>
        internal static void ResetToDefaults(PluginBase owner, SettingsPage shown, object activation)
        {
            if (shown == null) return;
            foreach (var row in shown.Rows)
            {
                if (row == null) continue;
                if (row.Entry != null) SetPending(owner, row, row.Entry.DefaultValue);
                else if (row.World != null && !ReferenceEquals(row.World, activation) && row.World.CanEdit)
                {
                    var world = row.World;
                    bool ok = true;
                    var def = Callbacks.Guard<object>(owner, $"default of {world.Section}.{world.Key}", () => world.BoxedDefault, null);
                    if (def == null && world.ValueType.IsValueType) ok = false;
                    if (ok) SetPending(owner, row, def);
                }
            }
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
