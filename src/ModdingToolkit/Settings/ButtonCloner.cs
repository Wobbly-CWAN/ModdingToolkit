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
        /// <summary>The source's explicit arrows are linked through the clone, along a row (left/right) or a column (up/down).</summary>
        internal bool NavFixed, Horizontal;
        /// <summary>The source's label was all capitals when the clone was made, so labels set later are too.</summary>
        internal bool Upper;
        /// <summary>Buttons moved aside to make room, with no layout group to do it (0.9's main menu), and whether they're moved now.</summary>
        internal List<KeyValuePair<RectTransform, Vector2>> Moved;
        private bool movedApplied = true;

        /// <summary>
        /// Shows or hides the clone and links it into, or out of, the explicit arrows around it. Only the arrows that point
        /// at the clone change, so two clones after one source keep each other reachable, and arrows a mod set elsewhere stay.
        /// </summary>
        internal void SetVisible(bool visible)
        {
            if (!Unit) return;
            if (Unit.activeSelf != visible) Unit.SetActive(visible);
            if (Moved != null && movedApplied != visible)
            {
                foreach (var kv in Moved) if (kv.Key) kv.Key.anchoredPosition += visible ? kv.Value : -kv.Value;
                movedApplied = visible;
            }
            if (!NavFixed || !Clone) return;
            if (visible) Link(); else Unlink();
        }

        private Selectable Next(Navigation n) => Horizontal ? n.selectOnRight : n.selectOnDown;
        private Selectable Prev(Navigation n) => Horizontal ? n.selectOnLeft : n.selectOnUp;
        private void SetNext(ref Navigation n, Selectable s) { if (Horizontal) n.selectOnRight = s; else n.selectOnDown = s; }
        private void SetPrev(ref Navigation n, Selectable s) { if (Horizontal) n.selectOnLeft = s; else n.selectOnUp = s; }

        /// <summary>source → clone → what came after the source; that one's way back now leads to the clone.</summary>
        private void Link()
        {
            if (!Source || Source.navigation.mode != Navigation.Mode.Explicit) return;
            var sn = Source.navigation;
            var next = Next(sn);
            if (next == Clone) return;
            var cn = Clone.navigation;
            cn.mode = Navigation.Mode.Explicit;
            SetPrev(ref cn, Source);
            SetNext(ref cn, next);
            Clone.navigation = cn;
            SetNext(ref sn, Clone);
            Source.navigation = sn;
            if (next && next.navigation.mode == Navigation.Mode.Explicit && Prev(next.navigation) == Source)
            {
                var nn = next.navigation;
                SetPrev(ref nn, Clone);
                next.navigation = nn;
            }
        }

        /// <summary>The buttons either side point at each other again, where they pointed at the clone.</summary>
        private void Unlink()
        {
            var cn = Clone.navigation;
            Selectable prev = Prev(cn), next = Next(cn);
            if (prev && prev.navigation.mode == Navigation.Mode.Explicit && Next(prev.navigation) == Clone)
            {
                var pn = prev.navigation;
                SetNext(ref pn, next);
                prev.navigation = pn;
            }
            if (next && next.navigation.mode == Navigation.Mode.Explicit && Prev(next.navigation) == Clone)
            {
                var nn = next.navigation;
                SetPrev(ref nn, prev);
                next.navigation = nn;
            }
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
            var bc = new ClonedButton { Source = source };
            // A button wrapped alone in a holder that sits in the layout: clone the holder.
            var unit = source.transform;
            var p = unit.parent;
            if (p && !p.GetComponent<LayoutGroup>() && p.parent && p.parent.GetComponent<LayoutGroup>() && p.GetComponentsInChildren<Selectable>(true).Length == 1) unit = p;
            var parent = unit.parent;
            // The staging parent stays inactive, so no Awake/OnEnable (localizers) runs on the copy before it's fixed.
            var staging = new GameObject("ModdingToolkit staging");
            staging.SetActive(false);
            GameObject go = null;
            try
            {
                bc.Upper = IsUpper(FirstText(unit.gameObject));
                go = UnityEngine.Object.Instantiate(unit.gameObject, staging.transform, false);
                go.name = label + Suffix;
                StripLocalizers(go);
                var btn = go.GetComponentInChildren<Button>(true);
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(onClick);
                SetLabel(go, label, bc.Upper);
                go.transform.SetParent(parent, false);
                go.transform.SetSiblingIndex(unit.GetSiblingIndex() + 1);
                bc.Unit = go;
                bc.Clone = btn;
                if (!place) return bc;   // where the source is, as its next sibling; the caller places it and sets its arrows
                var layout = parent.GetComponent<LayoutGroup>();
                bool horizontal = layout is HorizontalLayoutGroup;
                if (horizontal) ButtonRowFit.Attach((HorizontalLayoutGroup)layout);
                if (!layout) bc.Moved = PlaceWithoutLayout(go.transform as RectTransform, unit as RectTransform, out horizontal);

                if (source.navigation.mode == Navigation.Mode.Explicit)
                {
                    bc.Horizontal = horizontal;
                    bc.NavFixed = true;
                    bc.SetVisible(true);
                }
                return bc;
            }
            catch
            {
                // Nothing half-made stays behind with the mod's click wired to it.
                if (go) UnityEngine.Object.Destroy(go);
                bc.Unit = null; bc.Clone = null;
                throw;
            }
            finally { UnityEngine.Object.Destroy(staging); }
        }

        /// <summary>
        /// No layout group, so place the clone by hand. In a row (another button on the source's line, as on 0.9's main menu):
        /// the order becomes source, clone, next, one button step apart, and the row grows away from the parent's edge it sits
        /// nearer (0.9's row is at the right edge, so the source and the buttons left of it move one step left). Otherwise, a column: below
        /// the lowest button, one step down. Returns the buttons it moved, with how far.
        /// </summary>
        private static List<KeyValuePair<RectTransform, Vector2>> PlaceWithoutLayout(RectTransform clone, RectTransform src, out bool row)
        {
            var moved = new List<KeyValuePair<RectTransform, Vector2>>();
            row = false;
            if (!clone || !src) return moved;
            var buttons = new List<RectTransform>();
            foreach (Transform t in src.parent)
                if (t != clone && t is RectTransform rt && t.gameObject.activeSelf && t.GetComponentInChildren<Selectable>(true)) buttons.Add(rt);
            float h = Mathf.Max(1f, src.rect.height);
            var line = buttons.FindAll(b => Mathf.Abs(b.localPosition.y - src.localPosition.y) < h * 0.25f);
            if (line.Count >= 2)
            {
                row = true;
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

        /// <summary>
        /// Removes Unity Localization components (LocalizeStringEvent, GameObjectLocalizer), which overwrite text on enable.
        /// Each is switched off first: where Unity refuses DestroyImmediate (an animator or physics callback, OnValidate) it's
        /// destroyed at the end of the frame instead, and can't write its text before then.
        /// </summary>
        internal static void StripLocalizers(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Component>(true))
                if (c && c.GetType().Name.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (c is Behaviour b) b.enabled = false;
                    UnityEngine.Object.DestroyImmediate(c);
                    if (c) UnityEngine.Object.Destroy(c);
                }
        }

        /// <summary>Sets every text in the copy. With <paramref name="upper"/> unset, each text keeps its own casing style ("OPTIONS" becomes "MODS").</summary>
        internal static void SetLabel(GameObject go, string text, bool? upper = null)
        {
            foreach (var t in go.GetComponentsInChildren<TMP_Text>(true)) t.text = Cased(upper ?? IsUpper(t.text), text);
            foreach (var t in go.GetComponentsInChildren<Text>(true)) t.text = Cased(upper ?? IsUpper(t.text), text);
        }

        private static string FirstText(GameObject go)
        {
            var tmp = go.GetComponentInChildren<TMP_Text>(true);
            if (tmp) return tmp.text;
            var t = go.GetComponentInChildren<Text>(true);
            return t ? t.text : null;
        }

        private static bool IsUpper(string s) => !string.IsNullOrEmpty(s) && s.ToUpperInvariant() == s && s.ToLowerInvariant() != s;

        private static string Cased(bool upper, string text) => upper ? text.ToUpperInvariant() : text;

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
    internal sealed partial class ButtonRowFit : MonoBehaviour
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
                if (!k || (GameCast.Component<ILayoutIgnorer>(k) is ILayoutIgnorer ig && ig.ignoreLayout)) continue;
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
