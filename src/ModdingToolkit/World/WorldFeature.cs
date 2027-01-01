using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
    internal static partial class WorldFeature
    {
        private interface IBound { string Section { get; } string Key { get; } string Description { get; } void Apply(string raw, bool loaded, List<Action> fire); string CurrentRaw(); bool Drop(List<Action> fire); }

        private sealed class FileState
        {
            internal string Guid; internal WorldConfigFile File;
            internal readonly Dictionary<string, string> Raw = new Dictionary<string, string>();
            internal readonly List<IBound> Bound = new List<IBound>();
            internal readonly Dictionary<string, IBound> BoundById = new Dictionary<string, IBound>();
            internal readonly Dictionary<string, object> Settings = new Dictionary<string, object>();
            internal bool Active, Dirty, ReadFailed; internal int Slot; internal string Path, TmpPath;
            internal object World;   // GameWorld.ActiveWorld at the last load; kept through unloads
            internal int Failures; internal float RetryAt;
            internal readonly HashSet<string> Warned = new HashSet<string>();
            internal WorldSetting<bool> Activation; internal string ActivationLabel; internal string ActivationConfirm; internal string ChangesConfirm;
            internal bool CheatsSwitch;   // the activation follows the toolkit's cheats switch
            internal string Feature;   // StepBackInGameModes: ActiveHere is false in a game mode that doesn't leave this on
        }

        private static readonly Dictionary<string, FileState> ByGuid = new Dictionary<string, FileState>();
        private static readonly Dictionary<WorldConfigFile, FileState> ByFile = new Dictionary<WorldConfigFile, FileState>();
        private static int loadedSlot;
        private static string loadedDir, loadedParent;
        private static bool loadedStale;
        private static readonly float[] Backoff = { 1f, 2f, 5f, 10f };
        private static bool ready;

        private static void Log(string s) => ModdingToolkitPlugin.LogSource?.LogInfo(LogPaths.Short("[world] " + s));
        private static void Warn(string s) => ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short("[world] " + s));

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            if (!NetFeature.Ready) { Log("per-world settings stay off: the network feature is off"); return; }
            GameWorld.Probe();
            ready = true;
            NetFeature.SessionChanged += OnSessionChanged;
            SyncInit(plugin);
            Application.quitting += GameDelegate.Of<GameAction>((Action)(() => { if (!WorldEvents.Ready) FlushAll(true); }));   // otherwise WorldEvents flushes, after its Unloading
            plugin.StartCoroutine(Pump());
            Log("per-world settings on");
        }

        private static void OnSessionChanged()
        {
            // Any session start or end drops what a client got from the previous host; the new host sends its own.
            ClientSessionReset();
            Tick();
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
                    FlushAll(false);
                    SyncFlush();
                }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short("[world] update failed: " + e)); }
            }
        }

        // ---- API entry points ----

        internal static WorldConfigFile For(PluginBase mod)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            var guid = mod.Info.Metadata.GUID;
            if (ByGuid.TryGetValue(guid, out var st))
            {
                if (st.File != null) return st.File;
                // Created by the host's snapshot before the mod asked: it is already loaded and holds the host's values.
                st.File = new WorldConfigFile(mod); ByFile[st.File] = st;
                return st.File;
            }
            var f = new WorldConfigFile(mod);
            st = new FileState { Guid = guid, File = f };
            ByGuid[guid] = st; ByFile[f] = st;
            if (clientLoaded) { st.Active = true; st.Slot = 0; Finish(st, new List<Action>()); }
            else if (loadedSlot != 0)
            {
                // A world is already loaded: this file joins it now, as Load would have done.
                var fire = new List<Action>();
                LoadFile(st, loadedSlot, loadedDir, loadedParent, loadedStale, fire);
                Finish(st, fire);
                HostSendFile(st);
            }
            return f;
        }

        internal static WorldSetting<T> Bind<T>(WorldConfigFile f, string section, string key, Func<T> def, string description, AcceptableValueBase acceptable = null)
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
            var s = new WorldSetting<T>(f, section, key, def, description) { AcceptableValues = acceptable };
            s.Current = SafeDefault(s);
            st.Settings[id] = s;
            var b = new Bound<T>(s);
            st.Bound.Add(b);
            st.BoundById[id] = b;
            if (st.Active) { var fire = new List<Action>(); b.Apply(st.Raw.TryGetValue(id, out var raw) ? raw : null, true, fire); foreach (var a in fire) a(); HostSendDelta(st, id); }
            return s;
        }

        internal static bool IsLoaded(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) && st.Active;

        // Not in the empty world: the loaded values are still the island's there, and nothing done there belongs in them.
        internal static bool CanEdit(WorldConfigFile f) => IsLoaded(f) && NetFeature.IsAuthority() && !Guarded() && !Closed();

        internal static bool CanEdit<T>(WorldSetting<T> s) =>
            IsLoaded(s.File) && NetFeature.IsAuthority() && TargetOf(ByFile[s.File], s) != SettingTarget.Refused;

        // The kind covers a build without the pre-load hook, where the scene can be gone before the world has ended.
        private static bool Guarded() => EmptyWorld.Protected() || WorldEvents.Current == WorldKind.Empty;

        private static bool Closed() => tripClosed && WorldEvents.Loading;

        private static SettingTarget TargetOf<T>(FileState st, WorldSetting<T> s) =>
            SettingRules.Target(Guarded(), Closed(), WorldEvents.Ready, s.Allowed && !Kept(st, s));

        /// <summary>A setting no mod may change in the empty world: the toolkit's own, its bookkeeping and the cheats switch.</summary>
        internal static bool KeptByToolkit<T>(WorldSetting<T> s) => Kept(ByFile[s.File], s);

        private static bool Kept<T>(FileState st, WorldSetting<T> s) =>
            st.Guid == ModdingToolkitPlugin.PluginGuid || s.ReadOnly || (st.CheatsSwitch && ReferenceEquals(s, st.Activation));

        // ---- values that were only changed in the empty world ----

        private static bool tripClosed;
        private static readonly List<KeyValuePair<FileState, string>> dropped = new List<KeyValuePair<FileState, string>>();

        /// <summary>Some setting holds a value for the empty world only.</summary>
        internal static bool HasMemory => ByGuid.Values.Any(st => st.Settings.Values.Any(s => s is IWorldSetting w && w.InMemory));

        /// <summary>
        /// Leaving the empty world: the world's own values are back and nothing more is taken until the next world is in. Called
        /// after every Unloading handler (WorldEvents.BeginUnload). The file never held the other values.
        /// </summary>
        internal static void DropMemory()
        {
            tripClosed = true;
            var fire = new List<Action>();
            foreach (var st in ByGuid.Values)
                foreach (var kv in st.BoundById)
                {
                    try
                    {
                        if (!kv.Value.Drop(fire)) continue;
                        HostSendDelta(st, kv.Key);
                        dropped.Add(new KeyValuePair<FileState, string>(st, kv.Key));
                    }
                    catch (Exception e) { Warn($"{st.Guid}: putting a value back after the empty world failed: {e.Message}"); }
                }
            // A held edit in the Mods window would be saved by an Apply on the island.
            try { SettingsFeature.DiscardWorld(); }
            catch (Exception e) { Warn("dropping held edits failed: " + e.Message); }
            try { PermissionsFeature.MarkDirty(); }
            catch (Exception e) { Warn("updating the permissions failed: " + e.Message); }
            foreach (var a in fire)
            {
                try { a(); }
                catch (Exception e) { Warn("a Changed handler failed: " + e); }
            }
        }

        /// <summary>The next world is in: values are taken again.</summary>
        internal static void TripOver()
        {
            tripClosed = false;
            // Once more: over Epic and direct IP a message from before the trip's end can arrive after it (WorldSync).
            foreach (var kv in dropped) HostSendDelta(kv.Key, kv.Value);
            dropped.Clear();
        }

        internal static WorldSetting<bool> UseActivation(WorldConfigFile f, string label, string confirmOn)
        {
            var st = ByFile[f];
            if (st.Activation == null)
            {
                st.ActivationLabel = string.IsNullOrEmpty(label) ? "Active in this world" : label;
                st.ActivationConfirm = string.IsNullOrEmpty(confirmOn) ? null : confirmOn;
                st.Activation = Bind<bool>(f, "Toolkit", "Active", () => false, "Whether " + st.Guid + " is on in this world");
            }
            return st.Activation;
        }

        internal static void UseCheatsSwitch(WorldConfigFile f)
        {
            var st = ByFile[f];
            if (st.CheatsSwitch) return;
            if (st.Activation != null) throw new InvalidOperationException("UseActivation was called first: a mod uses UseActivation or UseCheatsSwitch, not both");
            st.CheatsSwitch = true;
            st.ActivationLabel = "Cheats on in this world";
            st.Activation = Bind<bool>(f, "Toolkit", "Active", () => false, "Whether " + st.Guid + " is on in this world (follows the toolkit's cheats switch)");
            ModdingToolkit.CheatsSwitch.Register(f);
        }

        internal static void StepBackInGameModes(WorldConfigFile f, string feature)
        {
            if (!GameModeRules.ValidFeature(feature)) throw new ArgumentException("a feature name is 1 to 32 characters of A-Z a-z 0-9 _ . : -", nameof(feature));
            if (ByFile.TryGetValue(f, out var st)) st.Feature = feature;
        }

        internal static bool HasFeature(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) && st.Feature != null;

        internal static bool SteppedBack(WorldConfigFile f)
        {
            var mode = GameModeFeature.State;
            return mode != null && ByFile.TryGetValue(f, out var st) && GameModeRules.StepsBack(mode, st.CheatsSwitch, st.Feature);
        }

        internal static WorldSetting<bool> Activation(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) ? st.Activation : null;
        internal static string ActivationLabel(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) ? st.ActivationLabel : null;

        /// <summary>The text to confirm before switching the mod on in a world, or null if it switches on without asking.</summary>
        internal static string ActivationConfirm(WorldConfigFile f)
        {
            if (!ByFile.TryGetValue(f, out var st)) return null;
            return st.CheatsSwitch ? ModdingToolkit.CheatsSwitch.ConfirmTextNow : st.ActivationConfirm;
        }

        internal static void ConfirmChanges(WorldConfigFile f, string text)
        {
            if (ByFile.TryGetValue(f, out var st)) st.ChangesConfirm = string.IsNullOrEmpty(text) ? null : text;
        }

        /// <summary>The text to confirm before changing any of the mod's other world settings, or null if changes don't ask.</summary>
        internal static string ChangesConfirm(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) ? st.ChangesConfirm : null;

        internal static bool IsActivated(WorldConfigFile f)
        {
            if (!ByFile.TryGetValue(f, out var st) || !st.Active) return false;
            if (!st.CheatsSwitch) return st.Activation == null || st.Activation.Value;
            // A client stays off against a host without the mod, whose features it couldn't use.
            if (NetFeature.IsOnlineClient() && st.File.Owner is ToolkitMod && !Net.HostHasMod(st.Guid)) return false;
            return st.Activation.Value || ModdingToolkit.CheatsSwitch.On;
        }

        /// <summary>The mod's per-world file if it has one; never creates it.</summary>
        internal static WorldConfigFile Find(PluginBase mod)
        {
            if (mod == null) return null;
            string guid;
            try { guid = mod.Info.Metadata.GUID; } catch { return null; }
            return guid != null && ByGuid.TryGetValue(guid, out var st) ? st.File : null;
        }
        internal static int Slot(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) && st.Active ? st.Slot : 0;

        /// <summary>The mod's per-world settings in bind order, its activation switch included; empty when it has no file. For the console's config command.</summary>
        internal static List<IWorldSetting> SettingsOf(PluginBase mod)
        {
            var list = new List<IWorldSetting>();
            var f = Find(mod);
            if (f != null && ByFile.TryGetValue(f, out var st))
                foreach (var s in st.Settings.Values) if (s is IWorldSetting w) list.Add(w);
            return list;
        }

        internal static T Get<T>(WorldSetting<T> s) => ByFile[s.File].Active ? s.Current : SafeDefault(s);

        internal static void Set<T>(WorldSetting<T> s, T v)
        {
            var st = ByFile[s.File];
            var id = Id(s.Section, s.Key);
            if (clientLoaded)
            {
                if (st.Warned.Add(id)) Warn($"{st.Guid}: {s.Section}.{s.Key} was set on a client; per-world settings belong to the host, so the value is ignored");
                return;
            }
            if (!st.Active)
            {
                if (st.Warned.Add(id)) Warn($"{st.Guid}: {s.Section}.{s.Key} was set outside a world on the authority (main menu or online client); the value is not stored");
                return;
            }
            // Refused, not unloaded: mods keep reading the island's values. A value set on the island just before still flushes.
            var target = TargetOf(st, s);
            if (target == SettingTarget.Refused)
            {
                if (st.Warned.Add(id + "\u0001empty")) Warn($"{st.Guid}: {s.Section}.{s.Key} was set in the empty world or while leaving it, where it can only be read; the value is ignored");
                return;
            }
            if (EqualityComparer<T>.Default.Equals(s.Current, v)) return;
            if (target == SettingTarget.Memory)
            {
                // Only Current changes: the file's text and Dirty stay the island's.
                if (!s.InMemory) { s.Kept = s.Current; s.InMemory = true; }
                s.Current = v;
            }
            else
            {
                s.Current = v;
                st.Raw[id] = TomlTypeConverter.ConvertToString(v, typeof(T));
                st.Dirty = true;
                s.InMemory = false;   // so an old Kept can't come back on a later trip
            }
            HostSendDelta(st, id);
            s.RaiseChanged(v);
            try { SettingSet?.Invoke(s); }
            catch (Exception e) { if (!settingSetWarned) { settingSetWarned = true; Warn("a SettingSet handler failed (later failures aren't logged): " + e); } }
        }

        /// <summary>A setting was changed on the authority by code or a player. World loads and unloads don't raise it.</summary>
        internal static event Action<IWorldSetting> SettingSet;
        private static bool settingSetWarned;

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
            public string CurrentRaw() => TomlTypeConverter.ConvertToString(s.Current, typeof(T));

            // Kept, not the file's text: a default taken from a config entry may have changed meanwhile.
            public bool Drop(List<Action> fire)
            {
                if (!s.InMemory) return false;
                s.InMemory = false;
                var v = s.Kept;
                if (SettingRules.PutBack(ref s.Current, v)) fire.Add(() => s.RaiseChanged(v));
                // Sent even when it's equal: a mod that put it back itself sent a message the one from before can overtake.
                return true;
            }

            public void Apply(string raw, bool loaded, List<Action> fire)
            {
                s.InMemory = false;   // a slot change or an unload forgets the memory too
                T v;
                if (!loaded || raw == null) v = SafeDefault(s);
                else
                {
                    bool read = true;
                    try { v = (T)TomlTypeConverter.ConvertToValue(raw, typeof(T)); }
                    catch (Exception e) { Warn($"{s.Section}.{s.Key}: cannot read '{raw}' ({e.Message}); using the default"); v = SafeDefault(s); read = false; }
                    // A value from the file or the host that the setting doesn't accept (edited by hand, or written by another
                    // version of the mod) counts as unreadable: the default, not a clamp, since a clamped value can mean the
                    // opposite (0 is "no limit" for some settings). The file itself is left as it is.
                    var a = s.AcceptableValues;
                    if (read && a != null && a.ValueType == typeof(T) && !a.IsValid(v))
                    {
                        Warn($"{s.Section}.{s.Key}: '{raw}' isn't one of the values this setting accepts; using the default");
                        v = SafeDefault(s);
                    }
                }
                if (EqualityComparer<T>.Default.Equals(s.Current, v)) return;
                s.Current = v;
                fire.Add(() => s.RaiseChanged(v));
            }
        }

        // ---- world load and unload ----

        /// <summary>
        /// The authority's load, now rather than at the next once-a-second tick: for checks that run inside game code during a
        /// world load (achievements). Cheap when nothing changed.
        /// </summary>
        internal static void LoadNow()
        {
            if (!ready || NetFeature.IsOnlineClient()) return;
            Tick();
        }

        /// <summary>The loaded world's file couldn't be parsed, so its settings read as defaults.</summary>
        internal static bool ReadFailed(WorldConfigFile f) => ByFile.TryGetValue(f, out var st) && st.Active && st.ReadFailed;

        /// <summary>Called once a second and on session changes. Loads on the authority in a world, unloads otherwise.</summary>
        private static void Tick()
        {
            if (!ready) return;
            // A client's loaded state is driven only by the host's messages and the end of the session (see WorldSync.cs).
            if (NetFeature.IsOnlineClient()) { if (loadedSlot != 0) Unload(); return; }
            int want = NetFeature.IsAuthority() && NetFeature.InWorldScene() ? GameWorld.ActiveSlot() : 0;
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
            loadedDir = root + "GameSaves/SaveSlot_" + slot + "/";
            loadedParent = Path.GetDirectoryName(root.TrimEnd('/', '\\'));
            loadedStale = !File.Exists(loadedDir + "SlotInfo.sav");
            foreach (var st in ByGuid.Values)
            {
                var fire = new List<Action>();
                LoadFile(st, slot, loadedDir, loadedParent, loadedStale, fire);
                Finish(st, fire);
            }
            Log($"world loaded: slot {slot}");
            hostEpoch++;   // clients that read version 2 treat the next snapshot as another world
            HostSendSnapshot(null);
        }

        private static void LoadFile(FileState st, int slot, string dir, string parent, bool stale, List<Action> fire)
        {
            st.Slot = slot; st.Path = dir + "Mods/" + Sanitize(st.Guid) + ".cfg";
            st.TmpPath = parent == null ? null : Path.Combine(parent, ".cwan-toolkit-" + TempName(st.Guid) + "-slot" + slot + ".tmp");
            st.Raw.Clear(); st.Dirty = false; st.ReadFailed = false; st.Failures = 0; st.RetryAt = 0f;
            bool hadFile = File.Exists(st.Path);
            // No SlotInfo.sav but the same world as last time: a new world the game hasn't saved yet, and the file is its own.
            var world = GameWorld.ActiveWorld();
            if (stale && GameCasts.SameObject(st.World, world)) stale = false;
            st.World = world;
            if (hadFile && (stale || LeftoverSettings.Waits(st.Path)))
            {
                try
                {
                    var old = LeftoverSettings.SetAside(st.Path);
                    Log($"{st.Guid}: slot {slot} has no SlotInfo.sav, so its settings file is from an abandoned world; set aside as {Path.GetFileName(old)}");
                }
                // The world starts with the defaults; Write tries again before it puts anything in the file's place.
                catch (Exception e) { Warn($"{st.Guid}: cannot set aside {st.Path} of an abandoned world: {e.Message}"); }
            }
            else if (hadFile) { try { Parse(st); } catch (Exception e) { Warn($"{st.Guid}: cannot read {st.Path}: {e.Message}; using defaults"); st.Raw.Clear(); st.ReadFailed = true; } }
            st.Active = true;
            foreach (var b in st.Bound) b.Apply(st.Raw.TryGetValue(Id(b.Section, b.Key), out var raw) ? raw : null, true, fire);
        }

        private static void Unload()
        {
            FlushAll(true);
            HostSendClear();
            foreach (var st in ByGuid.Values)
            {
                var fire = new List<Action>();
                st.Active = false; st.Raw.Clear(); st.Dirty = false; st.ReadFailed = false; st.Slot = 0; st.Path = null; st.TmpPath = null; st.Failures = 0;
                foreach (var b in st.Bound) b.Apply(null, false, fire);
                Finish(st, fire);
            }
            Log("world unloaded: slot " + loadedSlot);
            loadedSlot = 0; loadedDir = loadedParent = null; loadedStale = false;
        }

        private static void Finish(FileState st, List<Action> fire)
        {
            foreach (var a in fire) a();
            st.File?.RaiseWorldChanged();
        }

        private static string Sanitize(string guid)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) guid = guid.Replace(c, '_');
            return guid;
        }

        /// <summary>Injective file-name form of a GUID: invalid characters and the underscore become _xxxx, so two GUIDs never share a temp name.</summary>
        private static string TempName(string guid)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var c in guid)
            {
                if (c == '_' || Array.IndexOf(invalid, c) >= 0 || c < ' ') sb.Append('_').Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.ToString();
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

        /// <summary>Writes dirty files. A file whose last write failed waits for its backoff delay unless force is set (unload, quit).</summary>
        /// <summary>The quit flush, called by WorldEvents after its Unloading so values written there still reach the file.</summary>
        internal static void QuitFlush() { if (ready) FlushAll(true); }

        private static void FlushAll(bool force)
        {
            float now = Time.realtimeSinceStartup;
            foreach (var st in ByGuid.Values) if (st.Dirty && (force || now >= st.RetryAt)) Write(st);
        }

        private static void Write(FileState st)
        {
            st.Dirty = false;
            if (!st.Active || st.Path == null) return;
            string tmp = null;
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
                // The temp file sits beside the save root, not inside it: the game's backup copies the whole save tree.
                tmp = st.TmpPath ?? st.Path + ".tmp";
                if (LeftoverSettings.Waits(st.Path)) LeftoverSettings.SetAside(st.Path);   // throws: nothing is written over it
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(st.Path)) File.Replace(tmp, st.Path, null); else File.Move(tmp, st.Path);
                if (st.Failures > 0) Log($"{st.Guid}: saved {st.Path} after {st.Failures} failed attempt(s)");
                st.Failures = 0;
            }
            catch (Exception e)
            {
                st.Dirty = true;
                if (st.Failures == 0) ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[world] could not save {st.Path}: {e.Message}; retrying"));
                st.RetryAt = Time.realtimeSinceStartup + Backoff[Math.Min(st.Failures, Backoff.Length - 1)];
                st.Failures++;
                try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
            }
        }
    }
}
