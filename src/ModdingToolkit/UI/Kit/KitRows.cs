using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// One drawn row on the Tab menu. Views are plain classes over the game objects they made, reused between builds by
    /// drawer and label (<see cref="KitPageView"/>). <see cref="Bind"/> draws a spec; <see cref="Relabel"/> re-reads its getters.
    /// Event owners (knowledge/ui-kit.md, "One owner per event"): a button row's press is its own Button.onClick; an arrow
    /// row's left/right are its arrow Buttons, whose onClick the kit replaced, and its press is <see cref="KitRowPress"/>.
    /// </summary>
    internal abstract class KitRowView
    {
        internal KitHost Host;
        internal RectTransform Root;
        internal Selectable Sel;          // null: the cursor skips it
        internal RowSpec Spec;
        internal CanvasGroup Group;
        internal Image IconImage;
        internal TMP_Text LabelText;

        /// <summary>The object the cursor goes to: the row's Selectable (the row itself, or a custom block's first control).</summary>
        internal GameObject Go => Sel ? Sel.gameObject : Root ? Root.gameObject : null;
        /// <summary>Where the cursor enters from the row above and from the row below (a custom block's first and last lines).</summary>
        internal virtual Selectable NavTop => Sel;
        internal virtual Selectable NavBottom => Sel;

        /// <summary>Explicit up/down to the neighbouring rows.</summary>
        internal virtual void Link(Selectable up, Selectable down)
        {
            if (!Sel) return;
            Sel.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnDown = down };
        }
        internal abstract string Drawer { get; }
        internal abstract float Height { get; }

        internal abstract void Bind(RowSpec spec);
        internal virtual void Relabel() { }
        /// <summary>The value the row shows (for the test seam): the right slot, or the arrow row's value.</summary>
        internal virtual string ShownValue => "";

        protected void Grey(bool enabled)
        {
            if (!Root) return;
            if (!Group) Group = Root.gameObject.AddComponent<CanvasGroup>();
            Group.alpha = enabled ? 1f : KitLayout.GreyAlpha;
            Group.interactable = true;    // still focusable: its help shows
            Group.blocksRaycasts = true;
        }

        internal bool Greyed => Group && Group.alpha < 0.99f;

        protected void SetHeight(float h)
        {
            if (Root) Root.sizeDelta = new Vector2(Root.sizeDelta.x, h);
        }

        protected Image MakeIcon(Transform parent)
        {
            var rt = KitText.NewUI("Icon", parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>Shows the spec's icon; true when there's one (an icon that can't load keeps its empty slot).</summary>
        protected bool ShowIcon(RowSpec s)
        {
            if (!IconImage) return false;
            bool has = s.Icon != null;
            IconImage.gameObject.SetActive(has);
            if (!has) return false;
            var sp = KitIcons.ForRow(s.Icon, s.Owner);
            IconImage.sprite = sp;
            IconImage.color = sp ? Color.white : new Color(1f, 1f, 1f, 0f);
            return true;
        }

        internal void Destroy()
        {
            if (Spec != null && ReferenceEquals(Spec.View, this)) Spec.View = null;
            Spec?.CustomState?.Gone();
            if (Root) { Root.gameObject.SetActive(false); UnityEngine.Object.Destroy(Root.gameObject); }
            Root = null;
        }

        /// <summary>
        /// A clone of the host's Sandbox text button as this row's root: the press wired to the host (the game's Set callback,
        /// or a listener on the main menu, which has no player), the title restyled at the label size and an icon slot. Null
        /// when the host has no button prefab. <paramref name="plain"/>: a row that isn't a button (checkbox, input) keeps the
        /// button's press, sound and navigation but not its look: no background, and the label in the Options rows' colours
        /// (ink, white with the cursor on it), driven by the game's own selection states.
        /// </summary>
        internal static UIPlayerBasedSandBoxTextMenuButton SandboxRow(KitHost host, KitRowView v, string name, bool plain = false)
        {
            var prefab = host.ButtonPrefab;
            if (!prefab) return null;
            var b = KitPrefabs.Clone(prefab, host.Content, name);
            v.Root = (RectTransform)b.transform;
            if (host.Pc) b.Set("", GameDelegate.Of<SandboxMenuItemCallback>((Action<PlayerController>)(pc => host.Press(v))), host.Pc);
            else
            {
                // The main menu has no player: the button's own callback needs one, so the press is a listener of the kit's.
                b.Set("", null, null);
                var btn = b.GetComponent<Button>();
                if (btn) btn.onClick.AddListener(GameDelegate.Ui(() => host.Press(v)));
            }
            v.Sel = b.GetComponent<Selectable>();
            var title = KitPrefabs.ButtonTitle[b];
            v.LabelText = title;
            if (title)
            {
                KitText.Style(title, title, KitLayout.LabelSize);
                title.alignment = TextAlignmentOptions.MidlineLeft;
                title.enableWordWrapping = false;
                title.overflowMode = TextOverflowModes.Ellipsis;
                var trt = title.rectTransform;
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.pivot = new Vector2(0.5f, 0.5f);
            }
            v.IconImage = v.MakeIcon(v.Root);
            var irt = v.IconImage.rectTransform;
            irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f);
            irt.pivot = new Vector2(0f, 0.5f);
            irt.sizeDelta = new Vector2(KitLayout.IconSize, KitLayout.IconSize);
            irt.anchoredPosition = new Vector2(KitLayout.LeftInset, 0f);
            v.IconImage.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            v.Root.gameObject.AddComponent<KitRowHover>().View = v;
            if (plain)
            {
                if (title) KitText.Style(title, title, KitLayout.ArrowLabelSize);   // the arrow and slider rows' label size
                Plain(v.Sel, title);
            }
            return b;
        }

        /// <summary>A Sandbox button drawn as a plain row: its background clear (it still takes clicks), its label tinted by the selection state.</summary>
        private static void Plain(Selectable sel, TMP_Text title)
        {
            if (!sel) return;
            var img = sel.targetGraphic as Image ?? sel.GetComponent<Image>();
            if (img) { img.sprite = null; img.color = new Color(1f, 1f, 1f, 0f); img.raycastTarget = true; }
            if (!title) { sel.transition = Selectable.Transition.None; return; }
            title.color = Color.white;   // the tint below is the colour shown
            sel.transition = Selectable.Transition.ColorTint;
            sel.targetGraphic = title;
            var cb = sel.colors;
            cb.normalColor = KitLayout.Ink;
            cb.highlightedColor = cb.selectedColor = KitLayout.LabelSelected;
            cb.pressedColor = KitLayout.LabelPressed;
            cb.disabledColor = KitLayout.LabelDisabled;
            cb.colorMultiplier = 1f; cb.fadeDuration = 0.1f;   // the Options rows' fade
            sel.colors = cb;
        }

        protected static string Clean(string s) => GameFont.Clean(s ?? "");
    }

    /// <summary>The values of arrow rows, from their getters (a getter that throws is logged with its mod and reads as the default).</summary>
    internal static class KitValues
    {
        internal static string Shown(RowSpec r)
        {
            switch (r.Kind)
            {
                case RowKind.Toggle: return KitPrefabs.OnOff()[GetBool(r) ? 1 : 0];
                case RowKind.Choice:
                {
                    int n = r.Options?.Count ?? 0;
                    if (n == 0) return "";
                    return GameFont.Clean(r.Options[Mathf.Clamp(GetInt(r), 0, n - 1)] ?? "");
                }
                case RowKind.Stepper:
                case RowKind.Slider:
                {
                    float v = GetFloat(r, 0f);
                    string text;
                    try { text = v.ToString(string.IsNullOrEmpty(r.Format) ? "0.0" : r.Format, CultureInfo.InvariantCulture); }
                    catch (FormatException) { text = v.ToString(CultureInfo.InvariantCulture); }
                    return GameFont.Clean(text + (r.Suffix ?? ""));
                }
                default: return "";
            }
        }

        internal static bool GetBool(RowSpec r) => Callbacks.Guard(r.Owner, r.What, () => r.GetBool != null && r.GetBool(), false);
        internal static int GetInt(RowSpec r) => Callbacks.Guard(r.Owner, r.What, () => r.GetInt != null ? r.GetInt() : 0, 0);
        internal static float GetFloat(RowSpec r, float fallback) => Callbacks.Guard(r.Owner, r.What, () => r.GetFloat != null ? r.GetFloat() : fallback, fallback);

        internal static bool IsArrow(RowKind k) => k == RowKind.Toggle || k == RowKind.Choice || k == RowKind.Stepper || k == RowKind.Slider;

        internal static string GetString(RowSpec r) => Callbacks.Guard(r.Owner, r.What, () => r.GetString != null ? r.GetString() ?? "" : "", "");

        /// <summary>A float as a row shows it: its format and suffix.</summary>
        internal static string Format(RowSpec r, float v)
        {
            string text;
            try { text = v.ToString(string.IsNullOrEmpty(r.Format) ? "0.0" : r.Format, CultureInfo.InvariantCulture); }
            catch (FormatException) { text = v.ToString(CultureInfo.InvariantCulture); }
            return GameFont.Clean(text + (r.Suffix ?? ""));
        }
    }

    /// <summary>
    /// A Sandbox text button (the Tab menu's own row): [icon] [label] … [badge] [value]. Buttons, submenus, game pages and root
    /// entries; arrow rows too when the Options arrow row isn't there. The press is the button's own onClick (pad A, Enter,
    /// a click), through the game's Set callback.
    /// </summary>
    internal sealed class ButtonRowView : KitRowView
    {
        private TextMeshProUGUI value;
        private KitText.Badge badge;

        internal override string Drawer => "button";
        internal override float Height => KitLayout.ButtonRowHeight;

        internal static ButtonRowView Make(KitHost host)
        {
            var v = new ButtonRowView { Host = host };
            var b = SandboxRow(host, v, "Kit row (ModdingToolkit)");
            if (!b) return null;
            var title = v.LabelText;
            v.value = KitText.NewText("Value", v.Root, "", KitLayout.ValueSize, title ? title.color : KitLayout.Paper, TextAlignmentOptions.MidlineRight, title);
            v.value.enableWordWrapping = false;
            var vrt = v.value.rectTransform;
            vrt.anchorMin = new Vector2(1f, 0f); vrt.anchorMax = new Vector2(1f, 1f); vrt.pivot = new Vector2(1f, 0.5f);
            vrt.anchoredPosition = new Vector2(-KitLayout.ValueRight, 0f);
            v.value.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            v.badge = KitText.Badge.Make(v.Root, title);
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            Root.name = "Kit row: " + s.Label + " (ModdingToolkit)";
            bool icon = ShowIcon(s);
            if (LabelText) LabelText.text = Clean(s.Label);
            Relabel();
            Grey(s.Enabled);
            SetHeight(Height);
            Layout(icon);
        }

        internal override void Relabel()
        {
            if (Spec == null || !value) return;
            value.text = SlotText(Spec);
            Layout(IconImage && IconImage.gameObject.activeSelf);
        }

        /// <summary>The right slot: the mod's value, the arrow row's value when drawn as a button, and "&gt;" on rows that open a page.</summary>
        private static string SlotText(RowSpec s)
        {
            string v = KitValues.IsArrow(s.Kind) ? KitValues.Shown(s) : Clean(s.Value);
            bool opens = s.Kind == RowKind.SubMenu || s.Kind == RowKind.GamePage || s.Kind == RowKind.Root;
            if (!opens) return v;
            return string.IsNullOrEmpty(v) ? ">" : v + "  >";
        }

        internal override string ShownValue => Spec == null ? "" : KitValues.IsArrow(Spec.Kind) ? KitValues.Shown(Spec) : Clean(Spec.Value);

        /// <summary>The width the row needs for its icon, label, badge and value (a window sizes its button rows to this).</summary>
        internal float NaturalWidth()
        {
            bool icon = IconImage && IconImage.gameObject.activeSelf;
            float w = KitLayout.LabelLeft(icon) + KitLayout.ValueRight + KitLayout.LeftInset;
            if (LabelText && !string.IsNullOrEmpty(LabelText.text)) w += LabelText.GetPreferredValues(LabelText.text).x;
            if (value && !string.IsNullOrEmpty(value.text)) w += value.rectTransform.sizeDelta.x + KitLayout.LabelValueGap;
            float bw = badge.Width;
            if (bw > 0f) w += bw + KitLayout.LabelValueGap;
            return w;
        }

        private void Layout(bool icon)
        {
            float vw = 0f;
            if (value && !string.IsNullOrEmpty(value.text))
            {
                vw = Mathf.Min(value.GetPreferredValues(value.text).x + 2f, 260f);
                if (value.text.Length > 1) vw = Mathf.Max(vw, KitLayout.ValueMinWidth);
                value.rectTransform.sizeDelta = new Vector2(vw, 0f);
            }
            float right = KitLayout.ValueRight + vw + (vw > 0f ? KitLayout.LabelValueGap : 0f);
            float bw = badge.Set(Spec?.Badge, Spec?.BadgeColor, right);
            if (bw > 0f) right += bw + KitLayout.LabelValueGap;
            if (LabelText)
            {
                var trt = LabelText.rectTransform;
                trt.offsetMin = new Vector2(KitLayout.LabelLeft(icon), 0f);
                trt.offsetMax = new Vector2(-right, 0f);
            }
        }
    }

    /// <summary>
    /// The Options screen's arrow row ("Label ‹ value ›"), sized to the Sandbox button: toggle, choice and stepper. The game's
    /// own OnUIMove submits to the arrow buttons; their onClick goes to the kit only, so a pad move, an arrow key and a click
    /// are one path. A press on the row is <see cref="KitRowPress"/>.
    /// </summary>
    internal sealed class ArrowRowView : KitRowView
    {
        private UIOptionsMenuSettingSelection row;
        private TMP_Text valueText;
        private RectTransform badgeSlot;
        private KitText.Badge badge;
        private LayoutElement badgeLayout;
        private RectTransform valueGroup;
        private HorizontalOrVerticalLayoutGroup valueGroupLayout;

        internal override string Drawer => "arrow";
        internal override float Height => KitLayout.RowHeight;

        internal static ArrowRowView Make(KitHost host)
        {
            var prefab = KitPrefabs.Selection();
            if (!prefab) return null;
            var v = new ArrowRowView { Host = host };
            var r = KitPrefabs.Clone(prefab, host.Content, "Kit arrow row (ModdingToolkit)");   // Awake runs here: it adds the game's arrow listeners
            v.row = r;
            v.Root = (RectTransform)r.transform;
            v.Sel = r;
            var fit = r.GetComponent<ContentSizeFitter>();
            if (fit) UnityEngine.Object.DestroyImmediate(fit);   // the row's height is the kit's, not its content's
            var left = KitPrefabs.SelLeft[r]; var right = KitPrefabs.SelRight[r];
            if (left) { left.onClick = new Button.ButtonClickedEvent(); left.onClick.AddListener(GameDelegate.Ui(() => host.Move(v, -1))); }
            if (right) { right.onClick = new Button.ButtonClickedEvent(); right.onClick.AddListener(GameDelegate.Ui(() => host.Move(v, 1))); }
            var hl = r.GetComponent<HorizontalLayoutGroup>();
            if (hl)
            {
                hl.childControlHeight = true; hl.childForceExpandHeight = false;
                hl.childControlWidth = true; hl.childForceExpandWidth = false;
                hl.childAlignment = TextAnchor.MiddleLeft;
                hl.spacing = KitLayout.IconGap;
                hl.padding = new RectOffset((int)KitLayout.LeftInset, (int)KitLayout.RightMargin, 0, 0);
            }
            var title = KitPrefabs.SelTitle[r];
            v.LabelText = title;
            if (title)
            {
                KitText.Style(title, title, KitLayout.ArrowLabelSize);
                var le = title.GetComponent<LayoutElement>();
                if (!le) le = title.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = 1f; le.minWidth = 60f; le.preferredWidth = 60f;
                var tf = title.GetComponent<ContentSizeFitter>();
                if (tf) { tf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; tf.verticalFit = ContentSizeFitter.FitMode.Unconstrained; }
                title.alignment = TextAlignmentOptions.MidlineLeft;
                title.enableWordWrapping = false;
                title.overflowMode = TextOverflowModes.Ellipsis;
            }
            v.valueText = KitPrefabs.SelValue[r];
            if (v.valueText)
            {
                KitText.Style(v.valueText, v.valueText, KitLayout.ArrowValueSize);
                v.valueText.enableWordWrapping = false;
                v.valueText.overflowMode = TextOverflowModes.Ellipsis;
                v.valueText.alignment = TextAlignmentOptions.Center;
                // The Options screen's value slot and arrows are sized for its wide page: here the arrows are smaller and close
                // to the value, and the slot is as wide as the row's longest value (Bind), so the label has room.
                if (left) Size(left.transform, KitLayout.ArrowSize);
                if (right) Size(right.transform, KitLayout.ArrowSize);
                var group = v.valueText.transform.parent;
                if (group && group != v.Root)
                {
                    v.valueGroup = group as RectTransform;
                    v.valueGroupLayout = group.GetComponent<HorizontalOrVerticalLayoutGroup>();
                    if (v.valueGroupLayout) { v.valueGroupLayout.spacing = 0f; v.valueGroupLayout.padding = new RectOffset(0, 0, 0, 0); }
                }
                v.SizeValue(KitLayout.ArrowValueMin);
            }
            v.IconImage = v.MakeIcon(v.Root);
            v.IconImage.transform.SetAsFirstSibling();
            var ile = v.IconImage.gameObject.AddComponent<LayoutElement>();
            ile.minWidth = ile.preferredWidth = KitLayout.IconSize; ile.minHeight = ile.preferredHeight = KitLayout.IconSize;
            // The badge: its own slot in the row's layout, between the label and the arrows.
            v.badgeSlot = KitText.NewUI("Badge slot", v.Root);
            if (title) v.badgeSlot.SetSiblingIndex(title.transform.GetSiblingIndex() + 1);
            v.badgeLayout = v.badgeSlot.gameObject.AddComponent<LayoutElement>();
            v.badgeLayout.minHeight = v.badgeLayout.preferredHeight = 32f;
            v.badge = KitText.Badge.Make(v.badgeSlot, title);
            v.Root.gameObject.AddComponent<KitRowPress>().View = v;
            v.Root.gameObject.AddComponent<KitRowHover>().View = v;
            return v;
        }

        /// <summary>A fixed width for a child of a layout group (its layout element, and its rect where the group doesn't size it).</summary>
        private static void Size(Transform t, float width)
        {
            var rt = t as RectTransform;
            if (!rt) return;
            var le = rt.GetComponent<LayoutElement>();
            if (!le) le = rt.gameObject.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = width;
            le.flexibleWidth = 0f;
            rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
        }

        /// <summary>The value slot's width (and the arrows' group around it).</summary>
        private void SizeValue(float width)
        {
            if (!valueText) return;
            Size(valueText.transform, width);
            if (valueGroup) Size(valueGroup, width + 2f * KitLayout.ArrowSize);
        }

        /// <summary>The widest value this row can show: both On/Off, every option, the stepper's ends and its value now.</summary>
        private float ValueWidth(RowSpec s)
        {
            var texts = new List<string>();
            switch (s.Kind)
            {
                case RowKind.Toggle: texts.AddRange(KitPrefabs.OnOff()); break;
                case RowKind.Choice:
                    if (s.Options != null) for (int i = 0; i < s.Options.Count && i < 64; i++) texts.Add(Clean(s.Options[i]));
                    break;
                case RowKind.Stepper:
                case RowKind.Slider:
                    foreach (var f in new[] { s.Min, s.Max })
                    {
                        string t;
                        try { t = f.ToString(string.IsNullOrEmpty(s.Format) ? "0.0" : s.Format, CultureInfo.InvariantCulture); }
                        catch (FormatException) { t = f.ToString(CultureInfo.InvariantCulture); }
                        texts.Add(Clean(t + (s.Suffix ?? "")));
                    }
                    texts.Add(KitValues.Shown(s));
                    break;
            }
            float w = 0f;
            foreach (var t in texts) if (!string.IsNullOrEmpty(t)) w = Mathf.Max(w, valueText.GetPreferredValues(t).x);
            return Mathf.Clamp(w + 8f, KitLayout.ArrowValueMin, KitLayout.ArrowValueMax);
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            Root.name = "Kit arrow row: " + s.Label + " (ModdingToolkit)";
            if (valueText) SizeValue(ValueWidth(s));
            ShowIcon(s);
            if (LabelText) LabelText.text = Clean(s.Label);
            float bw = badge.Set(s.Badge, s.BadgeColor, 0f);
            badgeSlot.gameObject.SetActive(bw > 0f);
            badgeLayout.minWidth = badgeLayout.preferredWidth = bw;
            Relabel();
            Grey(s.Enabled);
            SetHeight(Height);
        }

        internal override void Relabel()
        {
            if (Spec != null && valueText) valueText.text = KitValues.Shown(Spec);
        }

        internal override string ShownValue => Spec == null ? "" : KitValues.Shown(Spec);
    }

    /// <summary>A section heading: bold, larger, a rule under it. Not selectable.</summary>
    internal sealed class HeaderView : KitRowView
    {
        internal override string Drawer => "header";
        internal override float Height => KitLayout.HeaderHeight;

        internal static HeaderView Make(KitHost host)
        {
            var v = new HeaderView { Host = host };
            v.LabelText = KitText.NewText("Kit header (ModdingToolkit)", host.Content, "", KitLayout.HeaderSize, KitLayout.Ink, TextAlignmentOptions.BottomLeft, host.Style);
            v.Root = v.LabelText.rectTransform;
            v.LabelText.fontStyle = FontStyles.Bold;
            v.LabelText.enableWordWrapping = false;
            v.LabelText.overflowMode = TextOverflowModes.Ellipsis;
            v.LabelText.margin = new Vector4(KitLayout.LeftInset, 0f, KitLayout.RightMargin, 8f);
            var c = KitLayout.Ink; c.a = 0.45f;
            KitText.Rule(v.Root, KitLayout.LeftInset, KitLayout.RightMargin, 2f, 3f, c);
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            LabelText.text = Clean(s.Label);
            SetHeight(Height);
        }
    }

    /// <summary>A wrapping paragraph, a little smaller than a row. Not selectable.</summary>
    internal sealed class NoteView : KitRowView
    {
        private float height = KitLayout.NoteMinHeight;
        internal override string Drawer => "note";
        internal override float Height => height;

        internal static NoteView Make(KitHost host)
        {
            var v = new NoteView { Host = host };
            v.LabelText = KitText.NewText("Kit note (ModdingToolkit)", host.Content, "", KitLayout.NoteSize, KitLayout.Ink, TextAlignmentOptions.TopLeft, host.Style);
            v.Root = v.LabelText.rectTransform;
            v.LabelText.margin = new Vector4(KitLayout.LeftInset, 6f, KitLayout.RightMargin, 6f);
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            LabelText.text = Clean(s.Label);
            float w = Host.ColumnWidth - KitLayout.LeftInset - KitLayout.RightMargin;
            height = Mathf.Max(KitLayout.NoteMinHeight, LabelText.GetPreferredValues(LabelText.text, w, 0f).y + 14f);
            SetHeight(height);
        }
    }

    /// <summary>A thin rule. Not selectable.</summary>
    internal sealed class SeparatorView : KitRowView
    {
        internal override string Drawer => "separator";
        internal override float Height => KitLayout.SeparatorHeight;

        internal static SeparatorView Make(KitHost host)
        {
            var v = new SeparatorView { Host = host, Root = KitText.NewUI("Kit separator (ModdingToolkit)", host.Content) };
            var c = KitLayout.Ink; c.a = 0.3f;
            KitText.Rule(v.Root, KitLayout.LeftInset, KitLayout.RightMargin, KitLayout.SeparatorHeight / 2f - 1f, 2f, c);
            return v;
        }

        internal override void Bind(RowSpec s) { Spec = s; SetHeight(Height); }
    }

    /// <summary>Long read-only text in a scrolling block, a set number of lines tall. The cursor stops on it; the right stick or the wheel scrolls it.</summary>
    internal sealed class TextViewView : KitRowView
    {
        internal KitText.Block Block;
        private float height;
        internal override string Drawer => "textview";
        internal override float Height => height;

        internal static TextViewView Make(KitHost host)
        {
            var v = new TextViewView { Host = host };
            v.Block = KitText.Block.Make("Kit text view (ModdingToolkit)", host.Content, KitLayout.TextViewSize, host.Style, KitLayout.LeftInset - 8f, KitLayout.RightMargin - 8f);
            v.Root = v.Block.Root;
            v.LabelText = v.Block.Text;
            // The back is the highlight: black, tinted to the area's alpha, darker with the cursor on it.
            v.Block.Back.color = Color.black;
            var sel = v.Root.gameObject.AddComponent<Selectable>();
            sel.transition = Selectable.Transition.ColorTint;
            sel.targetGraphic = v.Block.Back;
            var cb = sel.colors;
            cb.normalColor = new Color(1f, 1f, 1f, KitLayout.AreaBack.a);
            cb.highlightedColor = cb.selectedColor = cb.pressedColor = new Color(1f, 1f, 1f, 0.34f);
            cb.disabledColor = new Color(1f, 1f, 1f, 0.1f);
            cb.colorMultiplier = 1f; cb.fadeDuration = 0.05f;
            sel.colors = cb;
            v.Sel = sel;
            v.Root.gameObject.AddComponent<KitRowHover>().View = v;
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            bool changed = Block.Text.text != Clean(s.Label);
            Block.Text.text = Clean(s.Label);
            height = s.Lines * KitLayout.TextViewSize * KitLayout.LineFactor + 16f;
            SetHeight(height);
            if (changed) Block.Scroll.verticalNormalizedPosition = 1f;
        }
    }
}
