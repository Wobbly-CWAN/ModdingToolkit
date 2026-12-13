using System;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// Switches Steam achievements off for the loaded world, for good. A mod that changes progress (a cheats menu, say) calls
    /// <see cref="SwitchOffInThisWorld"/>; from then on the world never earns achievements, even if the mod is turned off later.
    /// Only mods that call it do this. The mark lives in the toolkit's own per-world file (Achievements.OffBy), so the host's
    /// mark reaches every modded client, and each machine blocks the achievements of its own local players.
    /// The first time a world is marked, its save slot folder is copied to a timestamped backup, so a clean copy stays available.
    /// </summary>
    public static class Achievements
    {
        /// <summary>
        /// False when the game's achievement code was not found or changed, so achievements can NOT be blocked. A mod that depends on
        /// the block should warn the player. <see cref="SwitchOffInThisWorld"/> does nothing then.
        /// </summary>
        public static bool Available => AchievementsFeature.Available;

        /// <summary>
        /// True while the loaded world is marked: on the host from the world's file, on a modded client from the host's value.
        /// False outside a world (main menu), where achievements work as normal.
        /// </summary>
        public static bool OffInThisWorld => AchievementsFeature.Off;

        /// <summary>Which mods switched achievements off in this world and why, as one line for a UI. Empty when they are on.</summary>
        public static string OffReason => AchievementsFeature.Reason;

        /// <summary>The mark or the loaded world changed (a mod marked the world, a world loaded or unloaded, or the host sent a new value).</summary>
        public static event Action Changed;
        internal static void RaiseChanged() => Callbacks.Guard(null, "Achievements.Changed", () => Changed?.Invoke());

        /// <summary>
        /// Switches achievements off in the loaded world, for good. Host or offline only: on a client it does nothing and logs once.
        /// It also does nothing outside a world, or when <see cref="Available"/> is false. If the world isn't marked yet, its
        /// save slot folder is copied first (a failed copy is logged and the world is marked anyway), then it is marked.
        /// Calling it again, from the same mod or another, is harmless; each mod's reason is kept.
        /// </summary>
        /// <param name="mod">The mod asking.</param>
        /// <param name="reason">Short text for players, such as "Cheats Menu was used".</param>
        public static void SwitchOffInThisWorld(BaseUnityPlugin mod, string reason) => AchievementsFeature.SwitchOff(mod, reason);

        /// <summary>
        /// Switches achievements off, for good, in the world this machine keeps its local players' characters in. Use it when a
        /// change lands in this machine's own save, for example an unlock on an online client.
        /// <list type="bullet">
        /// <item>Host or offline: the loaded world, exactly as <see cref="SwitchOffInThisWorld"/>.</item>
        /// <item>Online client: the player's own world (the save slot picked before joining). The mark is written into that slot's
        /// files, after backing the slot up the first time (unless a backup made since the game's last save exists, such as one
        /// from <see cref="ModSaves.BackupMyWorld"/>). The host's mark still decides for this session; this one takes effect the
        /// next time this machine loads that world itself. Refused (false, logged) when the slot has no SlotInfo.sav yet, because
        /// the toolkit would treat its file as an abandoned world's and replace it.</item>
        /// </list>
        /// Does nothing when <see cref="Available"/> is false. Calling it again, from the same mod or another, is harmless; each
        /// mod's reason is kept.
        /// </summary>
        /// <param name="mod">The mod asking.</param>
        /// <param name="reason">Short text for players, such as "Cheats Menu unlocked shop items".</param>
        /// <returns>True when that world carries this mod's mark (now or from before).</returns>
        public static bool SwitchOffInMyWorld(BaseUnityPlugin mod, string reason) => AchievementsFeature.SwitchOffMine(mod, reason);
    }
}
