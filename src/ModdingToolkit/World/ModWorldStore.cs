using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>What a <see cref="ModWorldStore"/>'s check says about a text.</summary>
    public enum ModWorldStoreVerdict
    {
        /// <summary>The text is broken: the store sets the file aside and takes the newest good backup. Values this toolkit doesn't know count as this.</summary>
        Damaged = 0,
        /// <summary>The text is whole and this version of the mod reads it.</summary>
        Good = 1,
        /// <summary>A newer version of the mod wrote it: the store leaves the file alone and refuses to save.</summary>
        Newer = 2,
    }

    /// <summary>The state of a <see cref="ModWorldStore"/>. This enum may gain values: treat unknown ones like <see cref="Blocked"/>.</summary>
    public enum ModWorldStoreState
    {
        /// <summary>Nothing to report (also while nothing is loaded).</summary>
        Ok = 0,
        /// <summary>The file was damaged or missing, and the newest good backup was opened and written back.</summary>
        Recovered = 1,
        /// <summary>The file was damaged and there's no good backup. It's kept under another name; saving starts over.</summary>
        Damaged = 2,
        /// <summary>The file is from a newer version of the mod. Saving is off.</summary>
        Newer = 3,
        /// <summary>The file can't be read, checked or moved aside. It isn't touched, and saving is off.</summary>
        Blocked = 4,
        /// <summary>The last write failed; it's retried until it works.</summary>
        WriteFailing = 5,
    }

    /// <summary>
    /// A safe text file per world, in the world's save folder (<c>GameSaves/SaveSlot_N/Mods/</c>), UTF-8 without a byte order
    /// mark. It loads when a free-roam world (the island or Space, which share the save slot) loads on the machine that owns
    /// it, is written through a temp file that's read back and checked, keeps backups, and recovers from a damaged file. It
    /// knows nothing about the content. Main thread.
    /// </summary>
    public sealed class ModWorldStore
    {
        private const string Log = "[world store] ";
        private const float WriteDelay = 2f, ReadGap = 0.5f;
        private const int ReadTries = 5, QuitTries = 3, KeepNewest = 5, KeepDays = 7;
        private const string StampFormat = "yyyyMMdd-HHmmss";
        private static readonly float[] Backoff = { 5f, 15f, 60f };
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private static readonly List<ModWorldStore> Stores = new List<ModWorldStore>();
        // Writes not on disk yet, by file path. One outlives its world until it succeeds.
        private static readonly Dictionary<string, Pending> Writes = new Dictionary<string, Pending>();
        // Files already backed up (or found not worth it) since they were last loaded from disk.
        private static readonly HashSet<string> BackedUp = new HashSet<string>();
        private static bool ready;

        private sealed class Places
        {
            internal int Slot;
            internal string Root, SlotDir, File, BackupDir, Temp, Name;
        }

        private sealed class Pending
        {
            internal ModWorldStore Owner;
            internal Places At;
            internal string Text;
            internal float Due;
            internal int Failures;
        }

        private readonly PluginBase owner;
        private readonly string fileName;
        private readonly Func<string, ModWorldStoreVerdict> check;
        private Places at;              // set from the start of a load until the unload
        private Places lastAt;
        private bool loaded;
        private int readFailures;
        private float nextRead;
        private string text, keptAs;
        private DateTime? recoveredFrom;
        private ModWorldStoreState loadState;

        private ModWorldStore(PluginBase owner, string fileName, Func<string, ModWorldStoreVerdict> check)
        {
            this.owner = owner; this.fileName = fileName; this.check = check;
        }

        /// <summary>
        /// The store for <paramref name="fileName"/> (a plain file name) in the loaded world's mod folder; the same object for
        /// the same mod and name. Call it once at startup. <paramref name="check"/> judges a text read from disk or about to be
        /// written. The name must start with the mod's GUID and a dot, so two mods can't share a file, and can't be
        /// <c>GUID.cfg</c>, the toolkit's own settings file. A later call with another check throws an ArgumentException.
        /// <para>
        /// The check runs on the main thread, several times per write (in <see cref="Save"/>, on the text read back, on the file
        /// before its first backup), at load on the file and on each backup, and while the game quits: keep it quick, with no
        /// side effects. One that throws blocks the store at load: the file is left alone and saving is off
        /// (<see cref="ModWorldStoreState.Blocked"/>). In <see cref="Save"/> a throw refuses the text.
        /// </para>
        /// </summary>
        public static ModWorldStore For(PluginBase mod, string fileName, Func<string, ModWorldStoreVerdict> check)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (check == null) throw new ArgumentNullException(nameof(check));
            if (string.IsNullOrEmpty(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || fileName.IndexOf('/') >= 0 || fileName.IndexOf('\\') >= 0 || fileName == "." || fileName == "..")
                throw new ArgumentException("a plain file name is needed", nameof(fileName));
            var guid = mod.Info.Metadata.GUID;
            if (!fileName.StartsWith(guid + ".", StringComparison.OrdinalIgnoreCase) || string.Equals(fileName, guid + ".cfg", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"the name must start with '{guid}.' and can't be '{guid}.cfg', the toolkit's own settings file", nameof(fileName));
            foreach (var s in Stores)
            {
                if (s.owner != mod || !string.Equals(s.fileName, fileName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!s.check.Equals(check)) throw new ArgumentException($"the store {fileName} already has another check", nameof(check));
                return s;
            }
            var store = new ModWorldStore(mod, fileName, check);
            Stores.Add(store);
            if (ready && ModWorld.IsFreeRoam) store.LoadNow();
            return store;
        }

        /// <summary>The world's file has been read (or found missing, or refused): <see cref="Text"/> and <see cref="State"/> count.</summary>
        public bool IsLoaded => loaded;

        /// <summary>The text on file, or the last one given to <see cref="Save"/>; null when there's no file yet, or nothing is loaded. With <see cref="ModWorldStoreState.Newer"/>, the newer file's text.</summary>
        public string Text => text;

        /// <summary>Loaded, and not <see cref="ModWorldStoreState.Newer"/> or <see cref="ModWorldStoreState.Blocked"/>.</summary>
        public bool CanSave => loaded && loadState != ModWorldStoreState.Newer && loadState != ModWorldStoreState.Blocked;

        /// <summary>How the loaded file is doing.</summary>
        public ModWorldStoreState State =>
            loaded && at != null && Writes.TryGetValue(at.File, out var p) && p.Failures > 0 ? ModWorldStoreState.WriteFailing : loadState;

        /// <summary>While <see cref="ModWorldStoreState.Recovered"/>: when the backup that was opened was made (local time). Otherwise null.</summary>
        public DateTime? RecoveredFrom => State == ModWorldStoreState.Recovered ? recoveredFrom : null;

        /// <summary>While <see cref="ModWorldStoreState.Damaged"/>: the name the broken file is kept under, in the same folder. Otherwise null.</summary>
        public string KeptAs => State == ModWorldStoreState.Damaged ? keptAs : null;

        /// <summary>The store loaded or unloaded, or <see cref="State"/> changed.</summary>
        public event Action Changed;

        /// <summary>
        /// Sets the world's text. It's written about 2 s later (or at <see cref="Flush"/>, or when the world unloads).
        /// False when <see cref="CanSave"/> is false, <paramref name="text"/> is null, or the mod's check doesn't accept it.
        /// Still works in a <see cref="ModWorld.Unloading"/> handler.
        /// </summary>
        public bool Save(string text)
        {
            if (text == null || !CanSave) return false;
            if (Check(text) != ModWorldStoreVerdict.Good)
            {
                ModdingToolkitPlugin.LogSource?.LogError($"[{Callbacks.Name(owner)}] {fileName}: Save refused, the mod's check doesn't accept the text");
                return false;
            }
            this.text = text;
            if (!Writes.TryGetValue(at.File, out var p))
                Writes[at.File] = p = new Pending { Owner = this, At = at, Due = Time.realtimeSinceStartup + WriteDelay };
            p.Owner = this;
            p.Text = text;
            return true;
        }

        /// <summary>Writes what's waiting now, a write that failed earlier included.</summary>
        public void Flush()
        {
            foreach (var p in Writes.Values.Where(x => x.Owner == this).ToList()) Run(p);
        }

        // ------------------------------------------------------------------ the toolkit's side

        internal static void Init(ModdingToolkitPlugin plugin)
        {
            ModWorld.Loaded += OnWorldLoaded;
            // The world's unload has flushed by now (WorldEvents hooked the quit first); this is for writes that failed.
            Application.quitting += GameDelegate.Of<GameAction>((Action)OnQuit);
            plugin.StartCoroutine(Pump());
            ready = true;
        }

        private static void OnWorldLoaded(WorldKind _)
        {
            if (!ModWorld.IsFreeRoam) return;
            foreach (var s in Stores.ToList()) s.LoadNow();
        }

        /// <summary>Called by WorldEvents after the mods' Unloading handlers, so what they save still gets in.</summary>
        internal static void UnloadAll()
        {
            foreach (var s in Stores.ToList()) s.UnloadNow();
        }

        private static void OnQuit()
        {
            try
            {
                DropDeleted();
                foreach (var p in Writes.Values.ToList())
                {
                    bool done = false;
                    for (int i = 0; i < QuitTries && !done; i++)
                    {
                        if (i > 0) System.Threading.Thread.Sleep(150);
                        done = Run(p);
                    }
                    if (!done) ModdingToolkitPlugin.LogSource?.LogError($"{Log}quitting with {p.At.File} not saved after {QuitTries} tries");
                }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(Log + "writing at quit failed: " + e); }
        }

        /// <summary>A write still waiting for a world the player has deleted must not reach the next world in that slot.</summary>
        private static void DropDeleted()
        {
            if (Writes.Count == 0) return;
            foreach (var p in Writes.Values.Where(x => x.Owner.at != x.At && Directory.Exists(x.At.Root) && !File.Exists(x.At.SlotDir + "SlotInfo.sav")).ToList())
            {
                Writes.Remove(p.At.File);
                ModdingToolkitPlugin.LogSource?.LogWarning($"{Log}{p.At.File} wasn't saved: its world was deleted");
            }
        }

        private static IEnumerator Pump()
        {
            bool failed = false;
            while (true)
            {
                yield return null;
                try
                {
                    float now = Time.realtimeSinceStartup;
                    DropDeleted();
                    if (Writes.Count > 0)
                        foreach (var p in Writes.Values.Where(x => now >= x.Due).ToList()) Run(p);
                    for (int i = 0; i < Stores.Count; i++)
                    {
                        var s = Stores[i];
                        if (s.at != null && !s.loaded && now >= s.nextRead) s.TryLoad();
                    }
                }
                catch (Exception e)
                {
                    if (!failed) ModdingToolkitPlugin.LogSource?.LogError(Log + "update failed (later failures aren't logged): " + e);
                    failed = true;
                }
            }
        }

        /// <summary>Where a store's files are: the one place paths are built.</summary>
        private Places PlacesFor(string root, int slot)
        {
            var slotDir = root + "GameSaves/SaveSlot_" + slot + "/";
            var file = slotDir + "Mods/" + fileName;
            // The temp file sits beside the save root, not inside it: the game's backup copies the whole save tree.
            var parent = Path.GetDirectoryName(root.TrimEnd('/', '\\'));
            var temp = parent == null ? file + ".tmp" : Path.Combine(parent, ".cwan-toolkit-store-" + fileName + "-slot" + slot + ".tmp");
            return new Places { Root = root, Slot = slot, SlotDir = slotDir, File = file, BackupDir = slotDir + "Mods/backups/", Temp = temp, Name = fileName };
        }

        // The self-test reaches these five by reflection.
        private string FilePath => lastAt?.File;
        private string TempPath => lastAt?.Temp;
        private string BackupDir => lastAt?.BackupDir;

        private void LoadNow()
        {
            if (at != null || !Net.IsAuthority) return;
            string root = null;
            int slot = 0;
            try { slot = GameWorld.ActiveSlot(); root = GameWorld.SaveRoot(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(Log + "the save folder can't be found: " + e); }
            if (root == null || slot < 1 || slot > 5) return;
            at = lastAt = PlacesFor(root, slot);
            readFailures = 0;
            TryLoad();
        }

        private void UnloadNow()
        {
            if (at == null) return;
            if (Writes.TryGetValue(at.File, out var p)) Run(p);
            at = null;
            loaded = false;
            text = null;
            recoveredFrom = null;
            keptAs = null;
            loadState = ModWorldStoreState.Ok;
            RaiseChanged();
        }

        private void Done(ModWorldStoreState state, string newText, DateTime? from = null, string kept = null)
        {
            loadState = state;
            text = newText;
            recoveredFrom = from;
            keptAs = kept;
            loaded = true;
            if (state != ModWorldStoreState.Ok)
                ModdingToolkitPlugin.LogSource?.LogWarning($"{Log}{at.File}: {state}{(from != null ? " from the backup of " + from.Value.ToString(StampFormat, CultureInfo.InvariantCulture) : kept != null ? ", kept as " + kept : "")}");
            RaiseChanged();
        }

        private void TryLoad()
        {
            try { Load(); }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogError($"{Log}loading {at.File} failed: {e}");
                if (!loaded) Done(ModWorldStoreState.Blocked, null);
            }
        }

        private void Load()
        {
            // A write still waiting for this file is newer than the file.
            if (Writes.TryGetValue(at.File, out var waiting))
            {
                waiting.Owner = this;
                waiting.At = at;
                Done(ModWorldStoreState.Ok, waiting.Text);
                return;
            }
            BackedUp.Remove(at.File);
            bool hasFile = File.Exists(at.File);
            var backups = Backups(at);

            // The marker stays until the move is complete, so a half-finished one is never taken for this world's files.
            var marker = at.File + ".abandoned";
            // Everything was moved but the marker couldn't be deleted: left there, it would condemn this world's next file.
            if (!hasFile && backups.Count == 0 && File.Exists(marker)) File.Delete(marker);
            if ((hasFile || backups.Count > 0) && (File.Exists(marker) || !File.Exists(at.SlotDir + "SlotInfo.sav")))
            {
                ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}slot {at.Slot} has no SlotInfo.sav, so {fileName} is from an abandoned world; setting it aside");
                var stamp = Stamp();
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(marker));
                    File.WriteAllText(marker, "");
                    if (hasFile) File.Move(at.File, Free(at.File + ".old-" + stamp));
                    if (backups.Count > 0)
                    {
                        var old = Free(at.BackupDir + "old-" + stamp);
                        Directory.CreateDirectory(old);
                        foreach (var b in backups) File.Move(b, Path.Combine(old, Path.GetFileName(b)));
                    }
                    File.Delete(marker);
                }
                catch (Exception e)
                {
                    ModdingToolkitPlugin.LogSource?.LogError($"{Log}setting aside {at.File} failed: {e.Message}");
                    Done(ModWorldStoreState.Blocked, null);
                    return;
                }
                Done(ModWorldStoreState.Ok, null);
                return;
            }

            if (hasFile)
            {
                string read;
                try { read = File.ReadAllText(at.File, Encoding.UTF8); }
                catch (Exception e)
                {
                    if (++readFailures < ReadTries) { nextRead = Time.realtimeSinceStartup + ReadGap; return; }
                    ModdingToolkitPlugin.LogSource?.LogError($"{Log}can't read {at.File}: {e.Message}");
                    Done(ModWorldStoreState.Blocked, null);
                    return;
                }
                var verdict = Check(read);
                if (verdict == null) { Done(ModWorldStoreState.Blocked, null); return; }   // the check threw: that says nothing about the file
                if (verdict == ModWorldStoreVerdict.Good) { Done(ModWorldStoreState.Ok, read); return; }
                if (verdict == ModWorldStoreVerdict.Newer) { Done(ModWorldStoreState.Newer, read); return; }
                // Before anything moves: a check that throws on a backup leaves every file where it is.
                if (!FindBackup(backups, out var from, out var saved)) { Done(ModWorldStoreState.Blocked, null); return; }
                var kept = Free(at.File + ".damaged-" + Stamp());
                try { File.Move(at.File, kept); }
                catch (Exception e)
                {
                    ModdingToolkitPlugin.LogSource?.LogError($"{Log}{at.File} is damaged and can't be moved aside: {e.Message}");
                    Done(ModWorldStoreState.Blocked, null);
                    return;
                }
                if (from == null) Done(ModWorldStoreState.Damaged, null, null, Path.GetFileName(kept));
                else Recover(from, saved);
                return;
            }

            if (!FindBackup(backups, out var newest, out var newestText)) Done(ModWorldStoreState.Blocked, null);
            else if (newest == null) Done(ModWorldStoreState.Ok, null);
            else Recover(newest, newestText);
        }

        /// <summary>The newest backup that checks Good (null: none). False when the check threw.</summary>
        private bool FindBackup(List<string> backups, out string file, out string found)
        {
            file = found = null;
            foreach (var b in backups.OrderByDescending(x => x, StringComparer.Ordinal))
            {
                string read;
                try { read = File.ReadAllText(b, Encoding.UTF8); }
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning($"{Log}can't read backup {b}: {e.Message}"); continue; }
                var verdict = Check(read);
                if (verdict == null) return false;
                if (verdict != ModWorldStoreVerdict.Good) continue;
                file = b;
                found = read;
                return true;
            }
            return true;
        }

        /// <summary>Opens a backup's text and writes it back at once.</summary>
        private void Recover(string backup, string saved)
        {
            var p = new Pending { Owner = this, At = at, Text = saved };
            Writes[at.File] = p;
            Run(p);
            Done(ModWorldStoreState.Recovered, saved, TimeOf(backup, out var time) ? time : (DateTime?)null);
        }

        /// <summary>The mod's verdict, or null when its check threw.</summary>
        private ModWorldStoreVerdict? Check(string s)
        {
            try { return check(s); }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogError($"[{Callbacks.Name(owner)}] the check of {fileName} threw: {e}");
                return null;
            }
        }

        /// <summary>One try at a waiting write. True when it's on disk.</summary>
        private static bool Run(Pending p)
        {
            // A Changed handler may have written or replaced this one while a caller walked its copy of the list.
            if (!Writes.TryGetValue(p.At.File, out var current) || current != p) return true;
            var at = p.At;
            var store = p.Owner;
            int failures = p.Failures;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(at.File));
                if (!BackedUp.Contains(at.File))
                {
                    var was = File.Exists(at.File) ? store.Check(File.ReadAllText(at.File, Encoding.UTF8)) : ModWorldStoreVerdict.Damaged;
                    if (was == null) throw new IOException("the mod's check threw");
                    if (was == ModWorldStoreVerdict.Good) Backup(at);
                    BackedUp.Add(at.File);
                }
                // Forced to disk before the rename, or a power cut can leave an empty file.
                using (var f = new FileStream(at.Temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var bytes = Utf8.GetBytes(p.Text);
                    f.Write(bytes, 0, bytes.Length);
                    f.Flush(true);
                }
                var back = File.ReadAllText(at.Temp, Encoding.UTF8);
                if (back != p.Text) throw new IOException("the temp file reads back differently");
                if (store.Check(back) != ModWorldStoreVerdict.Good) throw new IOException("the mod's check refuses the text");
                if (File.Exists(at.File)) File.Replace(at.Temp, at.File, null); else File.Move(at.Temp, at.File);
            }
            catch (Exception e)
            {
                try { if (File.Exists(at.Temp)) File.Delete(at.Temp); } catch (Exception) { }
                if (p.Failures == 0) ModdingToolkitPlugin.LogSource?.LogError($"{Log}could not save {at.File}: {e.Message}; retrying");
                p.Due = Time.realtimeSinceStartup + Backoff[Math.Min(p.Failures, Backoff.Length - 1)];
                p.Failures++;
                if (failures == 0) Notify(at.File);
                return false;
            }
            Writes.Remove(at.File);
            if (failures > 0)
            {
                ModdingToolkitPlugin.LogSource?.LogInfo($"{Log}saved {at.File} after {failures} failed attempt(s)");
                Notify(at.File);
            }
            return true;
        }

        private static void Notify(string file)
        {
            foreach (var s in Stores.ToList())
                if (s.loaded && s.at != null && s.at.File == file) s.RaiseChanged();
        }

        private void RaiseChanged()
        {
            var handlers = Changed;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList()) Callbacks.Guard(owner, "ModWorldStore.Changed", (Action)d);
        }

        // ------------------------------------------------------------------ backups

        private static string Stamp() => DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture);

        /// <summary>The path, or with -2, -3... if something is there already: nothing is ever written over.</summary>
        private static string Free(string path)
        {
            var p = path;
            for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = path + "-" + i;
            return p;
        }

        /// <summary>The files in the backup folder named exactly &lt;file name&gt;.yyyyMMdd-HHmmss.</summary>
        private static List<string> Backups(Places at)
        {
            var found = new List<string>();
            if (!Directory.Exists(at.BackupDir)) return found;
            var pattern = new Regex("^" + Regex.Escape(at.Name) + @"\.[0-9]{8}-[0-9]{6}\z");
            foreach (var f in Directory.GetFiles(at.BackupDir))
                if (pattern.IsMatch(Path.GetFileName(f))) found.Add(f);
            return found;
        }

        private static bool TimeOf(string backup, out DateTime time) =>
            DateTime.TryParseExact(backup.Substring(backup.Length - StampFormat.Length), StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

        private static void Backup(Places at)
        {
            Directory.CreateDirectory(at.BackupDir);
            var time = DateTime.Now;
            string to;
            while (File.Exists(to = at.BackupDir + at.Name + "." + time.ToString(StampFormat, CultureInfo.InvariantCulture))) time = time.AddSeconds(1);
            File.Copy(at.File, to);
            try { Prune(at); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning($"{Log}pruning old backups of {at.File} failed: {e.Message}"); }
        }

        /// <summary>Keeps the newest 5, and the newest of each of the last 7 days.</summary>
        private static void Prune(Places at)
        {
            var all = Backups(at).OrderByDescending(x => x, StringComparer.Ordinal).ToList();
            var keep = new HashSet<string>(all.Take(KeepNewest));
            var days = new HashSet<DateTime>();
            var first = DateTime.Today.AddDays(1 - KeepDays);
            foreach (var f in all)
                if (TimeOf(f, out var t) && t.Date >= first && days.Add(t.Date)) keep.Add(f);
            foreach (var f in all)
                if (!keep.Contains(f)) File.Delete(f);
        }
    }
}
