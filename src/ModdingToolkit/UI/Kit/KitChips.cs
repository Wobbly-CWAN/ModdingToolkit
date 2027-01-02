using System;
using System.Collections.Generic;
using BepInEx;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// Chips: a custom block of its own (<see cref="MenuPage.AddChips"/>), or the few at the right of a search field
    /// (InputRowView). A Button each, so the pad, Enter and a click press them; a chip is reused by its id, so the cursor
    /// stays on it over a rebuild. The places are KitChipMath's.
    /// </summary>
    internal sealed class KitChips : KitBlockState
    {
        internal const int MostOnSearch = 4;
        private const float Side = 12f, IconSize = 30f, CrossSize = 18f, Between = 6f, TextSize = 24f, Rim = 3f, FaintAlpha = 0.4f;
        private const float LabelSize = 28f, LabelGap = 12f;
        internal static readonly Color Edge = new Color(0.08f, 0.05f, 0.02f, 1f);
        private static readonly Color Chosen = new Color(0.08f, 0.32f, 0.12f, 1f);
        private static Sprite crossSprite;

        private sealed class Chip
        {
            internal RectTransform Root;
            internal Image Frame, Fill, Icon, Cross;
            internal TextMeshProUGUI Text, Count;
            internal Button Button;
            internal CanvasGroup Group;
            internal MenuChip Data;
            internal float Width;
        }

        /// <summary>How far a wrapped block of an ExtraWide window starts under the block above.</summary>
        private const float BlockSpace = 14f;

        /// <summary>1 but in an ExtraWide window (<see cref="KitExtra.K"/>; a wrapped block: <see cref="KitExtra.WrapK"/>).</summary>
        private float K => host?.Extra == null ? 1f : wrap ? host.Extra.Value.WrapK : host.Extra.Value.K;
        private float High => (float)Math.Round(KitChipMath.Height * K);
        private float top;                        // the block's empty space above its chips

        /// <summary>The row or block the chips are in.</summary>
        internal RectTransform Block;
        private readonly Dictionary<string, Chip> byId = new Dictionary<string, Chip>();
        private readonly List<Chip> shown = new List<Chip>();
        private KitHost host;
        private PluginBase owner;
        private Action<MenuChip> pick;
        private TMP_Text styled;

        // the block's own
        private RowSpec spec;
        private bool wrap;
        private string label;
        private TextMeshProUGUI labelText;
        private RectTransform view;               // clips a sliding line
        private float width = -1f, offset;
        private float[] x = new float[0], w = new float[0];
        private int[] line = new int[0];

        internal static void Wire(RowSpec spec, string label, List<MenuChip> chips, Action<MenuChip> onPick, bool wrap)
        {
            spec.CustomCreate = rt => spec.CustomState = new KitChips { Block = rt };
            spec.CustomUpdate = rt =>
            {
                if (!(spec.CustomState is KitChips s)) return;
                s.spec = spec; s.label = label ?? ""; s.wrap = wrap;
                s.Set(KitHost.BuildingHost ?? s.host, spec.Owner, chips, onPick, s.styled);
                s.PlaceBlock();
            };
            spec.CustomTick = (host, rt, onTop) => (spec.CustomState as KitChips)?.Tick(host);
        }

        /// <summary>
        /// The window the block is in, told before its first draw: an ExtraWide one's chips have their size from the start.
        /// </summary>
        internal void Into(KitHost h) => host = h;

        /// <summary>The chips as this build wants them, drawn and measured.</summary>
        internal void Set(KitHost h, PluginBase mod, List<MenuChip> chips, Action<MenuChip> onPick, TMP_Text style)
        {
            host = h ?? host;
            owner = mod; pick = onPick;
            if (style) styled = style; else if (host != null) styled = host.Style;
            if (!view)
            {
                view = KitText.NewUI("Chips", Block);
                view.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                view.gameObject.AddComponent<RectMask2D>();
            }
            shown.Clear();
            var seen = new HashSet<string>();
            if (chips != null)
                foreach (var data in chips)
                {
                    if (!seen.Add(data.Id)) continue;   // one chip to an id
                    if (!byId.TryGetValue(data.Id, out var c) || !c.Root) byId[data.Id] = c = Make(data.Id);
                    c.Data = data;
                    Draw(c);
                    c.Root.SetAsLastSibling();
                    shown.Add(c);
                }
            List<string> gone = null;
            foreach (var kv in byId) if (!seen.Contains(kv.Key)) (gone ?? (gone = new List<string>())).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    if (byId[id].Root) UnityEngine.Object.DestroyImmediate(byId[id].Root.gameObject);
                    byId.Remove(id);
                }
        }

        private Chip Make(string id)
        {
            var c = new Chip { Root = KitText.NewUI("Chip " + id, view) };
            c.Frame = c.Root.gameObject.AddComponent<Image>();
            c.Frame.color = Edge;
            c.Fill = KitText.NewUI("Fill", c.Root).gameObject.AddComponent<Image>();
            c.Fill.raycastTarget = false;
            c.Group = c.Root.gameObject.AddComponent<CanvasGroup>();
            c.Button = c.Root.gameObject.AddComponent<Button>();
            c.Button.transition = Selectable.Transition.None;
            c.Button.targetGraphic = c.Frame;
            c.Button.onClick.AddListener(GameDelegate.Ui(() => Press(c)));
            return c;
        }

        private void Draw(Chip c)
        {
            var d = c.Data;
            float k = K, high = High, between = Between * k;
            KitText.Stretch(c.Fill.rectTransform, Rim * k, Rim * k, Rim * k, Rim * k);
            if (c.Frame.color != Color.white) c.Frame.color = Edge;
            c.Fill.color = d.On ? Chosen : KitLayout.FieldFill;
            c.Group.alpha = d.Enabled ? 1f : FaintAlpha;
            c.Button.interactable = d.Enabled;
            float at = Side * k;
            var sprite = d.Icon?.Sprite;
            if (sprite && !c.Icon) c.Icon = Picture(c, "Icon");
            if (c.Icon)
            {
                c.Icon.gameObject.SetActive(sprite);
                if (sprite) { c.Icon.sprite = sprite; at = Put(c.Icon.rectTransform, at, IconSize * k, IconSize * k) + between; }
            }
            if (!c.Text) c.Text = Words(c, "Text", KitLayout.Paper);
            c.Text.fontSize = TextSize * k;
            c.Text.text = GameFont.Clean(d.Text ?? "");
            at = Put(c.Text.rectTransform, at, Measure(c.Text), high);
            if (d.Count.HasValue && !c.Count) c.Count = Words(c, "Count", new Color(1f, 1f, 1f, 0.7f));
            if (c.Count)
            {
                c.Count.gameObject.SetActive(d.Count.HasValue);
                if (d.Count.HasValue) { c.Count.fontSize = TextSize * k; c.Count.text = d.Count.Value.ToString(); at = Put(c.Count.rectTransform, at + between, Measure(c.Count), high); }
            }
            if (d.Cross && !c.Cross) { c.Cross = Picture(c, "Cross"); c.Cross.sprite = CrossSprite(); }
            if (c.Cross)
            {
                c.Cross.gameObject.SetActive(d.Cross);
                if (d.Cross) at = Put(c.Cross.rectTransform, at + between, CrossSize * k, CrossSize * k);
            }
            c.Width = at + Side * k;
        }

        private static Image Picture(Chip c, string name)
        {
            var img = KitText.NewUI(name, c.Root).gameObject.AddComponent<Image>();
            img.preserveAspect = true; img.raycastTarget = false;
            return img;
        }

        private TextMeshProUGUI Words(Chip c, string name, Color ink)
        {
            var t = KitText.NewText(name, c.Root, "", TextSize * K, ink, TextAlignmentOptions.Midline, styled);
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        private float Measure(TextMeshProUGUI t)
        {
            if (styled && t.font != styled.font) KitText.Style(t, styled, TextSize * K);
            return Mathf.Ceil(t.GetPreferredValues(t.text).x) + 2f;
        }

        /// <summary>A part at <paramref name="left"/> in its chip, centred top to bottom; returns its right edge.</summary>
        private static float Put(RectTransform r, float left, float wide, float high)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(wide, high);
            r.anchoredPosition = new Vector2(left, 0f);
            return left + wide;
        }

        private static void Box(RectTransform r, float left, float top, float wide, float high)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
            r.sizeDelta = new Vector2(wide, high);
            r.anchoredPosition = new Vector2(left, -top);
        }

        /// <summary>The chips side by side against the right edge, <paramref name="inset"/> from it; returns the width they take.</summary>
        internal float PlaceRight(float inset)
        {
            float total = 0f;
            foreach (var c in shown) total += c.Width + (total > 0f ? KitChipMath.Gap : 0f);
            view.anchorMin = view.anchorMax = view.pivot = new Vector2(1f, 0.5f);
            float high = High;
            view.sizeDelta = new Vector2(total, high);
            view.anchoredPosition = new Vector2(-inset, 0f);
            view.SetAsLastSibling();
            float at = 0f;
            foreach (var c in shown)
            {
                Box(c.Root, at, 0f, c.Width, high);
                at += c.Width + KitChipMath.Gap;
            }
            return total;
        }

        /// <summary>The block: the label, then the chips on one sliding line or wrapped; sets the row's height.</summary>
        private void PlaceBlock()
        {
            if (!Block || spec == null) return;
            float have = Block.rect.width;
            if (have > 150f) width = have;
            float room = width > 150f ? width : KitLayout.Column;
            float left = KitLayout.LeftInset;
            float k = K, chipHigh = High;
            // In an ExtraWide window the wrapped blocks of a page share one column for their names, and stand apart.
            bool column = wrap && host?.Extra != null;
            top = column ? BlockSpace : 0f;
            if (label.Length > 0)
            {
                if (!labelText)
                {
                    labelText = KitText.NewText("Label", Block, "", LabelSize * k, KitLayout.Ink, TextAlignmentOptions.MidlineLeft, styled);
                    labelText.enableWordWrapping = false; labelText.overflowMode = TextOverflowModes.Ellipsis;
                }
                if (styled && labelText.font != styled.font) KitText.Style(labelText, styled, LabelSize * k);
                labelText.fontSize = LabelSize * k;
                float wide = 0f;
                if (column)
                    foreach (var other in host.Specs)
                        if (other.ChipWrap && other.Side == spec.Side && !string.IsNullOrEmpty(other.ChipLabel))
                            wide = Mathf.Max(wide, labelText.GetPreferredValues(GameFont.Clean(other.ChipLabel)).x);
                labelText.text = GameFont.Clean(label);
                wide = Mathf.Max(wide, labelText.GetPreferredValues(labelText.text).x);
                float lw = Mathf.Min(Mathf.Ceil(wide) + 2f, room / 2f);
                Box(labelText.rectTransform, left, top, lw, chipHigh);
                left += lw + (column ? 14f * k : LabelGap * k);
            }
            else if (labelText) labelText.text = "";
            float free = Mathf.Max(1f, room - left - KitLayout.RightMargin);
            int n = shown.Count;
            if (x.Length != n) { x = new float[n]; w = new float[n]; line = new int[n]; }
            var widths = new float[n];
            for (int i = 0; i < n; i++) widths[i] = shown[i].Width;
            int lines = KitChipMath.Lay(widths, free, wrap, x, line, w);
            float high = KitChipMath.Tall(lines, chipHigh);
            Box(view, left, top, free, high);
            offset = wrap ? 0f : KitChipMath.Slide(x, w, n, -1, free, offset);
            Move();
            spec.CustomHeight = high + top;
        }

        private void Move()
        {
            float high = High;
            for (int i = 0; i < shown.Count; i++)
                if (shown[i].Root) Box(shown[i].Root, x[i] - offset, line[i] * (high + KitChipMath.Gap), w[i], high);
        }

        private void Tick(KitHost h)
        {
            if (!Block || spec == null || !view) return;
            bool styleNew = host == null || styled != h.Style;
            host = h;
            if (styleNew || (Block.rect.width > 150f && Mathf.Abs(Block.rect.width - width) > 0.5f))
            {
                if (styleNew) { styled = h.Style; foreach (var c in shown) Draw(c); }
                PlaceBlock();
            }
            if (Mathf.Abs(Block.parent is RectTransform row ? row.rect.height - spec.CustomHeight : 0f) > 0.5f)
            {
                h.Redraw(spec);   // the lines changed with the width: the row's height, then where the cursor goes
                h.Relink();
                return;
            }
            int at = NumberOf(h.Selected);
            Frames(at);
            if (wrap) return;
            float slid = KitChipMath.Slide(x, w, shown.Count, at, view.rect.width, offset);
            if (Mathf.Abs(slid - offset) > 0.5f) { offset = slid; Move(); }
        }

        /// <summary>A white frame on the cursor's chip, a dark one on the others.</summary>
        internal void Frames(int at)
        {
            for (int i = 0; i < shown.Count; i++) if (shown[i].Frame) shown[i].Frame.color = i == at ? Color.white : Edge;
        }

        private void Press(Chip c)
        {
            var d = c.Data;
            if (d == null || !d.Enabled || !c.Root || host == null) return;
            if (!host.TakeKeptText(host.ViewOf(c.Root.gameObject)?.Spec) || !c.Root) return;
            if (d.SubPage != null)
            {
                if (host.HasPage) Callbacks.Guard(owner, $"opening '{d.Text}'", () => host.OpenFrom(owner, d.Text, d.SubPage, c.Root.gameObject));
            }
            else if (pick != null) Callbacks.Guard(owner, $"the chip '{d.Text}'", () => pick(d));
        }

        /// <summary>Left and right from <paramref name="first"/> along the chips that take the cursor; up and down as given.</summary>
        internal void LinkAfter(Selectable first, Selectable up, Selectable down)
        {
            var along = new List<Selectable> { first };
            foreach (var c in shown) if (c.Data.Enabled && c.Button) along.Add(c.Button);
            for (int i = 0; i < along.Count; i++)
                along[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnDown = down,
                    selectOnLeft = i > 0 ? along[i - 1] : null, selectOnRight = i < along.Count - 1 ? along[i + 1] : null,
                };
        }

        internal override int NumberOf(GameObject control)
        {
            if (!control) return -1;
            for (int i = 0; i < shown.Count; i++) if (shown[i].Root && shown[i].Root.gameObject == control) return i;
            return -1;
        }

        internal override GameObject Control(int number) =>
            number >= 0 && number < shown.Count && shown[number].Root ? shown[number].Root.gameObject : null;

        /// <summary>A small grey cross with a dark rim.</summary>
        internal static Sprite CrossSprite()
        {
            if (crossSprite) return crossSprite;
            crossSprite = KitColourWheel.Drawn(48, (x, y) =>
            {
                float d = Mathf.Min(KitSwatches.Line(x, y, 12f, 12f, 36f, 36f), KitSwatches.Line(x, y, 12f, 36f, 36f, 12f));
                var c = d <= 4f ? new Color(0.78f, 0.78f, 0.78f, 1f) : Edge;
                c.a = Mathf.Clamp01(7.5f - d);
                return c;
            });
            return crossSprite;
        }
    }
}
