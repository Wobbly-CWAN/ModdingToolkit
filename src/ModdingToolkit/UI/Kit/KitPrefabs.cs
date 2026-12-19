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
        // 0.4.7: the slider, the checkbox and the Sandbox button for hosts that have no Tab menu of their own.
        internal static AccessTools.FieldRef<UIOptionsPage, UIOptionsMenuSettingSlider> PageSlider;
        internal static AccessTools.FieldRef<UIOptionsMenuSettingSlider, TMP_Text> SliderTitle;
        internal static AccessTools.FieldRef<UIOptionsMenuSettingSlider, Slider> SliderBar;
        internal static AccessTools.FieldRef<UIOptionsPage, Button> PageTabButton;
        internal static AccessTools.FieldRef<UIOptionsPage, Sprite> PageTabShow, PageTabHidden;
        private static AccessTools.FieldRef<UIOptionsCanvas, Button> canvasLB, canvasRB;
        private static AccessTools.FieldRef<UIMultiplayerMenuCanvas, UIButtonCheckbox> friendsOnly;
        private static AccessTools.FieldRef<ModdablePlayerController, UIPlayerBasedCanvas> sandboxUIPrefab;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxMenuCanvas, UIPlayerBasedSandBoxTextMenu> canvasTextMenu;
        private static bool sliderLooked, checkboxLooked;
        private static UIOptionsMenuSettingSlider slider;
        private static UIButtonCheckbox checkbox;
        private static UIPlayerBasedSandBoxTextMenuButton sandboxButton;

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
            try
            {
                PageSlider = Field<UIOptionsPage, UIOptionsMenuSettingSlider>("sliderPrefab");
                SliderTitle = Field<UIOptionsMenuSettingSlider, TMP_Text>("titleText");
                SliderBar = Field<UIOptionsMenuSettingSlider, Slider>("slider");
            }
            catch (Exception e)
            {
                PageSlider = null;
                Once("slider fields", "Kit: the Options slider can't be used on this game version (" + e.Message + "); sliders draw as arrow rows");
            }
            try
            {
                PageTabButton = Field<UIOptionsPage, Button>("tabButton");
                PageTabShow = Field<UIOptionsPage, Sprite>("tabButton_Show");
                PageTabHidden = Field<UIOptionsPage, Sprite>("tabButton_Hidden");
            }
            catch (Exception e) { PageTabButton = null; Once("tab fields", "Kit: the Options tabs can't be read on this game version (" + e.Message + "); windows can't open"); }
            try { canvasLB = Field<UIOptionsCanvas, Button>("lbButton"); canvasRB = Field<UIOptionsCanvas, Button>("rbButton"); }
            catch { canvasLB = canvasRB = null; }
            try { friendsOnly = Field<UIMultiplayerMenuCanvas, UIButtonCheckbox>("friendsOnlyButton"); }
            catch (Exception e) { friendsOnly = null; Once("checkbox fields", "Kit: the game's checkbox can't be used on this game version (" + e.Message + "); checkboxes show On/Off"); }
            try
            {
                sandboxUIPrefab = Field<ModdablePlayerController, UIPlayerBasedCanvas>("sandboxUIPrefab");
                canvasTextMenu = Field<UIPlayerBasedSandBoxMenuCanvas, UIPlayerBasedSandBoxTextMenu>("textMenu");
            }
            catch (Exception e) { sandboxUIPrefab = null; Once("sandbox prefab fields", "Kit: the Sandbox button prefab can't be read on this game version (" + e.Message + "); windows can't open"); }
        }

        internal static Button CanvasLB(UIOptionsCanvas c) => c && canvasLB != null ? canvasLB(c) : null;
        internal static Button CanvasRB(UIOptionsCanvas c) => c && canvasRB != null ? canvasRB(c) : null;

        /// <summary>An Options page a window can be made from: a tab and a scroll view.</summary>
        internal static bool UsablePage(UIOptionsPage p) =>
            p && PageTabButton != null && PageTabButton(p) && p.GetComponentInChildren<ScrollRect>(true);

        internal static UIOptionsCanvas OptionsCanvasPrefab()
        {
            string path = null;
            try { path = (Attribute.GetCustomAttribute(typeof(UIOptionsCanvas), typeof(UnitySingletonAttribute)) as UnitySingletonAttribute)?.resourcesLoadPath; }
            catch { }
            if (string.IsNullOrEmpty(path)) path = "Prefabs/UI/Options-Canvas";
            return Resources.Load<UIOptionsCanvas>(path);
        }

        /// <summary>The Options screen's slider row prefab, or null (sliders then draw as arrow rows).</summary>
        internal static UIOptionsMenuSettingSlider SliderPrefab()
        {
            if (sliderLooked) return slider;
            sliderLooked = true;
            if (PageSlider == null) return null;
            try
            {
                var prefab = OptionsCanvasPrefab();
                if (prefab)
                    foreach (var page in prefab.GetComponentsInChildren<UIOptionsPage>(true))
                    {
                        var s = PageSlider(page);
                        if (s && SliderTitle(s) && SliderBar(s)) { slider = s; break; }
                    }
                if (!slider) Once("slider", "Kit: the Options screen's slider wasn't found; sliders draw as arrow rows");
            }
            catch (Exception e) { Once("slider", "Kit: reading the Options slider failed (" + e.Message + "); sliders draw as arrow rows"); }
            return slider;
        }

        /// <summary>The Multiplayer menu's "Friends only" checkbox (UIButtonCheckbox), or null (checkboxes then show On/Off).</summary>
        internal static UIButtonCheckbox CheckboxPrefab()
        {
            if (checkboxLooked) return checkbox;
            checkboxLooked = true;
            if (friendsOnly == null) return null;
            try
            {
                string path = null;
                try { path = (Attribute.GetCustomAttribute(typeof(UIMultiplayerMenuCanvas), typeof(UnitySingletonAttribute)) as UnitySingletonAttribute)?.resourcesLoadPath; }
                catch { }
                if (string.IsNullOrEmpty(path)) path = "Prefabs/UI/MultiplayerMenu-Canvas";
                var prefab = Resources.Load<UIMultiplayerMenuCanvas>(path);
                checkbox = prefab ? friendsOnly(prefab) : null;
                if (!checkbox) Once("checkbox", "Kit: the Multiplayer menu's checkbox wasn't found at Resources/" + path + "; checkboxes show On/Off");
            }
            catch (Exception e) { Once("checkbox", "Kit: reading the game's checkbox failed (" + e.Message + "); checkboxes show On/Off"); }
            return checkbox;
        }

        /// <summary>
        /// The Sandbox text menu's button prefab, read from the Sandbox screen prefab the content manager holds (loaded at
        /// startup, so it's there on the main menu too), for hosts that have no Tab menu. Null until it's loaded.
        /// </summary>
        internal static UIPlayerBasedSandBoxTextMenuButton SandboxButton()
        {
            if (sandboxButton) return sandboxButton;
            if (sandboxUIPrefab == null || TextButtonPrefab == null) return null;
            try
            {
                var pcm = UnitySingleton<PersistentContentManager>.GetRawInstance();
                var mpc = pcm ? pcm.GetModdablePlayerControllerPrefab() : null;
                var ui = mpc ? sandboxUIPrefab(mpc) as UIPlayerBasedSandBoxMenuCanvas : null;
                var tm = ui ? canvasTextMenu(ui) : null;
                sandboxButton = tm ? TextButtonPrefab(tm) : null;
            }
            catch (Exception e) { Once("sandbox button", "Kit: reading the Sandbox button prefab failed: " + e.Message); }
            return sandboxButton;
        }

        private static UIPlayerBasedSandBoxIconMenuButton iconButton;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxMenuCanvas, UIPlayerBasedSandBoxIconMenu> canvasIconMenu;
        private static AccessTools.FieldRef<UIPlayerBasedSandBoxIconMenu, UIPlayerBasedSandBoxIconMenuButton> iconButtonPrefab;
        private static bool iconFieldsLooked;
        private static int iconSearchFrame = -1;

        /// <summary>The Sandbox icon grid's button prefab (a grid cell), from the same Sandbox screen prefab; null until it's loaded or when it isn't there.</summary>
        internal static UIPlayerBasedSandBoxIconMenuButton IconButton()
        {
            if (iconButton) return iconButton;
            // Public path first: the prefab asset itself, loaded with the player prefab that references it (no private read;
            // the IL2CPP port keeps this). The fields below are the fallback.
            if (Time.frameCount - iconSearchFrame > 120 || iconSearchFrame < 0)
            try
            {
                iconSearchFrame = Time.frameCount;   // a full object search: not every build while the prefab isn't loaded
                foreach (var b in Resources.FindObjectsOfTypeAll<UIPlayerBasedSandBoxIconMenuButton>())
                    if (b && !b.gameObject.scene.IsValid() && b.transform.parent == null) { iconButton = b; return iconButton; }
            }
            catch (Exception) { }
            if (!iconFieldsLooked)
            {
                iconFieldsLooked = true;
                try
                {
                    canvasIconMenu = Field<UIPlayerBasedSandBoxMenuCanvas, UIPlayerBasedSandBoxIconMenu>("iconMenu");
                    iconButtonPrefab = Field<UIPlayerBasedSandBoxIconMenu, UIPlayerBasedSandBoxIconMenuButton>("iconButtonPrefab");
                }
                catch (Exception e) { canvasIconMenu = null; Once("icon button fields", "Kit: the Sandbox icon button can't be read on this game version (" + e.Message + "); grid cells are text buttons"); }
            }
            if (sandboxUIPrefab == null || canvasIconMenu == null || iconButtonPrefab == null) return null;
            try
            {
                var pcm = UnitySingleton<PersistentContentManager>.GetRawInstance();
                var mpc = pcm ? pcm.GetModdablePlayerControllerPrefab() : null;
                var ui = mpc ? sandboxUIPrefab(mpc) as UIPlayerBasedSandBoxMenuCanvas : null;
                var menu = ui ? canvasIconMenu(ui) : null;
                iconButton = menu ? iconButtonPrefab(menu) : null;
            }
            catch (Exception e) { Once("icon button", "Kit: reading the Sandbox icon button failed: " + e.Message); }
            return iconButton;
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

        private static Sprite fieldSprite;
        private static int fieldLookedFrame = -1000;

        /// <summary>
        /// The game's on-screen keyboard's text box ("Keyboard_Text", 846x120 on every build from 0.9.6.5 to 1.2: amber, a darker
        /// rounded rim), made nine-sliced (it has no borders of its own) at half size, so its rim and corners stay thin on a
        /// short field. Null when it isn't loaded (looked up again at most every 10 seconds): the field is then a plain fill.
        /// </summary>
        internal static Sprite FieldSprite()
        {
            if (fieldSprite) return fieldSprite;
            if (Time.frameCount - fieldLookedFrame < 600) return null;
            fieldLookedFrame = Time.frameCount;
            try
            {
                Sprite src = null;
                foreach (var sp in Resources.FindObjectsOfTypeAll<Sprite>())
                    if (sp && sp.name == "Keyboard_Text" && sp.texture) { src = sp; break; }
                if (!src) { Once("field sprite", "Kit: the game's text box sprite (Keyboard_Text) isn't loaded; text fields draw as a plain fill"); return null; }
                if (src.packed && (src.packingMode == SpritePackingMode.Tight || src.packingRotation != SpritePackingRotation.None)) return null;
                var r = src.packed ? src.textureRect : src.rect;
                const float border = 26f;   // the rim (14) and its rounded corners, in the sprite's pixels
                if (r.width <= 2f * border || r.height <= 2f * border) return null;
                fieldSprite = Sprite.Create(src.texture, r, new Vector2(0.5f, 0.5f), src.pixelsPerUnit * 2f, 0, SpriteMeshType.FullRect,
                                            new Vector4(border, border, border, border));
                fieldSprite.name = src.name + ButtonCloner.Suffix;
                UnityEngine.Object.DontDestroyOnLoad(fieldSprite);
            }
            catch (Exception e) { Once("field sprite error", "Kit: making the text box sprite failed (" + e.Message + "); text fields draw as a plain fill"); fieldSprite = null; }
            return fieldSprite;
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
