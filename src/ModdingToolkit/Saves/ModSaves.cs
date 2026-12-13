using System;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// The game's own save, on demand, and a copy of this machine's world. "My world" is the save slot this machine keeps its
    /// local players' characters in: the loaded world on the host or offline, and on an online client the player's own world
    /// (the slot picked before joining), which the game saves on that machine too.
    /// Call from the main thread.
    /// </summary>
    public static class ModSaves
    {
        /// <summary>
        /// Copies this machine's world (its whole save slot folder) to <c>CWAN-backups/SaveSlot_N-yyyyMMdd-HHmmss</c>, in the folder
        /// that holds the game's save folder, so the game's own backups and loaders never see it. It copies what is on disk: to
        /// include the latest changes, call <see cref="SaveNow"/> first and back up when it reports true. On the main menu the active
        /// slot is the world played last.
        /// </summary>
        /// <param name="mod">The mod asking (named in the log).</param>
        /// <param name="reason">Short text for the log, such as "before unlocking shop items".</param>
        /// <returns>The backup folder's full path, or null when nothing was copied (no active save slot, or the copy failed; logged).</returns>
        public static string BackupMyWorld(BaseUnityPlugin mod, string reason) => SavesFeature.Backup(mod, reason);

        /// <summary>
        /// Asks the game to save now and calls <paramref name="done"/> once, on the main thread, never inside this call:
        /// true once the game has written this machine's world (its save slot), false if it didn't within 30 s.
        /// Only a save that starts after this call counts. When the game skips the save (a loading screen, the previous save still
        /// finishing on game 1.1 and later, less than 10 s since the last save on 0.9 and 1.0), the toolkit asks again until it runs.
        /// It also reports false at once when no save slot is active, and when the active slot changes before the save.
        /// Calls made while one is waiting share the same save. Each save adds one of the game's own backups (it keeps 20), so
        /// don't call it in a loop. A callback that throws is logged with the mod's name.
        /// </summary>
        /// <param name="mod">The mod asking (named in the log).</param>
        /// <param name="done">Called with the result; may be null.</param>
        public static void SaveNow(BaseUnityPlugin mod, Action<bool> done) => SavesFeature.SaveNow(mod, done);
    }
}
