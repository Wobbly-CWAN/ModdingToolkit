// Steam: saves are already local files; nothing to route. Runtime/Il2Cpp/LocalSaves.Il2Cpp.cs is the Game Pass version.
namespace ModdingToolkit
{
    internal static class LocalSaves
    {
        internal static bool Required => false;
        internal static bool Active => false;
        internal static string Install(string root) => null;
        internal static string RefuseTarget(System.Reflection.MethodBase m) => null;
        internal static void Tell(string text) { }
        internal static void MenuShown() { }
        internal static string NoteText => null;
    }
}
