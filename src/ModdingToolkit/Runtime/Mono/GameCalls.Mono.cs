// Steam build: the few game and Unity calls whose shape differs on IL2CPP, one method each. Runtime/Il2Cpp/GameCalls.Il2Cpp.cs
// has the same signatures.
using System;
using System.Collections.Generic;
using IngameDebugConsole;
using UnityEngine;

namespace ModdingToolkit
{
    internal static class GameCalls
    {
        /// <summary>Unity's log, from any thread.</summary>
        internal static void AddUnityLog(Application.LogCallback cb) => Application.logMessageReceivedThreaded += cb;
        internal static void RemoveUnityLog(Application.LogCallback cb) => Application.logMessageReceivedThreaded -= cb;

        /// <summary>A game singleton's Resources path from its UnitySingleton attribute, or null.</summary>
        internal static string ResourcesPath(Type singleton)
            => (Attribute.GetCustomAttribute(singleton, typeof(UnitySingletonAttribute)) as UnitySingletonAttribute)?.resourcesLoadPath;

        /// <summary>A console command for 0 to 4 arguments.</summary>
        internal static void AddConsoleCommand(string name, string desc, Action<string[]> run)
        {
            DebugLogConsole.AddCommand(name, desc, () => run(new string[0]));
            DebugLogConsole.AddCommand<string>(name, desc, a => run(new[] { a }), "arg1");
            DebugLogConsole.AddCommand<string, string>(name, desc, (a, b) => run(new[] { a, b }), "arg1", "arg2");
            DebugLogConsole.AddCommand<string, string, string>(name, desc, (a, b, c) => run(new[] { a, b, c }), "arg1", "arg2", "arg3");
            DebugLogConsole.AddCommand<string, string, string, string>(name, desc, (a, b, c, d) => run(new[] { a, b, c, d }), "arg1", "arg2", "arg3", "arg4");
        }

        /// <summary>The console's help command, replaced (see ConsoleGame.ReplaceHelp).</summary>
        internal static void ReplaceConsoleHelp(Action all, Action<string> matching)
        {
            DebugLogConsole.AddCommand("help", "Lists the commands", all);
            DebugLogConsole.AddCommand<string>("help", "Lists the commands whose name contains the text", matching, "text");
        }

        /// <summary>Every command the console library knows.</summary>
        internal static List<ConsoleMethodInfo> FindConsoleCommands()
        {
            var found = new List<ConsoleMethodInfo>();
            DebugLogConsole.FindCommands("", true, found);
            return found;
        }

        /// <summary>Game Pass only (IL2CPP folds identical method bodies); Mono never shares a method's code.</summary>
        internal static bool NativeBodyEmpty(System.Reflection.MethodInfo m) => false;

        /// <summary>The picture a save slot holds, null when it has none.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static object SlotPicture(SaveSlotInfoData d) => d.smallImageData is byte[] picture && picture.Length > 0 ? picture : null;

        /// <summary>Puts back what <see cref="SlotPicture"/> returned.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static void SetSlotPicture(SaveSlotInfoData d, object picture) => d.smallImageData = (byte[])picture;
    }
}
