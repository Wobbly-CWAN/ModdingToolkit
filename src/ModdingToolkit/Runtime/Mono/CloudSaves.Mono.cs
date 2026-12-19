// Steam: saves are files, so ModSaves reads SlotInfo.sav's time and none of this runs. Runtime/Il2Cpp/CloudSaves.Il2Cpp.cs
// has the Game Pass version.
using System;

namespace ModdingToolkit
{
    internal static class CloudSaves
    {
        internal static bool On => false;
        internal static void Init(Action onPostSave) { }
        internal static int SlotToSave(out string skip) { skip = null; return 0; }
        internal static void Sample() { }
        internal static string Unfinished() => null;
    }
}
