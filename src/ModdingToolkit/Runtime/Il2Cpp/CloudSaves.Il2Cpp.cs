// Game Pass: how ModSaves tells that a save finished. Runtime/Mono/CloudSaves.Mono.cs has the same names (off on Steam).
using System;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Game Pass saves into its Xbox cloud containers (GDK XGameSave), so no file under Save/ changes and SlotInfo.sav isn't
    /// there. GameCoreSaveGameManager.Save submits each part ("Saving X. Container ...") as an async container update and
    /// counts saveStepThreshold up; each update counts saveSteps up when it ends, written ("Saved data succesfully on
    /// container ...") or failed (the game logs an error). SaveGameManager.Update raises onPostSave and clears IsSaving
    /// once saveSteps reaches saveStepThreshold, at least 1 s after the start, or after 10 s with at least one part done.
    /// So a save is over at onPostSave. It covered the slot when SaveSlot's own checks passed at the start (slot 1 to 5,
    /// a player character selected; SlotInfo is the last part submitted), and every part had ended when onPostSave came
    /// within 10 s of the start, or when the last count seen before it had every part done.
    /// </summary>
    internal static class CloudSaves
    {
        /// <summary>True on Game Pass: SaveNow waits for the game's onPostSave instead of reading SlotInfo.sav's time.</summary>
        internal static bool On => true;

        private static int steps, parts;   // the last counts seen while a save ran

        internal static void Init(Action onPostSave)
        {
            SaveGameManager.onPostSave += onPostSave;
            HookDelete();
        }

        // The game deletes a world's cloud container, but the mods' per-world files stay in the local slot folder. With no
        // local SlotInfo.sav to tell an abandoned slot (WorldFeature's check on Steam), a new world in that slot would pick
        // them up: so when the game deletes a slot, its local folder is backed up and its Mods folder removed.
        private static void HookDelete()
        {
            try
            {
                var m = AccessTools.Method(typeof(SaveGameManager), "DeleteSlot");
                if (m == null) { ModdingToolkitPlugin.LogSource?.LogWarning("[saves] SaveGameManager.DeleteSlot isn't here: a deleted world's mod settings stay in its slot"); return; }
                new Harmony(ModdingToolkitPlugin.PluginGuid + ".clouddelete").Patch(m, prefix: new HarmonyMethod(typeof(CloudSaves), nameof(DeleteSlotPrefix)));
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("[saves] can't follow world deletes (a deleted world's mod settings stay in its slot): " + e.Message); }
        }

        private static void DeleteSlotPrefix(int __0)
        {
            try
            {
                var root = GameWorld.SaveRoot();
                if (root == null || __0 < 1) return;
                var mods = root + "GameSaves/SaveSlot_" + __0 + "/Mods";
                if (!Directory.Exists(mods)) return;
                // Backed up first; nothing is removed when the backup fails.
                if (SlotBackup.Make(__0, "saves", "the deleted world's mod settings were backed up", "backing up the deleted world's mod settings failed (kept in the slot)") == null) return;
                Directory.Delete(mods, true);
                ModdingToolkitPlugin.LogSource?.LogInfo("[saves] slot " + __0 + " deleted by the game: its mod settings were removed from the slot");
            }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("[saves] removing the deleted world's mod settings failed: " + e.Message); }
        }

        /// <summary>
        /// At onPreSave (inside SaveAll, before anything is submitted): the slot SaveAll's SaveSlot will write, or 0 with
        /// <paramref name="skip"/> saying why it won't (the game's own checks).
        /// </summary>
        internal static int SlotToSave(out string skip)
        {
            steps = 0; parts = 0;
            skip = null;
            var m = SaveGameManager.InstanceRaw;
            var d = m != null ? m.GetActiveSlotData() : null;
            if (d == null) { skip = "the game has no active slot to save"; return 0; }
            int slot = d.GetSaveSlot();
            if (slot < 1 || slot > 5) { skip = "the game's active slot is " + slot + ", which it doesn't save"; return 0; }
            if (d.lastSelectedPlayerSlot == -1) { skip = "the game skipped slot " + slot + ": no player character selected in it"; return 0; }
            return slot;
        }

        /// <summary>Each frame while a save runs: the parts submitted and the parts ended so far.</summary>
        internal static void Sample()
        {
            var m = SaveGameManager.InstanceRaw;
            if (m == null) return;
            int s = m.saveSteps, t = m.saveStepThreshold;
            if (t > 0) { steps = s; parts = t; }
        }

        /// <summary>At onPostSave: null when every part of the save had ended, else why the game stopped waiting.</summary>
        internal static string Unfinished()
        {
            var m = SaveGameManager.InstanceRaw;
            if (m == null) return null;
            float took = Time.time - m.saveTime;
            if (took <= 10f || (parts > 0 && steps >= parts)) return null;
            return "the game stopped waiting for its cloud save after " + took.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                + " s with " + steps + " of " + parts + " parts done";
        }
    }
}
