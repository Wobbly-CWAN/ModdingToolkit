// Game Pass build of GameCalls (see Runtime/Mono/GameCalls.Mono.cs).
using System;
using System.Collections.Generic;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP.Logging;
using IngameDebugConsole;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace ModdingToolkit
{
    internal static class GameCalls
    {
        private static readonly Dictionary<Delegate, (IL2CPPUnityLogSource source, EventHandler<LogEventArgs> handler)> unityLog
            = new Dictionary<Delegate, (IL2CPPUnityLogSource, EventHandler<LogEventArgs>)>();

        /// <summary>
        /// Unity's log. BepInEx 6 takes over Unity's log callback and re-sends each line through its IL2CPPUnityLogSource,
        /// so the console listens there, with the line's type and stack split back out.
        /// </summary>
        internal static void AddUnityLog(Action<string, string, LogType> cb)
        {
            lock (unityLog)
            {
                if (unityLog.ContainsKey(cb)) return;
                foreach (var s in BepInEx.Logging.Logger.Sources)
                {
                    if (!(s is IL2CPPUnityLogSource u)) continue;
                    EventHandler<LogEventArgs> h = (_, e) => Forward(cb, e);
                    u.LogEvent += h;
                    unityLog[cb] = (u, h);
                    return;
                }
            }
        }

        internal static void RemoveUnityLog(Action<string, string, LogType> cb)
        {
            lock (unityLog)
                if (unityLog.TryGetValue(cb, out var entry)) { entry.source.LogEvent -= entry.handler; unityLog.Remove(cb); }
        }

        /// <summary>
        /// A game singleton's Resources path from its UnitySingleton attribute: always null here, since the interop keeps no
        /// game attributes. The callers then use the path the game has today.
        /// </summary>
        internal static string ResourcesPath(Type singleton) => null;

        /// <summary>A console command for 0 to 4 arguments (the library takes IL2CPP delegates).</summary>
        internal static void AddConsoleCommand(string name, string desc, Action<string[]> run)
        {
            DebugLogConsole.AddCommand(name, desc, DelegateSupport.ConvertDelegate<Il2CppSystem.Action>((Action)(() => run(new string[0]))));
            DebugLogConsole.AddCommand<string>(name, desc, DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string>>((Action<string>)(a => run(new[] { a }))), "arg1");
            DebugLogConsole.AddCommand<string, string>(name, desc, DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string, string>>((Action<string, string>)((a, b) => run(new[] { a, b }))), "arg1", "arg2");
            DebugLogConsole.AddCommand<string, string, string>(name, desc, DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string, string, string>>((Action<string, string, string>)((a, b, c) => run(new[] { a, b, c }))), "arg1", "arg2", "arg3");
            DebugLogConsole.AddCommand<string, string, string, string>(name, desc, DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string, string, string, string>>((Action<string, string, string, string>)((a, b, c, d) => run(new[] { a, b, c, d }))), "arg1", "arg2", "arg3", "arg4");
        }

        /// <summary>Every command the console library knows.</summary>
        internal static List<ConsoleMethodInfo> FindConsoleCommands()
        {
            var found = new Il2CppSystem.Collections.Generic.List<ConsoleMethodInfo>();
            DebugLogConsole.FindCommands("", true, found);
            var r = new List<ConsoleMethodInfo>(found.Count);
            foreach (var m in found) r.Add(m);
            return r;
        }

        private const string StackMark = "\nStack trace:\n";

        // IL2CPPUnityLogSource: Error and Exception are LogLevel.Error (with the stack appended), Assert Fatal, Warning Warning,
        // Log Message.
        private static void Forward(Action<string, string, LogType> cb, LogEventArgs e)
        {
            var text = e.Data?.ToString() ?? "";
            string stack = null;
            var type = LogType.Log;
            if ((e.Level & LogLevel.Fatal) != 0) type = LogType.Assert;
            else if ((e.Level & LogLevel.Error) != 0)
            {
                type = LogType.Error;
                int i = text.IndexOf(StackMark, StringComparison.Ordinal);
                if (i >= 0) { stack = text.Substring(i + StackMark.Length); text = text.Substring(0, i); type = LogType.Exception; }
            }
            else if ((e.Level & LogLevel.Warning) != 0) type = LogType.Warning;
            cb(text, stack, type);
        }

        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
        private delegate IntPtr InteractStringFn(IntPtr self, IntPtr playerController, IntPtr method);
        private static InteractStringFn interactStringFn;
        private static IntPtr interactStringInfo;

        /// <summary>
        /// ActionInteract.GetInteractString's own code for <paramref name="self"/>, called non-virtually: an injected
        /// subclass's override can't call base, because the generated proxy dispatches virtually, back into the override.
        /// </summary>
        internal static string ActionInteractString(ActionInteract self, PlayerController playerController)
        {
            if (interactStringFn == null)
            {
                var m = typeof(ActionInteract).GetMethod(nameof(ActionInteract.GetInteractString), new[] { typeof(PlayerController) });
                var f = Il2CppInterop.Common.Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
                interactStringInfo = (IntPtr)f.GetValue(null);
                interactStringFn = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<InteractStringFn>(
                    System.Runtime.InteropServices.Marshal.ReadIntPtr(interactStringInfo));   // Il2CppMethodInfo.methodPointer
            }
            var s = interactStringFn(self.Pointer, playerController == null ? IntPtr.Zero : playerController.Pointer, interactStringInfo);
            return s == IntPtr.Zero ? null : Il2CppInterop.Runtime.IL2CPP.Il2CppStringToManaged(s);
        }

        /// <summary>
        /// True when the method's native code is a bare return. IL2CPP folds identical bodies into one function, so an empty
        /// method shares its code with every other empty method in the game: a detour on it runs for all of them, reading
        /// their registers as its arguments (an empty LiteAchievementManager.UpdateAchievementToken crashed the game in a
        /// UI Instantiate). Such a method does nothing, so there is nothing to patch.
        /// </summary>
        internal static bool NativeBodyEmpty(System.Reflection.MethodInfo m)
        {
            var f = Il2CppInterop.Common.Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(m);
            var info = f == null ? IntPtr.Zero : (IntPtr)f.GetValue(null);
            if (info == IntPtr.Zero) return false;
            var code = System.Runtime.InteropServices.Marshal.ReadIntPtr(info);   // Il2CppMethodInfo.methodPointer, the first field
            if (code == IntPtr.Zero) return false;
            // ret, or ret 0 (C2 00 00: what this GameAssembly.dll has for LiteAchievementManager.UpdateAchievementToken)
            var b0 = System.Runtime.InteropServices.Marshal.ReadByte(code);
            return b0 == 0xC3 || (b0 == 0xC2 && System.Runtime.InteropServices.Marshal.ReadInt16(code, 1) == 0);
        }
    }
}
