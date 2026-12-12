using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// Game side of the Mods settings tab: a clone of one of the Options canvas's pages and its tab on every
    /// UIOptionsCanvas (rebuilt per scene), the rows of the chosen mod, and the main-menu "Mods" button.
    /// Private and protected game members are reached through HarmonyLib only (release builds compile against
    /// GameLibs, where a direct access compiles and then throws at JIT time).
    /// </summary>
    internal static class OptionsTab
    {
        private const string TabLabel = "Mods", MainMenuLabel = "Mods", ModRowLabel = "Mod:";

        private sealed class TabClone
        {
            internal UIOptionsCanvas Canvas;
            internal UIOptionsPage Page;
            internal Button Tab;
            internal SettingsPage Shown;        // the rows on screen now (for Default)
            internal BaseUnityPlugin ShownOwner;
        }

        private static readonly List<TabClone> clones = new List<TabClone>();
        private static readonly List<KeyValuePair<UIMainMenu, ClonedButton>> mainMenuButtons = new List<KeyValuePair<UIMainMenu, ClonedButton>>();
        private static readonly HashSet<string> logged = new HashSet<string>();
        private static ModdingToolkitPlugin plugin;
        private static int modIndex;
        private static int requestedIndex = -1;
        private static bool rebuildQueued;

        // ---- private game members, resolved once in Install ----
        private static AccessTools.FieldRef<UIOptionsCanvas, UIOptionsPage[]> canvasPages;
        private static AccessTools.FieldRef<UIOptionsCanvas, UIOptionsPage> canvasCurrentPage;
        private static AccessTools.FieldRef<UIOptionsCanvas, Player> canvasActivePlayer;
        private static MethodInfo canvasShowPage;
        private static AccessTools.FieldRef<UIOptionsPage, UIOptionsMenuSettingSelection> pageSelectionPrefab;
        private static AccessTools.FieldRef<UIOptionsPage, UIOptionsMenuSettingSlider> pageSliderPrefab;
        private static AccessTools.FieldRef<UIOptionsPage, Button> pageTabButton;
        private static MethodInfo pageCreateSelection, pageCreateSlider, pageCreateBool;
        private static AccessTools.FieldRef<UIOptionsMenuSettingSlider, TMP_Text> sliderTitle;
        private static AccessTools.FieldRef<UIMainMenu, GameObject[]> mainMenuDestroyOnRelease;

        internal static void Install(ModdingToolkitPlugin owner)
        {
            plugin = owner;
            // Resolve everything first: a game without one of these leaves the feature off with nothing patched.
            canvasPages = Field<UIOptionsCanvas, UIOptionsPage[]>("pages");
            canvasCurrentPage = Field<UIOptionsCanvas, UIOptionsPage>("currentPage");
            canvasActivePlayer = Field<UIOptionsCanvas, Player>("activeLocalplayer");
            canvasShowPage = Method(typeof(UIOptionsCanvas), "ShowPage", typeof(UIOptionsPage));
            pageSelectionPrefab = Field<UIOptionsPage, UIOptionsMenuSettingSelection>("selectionPrefab");
            pageSliderPrefab = Field<UIOptionsPage, UIOptionsMenuSettingSlider>("sliderPrefab");
            pageTabButton = Field<UIOptionsPage, Button>("tabButton");
            pageCreateSelection = Method(typeof(UIOptionsPage), "CreateOption", typeof(string), typeof(string[]), typeof(int), typeof(Action<int>), typeof(bool));
            pageCreateSlider = Method(typeof(UIOptionsPage), "CreateOption", typeof(string), typeof(float), typeof(Action<float>), typeof(float), typeof(float), typeof(Action<float>), typeof(bool));
            pageCreateBool = Method(typeof(UIOptionsPage), "CreateOptionBool", typeof(string), typeof(bool), typeof(Action<bool>), typeof(bool));
            sliderTitle = Field<UIOptionsMenuSettingSlider, TMP_Text>("titleText");
            mainMenuDestroyOnRelease = Field<UIMainMenu, GameObject[]>("destroyOnRelease");

            var canvasAwake = Declared(typeof(UIOptionsCanvas), "Awake");
            var canvasDefaults = Declared(typeof(UIOptionsCanvas), "Defaults");
            var pageDiscard = Declared(typeof(UIOptionsPage), "Discard");
            var mainMenuAwake = Declared(typeof(UIMainMenu), "Awake");
            // The base CreateOptionsPage_Internal is abstract: patch every concrete page's override (EOS adds rows, not types).
            var pageBuilders = new List<MethodInfo>();
            foreach (var t in AccessTools.GetTypesFromAssembly(typeof(UIOptionsPage).Assembly))
            {
                if (t == null || t.IsAbstract || !typeof(UIOptionsPage).IsAssignableFrom(t)) continue;
                var m = AccessTools.DeclaredMethod(t, "CreateOptionsPage_Internal", new[] { typeof(Player) });
                if (m != null && !m.IsAbstract) pageBuilders.Add(m);
            }
            if (pageBuilders.Count == 0) throw new MissingMethodException("no UIOptionsPage subclass overrides CreateOptionsPage_Internal(Player)");

            var harmony = new Harmony(ModdingToolkitPlugin.PluginGuid + ".settings");
            try
            {
                harmony.Patch(canvasAwake, postfix: Hook(nameof(CanvasAwakePostfix)));
                harmony.Patch(canvasDefaults, prefix: Hook(nameof(DefaultsPrefix)));
                harmony.Patch(pageDiscard, postfix: Hook(nameof(DiscardPostfix)));
                foreach (var m in pageBuilders) harmony.Patch(m, prefix: Hook(nameof(CreatePagePrefix)));
                harmony.Patch(mainMenuAwake, postfix: Hook(nameof(MainMenuAwakePostfix)));
            }
            catch
            {
                try { harmony.UnpatchSelf(); } catch { }
                throw;
            }
        }

        // =====================================================================================================
        // The Mods tab
        // =====================================================================================================

        private static void CanvasAwakePostfix(UIOptionsCanvas __instance)
        {
            try
            {
                // A new canvas (one per scene) starts with no edits; one destroyed while showing never got Apply or Discard.
                SettingsFeature.DiscardAll();
                if (SettingsFeature.HasPages) BuildClone(__instance);
            }
            catch (Exception e) { Once("clone", "Could not add the Mods tab to the Options screen: " + e); }
        }

        private static TabClone CloneFor(UIOptionsCanvas canvas)
        {
            clones.RemoveAll(c => !c.Canvas || !c.Page);
            foreach (var c in clones) if (c.Canvas == canvas) return c;
            return null;
        }

        private static TabClone CloneOfPage(UIOptionsPage page)
        {
            if (!page) return null;
            foreach (var c in clones) if (c.Page == page) return c;
            return null;
        }

        /// <summary>Clones a page and its tab into an extra page. Works in Awake (the canvas is already force-hidden) and later.</summary>
        private static TabClone BuildClone(UIOptionsCanvas canvas)
        {
            var have = CloneFor(canvas);
            if (have != null) return have;
            var pages = canvasPages(canvas);
            if (pages == null || pages.Length == 0) throw new InvalidOperationException("the Options canvas has no pages");
            UIOptionsPage src = null;
            foreach (var p in pages) if (Usable(p) && pageSliderPrefab(p)) { src = p; break; }
            if (!src) foreach (var p in pages) if (Usable(p)) { src = p; break; }
            if (!src) throw new InvalidOperationException("no Options page with a row prefab, its own layout root and a tab");

            var staging = new GameObject("ModdingToolkit staging");
            staging.SetActive(false);
            try
            {
                var go = UnityEngine.Object.Instantiate(src.gameObject, staging.transform, false);
                go.name = "Mods page" + ButtonCloner.Suffix;
                var page = go.GetComponent<UIOptionsPage>();
                if (!pageSliderPrefab(page))
                    foreach (var p in pages) if (p && pageSliderPrefab(p)) { pageSliderPrefab(page) = pageSliderPrefab(p); break; }
                // Rows the source held when cloned aren't in the clone's own list; drop the copies.
                var root = page.GetLayoutRoot();
                if (root) foreach (var row in root.GetComponentsInChildren<UIOptionsMenuSettingBase>(true)) if (row) UnityEngine.Object.DestroyImmediate(row.gameObject);
                ButtonCloner.StripLocalizers(go);

                var srcTab = pageTabButton(src);
                bool tabInside = srcTab.transform.IsChildOf(src.transform);
                Button tab;
                if (tabInside) tab = pageTabButton(page);   // remapped by Instantiate
                else
                {
                    var tgo = UnityEngine.Object.Instantiate(srcTab.gameObject, staging.transform, false);
                    tgo.name = "Mods tab" + ButtonCloner.Suffix;
                    ButtonCloner.StripLocalizers(tgo);
                    tab = tgo.GetComponent<Button>();
                    tab.onClick = new Button.ButtonClickedEvent();
                }
                ButtonCloner.SetLabel(tab.gameObject, TabLabel);
                // Without its own tabButton the clone would take over the source page's tab.
                pageTabButton(page) = tab;
                page.onDirty = null;   // the canvas's OnDirty only sets bIsDirty, which nothing reads
                var ownCanvas = canvas;
                page.SetOnTabClicked(p => { if (p) ShowPage(ownCanvas, p); });
                if (!tabInside)
                {
                    var bar = srcTab.transform.parent;
                    int last = -1;
                    foreach (var p in pages)
                    {
                        var t = p ? pageTabButton(p) : null;
                        if (t && t.transform.parent == bar) last = Math.Max(last, t.transform.GetSiblingIndex());
                    }
                    tab.transform.SetParent(bar, false);
                    tab.transform.SetSiblingIndex(last < 0 ? bar.childCount - 1 : last + 1);
                }
                go.transform.SetParent(src.transform.parent, false);
                // Awake read the pages once; appending keeps the original order (ShowPage reorders siblings, so re-reading would not).
                var grown = new UIOptionsPage[pages.Length + 1];
                Array.Copy(pages, grown, pages.Length);
                grown[pages.Length] = page;
                canvasPages(canvas) = grown;
                var rec = new TabClone { Canvas = canvas, Page = page, Tab = tab };
                clones.Add(rec);
                return rec;
            }
            finally { UnityEngine.Object.Destroy(staging); }
        }

        private static bool Usable(UIOptionsPage p)
        {
            if (!p || !pageSelectionPrefab(p) || !pageTabButton(p)) return false;
            var root = p.GetLayoutRoot();
            return root && root.IsChildOf(p.transform);
        }

        private static void ShowPage(UIOptionsCanvas canvas, UIOptionsPage page) => Invoke(canvasShowPage, canvas, page);

        /// <summary>Runs for every page on each Show (and on a rebuild); builds the Mods page's rows instead of the cloned page's.</summary>
        private static bool CreatePagePrefix(UIOptionsPage __instance)
        {
            var rec = CloneOfPage(__instance);
            if (rec == null) return true;
            try { BuildRows(rec); }
            catch (Exception e) { Once("rows", "Building the Mods tab's rows failed: " + e); }
            return false;   // never the source page's rows
        }

        private static void BuildRows(TabClone rec)
        {
            rec.Shown = null; rec.ShownOwner = null;
            var regs = SettingsFeature.ListPages();
            if (regs.Count == 0) return;
            modIndex = Mathf.Clamp(modIndex, 0, regs.Count - 1);
            var titles = new string[regs.Count];
            for (int i = 0; i < regs.Count; i++) titles[i] = regs[i].Title;
            // The Mod: row's onApply is the commit point: the canvas's Apply runs every row's onApply.
            var modRow = CreateSelection(rec.Page, ModRowLabel, titles, modIndex, _ => SettingsFeature.CommitAll());
            if (modRow) modRow.AddOnChangedDelegate(i => OnModRowChanged(rec, i));

            var reg = regs[modIndex];
            var shown = SettingsFeature.BuildPage(reg);
            rec.Shown = shown; rec.ShownOwner = reg.Owner;
            foreach (var row in shown.Rows)
            {
                if (row?.Entry == null) continue;
                try { BuildRow(rec.Page, reg.Owner, row); }
                catch (Exception e) { Once("row " + row.Label, $"[{Callbacks.Name(reg.Owner)}] settings row '{row.Label}' could not be built: {e}"); }
            }
        }

        private static void BuildRow(UIOptionsPage page, BaseUnityPlugin owner, SettingsRow row)
        {
            var entry = row.Entry;
            var current = SettingsFeature.Current(entry);
            switch (row.Kind)
            {
                case SettingsRowKind.Toggle:
                {
                    var r = CreateBool(page, row.Label, current is bool b && b);
                    if (r) r.AddOnChangedDelegate(i => SettingsFeature.SetPending(owner, entry, i == 1));
                    break;
                }
                case SettingsRowKind.Choice:
                {
                    var values = new List<object>(row.Values ?? new List<object>());
                    int index = values.FindIndex(v => Equals(v, current));
                    // A value outside the list (set in the .cfg by hand) is shown first, so Apply doesn't lose it.
                    if (index < 0) { values.Insert(0, current); index = 0; }
                    if (values.Count == 0) return;
                    var labels = new string[values.Count];
                    for (int i = 0; i < values.Count; i++)
                    {
                        var v = values[i];
                        labels[i] = row.Format == null ? SettingsFeature.FormatValue(v)
                            : Callbacks.Guard(owner, $"settings row '{row.Label}' format", () => row.Format(v), SettingsFeature.FormatValue(v));
                    }
                    var r = CreateSelection(page, row.Label, labels, index, null);
                    if (r) r.AddOnChangedDelegate(i => { if (i >= 0 && i < values.Count) SettingsFeature.SetPending(owner, entry, values[i]); });
                    break;
                }
                case SettingsRowKind.Slider:
                {
                    bool whole = entry.SettingType == typeof(int);
                    float min = Math.Min(row.Min, row.Max), max = Math.Max(row.Min, row.Max);
                    float initial;
                    try { initial = Convert.ToSingle(current, CultureInfo.InvariantCulture); } catch { initial = min; }
                    int decimals = whole ? 0 : Decimals(max - min);
                    var r = CreateSlider(page, SliderTitle(row.Label, initial, decimals), initial, min, max);
                    if (!r) break;
                    var title = sliderTitle(r);
                    r.AddOnChangedDelegate(v =>
                    {
                        // ShowPage and Discard replay the initial value: keep it exactly, rounding would make a pending edit.
                        object value = Mathf.Approximately(v, initial) ? current
                            : whole ? (object)Mathf.RoundToInt(v) : (float)Math.Round(v, decimals);
                        SettingsFeature.SetPending(owner, entry, value);
                        if (title) title.SetText(SliderTitle(row.Label, Convert.ToSingle(value, CultureInfo.InvariantCulture), decimals));
                    });
                    break;
                }
            }
        }

        // The game's slider row has no number on it, so the value goes in the title.
        private static string SliderTitle(string label, float value, int decimals) =>
            label + ": " + value.ToString("F" + decimals, CultureInfo.InvariantCulture);

        // About a hundredth of the range: 0-1 gets two decimals, 0-10 one, 0-1000 none.
        private static int Decimals(float range) =>
            range <= 0 ? 2 : Mathf.Clamp(Mathf.CeilToInt(-Mathf.Log10(range / 100f)), 0, 6);

        // ShowPage fires every row's onChanged and Discard resets rows to their initial values, so only a real index
        // change counts, and the rebuild waits a frame (rebuilding inside onChanged would loop; rows made after ShowPage stay hidden).
        private static void OnModRowChanged(TabClone rec, int index)
        {
            if (rebuildQueued) { requestedIndex = index; return; }   // several presses in one frame: the last one wins
            if (index != modIndex) QueueRebuild(rec, index);
        }

        private static void QueueRebuild(TabClone rec, int index)
        {
            requestedIndex = index;
            if (rebuildQueued) return;
            rebuildQueued = true;
            plugin.StartCoroutine(SettingsFeature.NextFrame(() => Rebuild(rec)));
        }

        private static void Rebuild(TabClone rec)
        {
            rebuildQueued = false;
            int index = requestedIndex;
            requestedIndex = -1;
            try
            {
                if (!rec.Page || !rec.Canvas || !rec.Canvas.IsShowing() || canvasCurrentPage(rec.Canvas) != rec.Page) return;
                if (index >= 0) modIndex = index;
                rec.Page.ClearAndCreateOptionsPage(canvasActivePlayer(rec.Canvas));
                ShowPage(rec.Canvas, rec.Page);
            }
            catch (Exception e) { Once("rebuild", "Switching the Mods tab's page failed: " + e); }
        }

        /// <summary>Discard runs each row's discard (its onChanged), but edits held for a mod not on screen have no row; drop them all.</summary>
        private static void DiscardPostfix(UIOptionsPage __instance)
        {
            if (CloneOfPage(__instance) != null) SettingsFeature.DiscardAll();
        }

        /// <summary>
        /// The game's Default asks, then discards (closing the screen) and resets every game option. On the Mods tab it
        /// resets the shown mod's rows instead, as pending edits, like any other edit until Apply.
        /// </summary>
        private static bool DefaultsPrefix(UIOptionsCanvas __instance)
        {
            try
            {
                var rec = CloneFor(__instance);
                if (rec == null || canvasCurrentPage(__instance) != rec.Page) return true;
                SettingsFeature.ResetToDefaults(rec.ShownOwner, rec.Shown);
                QueueRebuild(rec, -1);
                return false;
            }
            catch (Exception e) { Once("defaults", "The Mods tab's Default failed: " + e); return true; }
        }

        // ---- the page's protected row factories, by reflection ----

        private static UIOptionsMenuSettingSelection CreateSelection(UIOptionsPage page, string title, string[] labels, int index, Action<int> onApply) =>
            Invoke(pageCreateSelection, page, title, labels, index, onApply, false) as UIOptionsMenuSettingSelection;

        private static UIOptionsMenuSettingSelection CreateBool(UIOptionsPage page, string title, bool value) =>
            Invoke(pageCreateBool, page, title, value, null, false) as UIOptionsMenuSettingSelection;

        // The game's slider CreateOption checks selectionPrefab, not sliderPrefab; the clone always has one copied in.
        private static UIOptionsMenuSettingSlider CreateSlider(UIOptionsPage page, string title, float value, float min, float max) =>
            pageSliderPrefab(page) ? Invoke(pageCreateSlider, page, title, value, null, min, max, null, false) as UIOptionsMenuSettingSlider : null;

        // =====================================================================================================
        // The main-menu "Mods" button
        // =====================================================================================================

        private static void MainMenuAwakePostfix(UIMainMenu __instance)
        {
            try
            {
                if (!SettingsFeature.HasPages) return;
                mainMenuButtons.RemoveAll(kv => !kv.Key);
                foreach (var kv in mainMenuButtons) if (kv.Key == __instance) return;
                var options = FindOptionsButton(__instance);
                if (!options) { Once("mainmenu", "No Options button on the main menu; the Mods button is off"); return; }
                var mm = __instance;
                var bc = ButtonCloner.Clone(options, MainMenuLabel, () => OnMainMenuModsClicked(mm));
                mainMenuButtons.Add(new KeyValuePair<UIMainMenu, ClonedButton>(__instance, bc));
            }
            catch (Exception e) { Once("mainmenu", "Could not add the Mods button to the main menu: " + e); }
        }

        private static Button FindOptionsButton(UIMainMenu mm)
        {
            // Awake already called Destroy on these (deferred to the end of the frame), so they're still here: skip them.
            var doomed = mainMenuDestroyOnRelease(mm);
            var roots = new List<Transform> { mm.transform };
            var cv = mm.GetComponentInParent<Canvas>();
            if (cv) roots.Add(cv.rootCanvas.transform);
            foreach (var r in roots)
            {
                Button best = null;
                foreach (var b in r.GetComponentsInChildren<Button>(true))
                {
                    if (ButtonCloner.IsClone(b) || !ButtonCloner.HasPersistent(b, "OnOptionsButtonClicked")) continue;
                    if (doomed != null && Array.IndexOf(doomed, b.gameObject) >= 0) continue;
                    if (!best || (b.gameObject.activeInHierarchy && !best.gameObject.activeInHierarchy)) best = b;
                }
                if (best) return best;
            }
            return null;
        }

        private static void OnMainMenuModsClicked(UIMainMenu mm)
        {
            try
            {
                var canvas = UnitySingleton<UIOptionsCanvas>.Instance;   // as the game's own Options button does
                if (!canvas) return;
                var rec = CloneFor(canvas) ?? BuildClone(canvas);
                if (!canvas.IsShowing()) canvas.Show(mm);
                ShowPage(canvas, rec.Page);
            }
            catch (Exception e) { Once("mainmenu click", "The main menu's Mods button failed: " + e); }
        }

        // =====================================================================================================
        // helpers
        // =====================================================================================================

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(AccessTools.Method(typeof(OptionsTab), name));

        private static AccessTools.FieldRef<T, F> Field<T, F>(string name)
        {
            if (AccessTools.DeclaredField(typeof(T), name) == null) throw new MissingFieldException(typeof(T).Name, name);
            return AccessTools.FieldRefAccess<T, F>(name);
        }

        private static MethodInfo Method(Type t, string name, params Type[] args) =>
            AccessTools.Method(t, name, args) ?? throw new MissingMethodException(t.Name, name);

        private static MethodInfo Declared(Type t, string name) =>
            AccessTools.DeclaredMethod(t, name) ?? throw new MissingMethodException(t.Name, name);

        private static object Invoke(MethodInfo m, object target, params object[] args)
        {
            try { return m.Invoke(target, args); }
            catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
        }

        private static void Once(string key, string message)
        {
            if (logged.Add(key)) ModdingToolkitPlugin.LogSource?.LogWarning(message);
        }
    }
}
