using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;

// What ModWorldStore.cs uses of Unity, BepInEx, the game and the toolkit. Each one notes a use from another thread than
// the test's ("the main thread"): the store's writing thread may touch none of them.
namespace BepInEx
{
    internal static class Unused { }
}

namespace UnityEngine
{
    public static class Time
    {
        public static float Now;
        public static float realtimeSinceStartup { get { ModdingToolkit.Main.Use("Time"); return Now; } }
    }

    public static class Application
    {
        public static event ModdingToolkit.GameAction quitting;
        public static void Quit() => quitting?.Invoke();
        public static void Forget() => quitting = null;
    }
}

namespace ModdingToolkit
{
    public static class Main
    {
        public static int Thread;
        public static readonly List<string> Elsewhere = new List<string>();
        public static void Use(string what)
        {
            if (System.Threading.Thread.CurrentThread.ManagedThreadId == Thread) return;
            lock (Elsewhere) Elsewhere.Add(what);
        }
    }

    public delegate void GameAction();

    public static class GameDelegate
    {
        public static T Of<T>(Action a) where T : Delegate => (T)(object)new GameAction(a);
    }

    public class PluginBase
    {
        public sealed class Meta { public string GUID = "test.mod"; }
        public sealed class PluginInfo { public Meta Metadata = new Meta(); }
        public PluginInfo Info = new PluginInfo();
    }

    public sealed class Log
    {
        public readonly List<string> Lines = new List<string>();
        private void Add(string kind, object o) { Main.Use("log"); lock (Lines) Lines.Add(kind + " " + o); }
        public void LogError(object o) => Add("error", o);
        public void LogWarning(object o) => Add("warning", o);
        public void LogInfo(object o) => Add("info", o);
    }

    public sealed class ModdingToolkitPlugin : PluginBase
    {
        public static Log LogSource = new Log();
        public IEnumerator Pump;
        public void StartCoroutine(IEnumerator e) => Pump = e;
    }

    internal static class GameCasts
    {
        internal static bool SameObject(object a, object b) => a != null && ReferenceEquals(a, b);
    }

    internal static class SavesFeature
    {
        public static readonly List<Action<bool>> Asked = new List<Action<bool>>();
        internal static void SaveNow(PluginBase mod, Action<bool> done) { Main.Use("save"); Asked.Add(done); }
    }

    internal static class Callbacks
    {
        internal static string Name(PluginBase owner) => owner.Info.Metadata.GUID;
        internal static void Guard(PluginBase owner, string what, Action a) { Main.Use("callback"); a(); }
    }

    public static class ModWorld
    {
        public static WorldKind Kind = WorldKind.Island;
        public static bool IsFreeRoam => KindRules.FreeRoam(Kind);
        public static event Action<WorldKind> Loaded;
        public static void Load() => Loaded?.Invoke(Kind);
    }

    public static class Net
    {
        public static bool IsAuthority => true;
    }

    public static class GameWorld
    {
        public static string Root;
        public static object World = new object();
        public static object ActiveWorld() { Main.Use("game"); return World; }
        public static int ActiveSlot() { Main.Use("game"); return 1; }
        public static string SaveRoot() { Main.Use("game"); return Root; }
    }
}
