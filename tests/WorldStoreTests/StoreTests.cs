using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using ModdingToolkit;
using UnityEngine;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

public sealed class StoreTests : IDisposable
{
    private const string Name = "test.mod.map";
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Action<string, string> RealReplace = ModWorldStore.ReplaceFile;

    private readonly string dir;
    private string root;
    private readonly PluginBase mod = new PluginBase();
    private readonly ModdingToolkitPlugin plugin = new ModdingToolkitPlugin();
    private readonly List<string> checkedTexts = new List<string>();
    private readonly List<Thread> releasers = new List<Thread>();
    private readonly ManualResetEventSlim release = new ManualResetEventSlim();
    private readonly ManualResetEventSlim reached = new ManualResetEventSlim();
    private ModWorldStore store;

    public StoreTests()
    {
        Main.Thread = Environment.CurrentManagedThreadId;
        dir = Path.Combine(Path.GetTempPath(), "worldstore-" + Guid.NewGuid().ToString("N"));
        Start(Path.Combine(dir, "run"));
    }

    public void Dispose()
    {
        release.Set();
        Reset();
        Assert.Empty(Main.Elsewhere);
        foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories)) Writable(d, true);
        Directory.Delete(dir, true);
    }

    // ------------------------------------------------------------------ the harness

    private static object Static(string field) => typeof(ModWorldStore).GetField(field, Hidden).GetValue(null);

    /// <summary>Forgets everything the store holds, as a new start of the game does.</summary>
    private void Reset()
    {
        var running = (IDictionary)Static("Running");
        foreach (var job in running.Values.Cast<object>().ToList())
            ((Thread)job.GetType().GetField("Thread", Hidden).GetValue(job)).Join();
        running.Clear();
        JoinGivenUp();
        ((IList)Static("GivenUp")).Clear();
        ((IList)Static("Stores")).Clear();
        ((IDictionary)Static("Writes")).Clear();
        ((IDictionary)Static("GoodAtLoad")).Clear();
        ((HashSet<string>)Static("BackedUp")).Clear();
        typeof(ModWorldStore).GetField("ready", Hidden).SetValue(null, false);
        ((IDictionary)Static("Kept")).Clear();
        ModWorldStore.ReplaceFile = RealReplace;
        ModWorldStore.Step = null;
        ModWorldStore.WorkerWaitMs = 10000;
        ModWorldStore.QuitWaitMs = 5000;
        typeof(ModWorldStore).GetField("quitClock", Hidden).SetValue(null, null);
        typeof(ModWorldStore).GetField("saveAsked", Hidden).SetValue(null, false);
        typeof(ModWorldStore).GetField("newWorld", Hidden).SetValue(null, null);
        SavesFeature.Asked.Clear();
        GameWorld.World = new object();
        Application.Forget();
    }

    /// <summary>Waits for the threads of the writes the store gave up.</summary>
    private static void JoinGivenUp()
    {
        foreach (var job in ((IList)Static("GivenUp")).Cast<object>())
            Assert.True(((Thread)job.GetType().GetField("Thread", Hidden).GetValue(job)).Join(20000));
    }

    private void Init()
    {
        ModWorldStore.Init(plugin);
        Tick();                                               // up to the pump's first wait
    }

    private void Start(string at, bool slotInfo = true)
    {
        root = at + "/Wobbly Life/";
        Directory.CreateDirectory(Slot);
        if (slotInfo) File.WriteAllText(Slot + "SlotInfo.sav", "x");
        GameWorld.Root = root;
        ModdingToolkitPlugin.LogSource = new Log();
        store = ModWorldStore.For(mod, Name, Verdict);
        Init();
    }

    /// <summary>A new start of the game on the files as they are.</summary>
    private void Restart()
    {
        Reset();
        ModdingToolkitPlugin.LogSource = new Log();
        store = ModWorldStore.For(mod, Name, Verdict);
        Init();
        LoadWorld();
    }

    private ModWorldStoreVerdict Verdict(string t)
    {
        Main.Use("check");
        checkedTexts.Add(t);
        if (t.StartsWith("NEWER")) return ModWorldStoreVerdict.Newer;
        return t.StartsWith("BEGIN\n") && t.EndsWith("END\n") ? ModWorldStoreVerdict.Good : ModWorldStoreVerdict.Damaged;
    }

    private string Slot => root + "GameSaves/SaveSlot_1/";
    private string Mods => Slot + "Mods/";
    private string Map => Mods + Name;
    private string BackupDir => Mods + "backups/";
    private string OnDisk => File.Exists(Map) ? File.ReadAllText(Map) : null;
    private List<string> Backups => Directory.Exists(BackupDir) ? Directory.GetFiles(BackupDir).OrderBy(x => x, StringComparer.Ordinal).ToList() : new List<string>();
    private static List<string> Errors => ModdingToolkitPlugin.LogSource.Lines.Where(x => x.StartsWith("error")).ToList();

    private static string[] Content(string tag, int records = 3000) =>
        new[] { "BEGIN\n" }.Concat(Enumerable.Range(0, records).Select(i => $"{tag} record {i} é漢 😀,\n")).Concat(new[] { "END\n" }).ToArray();

    private static string Joined(string[] lines) => string.Concat(lines);

    private void LoadWorld() => typeof(ModWorldStore).GetMethod("LoadNow", Hidden).Invoke(store, null);

    private void Tick() => Assert.True(plugin.Pump.MoveNext());

    /// <summary>The pump, with the clock running, until nothing waits and nothing is being written.</summary>
    private void Settle()
    {
        var writes = (IDictionary)Static("Writes");
        var running = (IDictionary)Static("Running");
        for (int i = 0; i < 2000 && (writes.Count > 0 || running.Count > 0); i++)
        {
            if (running.Count == 0) Time.Now += 5;
            Tick();
            Thread.Sleep(2);
        }
        Assert.Empty(writes);
        Assert.Empty(running);
    }

    /// <summary>Lets the delay pass, so the write starts.</summary>
    private void Due()
    {
        Time.Now += 2.1f;
        Tick();
    }

    /// <summary>A file with this content, written and loaded in an earlier run of the game.</summary>
    private void Existing(string[] lines)
    {
        Directory.CreateDirectory(Mods);
        File.WriteAllText(Map, Joined(lines));
        LoadWorld();
    }

    private void Release(int afterMs)
    {
        var t = new Thread(() => { Thread.Sleep(afterMs); release.Set(); });
        releasers.Add(t);
        t.Start();
    }

    /// <summary>The first write that gets to this step waits there for <see cref="release"/>. Also counts writers at once.</summary>
    private Writers Block(string step)
    {
        var writers = new Writers();
        bool blocked = false;
        ModWorldStore.Step = (s, temp) =>
        {
            writers.Note(s, temp);
            if (s != step || blocked) return;
            blocked = true;
            reached.Set();
            release.Wait();
        };
        return writers;
    }

    private sealed class Writers
    {
        private int now;
        public int Most, Started;
        public readonly List<string> Replaced = new List<string>(), Temps = new List<string>();
        public Func<string> Read;
        public void Note(string step, string temp)
        {
            if (step == "open") { Started++; Temps.Add(temp); Most = Math.Max(Most, Interlocked.Increment(ref now)); }
            if (step == "replaced") { if (Read != null) Replaced.Add(Read()); Interlocked.Decrement(ref now); }
        }
    }

    private static void Writable(string folder, bool yes)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(folder, yes ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.UserRead | UnixFileMode.UserExecute);
    }

    // Through cp: .NET itself refuses to read a file the writer holds.
    private static void CopyTree(string from, string to)
    {
        using var cp = System.Diagnostics.Process.Start("cp", new[] { "-a", from, to });
        cp.WaitForExit();
        Assert.Equal(0, cp.ExitCode);
    }

    // ------------------------------------------------------------------ a world the game hasn't saved yet

    private string SlotInfo => Slot + "SlotInfo.sav";
    private string[] SetAside => Directory.GetFiles(Mods, Name + ".old-*");

    /// <summary>A new world: no SlotInfo.sav, and a text written in it.</summary>
    private string WrittenInANewWorld()
    {
        File.Delete(SlotInfo);
        LoadWorld();
        var text = Joined(Content("built"));
        Assert.True(store.Save(text));
        Settle();
        Assert.Equal(text, OnDisk);
        return text;
    }

    [Fact]
    public void TheEmptyWorldHasNoSaveSlot()
    {
        var text = WrittenInANewWorld();
        ModWorldStore.UnloadAll();
        var changes = 0;
        store.Changed += () => changes++;
        ModWorld.Kind = WorldKind.Empty;
        try
        {
            ModWorld.Load();
            Assert.NotEqual(0, changes);
            Assert.False(store.IsLoaded);
            Assert.Equal(ModWorldStoreState.NoSaveSlot, store.State);
            Assert.False(store.CanSave);
            Assert.False(store.Save("BEGIN\nempty END\n"));
            Assert.Equal(text, OnDisk);
        }
        finally { ModWorld.Kind = WorldKind.Island; }
        LoadWorld();
        Assert.Equal(ModWorldStoreState.Ok, store.State);
        Assert.Equal(text, store.Text);
    }

    [Fact]
    public void AnUnsavedWorldLoadedAgainKeepsItsText()
    {
        var text = WrittenInANewWorld();
        ModWorldStore.UnloadAll();
        LoadWorld();
        Assert.Equal(text, store.Text);
        Assert.Equal(text, OnDisk);
        Assert.Empty(SetAside);
    }

    [Fact]
    public void AnotherWorldInTheSlotSetsItAside()
    {
        var text = WrittenInANewWorld();
        ModWorldStore.UnloadAll();
        GameWorld.World = new object();
        LoadWorld();
        Assert.Null(store.Text);
        Assert.Null(OnDisk);
        Assert.Equal(text, File.ReadAllText(Assert.Single(SetAside)));
    }

    [Fact]
    public void ALeftoverMarkerSetsAsideEvenInTheSameWorld()
    {
        var text = WrittenInANewWorld();
        ModWorldStore.UnloadAll();
        File.WriteAllText(Map + ".abandoned", "");
        LoadWorld();
        Assert.Null(store.Text);
        Assert.Equal(text, File.ReadAllText(Assert.Single(SetAside)));
        Assert.False(File.Exists(Map + ".abandoned"));
    }

    [Fact]
    public void ACrashBeforeTheGamesFirstSaveSetsItAside()
    {
        var text = WrittenInANewWorld();
        Restart();
        Assert.Null(store.Text);
        Assert.Equal(text, File.ReadAllText(Assert.Single(SetAside)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriteInAnUnsavedWorldAsksForOneSave(bool lines)
    {
        File.Delete(SlotInfo);
        LoadWorld();
        Assert.Empty(SavesFeature.Asked);
        void Write(string tag)
        {
            if (lines) Assert.True(store.SaveLines(Content(tag))); else Assert.True(store.Save(Joined(Content(tag))));
            Settle();
        }
        Write("a");
        Assert.Single(SavesFeature.Asked);
        Write("b");
        Assert.Single(SavesFeature.Asked);                    // one at a time
        SavesFeature.Asked[0](false);
        Write("c");
        Assert.Equal(2, SavesFeature.Asked.Count);            // a failed one is made again after the next write
        SavesFeature.Asked[1](true);
        File.WriteAllText(SlotInfo, "x");
        Write("d");
        Assert.Equal(2, SavesFeature.Asked.Count);
        Assert.Single(ModdingToolkitPlugin.LogSource.Lines, x => x.Contains("asking the game to save it"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoSaveIsAskedForWhileQuitting(bool lines)
    {
        File.Delete(SlotInfo);
        LoadWorld();
        if (lines) store.SaveLines(Content("a")); else store.Save(Joined(Content("a")));
        Application.Quit();
        Assert.Equal(Joined(Content("a")), OnDisk);
        Assert.Empty(SavesFeature.Asked);
    }

    // ------------------------------------------------------------------ the text

    [Fact]
    public void TheFileIsTheLinesJoinedByteForByte()
    {
        // Longer than one piece, with a surrogate pair on the piece's edge.
        var lines = new[] { "BEGIN\n", new string('a', 32 * 1024 - 7) + "😀" + new string('é', 100000), "", "x😀\n", "END\n" };
        LoadWorld();
        Assert.True(store.SaveLines(lines));
        Assert.Equal(Joined(lines), store.Text);
        Settle();
        Assert.Equal(new UTF8Encoding(false).GetBytes(Joined(lines)), File.ReadAllBytes(Map));
        Assert.Empty(Errors);
        Restart();
        Assert.Equal(Joined(lines), store.Text);
        Assert.Equal(ModWorldStoreState.Ok, store.State);
    }

    [Fact]
    public void TheListIsCopiedAndTheModsCheckIsNotAsked()
    {
        LoadWorld();
        var lines = Content("new").ToList();
        var expected = string.Concat(lines);
        checkedTexts.Clear();
        Assert.True(store.SaveLines(lines));
        lines[1] = "changed later\n";
        lines.RemoveAt(2);
        Settle();
        Assert.Equal(expected, OnDisk);
        Assert.Equal(expected, store.Text);
        Assert.Empty(checkedTexts);
    }

    [Fact]
    public void RefusedWhenItCannotBeSaved()
    {
        Assert.False(store.SaveLines(Content("x")));          // nothing loaded
        LoadWorld();
        Assert.False(store.SaveLines(null));
        Assert.False(store.SaveLines(new[] { "BEGIN\n", null, "END\n" }));
        Settle();
        Assert.Null(OnDisk);
        Directory.CreateDirectory(Mods);
        File.WriteAllText(Map, "NEWER");
        Restart();
        Assert.False(store.SaveLines(Content("x")));
        Settle();
        Assert.Equal("NEWER", OnDisk);
    }

    [Fact]
    public void SaveWithATextStaysOnTheMainThreadAndChecked()
    {
        LoadWorld();
        int steps = 0;
        ModWorldStore.Step = (s, t) => steps++;
        Assert.False(store.Save("half"));
        var text = Joined(Content("text"));
        checkedTexts.Clear();
        Assert.True(store.Save(text));
        Assert.Null(OnDisk);
        Due();
        Assert.Equal(text, OnDisk);                           // written by that very frame
        Assert.Equal(2, checkedTexts.Count);                  // in Save and on the text read back
        Assert.Equal(0, steps);
    }

    // ------------------------------------------------------------------ cut off and failing

    public static TheoryData<string> Steps => new TheoryData<string> { "backup", "open", "half", "written", "flushed", "compared", "replaced" };

    /// <summary>The disk as it is at each step, as a power cut would leave it, opened by a new start of the game.</summary>
    [Theory, MemberData(nameof(Steps))]
    public void CutOffAtAnyStepTheOldOrTheNewContentLoads(string step)
    {
        var old = Content("old");
        var next = Content("new", 4000);
        Existing(old);
        var cut = Path.Combine(dir, "cut");
        bool taken = false;
        ModWorldStore.Step = (s, temp) =>
        {
            if (s != step || taken) return;
            taken = true;
            CopyTree(Path.Combine(dir, "run"), cut);
        };
        store.SaveLines(next);
        Settle();
        Assert.True(taken);
        Reset();
        Start(cut, slotInfo: false);
        LoadWorld();
        Assert.Equal(ModWorldStoreState.Ok, store.State);
        Assert.Equal(Joined(step == "replaced" ? next : old), store.Text);
        Assert.Equal(store.Text, OnDisk);
    }

    [Theory, MemberData(nameof(Steps))]
    public void AFailureAtAnyStepKeepsAWholeFileAndIsRetried(string step)
    {
        var old = Content("old");
        var next = Content("new", 4000);
        Existing(old);
        bool failed = false;
        var states = new List<ModWorldStoreState>();
        store.Changed += () => states.Add(store.State);
        ModWorldStore.Step = (s, temp) =>
        {
            if (s != step || failed) return;
            failed = true;
            throw new NullReferenceException("made to fail at " + step);   // not an IOException: anything must be caught
        };
        store.SaveLines(next);
        Due();
        SpinUntilIdle();
        Assert.True(failed);
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);
        Assert.Equal(Joined(step == "replaced" ? next : old), OnDisk);
        Assert.Contains(Errors, x => x.Contains("made to fail at " + step) && x.Contains("retrying"));
        Settle();
        Assert.Equal(Joined(next), OnDisk);
        Assert.Equal(ModWorldStoreState.Ok, store.State);
        Assert.Equal(new[] { ModWorldStoreState.WriteFailing, ModWorldStoreState.Ok }, states);
        Assert.Single(Backups);
        Assert.Equal(Joined(old), File.ReadAllText(Backups[0]));
    }

    /// <summary>Waits for the writing thread and lets the pump take its result, without moving the clock.</summary>
    private void SpinUntilIdle()
    {
        var running = (IDictionary)Static("Running");
        for (int i = 0; i < 2000 && running.Count > 0; i++) { Thread.Sleep(2); Tick(); }
        Assert.Empty(running);
    }

    private void FailsThenSaves(string[] old, string[] next)
    {
        Due();
        SpinUntilIdle();
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);
        Assert.Equal(Joined(old), OnDisk);
        Assert.Equal(Joined(next), store.Text);
    }

    private void Saved(string[] next)
    {
        Settle();
        Assert.Equal(Joined(next), OnDisk);
        Assert.Equal(ModWorldStoreState.Ok, store.State);
    }

    [Theory]
    [InlineData("flip")]
    [InlineData("cut")]
    [InlineData("longer")]
    public void ACompareThatFailsLeavesTheOldFile(string how)
    {
        var old = Content("old");
        var next = Content("new");
        Existing(old);
        bool done = false;
        ModWorldStore.Step = (s, temp) =>
        {
            if (s != "flushed" || done) return;
            done = true;
            var bytes = File.ReadAllBytes(temp);
            if (how == "flip") bytes[bytes.Length / 2] ^= 1;
            else Array.Resize(ref bytes, bytes.Length + (how == "cut" ? -1 : 1));
            File.WriteAllBytes(temp, bytes);
        };
        store.SaveLines(next);
        FailsThenSaves(old, next);
        Assert.Contains(Errors, x => x.Contains("reads back differently"));
        Saved(next);
    }

    [Fact]
    public void ALockedTempFileIsRetried()
    {
        var old = Content("old");
        var next = Content("new");
        Existing(old);
        var temp = (string)typeof(ModWorldStore).GetProperty("TempPath", Hidden).GetValue(store);
        using (new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            store.SaveLines(next);
            FailsThenSaves(old, next);
        }
        Saved(next);
    }

    [Fact]
    public void AFullDiskLeavesTheOldFile()
    {
        if (!File.Exists("/dev/full")) return;
        var old = Content("old");
        var next = Content("new");
        Existing(old);
        bool done = false;
        ModWorldStore.Step = (s, temp) =>
        {
            if (s != "open" || done) return;
            done = true;
            File.CreateSymbolicLink(temp, "/dev/full");
        };
        store.SaveLines(next);
        FailsThenSaves(old, next);
        Assert.Contains(Errors, x => x.Contains("No space left"));
        Saved(next);
    }

    [Fact]
    public void AFolderThatCannotBeWrittenIsRetried()
    {
        if (OperatingSystem.IsWindows()) return;
        var old = Content("old");
        var next = Content("new");
        Existing(old);
        Writable(Mods, false);
        store.SaveLines(next);
        FailsThenSaves(old, next);
        Writable(Mods, true);
        Saved(next);
    }

    [Fact]
    public void AFolderThatGoesMissingIsMadeAgain()
    {
        var next = Content("new");
        Existing(Content("old"));
        bool done = false;
        ModWorldStore.Step = (s, temp) =>
        {
            if (s != "compared" || done) return;
            done = true;
            Directory.Delete(Mods, true);
        };
        store.SaveLines(next);
        Due();
        SpinUntilIdle();
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);
        Saved(next);
    }

    // ------------------------------------------------------------------ the replace

    /// <summary>Writes the content through SaveLines, or through Save on this thread.</summary>
    private void SaveAndRun(string[] content, bool withText)
    {
        if (withText) Assert.True(store.Save(Joined(content))); else Assert.True(store.SaveLines(content));
        Due();
        SpinUntilIdle();
    }

    /// <summary>Windows' "unable to move replacement": the old file is gone, the new one still has its temp name.</summary>
    private static void FailHalfway(string temp, string file)
    {
        File.Delete(file);
        // Not an IOException, which the writing thread would try again anyway and so hide a missing move.
        throw new InvalidOperationException("halfway");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReplaceThatFailsHalfwayStillSaves(bool withText)
    {
        var next = Content("new");
        Existing(Content("old"));
        ModWorldStore.ReplaceFile = FailHalfway;
        SaveAndRun(next, withText);
        Assert.Equal(Joined(next), OnDisk);
        Assert.Equal(ModWorldStoreState.Ok, store.State);
        Assert.Empty(Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheOnlyNewCopyIsKeptUntilASaveWorks(bool withText)
    {
        var next = Content("new");
        Existing(Content("old"));
        var temp = (string)typeof(ModWorldStore).GetProperty("TempPath", Hidden).GetValue(store);
        ModWorldStore.ReplaceFile = (t, file) =>
        {
            File.Delete(file);
            Directory.CreateDirectory(file);                  // so the move can't work either
            throw new IOException("halfway");
        };
        SaveAndRun(next, withText);
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);
        Assert.Equal(Joined(next), File.ReadAllText(temp));
        // The retry fails while it writes, which must not cost that copy.
        ModWorldStore.ReplaceFile = RealReplace;
        bool tried = false;
        ModWorldStore.Step = (s, t) =>
        {
            if (s != "half") return;
            tried = true;
            throw new IOException("disk full");
        };
        if (withText) Directory.CreateDirectory(temp + ".2"); // a text's write has no steps: its temp can't be opened
        Time.Now += 6;
        Tick();
        SpinUntilIdle();
        Assert.Equal(!withText, tried);
        Assert.Equal(Joined(next), File.ReadAllText(temp));
        ModWorldStore.Step = null;
        if (withText) Directory.Delete(temp + ".2");
        Directory.Delete(Map);
        Settle();
        Assert.Equal(Joined(next), OnDisk);
        Assert.Equal(ModWorldStoreState.Ok, store.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMapFileHeldForAMomentDuringTheReplaceIsTriedAgain(bool denied)
    {
        var next = Content("new");
        Existing(Content("old"));
        var states = new List<ModWorldStoreState>();
        store.Changed += () => states.Add(store.State);
        int tries = 0;
        ModWorldStore.ReplaceFile = (temp, file) =>
        {
            if (++tries <= 3) throw denied ? new UnauthorizedAccessException("held") : (Exception)new IOException("held");
            RealReplace(temp, file);
        };
        SaveAndRun(next, false);
        Assert.Equal(4, tries);
        Assert.Equal(Joined(next), OnDisk);
        Assert.Empty(states);
        Assert.Empty(Errors);
    }

    [Fact]
    public void AMapFileThatStaysHeldKeepsTheOldContentAndIsRetriedLater()
    {
        var old = Content("old");
        var next = Content("new");
        Existing(old);
        int tries = 0;
        ModWorldStore.ReplaceFile = (temp, file) => { tries++; throw new IOException("held"); };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        SaveAndRun(next, false);
        Assert.Equal(5, tries);
        Assert.InRange(clock.ElapsedMilliseconds, 390, 5000);
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);
        Assert.Equal(Joined(old), OnDisk);
        ModWorldStore.ReplaceFile = RealReplace;
        Saved(next);
    }

    // ------------------------------------------------------------------ while one is being written

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANewerSaveWaitsItsTurnAndTheNewestWins(bool withText)
    {
        var a = Content("a");
        var c = Content("c");
        Existing(Content("old"));
        var writers = Block("flushed");
        writers.Read = () => OnDisk;
        store.SaveLines(a);
        Due();
        Assert.True(reached.Wait(5000));
        store.SaveLines(Content("b"));
        if (withText) Assert.True(store.Save(Joined(c))); else store.SaveLines(c);
        for (int i = 0; i < 5; i++) { Time.Now += 1.9f; Tick(); }
        Assert.Equal(1, writers.Started);
        Assert.Equal(Joined(Content("old")), OnDisk);
        Assert.Equal(Joined(c), store.Text);
        release.Set();
        Settle();
        Assert.Equal(Joined(c), OnDisk);
        Assert.Equal(Joined(a), writers.Replaced[0]);
        Assert.DoesNotContain(Joined(Content("b")), writers.Replaced);
        Assert.Equal(1, writers.Most);
        Assert.Empty(Errors);
    }

    [Theory]
    [InlineData("flush")]
    [InlineData("unload")]
    [InlineData("quit")]
    public void FlushUnloadAndQuitWaitForTheRunningWrite(string what)
    {
        var next = Content("newest");
        Existing(Content("old"));
        var writers = Block("compared");
        store.SaveLines(Content("a"));
        Due();
        Assert.True(reached.Wait(5000));
        store.SaveLines(next);
        Release(200);
        Do(what);
        Assert.Equal(Joined(next), OnDisk);
        Assert.Equal(1, writers.Most);
        Assert.Equal(2, writers.Started);
        Assert.Empty(Errors);
        Assert.Empty((IDictionary)Static("Writes"));
    }

    private void Do(string what)
    {
        if (what == "flush") store.Flush();
        else if (what == "unload") ModWorldStore.UnloadAll();
        else if (what == "quit") Application.Quit();
    }

    [Fact]
    public void TheWaitsAreTenSecondsAndFiveAtQuit()
    {
        Assert.Equal(10000, ModWorldStore.WorkerWaitMs);
        Assert.Equal(5000, ModWorldStore.QuitWaitMs);
    }

    [Theory]
    [InlineData("flush")]
    [InlineData("unload")]
    public void AWriteThatHangsIsLeftAloneAndTheNewerContentFollows(string what)
    {
        var next = Content("newest");
        Existing(Content("old"));
        ModWorldStore.WorkerWaitMs = 100;
        var writers = Block("compared");
        store.SaveLines(Content("a"));
        Due();
        Assert.True(reached.Wait(5000));
        store.SaveLines(next);
        Do(what);
        Time.Now += 60;
        Tick();
        Assert.Equal(1, writers.Started);
        Assert.Equal(Joined(Content("old")), OnDisk);
        if (what == "unload")
        {
            LoadWorld();                                      // the same world again, with the write still hanging
            Assert.Equal(Joined(next), store.Text);
        }
        release.Set();
        Settle();
        Assert.Equal(Joined(next), OnDisk);
        Assert.Equal(1, writers.Most);
        Assert.Contains("still being written", Assert.Single(Errors));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuitPastItsLimitWritesTheNewestAndTheHungWriteNeverLands(bool newer)
    {
        var next = Content("newest");
        Existing(Content("old"));
        if (!newer) ModWorldStore.QuitWaitMs = 100;           // one of the two waits the real five seconds
        var writers = Block("compared");
        store.SaveLines(newer ? Content("a") : next);
        Due();
        Assert.True(reached.Wait(5000));
        if (newer) store.SaveLines(next);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Release(30000);                                       // only so a broken store ends the test
        Application.Quit();
        Assert.InRange(clock.ElapsedMilliseconds, newer ? 4900 : 90, 8000);
        Assert.Equal(Joined(next), OnDisk);
        Assert.Equal(2, writers.Temps.Distinct().Count());    // never the same temp file from two threads
        release.Set();
        Thread.Sleep(300);                                    // the hung thread goes on
        Assert.Equal(Joined(next), OnDisk);
        Assert.Single(Directory.GetFiles(Path.Combine(dir, "run")).Concat(Directory.GetFiles(Mods)));
    }

    // ------------------------------------------------------------------ quitting from a world

    /// <summary>As the game does it: WorldEvents' handler starts the quit's clock and unloads, then the store's own runs.</summary>
    private static long QuitFromAWorld()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        ModWorldStore.QuitBegins();
        ModWorldStore.UnloadAll();
        Application.Quit();
        return clock.ElapsedMilliseconds;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuittingFromANewWorldTheGameHasNotSavedYetKeepsItsEdits(bool savedBefore)
    {
        var next = Content("newest");
        LoadWorld();
        File.Delete(Slot + "SlotInfo.sav");                   // the game writes it at its first save
        if (savedBefore)
        {
            store.SaveLines(Content("first"));
            Settle();
        }
        store.SaveLines(next);
        QuitFromAWorld();
        Assert.Equal(Joined(next), OnDisk);
        Assert.Empty(Errors);
    }

    [Fact]
    public void TheWorldsQuitHandlerStartsTheQuitsClockBeforeItUnloads()
    {
        // WorldEvents needs the whole game, so its source is read.
        var source = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here()), "../../src/ModdingToolkit/World/WorldEvents.cs"));
        int quit = source.IndexOf("static void OnQuit()", StringComparison.Ordinal);
        int begins = source.IndexOf("ModWorldStore.QuitBegins();", quit, StringComparison.Ordinal);
        Assert.InRange(begins, quit, source.IndexOf("BeginUnload();", quit, StringComparison.Ordinal));
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = null) => path;

    [Fact]
    public void QuittingFromAWorldWaitsOnce()
    {
        var next = Content("newest");
        Existing(Content("old"));
        Block("compared");
        store.SaveLines(Content("a"));
        Due();
        Assert.True(reached.Wait(5000));
        store.SaveLines(next);
        Release(30000);
        Assert.InRange(QuitFromAWorld(), 4900, 7000);
        Assert.Equal(Joined(next), OnDisk);
        release.Set();
        JoinGivenUp();
        Assert.Equal(Joined(next), OnDisk);
    }

    [Fact]
    public void AWriteNotStartedYetIsNotWrittenOnTheMainThreadAtQuit()
    {
        Existing(Content("old"));
        ModWorldStore.QuitWaitMs = 500;
        Block("compared");
        store.SaveLines(Content("new"));                      // its delay hasn't passed
        Release(30000);
        Assert.InRange(QuitFromAWorld(), 400, 3000);
        Assert.Equal(Joined(Content("old")), OnDisk);
        Assert.Contains(Errors, x => x.Contains("quitting while") && x.Contains("still being written"));
        release.Set();                                        // it wasn't given up, so it still lands
        Settle();
        Assert.Equal(Joined(Content("new")), OnDisk);
    }

    [Fact]
    public void ASecondWriteThatHangsTooStillLetsTheQuitReturn()
    {
        var next = Content("newest");
        Existing(Content("old"));
        ModWorldStore.Step = (s, temp) =>
        {
            if (s != "compared") return;
            reached.Set();
            release.Wait();                                   // every write hangs
        };
        store.SaveLines(Content("a"));
        Due();
        Assert.True(reached.Wait(5000));
        store.SaveLines(next);
        Release(40000);
        Assert.InRange(QuitFromAWorld(), 9800, 13000);
        Assert.Equal(Joined(Content("old")), OnDisk);
        release.Set();
        JoinGivenUp();
        Settle();
        Assert.Equal(Joined(next), OnDisk);
    }

    [Fact]
    public void AReplaceThatHangsDoesNotHoldUpTheQuit()
    {
        var first = Content("a");
        Existing(Content("old"));
        ModWorldStore.QuitWaitMs = 500;
        Block("replacing");
        store.SaveLines(first);
        Due();
        Assert.True(reached.Wait(5000));
        store.SaveLines(Content("newest"));
        Release(30000);
        Assert.InRange(QuitFromAWorld(), 1400, 4000);        // the limit, and 1 s to try to give the write up
        Assert.Contains(Errors, x => x.Contains("still being replaced"));
        Assert.Equal(Joined(Content("old")), OnDisk);
        release.Set();
        SpinUntilIdle();
        Assert.Equal(Joined(first), OnDisk);
    }

    [Fact]
    public void ADeletedWorldsHangingReplaceIsReportedToTheNextWorldWhichWritesAfterIt()
    {
        Existing(Content("old"));
        ModWorldStore.WorkerWaitMs = 100;
        Block("replacing");
        store.SaveLines(Content("deleted"));
        Due();
        Assert.True(reached.Wait(5000));
        NewWorldInTheSlot();                                  // the write can't be given up now
        Time.Now += 11;
        Tick();
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);     // with nothing of its own waiting
        store.SaveLines(Content("fresh"));
        Due();
        Assert.Null(OnDisk);
        release.Set();
        Settle();
        Assert.Equal(Joined(Content("fresh")), OnDisk);
        Assert.Equal(ModWorldStoreState.Ok, store.State);
    }

    [Fact]
    public void ADeletedWorldsHungWriteNeverLands()
    {
        Existing(Content("old"));
        ModWorldStore.WorkerWaitMs = 100;
        Block("compared");
        store.SaveLines(Content("new"));
        Due();
        Assert.True(reached.Wait(5000));
        ModWorldStore.UnloadAll();
        File.Delete(Slot + "SlotInfo.sav");
        Tick();
        release.Set();
        JoinGivenUp();
        Assert.Equal(Joined(Content("old")), OnDisk);
    }

    [Fact]
    public void AHungWriteIsShownAsFailingAndClearsWhenItEnds()
    {
        Existing(Content("old"));
        var states = new List<ModWorldStoreState>();
        store.Changed += () => states.Add(store.State);
        Block("compared");
        store.SaveLines(Content("new"));
        Due();
        Assert.True(reached.Wait(5000));
        Time.Now += 9;
        Tick();
        Assert.Equal(ModWorldStoreState.Ok, store.State);
        for (int i = 0; i < 3; i++) { Time.Now += 2; Tick(); }
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);
        Assert.Equal(new[] { ModWorldStoreState.WriteFailing }, states);
        Assert.Contains("still being written after 10 s", Assert.Single(Errors));
        release.Set();
        Settle();
        Assert.Equal(new[] { ModWorldStoreState.WriteFailing, ModWorldStoreState.Ok }, states);
        Assert.Equal(Joined(Content("new")), OnDisk);
    }

    /// <summary>The game deletes the slot's folder, and a new world is made in it.</summary>
    private void NewWorldInTheSlot()
    {
        ModWorldStore.UnloadAll();
        Directory.Delete(Slot, true);
        Tick();
        Directory.CreateDirectory(Slot);
        File.WriteAllText(Slot + "SlotInfo.sav", "x");
        LoadWorld();
    }

    [Fact]
    public void AWorldInADeletedWorldsSlotDoesNotWaitForItsHungWrite()
    {
        Existing(Content("old"));
        ModWorldStore.WorkerWaitMs = 100;
        var writers = Block("compared");
        store.SaveLines(Content("deleted"));
        Due();
        Assert.True(reached.Wait(5000));
        NewWorldInTheSlot();
        store.SaveLines(Content("fresh"));
        Due();
        SpinUntilIdle();                                      // with the old write still hanging
        Assert.Equal(Joined(Content("fresh")), OnDisk);
        Assert.Equal(ModWorldStoreState.Ok, store.State);
        Assert.Equal(2, writers.Temps.Distinct().Count());
        release.Set();
        JoinGivenUp();
        Assert.Equal(Joined(Content("fresh")), OnDisk);
    }

    // ------------------------------------------------------------------ another program, and backups

    [Theory]
    [InlineData("garbage", "backup of nothing")]
    [InlineData("other", "backup of the other")]
    [InlineData("untouched", "backup without a check")]
    public void TheOldFileIsCheckedAgainOnlyWhenSomeoneElseWroteIt(string change, string expected)
    {
        var old = Content("old");
        Existing(old);
        if (change == "garbage") File.WriteAllText(Map, "garbage");
        if (change == "other") File.WriteAllText(Map, Joined(Content("other", 10)));
        checkedTexts.Clear();
        store.SaveLines(Content("new"));
        Saved(Content("new"));
        if (expected == "backup of nothing") { Assert.Empty(Backups); Assert.Single(checkedTexts); }
        else if (expected == "backup of the other") { Assert.Equal(Joined(Content("other", 10)), File.ReadAllText(Assert.Single(Backups))); Assert.Single(checkedTexts); }
        else { Assert.Equal(Joined(old), File.ReadAllText(Assert.Single(Backups))); Assert.Empty(checkedTexts); }
    }

    [Fact]
    public void ACheckThatThrowsOnTheOldFileStopsTheWrite()
    {
        bool throwing = false;
        Reset();
        store = ModWorldStore.For(mod, Name, t => throwing ? throw new Exception("check broke") : Verdict(t));
        Init();
        Existing(Content("old"));
        var other = Joined(Content("other", 10));
        File.WriteAllText(Map, other);
        throwing = true;
        store.SaveLines(Content("new"));
        Due();
        Assert.Equal(ModWorldStoreState.WriteFailing, store.State);
        Assert.Equal(other, OnDisk);
        throwing = false;
        Saved(Content("new"));
        Assert.Equal(other, File.ReadAllText(Assert.Single(Backups)));
    }

    [Fact]
    public void OneBackupPerLoadAndTheNewestFiveAndOnePerDayStay()
    {
        Directory.CreateDirectory(BackupDir);
        string At(DateTime t) => BackupDir + Name + "." + t.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var noon = DateTime.Today.AddHours(12);
        for (int day = 1; day <= 9; day++)
        {
            File.WriteAllText(At(noon.AddDays(-day)), "x");
            File.WriteAllText(At(noon.AddDays(-day).AddMinutes(-1)), "x");
        }
        Existing(Content("old"));
        for (int i = 0; i < 3; i++)
        {
            store.SaveLines(Content("new" + i));
            Saved(Content("new" + i));
        }
        var kept = Backups;
        var mine = kept.Where(x => File.ReadAllText(x) != "x").ToList();
        Assert.Equal(Joined(Content("old")), File.ReadAllText(Assert.Single(mine)));
        // The newest five (today's, both of days 1 and 2) and the newest of days 3 to 6.
        var expected = new[] { 1, 2 }.SelectMany(d => new[] { At(noon.AddDays(-d)), At(noon.AddDays(-d).AddMinutes(-1)) })
            .Concat(Enumerable.Range(3, 4).Select(d => At(noon.AddDays(-d)))).Concat(mine).OrderBy(x => x, StringComparer.Ordinal);
        Assert.Equal(expected, kept);
    }
}
