using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>What one of the kit's own custom blocks (swatches, the colour wheel) keeps for as long as the block is drawn.</summary>
    internal abstract class KitBlockState
    {
        /// <summary>The block is being thrown away.</summary>
        internal virtual void Gone() { }

        /// <summary>The block's lines are wired: change where the cursor goes from some of its controls, through <paramref name="set"/>.</summary>
        internal virtual void Wire(Action<Selectable, Navigation> set) { }

        /// <summary>The number of the control that opened a page, for <see cref="Control"/> when the page is left again; -1: none of its own.</summary>
        internal virtual int NumberOf(GameObject control) => -1;

        /// <summary>The control with that number, or null.</summary>
        internal virtual GameObject Control(int number) => null;
    }

    /// <summary>
    /// A custom block (<see cref="MenuPage.AddCustom"/>): the mod's own Unity UI in a row of its height. The block's content
    /// is made once per key (create) and kept while that key stays on the page; update runs on every build. The mod's
    /// Selectables join the page's up/down chain in reading order, and the kit removes any Canvas inside (one canvas keeps
    /// the game's navigation whole). Main thread.
    /// </summary>
    internal sealed class CustomRowView : KitRowView
    {
        private RectTransform block;            // the mod's RectTransform, made again when the key changes
        private string madeFor;                 // the key the block was made for
        private object madeOnPage;              // and the page (its host's page identity) and the mod: another page's same key is another block
        private object madeByOwner;
        private readonly List<Selectable> items = new List<Selectable>();
        private readonly List<List<Selectable>> lines = new List<List<Selectable>>();
        private readonly Dictionary<Selectable, Navigation> wired = new Dictionary<Selectable, Navigation>();   // navigation the kit last set (a mod's own Explicit, set before or after, is left alone)
        private static readonly HashSet<string> logged = new HashSet<string>();

        internal override string Drawer => "custom";
        internal override float Height => Spec != null ? Spec.CustomHeight : KitLayout.RowHeight;
        internal RectTransform Block => block;
        /// <summary>The mod's Selectables the cursor can take, in reading order.</summary>
        internal IReadOnlyList<Selectable> Items => items;

        internal static CustomRowView Make(KitHost host)
        {
            var v = new CustomRowView { Host = host, Root = KitText.NewUI("Kit custom block (ModdingToolkit)", host.Content) };
            v.Root.gameObject.AddComponent<KitRowHover>().View = v;
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            var state = Spec?.CustomState;
            Spec = s;
            SetHeight(s.CustomHeight);
            string key = s.CustomKey ?? "";
            object page = Host?.PageIdentity;
            if (!block || madeFor != key || !ReferenceEquals(madeOnPage, page) || !ReferenceEquals(madeByOwner, s.Owner))
            {
                state?.Gone();
                if (block) UnityEngine.Object.DestroyImmediate(block.gameObject);
                block = KitText.NewUI("Custom: " + key, Root);
                KitText.Stretch(block, 0f, 0f, 0f, 0f);
                madeFor = key; madeOnPage = page; madeByOwner = s.Owner;
                wired.Clear();
                if (s.CustomCreate != null) Callbacks.Guard(s.Owner, $"custom block '{key}' create", () => s.CustomCreate(block));
                StripCanvases(s);
            }
            else s.CustomState = state;   // the block is kept, and so is what the kit's own block keeps about it
            if (Host?.Extra != null) (s.CustomState as KitChips)?.Into(Host);
            if (s.CustomUpdate != null && block)
            {
                Callbacks.Guard(s.Owner, $"custom block '{key}' update", () => s.CustomUpdate(block));
                StripCanvases(s);
                SetHeight(s.CustomHeight);   // a kit block may size itself in its update
            }
            Grey(s.Enabled);
            if (Group) Group.interactable = s.Enabled;   // greyed: the mod's controls ignore input and the cursor skips the block
            Collect(s.Enabled);
        }

        /// <summary>A Canvas inside would take its children out of the page's canvas (and the game's navigation): removed, logged once.</summary>
        private void StripCanvases(RowSpec s)
        {
            if (!block) return;
            var canvases = block.GetComponentsInChildren<Canvas>(true);
            if (canvases.Length == 0) return;
            foreach (var c in canvases)
            {
                if (!c) continue;
                foreach (var r in c.GetComponents<GraphicRaycaster>()) UnityEngine.Object.DestroyImmediate(r);
                foreach (var r in c.GetComponents<CanvasScaler>()) UnityEngine.Object.DestroyImmediate(r);
                UnityEngine.Object.DestroyImmediate(c);
            }
            StrippedCount += canvases.Length;
            if (logged.Add(Callbacks.Name(s.Owner) + "/" + s.CustomKey))
                ModdingToolkitPlugin.LogSource?.LogWarning($"[{Callbacks.Name(s.Owner)}] AddCustom '{s.CustomKey}': a Canvas inside a custom block isn't allowed (the game's navigation stays within one canvas); it was removed");
        }

        /// <summary>Canvases removed from custom blocks so far (for the test seam).</summary>
        internal static int StrippedCount;

        /// <summary>The block's Selectables that take the cursor, in reading order, grouped into lines; the first is the row's Sel.</summary>
        private void Collect(bool enabled)
        {
            items.Clear();
            lines.Clear();
            Sel = null;
            if (wired.Count > 0)
            {
                List<Selectable> gone = null;
                foreach (var k in wired.Keys) if (!k) (gone ?? (gone = new List<Selectable>())).Add(k);
                if (gone != null) foreach (var k in gone) wired.Remove(k);
            }
            if (!enabled || !block) return;
            var found = block.GetComponentsInChildren<Selectable>(false);
            var at = new Dictionary<Selectable, Vector2>();
            foreach (var x in found)
            {
                if (!x || !x.IsInteractable()) continue;
                var rt = (RectTransform)x.transform;
                at[x] = Root.InverseTransformPoint(rt.TransformPoint(rt.rect.center));
                items.Add(x);
            }
            if (items.Count == 0) return;
            items.Sort((a, b) =>
            {
                float dy = at[b].y - at[a].y;
                if (Mathf.Abs(dy) > 8f) return dy > 0f ? 1 : -1;
                return at[a].x.CompareTo(at[b].x);
            });
            List<Selectable> line = null;
            float lineY = 0f;
            foreach (var x in items)
            {
                if (line == null || Mathf.Abs(at[x].y - lineY) > 8f) { line = new List<Selectable>(); lines.Add(line); lineY = at[x].y; }
                line.Add(x);
            }
            Sel = items[0];
            positions = at;
        }

        private Dictionary<Selectable, Vector2> positions;

        internal override Selectable NavTop => lines.Count > 0 ? lines[0][0] : Sel;
        internal override Selectable NavBottom => lines.Count > 0 ? lines[lines.Count - 1][0] : Sel;

        /// <summary>A way out of the block, into the grid beside a side panel: a control the kit wired stays one it may wire again.</summary>
        internal void Crossed(Selectable x, Navigation nav)
        {
            x.navigation = nav;
            if (wired.ContainsKey(x)) wired[x] = nav;
        }

        /// <summary>Wires the block into the page's chain: up from its first line to <paramref name="up"/>, down from its last to <paramref name="down"/>.</summary>
        internal override void Link(Selectable up, Selectable down)
        {
            // The layout is final now (the host laid the page out first): read the positions again.
            if (Spec != null && !(Host.RelinkingRows && positions != null)) Collect(Spec.Enabled);
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                for (int j = 0; j < line.Count; j++)
                {
                    var x = line[j];
                    var now = x.navigation;
                    if (now.mode == Navigation.Mode.Explicit && (!wired.TryGetValue(x, out var mine) || !SameNav(mine, now))) continue;   // the mod wired it itself
                    var nav = new Navigation { mode = Navigation.Mode.Explicit };
                    nav.selectOnLeft = j > 0 ? line[j - 1] : null;
                    nav.selectOnRight = j < line.Count - 1 ? line[j + 1] : null;
                    nav.selectOnUp = li > 0 ? Nearest(lines[li - 1], x) : up;
                    nav.selectOnDown = li < lines.Count - 1 ? Nearest(lines[li + 1], x) : down;
                    x.navigation = nav;
                    wired[x] = nav;
                }
            }
            (Spec?.CustomState as KitBlockState)?.Wire((x, nav) => { x.navigation = nav; wired[x] = nav; });
        }

        private static bool SameNav(Navigation a, Navigation b) =>
            a.mode == b.mode && a.selectOnUp == b.selectOnUp && a.selectOnDown == b.selectOnDown && a.selectOnLeft == b.selectOnLeft && a.selectOnRight == b.selectOnRight;

        private Selectable Nearest(List<Selectable> line, Selectable from)
        {
            if (positions == null || !positions.TryGetValue(from, out var p)) return line[0];
            Selectable best = line[0];
            float bd = float.MaxValue;
            foreach (var x in line)
            {
                if (!positions.TryGetValue(x, out var q)) continue;
                float d = Mathf.Abs(q.x - p.x);
                if (d < bd) { bd = d; best = x; }
            }
            return best;
        }
    }
}
