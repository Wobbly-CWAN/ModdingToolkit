using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The game parts the kit's rows are copied from, found once: the Options screen's arrow row (Selection), read from its
    /// prefab without making it, and the Sandbox text menu's button, from the player's own Tab menu. Private members through
    /// HarmonyLib only. A part that's missing is off (logged once): arrow rows then draw as buttons with their value on the right.
    /// </summary>
    internal static class KitPrefabs
    {
        private static readonly HashSet<string> logged = new HashSet<string>();
        private static bool resolved, selectionLooked;
        private static UIOptionsMenuSettingSelection selection;
        private static GameObject staging;
        private static TMP_FontAsset font;
        private static string[] onOff;

        internal static AccessTools.FieldRef<UIOptionsPage, UIOptionsMenuSettingSelection> PageSelection;
        internal static AccessTools.FieldRef<UIOptionsMenuSettingSelection, TMP_Text> SelTitle, SelValue;
        internal static AccessTools.FieldRef<UIOptionsMenuSettingSelection, Button> SelLeft, SelRight;
        internal static AccessTools.FieldRef<UIPlayerBasedSandBoxTextMenu, UIPlayerBasedSandBoxTextMenuButton> TextButtonPrefab;
        internal static AccessTools.FieldRef<UIPlayerBasedSandBoxTextMenu, RectTransform> TextContent;
        internal static AccessTools.FieldRef<UIPlayerBasedSandBoxTextMenuButton, TextMeshProUGUI> ButtonTitle;
        internal static AccessTools.FieldRef<UIPlayerBasedSandBoxMenuCanvas, Button> CanvasBack;

        /// <summary>The members the Tab menu can't do without; throws when one is missing, so the menu stays off.</summary>
        internal static void Resolve()
        {
            if (resolved) return;
            TextButtonPrefab = Field<UIPlayerBasedSandBoxTextMenu, UIPlayerBasedSandBoxTextMenuButton>("textButtonPrefab");
            TextContent = Field<UIPlayerBasedSandBoxTextMenu, RectTransform>("content");
            ButtonTitle = Field<UIPlayerBasedSandBoxTextMenuButton, TextMeshProUGUI>("titleText");
            CanvasBack = Field<UIPlayerBasedSandBoxMenuCanvas, Button>("backButton");
            resolved = true;
            // The arrow row is optional: without it arrow rows draw as buttons.
            try
            {
                PageSelection = Field<UIOptionsPage, UIOptionsMenuSettingSelection>("selectionPrefab");
                SelTitle = Field<UIOptionsMenuSettingSelection, TMP_Text>("titleText");
                SelValue = Field<UIOptionsMenuSettingSelection, TMP_Text>("settingText");
                SelLeft = Field<UIOptionsMenuSettingSelection, Button>("leftArrowButton");
                SelRight = Field<UIOptionsMenuSettingSelection, Button>("rightArrowButton");
            }
            catch (Exception e)
            {
                PageSelection = null;
                Once("selection fields", "Mods menu: the Options arrow row can't be used on this game version (" + e.Message + "); arrow rows draw as buttons");
            }
        }

        /// <summary>The Options screen's arrow row prefab, or null.</summary>
        internal static UIOptionsMenuSettingSelection Selection()
        {
            if (selectionLooked) return selection;
            selectionLooked = true;
            if (PageSelection == null) return null;
            try
            {
                string path = null;
                try { path = (Attribute.GetCustomAttribute(typeof(UIOptionsCanvas), typeof(UnitySingletonAttribute)) as UnitySingletonAttribute)?.resourcesLoadPath; }
                catch { }
                if (string.IsNullOrEmpty(path)) path = "Prefabs/UI/Options-Canvas";
                var prefab = Resources.Load<UIOptionsCanvas>(path);
                if (prefab)
                    foreach (var page in prefab.GetComponentsInChildren<UIOptionsPage>(true))
                    {
                        var s = PageSelection(page);
                        if (s && SelTitle(s) && SelValue(s) && SelLeft(s) && SelRight(s)) { selection = s; break; }
                    }
                if (!selection) Once("selection", "Mods menu: the Options screen's arrow row wasn't found at Resources/" + path + "; arrow rows draw as buttons");
            }
            catch (Exception e) { Once("selection", "Mods menu: reading the Options arrow row failed (" + e.Message + "); arrow rows draw as buttons"); }
            return selection;
        }

        /// <summary>A copy of a game object, made under an inactive holder so its translators can go before anything wakes up. Awake runs when it lands under <paramref name="parent"/>.</summary>
        internal static T Clone<T>(T src, Transform parent, string name) where T : Component
        {
            if (!staging)
            {
                staging = new GameObject("ModdingToolkit kit staging");
                staging.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(staging);
            }
            var c = UnityEngine.Object.Instantiate(src, staging.transform, false);
            c.name = name;
            ButtonCloner.StripLocalizers(c.gameObject);
            c.transform.SetParent(parent, false);
            return c;
        }

        /// <summary>The game's UI font, "Lavi SDF".</summary>
        internal static TMP_FontAsset Font(TMP_Text style)
        {
            if (style && style.font) return style.font;
            if (font) return font;
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (f && f.name == "Lavi SDF") { font = f; break; }
            return font;
        }

        /// <summary>The game's own "Off"/"On" (localized, as on its Options rows), else English.</summary>
        internal static string[] OnOff()
        {
            if (onOff != null) return onOff;
            string off = "Off", on = "On";
            try
            {
                var db = LocalizationSettings.StringDatabase;
                var a = db.GetLocalizedString("Settings", "UI_Graphics_Off", null, FallbackBehavior.UseProjectSettings);
                var b = db.GetLocalizedString("Settings", "UI_Graphics_On", null, FallbackBehavior.UseProjectSettings);
                if (!string.IsNullOrEmpty(a)) off = a;
                if (!string.IsNullOrEmpty(b)) on = b;
                onOff = new[] { GameFont.Clean(off), GameFont.Clean(on) };
            }
            catch { return new[] { off, on }; }   // not cached: the strings may not be loaded yet
            return onOff;
        }

        private static AccessTools.FieldRef<T, F> Field<T, F>(string name)
        {
            if (AccessTools.DeclaredField(typeof(T), name) == null) throw new MissingFieldException(typeof(T).Name, name);
            return AccessTools.FieldRefAccess<T, F>(name);
        }

        internal static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }
}
