using System.Runtime.CompilerServices;

namespace ModdingToolkit
{
    /// <summary>
    /// The game calls behind the empty world, each its own method so a missing member fails only that call.
    /// </summary>
    internal static class EmptyWorldGame
    {
        /// <summary>
        /// The scene's address. The same in the catalogs of 0.9.6.5 to 1.2, and a guest can compare it before the game's data
        /// is in. Never compare the scene's name: it's a GUID.
        /// </summary>
        internal const string Address = "Arcade/Sandbox/Scenes/Sandbox_Empty.unity";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsHere()
        {
            var data = HawkSceneManager.GetActiveSceneData();
            return data != null && string.Equals(data.GetPathRaw(), Address, System.StringComparison.Ordinal);
        }
    }
}
