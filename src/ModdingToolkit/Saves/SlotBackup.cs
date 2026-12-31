using System;
using System.Collections.Generic;
using System.IO;

namespace ModdingToolkit
{
    /// <summary>
    /// Copies of a save slot folder, for the achievements mark and ModSaves.BackupMyWorld. Copies GameSaves/SaveSlot_N to
    /// CWAN-backups/SaveSlot_N-yyyyMMdd-HHmmss, in the folder that holds the save root (the game's own backups copy the save
    /// root, so the copy sits beside it, not inside). A slot is a few small files; copied on the main thread.
    /// </summary>
    internal static class SlotBackup
    {
        private sealed class Last { internal string Path; internal int SaveCount; internal bool Counted; }
        private static readonly Dictionary<int, Last> LastBySlot = new Dictionary<int, Last>();

        /// <summary>
        /// Makes a backup of the slot and returns its folder, or null on failure. Logs "[tag] done: path" or "[tag] failed: error".
        /// </summary>
        internal static string Make(int slot, string tag, string done, string failed)
        {
            try
            {
                var root = GameWorld.SaveRoot();
                if (root == null || slot < 1) throw new IOException("save root or slot unknown");
                var src = root + "GameSaves/SaveSlot_" + slot;
                if (!Directory.Exists(src)) throw new DirectoryNotFoundException(src);
                var parent = Path.GetDirectoryName(root.TrimEnd('/', '\\')) ?? throw new IOException("no folder beside the save root");
                var stem = Path.Combine(parent, "CWAN-backups", "SaveSlot_" + slot + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
                var dest = stem;
                for (int i = 2; Directory.Exists(dest) || Directory.Exists(dest + ".partial"); i++) dest = stem + "-" + i;
                // Copy under a temporary name, so a copy that fails half way never looks like a complete backup.
                var tmp = dest + ".partial";
                try { CopyDir(src, tmp); }
                catch { try { Directory.Delete(tmp, true); } catch { } throw; }
                Directory.Move(tmp, dest);
                LastBySlot[slot] = new Last { Path = dest, SaveCount = SavesFeature.SaveCount, Counted = SavesFeature.Ready };
                ModdingToolkitPlugin.LogSource?.LogInfo(LogPaths.Short("[" + tag + "] " + done + ": " + dest));
                return dest;
            }
            catch (Exception e)
            {
                ModdingToolkitPlugin.LogSource?.LogError(LogPaths.Short("[" + tag + "] " + failed + ": " + e.GetType().Name + ": " + e.Message));
                return null;
            }
        }

        /// <summary>
        /// The backup of this slot made in this session, if the game hasn't saved since (so it still matches the slot), else null.
        /// Only known while the save feature counts the game's saves.
        /// </summary>
        internal static string Current(int slot)
        {
            if (!LastBySlot.TryGetValue(slot, out var last) || !last.Counted || !SavesFeature.Ready) return null;
            if (last.SaveCount != SavesFeature.SaveCount || !Directory.Exists(last.Path)) return null;
            return last.Path;
        }

        private static void CopyDir(string src, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dest, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dest, Path.GetFileName(d)));
        }
    }
}
