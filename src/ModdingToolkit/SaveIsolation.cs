using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// Gives a CWAN modded copy its own save folder.
    /// CWAN writes <c>CWAN/instance.json</c> with an <c>id</c> into every copy it makes.
    /// When that file is present, the game's save root
    /// (<c>SaveGameManager.GetPersistentSavePath()</c>, normally <c>persistentDataPath/Save/</c>)
    /// becomes <c>persistentDataPath/CWAN/&lt;id&gt;/Save/</c>, which Steam Cloud doesn't sync.
    /// Without the file nothing changes.
    /// </summary>
    internal static class SaveIsolation
    {
        private static readonly Regex IdField =
            new Regex("\"id\"\\s*:\\s*\"(?<id>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\"",
                      RegexOptions.Compiled);

        internal static string InstanceId { get; private set; }

        internal static string SaveRoot { get; private set; }

        /// <summary>Reads the copy's id from instance.json text. Exposed for tests.</summary>
        internal static string ParseId(string json)
        {
            if (json == null) return null;
            var m = IdField.Match(json);
            return m.Success ? m.Groups["id"].Value.ToLowerInvariant() : null;
        }

        /// <summary>
        /// Applies the redirect if this game folder is a CWAN copy.
        /// Returns false only when the folder is a copy and the redirect could not be applied;
        /// the caller must then stop the game before it touches the shared saves.
        /// </summary>
        internal static bool Apply(ManualLogSource log)
        {
            string file;
            string id;
            try
            {
                file = Path.Combine(Path.Combine(Paths.GameRootPath, "CWAN"), "instance.json");
                if (!File.Exists(file))
                {
                    log.LogInfo("Not a CWAN copy (no CWAN/instance.json); saves stay where the game puts them");
                    return true;
                }
                id = ParseId(File.ReadAllText(file));
            }
            catch (Exception e)
            {
                log.LogError("Could not read CWAN/instance.json: " + e);
                return false;
            }
            if (id == null)
            {
                log.LogError("CWAN/instance.json has no valid id");
                return false;
            }

            try
            {
                var root = Application.persistentDataPath + "/CWAN/" + id + "/Save/";
                Directory.CreateDirectory(root);
                MethodInfo target = AccessTools.Method("SaveGameManager:GetPersistentSavePath");
                if (target == null)
                {
                    log.LogError("SaveGameManager.GetPersistentSavePath not found in this game build");
                    return false;
                }
                InstanceId = id;
                SaveRoot = root;
                var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".saveisolation");
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(SaveIsolation), nameof(Postfix)));
                var info = Harmony.GetPatchInfo(target);
                if (info == null || info.Postfixes.Count == 0)
                {
                    log.LogError("Save redirect patch did not register");
                    InstanceId = null;
                    SaveRoot = null;
                    return false;
                }
                log.LogInfo("CWAN copy " + id + ": saves go to " + root);
                return true;
            }
            catch (Exception e)
            {
                log.LogError("Could not redirect saves: " + e);
                InstanceId = null;
                SaveRoot = null;
                return false;
            }
        }

        private static void Postfix(ref string __result)
        {
            if (SaveRoot != null) __result = SaveRoot;
        }
    }
}
