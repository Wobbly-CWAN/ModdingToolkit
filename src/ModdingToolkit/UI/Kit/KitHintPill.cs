using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// The keys under an ExtraWide window: on a dark pill, for each group the game's pictures of the keys (or a white cap with
    /// the key's name) and what they do. Which groups is KitHintList's; built again only when something in it changed.
    /// </summary>
    internal sealed class KitHintPill
    {
        private const float Side = 22f, Between = 34f, BetweenKeys = 4f, BeforeText = 10f;
        private static readonly Color Dark = new Color(30f / 255f, 24f / 255f, 20f / 255f, 0.75f), CapInk = new Color(30f / 255f, 24f / 255f, 20f / 255f, 1f);
        private static Sprite round;

        private readonly RectTransform root;
        private readonly TMP_Text style;
        private float bottom, height, textSize, room;

        // What it was built for.
        private bool built, pad, wheel, pictures, search, deeper, tabCloses;
        private readonly List<string> missing = new List<string>();   // pictures the game didn't have: caps instead
        private static bool missingLogged;
        private string pick, options, tabs;
        private float builtRoom, builtText, nextTry;
        private int builtController;

        /// <summary>What it says, for the test seam.</summary>
        internal string Words { get; private set; } = "";

        internal KitHintPill(RectTransform parent, TMP_Text style)
        {
            this.style = style;
            root = KitText.NewUI("Kit keys (ModdingToolkit)", parent);
            var back = root.gameObject.AddComponent<Image>();
            back.sprite = Round(); back.type = Image.Type.Sliced; back.color = Dark; back.raycastTarget = false;
        }

        private static Sprite Round()
        {
            if (round) return round;
            round = KitColourWheel.Drawn(32, (x, y) =>
            {
                float qx = Mathf.Max(Mathf.Abs(x - 16f) - 4f, 0f), qy = Mathf.Max(Mathf.Abs(y - 16f) - 4f, 0f);
                return new Color(1f, 1f, 1f, Mathf.Clamp01(12.5f - Mathf.Sqrt(qx * qx + qy * qy)));
            }, new Vector4(13f, 13f, 13f, 13f));
            return round;
        }

        /// <summary>Where it sits: centred, its bottom at <paramref name="bottomY"/>, never wider than <paramref name="widest"/>.</summary>
        internal void Place(float bottomY, float high, float text, float widest)
        {
            bottom = bottomY; height = high; textSize = text; room = widest;
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, bottom);
            root.sizeDelta = new Vector2(root.sizeDelta.x, height);
        }

        internal void Show(PlayerController pc, bool onPad, bool onWheel, bool grid, string pickText, string optionsText, string tabsText, bool hasSearch, bool goesBack, bool closesOnTab)
        {
            if (!root || height <= 0f) return;
            Player rp = null;
            int controller = -1;
            if (onPad)
            {
                try
                {
                    rp = pc ? pc.GetPlayerControllerInputManager()?.GetRewiredPlayer() : null;
                    var last = rp != null ? GameInput.LastActive(rp) : null;
                    if (last != null) controller = last.id;
                }
                catch (Exception) { rp = null; }
            }
            if (built && pad == onPad && wheel == onWheel && pictures == grid && pick == pickText && options == optionsText && tabs == tabsText
                && search == hasSearch && deeper == goesBack && tabCloses == closesOnTab && builtRoom == room && builtText == textSize && builtController == controller
                && !Found(rp)) return;
            built = true; pad = onPad; wheel = onWheel; pictures = grid; pick = pickText; options = optionsText; tabs = tabsText;
            search = hasSearch; deeper = goesBack; tabCloses = closesOnTab; builtRoom = room; builtText = textSize; builtController = controller;
            Build(rp);
        }

        /// <summary>A picture missing at the last build is in memory now (looked for now and then).</summary>
        private bool Found(Player rp)
        {
            if (missing.Count == 0 || Time.unscaledTime < nextTry) return false;
            nextTry = Time.unscaledTime + 5f;
            foreach (var name in missing) if (HintsFeature.KeyPicture(name, pad, rp)) return true;
            return false;
        }

        private void Build(Player rp)
        {
            missing.Clear();
            nextTry = Time.unscaledTime + 1f;
            for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(root.GetChild(i).gameObject);
            var groups = wheel ? KitHintList.Wheel(pad) : KitHintList.Page(pad, pictures, pick ?? "", options, tabs, search, deeper, tabCloses);
            var parts = new List<RectTransform>();
            var widths = new List<float>();
            foreach (var g in groups)
            {
                var part = KitText.NewUI("Group", root);
                float at = 0f;
                foreach (var key in g.Keys)
                {
                    if (at > 0f) at += BetweenKeys;
                    var sprite = key.Picture != null ? HintsFeature.KeyPicture(key.Picture, pad, rp) : null;
                    if (key.Picture != null && !sprite) missing.Add(key.Picture);   // the game's pictures may not be in memory yet
                    at = sprite ? Picture(part, sprite, at) : Cap(part, key.Cap, at);
                }
                at += BeforeText;
                at = Word(part, g.Text, at, Color.white);
                parts.Add(part);
                widths.Add(at);
            }
            var all = new List<KitHintList.Group>(groups);
            KitHintList.Cut(groups, widths, room - 2f * Side, Between);
            float x = Side;
            int n = 0;
            for (int i = 0; i < all.Count; i++)
            {
                bool shown = n < groups.Count && all[i] == groups[n];
                parts[i].gameObject.SetActive(shown);
                if (!shown) continue;
                Put(parts[i], x, widths[n], height);
                x += widths[n] + Between;
                n++;
            }
            root.sizeDelta = new Vector2(x - Between + Side, height);
            if (missing.Count > 0 && !missingLogged)
            {
                missingLogged = true;
                ModdingToolkitPlugin.LogSource?.LogInfo("Kit: no picture (yet) for " + string.Join(", ", missing.ToArray()) + "; the key's name shows instead");
            }
            Words = KitHintList.Words(groups);
        }

        private float Picture(RectTransform part, Sprite sprite, float at)
        {
            var img = KitText.NewUI("Key", part).gameObject.AddComponent<Image>();
            img.sprite = sprite; img.preserveAspect = true; img.raycastTarget = false;
            float high = textSize * 1.2f, wide = Mathf.Min(high * sprite.rect.width / sprite.rect.height, high * HintLayout.Widest);
            Put(img.rectTransform, at, wide, high);
            return at + wide;
        }

        private float Cap(RectTransform part, string word, float at)
        {
            var cap = KitText.NewUI("Cap", part);
            var back = cap.gameObject.AddComponent<Image>();
            back.sprite = Round(); back.type = Image.Type.Sliced; back.color = Color.white; back.raycastTarget = false;
            var text = KitText.NewText("Word", cap, word, textSize * 0.8f, CapInk, TextAlignmentOptions.Center, style);
            text.enableWordWrapping = false; text.fontStyle = FontStyles.Bold;
            KitText.Stretch(text.rectTransform, 0f, 0f, 0f, 0f);
            float high = textSize * 1.2f, wide = Mathf.Max(high, Mathf.Ceil(text.GetPreferredValues(word).x) + textSize * 0.5f);
            Put(cap, at, wide, high);
            return at + wide;
        }

        private float Word(RectTransform part, string word, float at, Color ink)
        {
            var text = KitText.NewText("Text", part, GameFont.Clean(word ?? ""), textSize, ink, TextAlignmentOptions.MidlineLeft, style);
            text.enableWordWrapping = false;
            float wide = Mathf.Ceil(text.GetPreferredValues(text.text).x) + 2f;
            Put(text.rectTransform, at, wide, height);
            return at + wide;
        }

        private static void Put(RectTransform r, float left, float wide, float high)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(wide, high);
            r.anchoredPosition = new Vector2(left, 0f);
        }
    }
}
