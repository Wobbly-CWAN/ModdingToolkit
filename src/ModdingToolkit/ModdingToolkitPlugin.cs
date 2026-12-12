using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    [BepInPlugin(PluginGuid, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public sealed class ModdingToolkitPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "cwan.moddingtoolkit";

        internal static ManualLogSource LogSource;

        private bool quitting;

        public ModdingToolkitPlugin()
        {
            LogSource = Logger;
        }

        internal static void NotifyRegistered(ToolkitMod mod) { /* list is read when the banner prints */ }

        private void Awake()
        {
            // First, before the game can load a save: give a CWAN copy its own save folder.
            // If this folder is a copy and the redirect fails, stop the game rather than let a
            // modded game write into the Steam-synced saves.
            if (!SaveIsolation.Apply(Logger))
            {
                Logger.LogFatal("This is a CWAN modded copy, but its saves could not be kept separate. Quitting before the game loads any save.");
                Application.Quit();
                return;
            }

            // Every BepInEx plugin is a component on one manager GameObject. Wobbly Life
            // destroys that object during startup unless it is hidden, which silently stops
            // Start/Update for all plugins (ConfigurationManager's F1 included). Hiding it
            // here does what BepInEx's HideManagerGameObject setting does, without users
            // having to edit BepInEx.cfg.
            try
            {
                if ((gameObject.hideFlags & HideFlags.HideAndDontSave) != HideFlags.HideAndDontSave)
                {
                    gameObject.hideFlags |= HideFlags.HideAndDontSave;
                    Logger.LogInfo("Hid the BepInEx manager GameObject so the game doesn't destroy it");
                }
            }
            catch (Exception e) { Logger.LogError("Could not hide the manager GameObject: " + e); }

            try
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                Application.quitting += () => quitting = true;
            }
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
            if (!quitting)
                Logger.LogWarning("ModdingToolkit plugin object destroyed before the game quit; scene events stop here");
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
