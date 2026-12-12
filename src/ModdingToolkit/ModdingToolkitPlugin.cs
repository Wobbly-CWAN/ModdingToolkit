using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    [BepInPlugin(PluginGuid, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public sealed class ModdingToolkitPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "cwan.moddingtoolkit";

        internal static ManualLogSource LogSource;

        public ModdingToolkitPlugin()
        {
            LogSource = Logger;
        }

        internal static void NotifyRegistered(ToolkitMod mod) { /* list is read when the banner prints */ }

        private void Awake()
        {
            try { SceneManager.sceneLoaded += OnSceneLoaded; }
            catch (Exception e) { Logger.LogError("Could not hook sceneLoaded: " + e); }
        }

        private void Start()
        {
            try { PrintBanner(); }
            catch (Exception e) { Logger.LogError("Banner failed: " + e); }
            foreach (var mod in ToolkitMod.Snapshot()) mod.RaiseLoaded();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            foreach (var mod in ToolkitMod.Snapshot()) mod.RaiseSceneLoaded(scene, mode);
        }

        private void PrintBanner()
        {
            var version = GameInfo.Version;
            var mods = new List<string>();
            foreach (var m in ToolkitMod.Snapshot())
                mods.Add(m.Info.Metadata.Name + " " + m.Info.Metadata.Version);

            Logger.LogInfo($"ModdingToolkit {MyPluginInfo.PLUGIN_VERSION}");
            Logger.LogInfo($"Game version {(version != null ? version.ToString() : "unknown")}, build {GameInfo.BuildHash ?? "unknown"}, {GameInfo.Flavour} build ({GameInfo.Platform ?? "?"})");
            Logger.LogInfo($"ToolkitMods loaded ({mods.Count}): {(mods.Count == 0 ? "none" : string.Join(", ", mods))}");
        }
    }
}
