using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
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
        /// <summary>The last write failed (it's retried until it works), or one has been running for over 10 s (later changes wait for it).</summary>
        WriteFailing = 5,
        /// <summary>The empty world has no save slot, so nothing is kept.</summary>
        NoSaveSlot = 6,
    }

    /// <summary>
    /// A safe text file per world, in the world's save folder (<c>GameSaves/SaveSlot_N/Mods/</c>), UTF-8 without a byte order
    /// mark. It loads when a free-roam world (the island or Space, which share the save slot) loads on the machine that owns
    /// it, is written through a temp file that's read back and checked, keeps backups, and recovers from a damaged file. It
    /// knows nothing about the content. Main thread: only the files of a <see cref="SaveLines"/> are written on another one.
    /// </summary>
    public sealed class ModWorldStore
    {
        private const string Log = "[world store] ";
        private const float WriteDelay = 2f, ReadGap = 0.5f, StuckAfter = 10f;
        private const int ReadTries = 5, QuitTries = 3, ReplaceTries = 5, ReplaceGapMs = 100, KeepNewest = 5, KeepDays = 7, PieceChars = 32 * 1024;
        private const string StampFormat = "yyyyMMdd-HHmmss";
        private static readonly float[] Backoff = { 5f, 15f, 60f };
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private static readonly List<ModWorldStore> Stores = new List<ModWorldStore>();
        // Writes not on disk yet, by file path. One outlives its world until it succeeds.
        private static readonly Dictionary<string, Pending> Writes = new Dictionary<string, Pending>();
        // Files already backed up (or found not worth it) since they were last loaded from disk.
        private static readonly HashSet<string> BackedUp = new HashSet<string>();
        // At most one writer per file: whoever finds one here leaves the file alone.
        private static readonly Dictionary<string, Job> Running = new Dictionary<string, Job>();
        // Writes given up while hung: their threads may still be running, so their temp files are theirs.
        private static readonly List<Job> GivenUp = new List<Job>();
        // By file path: the temp file left as the only copy by a replace that failed halfway. Not written over until a save works.
        private static readonly Dictionary<string, string> Kept = new Dictionary<string, string>();
        // Length and time of each file that was Good at load: while they're unchanged it needs no check before its backup.
        private static readonly Dictionary<string, Tuple<long, DateTime>> GoodAtLoad = new Dictionary<string, Tuple<long, DateTime>>();
        private static bool ready;
        // A new world's first save: one request at a time, and the world it was last logged for.
        private static bool saveAsked;
        private static object newWorld;
        // How long Flush and an unload wait for a write on the other thread.
        internal static int WorkerWaitMs = 10000;
        // The quit has one such limit for waiting on writes already running, all together, and one for its own writes:
        // the game saves only after Application.quitting, and a player ends a window that doesn't answer.
        internal static int QuitWaitMs = 5000;
        private static Stopwatch quitClock;
        // For the offline tests, null otherwise: called between the steps of a SaveLines write, on the writing thread.
        internal static Action<string, string> Step;
        // The replace itself (temp file, file), so the offline tests can make it fail the ways Windows does.
        internal static Action<string, string> ReplaceFile = (temp, file) => File.Replace(temp, file, null);

        private sealed class Places
        {
            internal int Slot;
            internal string Root, SlotDir, File, BackupDir, Temp, Name;
        }

        private sealed class Pending
        {
            internal ModWorldStore Owner;
            internal Places At;
            internal string Text;       // from Save
            internal string[] Lines;    // from SaveLines; one of the two is null
            internal float Due;
            internal int Failures;
            internal bool Quitting;     // its world was loaded when the quit began, so it isn't a deleted one
        }

        /// <summary>One write of <see cref="SaveLines"/>'s lines. <see cref="Write"/> may run on any thread and only touches .NET files.</summary>
        private sealed class Job
        {
            internal Pending Of;
            internal Places At;
            internal string Temp;
            internal string[] Lines;
            internal bool FirstWrite, CopyFirst;
            internal Thread Thread;
            internal float Since;       // when the thread was started
            internal bool Stuck;        // still running long after that
            // Held while the file is replaced; Abandoned is set under it, so an abandoned job never touches the file again.
            internal readonly object Gate = new object();
            internal bool Abandoned;
            // What came of it, read after the thread has ended.
            internal bool BackupSettled;
            internal bool OnlyCopy;     // the file is gone and Temp is kept
            internal string Warning;
            internal Exception Error;
        }

        private readonly PluginBase owner;
        private readonly string fileName;
        private readonly Func<string, ModWorldStoreVerdict> check;
        private Places at;              // set from the start of a load until the unload
        private Places lastAt;
        private bool loaded;
        // The game's data of the world this store last loaded in (GameWorld.ActiveWorld); kept through unloads.
        private object world;
        private int readFailures;
        private float nextRead;
        private string text, keptAs;
        private string[] lines;          // the last SaveLines, until Text is asked for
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

        /// <summary>The text on file, or the last one given to <see cref="Save"/> or <see cref="SaveLines"/> (joined when first asked for); null when there's no file yet, or nothing is loaded. With <see cref="ModWorldStoreState.Newer"/>, the newer file's text.</summary>
        public string Text => text ?? (lines == null ? null : text = string.Concat(lines));

        /// <summary>Loaded, and not <see cref="ModWorldStoreState.Newer"/> or <see cref="ModWorldStoreState.Blocked"/>.</summary>
        public bool CanSave => loaded && loadState != ModWorldStoreState.Newer && loadState != ModWorldStoreState.Blocked;

        /// <summary>How the loaded file is doing.</summary>
        public ModWorldStoreState State =>
            ModWorld.Kind == WorldKind.Empty ? ModWorldStoreState.NoSaveSlot :
            loaded && at != null && (Writes.TryGetValue(at.File, out var p) && p.Failures > 0 || Running.TryGetValue(at.File, out var job) && job.Stuck)
                ? ModWorldStoreState.WriteFailing : loadState;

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
                ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[{Callbacks.Name(owner)}] {fileName}: Save refused, the mod's check doesn't accept the text"));
                return false;
            }
            this.text = text;
            lines = null;
            var p = Waiting();
            p.Text = text;
            p.Lines = null;
            return true;
        }

        /// <summary>
        /// <see cref="Save"/> for a big text the mod already holds as pieces, such as one string per record: the file is the
        /// strings one after the other, with nothing between them. Only the list is copied here, and about 2 s later the file
        /// is written on another thread, so the game doesn't hitch. A newer save replaces one that's still waiting.
        /// <para>
        /// The mod's check isn't called on this text: the mod vouches for it, and a text its check doesn't accept is taken
        /// for a damaged file at the next load. The check may still run on the old file before its first backup.
        /// </para>
        /// False when <see cref="CanSave"/> is false, or <paramref name="lines"/> is null or holds a null.
        /// </summary>
        public bool SaveLines(IReadOnlyList<string> lines)
        {
            if (lines == null || !CanSave) return false;
            var copy = new string[lines.Count];
            for (int i = 0; i < copy.Length; i++)
                if ((copy[i] = lines[i]) == null)
                {
                    ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[{Callbacks.Name(owner)}] {fileName}: SaveLines refused, line {i} is null"));
                    return false;
                }
            text = null;
            this.lines = copy;
            var p = Waiting();
            p.Text = null;
            p.Lines = copy;
            return true;
        }

        /// <summary>The waiting write to put a new text in. One that's being written is left as it is: a new one waits behind it.</summary>
        private Pending Waiting()
        {
            if (!Writes.TryGetValue(at.File, out var p) || (Running.TryGetValue(at.File, out var job) && job.Of == p))
                Writes[at.File] = p = new Pending { At = at, Due = Time.realtimeSinceStartup + WriteDelay, Failures = p?.Failures ?? 0 };
            p.Owner = this;
            return p;
        }

        /// <summary>Writes what's waiting now, a write that failed earlier included.</summary>
        public void Flush()
        {
            foreach (var file in Writes.Values.Where(x => x.Owner == this).Select(x => x.At.File).ToList()) WriteNow(file);
        }

        /// <summary>Waits for a running write of the file, then writes what's left of it here.</summary>
        private static void WriteNow(string file)
        {
            Finish(file);
            // At quit a big text is left to OnQuit, which writes it with a limit.
            if (!Writes.TryGetValue(file, out var p)) return;
            p.Quitting = quitClock != null;
            if (quitClock == null || p.Lines == null) Run(p);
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
            // Nothing loads there, but the state is another one.
            if (ModWorld.Kind == WorldKind.Empty) foreach (var s in Stores.ToList()) s.RaiseChanged();
            if (!ModWorld.IsFreeRoam) return;
            foreach (var s in Stores.ToList()) s.LoadNow();
        }

        /// <summary>Called by WorldEvents after the mods' Unloading handlers, so what they save still gets in.</summary>
        internal static void UnloadAll()
        {
            foreach (var s in Stores.ToList()) s.UnloadNow();
        }

        /// <summary>The game is quitting: from here the waits share one limit, and no <see cref="SaveLines"/> file is written on the main thread.</summary>
        internal static void QuitBegins()
        {
            if (quitClock == null) quitClock = Stopwatch.StartNew();
        }

        private static void OnQuit()
        {
            try
            {
                QuitBegins();
                DropDeleted();
                var writing = new Stopwatch();   // runs only while the quit waits for one of its own writes
                foreach (var file in Writes.Values.Select(x => x.At.File).ToList())
                {
                    Finish(file);
                    string temp = null;
                    if (Running.TryGetValue(file, out var job))
                    {
                        // It hangs. Once it can no longer replace the file, what's newest is written here, through another temp file.
                        if (!Abandon(job))
                        {
                            ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}quitting while {file} is still being replaced"));
                            continue;
                        }
                        GiveUp(job);
                        temp = job.Temp + ".quit";
                    }
                    if (!Writes.TryGetValue(file, out var p)) continue;
                    bool done = false, hung = false;
                    for (int i = 0; i < QuitTries && !done && !hung; i++)
                    {
                        if (i > 0) System.Threading.Thread.Sleep(150);
                        done = p.Lines == null ? Run(p, temp) : QuitWrite(p, temp, writing, out hung);
                    }
                    // A hung one isn't given up: it holds the newest text and may still finish.
                    if (hung) ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}quitting while {p.At.File} is still being written"));
                    else if (!done) ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}quitting with {p.At.File} not saved after {QuitTries} tries"));
                }
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short(Log + "writing at quit failed: " + e)); }
        }

        /// <summary>One try at a lines write during the quit, on a thread of its own so that the wait has a limit.</summary>
        private static bool QuitWrite(Pending p, string temp, Stopwatch writing, out bool hung)
        {
            hung = false;
            if (!Writes.TryGetValue(p.At.File, out var current) || current != p) return true;
            var job = Start(p, temp ?? FreeTemp(p.At));
            if (job == null) return false;
            writing.Start();
            bool ended = job.Thread.Join(Left(writing));
            writing.Stop();
            if (ended) return Settle(job);
            hung = true;
            return false;
        }

        private static int Left(Stopwatch clock) => (int)Math.Max(0, QuitWaitMs - clock.ElapsedMilliseconds);

        /// <summary>A write still waiting for a world the player has deleted must not reach the next world in that slot.</summary>
        private static void DropDeleted()
        {
            if (Writes.Count == 0) return;
            foreach (var p in Writes.Values.Where(x => !x.Quitting && x.Owner.at != x.At && Directory.Exists(x.At.Root) && !File.Exists(x.At.SlotDir + "SlotInfo.sav")).ToList())
            {
                Writes.Remove(p.At.File);
                if (Running.TryGetValue(p.At.File, out var job) && Abandon(job)) GiveUp(job);
                ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short($"{Log}{p.At.File} wasn't saved: its world was deleted"));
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
                    if (Running.Count > 0)
                        foreach (var job in Running.Values.Where(x => x.Thread.Join(0)).ToList()) Settle(job);
                    if (Running.Count > 0)
                        foreach (var job in Running.Values.Where(x => !x.Stuck && now - x.Since > StuckAfter).ToList())
                        {
                            job.Stuck = true;
                            ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}{job.At.File} is still being written after {(int)StuckAfter} s; later changes wait for it"));
                            Notify(job.At.File);
                        }
                    DropDeleted();
                    if (Writes.Count > 0)
                        foreach (var p in Writes.Values.Where(x => now >= x.Due && !Running.ContainsKey(x.At.File)).ToList())
                            if (p.Lines != null) Start(p, FreeTemp(p.At)); else Run(p);
                    for (int i = 0; i < Stores.Count; i++)
                    {
                        var s = Stores[i];
                        if (s.at != null && !s.loaded && now >= s.nextRead) s.TryLoad();
                    }
                }
                catch (Exception e)
                {
                    if (!failed) ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short(Log + "update failed (later failures aren't logged): " + e));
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
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short(Log + "the save folder can't be found: " + e)); }
            if (root == null || slot < 1 || slot > 5) return;
            at = lastAt = PlacesFor(root, slot);
            readFailures = 0;
            TryLoad();
        }

        private void UnloadNow()
        {
            if (at == null) return;
            if (Writes.ContainsKey(at.File)) WriteNow(at.File);
            at = null;
            loaded = false;
            text = null;
            lines = null;
            recoveredFrom = null;
            keptAs = null;
            loadState = ModWorldStoreState.Ok;
            RaiseChanged();
        }

        private void Done(ModWorldStoreState state, string newText, DateTime? from = null, string kept = null, string[] newLines = null)
        {
            loadState = state;
            text = newText;
            lines = newLines;
            recoveredFrom = from;
            keptAs = kept;
            loaded = true;
            if (state != ModWorldStoreState.Blocked) world = ActiveWorld();
            if (state != ModWorldStoreState.Ok)
                ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short($"{Log}{at.File}: {state}{(from != null ? " from the backup of " + from.Value.ToString(StampFormat, CultureInfo.InvariantCulture) : kept != null ? ", kept as " + kept : "")}"));
            RaiseChanged();
        }

        private static object ActiveWorld()
        {
            // Unknown counts as another world, which only ever sets files aside.
            try { return GameWorld.ActiveWorld(); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short(Log + "the active world can't be found: " + e)); return null; }
        }

        private void TryLoad()
        {
            try { Load(); }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}loading {at.File} failed: {e}"));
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
                Done(ModWorldStoreState.Ok, waiting.Text, newLines: waiting.Lines);
                return;
            }
            BackedUp.Remove(at.File);
            GoodAtLoad.Remove(at.File);
            bool hasFile = File.Exists(at.File);
            var backups = Backups(at);

            // A new world has no SlotInfo.sav until the game first saves it: files found again in the world they were last
            // loaded in are its own, not an abandoned one's.
            bool known = GameCasts.SameObject(world, ActiveWorld());

            // The marker stays until the move is complete, so a half-finished one is never taken for this world's files.
            var marker = at.File + ".abandoned";
            // Everything was moved but the marker couldn't be deleted: left there, it would condemn this world's next file.
            if (!hasFile && backups.Count == 0 && File.Exists(marker)) File.Delete(marker);
            if ((hasFile || backups.Count > 0) && (File.Exists(marker) || !known && !File.Exists(at.SlotDir + "SlotInfo.sav")))
            {
                ModdingToolkitPlugin.LogSource?.LogInfo(LogPaths.Short($"{Log}slot {at.Slot} has no SlotInfo.sav, so {fileName} is from an abandoned world; setting it aside"));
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
                    ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}setting aside {at.File} failed: {e.Message}"));
                    Done(ModWorldStoreState.Blocked, null);
                    return;
                }
                Done(ModWorldStoreState.Ok, null);
                return;
            }

            if (hasFile)
            {
                string read;
                Tuple<long, DateTime> stamp0;
                try
                {
                    // Taken before the read: a change while reading shows later.
                    stamp0 = StampOf(at.File);
                    read = File.ReadAllText(at.File, Encoding.UTF8);
                }
                catch (Exception e)
                {
                    if (++readFailures < ReadTries) { nextRead = Time.realtimeSinceStartup + ReadGap; return; }
                    ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}can't read {at.File}: {e.Message}"));
                    Done(ModWorldStoreState.Blocked, null);
                    return;
                }
                var verdict = Check(read);
                if (verdict == null) { Done(ModWorldStoreState.Blocked, null); return; }   // the check threw: that says nothing about the file
                if (verdict == ModWorldStoreVerdict.Good)
                {
                    GoodAtLoad[at.File] = stamp0;
                    Done(ModWorldStoreState.Ok, read);
                    return;
                }
                if (verdict == ModWorldStoreVerdict.Newer) { Done(ModWorldStoreState.Newer, read); return; }
                // Before anything moves: a check that throws on a backup leaves every file where it is.
                if (!FindBackup(backups, out var from, out var saved)) { Done(ModWorldStoreState.Blocked, null); return; }
                var kept = Free(at.File + ".damaged-" + Stamp());
                try { File.Move(at.File, kept); }
                catch (Exception e)
                {
                    ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}{at.File} is damaged and can't be moved aside: {e.Message}"));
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
                catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short($"{Log}can't read backup {b}: {e.Message}")); continue; }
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
                ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"[{Callbacks.Name(owner)}] the check of {fileName} threw: {e}"));
                return null;
            }
        }

        /// <summary>One try at a waiting write, on this thread. True when it's on disk.</summary>
        private static bool Run(Pending p, string temp = null)
        {
            // A Changed handler may have written or replaced this one while a caller walked its copy of the list.
            if (!Writes.TryGetValue(p.At.File, out var current) || current != p) return true;
            var at = p.At;
            var store = p.Owner;
            // Another thread is writing this file: it waits.
            if (Running.ContainsKey(at.File)) return false;
            if (temp == null) temp = FreeTemp(at);
            if (p.Lines != null)
            {
                var job = Prepare(p, temp);
                if (job == null) return false;
                Write(job);
                return Settle(job);
            }
            bool replacing = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(at.File));
                if (!BackedUp.Contains(at.File))
                {
                    var was = File.Exists(at.File) ? store.Check(File.ReadAllText(at.File, Encoding.UTF8)) : ModWorldStoreVerdict.Damaged;
                    if (was == null) throw new IOException("the mod's check threw");
                    if (was == ModWorldStoreVerdict.Good) Warn(Backup(at));
                    BackedUp.Add(at.File);
                }
                // Forced to disk before the rename, or a power cut can leave an empty file.
                using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var bytes = Utf8.GetBytes(p.Text);
                    f.Write(bytes, 0, bytes.Length);
                    f.Flush(true);
                }
                var back = File.ReadAllText(temp, Encoding.UTF8);
                if (back != p.Text) throw new IOException("the temp file reads back differently");
                if (store.Check(back) != ModWorldStoreVerdict.Good) throw new IOException("the mod's check refuses the text");
                replacing = File.Exists(at.File);
                Replace(temp, at.File);
            }
            catch (Exception e)
            {
                if (DropTemp(temp, at.File, replacing)) Kept[at.File] = temp;
                Failed(at.File, e);
                return false;
            }
            Succeeded(p);
            return true;
        }

        private static void Failed(string file, Exception e)
        {
            if (!Writes.TryGetValue(file, out var p)) return;
            int failures = p.Failures;
            if (failures == 0) ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short($"{Log}could not save {file}: {e.Message}; retrying"));
            p.Due = Time.realtimeSinceStartup + Backoff[Math.Min(failures, Backoff.Length - 1)];
            p.Failures++;
            if (failures == 0) Notify(file);
        }

        /// <summary>True when it told the mods that the state changed.</summary>
        private static bool Succeeded(Pending written)
        {
            var file = written.At.File;
            if (!Writes.TryGetValue(file, out var p)) return false;
            int failures = p.Failures;
            Kept.Remove(file);
            // A newer one that came meanwhile stays, and waits its turn.
            if (p == written) Writes.Remove(file); else p.Failures = 0;
            if (failures > 0)
            {
                ModdingToolkitPlugin.LogSource?.LogInfo(LogPaths.Short($"{Log}saved {file} after {failures} failed attempt(s)"));
                Notify(file);
            }
            AskFirstSave(written);
            return failures > 0;
        }

        /// <summary>
        /// The game hasn't saved this world yet, so after a crash its slot would count as empty and the file as abandoned:
        /// the game is asked to save it. A request that fails is made again after the next write.
        /// </summary>
        private static void AskFirstSave(Pending written)
        {
            var store = written.Owner;
            if (saveAsked || quitClock != null || store.at != written.At || File.Exists(written.At.SlotDir + "SlotInfo.sav")) return;
            saveAsked = true;
            var current = ActiveWorld();
            if (!GameCasts.SameObject(newWorld, current))
            {
                newWorld = current;
                ModdingToolkitPlugin.LogSource?.LogInfo(LogPaths.Short(Log + "a new world with changes: asking the game to save it"));
            }
            SavesFeature.SaveNow(store.owner, _ => saveAsked = false);
        }

        // ------------------------------------------------------------------ writing lines

        /// <summary>The main thread's part before a write: whether the old file gets a backup. Null when that failed.</summary>
        private static Job Prepare(Pending p, string temp)
        {
            var at = p.At;
            var job = new Job { Of = p, At = at, Temp = temp, Lines = p.Lines, FirstWrite = !BackedUp.Contains(at.File) };
            if (!job.FirstWrite) return job;
            try
            {
                if (!File.Exists(at.File)) return job;
                if (GoodAtLoad.TryGetValue(at.File, out var good) && good.Equals(StampOf(at.File))) job.CopyFirst = true;
                else
                {
                    var was = p.Owner.Check(File.ReadAllText(at.File, Encoding.UTF8));
                    if (was == null) throw new IOException("the mod's check threw");
                    job.CopyFirst = was == ModWorldStoreVerdict.Good;
                }
                return job;
            }
            catch (Exception e)
            {
                Failed(at.File, e);
                return null;
            }
        }

        /// <summary>Starts a lines write on its own thread; null when that failed.</summary>
        private static Job Start(Pending p, string temp)
        {
            var job = Prepare(p, temp);
            if (job == null) return null;
            try
            {
                job.Thread = new Thread(() => Write(job)) { IsBackground = true, Name = "toolkit world store" };
                job.Since = Time.realtimeSinceStartup;
                job.Thread.Start();
                Running[p.At.File] = job;
                return job;
            }
            catch (Exception e)
            {
                Failed(p.At.File, e);
                return null;
            }
        }

        /// <summary>The files' part of a write. No Unity, game, BepInEx or mod code, and nothing thrown: it may be on a thread of its own.</summary>
        private static void Write(Job job)
        {
            var at = job.At;
            bool replacing = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(at.File));
                if (job.FirstWrite)
                {
                    Step?.Invoke("backup", job.Temp);
                    if (job.CopyFirst) job.Warning = Backup(at);
                    job.BackupSettled = true;
                }
                Step?.Invoke("open", job.Temp);
                using (var f = new FileStream(job.Temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    Pieces(job.Lines, (bytes, n) => f.Write(bytes, 0, n), () =>
                    {
                        if (Step == null) return;
                        f.Flush();
                        Step("half", job.Temp);
                    });
                    Step?.Invoke("written", job.Temp);
                    // Forced to disk before the rename, or a power cut can leave an empty file.
                    f.Flush(true);
                }
                Step?.Invoke("flushed", job.Temp);
                Compare(job.Temp, job.Lines);
                Step?.Invoke("compared", job.Temp);
                lock (job.Gate)
                {
                    if (job.Abandoned) throw new IOException("the write was given up");
                    Step?.Invoke("replacing", job.Temp);
                    replacing = File.Exists(at.File);
                    // Antivirus or the game's copy of the save folder can hold the file for a moment.
                    for (int i = 1; ; i++)
                        try
                        {
                            Replace(job.Temp, at.File);
                            break;
                        }
                        catch (Exception e) when (i < ReplaceTries && (e is IOException || e is UnauthorizedAccessException))
                        {
                            System.Threading.Thread.Sleep(ReplaceGapMs);
                        }
                }
                Step?.Invoke("replaced", job.Temp);
            }
            catch (Exception e)
            {
                job.Error = e;
                job.OnlyCopy = DropTemp(job.Temp, at.File, replacing);
            }
        }

        /// <summary>
        /// Puts the temp file in the file's place. A replace can fail halfway (Windows, "unable to move replacement"): the old
        /// file is gone and the new one still has its temp name, so it's moved then.
        /// </summary>
        private static void Replace(string temp, string file)
        {
            if (!File.Exists(file)) { File.Move(temp, file); return; }
            try { ReplaceFile(temp, file); }
            catch (Exception) when (!File.Exists(file) && File.Exists(temp)) { File.Move(temp, file); }
        }

        /// <summary>Deletes a failed write's temp file, unless the file it was replacing is gone: then it's kept, and true.</summary>
        private static bool DropTemp(string temp, string file, bool replacing)
        {
            try
            {
                if (!File.Exists(temp)) return false;
                if (replacing && !File.Exists(file)) return true;
                File.Delete(temp);
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>The lines as one UTF-8 text, handed out in pieces; <paramref name="halfway"/> is called once in the middle.</summary>
        private static void Pieces(string[] lines, Action<byte[], int> piece, Action halfway = null)
        {
            var encoder = Utf8.GetEncoder();
            var chars = new char[PieceChars];
            var bytes = new byte[Utf8.GetMaxByteCount(PieceChars)];
            int n = 0;
            void Out(bool last)
            {
                int count = encoder.GetBytes(chars, 0, n, bytes, 0, last);
                n = 0;
                if (count > 0) piece(bytes, count);
            }
            for (int i = 0; i < lines.Length; i++)
            {
                if (i == lines.Length / 2 && halfway != null) { Out(false); halfway(); }
                var line = lines[i];
                for (int from = 0; from < line.Length;)
                {
                    int take = Math.Min(line.Length - from, PieceChars - n);
                    line.CopyTo(from, chars, n, take);
                    n += take;
                    from += take;
                    if (n == PieceChars) Out(false);
                }
            }
            Out(true);
        }

        /// <summary>Throws unless the file holds exactly the lines' bytes.</summary>
        private static void Compare(string file, string[] lines)
        {
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var back = new byte[Utf8.GetMaxByteCount(PieceChars)];
                bool same = true;
                Pieces(lines, (bytes, n) =>
                {
                    for (int got = 0; same && got < n;)
                    {
                        int read = f.Read(back, got, n - got);
                        if (read <= 0) same = false; else got += read;
                    }
                    for (int i = 0; same && i < n; i++) same = back[i] == bytes[i];
                });
                if (!same || f.ReadByte() != -1) throw new IOException("the temp file reads back differently");
            }
        }

        /// <summary>Takes a finished write's result, on the main thread. True when it's on disk.</summary>
        private static bool Settle(Job job)
        {
            var file = job.At.File;
            if (Running.TryGetValue(file, out var running) && running == job) Running.Remove(file);
            if (job.Abandoned) return false;
            if (job.BackupSettled) BackedUp.Add(file);
            Warn(job.Warning);
            if (job.OnlyCopy) Kept[file] = job.Temp;
            if (job.Error != null)
            {
                bool waiting = Writes.ContainsKey(file);
                Failed(file, job.Error);
                if (job.Stuck && !waiting) Notify(file);
                return false;
            }
            if (!Succeeded(job.Of) && job.Stuck) Notify(file);
            return true;
        }

        /// <summary>Waits up to <see cref="WorkerWaitMs"/> (at quit, what's left of the quit's limit) for the file's running write. One that takes longer stays in <see cref="Running"/>.</summary>
        private static void Finish(string file)
        {
            if (!Running.TryGetValue(file, out var job)) return;
            int wait = quitClock == null ? WorkerWaitMs : Left(quitClock);
            if (job.Thread.Join(wait)) Settle(job);
            else ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short($"{Log}{file} is still being written after a wait of {wait} ms"));
        }

        /// <summary>Stops a running write from replacing the file. False when it's in the middle of doing that.</summary>
        private static bool Abandon(Job job)
        {
            if (!Monitor.TryEnter(job.Gate, 1000)) return false;
            job.Abandoned = true;
            Monitor.Exit(job.Gate);
            return true;
        }

        /// <summary>Forgets an abandoned write, so the next one of its file doesn't wait for a hung thread.</summary>
        private static void GiveUp(Job job)
        {
            Running.Remove(job.At.File);
            GivenUp.Add(job);
        }

        /// <summary>The file's temp path, or one beside it while a given-up thread still has that, or it holds the only copy.</summary>
        private static string FreeTemp(Places at)
        {
            GivenUp.RemoveAll(x => !x.Thread.IsAlive);
            var temp = at.Temp;
            Kept.TryGetValue(at.File, out var kept);
            for (int i = 2; temp == kept || GivenUp.Any(x => x.Temp == temp); i++) temp = at.Temp + "." + i;
            return temp;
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

        private static Tuple<long, DateTime> StampOf(string file)
        {
            var info = new FileInfo(file);
            return Tuple.Create(info.Length, info.LastWriteTimeUtc);
        }

        private static void Warn(string warning)
        {
            if (warning != null) ModdingToolkitPlugin.LogSource?.LogWarning(LogPaths.Short(Log + warning));
        }

        /// <summary>Copies the file into the backups. The result is a warning for the log, or null: this runs on either thread.</summary>
        private static string Backup(Places at)
        {
            Directory.CreateDirectory(at.BackupDir);
            var time = DateTime.Now;
            string to;
            while (File.Exists(to = at.BackupDir + at.Name + "." + time.ToString(StampFormat, CultureInfo.InvariantCulture))) time = time.AddSeconds(1);
            File.Copy(at.File, to);
            try { Prune(at); }
            catch (Exception e) { return $"pruning old backups of {at.File} failed: {e.Message}"; }
            return null;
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
