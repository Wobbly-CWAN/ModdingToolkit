using System;
using System.IO;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// Achievements.SwitchOffInMyWorld: the mark for the world this machine keeps its local players' characters in.
    /// On the host or offline that's the loaded world, so it's SwitchOffInThisWorld. On an online client it's the client's own
    /// active slot (the world picked before joining). A client never writes the host's values into files, so the mark goes
    /// straight into that slot's toolkit file on disk. It counts at once: on a client, achievements are off when the host's
    /// world or this machine's own world is marked, whoever hosts (D109).
    /// </summary>
    internal static partial class AchievementsFeature
    {
        private static int mineSlot = -1;
        private static bool? mineValue;
        internal static int MineReads;

        internal static bool SwitchOffMine(PluginBase mod, string reason)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (!NetFeature.IsOnlineClient())
            {
                SwitchOff(mod, reason);
                return available && offBy != null && offBy.File.IsLoaded && HasEntry(offBy.Value ?? "", Id(mod));
            }
            if (!available) { if (Warned.Add("unavailable")) Warn("achievements can't be blocked on this game; " + Id(mod) + " asked to switch them off"); return false; }
            // A client's own world isn't written from the empty world either; none are given there anyway.
            if (EmptyWorld.Protected())
            {
                if (Warned.Add("empty")) Warn(Id(mod) + " asked to switch achievements off in the empty world; nothing was marked");
                return false;
            }
            int slot; string root;
            try { slot = GameWorld.ActiveSlot(); root = GameWorld.SaveRoot(); }
            catch (Exception e) { Warn(Id(mod) + " asked to switch achievements off in this machine's own world, which couldn't be found: " + e.Message); return false; }
            if (slot < 1 || root == null) { Warn(Id(mod) + " asked to switch achievements off in this machine's own world, but no save slot is active; nothing was marked"); return false; }
            var parent = Path.GetDirectoryName(root.TrimEnd('/', '\\'));
            bool ok = MarkOnDisk(root + "GameSaves/SaveSlot_" + slot, parent, slot, Id(mod), reason, true);
            if (ok) { mineSlot = slot; mineValue = true; }
            return ok;
        }

        /// <summary>
        /// <see cref="MineMarked"/> on an online client, read once per slot and session. A null isn't kept, so a slot that was
        /// briefly unreadable is read again at the next grant.
        /// </summary>
        internal static bool? MineMarkedCached()
        {
            int slot;
            try { slot = GameWorld.ActiveSlot(); } catch (Exception) { return null; }
            if (slot != mineSlot || mineValue == null) { mineSlot = slot; mineValue = MineMarked(); MineReads++; }
            return mineValue;
        }

        internal static void ForgetMine() { mineSlot = -1; mineValue = null; }

        /// <summary>A client's own world must be unmarked and readable. The self-test drives this.</summary>
        internal static bool OwnMarkAllows(bool? mine, string name)
        {
            if (mine == false) return true;
            Suppressed++;
            if (mine == null)
            {
                if (Warned.Add("mine-unreadable")) Warn("this machine's own world can't be read, so achievements are held back on this client");
                Log($"held back {name}: this machine's own world can't be read");
            }
            else Log($"suppressed {name}: this machine's own world is marked");
            return false;
        }

        /// <summary>
        /// Whether the world this machine keeps its local players' characters in is marked already: the loaded world's mark on the
        /// host or offline, the client's own slot on disk on an online client; null when that can't be found or read.
        /// </summary>
        internal static bool? MineMarked()
        {
            if (!NetFeature.IsOnlineClient()) return Off;
            try
            {
                int slot = GameWorld.ActiveSlot();
                string root = GameWorld.SaveRoot();
                if (slot < 1 || root == null) return null;
                return !string.IsNullOrEmpty(WorldFeature.ReadDirect(root + "GameSaves/SaveSlot_" + slot, ModdingToolkitPlugin.PluginGuid, "Achievements", "OffBy"));
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Adds "id: reason" to Achievements.OffBy in a slot folder's toolkit file, keeping every other entry and key. The first
        /// mark backs the slot up first, unless a backup made since the game's last save exists. True when the file holds the
        /// entry (now or from before). The self-test drives this on a backup copy.
        /// </summary>
        internal static bool MarkOnDisk(string slotDir, string tmpDir, int slot, string id, string reason, bool backup)
        {
            id = Clean(id);
            var entry = id + ": " + Clean(reason);
            var refusal = WorldFeature.DirectRefusal(slotDir, tmpDir);
            if (refusal != null) { Warn($"{id} asked to switch achievements off in slot {slot}, which can't be marked: {refusal}"); return false; }
            string current;
            try { current = WorldFeature.ReadDirect(slotDir, ModdingToolkitPlugin.PluginGuid, "Achievements", "OffBy") ?? ""; }
            catch (Exception e) { Warn($"{id} asked to switch achievements off in slot {slot}, whose toolkit file can't be read ({e.Message}); nothing was marked"); return false; }
            if (HasEntry(current, id)) return true;
            if (backup && current.Length == 0)
            {
                var recent = SlotBackup.Current(slot);
                if (recent != null) Log($"slot {slot} was backed up since the game's last save, so no second backup before marking it: {recent}");
                else SlotBackup.Make(slot, "achievements", "backed up this machine's own world before marking it", "the world backup failed (the world is marked anyway)");
            }
            bool ok = WorldFeature.WriteDirect(slotDir, tmpDir, slot, ModdingToolkitPlugin.PluginGuid, "Achievements", "OffBy",
                old => { old = old ?? ""; return HasEntry(old, id) ? null : old.Length == 0 ? entry : old + "; " + entry; });
            if (ok) Log($"achievements are off for good in this machine's own world (slot {slot}), now and in every world this machine joins: {entry}");
            return ok;
        }
    }
}
