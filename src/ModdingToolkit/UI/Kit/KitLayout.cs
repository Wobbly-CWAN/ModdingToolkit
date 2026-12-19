using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>Every size, font size and colour of the kit's rows (knowledge/ui-kit.md, "Layout constants"). Font sizes are fixed: no TMP auto-size.</summary>
    internal static class KitLayout
    {
        // ---- the Tab menu column ----
        internal const float Column = 499f;          // the Sandbox text menu's Content
        internal const float RightMargin = 22f;      // the scrollbar's width: arrows and values keep clear of it
        internal const float LeftInset = 24f;        // an icon's left edge, and the label of a row without an icon
        internal const float IconSize = 44f;
        internal const float IconGap = 14f;          // icon to label
        internal const float ValueInside = 16f;      // the value slot ends this far inside the right margin
        internal const float ValueMinWidth = 120f;
        internal const float LabelValueGap = 12f;

        // ---- row heights ----
        /// <summary>An arrow row's value slot (sized to its longest value between these) and arrows. The Options screen has 166 and 50.</summary>
        internal const float ArrowValueMin = 56f, ArrowValueMax = 140f, ArrowSize = 28f;
        internal const float RowHeight = 66f;        // tighter than the game's Sandbox button (93): arrow, slider, checkbox and input rows
        internal const float ButtonRowHeight = 76f;  // a button row: an icon fits inside the button's outline with room (owner, 0.4.7 hands-on)
        internal const float HeaderHeight = 50f;
        internal const float SeparatorHeight = 20f;
        internal const float NoteMinHeight = 40f;

        // ---- font sizes ----
        internal const float LabelSize = 36f;        // the Sandbox button's own size
        internal const float ValueSize = 32f;
        internal const float ArrowLabelSize = 28f;   // arrow rows: a smaller label, so a normal label fits beside the arrows
        internal const float ArrowValueSize = 28f;
        internal const float HeaderSize = 40f;
        internal const float NoteSize = 28f;
        internal const float InfoSize = 26f;         // one size under notes: page info, not a row
        internal const float TextViewSize = 28f;
        internal const float HelpSize = 26f;
        internal const float HintsSize = 18f;
        internal const float BadgeSize = 22f;

        // ---- the bottom band (help line and hints line) ----
        internal const float HelpHeight = 32f;
        internal const float HintsHeight = 30f;
        internal const float BandHeight = HelpHeight + HintsHeight + 6f;
        internal const float HintsBandHeight = HintsHeight + 6f;   // a page where no row has help: the band is the hints line alone

        internal const float LineFactor = 1.25f;     // a TMP line in the game font is about 1.25 times its size
        internal const float InfoGap = 6f;           // between the rows and the help band
        internal const float InfoRowsGap = 10f;      // between the text area and the first row (owner, 0.4.6 hands-on: half a row was too much)
        internal const float HeaderTopSpace = 4f;    // the empty space a header's row has above its letters (bottom-aligned; measured in game)

        // ---- 0.4.7: checkboxes, sliders, inputs, lists, windows ----
        internal const float CheckboxSize = 44f;
        internal const float SliderBarWidth = 260f, SliderValueWidth = 110f;
        internal const float SliderBarHeight = 62f;        // the Options slider's height on 1.2, when the prefab's reads 0
        internal const float InputShare = 0.5f;      // the field takes this share of a row's width, at the right
        internal const float InputMinWidth = 200f;
        internal const float InputSize = 30f;
        internal const float ItemHeight = 58f;       // a list item, a little tighter than a row
        internal const float ColumnsHeight = 40f;    // a list's header row
        internal const float ListSize = 30f, ColumnSize = 26f;
        internal const float ColumnWidth = 170f;     // one list column
        internal const float ColumnsMinWidth = 760f; // narrower than this, columns move to the help line
        internal const float WindowTitleSize = 56f;
        internal const float WindowButtonMin = 300f, WindowButtonMax = 640f;   // a button row in a window: sized to its text between these, never window-wide
        internal const float FooterButtonMin = 200f;  // a window's footer buttons (the Options screen's own are 200 wide): wider only for a longer label
        // A text field: the game's on-screen keyboard's text box (Keyboard_Text), amber with a darker rounded rim, white text.
        internal static readonly Color FieldBack = Color.white;                              // the sprite as it is
        internal static readonly Color FieldIdle = new Color(0.86f, 0.86f, 0.86f, 1f);      // a field not being typed in: a shade darker (typing lights it up)
        internal static readonly Color FieldFill = new Color32(0xBD, 0x7D, 0x31, 0xFF);     // the sprite's fill, when the sprite isn't loaded
        internal static readonly Color FieldText = Color.white;
        internal static readonly Color Placeholder = new Color(1f, 1f, 1f, 0.6f);
        // Plain rows (checkbox, input): the label in the Options rows' colours, white with the cursor on it.
        internal static readonly Color LabelSelected = Color.white;
        internal static readonly Color LabelPressed = new Color(0.9f, 0.9f, 0.9f, 1f);
        internal static readonly Color LabelDisabled = new Color32(0x76, 0x76, 0x76, 0xFF);
        // The help and hints band: no strip, a thin rule over it, the text in the page's ink (owner: the dark strip was too heavy).
        internal static readonly Color BandBack = new Color(0f, 0f, 0f, 0f);
        internal static readonly Color BandRule = new Color32(0x16, 0x16, 0x16, 0x40);
        internal static readonly Color HelpInk = new Color32(0x16, 0x16, 0x16, 0xE0);
        internal static readonly Color HintsInk = new Color32(0x16, 0x16, 0x16, 0xA8);
        internal static readonly Color SelectedTint = new Color(1f, 1f, 1f, 0.22f);

        internal static float LabelLeft(bool icon) => icon ? LeftInset + IconSize + IconGap : LeftInset;
        internal static float ValueRight => RightMargin + ValueInside;

        // ---- colours ----
        internal static readonly Color Ink = new Color32(0x16, 0x16, 0x16, 0xFF);           // the Options rows' dark text
        internal static readonly Color Paper = Color.white;                                  // text on the panel's dark areas and buttons
        internal static readonly Color AreaBack = new Color(0f, 0f, 0f, 0.18f);              // text area and text view
        internal static readonly Color InfoInk = new Color32(0x16, 0x16, 0x16, 0xC0);        // the text area: the notes' ink, softer
        internal const string KeyCapFill = "#0000002A";                                      // a key name's cap in the hints line (TMP draws a mark over its text: keep it light)
        internal const string KeyCapInk = "#161616";                                         // a key name's letters: the page's ink
        internal static readonly Color BadgeBack = new Color(0.12f, 0.12f, 0.14f, 0.92f);
        internal const float GreyAlpha = 0.45f;                                              // a read-only row
    }
}

namespace ModdingToolkit
{
    /// <summary>Rect arithmetic for laying out copies of the game's screens (local values only: a prefab's root canvas has scale 0).</summary>
    internal static class KitLayoutMath
    {
        internal static UnityEngine.Rect InParent(UnityEngine.RectTransform rt)
        {
            var r = rt.rect; var s = rt.localScale; var p = (UnityEngine.Vector2)rt.localPosition;
            return new UnityEngine.Rect(p.x + r.xMin * s.x, p.y + r.yMin * s.y, r.width * s.x, r.height * s.y);
        }

        internal static UnityEngine.Rect InAncestor(UnityEngine.RectTransform rt, UnityEngine.Transform ancestor)
        {
            var r = InParent(rt);
            for (var t = rt.parent; t && t != ancestor; t = t.parent)
            {
                var s = t.localScale; var p = (UnityEngine.Vector2)t.localPosition;
                r = new UnityEngine.Rect(p.x + r.xMin * s.x, p.y + r.yMin * s.y, r.width * s.x, r.height * s.y);
            }
            return r;
        }

        /// <summary>Anchors a child to its parent's edges, keeping where it is now: it then stretches with the parent.</summary>
        internal static void StretchKeep(UnityEngine.RectTransform child, UnityEngine.RectTransform parent)
        {
            var r = InParent(child);
            var pr = parent.rect;
            child.anchorMin = UnityEngine.Vector2.zero;
            child.anchorMax = UnityEngine.Vector2.one;
            child.offsetMin = r.min - pr.min;
            child.offsetMax = r.max - pr.max;
        }

        /// <summary>Puts <paramref name="rt"/> at <paramref name="r"/>, given in its parent's space around the parent's centre.</summary>
        internal static void Place(UnityEngine.RectTransform rt, UnityEngine.Rect r)
        {
            if (!rt || !(rt.parent is UnityEngine.RectTransform parent)) return;
            rt.anchorMin = rt.anchorMax = new UnityEngine.Vector2(0.5f, 0.5f);
            rt.pivot = new UnityEngine.Vector2(0.5f, 0.5f);
            rt.sizeDelta = r.size;
            rt.anchoredPosition = r.center - parent.rect.center;
        }

        private static readonly System.Collections.Generic.Dictionary<UnityEngine.Sprite, UnityEngine.Sprite> rebordered = new System.Collections.Generic.Dictionary<UnityEngine.Sprite, UnityEngine.Sprite>();

        /// <summary>The frame sprite with a wider fixed left border, so the mascot's hand stays out of the stretched middle (made once).</summary>
        internal static UnityEngine.Sprite Rebordered(UnityEngine.Sprite s, float left)
        {
            try
            {
                if (!s || s.border.x >= left) return s;
                if (rebordered.TryGetValue(s, out var made) && made) return made;
                if (s.packed && (s.packingMode == UnityEngine.SpritePackingMode.Tight || s.packingRotation != UnityEngine.SpritePackingRotation.None || s.textureRect.size != s.rect.size)) return s;
                var r = s.packed ? s.textureRect : s.rect;
                var b = s.border;
                if (left + b.z >= r.width) return s;
                b.x = left;
                made = UnityEngine.Sprite.Create(s.texture, r, new UnityEngine.Vector2(s.pivot.x / s.rect.width, s.pivot.y / s.rect.height), s.pixelsPerUnit, 0, UnityEngine.SpriteMeshType.FullRect, b);
                made.name = s.name + ButtonCloner.Suffix;
                rebordered[s] = GameAssets.Keep(made);
                return made;
            }
            catch { return s; }
        }
    }
}
