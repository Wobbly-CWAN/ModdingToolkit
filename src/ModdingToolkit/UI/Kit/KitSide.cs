using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>Where a page's cursor was last in its grid and in its side panel; both survive a rebuild and a sub-page.</summary>
    internal sealed class KitSideCursor
    {
        internal string CellKey;                // the last cell with the cursor, as PlaceCursor keys it
        internal int CellBody, CellPos;         // and where it was: the grid's number on the page, its place among the items shown
        internal string RowKey;                 // the side panel's control used last: its row,
        internal int Number;                    // and which control of the row
    }

    /// <summary>
    /// The side panel (<see cref="MenuPage.AddSide"/>, 0.8.0): its rows are rows of the same page, marked
    /// <see cref="RowSpec.Side"/> and drawn into a second column. Everything here returns at once on a page without them.
    /// </summary>
    internal abstract partial class KitHost
    {
        /// <summary>The page showing keeps its cursor places here (set by the host before each build, as its searches).</summary>
        internal KitSideCursor SideState = new KitSideCursor();
        /// <summary>The page has side rows drawn in a panel; a row that opens them instead.</summary>
        private bool sideUsed, doorUsed;
        private GameObject trackedSel;           // the cursor as last looked at

        /// <summary>A page built now gets a panel beside its rows.</summary>
        internal virtual bool SideRoom => false;
        /// <summary>The row that opens the side rows' page stays above the rows.</summary>
        internal virtual bool SidePins => false;
        /// <summary>Where the side panel's rows go, or null where there never was one.</summary>
        internal virtual RectTransform SideContent => null;
        internal virtual ScrollRect SideScroll => null;
        /// <summary>Shows a panel <paramref name="width"/> wide beside the rows, or hides it (0). Does nothing where none was shown yet and none is asked.</summary>
        protected virtual void ArrangeSide(float width) { }

        /// <summary>The rows' width with the scrollbar shown, or float.MaxValue where that isn't known.</summary>
        internal float WidthWithBar
        {
            get
            {
                var bar = rowsScroll ? rowsScroll.verticalScrollbar : null;
                if (!bar) return float.MaxValue;
                float w = ((RectTransform)rowsScroll.transform).rect.width - ((RectTransform)bar.transform).rect.width - rowsScroll.verticalScrollbarSpacing;
                return w < 10f ? float.MaxValue : w;
            }
        }

        /// <summary>A row's width in the column it's drawn in.</summary>
        internal virtual float WidthOf(RowSpec s) => ColumnWidth;

        private void ArrangeSideRows()
        {
            float width = 0f;
            sideUsed = doorUsed = false;
            foreach (var s in specs)
            {
                if (s.Side) { sideUsed = true; width = s.SideWidth; }
                else if (s.SideDoor) doorUsed = true;
            }
            trackedSel = null;
            backCell = null;
            ArrangeSide(width);
            sideUsed &= SideContent;
            if (!sideUsed) wayLeft.Clear();
        }

        // ---- the cursor ----

        /// <summary>The cursor is in the side panel.</summary>
        internal bool OnSide(GameObject go) => sideUsed && go && SideContent && go.transform.IsChildOf(SideContent);

        /// <summary>The panel's rows that take the cursor, top to bottom; <see cref="Selectables"/> leaves them out.</summary>
        internal List<KitRowView> SideSelectables()
        {
            var list = new List<KitRowView>();
            foreach (var v in views)
                if (v.Spec?.Side == true && v.Sel && v.Root && v.Root.gameObject.activeSelf) list.Add(v);
            return list;
        }

        /// <summary>The panel's row with this key, else its first one that takes the cursor, or null.</summary>
        private KitRowView SideRow(string key)
        {
            var side = SideSelectables();
            if (key != null) foreach (var v in side) if (KeyOf(v) == key) return v;
            return side.Count > 0 ? side[0] : null;
        }

        /// <summary>A side row's controls: a block's Selectables, else the row's one.</summary>
        private static IReadOnlyList<Selectable> Controls(KitRowView v) => v is CustomRowView block ? block.Items : new[] { v.Sel };

        /// <summary>The page's grids, in order: a cell's grid is kept by its number among them.</summary>
        private List<ListBodyView> Grids()
        {
            var list = new List<ListBodyView>();
            foreach (var b in Bodies()) if (b.IsGrid) list.Add(b);
            return list;
        }

        /// <summary>The grid and place the cursor goes back to from the panel; false with no cell anywhere.</summary>
        private bool BackPlace(out ListBodyView grid, out int place)
        {
            var grids = Grids();
            int n = SideState.CellBody;
            grid = n >= 0 && n < grids.Count && grids[n].ShownCount > 0 ? grids[n] : null;
            if (grid == null) foreach (var g in grids) if (g.ShownCount > 0) { grid = g; break; }
            place = -1;
            if (grid == null) return false;
            place = grid.PlaceOf(SideState.CellKey);
            if (place < 0) place = KitGridMath.Same(SideState.CellPos, grid.ShownCount);
            return true;
        }

        /// <summary>The place in <paramref name="body"/> that must stay drawn while the cursor is in the panel, or -1.</summary>
        internal int KeptCell(ListBodyView body) => sideUsed && OnSide(Selected) && BackPlace(out var grid, out int place) && grid == body ? place : -1;

        /// <summary><see cref="BackCell"/> as the last <see cref="LinkSide"/> found it: for what runs every frame.</summary>
        protected KitRowView backCell;

        private GridCellView marked;

        /// <summary>Per frame: while the cursor is in the panel, the cell it goes back to has a quiet mark, where the cursor itself is drawn (a pad, the keys).</summary>
        private void MarkKept()
        {
            if (!sideUsed && marked == null) return;
            var want = (KeyboardNav || PadActive()) && OnSide(Selected) ? backCell as GridCellView : null;
            if (want == marked) return;
            marked?.MarkKept(false);
            want?.MarkKept(true);
            marked = want;
        }

        /// <summary>The drawn cell the cursor goes back to, or null.</summary>
        protected KitRowView BackCell() => BackPlace(out var grid, out int place) ? grid.DrawnAt(place) : null;

        /// <summary>The cursor moved: remembers where it is, and the ways between the grid and the panel follow.</summary>
        private void TrackSide()
        {
            if (!sideUsed && !doorUsed) return;
            var go = Selected;
            if (go == trackedSel) return;
            trackedSel = go;
            var v = ViewOf(go);
            if (v?.Spec == null) return;
            if (v.Spec.Side)
            {
                SideState.RowKey = KeyOf(v);
                SideState.Number = 0;
                var controls = Controls(v);
                for (int i = 0; i < controls.Count; i++) if (controls[i] && controls[i].gameObject == go) SideState.Number = i;
            }
            else if (v.Spec.Kind == RowKind.Cell)
            {
                var grids = Grids();
                for (int n = 0; n < grids.Count; n++)
                {
                    if (grids[n].ViewOf(go) == null) continue;
                    SideState.CellKey = KeyOf(v);
                    SideState.CellBody = n;
                    SideState.CellPos = grids[n].PlaceOfRow(v);
                }
            }
            if (sideUsed) Relink();
        }

        /// <summary>The cursor key a side rows' door leaves behind: the last cell's, else the first one's.</summary>
        private string DoorCursor(KitRowView door)
        {
            TrackSide();
            if (SideState.CellKey != null) return SideState.CellKey;
            foreach (var g in Grids())
            {
                var first = g.RealizeFirst();
                if (first != null && first.Sel) return KeyOf(first);
            }
            return KeyOf(door);
        }

        // ---- moving between the grid and the panel ----

        /// <summary>What the kit last made a control's way left, so that a mod's own wired control gets the new cell too.</summary>
        private readonly Dictionary<Selectable, Selectable> wayLeft = new Dictionary<Selectable, Selectable>();

        /// <summary>
        /// After the rows and grids are wired: up and down run round the panel's rows; left from them, where they lead nowhere,
        /// goes to the cell the cursor came from, and right from the grid's edge to the control used last.
        /// </summary>
        private void LinkSide()
        {
            backCell = null;
            if (!sideUsed) return;
            var side = SideSelectables();
            int n = side.Count;
            if (n == 0) return;
            for (int i = 0; i < n; i++) side[i].Link(side[(i + n - 1) % n].NavBottom, side[(i + 1) % n].NavTop);

            var cell = backCell = BackCell();
            Selectable back = cell != null ? cell.Sel : null;
            if (!back)
            {
                var main = Selectables();   // no picture (a search without matches): the search field or the chips
                if (main.Count > 0) back = main[main.Count - 1].NavBottom;
            }
            List<Selectable> gone = null;
            foreach (var x in wayLeft.Keys) if (!x) (gone ?? (gone = new List<Selectable>())).Add(x);
            if (gone != null) foreach (var x in gone) wayLeft.Remove(x);
            foreach (var row in side)
                foreach (var x in Controls(row))
                {
                    if (!x) continue;
                    var nav = x.navigation;
                    if (nav.mode != Navigation.Mode.Explicit) continue;
                    if (nav.selectOnLeft && !(wayLeft.TryGetValue(x, out var was) && nav.selectOnLeft == was)) continue;
                    nav.selectOnLeft = back;
                    wayLeft[x] = back;
                    if (row is CustomRowView block) block.Crossed(x, nav); else x.navigation = nav;
                }

            var used = SideRow(SideState.RowKey);
            var last = Controls(used);
            Selectable into = used.Sel;
            if (KeyOf(used) == SideState.RowKey && last.Count > 0) into = last[Math.Min(SideState.Number, last.Count - 1)];
            foreach (var g in Grids()) g.LinkRight(into);
        }
    }
}
