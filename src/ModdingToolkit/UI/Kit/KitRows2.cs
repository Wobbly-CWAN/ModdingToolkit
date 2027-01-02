using System;
using System.Collections.Generic;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    // The 0.4.7 row views: checkbox, slider, input, list item and a list's column header. Same rules as KitRows.cs: plain
    // classes over the objects they made, one owner per event (knowledge/ui-kit.md, "One owner per event").

    /// <summary>A plain row (a Sandbox text button without its look) with the Multiplayer menu's checkbox at the right: [icon] [label] … [badge] [x]. The press is the button's.</summary>
    internal sealed class CheckboxRowView : KitRowView
    {
        private UIButtonCheckbox box;
        private TextMeshProUGUI value;   // On/Off when the game's checkbox isn't there
        private KitText.Badge badge;

        internal override string Drawer => "checkbox";
        internal override float Height => KitLayout.RowHeight;

        internal static CheckboxRowView Make(KitHost host)
        {
            var v = new CheckboxRowView { Host = host };
            var b = SandboxRow(host, v, "Kit checkbox row (ModdingToolkit)", plain: true);
            if (!b) return null;
            var prefab = KitPrefabs.CheckboxPrefab();
            if (prefab)
            {
                v.box = KitPrefabs.Clone(prefab, v.Root, "Checkbox");
                var brt = (RectTransform)v.box.transform;
                brt.anchorMin = brt.anchorMax = new Vector2(1f, 0.5f);
                brt.pivot = new Vector2(1f, 0.5f);
                brt.sizeDelta = new Vector2(KitLayout.CheckboxSize, KitLayout.CheckboxSize);
                brt.anchoredPosition = new Vector2(-KitLayout.ValueRight, 0f);
                v.box.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                // Only a picture: the row's button owns the press, and the cursor never stops on the box.
                var bb = v.box.GetComponent<Button>();
                if (bb) { bb.navigation = new Navigation { mode = Navigation.Mode.None }; bb.onClick = new Button.ButtonClickedEvent(); }
                foreach (var g in v.box.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
            }
            else
            {
                v.value = KitText.NewText("Value", v.Root, "", KitLayout.ArrowValueSize, KitLayout.Ink, TextAlignmentOptions.MidlineRight, v.LabelText);
                var vrt = v.value.rectTransform;
                vrt.anchorMin = new Vector2(1f, 0f); vrt.anchorMax = new Vector2(1f, 1f); vrt.pivot = new Vector2(1f, 0.5f);
                vrt.sizeDelta = new Vector2(KitLayout.ValueMinWidth, 0f);
                vrt.anchoredPosition = new Vector2(-KitLayout.ValueRight, 0f);
                v.value.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            }
            v.badge = KitText.Badge.Make(v.Root, v.LabelText);
            return v;
        }

        internal bool Shows => Spec != null && KitValues.GetBool(Spec);

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            Root.name = "Kit checkbox row: " + s.Label + " (ModdingToolkit)";
            bool icon = ShowIcon(s);
            if (LabelText) LabelText.text = Clean(s.Label);
            Relabel();
            Grey(s.Enabled);
            SetHeight(Height);
            float right = KitLayout.ValueRight + (box ? KitLayout.CheckboxSize : KitLayout.ValueMinWidth) + KitLayout.LabelValueGap;
            float bw = badge.Set(s.Badge, s.BadgeColor, right);
            if (bw > 0f) right += bw + KitLayout.LabelValueGap;
            if (LabelText)
            {
                LabelText.rectTransform.offsetMin = new Vector2(KitLayout.LabelLeft(icon), 0f);
                LabelText.rectTransform.offsetMax = new Vector2(-right, 0f);
            }
        }

        internal override void Relabel()
        {
            if (Spec == null) return;
            bool on = KitValues.GetBool(Spec);
            if (box) box.SetChecked(on);
            if (value) value.text = KitPrefabs.OnOff()[on ? 1 : 0];
        }

        internal override string ShownValue => Spec == null ? "" : KitPrefabs.OnOff()[KitValues.GetBool(Spec) ? 1 : 0];
    }

    /// <summary>
    /// The Options screen's slider row: [icon] [label] … [bar] [value]. The game drives the bar (a pad's held stick in its
    /// OnUIMove, a mouse drag); the kit only reads it for the value text and commits the snapped value once on release, or
    /// at most 10 times a second without commitOnRelease. On the keyboard the arrows step by one step (KitKeys).
    /// </summary>
    internal sealed class SliderRowView : KitRowView
    {
        private UIOptionsMenuSettingSlider row;
        private Slider bar;
        private TextMeshProUGUI valueText;
        private bool writing;            // the kit sets the bar: not the player's move
        private float? pending;          // a value the player moved to, not committed yet
        private float lastCommit = float.NaN, lastCommitAt;
        private int keyHeldFrame = -1;   // KitKeys or the test seam stepped it this frame

        internal override string Drawer => "slider";
        internal override float Height => KitLayout.RowHeight;

        /// <summary>The player is moving it: the stick or an arrow key held, or the mouse button down, with a value not committed yet.</summary>
        internal bool Holding => pending.HasValue;

        internal static SliderRowView Make(KitHost host)
        {
            var prefab = KitPrefabs.SliderPrefab();
            if (!prefab) return null;
            var v = new SliderRowView { Host = host };
            var r = KitPrefabs.Clone(prefab, host.Content, "Kit slider row (ModdingToolkit)");
            v.row = r;
            v.Root = (RectTransform)r.transform;
            v.Sel = r;
            var fit = r.GetComponent<ContentSizeFitter>();
            if (fit) UnityEngine.Object.DestroyImmediate(fit);
            v.bar = KitPrefabs.SliderBar[r];
            var hl = r.GetComponent<HorizontalLayoutGroup>();
            if (hl)
            {
                hl.childControlHeight = true; hl.childForceExpandHeight = false;
                hl.childControlWidth = true; hl.childForceExpandWidth = false;
                hl.childAlignment = TextAnchor.MiddleLeft;
                hl.spacing = KitLayout.IconGap;
                hl.padding = new RectOffset((int)KitLayout.LeftInset, (int)KitLayout.RightMargin, 0, 0);
            }
            var title = KitPrefabs.SliderTitle[r];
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
            if (v.bar)
            {
                // The bar may sit inside a holder: the row's layout sizes the row's own child, so the width goes there.
                Transform holder = v.bar.transform;
                while (holder.parent && holder.parent != r.transform) holder = holder.parent;
                if (!holder.parent) holder = v.bar.transform;
                for (var a = v.bar.transform; a && a != r.transform; a = a.parent) a.gameObject.SetActive(true);
                var ble = holder.GetComponent<LayoutElement>();
                if (!ble) ble = holder.gameObject.AddComponent<LayoutElement>();
                // The prefab's own element may ignore layout and have no height: the row's layout sizes it here.
                ble.ignoreLayout = false;
                ble.minWidth = ble.preferredWidth = KitLayout.SliderBarWidth; ble.flexibleWidth = 0f;
                // Its parts are offset for its own height (62 on 1.2), so it keeps that height.
                float h0 = ((RectTransform)v.bar.transform).sizeDelta.y;
                ble.minHeight = ble.preferredHeight = h0 > 20f ? h0 : KitLayout.SliderBarHeight; ble.flexibleHeight = 0f;
                v.bar.wholeNumbers = false;
                v.bar.onValueChanged.AddListener(GameDelegate.Ui<float>(x => v.OnBar(x)));
            }
            v.valueText = KitText.NewText("Value", v.Root, "", KitLayout.ArrowValueSize, title ? title.color : KitLayout.Ink, TextAlignmentOptions.MidlineRight, title);
            v.valueText.enableWordWrapping = false;
            var vle = v.valueText.gameObject.AddComponent<LayoutElement>();
            vle.minWidth = vle.preferredWidth = KitLayout.SliderValueWidth;
            v.IconImage = v.MakeIcon(v.Root);
            v.IconImage.transform.SetAsFirstSibling();
            var ile = v.IconImage.gameObject.AddComponent<LayoutElement>();
            ile.minWidth = ile.preferredWidth = KitLayout.IconSize; ile.minHeight = ile.preferredHeight = KitLayout.IconSize;
            v.Root.gameObject.AddComponent<KitRowHover>().View = v;
            return v;
        }

        private float Min => Math.Min(Spec.Min, Spec.Max);
        private float Max => Math.Max(Spec.Min, Spec.Max);

        private float Snap(float x)
        {
            float step = Math.Abs(Spec.Step);
            x = Mathf.Clamp(x, Min, Max);
            if (step <= 0f) return x;
            return Mathf.Clamp(Min + Mathf.Round((x - Min) / step) * step, Min, Max);
        }

        internal override void Bind(RowSpec s)
        {
            bool same = Spec != null && ReferenceEquals(Spec.Label, s.Label) && Spec.Min == s.Min && Spec.Max == s.Max;
            Spec = s;
            Root.name = "Kit slider row: " + s.Label + " (ModdingToolkit)";
            ShowIcon(s);
            if (LabelText) LabelText.text = Clean(s.Label);
            if (bar)
            {
                writing = true;
                try { bar.minValue = Min; bar.maxValue = Max; }
                finally { writing = false; }
            }
            if (!same || !pending.HasValue) { pending = null; Relabel(); }
            else ShowValue(pending.Value);
            Grey(s.Enabled);
            if (row) row.interactable = true;
            SetHeight(Height);
        }

        internal override void Relabel()
        {
            if (Spec == null || pending.HasValue) return;
            float v = KitValues.GetFloat(Spec, Min);
            SetBar(v);
            ShowValue(v);
        }

        private void SetBar(float v)
        {
            if (!bar) return;
            writing = true;
            try { bar.value = v; }
            finally { writing = false; }
        }

        private void ShowValue(float v) { if (valueText) valueText.text = KitValues.Format(Spec, Snap(v)); }

        internal override string ShownValue => Spec == null ? "" : valueText ? valueText.text : KitValues.Shown(Spec);

        /// <summary>The bar moved (the game's OnUIMove for a pad, a mouse drag): a preview until it's let go.</summary>
        private void OnBar(float x)
        {
            if (writing || Spec == null || Spec.Expired) return;
            if (!Spec.Enabled) { Relabel(); return; }
            if (!Host.TakeKeptText(Spec)) return;
            SetBar(x);   // a kept field's setter relabels the rows: the bar stays where the player put it
            pending = x;
            ShowValue(x);
        }

        /// <summary>One step left or right from what shows (the arrow keys, the test seam): previewed, committed on release.</summary>
        internal void StepBy(int dir)
        {
            if (Spec == null || !Spec.Enabled) return;
            float from = pending ?? KitValues.GetFloat(Spec, Min);
            float step = Math.Abs(Spec.Step) > 0f ? Math.Abs(Spec.Step) : (Max - Min) / 20f;
            float to = Snap(from + dir * step);
            pending = to;
            SetBar(to);
            ShowValue(to);
            keyHeldFrame = Time.frameCount;
        }

        /// <summary>The test seam: moves the bar to <paramref name="x"/> as a drag would (committed once nothing holds it).</summary>
        internal void Drag(float x)
        {
            if (Spec == null || !Spec.Enabled) return;
            if (!Host.TakeKeptText(Spec)) return;
            SetBar(x);
            pending = x;
            ShowValue(x);
            keyHeldFrame = Time.frameCount;
        }

        /// <summary>Every frame: commits the snapped value once the stick, arrow keys and mouse button are let go, or the cursor left.</summary>
        internal void Tick(bool onTop, bool selected)
        {
            if (!pending.HasValue || Spec == null || Spec.Expired) return;
            float snapped = Snap(pending.Value);
            if (!Spec.CommitOnRelease)
            {
                if (snapped != lastCommit && Time.unscaledTime - lastCommitAt >= 0.1f) Commit(snapped, false);
            }
            // Held: stepped or dragged by the kit this frame or the last, the mouse button down (a drag needn't move the cursor),
            // or, with the cursor on it, an arrow key or the stick.
            // The mouse and arrow keys count only for the keyboard's owner (another player's mouse mustn't hold this one's slider).
            bool keys = !Host.Pc || Host.Pc == KitWindows.KeyboardPc();
            bool held = keyHeldFrame >= Time.frameCount - 1 || (onTop && keys && Input.GetMouseButton(0)) || (selected && onTop && ((keys && ArrowKeyHeld()) || StickHeld()));
            if (held) return;
            Commit(snapped, true);
        }

        /// <summary>Commits a value not let go yet (the rows are going).</summary>
        internal void CommitPending()
        {
            if (!pending.HasValue || Spec == null || Spec.Expired) { pending = null; return; }
            Commit(Snap(pending.Value), true);
        }

        private void Commit(float v, bool release)
        {
            var s = Spec;
            if (release) pending = null;
            lastCommitAt = Time.unscaledTime;
            if (v != lastCommit || release)
            {
                lastCommit = v;
                if (s.SetFloat != null && v != KitValues.GetFloat(s, float.NaN)) Callbacks.Guard(s.Owner, s.What, () => s.SetFloat(v));
            }
            if (release) { Relabel(); Host?.RelabelAll(); }
        }

        private static bool ArrowKeyHeld() => Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.RightArrow);

        private bool StickHeld()
        {
            try
            {
                if (Host.Pc)
                {
                    var rp = Host.Pc.GetPlayerControllerInputManager()?.GetRewiredPlayer();
                    return rp != null && Mathf.Abs(rp.GetAxis("UIHorizontal")) > 0.1f;
                }
                if (!ReInput.isReady) return false;
                foreach (var p in GameList.Items(ReInput.players.Players)) if (p != null && Mathf.Abs(p.GetAxis("UIHorizontal")) > 0.1f) return true;
            }
            catch { }
            return false;
        }
    }

    /// <summary>
    /// A one-line field, a plain row: [icon] [label] … [text box]. A press starts typing (<see cref="KitField"/>): the box shows
    /// the text being typed with a caret, or the placeholder, faint, when it's empty. The box is the game's own text box (the
    /// on-screen keyboard's, rounded, amber with a darker rim), or its fill colour on a build without that sprite loaded.
    /// </summary>
    internal sealed class InputRowView : KitRowView
    {
        private Image box;
        private TextMeshProUGUI text;
        private KitText.Badge badge;
        private KitChips chips;                    // a search line's chips, at the field's right
        private const float ChipsGap = 10f;

        internal override string Drawer => "input";
        // An ExtraWide window's search is in its header, as high as that.
        internal override float Height => Spec?.Kind == RowKind.Search && Host.Extra != null ? Host.Extra.Value.Header : KitLayout.RowHeight;

        internal static InputRowView Make(KitHost host)
        {
            var v = new InputRowView { Host = host };
            var b = SandboxRow(host, v, "Kit input row (ModdingToolkit)", plain: true);
            if (!b) return null;
            var brt = KitText.NewUI("Field", v.Root);
            brt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            v.box = brt.gameObject.AddComponent<Image>();
            var sprite = KitPrefabs.FieldSprite();
            if (sprite) { v.box.sprite = sprite; v.box.type = Image.Type.Sliced; v.box.color = KitLayout.FieldIdle; }
            else v.box.color = KitLayout.FieldFill;
            v.box.raycastTarget = false;   // a click goes to the row's button, which starts typing
            var area = KitText.NewUI("Text Area", brt);
            KitText.Stretch(area, 14f, 4f, 14f, 4f);
            area.gameObject.AddComponent<RectMask2D>();
            v.text = KitText.NewText("Text", area, "", KitLayout.InputSize, KitLayout.FieldText, TextAlignmentOptions.MidlineLeft, v.LabelText);
            v.text.enableWordWrapping = false;
            v.text.richText = false;
            v.text.overflowMode = TextOverflowModes.Overflow;
            KitText.Stretch(v.text.rectTransform, 0f, 0f, 0f, 0f);
            v.badge = KitText.Badge.Make(v.Root, v.LabelText);
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            Root.name = "Kit input row: " + s.Label + " (ModdingToolkit)";
            bool icon = ShowIcon(s);
            // A search row is all field: its label is only the placeholder.
            bool wide = s.Kind == RowKind.Search;
            if (LabelText) LabelText.text = wide ? "" : Clean(s.Label);
            Grey(s.Enabled);
            SetHeight(Height);
            float w = wide ? Mathf.Max(KitLayout.InputMinWidth, Host.ColumnWidth - KitLayout.LabelLeft(icon) - KitLayout.ValueRight + 16f)
                : Mathf.Max(KitLayout.InputMinWidth, Host.ColumnWidth * KitLayout.InputShare);
            var brt = box.rectTransform;
            brt.pivot = new Vector2(1f, 0.5f);
            if (wide)
            {
                // A search is all field, from the labels' edge to the values' on the row as it is (a pinned one is narrower than the column).
                brt.anchorMin = new Vector2(0f, 0.5f); brt.anchorMax = new Vector2(1f, 0.5f);
                brt.sizeDelta = new Vector2(-(KitLayout.LabelLeft(icon) - 8f) - (KitLayout.ValueRight - 8f), Height - 16f);
            }
            else
            {
                brt.anchorMin = new Vector2(1f, 0.5f); brt.anchorMax = new Vector2(1f, 0.5f);
                brt.sizeDelta = new Vector2(w, Height - 16f);
            }
            brt.anchoredPosition = new Vector2(-KitLayout.ValueRight + 8f, 0f);
            var extra = Host.Extra;
            text.fontSize = KitLayout.InputSize * (extra?.K ?? 1f);
            bool header = wide && extra != null;
            if (header)   // the row is the search's place in the header, so the field and its chips fill it
            {
                brt.sizeDelta = new Vector2(0f, Height);
                brt.anchoredPosition = Vector2.zero;
            }
            float taken = 0f;
            if ((wide && s.ChipList != null) || chips != null)
            {
                if (chips == null) chips = new KitChips { Block = Root };
                chips.Set(Host, s.Owner, wide ? s.ChipList : null, s.OnChip, LabelText);
                taken = chips.PlaceRight(header ? 0f : KitLayout.ValueRight - 8f);
                if (taken > 0f) taken += ChipsGap;
                brt.sizeDelta -= new Vector2(taken, 0f);
                brt.anchoredPosition -= new Vector2(taken, 0f);
                s.CustomState = chips;   // so Back from a chip's page finds the chip again
            }
            float right = KitLayout.ValueRight + w + KitLayout.LabelValueGap;
            float bw = badge.Set(s.Badge, s.BadgeColor, right);
            if (bw > 0f) right += bw + KitLayout.LabelValueGap;
            if (LabelText)
            {
                LabelText.rectTransform.offsetMin = new Vector2(KitLayout.LabelLeft(icon), 0f);
                LabelText.rectTransform.offsetMax = new Vector2(-right, 0f);
            }
            Relabel();
        }

        internal void ChipFrames(GameObject selected) => chips?.Frames(chips.NumberOf(selected));

        internal bool HasChip(GameObject go) => chips != null && chips.NumberOf(go) >= 0;

        /// <summary>Left and right go along the field and its chips; up and down leave from any of them.</summary>
        internal override void Link(Selectable up, Selectable down)
        {
            base.Link(up, down);
            if (chips == null || !Sel) return;
            chips.LinkAfter(Sel, up, down);
        }

        /// <summary>The text: what's being typed (with the caret), else the getter's, else the placeholder.</summary>
        internal override void Relabel()
        {
            if (Spec == null || !text) return;
            bool editing = KitField.EditingSpec == Spec;
            string t = editing ? KitField.Buffer : KitValues.GetString(Spec);
            box.color = !box.sprite ? KitLayout.FieldFill : editing ? KitLayout.FieldBack : KitLayout.FieldIdle;
            if (string.IsNullOrEmpty(t) && !editing)
            {
                text.text = GameFont.Clean(Spec.InputOptions?.Placeholder ?? "", false);
                text.color = KitLayout.Placeholder;
                text.fontStyle = FontStyles.Italic;
            }
            else
            {
                text.text = GameFont.Clean(t ?? "", false) + (editing && KitField.CaretOn ? "|" : editing ? " " : "");
                text.color = KitLayout.FieldText;
                text.fontStyle = FontStyles.Normal;
            }
            // Keep the end in view while typing a long text.
            var area = text.rectTransform.parent as RectTransform;
            if (area)
            {
                float over = text.GetPreferredValues(text.text).x - area.rect.width;
                text.rectTransform.offsetMin = new Vector2(over > 0f && editing ? -over : 0f, 0f);
                text.rectTransform.offsetMax = new Vector2(over > 0f && editing ? 0f : 0f, 0f);
            }
        }

        internal override string ShownValue => Spec == null ? "" : KitField.EditingSpec == Spec ? KitField.Buffer : KitValues.GetString(Spec);
    }

    /// <summary>
    /// A list item: [icon] [checkbox] [label] … [columns] [badge] [value or "&gt;"]. A Sandbox text button, the press its own. In a
    /// narrow host the columns go to the help line (KitHost.HelpOf).
    /// </summary>
    internal sealed class ItemRowView : KitRowView
    {
        private UIButtonCheckbox box;
        private TextMeshProUGUI value;
        private readonly List<TextMeshProUGUI> cols = new List<TextMeshProUGUI>();
        private KitText.Badge badge;
        private Image tint;
        private Color ink;   // the value's and columns' colour: the label's on a button, ink on a plain row

        internal override string Drawer => "item";
        internal override float Height => KitLayout.ItemHeight;

        internal static ItemRowView Make(KitHost host)
        {
            var v = new ItemRowView { Host = host };
            // In a window an item is a plain row, as the Options screen's (no window-wide buttons, owner 2026-12-19); on the Tab menu a button like its other rows.
            bool plain = host is KitWindowView;
            var b = SandboxRow(host, v, "Kit list item (ModdingToolkit)", plain);
            if (!b) return null;
            v.ink = plain ? KitLayout.Ink : v.LabelText ? v.LabelText.color : KitLayout.Paper;
            if (v.LabelText) KitText.Style(v.LabelText, v.LabelText, KitLayout.ListSize);
            var trt = KitText.NewUI("Selected", v.Root);
            trt.SetAsFirstSibling();
            KitText.Stretch(trt, 4f, 3f, 4f, 3f);
            trt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            v.tint = trt.gameObject.AddComponent<Image>();
            v.tint.color = KitLayout.SelectedTint;
            v.tint.raycastTarget = false;
            var prefab = KitPrefabs.CheckboxPrefab();
            if (prefab)
            {
                v.box = KitPrefabs.Clone(prefab, v.Root, "Checkbox");
                var brt = (RectTransform)v.box.transform;
                brt.anchorMin = brt.anchorMax = new Vector2(0f, 0.5f);
                brt.pivot = new Vector2(0f, 0.5f);
                brt.sizeDelta = new Vector2(KitLayout.CheckboxSize - 6f, KitLayout.CheckboxSize - 6f);
                v.box.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                var bb = v.box.GetComponent<Button>();
                if (bb) { bb.navigation = new Navigation { mode = Navigation.Mode.None }; bb.onClick = new Button.ButtonClickedEvent(); }
                foreach (var g in v.box.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
            }
            v.value = KitText.NewText("Value", v.Root, "", KitLayout.ColumnSize + 2f, v.ink, TextAlignmentOptions.MidlineRight, v.LabelText);
            v.value.enableWordWrapping = false;
            var vrt = v.value.rectTransform;
            vrt.anchorMin = new Vector2(1f, 0f); vrt.anchorMax = new Vector2(1f, 1f); vrt.pivot = new Vector2(1f, 0.5f);
            vrt.anchoredPosition = new Vector2(-KitLayout.ValueRight, 0f);
            v.value.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            v.badge = KitText.Badge.Make(v.Root, v.LabelText);
            return v;
        }

        /// <summary>The value slot's width for every item of a list, so columns line up: 0 when no item has a value or a sub-page.</summary>
        internal static float ValueSlot(RowSpec list)
        {
            if (list?.Items == null) return 0f;
            var st = list.ListState;
            if (st != null && st.Slot >= 0f) return st.Slot;   // once per build, not once per row
            float slot = 0f;
            foreach (var it in list.Items)
                if (it != null && (!string.IsNullOrEmpty(it.Value) || it.Owned || it.SubPage != null)) { slot = KitLayout.ValueMinWidth; break; }
            if (st != null) st.Slot = slot;
            return slot;
        }

        private static string SlotText(MenuListItem it)
        {
            string v = GameFont.Clean(string.IsNullOrEmpty(it.Value) && it.Owned ? "Owned" : it.Value ?? "");
            if (it.SubPage == null) return v;
            return string.IsNullOrEmpty(v) ? ">" : v + "  >";
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            var it = s.Item;
            Root.name = "Kit list item: " + s.Label + " (ModdingToolkit)";
            bool icon = ShowIcon(s);
            if (LabelText) LabelText.text = Clean(s.Label);
            SetHeight(Height);
            Grey(s.Enabled);
            Relabel();
            float slot = ValueSlot(s.ListSpec);
            value.rectTransform.sizeDelta = new Vector2(slot, 0f);
            value.gameObject.SetActive(slot > 0f);
            float right = KitLayout.ValueRight + (slot > 0f ? slot + KitLayout.LabelValueGap : 0f);
            float bw = badge.Set(s.Badge, s.BadgeColor, right);
            if (bw > 0f) right += bw + KitLayout.LabelValueGap;
            // Columns, right to left before the badge; none in a narrow host.
            int n = Host.Narrow || s.Columns == null ? 0 : s.Columns.Count;
            while (cols.Count < n)
            {
                var c = KitText.NewText("Column", Root, "", KitLayout.ColumnSize, ink, TextAlignmentOptions.MidlineLeft, LabelText);
                c.enableWordWrapping = false; c.overflowMode = TextOverflowModes.Ellipsis;
                var crt = c.rectTransform;
                crt.anchorMin = new Vector2(1f, 0f); crt.anchorMax = new Vector2(1f, 1f); crt.pivot = new Vector2(1f, 0.5f);
                c.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                cols.Add(c);
            }
            for (int i = 0; i < cols.Count; i++)
            {
                bool on = i < n;
                cols[i].gameObject.SetActive(on);
                if (!on) continue;
                int fromRight = n - 1 - i;
                var crt = cols[i].rectTransform;
                crt.sizeDelta = new Vector2(KitLayout.ColumnWidth - 10f, 0f);
                crt.anchoredPosition = new Vector2(-(right + fromRight * KitLayout.ColumnWidth), 0f);
                cols[i].text = GameFont.Clean(s.Columns[i] ?? "");
            }
            right += n * KitLayout.ColumnWidth;
            bool check = it != null && it.Checked.HasValue && box;
            if (box)
            {
                box.gameObject.SetActive(check);
                ((RectTransform)box.transform).anchoredPosition = new Vector2(KitLayout.LabelLeft(icon), 0f);
            }
            float left = KitLayout.LabelLeft(icon) + (check ? KitLayout.CheckboxSize + 4f : 0f);
            if (LabelText)
            {
                LabelText.rectTransform.offsetMin = new Vector2(left, 0f);
                LabelText.rectTransform.offsetMax = new Vector2(-right, 0f);
            }
        }

        internal override void Relabel()
        {
            var it = Spec?.Item;
            if (it == null) return;
            if (box && it.Checked.HasValue) box.SetChecked(it.Checked.Value);
            if (value) value.text = SlotText(it);
            if (tint) tint.gameObject.SetActive(it.Selected);
        }

        internal override string ShownValue => Spec?.Item == null ? "" : GameFont.Clean(string.IsNullOrEmpty(Spec.Item.Value) && Spec.Item.Owned ? "Owned" : Spec.Item.Value ?? "");

        internal bool? Checked => Spec?.Item?.Checked;
        internal int ColumnsShown { get { int k = 0; foreach (var c in cols) if (c.gameObject.activeSelf) k++; return k; } }
    }

    /// <summary>A list's column header: the column names over the items' columns, small and bold. Not selectable; empty in a narrow host.</summary>
    internal sealed class ColumnsView : KitRowView
    {
        private readonly List<TextMeshProUGUI> cols = new List<TextMeshProUGUI>();
        private float height = KitLayout.ColumnsHeight;

        internal override string Drawer => "columns";
        internal override float Height => height;

        internal static ColumnsView Make(KitHost host)
        {
            var v = new ColumnsView { Host = host, Root = KitText.NewUI("Kit list columns (ModdingToolkit)", host.Content) };
            var c = KitLayout.Ink; c.a = 0.3f;
            KitText.Rule(v.Root, KitLayout.LeftInset, KitLayout.RightMargin, 1f, 2f, c);
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            int n = Host.Narrow || s.Columns == null ? 0 : s.Columns.Count;
            height = n > 0 ? KitLayout.ColumnsHeight : 0f;
            SetHeight(height);
            while (cols.Count < n)
            {
                var t = KitText.NewText("Column", Root, "", KitLayout.ColumnSize, KitLayout.Ink, TextAlignmentOptions.BottomLeft, Host.Style);
                t.fontStyle = FontStyles.Bold;
                t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Ellipsis;
                var crt = t.rectTransform;
                crt.anchorMin = new Vector2(1f, 0f); crt.anchorMax = new Vector2(1f, 1f); crt.pivot = new Vector2(1f, 0.5f);
                cols.Add(t);
            }
            float right = KitLayout.ValueRight;
            float slot = ItemRowView.ValueSlot(s.ListSpec);
            if (slot > 0f) right += slot + KitLayout.LabelValueGap;
            for (int i = 0; i < cols.Count; i++)
            {
                bool on = i < n;
                cols[i].gameObject.SetActive(on);
                if (!on) continue;
                var crt = cols[i].rectTransform;
                crt.sizeDelta = new Vector2(KitLayout.ColumnWidth - 10f, -6f);
                crt.anchoredPosition = new Vector2(-(right + (n - 1 - i) * KitLayout.ColumnWidth), 0f);
                cols[i].text = GameFont.Clean(s.Columns[i] ?? "");
            }
        }
    }
}
