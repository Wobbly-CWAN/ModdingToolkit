using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// Game side of the Mods window (D41): its hooks (the main menu's and the pause menu's "Mods" buttons, the pause
    /// button while it's open) and the private game members the window needs. The window itself is
    /// <see cref="ModsWindowView"/>. Private and protected game members are reached through HarmonyLib only (release
    /// builds compile against GameLibs, where a direct access compiles and then throws at JIT time).
    /// </summary>
    internal static class ModsWindow
    {
        internal const string WindowName = "Mods window" + ButtonCloner.Suffix;
        private const string ButtonLabel = "Mods";

        private static ModsWindowView view;
        private static readonly List<KeyValuePair<UIMainMenu, ClonedButton>> mainMenuButtons = new List<KeyValuePair<UIMainMenu, ClonedButton>>();
        private static readonly Dictionary<UIPauseMenuCanvas, ClonedButton> pauseButtons = new Dictionary<UIPauseMenuCanvas, ClonedButton>();
        private static readonly HashSet<string> logged = new HashSet<string>();

        // ---- private game members, resolved once in Install ----
        internal static GameField<UIOptionsCanvas, Button> CanvasLB, CanvasRB;
        internal static FieldInfo CanvasGlyphs;                       // UIOptionsButtonControllerGlypth[] (an internal type)
        internal static FieldInfo GlyphClickButton, GlyphActionName;   // the action name is optional (the confirm dialog's B)
        internal static MethodInfo GlyphUpdate, GlyphPostUpdate, GlyphIsSelected;
        internal static GameField<UIOptionsPage, UIOptionsMenuSettingSelection> PageSelectionPrefab;
        internal static GameField<UIOptionsPage, UIOptionsMenuSettingSlider> PageSliderPrefab;
        internal static GameField<UIOptionsPage, RectTransform> PageLayoutRoot;
        internal static GameField<UIOptionsPage, Button> PageTabButton;
        internal static GameField<UIOptionsPage, Sprite> PageTabShow, PageTabHidden;
        internal static GameField<UIOptionsMenuSettingSelection, TMP_Text> SelectionTitle;
        internal static GameField<UIOptionsMenuSettingSlider, TMP_Text> SliderTitle;
        private static GameField<UIMainMenu, GameObjectArray> mainMenuDestroyOnRelease;
        private static GameField<UIPauseMenuCanvas, PlayerController> pausePlayer;

        internal static bool IsShowing => view && view.IsOpen;
        private static bool built;   // the first build at Install succeeded, so the layout is known to work

        internal static void Install(ModdingToolkitPlugin owner)
        {
            // Resolve everything first: a game without one of these leaves the feature off with nothing patched.
            CanvasLB = Field<UIOptionsCanvas, Button>("lbButton");
            CanvasRB = Field<UIOptionsCanvas, Button>("rbButton");
            // The bottom buttons' controller glyphs. Games before 1.0 have none: their Options screen reads B itself,
            // and so does the Mods window then (UpdateGlyphs).
            CanvasGlyphs = GameMembers.DeclaredField(typeof(UIOptionsCanvas), "controllerGlypths");
            if (CanvasGlyphs != null)
            {
                var glyphType = CanvasGlyphs.FieldType.GetElementType() ?? throw new MissingFieldException(nameof(UIOptionsCanvas), "controllerGlypths[]");
                GlyphClickButton = GameMembers.DeclaredField(glyphType, "clickButton") ?? throw new MissingFieldException(glyphType.Name, "clickButton");
                GlyphActionName = GameMembers.DeclaredField(glyphType, "actionName");
                GlyphUpdate = AccessTools.DeclaredMethod(glyphType, "Update", new[] { typeof(Player) }) ?? throw new MissingMethodException(glyphType.Name, "Update");
                GlyphPostUpdate = AccessTools.DeclaredMethod(glyphType, "PostUpdate", Type.EmptyTypes) ?? throw new MissingMethodException(glyphType.Name, "PostUpdate");
                GlyphIsSelected = AccessTools.DeclaredMethod(glyphType, "IsSelected", new[] { typeof(GameObject) }) ?? throw new MissingMethodException(glyphType.Name, "IsSelected");
            }
            else ModdingToolkitPlugin.LogSource?.LogInfo("Mods window: this game's Options screen has no controller button glyphs; B (UICancel) closes the window, A presses the selected button.");
            PageSelectionPrefab = Field<UIOptionsPage, UIOptionsMenuSettingSelection>("selectionPrefab");
            PageSliderPrefab = Field<UIOptionsPage, UIOptionsMenuSettingSlider>("sliderPrefab");
            PageLayoutRoot = Field<UIOptionsPage, RectTransform>("layoutRoot");
            PageTabButton = Field<UIOptionsPage, Button>("tabButton");
            PageTabShow = Field<UIOptionsPage, Sprite>("tabButton_Show");
            PageTabHidden = Field<UIOptionsPage, Sprite>("tabButton_Hidden");
            SelectionTitle = Field<UIOptionsMenuSettingSelection, TMP_Text>("titleText");
            SliderTitle = Field<UIOptionsMenuSettingSlider, TMP_Text>("titleText");
            mainMenuDestroyOnRelease = Field<UIMainMenu, GameObjectArray>("destroyOnRelease");
            pausePlayer = Field<UIPauseMenuCanvas, PlayerController>("playerController");
            var mainMenuAwake = Declared(typeof(UIMainMenu), "Awake");
            var pauseAwake = Declared(typeof(UIPauseMenuCanvas), "Awake");
            var togglePause = AccessTools.Method(typeof(UIPauseMenuCanvas), "TogglePauseMenu", new[] { typeof(PlayerController) })
                              ?? throw new MissingMethodException(nameof(UIPauseMenuCanvas), "TogglePauseMenu");

            // Built now, so a game whose Options screen is laid out differently leaves the feature off with nothing patched.
            view = ModsWindowView.Build();
            built = true;

            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".settings");
            try
            {
                harmony.Patch(mainMenuAwake, postfix: Hook(nameof(MainMenuAwakePostfix)));
                harmony.Patch(pauseAwake, postfix: Hook(nameof(PauseAwakePostfix)));
                harmony.Patch(togglePause, prefix: Hook(nameof(TogglePausePrefix)));
                SceneManager.activeSceneChanged += GameDelegate.Keep<UnityAction<Scene, Scene>>((Action<Scene, Scene>)OnActiveSceneChanged);
            }
            catch
            {
                try { harmony.UnpatchSelf(); } catch { }
                try { SceneManager.activeSceneChanged -= GameDelegate.Keep<UnityAction<Scene, Scene>>((Action<Scene, Scene>)OnActiveSceneChanged); } catch { }
                if (view) UnityEngine.Object.Destroy(view.gameObject);
                view = null;
                throw;
            }
        }

        private static ModsWindowView View()
        {
            if (view) return view;
            try { view = ModsWindowView.Build(); }
            catch (Exception e) { Once("rebuild", "Building the Mods window failed: " + e); view = null; }
            return view;
        }

        // =====================================================================================================
        // Opening: main menu (All worlds) and pause menu (This world for local player 1 on the authority)
        // =====================================================================================================

        private static void OpenFromMainMenu(UIMainMenu mm)
        {
            try
            {
                var v = View();
                if (v) v.Open(mm, null, false);
            }
            catch (Exception e) { Once("open main menu", "The main menu's Mods button failed: " + e); }
        }

        private static void OpenFromPause(UIPauseMenuCanvas pm)
        {
            try
            {
                var v = View();
                if (!v) return;
                var pc = pausePlayer[pm];
                bool world = WorldTab(pc);
                // The pause menu greys every player canvas while it shows (PauseInput): hide it first. Closing the
                // window then goes back to the game, not to the pause menu.
                pm.HidePauseMenu(pc);
                v.Open(null, pc, world);
            }
            catch (Exception e) { Once("open pause", "The pause menu's Mods button failed: " + e); }
        }

        /// <summary>"This world" is for local player 1 on the authority (CanChangeHostRules), in a world whose values can be changed here (CanEdit).</summary>
        private static bool WorldTab(PlayerController pc)
        {
            if (!pc) return false;
            ModPlayer mp = null;
            try { mp = Players.For(pc); } catch { }
            if (mp == null || !mp.CanChangeHostRules) return false;
            bool inWorld;
            try { inWorld = NetFeature.InWorldScene(); } catch { inWorld = true; }
            if (!inWorld) return false;
            // CanEdit (a world loaded, on the authority) per mod file; there's no world-wide flag. With no mod file to
            // ask, the tab shows (its hint line, or that no mod has world settings).
            bool anyFile = false;
            foreach (var e in SettingsFeature.ThisWorldEntries())
            {
                WorldConfigFile file = null;
                try { file = WorldFeature.Find(e.Owner); } catch { }
                if (file == null) continue;
                if (file.CanEdit) return true;
                // In the empty world only the settings that ask for it can be changed.
                foreach (var setting in WorldFeature.SettingsOf(e.Owner))
                    if (setting.CanEdit) return true;
                anyFile = true;
            }
            return !anyFile;
        }

        // =====================================================================================================
        // Patches
        // =====================================================================================================

        private static void MainMenuAwakePostfix(UIMainMenu __instance)
        {
            try
            {
                mainMenuButtons.RemoveAll(kv => !kv.Key);
                foreach (var kv in mainMenuButtons) if (kv.Key == __instance) return;
                var options = FindOptionsButton(__instance);
                if (!options) { Once("mainmenu", "No Options button on the main menu; its Mods button is off"); return; }
                var mm = __instance;
                var bc = ButtonCloner.Clone(options, ButtonLabel, GameDelegate.Ui(() => OpenFromMainMenu(mm)));
                mainMenuButtons.Add(new KeyValuePair<UIMainMenu, ClonedButton>(mm, bc));
                if (logged.Add("mainmenu added")) ModdingToolkitPlugin.LogSource?.LogInfo("Mods window: added the Mods button to the main menu, after " + options.name);
            }
            catch (Exception e) { Once("mainmenu", "Could not add the Mods button to the main menu: " + e); }
        }

        private static Button FindOptionsButton(UIMainMenu mm)
        {
            // Awake already called Destroy on these (deferred to the end of the frame), so they're still here: skip them.
            var doomed = mainMenuDestroyOnRelease[mm];
            var roots = new List<Transform> { mm.transform };
            var cv = mm.GetComponentInParent<Canvas>();
            if (cv) roots.Add(cv.rootCanvas.transform);
            foreach (var r in roots)
            {
                Button best = null;
                foreach (var b in r.GetComponentsInChildren<Button>(true))
                {
                    if (ButtonCloner.IsClone(b) || !ButtonCloner.HasPersistent(b, "OnOptionsButtonClicked")) continue;
                    if (doomed != null && GameList.Contains(doomed, b.gameObject)) continue;
                    if (!best || (b.gameObject.activeInHierarchy && !best.gameObject.activeInHierarchy)) best = b;
                }
                if (best) return best;
            }
            return null;
        }

        private static void PauseAwakePostfix(UIPauseMenuCanvas __instance)
        {
            try
            {
                var dead = new List<UIPauseMenuCanvas>();
                foreach (var k in pauseButtons.Keys) if (!k) dead.Add(k);
                foreach (var k in dead) pauseButtons.Remove(k);
                if (pauseButtons.ContainsKey(__instance)) return;
                var src = ButtonCloner.FindByPersistent(__instance.transform, "OnOptionsButtonClicked")
                          ?? ButtonCloner.FindByPersistent(__instance.transform, "OnResumeButtonClicked");
                if (!src) { Once("pause", "No Options or Resume button in the pause menu; its Mods button is off"); return; }
                var pm = __instance;
                pauseButtons[pm] = ButtonCloner.Clone(src, ButtonLabel, GameDelegate.Ui(() => OpenFromPause(pm)));
            }
            catch (Exception e) { Once("pause", "Could not add the Mods button to the pause menu: " + e); }
        }

        /// <summary>The pause button while the window is open closes it (as Cancel) instead of opening the pause menu over it.</summary>
        private static bool TogglePausePrefix(PlayerController playerController)
        {
            try
            {
                if (view && view.IsOpen) { view.PausePressed(playerController); return false; }
                if (view && view.JustClosed) return false;
            }
            catch (Exception e) { Once("pause toggle", "Closing the Mods window with the pause button failed: " + e); }
            return true;
        }

        private static void OnActiveSceneChanged(Scene from, Scene to)
        {
            try { if (view && view.IsOpen) view.CloseDiscarding(); }
            catch (Exception e) { Once("scene", "Closing the Mods window on a scene change failed: " + e); }
            // The game destroys persistent objects during startup (the same cleanup that hits BepInEx's manager object), so the
            // window built at plugin load is gone by the main menu. Rebuild it whenever it's missing after a scene change.
            if (!view && built)
            {
                if (logged.Add("rebuilt")) ModdingToolkitPlugin.LogSource?.LogInfo("Mods window: rebuilt after the game removed it in scene " + to.name);
                View();
            }
        }

        // =====================================================================================================
        // helpers
        // =====================================================================================================

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(ModsWindow), name));

        private static GameField<T, F> Field<T, F>(string name) where T : class => new GameField<T, F>(name);

        private static MethodInfo Declared(Type t, string name) =>
            AccessTools.DeclaredMethod(t, name) ?? throw new MissingMethodException(t.Name, name);

        /// <summary>The Rewired action the game's Options screen cancels with when it has no glyphs (0.9.6.5), or null if the game lacks it.</summary>
        internal static string PlainCancelAction
        {
            get
            {
                if (plainCancelChecked) return plainCancel;
                if (!ReInput.isReady) return null;
                plainCancelChecked = true;
                try { plainCancel = ReInput.mapping.GetAction("UICancel") != null ? "UICancel" : null; }
                catch { plainCancel = null; }
                return plainCancel;
            }
        }
        private static string plainCancel;
        private static bool plainCancelChecked;

        internal static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }
}
