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
        /// The question as a small copy of the window itself: the frame art at the window's size, the title in its plate,
        /// the tab strip covered, then the text and Yes / Cancel.
        /// </summary>
        private void BuildAsk(string title, string text)
        {
            var frameImg = frame.GetComponent<Image>();
            var fr = KitLayoutMath.InAncestor(frame, anchor);
            var pr = KitLayoutMath.InAncestor(pages, anchor);
            var tr = titleRT ? KitLayoutMath.InAncestor(titleRT, anchor) : new Rect(fr.center.x - 300f, fr.yMax - 90f, 600f, 70f);
            var cr = closeRT ? KitLayoutMath.InAncestor(closeRT, anchor) : new Rect(fr.center.x - 120f, fr.yMin + 30f, 240f, 80f);
            float side = pr.xMin - fr.xMin, sideR = fr.xMax - pr.xMax;   // the art's inner box, as the window's pages sit in it
            float mid = (side - sideR) / 2f;   // the inner box's middle, from the panel's
            float titleFromTop = fr.yMax - tr.center.y;   // the window's own: the art below is drawn at the window's size
            float w = Mathf.Min(fr.width, 1100f);
            float inner = w - side - sideR;
            float btnW = Mathf.Clamp(cr.width, 200f, 300f), btnH = Mathf.Clamp(cr.height, 60f, 100f);

            askRoot = new GameObject("Kit confirm" + ButtonCloner.Suffix, typeof(RectTransform));
            askRoot.layer = anchor.gameObject.layer;
            var dim = (RectTransform)askRoot.transform;
            dim.SetParent(anchor, false);
            dim.anchorMin = dim.anchorMax = dim.pivot = new Vector2(0.5f, 0.5f);
            dim.sizeDelta = new Vector2(20000f, 20000f);
            dim.anchoredPosition = anchor.rect.center;
            var dimImg = askRoot.AddComponent<Image>();
            dimImg.color = new Color(0f, 0f, 0f, 0.6f);
            dimImg.raycastTarget = true;   // the window's rows, tabs and Close take no clicks under it

            var panel = KitText.NewUI("Panel", dim);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            var pimg = panel.gameObject.AddComponent<Image>();
            if (frameImg)
            {
                pimg.sprite = frameImg.sprite; pimg.color = frameImg.color; pimg.material = frameImg.material;
                pimg.type = frameImg.type; pimg.pixelsPerUnitMultiplier = frameImg.pixelsPerUnitMultiplier;
            }
            pimg.raycastTarget = true;
            // The art's fixed top and bottom (sliced borders): the panel stays taller than both, or Unity squeezes them and
            // the title plate and the tab strip no longer sit where the window's do.
            float ppu = Mathf.Max(0.01f, pimg.pixelsPerUnit * Mathf.Max(0.01f, pimg.pixelsPerUnitMultiplier));
            var border = pimg.sprite ? pimg.sprite.border : Vector4.zero;
            float artTop = border.w / ppu, artBottom = border.y / ppu;
            float stripBottom = Mathf.Max(stripBottom0, 60f);   // the art's tab strip ends here (the window's page top as built)

            var body = KitText.NewText("Body", panel, text, KitLayout.NoteSize + 4f, KitLayout.Ink, TextAlignmentOptions.Midline, Style);
            float bodyH = Mathf.Max(40f, body.GetPreferredValues(text, inner - 80f, 0f).y);
            float bottomPad = Mathf.Max(artBottom, 50f);   // under the buttons: the art's bottom border
            float h = Mathf.Max(stripBottom + 24f + bodyH + 24f + btnH + 24f + bottomPad, artTop + artBottom + 20f);
            panel.sizeDelta = new Vector2(w, h);
            panel.anchoredPosition = new Vector2(fr.center.x, fr.center.y) - anchor.rect.center;

            // The strip under the title plate is for tabs: covered in the page's gold, under the inner box's outline.
            var cover = KitText.NewUI("Strip cover", panel);
            cover.anchorMin = new Vector2(0f, 1f); cover.anchorMax = Vector2.one; cover.pivot = new Vector2(0.5f, 1f);
            cover.offsetMin = new Vector2(side + 8f, -stripBottom - 2f);   // inside the box's side outlines
            cover.offsetMax = new Vector2(-sideR - 8f, -Mathf.Max(0f, stripBottom - FrameStripHeight));
            var cimg = cover.gameObject.AddComponent<Image>();
            cimg.color = PageGold * (frameImg ? frameImg.color : Color.white);
            cimg.raycastTarget = false;

            var brt = body.rectTransform;
            brt.anchorMin = new Vector2(0f, 1f); brt.anchorMax = Vector2.one; brt.pivot = new Vector2(0.5f, 1f);
            brt.offsetMin = new Vector2(side + 40f, -(stripBottom + 24f + bodyH));
            brt.offsetMax = new Vector2(-(sideR + 40f), -(stripBottom + 24f));

            if (titleText)
            {
                var t = UnityEngine.Object.Instantiate(titleText.gameObject, panel, false);
                t.name = "Title";
                foreach (var f in t.GetComponents<ContentSizeFitter>()) UnityEngine.Object.DestroyImmediate(f);
                var trt = (RectTransform)t.transform;
                trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 1f);
                trt.pivot = new Vector2(0.5f, 0.5f);
                trt.sizeDelta = new Vector2(Mathf.Min(tr.width, inner), tr.height);
                trt.anchoredPosition = new Vector2(mid, -titleFromTop);   // on the art's plate, over the inner box's middle
                var tmp = t.GetComponent<TMP_Text>();
                if (tmp)
                {
                    tmp.text = title; tmp.raycastTarget = false;
                    tmp.enableWordWrapping = false;
                    tmp.enableAutoSizing = true; tmp.fontSizeMin = 18f; tmp.fontSizeMax = Mathf.Max(20f, titleText.fontSize);
                }
            }

            var row = KitText.NewUI("Buttons", panel);
            row.anchorMin = row.anchorMax = new Vector2(0.5f, 1f);
            row.pivot = new Vector2(0.5f, 1f);
            row.sizeDelta = new Vector2(2f * btnW + 40f, btnH);
            row.anchoredPosition = new Vector2(mid, -(stripBottom + 24f + bodyH + 24f));
            var hl = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 40f;
            hl.childAlignment = TextAnchor.MiddleCenter;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;
            askYes = AskButton(row, "Yes", btnW, btnH, () => AskClicked(true));
            askCancel = AskButton(row, "Cancel", btnW, btnH, () => AskClicked(false));
            askYes.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = askCancel };
            askCancel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = askYes };

            dim.SetAsLastSibling();
            LayoutRebuilder.ForceRebuildLayoutImmediate(row);
        }

        private static readonly Color PageGold = new Color(0.855f, 0.631f, 0.118f, 1f);   // the frame art's page gold (1.2's options_background)

        /// <summary>From the frame's top to its page's top as built: where the frame art's tab strip ends (window units).</summary>
        private float stripBottom0;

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
        // LB/RB (Q/E) beside the tab strip
        // =====================================================================================================

        private Button keyLB, keyRB;
        private TextMeshProUGUI keyLBText, keyRBText;
        private string keysShown;
        private const float TabKeyWidth = 74f, TabKeyGap = 6f;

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
            b.onClick.AddListener(() => ClickTabKey(dir));
            text = KitText.NewText("Key", rt, "", KitLayout.LabelSize, KitLayout.Paper, TextAlignmentOptions.Center, Style);
            text.enableWordWrapping = false;
            KitText.Stretch(text.rectTransform, 0f, 0f, 0f, 0f);
            return b;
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
                var canvas = moneyHud.GetComponentInParent<Canvas>(true);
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
                    g.rectTransform.GetWorldCorners(corners);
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
            page.GetWorldCorners(c);
            var rc = page.GetComponentInParent<Canvas>()?.rootCanvas;
            Camera cam = rc && rc.renderMode != RenderMode.ScreenSpaceOverlay ? rc.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(cam, c[1]).y;
        }
    }
}
