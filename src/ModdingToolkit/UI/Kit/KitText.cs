using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// Hand-built UI in the game's font: plain rects, texts, rules, scrolling text blocks (the text area and text views: a
    /// TMP text in a ScrollRect with a RectMask2D viewport, no nested Canvas) and badges. No game types here.
    /// </summary>
    internal static class KitText
    {
        internal static RectTransform NewUI(string name, Transform parent)
        {
            var go = GameTypes.NewObject(name, typeof(RectTransform));
            if (parent) go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            if (parent) rt.SetParent(parent, false);
            return rt;
        }

        internal static void Stretch(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom); rt.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>A TMP text in the game's font (the style's font and material when given), fixed size, no raycasts.</summary>
        internal static TextMeshProUGUI NewText(string name, Transform parent, string text, float size, Color color, TextAlignmentOptions align, TMP_Text style)
        {
            var rt = NewUI(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            Style(t, style, size);
            t.color = color;
            t.alignment = align;
            t.enableWordWrapping = true;
            t.richText = true;
            t.raycastTarget = false;
            t.text = text ?? "";
            return t;
        }

        /// <summary>The game's font at a fixed size (auto-size off).</summary>
        internal static void Style(TMP_Text t, TMP_Text style, float size)
        {
            if (style && style.font) { t.font = style.font; t.fontSharedMaterial = style.fontSharedMaterial; }
            else { var f = KitPrefabs.Font(null); if (f) t.font = f; }
            t.enableAutoSizing = false;
            t.fontSize = size;
        }

        /// <summary>A thin line across <paramref name="parent"/> at the given height from its bottom.</summary>
        internal static Image Rule(Transform parent, float left, float right, float y, float thickness, Color color)
        {
            var rule = NewUI("Rule", parent);
            var img = rule.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.color = color;
            rule.anchorMin = new Vector2(0f, 0f); rule.anchorMax = new Vector2(1f, 0f);
            rule.pivot = new Vector2(0.5f, 0f);
            rule.offsetMin = new Vector2(left, y); rule.offsetMax = new Vector2(-right, y + thickness);
            return img;
        }

        /// <summary>
        /// Fills the text area with <paramref name="lines"/> and returns its height: what the text needs, within the room the
        /// rows leave (<paramref name="room"/>, before the gap), else up to about a third of the page, in whole lines (at least
        /// one); the rest scrolls. <paramref name="gap"/> is the space to leave under it (a header's own space above its letters
        /// counts); <paramref name="needed"/> is the height the whole text wants.
        /// </summary>
        internal static float FitInfo(Block info, IList<string> lines, float room, float total, bool firstIsHeader, out float gap, out float needed)
        {
            var clean = new List<string>(lines.Count);
            foreach (var l in lines) clean.Add(GameFont.Clean(l));
            info.Text.text = string.Join("\n", clean.ToArray());
            float width = info.Root.rect.width - (KitLayout.LeftInset - 8f) - 10f;
            needed = info.NeededHeight(width);
            float minH = KitLayout.InfoSize * KitLayout.LineFactor + 12f;
            gap = KitLayout.InfoRowsGap - (firstIsHeader ? KitLayout.HeaderTopSpace : 0f);
            float avail = room - gap;
            float h = Mathf.Min(needed, Mathf.Max(avail, Mathf.Max(minH, total * 0.33f)));
            if (h < needed)
            {
                float line = info.Text.GetPreferredValues("A\nA", width, 0f).y - info.Text.GetPreferredValues("A", width, 0f).y;
                if (line > 1f) h = Mathf.Max(12f + line * Mathf.Max(1f, Mathf.Floor((h - 12f) / line)), minH);
            }
            return h;
        }

        /// <summary>A scrolling block of text: a translucent back, a RectMask2D viewport and a TMP text sized to its content.</summary>
        internal sealed class Block
        {
            internal RectTransform Root;
            internal Image Back;
            internal ScrollRect Scroll;
            internal TextMeshProUGUI Text;

            internal static Block Make(string name, Transform parent, float size, TMP_Text style, float padLeft, float padRight)
            {
                var b = new Block();
                b.Root = NewUI(name, parent);
                b.Back = b.Root.gameObject.AddComponent<Image>();
                b.Back.color = KitLayout.AreaBack;
                b.Back.raycastTarget = true;   // the mouse wheel scrolls it
                b.Scroll = b.Root.gameObject.AddComponent<ScrollRect>();
                b.Scroll.horizontal = false; b.Scroll.vertical = true;
                b.Scroll.movementType = ScrollRect.MovementType.Clamped;
                b.Scroll.inertia = false;
                b.Scroll.scrollSensitivity = 30f;
                var vp = NewUI("Viewport", b.Root);
                Stretch(vp, padLeft, 6f, padRight, 6f);
                vp.gameObject.AddComponent<RectMask2D>();
                b.Text = NewText("Text", vp, "", size, KitLayout.Paper, TextAlignmentOptions.TopLeft, style);
                var trt = b.Text.rectTransform;
                trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f); trt.pivot = new Vector2(0.5f, 1f);
                trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
                b.Text.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                b.Scroll.viewport = vp;
                b.Scroll.content = trt;
                return b;
            }

            /// <summary>The text's height laid out at the viewport's width, plus the viewport's padding.</summary>
            internal float NeededHeight(float width)
            {
                float w = Mathf.Max(10f, width);
                return Text.GetPreferredValues(Text.text, w, 0f).y + 12f;
            }

            /// <summary>Scrolls by a stick or key amount (-1..1 per frame, up positive).</summary>
            internal void ScrollBy(float amount)
            {
                if (!Scroll || !Scroll.content || !Scroll.viewport) return;
                float h = Scroll.content.rect.height - Scroll.viewport.rect.height;
                if (h <= 0f) return;
                Scroll.verticalNormalizedPosition = Mathf.Clamp01(Scroll.verticalNormalizedPosition + amount * 900f * Mathf.Max(Time.unscaledDeltaTime, 1f / 60f) / h);
            }
        }

        /// <summary>A small coloured tag with a short text, anchored to the right of its parent.</summary>
        internal sealed class Badge
        {
            internal RectTransform Root;
            internal Image Back;
            internal TextMeshProUGUI Text;

            internal static Badge Make(Transform parent, TMP_Text style)
            {
                var b = new Badge();
                b.Root = NewUI("Badge", parent);
                b.Root.anchorMin = b.Root.anchorMax = new Vector2(1f, 0.5f);
                b.Root.pivot = new Vector2(1f, 0.5f);
                b.Back = b.Root.gameObject.AddComponent<Image>();
                b.Back.raycastTarget = false;
                var le = b.Root.gameObject.AddComponent<LayoutElement>();
                le.ignoreLayout = true;
                b.Text = NewText("Text", b.Root, "", KitLayout.BadgeSize, Color.white, TextAlignmentOptions.Center, style);
                b.Text.enableWordWrapping = false;
                b.Text.fontStyle = FontStyles.Bold;
                Stretch(b.Text.rectTransform, 4f, 0f, 4f, 0f);
                return b;
            }

            /// <summary>Its width as shown, or 0 when hidden.</summary>
            internal float Width => Root && Root.gameObject.activeSelf ? Root.sizeDelta.x : 0f;

            /// <summary>Shows <paramref name="text"/> (null hides it) with its right edge at <paramref name="right"/> from the parent's right; returns its width (0 when hidden).</summary>
            internal float Set(string text, Color? color, float right)
            {
                if (string.IsNullOrEmpty(text)) { Root.gameObject.SetActive(false); return 0f; }
                Root.gameObject.SetActive(true);
                Text.text = GameFont.Clean(text);
                Back.color = color ?? KitLayout.BadgeBack;
                float w = Mathf.Min(Text.GetPreferredValues(Text.text).x + 16f, 200f);
                Root.sizeDelta = new Vector2(w, 32f);
                Root.anchoredPosition = new Vector2(-right, 0f);
                return w;
            }
        }
    }
}
