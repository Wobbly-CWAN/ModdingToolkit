using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>A key square: a white rounded cap with the key's name. The windows' key pill and the hint line draw the
    /// same one.</summary>
    internal static class KitCap
    {
        private static readonly Color Ink = new Color(30f / 255f, 24f / 255f, 20f / 255f, 1f);
        private static Sprite round;

        internal static Sprite Round()
        {
            if (round) return round;
            round = KitColourWheel.Drawn(32, (x, y) =>
            {
                float qx = Mathf.Max(Mathf.Abs(x - 16f) - 4f, 0f), qy = Mathf.Max(Mathf.Abs(y - 16f) - 4f, 0f);
                return new Color(1f, 1f, 1f, Mathf.Clamp01(12.5f - Mathf.Sqrt(qx * qx + qy * qy)));
            }, new Vector4(13f, 13f, 13f, 13f));
            return round;
        }

        /// <summary>Makes <paramref name="cap"/> a cap's background and returns its letters.</summary>
        internal static TextMeshProUGUI Make(RectTransform cap, TMP_Text style)
        {
            var back = cap.gameObject.GetComponent<Image>();
            if (!back) back = cap.gameObject.AddComponent<Image>();
            back.sprite = Round(); back.type = Image.Type.Sliced; back.color = Color.white; back.raycastTarget = false;
            var text = KitText.NewText("Word", cap, "", 10f, Ink, TextAlignmentOptions.Center, style);
            text.enableWordWrapping = false; text.fontStyle = FontStyles.Bold;
            KitText.Stretch(text.rectTransform, 0f, 0f, 0f, 0f);
            return text;
        }

        /// <summary>Writes the word, for text of <paramref name="textSize"/> beside it, and returns the cap's size: 1.2 of
        /// that high and never narrower than high.</summary>
        internal static Vector2 Fill(TextMeshProUGUI text, string word, float textSize)
        {
            text.fontSize = textSize * 0.8f;
            text.text = word ?? "";
            float high = textSize * 1.2f;
            return new Vector2(Mathf.Max(high, Mathf.Ceil(text.GetPreferredValues(text.text).x) + textSize * 0.5f), high);
        }

        /// <summary>A new cap under <paramref name="part"/>, its left end at <paramref name="at"/>; returns its right end.</summary>
        internal static float Draw(RectTransform part, string word, float at, float textSize, TMP_Text style)
        {
            var cap = KitText.NewUI("Cap", part);
            var size = Fill(Make(cap, style), word, textSize);
            cap.anchorMin = cap.anchorMax = cap.pivot = new Vector2(0f, 0.5f);
            cap.sizeDelta = size;
            cap.anchoredPosition = new Vector2(at, 0f);
            return at + size.x;
        }
    }
}
