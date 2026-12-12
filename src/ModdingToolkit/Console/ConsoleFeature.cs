using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace ModdingToolkit
{
    // STUB: console commands (G). Replaced by the real implementation.
    internal static class ConsoleFeature
    {
        internal static void Init(ModdingToolkitPlugin plugin) { }
        internal static bool Add(BaseUnityPlugin mod, string name, string help, Action<ConsoleCall> run) => false;
        internal static void Print(string text) { }
        internal static void PrintError(string text) { }
        internal static bool TryFloat(IReadOnlyList<string> args, int i, out float v) { v = 0; return false; }
        internal static bool TryInt(IReadOnlyList<string> args, int i, out int v) { v = 0; return false; }
        internal static bool TryVector3(IReadOnlyList<string> args, int start, out Vector3 v) { v = default; return false; }
    }
}
