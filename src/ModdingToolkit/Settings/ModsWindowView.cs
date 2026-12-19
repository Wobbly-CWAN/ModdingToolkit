using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The Mods window: a copy of the game's Options screen (its frame, title, tabs, scroll views, row prefabs and
    /// Apply/Default/Cancel buttons, with their controller glyphs), stretched to most of the screen. Left: one button
    /// per mod. Right: the chosen mod's rows. Tabs: "This world" (pause menu, local player 1 on the authority) and
    /// "All worlds". Edits are held until Apply. Built once from the Options prefab and kept for the session.
    /// </summary>
    internal sealed partial class ModsWindowView : UICanvas
    {
        private enum TabKind { ThisWorld, AllWorlds }

        private const string TitleText = "Mods", ThisWorldLabel = "This world", AllWorldsLabel = "All worlds";
        private const float TabWidth = 157f;          // the tab art isn't sliced: the game's own size
        private const float ColumnGap = 40f;          // room for the mod list's scrollbar, which sits outside its view
        private const float ValueWidth = 266f;        // a choice row's  < value >  block; sliders get the same width
        private const float FrameLeftBorder = 200f;   // past the mascot's raised hand (x 190), so widening doesn't smear it

        // ---- parts, set by Build ----
        private RectTransform safe, anchor, frame, title, pages, leftCol, rightCol, leftContent, rightContent;
        private ScrollRect leftScroll, rightScroll;
        private Button lb, rb, apply, defaults, cancel;
        private readonly List<Button> tabButtons = new List<Button>();
        private Sprite tabShow, tabHidden, modNormal, modCurrent;
        private GameObject modTemplate;
        private UIOptionsMenuSettingSelection selectionPrefab;
        private UIOptionsMenuSettingSlider sliderPrefab;
        private TMP_Text textStyle;
        private Array glyphs;
        // The Options screen's own layout, read before anything moved: Anchor space, and insets inside Pages.
        private Rect frame0, pages0, title0, apply0, defaults0, cancel0, lb0, rb0;
        private float tabFromTop, tabHeight, insL, insR, insT, insB;
        private Vector2 laidOutFor = new Vector2(-1f, -1f);

        // ---- state while open ----
        private bool open;
        private readonly List<TabKind> tabKinds = new List<TabKind>();
        private int tabIndex;
        private readonly Dictionary<TabKind, int> lastMod = new Dictionary<TabKind, int>();
        private List<SettingsFeature.Entry> entries = new List<SettingsFeature.Entry>();
        private readonly List<Button> modButtons = new List<Button>();
        private readonly List<GameObject> listObjects = new List<GameObject>();
        private readonly List<Selectable> rowSelectables = new List<Selectable>();
        private readonly List<GameObject> rowObjects = new List<GameObject>();
        private int current = -1;
        private SettingsPage shownPage;
        private SettingsFeature.Entry shownEntry;
        private UIElement previous;
        private PlayerController opener;
        private Player activePlayer;
        private readonly object[] oneArg = new object[1];
        private int errors, listPressFrame = -1, closedFrame = -10;

        internal bool IsOpen => open && this && gameObject.activeSelf;

        /// <summary>Closed this frame or the last: the press that closed it (Esc, Start) mustn't open the pause menu too.</summary>
        internal bool JustClosed => Time.frameCount - closedFrame <= 1;

        // =====================================================================================================
        // Build: a copy of the Options prefab, its page behaviours and canvas logic replaced by this class
        // =====================================================================================================

        internal static ModsWindowView Build()
        {
            var prefab = LoadPrefab();
            var staging = new GameObject("ModdingToolkit staging");
            staging.SetActive(false);   // nothing in the copy wakes up (localizers, pages) until it's been rewired
            GameObject go = null;
            try
            {
                go = Instantiate(prefab.gameObject, staging.transform, false);
                go.name = ModsWindow.WindowName;
                var oc = go.GetComponent<UIOptionsCanvas>() ?? throw new InvalidOperationException("the Options prefab has no UIOptionsCanvas");
                var lbB = ModsWindow.CanvasLB[oc];
                var rbB = ModsWindow.CanvasRB[oc];
                var glyphArr = ModsWindow.CanvasGlyphs != null ? ModsWindow.CanvasGlyphs.GetValue(oc) as Array : null;

                // The page whose prefabs, tab sprites and scroll view are used.
                var allPages = go.GetComponentsInChildren<UIOptionsPage>(true);
                UIOptionsPage src = null;
                foreach (var p in allPages) if (Usable(p) && ModsWindow.PageSliderPrefab[p]) { src = p; break; }
                if (!src) throw new InvalidOperationException("no Options page with both row prefabs, a layout root and a tab");
                var selPrefab = ModsWindow.PageSelectionPrefab[src];
                var sliPrefab = ModsWindow.PageSliderPrefab[src];
                // The row prefabs are assets only this class's fields hold once the copied page is gone (GameAssets.Keep).
                GameAssets.Keep(selPrefab); GameAssets.Keep(sliPrefab);
                var srcTab = ModsWindow.PageTabButton[src];
                var show = ModsWindow.PageTabShow[src];
                var hidden = ModsWindow.PageTabHidden[src];
                var srcPage = (RectTransform)src.transform;
                var pagesRT = srcPage.parent as RectTransform;
                var barRT = srcTab.transform.parent as RectTransform;
                if (!pagesRT || !barRT || barRT.parent != pagesRT) throw new InvalidOperationException("the Options tabs aren't beside the pages");

                Button applyB = null, defaultsB = null, cancelB = null;
                foreach (var b in go.GetComponentsInChildren<Button>(true))
                {
                    if (ButtonCloner.HasPersistent(b, "Apply")) applyB = b;
                    else if (ButtonCloner.HasPersistent(b, "Defaults")) defaultsB = b;
                    else if (ButtonCloner.HasPersistent(b, "Discard")) cancelB = b;
                }
                if (!applyB || !defaultsB || !cancelB) throw new InvalidOperationException("the Options screen has no Apply, Defaults and Cancel buttons");

                Image frameImg = null;
                foreach (var img in go.GetComponentsInChildren<Image>(true))
                    if (img.sprite && img.sprite.name == "options_background") { frameImg = img; break; }
                if (!frameImg) throw new InvalidOperationException("the Options frame (options_background) was not found");
                var frameRT = frameImg.rectTransform;
                var anchorRT = frameRT.parent as RectTransform;
                var titleTr = frameRT.Find("Title");
                var titleT = titleTr ? titleTr.GetComponent<TMP_Text>() : frameRT.GetComponentInChildren<TMP_Text>(true);
                if (!titleT || !anchorRT) throw new InvalidOperationException("the Options title was not found");
                var safeC = go.GetComponentInChildren<UISafeAreaRectTransform>(true);
                var safeRT = safeC ? (RectTransform)safeC.transform : (RectTransform)go.transform;
                if (!anchorRT.IsChildOf(safeRT) || !pagesRT.IsChildOf(anchorRT)) throw new InvalidOperationException("unexpected Options layout");

                // Read the game's layout before moving anything.
                var v0 = new Captured
                {
                    Frame = InAncestor(frameRT, anchorRT), Pages = InAncestor(pagesRT, anchorRT), Title = InAncestor((RectTransform)titleT.transform, anchorRT),
                    Apply = InAncestor((RectTransform)applyB.transform, anchorRT), Defaults = InAncestor((RectTransform)defaultsB.transform, anchorRT),
                    Cancel = InAncestor((RectTransform)cancelB.transform, anchorRT),
                    LB = lbB ? InAncestor((RectTransform)lbB.transform, anchorRT) : default(Rect), RB = rbB ? InAncestor((RectTransform)rbB.transform, anchorRT) : default(Rect),
                };
                var pr = pagesRT.rect;
                var bar = InParent(barRT);
                var pg = InParent(srcPage);

                // Everything placed by Layout hangs directly off the Anchor.
                foreach (var rt in new[] { pagesRT, (RectTransform)applyB.transform, (RectTransform)defaultsB.transform, (RectTransform)cancelB.transform,
                                           lbB ? (RectTransform)lbB.transform : null, rbB ? (RectTransform)rbB.transform : null })
                    if (rt && rt.parent != anchorRT) rt.SetParent(anchorRT, false);
                var titleRT = (RectTransform)titleT.transform;
                titleRT.SetParent(anchorRT, false);
                titleRT.SetSiblingIndex(frameRT.GetSiblingIndex() + 1);
                ButtonCloner.StripLocalizers(titleT.gameObject);
                titleT.text = TitleText;
                frameImg.sprite = Rebordered(frameImg.sprite, FrameLeftBorder);

                // Two columns from the page: its strip background and scroll view, stretched; the page logic goes.
                var rightGO = srcPage.gameObject;
                foreach (var p in allPages) if (p && p != src) DestroyImmediate(p.gameObject);
                var leftGO = Instantiate(rightGO, pagesRT, false);
                foreach (var p in leftGO.GetComponents<UIOptionsPage>()) DestroyImmediate(p);
                DestroyImmediate(src);
                leftGO.name = "Mod list";
                rightGO.name = "Mod settings";
                var leftRT = (RectTransform)leftGO.transform;
                var rightRT = (RectTransform)rightGO.transform;
                foreach (var col in new[] { leftRT, rightRT })
                {
                    var kids = new List<RectTransform>();
                    foreach (Transform c in col) if (c is RectTransform crt) kids.Add(crt);
                    foreach (var c in kids) StretchKeep(c, col);
                    col.anchorMin = new Vector2(0f, 0f);
                    col.anchorMax = new Vector2(col == leftRT ? 0f : 1f, 1f);
                    col.pivot = new Vector2(0f, 0.5f);
                }
                var lScroll = leftGO.GetComponentInChildren<ScrollRect>(true);
                var rScroll = rightGO.GetComponentInChildren<ScrollRect>(true);
                if (!lScroll || !lScroll.content || !rScroll || !rScroll.content) throw new InvalidOperationException("the Options page has no scroll view");
                while (lScroll.content.childCount > 0) DestroyImmediate(lScroll.content.GetChild(0).gameObject);
                while (rScroll.content.childCount > 0) DestroyImmediate(rScroll.content.GetChild(0).gameObject);
                var lv = lScroll.content.GetComponent<VerticalLayoutGroup>();
                if (lv) lv.padding = new RectOffset(10, 10, 8, 8);
                var rv = rScroll.content.GetComponent<VerticalLayoutGroup>();
                if (rv) rv.padding = new RectOffset(14, 14, 8, 8);

                // Two tabs at the game's size, centred, at the top of the pages.
                var tabs = new List<Button>();
                foreach (Transform t in barRT) { var b = t.GetComponent<Button>(); if (b) tabs.Add(b); }
                if (tabs.Count < 2) throw new InvalidOperationException("the Options screen has fewer than two tabs");
                for (int i = 2; i < tabs.Count; i++) DestroyImmediate(tabs[i].gameObject);
                tabs.RemoveRange(2, tabs.Count - 2);
                for (int i = 0; i < tabs.Count; i++)
                {
                    var b = tabs[i];
                    b.name = "Tab " + (i + 1);
                    ButtonCloner.StripLocalizers(b.gameObject);
                    b.onClick = new Button.ButtonClickedEvent();
                    b.navigation = new Navigation { mode = Navigation.Mode.None };
                    b.gameObject.SetActive(true);
                    var trt = (RectTransform)b.transform;
                    trt.sizeDelta = new Vector2(TabWidth, trt.sizeDelta.y);
                }
                var hl = barRT.GetComponent<HorizontalLayoutGroup>();
                if (hl) { hl.childControlWidth = false; hl.childForceExpandWidth = false; hl.childAlignment = TextAnchor.UpperCenter; hl.spacing = 6f; }
                barRT.anchorMin = new Vector2(0f, 1f);
                barRT.anchorMax = new Vector2(1f, 1f);
                barRT.pivot = new Vector2(0.5f, 0.5f);
                barRT.sizeDelta = new Vector2(0f, bar.height);
                barRT.anchoredPosition = new Vector2(0f, bar.center.y - pr.yMax);

                // The mod buttons: the Apply button's sliced art, without its controller glyph.
                var holder = new GameObject("Templates");
                holder.SetActive(false);
                holder.transform.SetParent(go.transform, false);
                var tmpl = Instantiate(applyB.gameObject, holder.transform, false);
                tmpl.name = "Mod button";
                ButtonCloner.StripLocalizers(tmpl);
                foreach (var anim in tmpl.GetComponentsInChildren<Animation>(true)) if (anim && anim.gameObject != tmpl) DestroyImmediate(anim.gameObject);
                var tb = tmpl.GetComponent<Button>();
                tb.onClick = new Button.ButtonClickedEvent();
                var timg = tb.image;
                var normal = timg ? timg.sprite : null;
                var pressed = tb.spriteState.pressedSprite;

                foreach (var b in new[] { applyB, defaultsB, cancelB }) b.onClick = new Button.ButtonClickedEvent();
                foreach (var b in new[] { lbB, rbB })
                    if (b) { b.onClick = new Button.ButtonClickedEvent(); b.navigation = new Navigation { mode = Navigation.Mode.None }; }

                DestroyImmediate(oc);
                // Above the pause menu (1000), which is hidden while this shows, and the player HUDs.
                var rootCanvas = go.GetComponent<Canvas>();
                if (rootCanvas) { rootCanvas.overrideSorting = true; rootCanvas.sortingOrder = 1001; }
                var v = go.AddComponent<ModsWindowView>();
                go.AddComponent<ModsWindowGuard>().View = v;
                v.safe = safeRT; v.anchor = anchorRT; v.frame = frameRT; v.title = titleRT; v.pages = pagesRT;
                v.leftCol = leftRT; v.rightCol = rightRT; v.leftScroll = lScroll; v.rightScroll = rScroll;
                v.leftContent = lScroll.content; v.rightContent = rScroll.content;
                v.lb = lbB; v.rb = rbB; v.apply = applyB; v.defaults = defaultsB; v.cancel = cancelB;
                v.tabButtons.AddRange(tabs);
                v.tabShow = GameAssets.Keep(show); v.tabHidden = GameAssets.Keep(hidden);
                v.modNormal = GameAssets.Keep(normal); v.modCurrent = GameAssets.Keep(pressed ? pressed : normal);
                v.modTemplate = tmpl;
                v.selectionPrefab = selPrefab; v.sliderPrefab = sliPrefab;
                v.textStyle = ModsWindow.SelectionTitle[selPrefab];
                v.glyphs = glyphArr;
                v.frame0 = v0.Frame; v.pages0 = v0.Pages; v.title0 = v0.Title; v.apply0 = v0.Apply; v.defaults0 = v0.Defaults; v.cancel0 = v0.Cancel; v.lb0 = v0.LB; v.rb0 = v0.RB;
                v.tabFromTop = pr.yMax - bar.center.y; v.tabHeight = bar.height;
                v.insL = pg.xMin - pr.xMin; v.insR = pr.xMax - pg.xMax; v.insB = pg.yMin - pr.yMin; v.insT = pr.yMax - pg.yMax;
                v.Wire();

                go.SetActive(false);
                go.transform.SetParent(null, false);
                DontDestroyOnLoad(go);
                return v;
            }
            catch
            {
                if (go) Destroy(go);
                throw;
            }
            finally { Destroy(staging); }
        }

        private struct Captured { internal Rect Frame, Pages, Title, Apply, Defaults, Cancel, LB, RB; }

        private static UIOptionsCanvas LoadPrefab()
        {
            string path = null;
            try { path = GameCalls.ResourcesPath(typeof(UIOptionsCanvas)); }
            catch { }
            if (string.IsNullOrEmpty(path)) path = "Prefabs/UI/Options-Canvas";
            var prefab = Resources.Load<UIOptionsCanvas>(path);
            if (!prefab) throw new InvalidOperationException("the game's Options screen was not found at Resources/" + path);
            return prefab;
        }

        private static bool Usable(UIOptionsPage p)
        {
            if (!p || !ModsWindow.PageSelectionPrefab[p] || !ModsWindow.PageTabButton[p]) return false;
            var root = ModsWindow.PageLayoutRoot[p];
            return root && root.IsChildOf(p.transform);
        }

        /// <summary>The frame sprite with a wider fixed left border, so the mascot's hand stays out of the stretched middle.</summary>
        private static Sprite Rebordered(Sprite s, float left)
        {
            try
            {
                if (!s || s.border.x >= left) return s;
                if (s.packed && (s.packingMode == SpritePackingMode.Tight || s.packingRotation != SpritePackingRotation.None || s.textureRect.size != s.rect.size)) return s;
                var r = s.packed ? s.textureRect : s.rect;
                var b = s.border;
                if (left + b.z >= r.width) return s;
                b.x = left;
                var made = Sprite.Create(s.texture, r, new Vector2(s.pivot.x / s.rect.width, s.pivot.y / s.rect.height), s.pixelsPerUnit, 0, SpriteMeshType.FullRect, b);
                made.name = s.name + ButtonCloner.Suffix;
                return made;
            }
            catch { return s; }
        }

        private void Wire()
        {
            apply.onClick.AddListener(GameDelegate.Ui(OnApply));
            defaults.onClick.AddListener(GameDelegate.Ui(OnDefault));
            cancel.onClick.AddListener(GameDelegate.Ui(OnCancel));
            if (lb) lb.onClick.AddListener(GameDelegate.Ui(() => StepTab(-1)));
            if (rb) rb.onClick.AddListener(GameDelegate.Ui(() => StepTab(1)));
            for (int i = 0; i < tabButtons.Count; i++)
            {
                int k = i;
                tabButtons[i].onClick.AddListener(GameDelegate.Ui(() => ShowTab(k)));
            }
        }

        // =====================================================================================================
        // Open and close
        // =====================================================================================================

        /// <param name="prev">The screen to hide now and show again on close (the main menu), or null (back to the game).</param>
        /// <param name="pc">The player who opened it from the pause menu, or null.</param>
        /// <param name="world">Show the "This world" tab (first).</param>
        internal void Open(UIElement prev, PlayerController pc, bool world)
        {
            if (IsOpen) return;
            SettingsFeature.DiscardAll();
            previous = prev; opener = pc;
            tabKinds.Clear();
            if (world) tabKinds.Add(TabKind.ThisWorld);
            tabKinds.Add(TabKind.AllWorlds);
            lastMod.Clear();
            try { activePlayer = GetLastActivePlayer(); } catch { activePlayer = null; }
            if (prev) prev.Hide();
            open = true;
            SettingsFeature.WindowShowing = true;
            Show();
            PauseInput();
            AddLBPressedCallback(GameDelegate.Keep<GameAction>((Action)OnLBPressed));
            AddRBPressedCallback(GameDelegate.Keep<GameAction>((Action)OnRBPressed));
            laidOutFor = new Vector2(-1f, -1f);
            Layout();
            ShowTab(0);
        }

        /// <summary>Cancel's close: drops every held edit.</summary>
        internal void CloseDiscarding()
        {
            SettingsFeature.DiscardAll();
            Close();
        }

        private void Close()
        {
            if (!open) return;
            open = false;
            closedFrame = Time.frameCount;
            SettingsFeature.DiscardAll();
            HideDialog();
            ClearRows();
            ClearList();
            try { RemoveLBPressedCallback(GameDelegate.Keep<GameAction>((Action)OnLBPressed)); RemoveRBPressedCallback(GameDelegate.Keep<GameAction>((Action)OnRBPressed)); } catch { }
            Hide();
            ResumeInput();
            SettingsFeature.WindowShowing = false;
            var prev = previous;
            previous = null; opener = null; activePlayer = null;
            if (prev) prev.Show();
        }

        /// <summary>The pause button while open: the player who opened it (or anyone, from the main menu) closes it, as Cancel.</summary>
        internal void PausePressed(PlayerController pc)
        {
            if (dlgOpen) { CancelDialog(); return; }   // the confirm dialog first: Esc or Start is its Cancel
            if (Time.frameCount == dlgClosedFrame) return;
            if (!opener || !pc || opener == pc) CloseDiscarding();
        }

        /// <summary>Hidden by something else, or the object going away: give input back and drop the edits.</summary>
        internal void OnHiddenElsewhere()
        {
            if (!open) return;
            open = false;
            closedFrame = Time.frameCount;
            SettingsFeature.DiscardAll();
            HideDialog();
            SettingsFeature.WindowShowing = false;
            try { RemoveLBPressedCallback(GameDelegate.Keep<GameAction>((Action)OnLBPressed)); RemoveRBPressedCallback(GameDelegate.Keep<GameAction>((Action)OnRBPressed)); } catch { }
            try { ResumeInput(); } catch { }
            previous = null; opener = null;
        }

        private void OnApply()
        {
            if (DialogBusy) return;
            var asks = SettingsFeature.PendingConfirmations();
            if (asks.Count > 0) { ShowConfirm(asks); return; }
            SettingsFeature.CommitAll();
            Close();
        }

        /// <summary>Cancel. With a controller on a row, B goes back to the mod list first.</summary>
        private void OnCancel()
        {
            if (DialogBusy) return;
            var sel = GetSelected();
            if (sel && UsingPad() && sel.transform.IsChildOf(rightContent) && current >= 0 && current < modButtons.Count && modButtons[current])
            {
                SetSelected(modButtons[current].gameObject);
                return;
            }
            CloseDiscarding();
        }

        private void OnDefault()
        {
            if (DialogBusy) return;
            if (shownEntry == null) return;
            SettingsFeature.ResetToDefaults(shownEntry.Owner, shownPage, shownEntry.Activation);
            int selIndex = -1;
            var sel = GetSelected();
            if (sel) for (int i = 0; i < rowSelectables.Count; i++) if (rowSelectables[i] && rowSelectables[i].gameObject == sel) { selIndex = i; break; }
            BuildRows();
            if (selIndex >= 0 && rowSelectables.Count > 0 && UsingPad()) Select(rowSelectables[Mathf.Clamp(selIndex, 0, rowSelectables.Count - 1)]);
        }

        // =====================================================================================================
        // Tabs and the mod list
        // =====================================================================================================

        private void OnLBPressed() => StepTab(-1);
        private void OnRBPressed() => StepTab(1);

        /// <summary>LB/RB: press the neighbouring tab (its button sound plays, as on the game's Options).</summary>
        private void StepTab(int dir)
        {
            if (!IsOpen || tabKinds.Count < 2 || DialogBusy) return;
            int n = tabKinds.Count;
            int target = ((tabIndex + dir) % n + n) % n;
            if (target == tabIndex || target >= tabButtons.Count) return;
            ExecuteEvents.Execute(tabButtons[target].gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }

        private void ShowTab(int index)
        {
            if (!IsOpen || tabKinds.Count == 0) return;
            int n = tabKinds.Count;
            tabIndex = (index % n + n) % n;
            var kind = tabKinds[tabIndex];
            entries = kind == TabKind.ThisWorld ? SettingsFeature.ThisWorldEntries() : SettingsFeature.AllWorldsEntries();
            RefreshTabs();
            BuildList(kind);
            current = -1;
            ShowMod(lastMod.TryGetValue(kind, out var m) ? m : 0);
            if (leftScroll) leftScroll.verticalNormalizedPosition = 1f;
            Selectable first = current >= 0 && current < modButtons.Count ? modButtons[current] : (Selectable)cancel;
            SetFirstSelected(first ? first.gameObject : null, false);
            if (UsingPad()) Select(first);
        }

        private void RefreshTabs()
        {
            for (int i = 0; i < tabButtons.Count; i++)
            {
                var b = tabButtons[i];
                if (!b) continue;
                bool used = i < tabKinds.Count;
                if (b.gameObject.activeSelf != used) b.gameObject.SetActive(used);
                if (!used) continue;
                SetText(b.gameObject, tabKinds[i] == TabKind.ThisWorld ? ThisWorldLabel : AllWorldsLabel);
                bool isCurrent = i == tabIndex;
                b.interactable = !isCurrent;
                var img = b.image;
                var sprite = isCurrent ? tabShow : tabHidden;
                if (img && sprite) img.sprite = sprite;
            }
        }

        [HideFromIl2Cpp]
        private void BuildList(TabKind kind)
        {
            ClearList();
            for (int i = 0; i < entries.Count; i++)
            {
                var go = Instantiate(modTemplate, leftContent, false);
                go.name = "Mod: " + entries[i].Title;
                SetText(go, GameFont.Clean(entries[i].Title));
                var b = go.GetComponent<Button>();
                int k = i;
                b.onClick.AddListener(GameDelegate.Ui(() => OnModPressed(k)));
                var hook = go.AddComponent<ModButtonHook>();
                hook.View = this;
                hook.Index = k;
                modButtons.Add(b);
                listObjects.Add(go);
            }
            if (entries.Count == 0)
                listObjects.Add(MakeText(leftContent, kind == TabKind.ThisWorld ? "No mod has settings for this world." : "No mod has settings."));
            if (kind == TabKind.ThisWorld)
            {
                var hint = MenuFeature.Hint(opener);
                if (!string.IsNullOrEmpty(hint)) listObjects.Add(MakeText(leftContent, GameFont.Clean(hint)));
            }
        }

        /// <summary>A mod button got the focus (controller up/down, or a click): show its rows.</summary>
        internal void OnModFocused(int index)
        {
            if (IsOpen && index != current) ShowMod(index);
        }

        /// <summary>A press on a mod button (A, or a click): show its rows; with a controller, go to them.</summary>
        private void OnModPressed(int index)
        {
            if (!IsOpen) return;
            listPressFrame = Time.frameCount;   // the A that picked the mod isn't also Apply, whichever runs first this frame
            if (index != current) ShowMod(index);
            if (UsingPad()) EnterRows();
        }

        /// <summary>
        /// Right on a mod button (from <see cref="ModButtonHook"/>), or A: the cursor goes to the first row. Not an explicit
        /// right link: the player's event system sends the move on to the newly selected object, which would change the row's value.
        /// </summary>
        internal void EnterRows()
        {
            if (!IsOpen) return;
            foreach (var s in rowSelectables) if (s && s.interactable && s.gameObject.activeInHierarchy) { Select(s); return; }
        }

        private void ShowMod(int index)
        {
            if (entries.Count == 0)
            {
                current = -1;
                ClearRows();
                Relink();
                return;
            }
            current = Mathf.Clamp(index, 0, entries.Count - 1);
            lastMod[tabKinds[tabIndex]] = current;
            for (int i = 0; i < modButtons.Count; i++)
            {
                var img = modButtons[i] ? modButtons[i].image : null;
                var sprite = i == current ? modCurrent : modNormal;
                if (img && sprite) img.sprite = sprite;   // the shown mod's button stays pressed in
            }
            BuildRows();
        }

        // =====================================================================================================
        // Rows
        // =====================================================================================================

        private void BuildRows()
        {
            ClearRows();
            if (current < 0 || current >= entries.Count) { Relink(); return; }
            var e = entries[current];
            shownEntry = e;
            shownPage = SettingsFeature.BuildPage(e);
            foreach (var row in shownPage.Rows)
            {
                if (row == null || (row.Kind != SettingsRowKind.Header && row.Kind != SettingsRowKind.Note && row.Entry == null && row.World == null)) continue;
                try
                {
                    if (row.Kind == SettingsRowKind.Header) { rowObjects.Add(MakeHeader(GameFont.Clean(row.Label ?? ""))); continue; }
                    if (row.Kind == SettingsRowKind.Note) { rowObjects.Add(MakeNote(GameFont.Clean(row.Label ?? ""))); continue; }
                    var s = BuildRow(e.Owner, row);
                    if (s) rowSelectables.Add(s);
                }
                catch (Exception ex) { ModsWindow.Once("row " + row.Label, $"[{Callbacks.Name(e.Owner)}] settings row '{row.Label}' could not be built: {ex}"); }
            }
            if (rowSelectables.Count == 0 && rowObjects.Count == 0) rowObjects.Add(MakeText(rightContent, "Nothing to set here."));
            Relink();
            if (rightScroll) rightScroll.verticalNormalizedPosition = 1f;
        }

        [HideFromIl2Cpp]
        private Selectable BuildRow(PluginBase owner, SettingsRow row)
        {
            var value = SettingsFeature.Current(row);
            bool editable = row.World == null || row.World.File.CanEdit;
            string label = GameFont.Clean(row.Label ?? "");
            var type = row.Entry != null ? row.Entry.SettingType : row.World.ValueType;
            UIOptionsMenuSettingBase made = null;
            switch (row.Kind)
            {
                case SettingsRowKind.Toggle:
                {
                    var r = NewSelection(label, OnOff(), value is bool b && b ? 1 : 0);
                    r.AddOnChangedDelegate(GameDelegate.Of<GameActionInt>((Action<int>)(i => SettingsFeature.SetPending(owner, row, i == 1))));
                    made = r;
                    break;
                }
                case SettingsRowKind.Choice:
                {
                    var values = new List<object>(row.Values ?? new List<object>());
                    int index = values.FindIndex(x => Equals(x, value));
                    // A value outside the list (set in the .cfg by hand) is shown first, so Apply doesn't lose it.
                    if (index < 0) { values.Insert(0, value); index = 0; }
                    var labels = new string[values.Count];
                    for (int i = 0; i < values.Count; i++)
                    {
                        var x = values[i];
                        var text = row.Format == null ? SettingsFeature.FormatValue(x)
                            : Callbacks.Guard(owner, $"settings row '{row.Label}' format", () => row.Format(x), SettingsFeature.FormatValue(x));
                        labels[i] = GameFont.Clean(text);
                    }
                    var r = NewSelection(label, labels, index);
                    r.AddOnChangedDelegate(GameDelegate.Of<GameActionInt>((Action<int>)(i => { if (i >= 0 && i < values.Count) SettingsFeature.SetPending(owner, row, values[i]); })));
                    made = r;
                    break;
                }
                case SettingsRowKind.Slider:
                {
                    if (!sliderPrefab) return null;
                    bool whole = type == typeof(int);
                    float min = Math.Min(row.Min, row.Max), max = Math.Max(row.Min, row.Max);
                    float initial;
                    try { initial = Convert.ToSingle(value, CultureInfo.InvariantCulture); } catch { initial = min; }
                    int decimals = whole ? 0 : Decimals(max - min);
                    var r = Instantiate(sliderPrefab, rightContent, false);
                    rowObjects.Add(r.gameObject);
                    r.Initalize(SliderText(label, initial, decimals), initial, null, null, min, max, false);
                    var t = ModsWindow.SliderTitle[r];
                    Widen(t, r.gameObject, true);
                    r.AddOnChangedDelegate(GameDelegate.Of<GameActionFloat>((Action<float>)(v =>
                    {
                        // An untouched value is kept exactly; rounding it would make an edit out of nothing.
                        object next = Mathf.Approximately(v, initial) ? value
                            : whole ? (object)Mathf.RoundToInt(v) : (float)Math.Round(v, decimals);
                        SettingsFeature.SetPending(owner, row, next);
                        if (t) t.SetText(SliderText(label, Convert.ToSingle(next, CultureInfo.InvariantCulture), decimals));
                    })));
                    made = r;
                    break;
                }
            }
            if (!made) return null;
            made.gameObject.name = "Row: " + row.Label;
            if (!editable) made.interactable = false;
            return made;
        }

        [HideFromIl2Cpp]
        private UIOptionsMenuSettingSelection NewSelection(string label, string[] labels, int index)
        {
            if (!selectionPrefab) throw new InvalidOperationException("the selection row template is gone (" + (selectionPrefab is null ? "never set" : "destroyed or unloaded") + ")");
            var r = Instantiate(selectionPrefab, rightContent, false);
            rowObjects.Add(r.gameObject);
            r.Initalize(label, labels, index, null, null, false);
            Widen(ModsWindow.SelectionTitle[r], r.gameObject, false);
            return r;
        }

        /// <summary>
        /// The game's rows are a 250-wide title and a 266-wide value, left-aligned. Here the title takes the rest of
        /// the pane (left-aligned text), so labels have room and the values line up on the right.
        /// </summary>
        private static void Widen(TMP_Text titleText, GameObject row, bool slider)
        {
            if (titleText)
            {
                var le = titleText.GetComponent<LayoutElement>();
                if (le) le.flexibleWidth = 1f;
                var fit = titleText.GetComponent<ContentSizeFitter>();
                if (fit) fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                titleText.horizontalAlignment = HorizontalAlignmentOptions.Left;
            }
            var hl = row.GetComponent<HorizontalLayoutGroup>();
            if (hl) { hl.childForceExpandWidth = false; hl.spacing = Mathf.Max(hl.spacing, 12f); }
            if (!slider) return;
            var s = row.GetComponentInChildren<Slider>(true);
            var sle = s ? s.GetComponent<LayoutElement>() : null;
            if (sle) { sle.preferredWidth = ValueWidth; sle.minWidth = Mathf.Min(sle.minWidth, ValueWidth); }
        }

        // The game's slider row has no number on it, so the value goes in the title.
        private static string SliderText(string label, float value, int decimals) =>
            label + ": " + value.ToString("F" + decimals, CultureInfo.InvariantCulture);

        // About a hundredth of the range: 0-1 gets two decimals, 0-10 one, 0-1000 none.
        private static int Decimals(float range) =>
            range <= 0 ? 2 : Mathf.Clamp(Mathf.CeilToInt(-Mathf.Log10(range / 100f)), 0, 6);

        /// <summary>The game's own "Off"/"On" (localized, as on its Options rows), else English.</summary>
        private static string[] OnOff()
        {
            string off = "Off", on = "On";
            try
            {
                var db = LocalizationSettings.StringDatabase;
                var a = db.GetLocalizedString("Settings", "UI_Graphics_Off", null, FallbackBehavior.UseProjectSettings);
                var b = db.GetLocalizedString("Settings", "UI_Graphics_On", null, FallbackBehavior.UseProjectSettings);
                if (!string.IsNullOrEmpty(a)) off = a;
                if (!string.IsNullOrEmpty(b)) on = b;
            }
            catch { }
            return new[] { off, on };
        }

        /// <summary>A plain line of text in a column (messages, the mods-menu hint), in the rows' font. Not selectable.</summary>
        private GameObject MakeText(RectTransform parent, string text)
        {
            var go = GameTypes.NewObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            if (textStyle) { t.font = textStyle.font; t.fontSharedMaterial = textStyle.fontSharedMaterial; }
            t.fontSize = 26f;
            t.enableAutoSizing = false;
            t.color = new Color32(0x16, 0x16, 0x16, 0xFF);
            t.alignment = TextAlignmentOptions.Center;
            t.enableWordWrapping = true;
            t.raycastTarget = false;
            t.text = text;
            var fit = go.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return go;
        }

        /// <summary>A wrapping paragraph in the rows' font and colour, a little smaller than a row, left-aligned. Not a Selectable.</summary>
        private GameObject MakeNote(string text)
        {
            var go = MakeText(rightContent, text);
            go.name = "Note";
            var t = go.GetComponent<TextMeshProUGUI>();
            t.fontSize = textStyle ? Mathf.Clamp(textStyle.fontSize * 0.8f, 20f, 26f) : 22f;
            if (textStyle) t.color = textStyle.color;
            t.alignment = TextAlignmentOptions.TopLeft;
            t.margin = new Vector4(4f, 6f, 4f, 6f);
            return go;
        }

        /// <summary>
        /// A section heading in a column: the rows' font and colour, bold and larger, left-aligned, with a thin rule under it and
        /// room above. Not a Selectable, so the controller cursor (Relink only knows <c>rowSelectables</c>) never lands on it.
        /// </summary>
        private GameObject MakeHeader(string text)
        {
            float size = textStyle ? Mathf.Clamp(textStyle.fontSize * 1.2f, 30f, 40f) : 34f;
            float height = size + 30f;
            var go = GameTypes.NewObject("Header: " + text, typeof(RectTransform));
            go.transform.SetParent(rightContent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            if (textStyle) { t.font = textStyle.font; t.fontSharedMaterial = textStyle.fontSharedMaterial; }
            t.fontSize = size;
            t.fontStyle = FontStyles.Bold;
            t.enableAutoSizing = false;
            t.color = textStyle ? textStyle.color : new Color32(0x16, 0x16, 0x16, 0xFF);
            t.alignment = TextAlignmentOptions.BottomLeft;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.margin = new Vector4(4f, 0f, 4f, 6f);
            t.raycastTarget = false;
            t.text = text;
            var le = go.AddComponent<LayoutElement>();
            le.minHeight = height; le.preferredHeight = height; le.flexibleWidth = 1f;
            var rule = GameTypes.NewObject("Rule", typeof(RectTransform));
            rule.transform.SetParent(go.transform, false);
            var img = rule.AddComponent<Image>();
            img.raycastTarget = false;
            var c = t.color; c.a = 0.45f; img.color = c;
            var rrt = (RectTransform)rule.transform;
            rrt.anchorMin = new Vector2(0f, 0f); rrt.anchorMax = new Vector2(1f, 0f);
            rrt.pivot = new Vector2(0.5f, 0f);
            rrt.offsetMin = new Vector2(4f, 0f); rrt.offsetMax = new Vector2(-4f, 3f);
            return go;
        }

        private void ClearRows()
        {
            foreach (var go in rowObjects) Drop(go);
            rowObjects.Clear();
            rowSelectables.Clear();
            shownPage = null;
            shownEntry = null;
        }

        private void ClearList()
        {
            foreach (var go in listObjects) Drop(go);
            listObjects.Clear();
            modButtons.Clear();
        }

        // Out of the layout now, destroyed at the end of the frame (a button's own click may be running).
        private static void Drop(GameObject go)
        {
            if (!go) return;
            go.SetActive(false);
            Destroy(go);
        }

        // =====================================================================================================
        // Controller navigation: up/down within a column, right (or A) from the list into the rows (left/right on a
        // row change its value, B goes back to the list), down from either column to the bottom buttons.
        // =====================================================================================================

        private void Relink()
        {
            var rows = new List<Selectable>();
            foreach (var s in rowSelectables) if (s && s.interactable) rows.Add(s);
            var bottom = new List<Selectable>();
            foreach (var b in new Selectable[] { apply, defaults, cancel }) if (b && b.gameObject.activeSelf) bottom.Add(b);
            var lastRow = rows.Count > 0 ? rows[rows.Count - 1] : null;
            var firstBottom = bottom.Count > 0 ? bottom[0] : null;
            int n = modButtons.Count;
            for (int i = 0; i < n; i++)
                Link(modButtons[i], i > 0 ? modButtons[i - 1] : null, i < n - 1 ? modButtons[i + 1] : firstBottom, null, null);
            for (int i = 0; i < rows.Count; i++)
                Link(rows[i], i > 0 ? rows[i - 1] : null, i < rows.Count - 1 ? rows[i + 1] : firstBottom, null, null);
            Selectable up = lastRow ? lastRow : (current >= 0 && current < n ? modButtons[current] : null);
            for (int i = 0; i < bottom.Count; i++)
                Link(bottom[i], up, null, i > 0 ? bottom[i - 1] : null, i < bottom.Count - 1 ? bottom[i + 1] : null);
        }

        private static void Link(Selectable s, Selectable up, Selectable down, Selectable left, Selectable right)
        {
            if (!s) return;
            s.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnDown = down, selectOnLeft = left, selectOnRight = right };
        }

        private void Select(Selectable s)
        {
            if (s && s.gameObject.activeInHierarchy) SetSelected(s.gameObject);
        }

        private bool UsingPad()
        {
            try { return GetActiveControllerType() == ControllerType.Joystick; }
            catch { return false; }
        }

        // =====================================================================================================
        // Per frame: the bottom buttons' controller glyphs (A Apply, Y Default, B Cancel), LB/RB, layout
        // =====================================================================================================

        private void Update()
        {
            if (!open) return;
            try
            {
                if (dlgOpen) UpdateDialog();
                UpdateGlyphs(!DialogBusy);
                bool show = tabKinds.Count > 1 && PadActive();
                if (lb && lb.gameObject.activeSelf != show) lb.gameObject.SetActive(show);
                if (rb && rb.gameObject.activeSelf != show) rb.gameObject.SetActive(show);
                errors = 0;
            }
            catch (Exception e)
            {
                if (++errors == 1) ModsWindow.Once("update", "Mods window update failed: " + e);
            }
        }

        private void LateUpdate()
        {
            if (open) Layout();
        }

        private bool PadActive()
        {
            if (activePlayer != null)
            {
                var c = GameInput.LastActive(activePlayer);
                return c != null && c.type == ControllerType.Joystick;
            }
            return UsingPad();
        }

        /// <summary>As the game's Options canvas does, except that on the mod list A picks the mod, so the Apply glyph (A) is off there.</summary>
        private void UpdateGlyphs(bool feed)
        {
            var prompts = UnitySingleton<UIPromptsCanvas>.GetRawInstance();
            if (glyphs == null)
            {
                // No glyphs (games before 1.0): as their Options screen, B cancels; A presses the selected button anyway.
                if (!feed || (prompts && prompts.IsShowingGeneric())) return;
                var action = ModsWindow.PlainCancelAction;
                if (action == null || !cancel) return;
                bool pressed = false;
                if (activePlayer != null) pressed = activePlayer.GetButtonDown(action);
                else if (ReInput.isReady) foreach (var p in GameList.Items(ReInput.players.Players)) if (p != null && p.GetButtonDown(action)) { pressed = true; break; }
                if (pressed) cancel.onClick.Invoke();
                return;
            }
            if (feed && prompts && prompts.IsShowingGeneric()) return;   // as the game's Options: a prompt's A/B are the prompt's
            var sel = GetSelected();
            bool onButton = false;
            oneArg[0] = sel;
            foreach (var g in glyphs) if (g != null && (bool)ModsWindow.GlyphIsSelected.Invoke(g, oneArg)) { onButton = true; break; }
            bool onList = (sel && leftContent && sel.transform.IsChildOf(leftContent)) || listPressFrame == Time.frameCount;
            // Unlike the game's Options, A on a setting row changes it (as in the Tab menu) instead of applying and closing.
            bool onRow = !onList && sel && rightContent && sel.transform.IsChildOf(rightContent);
            if (feed && !onButton)
            {
                if (onRow && ApplyPressed()) StepRow(sel);
                if (activePlayer != null) Feed(activePlayer, onList || onRow);
                else if (ReInput.isReady) foreach (var p in GameList.Items(ReInput.players.Players)) Feed(p, onList || onRow);
            }
            foreach (var g in glyphs) if (g != null) ModsWindow.GlyphPostUpdate.Invoke(g, null);
        }

        /// <summary>The Apply glyph's action (A) pressed this frame by the window's player, or anyone's without one.</summary>
        private bool ApplyPressed()
        {
            string action = null;
            if (ModsWindow.GlyphActionName != null)
                foreach (var g in glyphs)
                    if (g != null && ReferenceEquals(ModsWindow.GlyphClickButton.GetValue(g), apply)) { action = ModsWindow.GlyphActionName.GetValue(g) as string; break; }
            if (string.IsNullOrEmpty(action)) action = "UISubmit";
            if (activePlayer != null) return activePlayer.GetButtonDown(action);
            if (ReInput.isReady) foreach (var p in GameList.Items(ReInput.players.Players)) if (p != null && p.GetButtonDown(action)) return true;
            return false;
        }

        /// <summary>A on an arrow row steps it right, as the right arrow does (wrapping). Sliders ignore it.</summary>
        private static void StepRow(GameObject sel)
        {
            var r = sel.GetComponentInParent<UIOptionsMenuSettingSelection>();
            if (!r || !r.interactable || !EventSystem.current) return;
            r.OnUIMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Right });
        }

        private void Feed(Player p, bool onList)
        {
            if (p == null) return;
            foreach (var g in glyphs)
            {
                if (!open) return;   // a glyph's button closed the window
                if (g == null) continue;
                if (onList && ReferenceEquals(ModsWindow.GlyphClickButton.GetValue(g), apply)) continue;
                oneArg[0] = p;
                ModsWindow.GlyphUpdate.Invoke(g, oneArg);
            }
        }

        /// <summary>
        /// Most of the screen: the frame keeps the game's height or grows to 85% of the screen's (4:3), and grows to
        /// twice the game's width where it fits. Everything else keeps its place relative to the frame.
        /// </summary>
        private void Layout()
        {
            if (!safe || !anchor) return;
            var size = safe.rect.size;
            if ((size - laidOutFor).sqrMagnitude < 0.25f) return;
            float k = 1f;
            var origin = Vector2.zero;
            for (Transform t = anchor; t && t != safe; t = t.parent)
            {
                origin = Vector2.Scale(origin, t.localScale) + (Vector2)t.localPosition;
                k *= t.localScale.x;
            }
            if (k <= 0.0001f) return;
            var avail = size / k;
            if (avail.x < 100f || avail.y < 100f) return;   // the canvas hasn't been sized yet: next frame
            laidOutFor = size;
            var c = (safe.rect.center - origin) / k;

            float padL = pages0.xMin - frame0.xMin, padR = frame0.xMax - pages0.xMax;
            float padT = frame0.yMax - pages0.yMax, padB = pages0.yMin - frame0.yMin;
            float off = pages0.center.x;
            float half = avail.x * 0.48f;
            float maxPagesW = 2f * Mathf.Min(half - padL - off, half - padR + off);
            float pagesW = Mathf.Min(frame0.width * 2f - padL - padR, maxPagesW);
            pagesW = Mathf.Max(pagesW, Mathf.Min(pages0.width, maxPagesW));
            float h = Mathf.Min(Mathf.Max(frame0.height, avail.y * 0.85f), avail.y * 0.96f);
            float cy = Mathf.Clamp(c.y + frame0.center.y, c.y - avail.y / 2f + h / 2f, c.y + avail.y / 2f - h / 2f);
            float px = c.x + off;
            var f = new Rect(px - pagesW / 2f - padL, cy - h / 2f, pagesW + padL + padR, h);
            var p = new Rect(f.xMin + padL, f.yMin + padB, pagesW, h - padT - padB);
            Place(frame, f);
            Place(pages, p);
            var titleCenter = new Vector2(px + (title0.center.x - pages0.center.x), f.yMax - (frame0.yMax - title0.center.y));
            Place(title, new Rect(titleCenter - title0.size / 2f, title0.size));
            if (lb) Place((RectTransform)lb.transform, new Rect(titleCenter + (lb0.center - title0.center) - lb0.size / 2f, lb0.size));
            if (rb) Place((RectTransform)rb.transform, new Rect(titleCenter + (rb0.center - title0.center) - rb0.size / 2f, rb0.size));
            foreach (var pair in new[] { (apply, apply0), (defaults, defaults0), (cancel, cancel0) })
            {
                var r0 = pair.Item2;
                var center = new Vector2(px + (r0.center.x - pages0.center.x), f.yMin + (r0.center.y - frame0.yMin));
                Place((RectTransform)pair.Item1.transform, new Rect(center - r0.size / 2f, r0.size));
            }

            // Columns: the mod list about a third of the width, the rows the rest.
            float inner = pagesW - insL - insR;
            float leftW = Mathf.Clamp(inner * 0.34f, 280f, 520f);
            if (inner - leftW - ColumnGap < 560f) leftW = Mathf.Max(220f, inner - ColumnGap - 560f);
            leftCol.offsetMin = new Vector2(insL, insB);
            leftCol.offsetMax = new Vector2(insL + leftW, -insT);
            rightCol.offsetMin = new Vector2(insL + leftW + ColumnGap, insB);
            rightCol.offsetMax = new Vector2(-insR, -insT);
        }

        private static void Place(RectTransform rt, Rect r)
        {
            if (!rt || !(rt.parent is RectTransform parent)) return;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = r.size;
            rt.anchoredPosition = r.center - parent.rect.center;
        }

        // =====================================================================================================
        // helpers
        // =====================================================================================================

        /// <summary>A RectTransform's rect in its parent's space, from local values only (the prefab's root canvas has scale 0).</summary>
        private static Rect InParent(RectTransform rt)
        {
            var r = rt.rect; var s = rt.localScale; var p = (Vector2)rt.localPosition;
            return new Rect(p.x + r.xMin * s.x, p.y + r.yMin * s.y, r.width * s.x, r.height * s.y);
        }

        private static Rect InAncestor(RectTransform rt, Transform ancestor)
        {
            var r = InParent(rt);
            for (var t = rt.parent; t && t != ancestor; t = t.parent)
            {
                var s = t.localScale; var p = (Vector2)t.localPosition;
                r = new Rect(p.x + r.xMin * s.x, p.y + r.yMin * s.y, r.width * s.x, r.height * s.y);
            }
            return r;
        }

        /// <summary>Anchors a child to its parent's edges, keeping where it is now: it then stretches with the parent.</summary>
        private static void StretchKeep(RectTransform child, RectTransform parent)
        {
            var r = InParent(child);
            var pr = parent.rect;
            child.anchorMin = Vector2.zero;
            child.anchorMax = Vector2.one;
            child.offsetMin = r.min - pr.min;
            child.offsetMax = r.max - pr.max;
        }

        private static void SetText(GameObject go, string text)
        {
            var t = go.GetComponentInChildren<TMP_Text>(true);
            if (t) t.text = text;
        }
    }

    /// <summary>Beside the window (UIElement's own OnDisable isn't overridable from here: it's protected in the game).</summary>
    internal sealed partial class ModsWindowGuard : MonoBehaviour
    {
        internal ModsWindowView View;

        private void OnDisable()
        {
            try { if (View) View.OnHiddenElsewhere(); }
            catch (Exception e) { ModsWindow.Once("hidden", "Closing the Mods window after it was hidden failed: " + e); }
        }
    }

    /// <summary>
    /// On a mod button: its focus shows the mod's rows (the player's event system and Unity's both send OnSelect), and
    /// Right goes into them (the button has no right link, so the event system sends the move to the button itself).
    /// </summary>
    internal sealed partial class ModButtonHook : MonoBehaviour
    {
        internal ModsWindowView View;
        internal int Index;

        public void OnSelect(BaseEventData eventData)
        {
            try { if (View) View.OnModFocused(Index); }
            catch (Exception e) { ModsWindow.Once("mod focus", "Showing a mod's settings failed: " + e); }
        }

        public void OnUIMove(AxisEventData axisEvent)
        {
            try { if (View && axisEvent != null && axisEvent.moveDir == MoveDirection.Right) View.EnterRows(); }
            catch (Exception e) { ModsWindow.Once("mod right", "Going to a mod's rows failed: " + e); }
        }

        public UIMoveDirectionHold GetHoldingButtonDirection() => UIMoveDirectionHold.None;
    }
}
