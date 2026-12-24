using System.Runtime.CompilerServices;

namespace ModdingToolkit
{
    /// <summary>The game-touching part of per-world settings: the active save slot and the save path. Public members only.</summary>
    internal static class GameWorld
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Probe() { _ = SaveGameManager.InstanceExists; }

        /// <summary>The active slot (1-5), or 0 when none is set. Resolved when asked; never hooked.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ActiveSlot()
        {
            if (!SaveGameManager.InstanceExists) return 0;
            var data = SaveGameManager.InstanceRaw.GetActiveSlotData();
            return data == null ? 0 : data.GetSaveSlot();
        }

        /// <summary>
        /// The active slot's data, or null without one. The game makes a new object each time a slot is picked and keeps it
        /// through scene changes, so the same object means the same world, saved or not.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static object ActiveWorld() => SaveGameManager.InstanceExists ? SaveGameManager.InstanceRaw.GetActiveSlotData() : null;

        /// <summary>The user's save root through the game's own method, so the CWAN copy redirect applies. Ends with a slash; null if unknown.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string SaveRoot()
        {
            if (!SaveGameManager.InstanceExists) return null;
            var p = SaveGameManager.InstanceRaw.GetFullSavePath();
            return p == null ? null : p.TrimEnd('/', '\\') + "/";
        }
    }
}
