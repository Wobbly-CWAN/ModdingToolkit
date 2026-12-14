using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>A button cloned next to one of the game's own, with its navigation patched in.</summary>
    internal sealed class ClonedButton
    {
        internal Button Source, Clone;
        internal GameObject Unit;   // what was cloned: the button, or the holder it sits alone in
        internal Selectable Neighbour;
        internal Navigation SourceNav, NeighbourNav, LinkedSourceNav, LinkedNeighbourNav;
        internal bool NavFixed;
        /// <summary>Buttons moved aside to make room, with no layout group to do it (0.9's main menu), and whether they're moved now.</summary>
        internal List<KeyValuePair<RectTransform, Vector2>> Moved;
        private bool movedApplied = true;

        /// <summary>Shows or hides the clone and links or unlinks it from its neighbours' explicit navigation.</summary>
        internal void SetVisible(bool visible)
        {
            if (!Unit) return;
            if (Unit.activeSelf != visible) Unit.SetActive(visible);
            if (Moved != null && movedApplied != visible)
            {
                foreach (var kv in Moved) if (kv.Key) kv.Key.anchoredPosition += visible ? kv.Value : -kv.Value;
                movedApplied = visible;
            }
            if (!NavFixed) return;
            if (Source) Source.navigation = visible ? LinkedSourceNav : SourceNav;
            if (Neighbour) Neighbour.navigation = visible ? LinkedNeighbourNav : NeighbourNav;
        }
    }

    /// <summary>Clones game buttons and tabs: new click event, no localizers, the given label. Unity UI and TMP only, no game types.</summary>
    internal static class ButtonCloner
    {
        internal const string Suffix = " (ModdingToolkit)";

        internal static bool IsClone(Component c) => c && c.name.EndsWith(Suffix, StringComparison.Ordinal);

        /// <summary>
        /// Clones <paramref name="source"/> under the same parent, right after it. RemoveAllListeners keeps persistent
        /// calls, so the clone gets a new ButtonClickedEvent. Localizers would overwrite the label on enable, so they go.
        /// </summary>
        internal static ClonedButton Clone(Button source, string label, UnityAction onClick, bool place = true)
        {
            var bc = new ClonedButton { Source = source, SourceNav = source.navigation };
            // A button wrapped alone in a holder that sits in the layout: clone the holder.
            var unit = source.transform;
            var p = unit.parent;
            if (p && !p.GetComponent<LayoutGroup>() && p.parent && p.parent.GetComponent<LayoutGroup>() && p.GetComponentsInChildren<Selectable>(true).Length == 1) unit = p;
            var parent = unit.parent;
            // The staging parent stays inactive, so no Awake/OnEnable (localizers) runs on the copy before it's fixed.
            var staging = new GameObject("ModdingToolkit staging");
            staging.SetActive(false);
            try
            {
                var go = UnityEngine.Object.Instantiate(unit.gameObject, staging.transform, false);
                go.name = label + Suffix;
                StripLocalizers(go);
                var btn = go.GetComponentInChildren<Button>(true);
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(onClick);
                SetLabel(go, label);
                go.transform.SetParent(parent, false);
                go.transform.SetSiblingIndex(unit.GetSiblingIndex() + 1);
                bc.Unit = go;
                bc.Clone = btn;
                if (!place) return bc;   // where the source is, as its next sibling; the caller places it and sets its arrows
                var layout = parent.GetComponent<LayoutGroup>();
                bool horizontal = layout is HorizontalLayoutGroup;
                if (horizontal) ButtonRowFit.Attach((HorizontalLayoutGroup)layout);
                if (!layout) bc.Moved = PlaceWithoutLayout(go.transform as RectTransform, unit as RectTransform);

                var nav = source.navigation;
                if (nav.mode == Navigation.Mode.Explicit)
                {
                    var next = horizontal ? nav.selectOnRight : nav.selectOnDown;
                    var cn = nav;
                    if (horizontal) { cn.selectOnLeft = source; cn.selectOnRight = next; } else { cn.selectOnUp = source; cn.selectOnDown = next; }
                    btn.navigation = cn;
                    var sn = nav;
                    if (horizontal) sn.selectOnRight = btn; else sn.selectOnDown = btn;
                    bc.LinkedSourceNav = sn;
                    if (next)
                    {
                        bc.Neighbour = next;
                        bc.NeighbourNav = next.navigation;
                        var nn = next.navigation;
                        if (nn.mode == Navigation.Mode.Explicit)
                        {
                            if (horizontal && nn.selectOnLeft == source) nn.selectOnLeft = btn;
                            if (!horizontal && nn.selectOnUp == source) nn.selectOnUp = btn;
                        }
                        bc.LinkedNeighbourNav = nn;
                    }
                    bc.NavFixed = true;
                    bc.SetVisible(true);
                }
                return bc;
            }
            finally { UnityEngine.Object.Destroy(staging); }
        }

        /// <summary>
        /// No layout group, so place the clone by hand. In a row (another button on the source's line, as on 0.9's main menu):
        /// the order becomes source, clone, next, one button step apart, and the row grows away from the parent's edge it sits
        /// nearer (0.9's row is at the right edge, so the source and the buttons left of it move one step left). Otherwise, a column: below
        /// the lowest button, one step down. Returns the buttons it moved, with how far.
        /// </summary>
        private static List<KeyValuePair<RectTransform, Vector2>> PlaceWithoutLayout(RectTransform clone, RectTransform src)
        {
            var moved = new List<KeyValuePair<RectTransform, Vector2>>();
            if (!clone || !src) return moved;
            var buttons = new List<RectTransform>();
            foreach (Transform t in src.parent)
                if (t != clone && t is RectTransform rt && t.gameObject.activeSelf && t.GetComponentInChildren<Selectable>(true)) buttons.Add(rt);
            float h = Mathf.Max(1f, src.rect.height);
            var line = buttons.FindAll(b => Mathf.Abs(b.localPosition.y - src.localPosition.y) < h * 0.25f);
            if (line.Count >= 2)
            {
                line.Sort((a, b) => a.localPosition.x.CompareTo(b.localPosition.x));
                float step = float.MaxValue;
                for (int i = 1; i < line.Count; i++) { float d = line[i].localPosition.x - line[i - 1].localPosition.x; if (d > 1f && d < step) step = d; }
                if (step == float.MaxValue) step = src.rect.width;
                // Grow away from the edge the row sits nearer (by more than a step); a row about centred grows both ways.
                float f = 0.5f;
                if (src.parent is RectTransform pr)
                {
                    float lo = float.MaxValue, hi = float.MinValue;
                    foreach (var x in line) { lo = Mathf.Min(lo, x.localPosition.x + x.rect.xMin); hi = Mathf.Max(hi, x.localPosition.x + x.rect.xMax); }
                    float roomLeft = lo - pr.rect.xMin, roomRight = pr.rect.xMax - hi;
                    if (roomRight + step < roomLeft) f = 1f; else if (roomLeft + step < roomRight) f = 0f;
                }
                float x0 = src.localPosition.x;
                foreach (var b in line)
                {
                    var d = new Vector2(b.localPosition.x <= x0 + 0.5f ? -step * f : step * (1f - f), 0f);
                    if (d.x == 0f) continue;
                    b.anchoredPosition += d;
                    moved.Add(new KeyValuePair<RectTransform, Vector2>(b, d));
                }
                clone.anchoredPosition = src.anchoredPosition + new Vector2(step, 0f);   // src has moved already when it grows left
                return moved;
            }
            var ys = new List<float>();
            foreach (var b in buttons) ys.Add(b.anchoredPosition.y);
            ys.Sort((a, b) => b.CompareTo(a));
            float vstep = src.rect.height;
            for (int i = 1; i < ys.Count; i++) { float d = ys[i - 1] - ys[i]; if (d > 1f && d < vstep) vstep = d; }
            float lowest = ys.Count > 0 ? ys[ys.Count - 1] : src.anchoredPosition.y;
            clone.anchoredPosition = new Vector2(src.anchoredPosition.x, lowest - vstep);
            return moved;
        }

        /// <summary>Removes Unity Localization components (LocalizeStringEvent, GameObjectLocalizer), which overwrite text on enable.</summary>
        internal static void StripLocalizers(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Component>(true))
                if (c && c.GetType().Name.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) >= 0)
                    UnityEngine.Object.DestroyImmediate(c);
        }

        internal static void SetLabel(GameObject go, string text)
        {
            foreach (var t in go.GetComponentsInChildren<TMP_Text>(true)) t.text = Cased(t.text, text);
            foreach (var t in go.GetComponentsInChildren<Text>(true)) t.text = Cased(t.text, text);
        }

        // Keep the source's casing style: "OPTIONS" becomes "MODS".
        private static string Cased(string old, string text) =>
            !string.IsNullOrEmpty(old) && old.ToUpperInvariant() == old && old.ToLowerInvariant() != old ? text.ToUpperInvariant() : text;

        internal static bool HasPersistent(Button b, string method)
        {
            if (!b) return false;
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                if (b.onClick.GetPersistentMethodName(i) == method) return true;
            return false;
        }

        internal static Button FindByPersistent(Transform root, string method)
        {
            foreach (var b in root.GetComponentsInChildren<Button>(true))
                if (!IsClone(b) && HasPersistent(b, method)) return b;
            return null;
        }
    }

    /// <summary>
    /// Keeps a horizontal row of buttons inside its own width once a clone has been added to it. The game's rows size their buttons
    /// themselves (the main menu's: a HorizontalLayoutGroup of fixed 250 wide buttons, right-aligned, in a 1011 wide box that
    /// holds four), so one more button pushes the row past its box. Every frame, before layout runs, this works out whether the
    /// visible buttons still fit; if not, all of them get the same smaller width (the sliced art stretches, the label autosizes),
    /// down to <see cref="MinScale"/>. When they fit again, or the clone is hidden, the game's widths come back. Rows whose group
    /// sizes its children itself (child control width) are left to that group. Unity UI only.
    /// </summary>
    internal sealed class ButtonRowFit : MonoBehaviour
    {
        internal const float MinScale = 0.6f;

        private sealed class Slot { internal float Original, Applied; }

        private HorizontalLayoutGroup group;
        private RectTransform rt;
        private float baseWidth;                      // the row's width when the clone was added (used if a ContentSizeFitter sizes the row)
        private readonly Dictionary<RectTransform, Slot> slots = new Dictionary<RectTransform, Slot>();
        private readonly List<RectTransform> kids = new List<RectTransform>();

        internal static void Attach(HorizontalLayoutGroup g)
        {
            if (!g || g.childControlWidth || g.GetComponent<ButtonRowFit>()) return;
            var fit = g.gameObject.AddComponent<ButtonRowFit>();
            fit.group = g;
            fit.rt = (RectTransform)g.transform;
            fit.baseWidth = fit.rt.rect.width;
        }

        private void LateUpdate()
        {
            if (!group || group.childControlWidth) return;
            kids.Clear();
            foreach (Transform c in rt)
            {
                var k = c as RectTransform;
                if (!k || (k.GetComponent<ILayoutIgnorer>() is ILayoutIgnorer ig && ig.ignoreLayout)) continue;
                if (k.anchorMin.x != k.anchorMax.x) continue;     // stretched across the row: not sized by width
                kids.Add(k);
                float w = k.rect.width;
                if (!slots.TryGetValue(k, out var s)) slots[k] = new Slot { Original = w, Applied = w };
                else if (Mathf.Abs(w - s.Applied) > 0.01f) { s.Original = w; s.Applied = w; }   // the game resized it: that's the new original
            }
            float avail = rt.GetComponent<ContentSizeFitter>() ? baseWidth : rt.rect.width;
            var pad = group.padding;
            float room = avail - pad.left - pad.right;
            float total = 0f; int shown = 0;
            foreach (var k in kids)
                if (k.gameObject.activeSelf) { total += slots[k].Original; shown++; }
            if (shown > 1) room -= group.spacing * (shown - 1);
            float scale = total > 0.01f && room > 0f ? Mathf.Clamp(room / total, MinScale, 1f) : 1f;
            foreach (var k in kids)
            {
                var s = slots[k];
                float want = s.Original * scale;
                if (Mathf.Abs(k.rect.width - want) < 0.01f) { s.Applied = k.rect.width; continue; }
                k.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, want);
                s.Applied = k.rect.width;
            }
        }
    }
}
