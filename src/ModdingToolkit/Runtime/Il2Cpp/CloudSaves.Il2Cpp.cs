// Game Pass: how ModSaves tells that a save finished. Runtime/Mono/CloudSaves.Mono.cs has the same names (off on Steam).
using System;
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

        internal static void Init(Action onPostSave) => SaveGameManager.onPostSave += onPostSave;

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
