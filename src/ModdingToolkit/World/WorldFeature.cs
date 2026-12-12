using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Per-world settings (feature D). File: GameSaves/SaveSlot_N/Mods/&lt;GUID&gt;.cfg under the game's save root.
    /// Format: a small INI-style file written by this class (sections, "key = value", values converted with
    /// BepInEx's TomlTypeConverter). Not ConfigFile: ConfigFile writes in place (the game's background backup copies
    /// the tree), binds one file for the process lifetime and can't be unloaded and reloaded per world.
    /// </summary>
    internal static class WorldFeature
    {
        private interface IBound { string Section { get; } string Key { get; } string Description { get; } void Apply(string raw, bool loaded, List<Action> fire); }

        private sealed class FileState
        {
            internal string Guid; internal WorldConfigFile File;
            internal readonly Dictionary<string, string> Raw = new Dictionary<string, string>();
            internal readonly List<IBound> Bound = new List<IBound>();
            internal readonly Dictionary<string, object> Settings = new Dictionary<string, object>();
            internal bool Active, Dirty; internal int Slot; internal string Path;
            internal readonly HashSet<string> Warned = new HashSet<string>();
        }

        private static readonly Dictionary<string, FileState> ByGuid = new Dictionary<string, FileState>();
        private static readonly Dictionary<WorldConfigFile, FileState> ByFile = new Dictionary<WorldConfigFile, FileState>();
        private static int loadedSlot;
        private static bool ready;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo("[world] " + s);
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning("[world] " + s);

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!NetFeature.Ready) { Log("per-world settings stay off: the network feature is off"); return; }
            GameWorld.Probe();
            ready = true;
            NetFeature.SessionChanged += Tick;
            Application.quitting += FlushAll;
            plugin.StartCoroutine(Pump());
            Log("per-world settings on");
        }

        private static IEnumerator Pump()
        {
            float next = 0f;
            while (true)
            {
                yield return null;
                try
                {
                    if (Time.realtimeSinceStartup >= next) { next = Time.realtimeSinceStartup + 1f; Tick(); }
                    FlushAll();
                }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError("[world] update failed: " + e); }
            }
        }

        // ---- API entry points ----

        internal static WorldConfigFile For(BaseUnityPlugin mod)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var guid = mod.Info.Metadata.GUID;
            if (ByGuid.TryGetValue(guid, out var st)) return st.File;
            var f = new WorldConfigFile(mod);
            st = new FileState { Guid = guid, File = f };
            ByGuid[guid] = st; ByFile[f] = st;
            return f;
        }

        internal static WorldSetting<T> Bind<T>(WorldConfigFile f, string section, string key, Func<T> def, string description)
        {
            if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key) || section.IndexOfAny(new[] { '=', '\n', '\r', '[', ']' }) >= 0 || key.IndexOfAny(new[] { '=', '\n', '\r', '[', ']' }) >= 0)
                throw new ArgumentException("section and key must be non-empty and contain none of = [ ] or line breaks");
            if (TomlTypeConverter.GetConverter(typeof(T)) == null) throw new ArgumentException("no config converter for " + typeof(T));
            var st = ByFile[f];
            var id = Id(section, key);
            if (st.Settings.TryGetValue(id, out var existing))
            {
                if (existing is WorldSetting<T> same) return same;
                throw new InvalidOperationException($"{section}.{key} is already bound with another type");
            }
            var s = new WorldSetting<T>(f, section, key, def, description);
            s.Current = SafeDefault(s);
            st.Settings[id] = s;
            var b = new Bound<T>(s);
            st.Bound.Add(b);
            if (st.Active) { var fire = new List<Action>(); b.Apply(st.Raw.TryGetValue(id, out var raw) ? raw : null, true, fire); }
            return s;
        }

        internal static bool IsActive(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) && st.Active;
        internal static int Slot(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) && st.Active ? st.Slot : 0;

        internal static T Get<T>(WorldSetting<T> s) => ByFile[s.File].Active ? s.Current : SafeDefault(s);

        internal static void Set<T>(WorldSetting<T> s, T v)
        {
            var st = ByFile[s.File];
            var id = Id(s.Section, s.Key);
            if (!st.Active)
            {
                if (st.Warned.Add(id)) Warn($"{st.Guid}: {s.Section}.{s.Key} was set outside a world on the authority (main menu or online client); the value is not stored");
                return;
            }
            if (EqualityComparer<T>.Default.Equals(s.Current, v)) return;
            s.Current = v;
            st.Raw[id] = TomlTypeConverter.ConvertToString(v, typeof(T));
            st.Dirty = true;
            s.RaiseChanged(v);
        }

        private static T SafeDefault<T>(WorldSetting<T> s)
        {
            try { return s.DefaultValue(); }
            catch (Exception e) { Warn($"default of {s.Section}.{s.Key} threw: {e.Message}"); return default(T); }
        }

        private static string Id(string section, string key) => section + "\u0001" + key;

        private sealed class Bound<T> : IBound
        {
            private readonly WorldSetting<T> s;
            internal Bound(WorldSetting<T> s) { this.s = s; }
            public string Section => s.Section;
            public string Key => s.Key;
            public string Description => s.Description;

            public void Apply(string raw, bool loaded, List<Action> fire)
            {
                T v;
                if (!loaded || raw == null) v = SafeDefault(s);
                else
                {
                    try { v = (T)TomlTypeConverter.ConvertToValue(raw, typeof(T)); }
                    catch (Exception e) { Warn($"{s.Section}.{s.Key}: cannot read '{raw}' ({e.Message}); using the default"); v = SafeDefault(s); }
                }
                if (EqualityComparer<T>.Default.Equals(s.Current, v)) return;
                s.Current = v;
                fire.Add(() => s.RaiseChanged(v));
            }
        }

        // ---- world load and unload ----

        /// <summary>Called once a second and on session changes. Loads on the authority in a world, unloads otherwise.</summary>
        private static void Tick()
        {
            if (!ready) return;
            int want = NetFeature.IsAuthority() ? GameWorld.ActiveSlot() : 0;
            if (want < 1) want = 0;
            if (want == loadedSlot) return;
            if (loadedSlot != 0) Unload();
            if (want != 0) Load(want);
        }

        private static void Load(int slot)
        {
            var root = GameWorld.SaveRoot();
            if (root == null) return;
            loadedSlot = slot;
            var dir = root + "GameSaves/SaveSlot_" + slot + "/";
            bool stale = !File.Exists(dir + "SlotInfo.sav");
            foreach (var st in ByGuid.Values)
            {
                var fire = new List<Action>();
                st.Slot = slot; st.Path = dir + "Mods/" + Sanitize(st.Guid) + ".cfg";
                st.Raw.Clear(); st.Dirty = false;
                bool hadFile = File.Exists(st.Path);
                if (hadFile && stale) Log($"{st.Guid}: slot {slot} has no SlotInfo.sav, so its settings file is from an abandoned world; ignoring it");
                else if (hadFile) { try { Parse(st); } catch (Exception e) { Warn($"{st.Guid}: cannot read {st.Path}: {e.Message}; using defaults"); st.Raw.Clear(); } }
                st.Active = true;
                foreach (var b in st.Bound) b.Apply(st.Raw.TryGetValue(Id(b.Section, b.Key), out var raw) ? raw : null, true, fire);
                Finish(st, fire);
            }
            Log($"world loaded: slot {slot}");
        }

        private static void Unload()
        {
            FlushAll();
            foreach (var st in ByGuid.Values)
            {
                var fire = new List<Action>();
                st.Active = false; st.Raw.Clear(); st.Dirty = false; st.Slot = 0; st.Path = null;
                foreach (var b in st.Bound) b.Apply(null, false, fire);
                Finish(st, fire);
            }
            Log("world unloaded: slot " + loadedSlot);
            loadedSlot = 0;
        }

        private static void Finish(FileState st, List<Action> fire)
        {
            foreach (var a in fire) a();
            st.File.RaiseWorldChanged();
        }

        private static string Sanitize(string guid)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) guid = guid.Replace(c, '_');
            return guid;
        }

        // ---- file ----

        private static void Parse(FileState st)
        {
            string section = null;
            foreach (var line0 in File.ReadAllLines(st.Path, Encoding.UTF8))
            {
                var line = line0.TrimEnd('\r');
                var t = line.Trim();
                if (t.Length == 0 || t[0] == '#') continue;
                if (t[0] == '[' && t[t.Length - 1] == ']') { section = t.Substring(1, t.Length - 2); continue; }
                int eq = line.IndexOf('=');
                if (eq <= 0 || section == null) continue;
                var key = line.Substring(0, eq).Trim();
                var val = line.Substring(eq + 1);
                if (val.StartsWith(" ")) val = val.Substring(1);
                st.Raw[Id(section, key)] = val;
            }
        }

        private static void FlushAll()
        {
            foreach (var st in ByGuid.Values) if (st.Dirty) Write(st);
        }

        private static void Write(FileState st)
        {
            st.Dirty = false;
            if (!st.Active || st.Path == null) return;
            try
            {
                var described = new Dictionary<string, string>();
                foreach (var b in st.Bound) described[Id(b.Section, b.Key)] = b.Description;
                var bySection = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
                foreach (var kv in st.Raw)
                {
                    int i = kv.Key.IndexOf('\u0001');
                    var sec = kv.Key.Substring(0, i);
                    if (!bySection.TryGetValue(sec, out var m)) bySection[sec] = m = new SortedDictionary<string, string>(StringComparer.Ordinal);
                    m[kv.Key.Substring(i + 1)] = kv.Value;
                }
                var sb = new StringBuilder();
                sb.Append("# Per-world settings of ").Append(st.Guid).Append(" (ModdingToolkit). Deleted and backed up with the world.\n");
                foreach (var sec in bySection)
                {
                    sb.Append('[').Append(sec.Key).Append("]\n");
                    foreach (var kv in sec.Value)
                    {
                        if (described.TryGetValue(Id(sec.Key, kv.Key), out var d) && !string.IsNullOrEmpty(d))
                            sb.Append("# ").Append(d.Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
                        sb.Append(kv.Key).Append(" = ").Append(kv.Value).Append('\n');
                    }
                    sb.Append('\n');
                }
                Directory.CreateDirectory(Path.GetDirectoryName(st.Path));
                var tmp = st.Path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(st.Path)) File.Replace(tmp, st.Path, null); else File.Move(tmp, st.Path);
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError($"[world] could not save {st.Path}: {e.Message}"); }
        }
    }
}
