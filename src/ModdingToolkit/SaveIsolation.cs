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
    /// Gives a CWAN modded instance its own save folder.
    /// CWAN writes <c>CWAN/instance.json</c> with an <c>id</c> into every copy it makes.
    /// When that file is present, the game's save root
    /// (<c>SaveGameManager.GetPersistentSavePath()</c>, normally <c>persistentDataPath/Save/</c>)
    /// becomes <c>persistentDataPath/CWAN/&lt;id&gt;/Save/</c>, which Steam Cloud doesn't sync.
    /// Without the file nothing changes on Steam.
    /// On Game Pass saves are always kept apart, as local files and never in the Xbox cloud: in
    /// <c>CWAN/&lt;id&gt;/Save/</c> with the file, else in <c>CWAN/GamePass/Save/</c>. <see cref="LocalSaves"/> routes the
    /// game's cloud saves to those files.
    /// </summary>
    internal static class SaveIsolation
    {
        private static readonly Regex IdField =
            new Regex("\"id\"\\s*:\\s*\"(?<id>[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\"",
                      RegexOptions.Compiled);

        internal static string InstanceId { get; private set; }

        internal static string SaveRoot { get; private set; }

        /// <summary>Why <see cref="Apply"/> last returned false, for the message box.</summary>
        internal static string FailReason { get; private set; }

        /// <summary>Reads the copy's id from instance.json text. Exposed for tests.</summary>
        internal static string ParseId(string json)
        {
            if (json == null) return null;
            var m = IdField.Match(json);
            return m.Success ? m.Groups["id"].Value.ToLowerInvariant() : null;
        }

        /// <summary>
        /// Applies the redirect if this game folder is a CWAN copy, and on Game Pass always.
        /// Returns false only when the redirect was needed and could not be applied;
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
                    if (!LocalSaves.Required)
                    {
                        log.LogInfo("Not a CWAN copy (no CWAN/instance.json); saves stay where the game puts them");
                        return true;
                    }
                    id = null;
                    log.LogWarning("No CWAN/instance.json (mods installed without CWAN): Game Pass modded saves use the shared folder CWAN/GamePass/Save/");
                }
                else
                {
                    id = ParseId(File.ReadAllText(file));
                    if (id == null) return Fail(log, "CWAN/instance.json has no valid id");
                }
            }
            catch (Exception e)
            {
                return Fail(log, "Could not read CWAN/instance.json: " + e);
            }

            try
            {
                MethodInfo target = AccessTools.Method("SaveGameManager:GetPersistentSavePath");
                if (target == null) return Fail(log, "SaveGameManager.GetPersistentSavePath not found in this game build");
                if (LocalSaves.Required)
                {
                    var refused = LocalSaves.RefuseTarget(target);
                    if (refused != null) return Fail(log, "SaveGameManager.GetPersistentSavePath can't be redirected on Game Pass: " + refused);
                }
                var root = Application.persistentDataPath + "/CWAN/" + (id ?? "GamePass") + "/Save/";
                Directory.CreateDirectory(root);
                InstanceId = id;
                SaveRoot = root;
                var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".saveisolation");
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(SaveIsolation), nameof(Postfix)));
                var info = Harmony.GetPatchInfo(target);
                if (info == null || info.Postfixes.Count == 0) return Fail(log, "Save redirect patch did not register");
                if (!LocalSaves.Required)
                {
                    log.LogInfo(LogPaths.NoUser("CWAN copy " + id + ": saves go to " + root));
                    return true;
                }
                var why = LocalSaves.Install(root);
                if (why != null) return Fail(log, "Game Pass local saves failed: " + why);
                log.LogInfo(LogPaths.NoUser((id == null ? "" : "CWAN copy " + id + ", ") + "Game Pass: modded saves are local files kept apart from the Xbox cloud saves; saves go to " + root));
                return true;
            }
            catch (Exception e)
            {
                return Fail(log, (LocalSaves.Required ? "Game Pass local saves failed: " : "Could not redirect saves: ") + e);
            }
        }

        private static bool Fail(ManualLogSource log, string why)
        {
            log.LogError(LogPaths.Short(why));
            FailReason = why;
            InstanceId = null;
            SaveRoot = null;
            return false;
        }

        private static void Postfix(ref string __result)
        {
            if (SaveRoot != null) __result = SaveRoot;
        }
    }
}
