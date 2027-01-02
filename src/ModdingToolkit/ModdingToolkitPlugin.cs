using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace ModdingToolkit
{
    [BepInPlugin(PluginGuid, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public sealed class ModdingToolkitPlugin : PluginBase
    {
        public const string PluginGuid = "cwan.moddingtoolkit";

        internal static ManualLogSource LogSource;

        private bool quitting;

        private ConfigEntry<bool> showModdedLabel;
        private Type mainMenuType;
        private bool mainMenuTypeLooked;
        private bool labelBroken;
        private bool menuVisible;
        private float nextMenuCheck;
        private string labelText;
        private GUIStyle labelStyle, shadowStyle;

        public ModdingToolkitPlugin()
        {
            LogSource = Logger;
        }

        internal static void NotifyRegistered(ToolkitMod mod) { /* list is read when the banner prints */ }

        // Thin on purpose: .NET compiles a whole method before running it, so a game type missing after an update would skip
        // everything in the method that names it. The save redirect must not share a method with anything like that.
        private void Awake() => SaveGate.Run(ApplySaves, () => SaveIsolation.FailReason, TellSavesUnsafe, Quit, Kill, StartRest);

        // First, before the game can load a save: give a CWAN copy (on Game Pass, every install) its own save folder.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool ApplySaves()
        {
#if SAVEGATE_FAULT_APPLY
            throw new InvalidOperationException("SaveGate fault build: apply");
#else
            return SaveIsolation.Apply(Logger);
#endif
        }

        // Stop the game rather than let a modded game write into the Steam-synced or Xbox cloud saves.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TellSavesUnsafe(string reason)
        {
            // The box gets one line; the log keeps the whole exception. Both without account folders and user names.
            reason = LogPaths.Short(reason);
            string brief = reason == null ? "" : reason.Split('\n')[0].Trim();
            if (LocalSaves.Required)
            {
                Logger.LogFatal("Game Pass: modded saves could not be kept apart from the Xbox cloud saves. Quitting before the game loads any save. " + reason);
                LocalSaves.Tell("Your mods can't keep their worlds apart from your Xbox cloud worlds on this version of Wobbly Life, so the game will close now. Your Xbox worlds haven't been touched.\n\n"
                    + "This usually happens after a game update. Update your mods, or remove them (in CWAN: Unmod) to play without mods.\n\n"
                    + "Details: " + brief + " (full log: BepInEx\\LogOutput.log)");
            }
            else Logger.LogFatal("This is a CWAN modded instance, but its saves could not be kept separate. Quitting before the game loads any save. " + reason);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Quit() => Application.Quit();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Kill()
        {
            try { System.Diagnostics.Process.GetCurrentProcess().Kill(); }
            catch (Exception) { }
            Environment.FailFast("ModdingToolkit: saves could not be kept apart and the game could not quit");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StartRest()
        {
#if SAVEGATE_FAULT_EARLY
            throw new InvalidOperationException("SaveGate fault build: early");
#else
            // Game Pass: the toolkit's own components, before any is added; nothing on Steam. A failure costs only them.
            try { Injected.Register(); }
            catch (Exception e) { Logger.LogError("Could not register the toolkit's components: " + e); }
            NetFeature.MarkMainThread();
            try
            {
                showModdedLabel = Config.Bind("Display", "ShowModdedLabel", true,
                    "Show a small \"Modded\" label in the bottom-left corner of the main menu, so a modded game is easy to tell from the plain Steam one.");
            }
            catch (Exception e) { Logger.LogError("Could not bind the ShowModdedLabel setting: " + e); }

            SteamWait.Enable();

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

            Features.Init(this);

            try
            {
                SceneManager.sceneLoaded += GameDelegate.Keep<UnityAction<Scene, LoadSceneMode>>((Action<Scene, LoadSceneMode>)OnSceneLoaded);
                Application.quitting += GameDelegate.Of<GameAction>((Action)(() => quitting = true));
            }
            catch (Exception e) { Logger.LogError("Could not hook sceneLoaded: " + e); }
#endif
        }

        private void Start()
        {
            try { PrintBanner(); }
            catch (Exception e) { Logger.LogError("Banner failed: " + e); }
            foreach (var mod in ToolkitMod.Snapshot()) mod.RaiseLoaded();
        }

        private void FixedUpdate() => PhysicsTick.Before();

        private void Update()
        {
            CommandsTick.Run();
            InteractFeature.Tick();
            MapFeature.Tick();
            MapEntries.Tick();
            ModRaceMarkers.Tick();
            KeyboardHold.Tick();
            NotifyFeature.Tick();
            FlyCameraFeature.Tick();
            RespawnFeature.Tick();
            StartFeature.Tick();
            HintsFeature.Tick();
            HudFeature.Tick();
            SteamWait.Tick();
            bool label = showModdedLabel != null && showModdedLabel.Value;
            if (labelBroken || (!label && LocalSaves.NoteText == null)) { menuVisible = false; return; }
            if (Time.unscaledTime < nextMenuCheck) return;
            nextMenuCheck = Time.unscaledTime + 1f;
            try
            {
                if (!mainMenuTypeLooked)
                {
                    mainMenuTypeLooked = true;
                    mainMenuType = GameTypes.ByName("UIMainMenu");
                    if (mainMenuType == null || !typeof(UnityEngine.Object).IsAssignableFrom(mainMenuType))
                    {
                        mainMenuType = null;
                        Logger.LogInfo("Game has no UIMainMenu type; the Modded label is off");
                    }
                }
                if (mainMenuType == null) { menuVisible = false; return; }
                var visible = UnityEngine.Object.FindObjectOfType(GameTypes.Of(mainMenuType)) != null;
                if (visible && labelText == null) labelText = BuildLabelText();
                bool opened = visible && !menuVisible;
                if (visible != menuVisible)
                    Logger.LogInfo(!visible ? "Main menu closed; label hidden"
                                   : label ? "Main menu open; showing \"" + labelText + "\"" : "Main menu open");
                menuVisible = visible;
                if (opened) LocalSaves.MenuShown();
            }
            catch (Exception e)
            {
                labelBroken = true;
                menuVisible = false;
                Logger.LogWarning("Modded label turned off after an error: " + e);
            }
        }

        private void LateUpdate()
        {
            FlyCameraFeature.LateTick();
            NotifyPrompts.LateTick();
        }

        /// <summary>
        /// "Modded", plus the copy's name in a CWAN copy. CWAN names a copy's folder after the
        /// copy when it makes it, so the folder name tells the kids which copy they started.
        /// </summary>
        private static string BuildLabelText()
        {
            // Game Pass: one install per Windows user, and the in-place folder is called Content.
            if (LocalSaves.Required || GameInfo.InstanceId == null) return "Modded";
            var name = System.IO.Path.GetFileName(
                Paths.GameRootPath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
            return string.IsNullOrEmpty(name) ? "Modded" : "Modded \u00B7 " + name;
        }

        private void OnGUI()
        {
            SteamWait.OnGUI();
            if (!menuVisible || labelBroken || labelText == null) return;
            try
            {
                if (labelStyle == null)
                {
                    labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.LowerLeft, wordWrap = false };
                    labelStyle.normal.textColor = Color.white;
                    shadowStyle = new GUIStyle(labelStyle);
                    shadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.9f);
                }
                var size = labelStyle.CalcSize(new GUIContent(labelText));
                if (LocalSaves.NoteText != null) DrawNote(LocalSaves.NoteText, Screen.height - size.y - 14f);
                if (showModdedLabel == null || !showModdedLabel.Value) return;
                var box = new Rect(8f, Screen.height - size.y - 14f, size.x + 12f, size.y + 6f);
                var old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.5f);
                GUI.DrawTexture(box, Texture2D.whiteTexture);
                GUI.color = old;
                var text = new Rect(box.x + 6f, box.y + 3f, size.x, size.y);
                GUI.Label(new Rect(text.x + 1f, text.y + 1f, text.width, text.height), labelText, shadowStyle);
                GUI.Label(text, labelText, labelStyle);
            }
            catch (Exception e)
            {
                labelBroken = true;
                Logger.LogWarning("Modded label turned off after an error: " + e);
            }
        }

        // The one-time note about separate worlds (Game Pass), lower left, above the label's place.
        private void DrawNote(string note, float bottom)
        {
            var wrap = new GUIStyle(labelStyle) { fontStyle = FontStyle.Normal, wordWrap = true };
            var shadow = new GUIStyle(shadowStyle) { fontStyle = FontStyle.Normal, wordWrap = true };
            float width = Mathf.Min(Screen.width - 40, 900);
            float height = wrap.CalcHeight(new GUIContent(note), width);
            var box = new Rect(8f, bottom - height - 14f, width + 12f, height + 6f);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = old;
            var text = new Rect(box.x + 6f, box.y + 3f, width, height);
            GUI.Label(new Rect(text.x + 1f, text.y + 1f, text.width, text.height), note, shadow);
            GUI.Label(text, note, wrap);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= GameDelegate.Keep<UnityAction<Scene, LoadSceneMode>>((Action<Scene, LoadSceneMode>)OnSceneLoaded);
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
