using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// A window's parts around the rows (0.4.7 phase B): the main menu's own Yes / Cancel question for a row's Confirm, the
    /// LB/RB (Q/E) keys beside the tab strip, a single tab's strip folded away, and the frame kept clear of the player's
    /// money HUD in a split view. Main thread.
    /// </summary>
    internal sealed partial class KitWindowView
    {
        /// <summary>The first T on c or a parent, inactive ones included. GetComponentInParent&lt;T&gt;(bool) is missing on the Unity of 1.0.0.3 and 0.9.6.5.</summary>
        internal static T InParent<T>(Component c) where T : Component
        {
            for (var t = c ? c.transform : null; t; t = t.parent) { var x = t.GetComponent<T>(); if (x) return x; }
            return null;
        }

        // =====================================================================================================
        // the main menu's confirm question
        // =====================================================================================================

        private GameObject askRoot;
        private Button askYes, askCancel;
        private int askOpenedFrame = -10, askClosedFrame = -10;
        private Action<bool> askAnswer;
        private RowSpec askRow;
        private string askText;

        /// <summary>The window's own Yes / Cancel question is up (the main menu), or closed this frame or the last.</summary>
        internal bool ConfirmOpen => askRoot;
        private bool ConfirmBusy => askRoot || Time.frameCount - askClosedFrame <= 1;
        protected override bool Modal => ConfirmBusy;
        internal string ConfirmText => askRoot ? askText : null;
        internal Button ConfirmYes => askRoot ? askYes : null;
        internal Button ConfirmCancel => askRoot ? askCancel : null;

        /// <summary>The main menu has no player prompt: the question goes over the window itself, with the cursor on Cancel.</summary>
        protected override bool AskHere(RowSpec s, Action<bool> answer)
        {
            if (!MainMenu || askRoot || !anchor || !frame) return false;
            try { BuildAsk(GameFont.Clean(s.Label ?? ""), GameFont.Clean(s.Confirm ?? "")); }
            catch (Exception e)
            {
                Once("confirm build", "Kit window: building the confirm question failed, so the row did nothing: " + e);
                if (askRoot) UnityEngine.Object.Destroy(askRoot);
                askRoot = null;
                return false;
            }
            askAnswer = answer;
            askRow = s;
            askText = GameFont.Clean(s.Confirm ?? "");
            askOpenedFrame = Time.frameCount;
            Select(askCancel.gameObject);
            return true;
        }

        /// <summary>
        /// The question in a box sized to it: the game's save slot picker's frame art (no mascot, as the game's own
        /// main-menu panels), the window's title text, the question wrapped, Yes / Cancel; at least <see cref="AskMinWidth"/> wide.
        /// </summary>
        private void BuildAsk(string title, string text)
        {
            var art = AskArt();
            var cr = closeRT ? KitLayoutMath.InAncestor(closeRT, anchor) : new Rect(0f, 0f, 240f, 80f);
            float btnW = Mathf.Clamp(cr.width, 200f, 280f), btnH = Mathf.Clamp(cr.height, 60f, 90f);

            askRoot = GameTypes.NewObject("Kit confirm" + ButtonCloner.Suffix, typeof(RectTransform));
            askRoot.layer = anchor.gameObject.layer;
            var dim = (RectTransform)askRoot.transform;
            dim.SetParent(anchor, false);
            dim.anchorMin = dim.anchorMax = dim.pivot = new Vector2(0.5f, 0.5f);
            dim.sizeDelta = new Vector2(20000f, 20000f);
            dim.anchoredPosition = anchor.rect.center;
            // It ends over the strip a window leaves free: nothing of the window's takes a click there.
            if (freeH > 0f && anchor.localScale.y > 0f)
                dim.anchoredPosition = new Vector2(anchor.rect.center.x, -laidOutFor.y / anchor.localScale.y / 2f + freeH + dim.sizeDelta.y / 2f);
            var dimImg = askRoot.AddComponent<Image>();
            dimImg.color = new Color(0f, 0f, 0f, 0.6f);
            dimImg.raycastTarget = true;   // the window's rows, tabs and Close take no clicks under it

            var panel = KitText.NewUI("Panel", dim);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            var fr = KitLayoutMath.InAncestor(frame, anchor);
            panel.anchoredPosition = fr.center - dim.anchoredPosition;
            var pimg = panel.gameObject.AddComponent<Image>();
            Vector4 pad = new Vector4(36f, 30f, 36f, 30f);   // left, bottom, right, top
            if (art)
            {
                pimg.sprite = art.sprite; pimg.color = art.color; pimg.material = art.material;
                pimg.type = art.sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
                pimg.pixelsPerUnitMultiplier = art.pixelsPerUnitMultiplier;
                float ppu = Mathf.Max(0.01f, pimg.pixelsPerUnit * Mathf.Max(0.01f, pimg.pixelsPerUnitMultiplier));
                var b = art.sprite.border / ppu;
                pad = new Vector4(b.x + 24f, b.y + 22f, b.z + 24f, b.w + 18f);
            }
            else
            {
                pimg.color = PageGold;
                var o = panel.gameObject.AddComponent<Outline>();
                o.effectColor = new Color(0.3f, 0.16f, 0.01f, 1f); o.effectDistance = new Vector2(4f, -4f);
            }
            pimg.raycastTarget = true;

            var v = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(Mathf.RoundToInt(pad.x), Mathf.RoundToInt(pad.z), Mathf.RoundToInt(pad.w), Mathf.RoundToInt(pad.y));
            v.spacing = 18f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            var fit = panel.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // The width: the question's own line, between the minimum and the window's width; longer ones wrap.
            var body = KitText.NewText("Body", panel, text, KitLayout.NoteSize + 4f, KitLayout.Ink, TextAlignmentOptions.Top, Style);
            body.enableWordWrapping = true;
            float maxInner = Mathf.Min(fr.width, 1100f) - pad.x - pad.z;
            float inner = Mathf.Clamp(body.GetPreferredValues(text).x + 20f, Mathf.Max(AskMinWidth - pad.x - pad.z, 2f * btnW + 60f), Mathf.Max(maxInner, 2f * btnW + 60f));

            if (titleText)
            {
                var t = UnityEngine.Object.Instantiate(titleText.gameObject, panel, false);
                t.name = "Title";
                foreach (var f in t.GetComponents<ContentSizeFitter>()) UnityEngine.Object.DestroyImmediate(f);
                t.transform.SetAsFirstSibling();
                var tmp = t.GetComponent<TMP_Text>();
                if (tmp)
                {
                    tmp.text = title; tmp.raycastTarget = false;
                    tmp.enableWordWrapping = true; tmp.enableAutoSizing = false;
                    tmp.alignment = TextAlignmentOptions.Center;
                }
                var tle = t.AddComponent<LayoutElement>();
                tle.preferredWidth = inner;
            }
            body.gameObject.AddComponent<LayoutElement>().preferredWidth = inner;

            var row = KitText.NewUI("Buttons", panel);
            var hl = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 40f;
            hl.childAlignment = TextAnchor.MiddleCenter;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;
            var rle = row.gameObject.AddComponent<LayoutElement>();
            rle.preferredWidth = inner; rle.minHeight = rle.preferredHeight = btnH + 6f;
            askYes = AskButton(row, "Yes", btnW, btnH, GameDelegate.Ui(() => AskClicked(true)));
            askCancel = AskButton(row, "Cancel", btnW, btnH, GameDelegate.Ui(() => AskClicked(false)));
            askYes.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = askCancel };
            askCancel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = askYes };

            dim.SetAsLastSibling();
            LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
            askPanel = panel;
            AskArtName = art && art.sprite ? art.sprite.name : "none";
        }

        private RectTransform askPanel;

        /// <summary>The question's box and the window's frame, "w h of w h" in window units, for the test seam; null without a question.</summary>
        internal string ConfirmBox
        {
            get
            {
                if (!askRoot || !askPanel || !frame) return null;
                var a = askPanel.rect; var f = frame.rect;
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} {1:0} of {2:0} {3:0}", a.width, a.height, f.width, f.height);
            }
        }

        /// <summary>The question's width at least (window units): short questions don't look cramped.</summary>
        private const float AskMinWidth = 720f;

        /// <summary>The art the question's box used (the sprite's name), for the test seam.</summary>
        internal string AskArtName { get; private set; }

        /// <summary>The save slot picker's frame (the game's main-menu panel art, no mascot): its largest sliced image, or null.</summary>
        private static Image AskArt()
        {
            try
            {
                UISaveSlotSelector sel = null;
                foreach (var s in Resources.FindObjectsOfTypeAll<UISaveSlotSelector>())
                    if (s && (sel == null || (s.gameObject.scene.IsValid() && !sel.gameObject.scene.IsValid()))) sel = s;
                if (!sel) return null;
                Image best = null; float area = 0f;
                foreach (var img in sel.GetComponentsInChildren<Image>(true))
                {
                    if (!img || !img.sprite || img.type != Image.Type.Sliced || InParent<Button>(img)) continue;
                    var r = img.rectTransform.rect;
                    if (r.width * r.height > area) { area = r.width * r.height; best = img; }
                }
                return best;
            }
            catch (Exception) { return null; }
        }

        private static readonly Color PageGold = new Color(0.855f, 0.631f, 0.118f, 1f);   // the game's panel gold, when the picker's art isn't there

        /// <summary>The window's page under the pages (the "Rows" copy of the Options page), or null.</summary>
        private RectTransform RowsPage()
        {
            var page = scrollView;
            while (page && page.parent != pages) page = page.parent as RectTransform;
            return page;
        }

        /// <summary>A copy of the window's Close button (the Options screen's own art) without its controller glyph, or a plain one.</summary>
        private Button AskButton(RectTransform parent, string label, float w, float h, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go;
            if (closeButton)
            {
                go = UnityEngine.Object.Instantiate(closeButton.gameObject, parent, false);
                foreach (var anim in go.GetComponentsInChildren<Animation>(true)) if (anim && anim.gameObject != go) UnityEngine.Object.DestroyImmediate(anim.gameObject);
                foreach (var c in go.GetComponentsInChildren<Component>(true))
                    if (c && c.gameObject != go && c.GetType().Name.IndexOf("Glyph", StringComparison.OrdinalIgnoreCase) >= 0) UnityEngine.Object.DestroyImmediate(c.gameObject);
                ButtonCloner.StripLocalizers(go);
                ButtonCloner.SetLabel(go, label, false);
            }
            else
            {
                go = KitText.NewUI(label, parent).gameObject;
                go.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);
                go.AddComponent<Button>();
                var t = KitText.NewText("Label", go.transform, label, KitLayout.LabelSize, KitLayout.Paper, TextAlignmentOptions.Center, Style);
                KitText.Stretch(t.rectTransform, 0f, 0f, 0f, 0f);
            }
            go.name = label + " Button" + ButtonCloner.Suffix;
            go.SetActive(true);
            var b = go.GetComponent<Button>();
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(onClick);
            b.interactable = true;
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            le.preferredWidth = le.minWidth = w; le.preferredHeight = le.minHeight = h;
            return b;
        }

        /// <summary>A click or submit on Yes or Cancel. Not in the frame it opened or the next: the press that opened it may still be on its way.</summary>
        private void AskClicked(bool yes)
        {
            if (!askRoot || Time.frameCount - askOpenedFrame <= 1) return;
            CloseAsk(yes);
        }

        /// <summary>Takes the question down, gives the cursor back to its row, then answers (Yes acts).</summary>
        private void CloseAsk(bool yes)
        {
            var answer = askAnswer;
            var s = askRow;
            askAnswer = null; askRow = null;
            if (askRoot) UnityEngine.Object.Destroy(askRoot);
            askRoot = null; askYes = askCancel = null;
            askClosedFrame = Time.frameCount;
            var t = s;
            while (t != null && t.Expired && t.Next != null) t = t.Next;
            if (t != null && !t.Expired && t.View is KitRowView rv && rv.Sel && rv.Go.activeInHierarchy) Select(rv.Go);
            else { var f = FirstSelectable(); if (f) Select(f); }
            answer?.Invoke(yes);
        }

        /// <summary>B or Esc with the question up: Cancel.</summary>
        private bool EscapeAsk()
        {
            if (!askRoot) return false;
            if (Time.frameCount - askOpenedFrame > 1) CloseAsk(false);
            return true;
        }

        /// <summary>Per frame with the question up: the cursor stays on its buttons.</summary>
        private void TickAsk()
        {
            if (!askRoot) return;
            var sel = Selected;
            if (askCancel && (!sel || (sel != askCancel.gameObject && sel != askYes.gameObject))) Select(askCancel.gameObject);
        }

        /// <summary>The window is closing with the question up: no answer acts.</summary>
        private void DropAsk()
        {
            if (askRow != null) { var a = askAnswer; askAnswer = null; askRow = null; a?.Invoke(false); }
            askRoot = null;
        }

        // =====================================================================================================
        // the main menu's canvases: the window above the menus, under the game's prompts
        // =====================================================================================================

        /// <summary>
        /// A main-menu window's sorting order: above every other screen canvas the main menu shows, and under the ones
        /// that must come over it (<see cref="OverUs"/>): just under the lowest of those (49 on 1.2).
        /// </summary>
        internal static int MainMenuOrder(Canvas ours)
        {
            int top = int.MinValue, low = int.MaxValue;
            try
            {
                foreach (var c in RootCanvases())
                {
                    if (c == ours || IsKit(c)) continue;
                    if (c.renderMode != RenderMode.ScreenSpaceOverlay) continue;   // camera and world canvases draw under the overlay
                    if (OverUs(c)) low = Math.Min(low, c.sortingOrder);
                    else top = Math.Max(top, c.sortingOrder);
                }
            }
            catch (Exception) { return 1001; }
            int order = Math.Max(1001, top == int.MinValue ? 1001 : top + 1);
            if (low != int.MaxValue && order >= low)
            {
                if (low - 1 > top) order = low - 1;
                else Once("canvas order", $"Kit window: the main menu has a canvas at {top} and the game's prompts at {low}; the window goes above the menus at {order}.");
            }
            return order;
        }

        internal static List<Canvas> RootCanvases()
        {
            var list = new List<Canvas>();
            foreach (var c in UnityEngine.Object.FindObjectsOfType<Canvas>())
                if (c && c.isRootCanvas && c.isActiveAndEnabled) list.Add(c);
            return list;
        }

        internal static bool IsKit(Canvas c) => c && c.name.EndsWith(ButtonCloner.Suffix, StringComparison.Ordinal);

        /// <summary>
        /// The game's canvases that show over a main-menu window: its prompts (and the shared keyboard), the save slot
        /// picker, the constant overlay (the join hints, the saving icon) and the loading screen. On 1.2 they sort at 50,
        /// 60, 100 and 30000; the main menu itself is a camera canvas, under every overlay.
        /// </summary>
        internal static bool OverUs(Canvas c) =>
            c && (c.GetComponentInChildren<UIPromptsCanvas>(true) || c.GetComponentInChildren<UIKeyboardPrompt>(true) || c.GetComponentInChildren<UISaveSystemCanvas>(true)
                || c.GetComponentInChildren<UIConstantCanvas>(true) || c.GetComponentInChildren<UILoadingCanvas>(true));

        /// <summary>The root canvases as drawn, for the test seam: "name mode order" each, "over" for <see cref="OverUs"/>, "kit" for other kit windows.</summary>
        internal string CanvasesText()
        {
            var own = root ? root.GetComponentInParent<Canvas>() : null;
            own = own ? own.rootCanvas : null;
            var parts = new List<string>();
            foreach (var c in RootCanvases())
            {
                string mode = c.renderMode == RenderMode.ScreenSpaceOverlay ? "overlay" : c.renderMode == RenderMode.ScreenSpaceCamera ? "camera" : "world";
                string tag = c == own ? " ours" : IsKit(c) ? " kit" : OverUs(c) ? " over" : "";
                parts.Add($"{c.name.Replace(";", ",")}|{mode}|{c.sortingOrder}{tag}");
            }
            return string.Join("; ", parts.ToArray());
        }

        // =====================================================================================================
        // LB/RB (Q/E) beside the tab strip
        // =====================================================================================================

        private Button keyLB, keyRB;
        private TextMeshProUGUI keyLBText, keyRBText;
        private string keysShown;
        private const float TabKeyGap = 6f;
        private float TabKeyWidth => extra ? 50f : 74f;   // extra: an ExtraWide window (Layout)

        /// <summary>Two keys on the tab strip, before the first tab and after the last: the pad's LB/RB glyphs or Q/E caps, clickable.</summary>
        private void MakeTabKeys(RectTransform barRT, float height)
        {
            keyLB = TabKey(barRT, "Tab key LB", -1, height, out keyLBText);
            keyRB = TabKey(barRT, "Tab key RB", 1, height, out keyRBText);
            keyLB.transform.SetAsFirstSibling();
            keyRB.transform.SetAsLastSibling();
        }

        private Button TabKey(RectTransform barRT, string name, int dir, float height, out TextMeshProUGUI text)
        {
            var rt = KitText.NewUI(name + ButtonCloner.Suffix, barRT);
            rt.sizeDelta = new Vector2(TabKeyWidth, height > 1f ? height : 60f);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0f);   // only a click target; the glyph or cap is the look
            img.raycastTarget = true;
            var b = rt.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.onClick.AddListener(GameDelegate.Ui(() => ClickTabKey(dir)));
            text = KitText.NewText("Key", rt, "", KitLayout.LabelSize, KitLayout.Paper, TextAlignmentOptions.Center, Style);
            text.enableWordWrapping = false;
            KitText.Stretch(text.rectTransform, 0f, 0f, 0f, 0f);
            return b;
        }

        private void SizeTabKeys(float height)
        {
            if (keyLB) ((RectTransform)keyLB.transform).sizeDelta = new Vector2(TabKeyWidth, height);
            if (keyRB) ((RectTransform)keyRB.transform).sizeDelta = new Vector2(TabKeyWidth, height);
        }

        private void ClickTabKey(int dir)
        {
            if (!KitWindows.IsTop(this) || !KitStack.OnTop(this) || ConfirmBusy) return;   // not under a prompt or the question
            SwitchTab(dir);
        }

        /// <summary>Per frame: the keys follow the player's last controller, as the hints line does.</summary>
        private void TickTabKeys()
        {
            if (!keyLB || !keyRB) return;
            bool pad = PadActive();
            string want = pad ? "pad" : "keys";
            if (want == keysShown) return;
            keysShown = want;
            keyLBText.text = KitHints.TabKey(Pc, pad, -1, out var a1);
            keyLBText.spriteAsset = a1;
            keyRBText.text = KitHints.TabKey(Pc, pad, 1, out var a2);
            keyRBText.spriteAsset = a2;
        }

        /// <summary>The keys as shown, for the test seam: "pad glyphs", "pad LB RB" (no glyph for this pad), "keys Q E", or "" without keys.</summary>
        internal string TabKeysText
        {
            get
            {
                if (!keyLB || !keyRB || !keyLB.gameObject.activeInHierarchy || !keyRB.gameObject.activeInHierarchy) return "";
                string l = keyLBText.text ?? "", r = keyRBText.text ?? "";
                string mode = keysShown ?? "";
                if (l.Contains("<sprite=") && r.Contains("<sprite=")) return mode + " glyphs";
                return mode + " " + StripTags(l) + " " + StripTags(r);
            }
        }

        internal Button TabKeyButton(int dir) => dir < 0 ? keyLB : keyRB;

        private static string StripTags(string s)
        {
            var sb = new System.Text.StringBuilder();
            bool tag = false;
            foreach (char c in s)
            {
                if (c == '<') tag = true;
                else if (c == '>') tag = false;
                else if (!tag && c != '\u00A0') sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>The width the keys take from the strip (both, with their gaps), or 0 without keys.</summary>
        private float TabKeysWidth => keyLB && keyRB ? 2f * (TabKeyWidth + TabKeyGap) : 0f;

        // =====================================================================================================
        // a single tab: no strip
        // =====================================================================================================

        /// <summary>
        /// The height of the frame art's tab strip (between the inner box's outline and the page), in the page's units:
        /// measured on 1.2's options_background, whose sliced border draws at a fixed size.
        /// </summary>
        private const float FrameStripHeight = 97f;

        /// <summary>What was folded for a single tab (for the test seam and the log).</summary>
        internal string StripFolded { get; private set; } = "";

        /// <summary>
        /// One tab: the strip has nothing to show, so the page grows over it (its top inset becomes its bottom one) and
        /// whatever else of the copy sits only in the strip's band is hidden.
        /// </summary>
        private void FoldStrip(RectTransform pagesRT, RectTransform page, RectTransform barRT, Rect pr, Rect pg)
        {
            // The strip is drawn by the frame's own sliced art, right above the page: the page (its background is opaque) comes
            // up by the strip's height and covers it, stopping under the frame's outline.
            float topInset = pr.yMax - pg.yMax, side = Mathf.Max(0f, topInset - FrameStripHeight);
            if (topInset <= side + 1f) return;
            float bandBottom = pg.yMax;   // in the pages' local space, the strip is above the page
            var hidden = new List<string>();
            foreach (Transform c in pagesRT)
            {
                var rt = c as RectTransform;
                if (!rt || rt == page || rt == barRT || !rt.gameObject.activeSelf) continue;
                var r = KitLayoutMath.InParent(rt);
                if (r.yMin >= bandBottom - 1f) { rt.gameObject.SetActive(false); hidden.Add(rt.name); }
            }
            page.offsetMax = new Vector2(page.offsetMax.x, -side);
            StripFolded = $"page top {-topInset:0} -> {-side:0}" + (hidden.Count > 0 ? "; hid " + string.Join(", ", hidden.ToArray()) : "");
        }

        // =====================================================================================================
        // the money HUD (a split view's top right)
        // =====================================================================================================

        private RectTransform moneyHud;
        private float nextHudLook;
        private Rect hudSeen;   // the HUD's rect in the root's space, as last laid out for
        private float hudInset; // how far the frame's top came down for it (kept: the HUD shows and hides)

        /// <summary>The player's money HUD in the root's space (its graphics, without the "+N" pop), or an empty rect.</summary>
        private Rect HudInRoot()
        {
            if (!Pc || !root) return default(Rect);
            if (Time.unscaledTime < nextHudRead) return hudCached;
            nextHudRead = Time.unscaledTime + 0.2f;
            hudCached = ReadHud();
            return hudCached;
        }

        private float nextHudRead;
        private Rect hudCached;

        private void ResetHudInset() => hudInset = 0f;

        private Rect ReadHud()
        {
            try
            {
                if (!moneyHud && Time.unscaledTime >= nextHudLook)
                {
                    nextHudLook = Time.unscaledTime + 2f;
                    var pbui = Pc.GetPlayerBasedUI();
                    var m = pbui ? pbui.GetComponentInChildren<UIPlayerBasedGameplayMoney>(true) : null;
                    moneyHud = m ? (RectTransform)m.transform : null;
                }
                if (!moneyHud) return default(Rect);
                var canvas = InParent<Canvas>(moneyHud);
                var rc = canvas ? canvas.rootCanvas : null;
                Camera hudCam = rc && rc.renderMode != RenderMode.ScreenSpaceOverlay ? rc.worldCamera : null;
                var ourCanvas = root.GetComponentInParent<Canvas>();
                var orc = ourCanvas ? ourCanvas.rootCanvas : null;
                Camera ourCam = orc && orc.renderMode != RenderMode.ScreenSpaceOverlay ? orc.worldCamera : null;
                bool any = false;
                Rect r = default(Rect);
                var corners = new Vector3[4];
                var pop = moneyHud.GetComponentInChildren<UIPlayerBasedGameplayMoneyAdd>(true);
                foreach (var g in moneyHud.GetComponentsInChildren<Graphic>(true))
                {
                    if (!g || (pop && g.transform.IsChildOf(pop.transform))) continue;
                    GameArrays.WorldCorners(g.rectTransform, corners);
                    for (int i = 0; i < 4; i += 2)
                    {
                        var sp = RectTransformUtility.WorldToScreenPoint(hudCam, corners[i]);
                        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, sp, ourCam, out var lp)) continue;
                        if (!any) { r = new Rect(lp, Vector2.zero); any = true; }
                        else r = Rect.MinMaxRect(Mathf.Min(r.xMin, lp.x), Mathf.Min(r.yMin, lp.y), Mathf.Max(r.xMax, lp.x), Mathf.Max(r.yMax, lp.y));
                    }
                }
                return any ? r : default(Rect);
            }
            catch (Exception e) { Once("hud", "Kit window: reading the money HUD's place failed: " + e.Message); return default(Rect); }
        }

        /// <summary>Brings the frame's top below the money HUD when they'd overlap (the frame <paramref name="f"/> is in the anchor's space, scale <paramref name="k"/>).</summary>
        private Rect AvoidHud(Rect f, float k)
        {
            var hud = hudSeen;
            if (hud.width > 1f && hud.height > 1f && k > 0f)
            {
                var c = root.rect.center;
                var a = new Rect((hud.min - c) / k, hud.size / k);
                // Only a HUD at the frame's top: a frame that would have to lose more than a third of its height stays.
                if (a.xMax > f.xMin && a.xMin < f.xMax && a.yMax > f.yMin && a.yMin < f.yMax && a.center.y > f.center.y)
                {
                    float need = f.yMax - (a.yMin - 8f);
                    if (need > 0f && need < f.height / 3f) hudInset = Mathf.Max(hudInset, need);
                }
            }
            if (hudInset > 0f) f = new Rect(f.xMin, f.yMin, f.width, f.height - hudInset);
            return f;
        }

        /// <summary>The money HUD's rect on screen in pixels ("x y w h"), or "" when there's none (for the test seam).</summary>
        internal string HudOnScreen()
        {
            var r = Pc && root ? ReadHud() : default(Rect);
            if (r.width <= 1f || !root) return "";
            var ourCanvas = root.GetComponentInParent<Canvas>();
            var orc = ourCanvas ? ourCanvas.rootCanvas : null;
            Camera cam = orc && orc.renderMode != RenderMode.ScreenSpaceOverlay ? orc.worldCamera : null;
            var a = RectTransformUtility.WorldToScreenPoint(cam, root.TransformPoint(r.min));
            var b = RectTransformUtility.WorldToScreenPoint(cam, root.TransformPoint(r.max));
            return $"{a.x:0} {a.y:0} {b.x - a.x:0} {b.y - a.y:0}";
        }

        internal float HudInset => hudInset;

        internal RectTransform TabBar => bar;

        internal RectTransform InfoRoot => info != null && info.Root && info.Root.gameObject.activeSelf ? info.Root : null;

        /// <summary>The top of the rows' page on screen in pixels (its scroll view's parent), for the single-tab check.</summary>
        internal float RowsTopOnScreen()
        {
            var page = RowsPage();
            if (!page) return 0f;
            var c = new Vector3[4];
            GameArrays.WorldCorners(page, c);
            var rc = page.GetComponentInParent<Canvas>()?.rootCanvas;
            Camera cam = rc && rc.renderMode != RenderMode.ScreenSpaceOverlay ? rc.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(cam, c[1]).y;
        }
    }
}
