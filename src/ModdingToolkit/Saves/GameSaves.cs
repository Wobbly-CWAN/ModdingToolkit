using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// The game-touching part of ModSaves. Every game call sits in its own method, so a missing member fails only that call.
    /// Public members are used directly: SaveGameManager.onPreSave and SaveAll (all four builds). Two are read by reflection,
    /// resolved once, and used only to say why the game skipped a save: IsSaving (public, game 1.1 and later) and the
    /// saveTime field (private on 0.9 and 1.0, protected later, so through HarmonyLib).
    /// </summary>
    internal static class GameSaves
    {
        private static PropertyInfo isSaving;   // null before game 1.1
        private static FieldInfo saveTime;       // null if the game renamed it

        /// <summary>True on builds whose SaveAll waits while a save is finishing (1.1 and later); false where it waits 10 s between saves.</summary>
        internal static bool HasIsSaving => isSaving != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Init(Action onPreSave)
        {
            var p = typeof(SaveGameManager).GetProperty("IsSaving", BindingFlags.Instance | BindingFlags.Public);
            isSaving = p != null && p.PropertyType == typeof(bool) && p.GetGetMethod() != null ? p : null;
            try
            {
                var f = AccessTools.Field(typeof(SaveGameManager), "saveTime");
                saveTime = f != null && f.FieldType == typeof(float) ? f : null;
            }
            catch (Exception) { saveTime = null; }
            SaveGameManager.onPreSave += onPreSave;
        }

        /// <summary>Calls the game's SaveAll, which may skip the save (see <see cref="SkipReason"/>). False when there's no save manager.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool SaveAll()
        {
            if (!SaveGameManager.InstanceExists) return false;
            SaveGameManager.InstanceRaw.SaveAll();
            return true;
        }

        /// <summary>
        /// Why SaveAll would skip a save right now, as far as the toolkit can see, or null. Only a label for the log: the
        /// toolkit always tries and watches for onPreSave. Never throws.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string SkipReason()
        {
            try
            {
                if (!SaveGameManager.InstanceExists) return "the game's save manager isn't there yet";
                var m = SaveGameManager.InstanceRaw;
                var loading = UnitySingleton<UILoadingCanvas>.GetRawInstance();
                if (loading != null && loading.IsShowingLoading()) return "a loading screen is up";
                if (isSaving != null)
                {
                    if ((bool)isSaving.GetValue(m, null)) return "the game is still finishing its previous save";
                }
                else if (saveTime != null)
                {
                    float since = Time.time - (float)saveTime.GetValue(m);
                    if (since >= 0f && since < 10f) return "the game saved " + since.ToString("0.0", CultureInfo.InvariantCulture) + " s ago and waits 10 s between saves";
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
