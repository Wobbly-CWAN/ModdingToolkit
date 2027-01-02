using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// One local player's overlay for <see cref="ModNotify"/>, under their external UI canvas (Screen Space - Camera, scaled by
    /// the game). The input line sits just above this player's minimap, read from the minimap's own rectangle (its height
    /// changes with the screen's shape and in split-screen), and the feed above the input line, whose row stays free so the
    /// feed doesn't jump when typing starts. The centre text is a little above the middle (the player's character is in the
    /// middle), the headline under the top edge. Text is plain (no rich text: a host's text can't resize or restyle
    /// anything), in the game's font with a dark outline. Nothing here takes clicks.
    /// </summary>
    internal sealed partial class NotifyView : MonoBehaviour
    {
        private const float Margin = 40f, FeedWidth = 780f, InputHeight = 46f, AboveMinimap = 14f, FallbackBase = 420f;
        private const float FeedSize = 30f, CenterSize = 84f, UpperSize = 54f, InputSize = 30f;
        private static readonly Color Outline = new Color32(40, 22, 6, 255);
        private static readonly Color LabelColor = new Color32(255, 230, 128, 255);

        private RectTransform root;
        private TextMeshProUGUI[] lines;
        private TextMeshProUGUI center, upper, inputLabel, inputText;
        private RectTransform inputBox;
        private readonly NotifyFeature.Msg[] shown = new NotifyFeature.Msg[NotifyFeature.FeedLines];
        private string lastInput, lastLabel;
        private float lastWidth = -1f;
        private object controller;
        private RectTransform minimap;
        private float nextLook, baseY = FallbackBase, nextBase;
        private readonly Vector3[] corners = new Vector3[4];

        /// <summary>For the self-test: where the input line's bottom is (units above the view's bottom) and what set it.</summary>
        internal float BaseY => baseY;
        internal bool FromMinimap { get; private set; }

        internal static NotifyView Create(object controller)
        {
            var parent = NotifyGame.OverlayParent(controller);
            if (!parent) return null;
            var go = GameTypes.NewObject($"ModNotify P{NotifyGame.LocalId(controller) + 1}{ButtonCloner.Suffix}", typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.SetAsLastSibling();
            var v = go.AddComponent<NotifyView>();
            v.root = rt;
            v.controller = controller;
            v.Build();
            return v;
        }

        private void Build()
        {
            lines = new TextMeshProUGUI[NotifyFeature.FeedLines];
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = Text("Feed " + i, FeedSize, TextAlignmentOptions.BottomLeft);
                Place(lines[i].rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(Margin, FallbackBase + InputHeight + 8f), FeedWidth);
            }
            center = Text("Center", CenterSize, TextAlignmentOptions.Center);
            Place(center.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 90), 1600f);
            upper = Text("Upper center", UpperSize, TextAlignmentOptions.Top);
            Place(upper.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -96), 1500f);

            var box = GameTypes.NewObject("Input", typeof(RectTransform));
            box.layer = gameObject.layer;
            inputBox = (RectTransform)box.transform;
            inputBox.SetParent(root, false);
            inputBox.anchorMin = inputBox.anchorMax = Vector2.zero; inputBox.pivot = Vector2.zero;
            inputBox.anchoredPosition = new Vector2(Margin - 10f, FallbackBase);
            inputBox.sizeDelta = new Vector2(FeedWidth + 20f, InputHeight);
            var back = box.AddComponent<Image>();
            back.color = new Color(0f, 0f, 0f, 0.55f);
            back.raycastTarget = false;
            inputLabel = Text("Label", InputSize, TextAlignmentOptions.MidlineLeft, inputBox);
            inputText = Text("Text", InputSize, TextAlignmentOptions.MidlineLeft, inputBox);
            inputLabel.color = LabelColor;
            foreach (var t in new[] { inputLabel, inputText })
            {
                var r = t.rectTransform;
                r.anchorMin = new Vector2(0, 0); r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 0.5f);
                r.anchoredPosition = new Vector2(10f, 0); r.sizeDelta = new Vector2(FeedWidth, 0);
                t.enableWordWrapping = false;
                t.overflowMode = TextOverflowModes.Overflow;
            }
            box.SetActive(false);
        }

        private TextMeshProUGUI Text(string name, float size, TextAlignmentOptions align, Transform parent = null)
        {
            var go = GameTypes.NewObject(name, typeof(RectTransform));
            go.layer = gameObject.layer;
            go.transform.SetParent(parent ? parent : root, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.font = NotifyGame.Font();
            t.fontSize = size;
            t.richText = false;
            t.parseCtrlCharacters = false;
            t.raycastTarget = false;
            t.alignment = align;
            t.enableWordWrapping = true;
            t.color = Color.white;
            var mat = OutlineMaterial(t.font);
            if (mat) t.fontSharedMaterial = mat;
            t.text = "";
            go.SetActive(false);
            return t;
        }

        private static void Place(RectTransform r, Vector2 anchor, Vector2 pivotish, Vector2 pos, float width)
        {
            r.anchorMin = r.anchorMax = anchor;
            r.pivot = new Vector2(pivotish.x == 0.5f ? 0.5f : 0f, anchor.y == 1f ? 1f : anchor.y == 0.5f ? 0.5f : 0f);
            r.anchoredPosition = pos;
            r.sizeDelta = new Vector2(width, 100f);
        }

        /// <summary>Draws the player's state. While they type, the feed shows its last lines without fading.</summary>
        [HideFromIl2Cpp]
        internal void Draw(NotifyFeature.State s, float now, bool typing)
        {
            float width = Mathf.Max(200f, root.rect.width);
            bool relayout = s.Dirty || width != lastWidth;
            lastWidth = width;
            float feedWidth = Mathf.Min(FeedWidth, width - 2 * Margin);

            // The feed: the newest lines that still show (all of the last 8 while typing), bottom up.
            int n = 0;
            for (int i = s.Feed.Count - 1; i >= 0 && n < lines.Length; i--)
            {
                var m = s.Feed[i];
                if (!typing && m.Alpha(now) <= 0f) continue;
                shown[n++] = m;
            }
            UpdateBase(now);
            float y = baseY + InputHeight + 8f;
            for (int i = 0; i < lines.Length; i++)
            {
                var t = lines[i];
                if (i >= n) { if (t.gameObject.activeSelf) t.gameObject.SetActive(false); continue; }
                var m = shown[i];
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                if (relayout || t.text != m.Text)
                {
                    t.text = m.Text;
                    float h = t.GetPreferredValues(m.Text, feedWidth, 0f).y;
                    t.rectTransform.sizeDelta = new Vector2(feedWidth, h);
                }
                t.rectTransform.anchoredPosition = new Vector2(Margin, y);
                y += t.rectTransform.sizeDelta.y + 4f;
                var c = m.Color; c.a *= typing ? 1f : m.Alpha(now);
                t.color = c;
            }
            One(center, s.Center, now, width - 2 * Margin, relayout);
            One(upper, s.Upper, now, width - 2 * Margin, relayout);
            // Below the game mode display, so a short message doesn't cover it.
            upper.rectTransform.anchoredPosition = new Vector2(0, -Mathf.Max(96f, HudFeature.Below(s.Controller) + 12f));
            DrawInput(s.Controller, feedWidth, now);
            s.Dirty = false;
        }

        private static void One(TextMeshProUGUI t, NotifyFeature.Msg m, float now, float width, bool relayout)
        {
            if (m == null || m.Alpha(now) <= 0f) { if (t.gameObject.activeSelf) t.gameObject.SetActive(false); return; }
            if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
            if (relayout || t.text != m.Text)
            {
                t.text = m.Text;
                float w = Mathf.Min(width, t.rectTransform.sizeDelta.x);
                t.rectTransform.sizeDelta = new Vector2(w, t.GetPreferredValues(m.Text, w, 0f).y);
            }
            var c = m.Color; c.a *= m.Alpha(now);
            t.color = c;
        }

        /// <summary>
        /// The minimap's top edge in this view, twice a second (it moves with the screen's shape, split-screen and the game's
        /// UI scale). The two canvases can sit at different distances from the camera, so the edge goes through screen space.
        /// </summary>
        private void UpdateBase(float now)
        {
            if (now < nextBase) return;
            nextBase = now + 0.5f;
            try
            {
                if (!minimap && now >= nextLook) { nextLook = now + 2f; minimap = NotifyGame.MinimapRect(controller); }
                if (!minimap) { baseY = FallbackBase; FromMinimap = false; return; }
                var from = minimap.GetComponentInParent<Canvas>();
                var to = root.GetComponentInParent<Canvas>();
                if (!from || !to) return;
                Camera Cam(Canvas c) => c.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.rootCanvas.worldCamera;
                GameArrays.WorldCorners(minimap, corners);
                var top = RectTransformUtility.WorldToScreenPoint(Cam(from), corners[1]);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(root, top, Cam(to), out var local)) return;
                float y = local.y - root.rect.yMin + AboveMinimap;
                // Keep it sane: a minimap measured off-screen (a hidden canvas) leaves the last good place.
                if (y > 0f && y < root.rect.height * 0.6f) { baseY = y; FromMinimap = true; }
            }
            catch (Exception e) { NotifyFeature.Once("minimap-edge", "[notify] couldn't read the minimap's place; the feed uses a fixed one: " + e.Message); minimap = null; }
        }

        [HideFromIl2Cpp]
        private void DrawInput(object controller, float width, float now)
        {
            var line = NotifyInput.LineFor(controller);
            bool open = line != null;
            if (inputBox.gameObject.activeSelf != open) inputBox.gameObject.SetActive(open);
            if (!open) { lastInput = lastLabel = null; return; }
            inputBox.anchoredPosition = new Vector2(Margin - 10f, baseY);
            if (!inputLabel.gameObject.activeSelf) inputLabel.gameObject.SetActive(true);
            if (!inputText.gameObject.activeSelf) inputText.gameObject.SetActive(true);
            inputBox.sizeDelta = new Vector2(width + 20f, InputHeight);
            if (lastLabel != line.Label)
            {
                lastLabel = line.Label;
                inputLabel.text = line.Label;
            }
            float labelWidth = string.IsNullOrEmpty(line.Label) ? 0f : inputLabel.GetPreferredValues(line.Label).x + 6f;
            float room = Mathf.Max(40f, width - labelWidth - 10f);
            string typed = line.Text.ToString();
            bool caret = ((int)(now * 2f)) % 2 == 0 || now - line.LastKey < 0.5f;
            string full = typed + (caret ? "|" : " ");
            if (full != lastInput)
            {
                lastInput = full;
                // Longer than the box: show the end, where the caret is.
                string show = full;
                int cut = 0;
                while (show.Length > 2 && inputText.GetPreferredValues(show).x > room)
                {
                    cut += Math.Max(1, show.Length / 10);
                    show = "…" + full.Substring(Math.Min(cut, full.Length - 1));
                }
                inputText.text = show;
            }
            inputText.rectTransform.anchoredPosition = new Vector2(10f + labelWidth, 0);
            inputText.rectTransform.sizeDelta = new Vector2(room, 0);
        }

        private static Material outlineMat;
        private static TMP_FontAsset outlineFont;

        /// <summary>One material for every overlay text: the font's own, with a dark outline (so text reads on snow and sky).</summary>
        internal static Material OutlineMaterial(TMP_FontAsset font)
        {
            if (!font || !font.material) return null;
            if (outlineMat && outlineFont == font) return outlineMat;
            try
            {
                var m = new Material(font.material) { name = font.material.name + " (ModNotify outline)", hideFlags = HideFlags.DontSave };
                m.EnableKeyword(ShaderUtilities.Keyword_Outline);
                m.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.22f);
                m.SetColor(ShaderUtilities.ID_OutlineColor, Outline);
                outlineMat = m; outlineFont = font;
                return m;
            }
            catch { return null; }
        }
    }
}
