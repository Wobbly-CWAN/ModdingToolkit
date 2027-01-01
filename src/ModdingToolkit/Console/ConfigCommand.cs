using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The config command (D45): every BepInEx plugin's config entries and the toolkit's per-world settings, with no
    /// registration. config | config &lt;mod&gt; | config &lt;mod&gt; &lt;setting&gt; | config &lt;mod&gt; &lt;setting&gt; &lt;value&gt; [confirm].
    /// Arguments are the library's as typed, so a quoted value keeps its spaces and commas.
    /// </summary>
    internal static class ConfigCommand
    {
        private const string Usage = "config lists the mods with settings; config <mod> lists a mod's; config <mod> <setting> shows one; config <mod> <setting> <value> changes it";

        private sealed class Setting
        {
            internal string Section, Key;
            internal ConfigEntryBase Entry;      // a global setting (the mod's BepInEx .cfg)
            internal IWorldSetting World;        // or a per-world one
            internal bool IsActivation;
            internal string Label;
            internal string Full => Section + "." + Key;
        }

        internal static void Register(ModdingToolkitPlugin p)
            => ConsoleFeature.AddRaw(p, "config", "Lists and changes mods' settings: config, config <mod>, config <mod> <setting>, config <mod> <setting> <value>", Run);

        private static void Run(string[] raw)
        {
            var args = new List<string>();
            foreach (var a in raw) args.Add(a ?? "");
            if (args.Count == 0 || args[0].Trim().Length == 0) { ListMods(); return; }
            var info = FindMod(args[0].Trim());
            if (info == null) return;
            var mod = PluginTable.Instance(info);
            var settings = SettingsOf(mod);
            if (args.Count == 1) { ListSettings(info, settings); return; }
            var s = FindSetting(info, settings, args[1].Trim());
            if (s == null) return;
            if (args.Count == 2) { Show(info, s); return; }
            bool confirm = false;
            if (args.Count == 4)
            {
                if (!args[3].Trim().Equals("confirm", StringComparison.OrdinalIgnoreCase))
                {
                    Error("Too many arguments. Put a value with spaces in quotes: config " + args[0] + " " + args[1] + " \"" + args[2] + " " + args[3] + "\"");
                    return;
                }
                confirm = true;
            }
            Write(info, s, args[2], confirm);
        }

        // ---- mods ----

        private static List<PluginInfo> Plugins()
        {
            var list = new List<PluginInfo>();
            foreach (var i in PluginTable.All)
                if (i != null && i.Instance != null && i.Metadata != null) list.Add(i);
            list.Sort((a, b) => string.Compare(a.Metadata.Name, b.Metadata.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        private static void ListMods()
        {
            var sb = new StringBuilder("Mods with settings (config <mod> lists them; <mod> is the GUID or the name, or a unique part of either):");
            int n = 0;
            foreach (var i in Plugins())
            {
                int global = Count(PluginTable.Instance(i).Config), world = WorldFeature.SettingsOf(PluginTable.Instance(i)).Count;
                if (global + world == 0) continue;
                n++;
                sb.Append("\n  ").Append(i.Metadata.GUID).Append("  ").Append(i.Metadata.Name).Append(' ').Append(i.Metadata.Version)
                  .Append("  (").Append(global).Append(global == 1 ? " setting" : " settings");
                if (world > 0) sb.Append(", ").Append(world).Append(" for this world");
                sb.Append(')');
            }
            if (n == 0) sb.Append("\n  (none)");
            Print(sb.ToString());
        }

        private static int Count(ConfigFile c)
        {
            try { return c == null ? 0 : ((IDictionary<ConfigDefinition, ConfigEntryBase>)c).Count; } catch (Exception) { return 0; }
        }

        /// <summary>GUID or name, case-insensitive: exact first, then a unique prefix, then a unique substring.</summary>
        private static PluginInfo FindMod(string q)
        {
            var all = Plugins();
            foreach (var stage in new Func<string, bool>[]
            {
                x => x.Equals(q, StringComparison.OrdinalIgnoreCase),
                x => x.StartsWith(q, StringComparison.OrdinalIgnoreCase),
                x => x.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0,
            })
            {
                var hits = all.FindAll(i => stage(i.Metadata.GUID ?? "") || stage(i.Metadata.Name ?? ""));
                if (hits.Count == 1) return hits[0];
                if (hits.Count > 1)
                {
                    var sb = new StringBuilder("'" + q + "' matches several mods; use more of the GUID or the name:");
                    foreach (var h in hits) sb.Append("\n  ").Append(h.Metadata.GUID).Append("  ").Append(h.Metadata.Name);
                    Error(sb.ToString());
                    return null;
                }
            }
            Error("No mod matches '" + q + "'. config lists the mods with settings.");
            return null;
        }

        // ---- settings ----

        private static List<Setting> SettingsOf(PluginBase mod)
        {
            var list = new List<Setting>();
            try
            {
                if (mod.Config != null)
                    foreach (var e in ((IDictionary<ConfigDefinition, ConfigEntryBase>)mod.Config).Values)
                        if (e != null) list.Add(new Setting { Section = e.Definition.Section, Key = e.Definition.Key, Entry = e });
            }
            catch (Exception e) { Error("Could not read " + Callbacks.Name(mod) + "'s config: " + e.Message); }
            var file = WorldFeature.Find(mod);
            if (file != null)
            {
                var act = file.Activation;
                foreach (var w in WorldFeature.SettingsOf(mod))
                {
                    bool isAct = act != null && ReferenceEquals(w, act);
                    list.Add(new Setting { Section = w.Section, Key = w.Key, World = w, IsActivation = isAct, Label = isAct ? WorldFeature.ActivationLabel(file) : null });
                }
            }
            return list;
        }

        /// <summary>Section.Key or a unique Key, case-insensitive. "world:" or "global:" in front picks one kind when both have the name.</summary>
        private static Setting FindSetting(PluginInfo info, List<Setting> all, string q)
        {
            bool onlyWorld = false, onlyGlobal = false;
            if (q.StartsWith("world:", StringComparison.OrdinalIgnoreCase)) { onlyWorld = true; q = q.Substring(6); }
            else if (q.StartsWith("global:", StringComparison.OrdinalIgnoreCase)) { onlyGlobal = true; q = q.Substring(7); }
            var pool = all.FindAll(s => (!onlyWorld || s.World != null) && (!onlyGlobal || s.Entry != null));
            var hits = pool.FindAll(s => s.Full.Equals(q, StringComparison.OrdinalIgnoreCase));
            if (hits.Count == 0) hits = pool.FindAll(s => s.Key.Equals(q, StringComparison.OrdinalIgnoreCase));
            if (hits.Count == 1) return hits[0];
            if (hits.Count == 0)
            {
                Error(info.Metadata.Name + " has no setting '" + q + "'. config " + info.Metadata.GUID + " lists them.");
                return null;
            }
            bool mixed = hits.Exists(s => s.World != null) && hits.Exists(s => s.Entry != null);
            var sb = new StringBuilder("'" + q + "' is more than one setting of " + info.Metadata.Name + "; name it as Section.Key"
                + (mixed ? ", with global: or world: in front" : "") + ":");
            foreach (var s in hits) sb.Append("\n  ").Append(s.World != null && mixed ? "world:" : s.Entry != null && mixed ? "global:" : "").Append(s.Full);
            Error(sb.ToString());
            return null;
        }

        private static void ListSettings(PluginInfo info, List<Setting> all)
        {
            if (all.Count == 0) { Print(info.Metadata.Name + " has no settings."); return; }
            var sb = new StringBuilder(info.Metadata.Name + " " + info.Metadata.Version + " (" + info.Metadata.GUID + ") settings:");
            foreach (var s in all)
            {
                sb.Append("\n  ").Append(s.Full).Append(" = ").Append(ValueText(s)).Append("  (").Append(TypeText(s)).Append(')');
                if (s.World != null) sb.Append("  [this world").Append(s.World.File.IsLoaded ? "" : ", no world loaded").Append(s.World.ReadOnly ? ", read-only" : "").Append(']');
                if (s.Label != null) sb.Append("  \"").Append(s.Label).Append('"');
            }
            sb.Append("\nconfig ").Append(info.Metadata.GUID).Append(" <setting> <value> changes one.");
            Print(sb.ToString());
        }

        private static void Show(PluginInfo info, Setting s)
        {
            var sb = new StringBuilder(s.Full + " = " + ValueText(s) + "  (" + TypeText(s) + ")");
            if (s.World != null) sb.Append("  [this world").Append(s.World.File.IsLoaded ? "" : ", no world loaded").Append(s.World.ReadOnly ? ", read-only" : "").Append(']');
            if (s.Label != null) sb.Append("\n  ").Append(s.Label);
            var desc = s.Entry != null ? s.Entry.Description?.Description : s.World.Description;
            if (!string.IsNullOrEmpty(desc)) sb.Append("\n  ").Append(desc.Replace("\n", "\n  "));
            sb.Append("\n  default: ").Append(DefaultText(info, s));
            Print(sb.ToString());
        }

        // ---- writing ----

        private static void Write(PluginInfo info, Setting s, string raw, bool confirm)
        {
            var type = s.Entry != null ? s.Entry.SettingType : s.World.ValueType;
            if (!TryParse(raw, type, out var value, out var why)) { Error(s.Full + ": " + why); return; }
            if (s.World != null && s.World.ReadOnly) { Error(s.Full + " is kept by ModdingToolkit itself and can't be changed."); return; }
            var acceptable = s.Entry != null ? s.Entry.Description?.AcceptableValues : s.World.AcceptableValues;
            if (acceptable != null && !SafeValid(acceptable, value)) { Error(s.Full + ": " + Text(value, type) + " isn't allowed; use " + RangeText(acceptable)); return; }

            if (s.Entry != null)
            {
                var entry = s.Entry;
                Callbacks.Guard(PluginTable.Instance(info), "config " + s.Full, () => entry.BoxedValue = value);
                Print(s.Full + " = " + ValueText(s));
                return;
            }

            var w = s.World;
            var file = w.File;
            if (!file.IsLoaded) { Error(s.Full + " is a per-world setting: load a world first."); return; }
            if (Net.IsOnlineClient) { Error(s.Full + " is a per-world setting, and those belong to the host: only the host's player 1 can change them."); return; }
            var locals = Net.LocalPlayers;
            var p1 = locals.Count > 0 ? locals[0] : null;
            if (p1 == null || !p1.CanChangeHostRules) { Error(s.Full + " is a per-world setting: only player 1 on the host can change it."); return; }
            if (!w.CanEdit)
            {
                Error(EmptyWorld.Protected() ? s.Full + " can't be changed in the empty world."
                    : s.Full + " is a per-world setting: it can't be changed right now.");
                return;
            }
            if (s.IsActivation && value is bool on && on && !(w.BoxedValue is bool cur && cur))
            {
                var ask = WorldFeature.ActivationConfirm(file);
                if (ask != null && !confirm)
                {
                    Print(ask);
                    Print("Run it again with \"confirm\" at the end to turn it on.");
                    return;
                }
            }
            else if (!s.IsActivation && !Equals(w.BoxedValue, value))
            {
                var ask = WorldFeature.ChangesConfirm(file);
                if (ask != null && !confirm)
                {
                    Print(ask);
                    Print("Run it again with \"confirm\" at the end to change it.");
                    return;
                }
            }
            Callbacks.Guard(PluginTable.Instance(info), "config " + s.Full, () => w.BoxedValue = value);
            Print(s.Full + " = " + ValueText(s) + (EmptyWorld.Protected() ? "  [until you leave the empty world]" : "  [this world]"));
        }

        private static bool TryParse(string raw, Type type, out object value, out string why)
        {
            value = null; why = null;
            var t = (raw ?? "").Trim();
            if (type == typeof(bool))
            {
                switch (t.ToLowerInvariant())
                {
                    case "on": case "true": case "1": case "yes": value = true; return true;
                    case "off": case "false": case "0": case "no": value = false; return true;
                }
                why = "use on or off (true/false, 1/0)";
                return false;
            }
            if (type == typeof(KeyboardShortcut))
            {
                // BepInEx's parser is case-sensitive and turns a bad name into no key at all, so parse the names here
                // (any case) and build the shortcut from them: main key first, then modifiers.
                var keys = new List<KeyCode>();
                foreach (var part in t.Split(new[] { ' ', '+', ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    KeyCode k;
                    try { k = (KeyCode)Enum.Parse(typeof(KeyCode), part, true); }
                    catch (Exception) { why = "'" + part + "' isn't a key name (examples: F6, F6 + LeftControl, None)"; return false; }
                    if (k != KeyCode.None) keys.Add(k);
                }
                value = keys.Count == 0 ? KeyboardShortcut.Empty : new KeyboardShortcut(keys[0], keys.GetRange(1, keys.Count - 1).ToArray());
                return true;
            }
            if (TomlTypeConverter.GetConverter(type) == null) { why = "a " + type.Name + " can't be set from the console"; return false; }
            try { value = TomlTypeConverter.ConvertToValue(t, type); }
            catch (Exception e) { why = "can't read '" + t + "' as " + TypeName(type) + " (" + (e.InnerException ?? e).Message + ")"; return false; }
            if (type.IsEnum && !type.IsDefined(typeof(FlagsAttribute), false) && !Enum.IsDefined(type, value))
            {
                why = "use one of " + string.Join(", ", Enum.GetNames(type));
                return false;
            }
            return true;
        }

        private static bool SafeValid(AcceptableValueBase a, object v)
        {
            try { return a.IsValid(v); } catch (Exception) { return false; }
        }

        // ---- text ----

        private static string ValueText(Setting s)
        {
            try { return s.Entry != null ? Quote(s.Entry.GetSerializedValue()) : Text(s.World.BoxedValue, s.World.ValueType); }
            catch (Exception e) { return "(unreadable: " + e.Message + ")"; }
        }

        private static string DefaultText(PluginInfo info, Setting s)
        {
            if (s.Entry != null) return Text(s.Entry.DefaultValue, s.Entry.SettingType);
            return Text(Callbacks.Guard<object>(PluginTable.Instance(info), "default of " + s.Full, () => s.World.BoxedDefault, null), s.World.ValueType);
        }

        private static string Text(object v, Type t)
        {
            if (v == null) return "null";
            try { return Quote(TomlTypeConverter.GetConverter(t) != null ? TomlTypeConverter.ConvertToString(v, t) : Convert.ToString(v, CultureInfo.InvariantCulture)); }
            catch (Exception) { return Convert.ToString(v, CultureInfo.InvariantCulture); }
        }

        private static string Quote(string s) => string.IsNullOrEmpty(s) || s.Trim() != s ? "\"" + (s ?? "") + "\"" : s;

        private static string TypeText(Setting s)
        {
            var type = s.Entry != null ? s.Entry.SettingType : s.World.ValueType;
            var acc = s.Entry?.Description?.AcceptableValues;
            if (acc != null) return TypeName(type) + ", " + RangeText(acc);
            if (type.IsEnum)
            {
                var names = Enum.GetNames(type);
                return names.Length <= 12 ? "one of " + string.Join(", ", names) : TypeName(type);
            }
            return TypeName(type);
        }

        private static string TypeName(Type t)
        {
            if (t == typeof(bool)) return "on/off";
            if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte)) return "whole number";
            if (t == typeof(float) || t == typeof(double) || t == typeof(decimal)) return "number";
            if (t == typeof(string)) return "text";
            if (t == typeof(KeyboardShortcut)) return "key";
            return t.Name;
        }

        /// <summary>"0 to 10" for a range, "one of A, B, C" for a list, else the library's own description.</summary>
        private static string RangeText(AcceptableValueBase acc)
        {
            try
            {
                for (var t = acc.GetType(); t != null; t = t.BaseType)
                {
                    if (!t.IsGenericType) continue;
                    var g = t.GetGenericTypeDefinition();
                    if (g == typeof(AcceptableValueRange<>))
                        return Invariant(t.GetProperty("MinValue")?.GetValue(acc, null)) + " to " + Invariant(t.GetProperty("MaxValue")?.GetValue(acc, null));
                    if (g == typeof(AcceptableValueList<>) && t.GetProperty("AcceptableValues")?.GetValue(acc, null) is Array arr)
                    {
                        var names = new List<string>();
                        foreach (var x in arr) names.Add(Invariant(x));
                        return "one of " + string.Join(", ", names.ToArray());
                    }
                }
                return acc.ToDescriptionString().TrimStart('#', ' ');
            }
            catch (Exception) { return "limited values"; }
        }

        private static string Invariant(object o) => o is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : o?.ToString() ?? "";

        private static void Print(string s) => ConsoleFeature.Print(s);
        private static void Error(string s) => ConsoleFeature.PrintError(s);
    }
}
