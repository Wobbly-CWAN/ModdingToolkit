using System;
using System.Collections.Generic;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ModdingToolkit
{
    /// <summary>
    /// Lists and grids (knowledge/ui-kit.md, KitList.cs). A list draws as its search field (KitBuild), its column header and
    /// one <see cref="ListBodyView"/>: a spacer as tall as all the items it shows, with the item rows inside it. Up to
    /// <see cref="RealAll"/> items every row is real; above that only the rows in view (plus <see cref="Spare"/> each side,
    /// the cursor's row and its neighbours, and the first and last items) are drawn, and they're rebound to other items as
    /// the rows scroll. The built-in search filters the items in the kit, with no rebuild of the page.
    /// </summary>
    internal static class KitList
    {
        /// <summary>
        /// Up to this many items (after the search) every row is drawn; above it they recycle. From the 0.4.7 spike on the
        /// laptop (1.2): each real item row costs about 1.7 ms to make, 0.15 ms per rebuild, 0.05 ms per frame while the
        /// rows move, and 70 KB; a recycled list costs about what 25 rows do at any length.
        /// </summary>
        internal const int RealAll = 60;
        /// <summary>A list's search is on from this many items when the mod didn't say (MenuListOptions.Search null).</summary>
        internal const int SearchFrom = 30;
        /// <summary>Rows drawn beyond the view on each side.</summary>
        internal const int Spare = 2;
        /// <summary>A recycled list never draws more lines than this at once (a huge view, a layout not settled yet).</summary>
        internal const int MaxLines = 60;
        /// <summary>A Choice with more options than this opens a picker page (a list with search) on a press.</summary>
        internal const int PickerFrom = 8;
        internal const string SearchLabel = "Search";
        internal const string SearchHelp = "Type to search";
        internal const string NoMatches = "No matches.";
        internal const float CellSize = 150f, CellGap = 10f, GridPad = 8f;

        /// <summary>The words of a search, or null for none.</summary>
        internal static string[] Terms(string query)
        {
            if (string.IsNullOrEmpty(query)) return null;
            var t = query.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return t.Length == 0 ? null : t;
        }

        /// <summary>Every word is in the item's label, a column or its value (case ignored).</summary>
        internal static bool Matches(MenuListItem it, string[] terms)
        {
            foreach (var term in terms)
            {
                if (Has(it.Label, term) || Has(it.Value, term)) continue;
                bool found = false;
                foreach (var c in it.Columns) if (Has(c, term)) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }

        private static bool Has(string s, string term) => !string.IsNullOrEmpty(s) && s.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>One list's search text on its page, shared by its search field and its body. Made per build (KitBuild).</summary>
    internal sealed class KitListState
    {
        internal readonly RowSpec List;
        /// <summary>
        /// Which list of the page this is, grids not counted (they have no search), -1 for a grid: its search is kept per
        /// page and per list, across builds and sub-pages. A list counts while it has no field too (and drops its saved
        /// search then), so the lists after it keep theirs.
        /// </summary>
        internal readonly int Ordinal;
        /// <summary>The search; null until the body read the page's saved one. "" for a list without a search field.</summary>
        internal string Query;
        /// <summary>The list shows a search field this build (a grid, Search false, or a short list don't).</summary>
        internal bool Searchable;
        internal ListBodyView Body;
        /// <summary>The items' value slot width (ItemRowView.ValueSlot), worked out once per build; -1 until then.</summary>
        internal float Slot = -1f;

        internal KitListState(RowSpec list, int ordinal) { List = list; Ordinal = ordinal; }

        /// <summary>The search field's text (every key while typing, and on Enter): the body filters at once.</summary>
        internal void SetQuery(string q)
        {
            q = q ?? "";
            if (q == (Query ?? "")) return;
            Query = q;
            Body?.QueryChanged();
        }
    }

    /// <summary>
    /// The items of one list or grid: a spacer in the page's rows, sized for every item the search lets through, holding
    /// item rows (or grid cells) placed at their item's position. Which items have a drawn row is worked out by
    /// <see cref="Sync(bool)"/>: from the scroll position, the cursor and the item asked for, each time any of them changes.
    /// The cursor's row is never handed to another item while it has the cursor.
    /// </summary>
    internal sealed class ListBodyView : KitRowView
    {
        private RowSpec list;
        private KitListState state;
        private bool grid;
        private int cols = 1;
        private float cell = KitList.CellSize;                          // a grid's cell size
        private float maxCell;                                          // the size asked for; a fitted cell is at most this
        private float tall = KitList.CellSize;                          // the size by the view's height; MostColumns may make cell narrower
        private int fitLines;                                           // MenuIconGridOptions.FitLines
        private int spareStep;                                          // an icon grid's spare lines so far, both sides together
        private int stepFrame;                                          // the frame the last one came
        private MenuIconGridOptions icons;                              // an icon grid's options: no labels, always recycles
        private float height;
        private RowSpec[] itemSpecs = new RowSpec[0];
        private readonly Dictionary<string, int> keyIndex = new Dictionary<string, int>();
        private readonly List<int> shown = new List<int>();          // item indices the search lets through, in order
        private int[] posOf = new int[0];                              // item index → its place in shown, or -1
        private readonly Dictionary<int, KitRowView> realized = new Dictionary<int, KitRowView>();   // item index → its row
        private readonly List<KitRowView> ordered = new List<KitRowView>();   // the drawn rows, in item order
        private readonly List<KitRowView> free = new List<KitRowView>();
        private readonly HashSet<int> need = new HashSet<int>();
        private readonly List<int> drop = new List<int>();
        private readonly HashSet<int> bound = new HashSet<int>();
        private NoteView none;
        private int want = -1;                                          // an item asked for: drawn even out of view
        private int takenFrame = -1, taken;                             // an icon grid's cells made in that frame
        private bool more;                                              // some wait for the next one
        private readonly List<int> missing = new List<int>();
        private float lastPos = float.NaN, lastView = -1f, lastWidth = -1f, lastTop = float.NaN;
        private GameObject lastSel;
        private bool lastNarrow;

        internal override string Drawer => "listbody";
        internal override float Height => height;

        internal int Total => list?.Items?.Count ?? 0;
        internal int ShownCount => shown.Count;
        internal int Drawn => ordered.Count;
        internal bool Recycles => icons != null ? shown.Count > 0 : shown.Count > KitList.RealAll;
        internal bool IsIconGrid => icons != null;
        internal bool IsGrid => grid;
        internal int Columns => cols;
        internal string Query => state?.Query ?? "";
        internal int Ordinal => state?.Ordinal ?? -1;
        internal MenuIconGridOptions Icons => icons;

        internal static ListBodyView Make(KitHost host)
        {
            var v = new ListBodyView { Host = host };
            v.Root = KitText.NewUI("Kit list (ModdingToolkit)", host.Content);
            return v;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            list = s.ListSpec;
            state = s.ListState;
            bool wasGrid = grid;
            grid = list != null && list.Kind == RowKind.Grid;
            var wasIcons = icons != null;
            float wasMax = maxCell;
            int wasFit = fitLines;
            icons = grid ? list.IconOptions : null;
            float size = icons?.CellSize ?? KitList.CellSize;
            var extra = Host.Extra;
            maxCell = float.IsNaN(size) ? KitList.CellSize : Mathf.Clamp(size, 60f, extra != null ? 400f : 300f);
            if (extra != null && icons != null) maxCell = Mathf.Min(maxCell, extra.Value.CellCap);
            fitLines = icons?.FitLines ?? 0;
            if (grid != wasGrid || (icons != null) != wasIcons || maxCell != wasMax || fitLines != wasFit)
            {
                cell = tall = maxCell;   // else the fitted size stays: a rebuild keeps its cells
                // A list's rows can't be a grid's cells, nor one kind or size of cell another's: they go.
                foreach (var v in realized.Values) v.Destroy();
                foreach (var v in free) v.Destroy();
                realized.Clear(); free.Clear(); ordered.Clear();
            }
            var items = list?.Items ?? new List<MenuListItem>();
            if (state != null)
            {
                state.Body = this;
                if (state.Query == null) state.Query = Host.SavedQuery(state.Ordinal) ?? "";
            }
            // The rows drawn now stay on their items (by key) where those are still there: the cursor and the view don't jump.
            var carry = new List<KeyValuePair<string, KitRowView>>(realized.Count);
            foreach (var kv in realized) if (kv.Value.Spec?.Item != null) carry.Add(new KeyValuePair<string, KitRowView>(kv.Value.Spec.Item.Key, kv.Value));
            realized.Clear();
            itemSpecs = new RowSpec[items.Count];
            keyIndex.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                string k = items[i].Key ?? "";
                if (!keyIndex.ContainsKey(k)) keyIndex[k] = i;
            }
            Filter();
            want = -1;
            foreach (var kv in carry)
            {
                var v = kv.Value;
                if (v.Root && keyIndex.TryGetValue(kv.Key ?? "", out int i) && posOf[i] >= 0 && !realized.ContainsKey(i))
                {
                    realized[i] = v;
                    BindRow(v, i);
                }
                else Free(v);
            }
            // A page's first draw: only the lines in view, the spare ones come a frame at a time (Sync).
            if (icons != null && realized.Count == 0) { spareStep = 0; stepFrame = Time.frameCount; }
            Root.name = "Kit list: " + (list?.Items?.Count ?? 0) + " items (ModdingToolkit)";
            Resize();
            // The host links the navigation once every row is bound. An icon grid waits for the layout: until then every one of
            // a page's grids would seem to be at the top, in view.
            if (icons == null) Sync(true, false);
        }

        private void Filter()
        {
            var items = list?.Items;
            int n = items?.Count ?? 0;
            shown.Clear();
            if (posOf.Length != n) posOf = new int[n];
            var terms = KitList.Terms(state?.Query);
            for (int i = 0; i < n; i++)
            {
                if (terms == null || KitList.Matches(items[i], terms)) { posOf[i] = shown.Count; shown.Add(i); }
                else posOf[i] = -1;
            }
        }

        /// <summary>The search changed: filter, drop the rows of items it hides, size the spacer, keep the search field in view, draw.</summary>
        internal void QueryChanged()
        {
            if (!Root || Spec == null || Spec.Expired || state == null || state.Body != this) return;
            Host.SaveQuery(state.Ordinal, state.Query);
            Filter();
            drop.Clear();
            foreach (var kv in realized) drop.Add(kv.Key);
            foreach (int i in drop)
            {
                if (posOf[i] >= 0) continue;
                Free(realized[i]);
                realized.Remove(i);
            }
            want = -1;
            Resize();
            Host.Relayout();
            Host.KeepSearchInView(state);
            Sync(true);
            Host.Relink();
        }

        private float Width => Root && Root.rect.width > 10f ? Root.rect.width : Host.ColumnWidth;

        // Where MostColumns sizes cells by width, the scrollbar counts as shown: cells that follow it in and out would flicker.
        private float Room => (LeastCell > 0f ? Mathf.Min(Width, Host.WidthWithBar) : Width) - KitLayout.LeftInset - KitLayout.RightMargin;

        /// <summary>A cell's least width where MostColumns asks for more of them: 0 where it doesn't count.</summary>
        private float LeastCell => icons != null && icons.MostColumns > 0 && Host.Extra != null ? KitGridMath.LeastCell * Host.Extra.Value.K : 0f;

        private int FitColumns()
        {
            if (!grid) return 1;
            float least = LeastCell;
            return KitGridMath.Columns(Room, list.GridColumns, icons != null ? Host.IconColumnsCap : int.MaxValue,
                                       least > 0f ? icons.MostColumns : 0, tall, least, KitList.CellGap);
        }

        /// <summary>The cells' size with this many on a line: the height's, or narrower where MostColumns put more there.</summary>
        private float CellFor(int columns)
        {
            float least = LeastCell;
            return least <= 0f ? tall : Mathf.Max(Mathf.Min(tall, least), KitGridMath.CellWidth(Room, columns, tall, KitList.CellGap));
        }

        private void SizeCells(float size)
        {
            if (Mathf.Abs(size - cell) < 0.5f) return;
            cell = size;
            foreach (var v in realized.Values) (v as GridCellView)?.SetSize(cell);
            foreach (var v in free) (v as GridCellView)?.SetSize(cell);
        }

        private float LineHeight => grid ? cell + KitList.CellGap : KitLayout.ItemHeight;
        private int Lines => grid ? (shown.Count + cols - 1) / cols : shown.Count;

        /// <summary>The spacer's height for the items shown, or the "No matches." line.</summary>
        private void Resize()
        {
            cols = FitColumns();
            if (grid) SizeCells(CellFor(cols));
            int lines = Lines;
            float h = lines == 0 ? 0f : grid ? lines * LineHeight - KitList.CellGap + 2f * KitList.GridPad : lines * LineHeight;
            bool noneShows = shown.Count == 0 && Total > 0;
            if (noneShows && none == null)
            {
                none = NoteView.Make(Host);
                if (none != null) none.Root.SetParent(Root, false);
            }
            if (none != null && none.Root)
            {
                none.Root.gameObject.SetActive(noneShows);
                if (noneShows)
                {
                    none.Bind(new RowSpec(list.Owner, RowKind.Note) { Label = KitList.NoMatches });
                    var rt = none.Root;
                    rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f); rt.pivot = new Vector2(0.5f, 1f);
                    rt.anchoredPosition = Vector2.zero;
                    rt.sizeDelta = new Vector2(0f, none.Height);
                    h = none.Height;
                }
            }
            height = h;
            SetHeight(h);
        }

        /// <summary>The spacer's top, from the top of the rows' content.</summary>
        private float SpacerTop(RectTransform content)
        {
            var world = Root.TransformPoint(new Vector3(Root.rect.xMin, Root.rect.yMax, 0f));
            var local = content.InverseTransformPoint(world);
            return content.rect.yMax - local.y;
        }

        /// <summary>
        /// Works out which items get a drawn row and binds them; true when that changed (the navigation is linked again). Only
        /// does work when the scroll, the view's size or width, or the cursor moved since the last time, or <paramref name="force"/>.
        /// </summary>
        internal bool Sync(bool force) => Sync(force, true);

        /// <summary>As <see cref="Sync(bool)"/>, but the caller links the navigation (once, after every body).</summary>
        internal bool SyncUnlinked(bool force) => Sync(force, false);

        private bool Sync(bool force, bool relink)
        {
            if (!Root || list == null || Spec == null || Spec.Expired) return false;
            var sel = Host.Selected;
            var content = Host.Content;
            var scroll = Host.RowsScroll;
            float pos = content ? content.anchoredPosition.y : 0f;
            float viewH = scroll && scroll.viewport ? scroll.viewport.rect.height : 0f;
            float width = Root.rect.width;
            bool narrow = Host.Narrow;
            // Where the list starts in the rows: a row above it that grows or shrinks moves which items are in view.
            float spacerTop = content && Recycles ? SpacerTop(content) : 0f;
            bool grow = icons != null && spareStep < 2 * KitList.Spare && Time.frameCount != stepFrame;
            if (!force && !grow && !more && pos == lastPos && viewH == lastView && sel == lastSel && Mathf.Abs(width - lastWidth) < 0.5f && narrow == lastNarrow
                && Mathf.Abs(spacerTop - lastTop) < 0.5f) return false;
            if (grow) { spareStep++; stepFrame = Time.frameCount; }
            bool resized = FitCells(viewH);
            if (resized)
            {
                pos = content ? content.anchoredPosition.y : 0f;
                width = Root.rect.width;
                spacerTop = content && Recycles ? SpacerTop(content) : 0f;
            }
            bool widthChanged = Mathf.Abs(width - lastWidth) >= 0.5f || narrow != lastNarrow;
            lastPos = pos; lastView = viewH; lastSel = sel; lastWidth = width; lastNarrow = narrow; lastTop = spacerTop;
            bool colsChanged = grid && (FitColumns() != cols || Mathf.Abs(CellFor(cols) - cell) >= 0.5f);
            if (colsChanged) { Resize(); Host.Relayout(); }
            int count = shown.Count;
            need.Clear();
            int kept = -1;
            int selPos = -1, seenFrom = 0, seenTo = int.MaxValue;
            foreach (var kv in realized) if (kv.Value.Go && kv.Value.Go == sel) { selPos = posOf[kv.Key]; break; }
            if (!Recycles)
            {
                for (int p = 0; p < count; p++) need.Add(p);
            }
            else
            {
                float rowH = LineHeight;
                float top = spacerTop;
                if (viewH < 1f) viewH = 1200f;
                int lines = Lines;
                // Below first: one line a step.
                int above = icons != null ? spareStep / 2 : KitList.Spare, below = icons != null ? (spareStep + 1) / 2 : KitList.Spare;
                int a = Mathf.FloorToInt((pos - top - (grid ? KitList.GridPad : 0f)) / rowH) - above;
                int b = Mathf.FloorToInt((pos - top + viewH) / rowH) + below;
                // An icon grid wholly out of view keeps only its first and last cell: a page may hold many.
                bool outside = icons != null && (b < 0 || a > lines - 1);
                a = Mathf.Clamp(a, 0, lines - 1); b = Mathf.Clamp(b, 0, lines - 1);
                if (b - a > KitList.MaxLines) b = a + KitList.MaxLines;
                seenFrom = a * cols; seenTo = (b + 1) * cols - 1;
                for (int line = a; line <= b && !outside; line++)
                    for (int c = 0; c < cols; c++)
                    {
                        int p = grid ? line * cols + c : line;
                        if (p < count) need.Add(p);
                        if (!grid) break;
                    }
                // The edges (where the cursor comes in from the rows around the list), the cursor's neighbours, the item asked for.
                need.Add(0); need.Add(count - 1);
                if (grid && !outside) need.Add(Math.Min(count - 1, cols - 1));
                if (icons != null)
                {
                    // The cursor is in the grid before or after: it comes in by any column of the nearest line.
                    var before = Host.NeighbourGrid(this, -1);
                    if (before != null && before.ViewOf(sel) != null)
                        for (int p = 0; p < cols && p < count; p++) need.Add(p);
                    var after = Host.NeighbourGrid(this, 1);
                    if (after != null && after.ViewOf(sel) != null)
                        for (int p = (count - 1) / cols * cols; p >= 0 && p < count; p++) need.Add(p);
                }
                Around(selPos, count);
                // The cursor is in the side panel: the cell it goes back to.
                kept = Host.KeptCell(this);
                if (kept >= 0) { need.Add(kept); Around(kept, count); }
                if (want >= 0 && want < posOf.Length && posOf[want] >= 0) { need.Add(posOf[want]); Around(posOf[want], count); }
            }
            bool changed = false;
            bound.Clear();
            drop.Clear();
            foreach (var kv in realized)
            {
                int p = posOf[kv.Key];
                if (p < 0 || (!need.Contains(p) && !(kv.Value.Go && kv.Value.Go == sel))) drop.Add(kv.Key);
            }
            foreach (int i in drop) { Free(realized[i]); realized.Remove(i); changed = true; }
            missing.Clear();
            foreach (int p in need) if (!realized.ContainsKey(shown[p])) missing.Add(p);
            int now = missing.Count;
            more = false;
            if (icons != null && now > 0)
            {
                // A few a frame: the cursor's (and the one asked for) first, then the lines in view from the top, then the rest.
                int wanted = want >= 0 && want < posOf.Length ? posOf[want] : -1, must = 0;
                int back = kept;
                Func<int, int> rank = p => p == selPos || p == wanted || p == back ? 0 : p >= seenFrom && p <= seenTo ? 1 : 2;
                missing.Sort((x, y) => rank(x) != rank(y) ? rank(x).CompareTo(rank(y)) : x.CompareTo(y));
                while (must < now && rank(missing[must]) == 0) must++;
                if (Time.frameCount != takenFrame) { takenFrame = Time.frameCount; taken = 0; }
                now = KitGridMath.Take(now, must, taken);
                taken += now;
                more = now < missing.Count;
            }
            for (int m = 0; m < now; m++)
            {
                int p = missing[m], i = shown[p];
                if (realized.ContainsKey(i)) continue;
                var v = Take();
                if (v == null) break;
                realized[i] = v;
                BindRow(v, i);
                bound.Add(i);
                changed = true;
            }
            if (widthChanged && icons == null) foreach (var kv in realized) if (!bound.Contains(kv.Key)) BindRow(kv.Value, kv.Key);   // columns come or go with the width
            // A picture cell shows the same at any width: it's only placed again (below).
            if (widthChanged && icons != null && Host.OpenStats != null) foreach (var kv in realized) if (!bound.Contains(kv.Key)) Host.OpenStats.Kept++;
            if (changed || colsChanged || widthChanged || force || resized)
            {
                ordered.Clear();
                foreach (var kv in realized) { Place(kv.Value, posOf[kv.Key]); ordered.Add(kv.Value); }
                ordered.Sort((x, y) => Pos(x).CompareTo(Pos(y)));
            }
            if ((changed || colsChanged || resized) && relink) Host.Relink();   // a grid's neighbours change with its columns
            return changed || colsChanged || resized;
        }

        /// <summary>With FitLines, sizes the cells to the view's height; true when the size changed (and the page was laid out).</summary>
        private bool FitCells(float viewH)
        {
            if (icons == null || fitLines <= 0 || viewH < 1f) return false;
            int least = Host.SplitView ? Math.Min(2, fitLines) : fitLines;
            var extra = Host.Extra;
            float fitted = extra != null
                ? KitGridMath.FitLoose(viewH, extra.Value.LeastRows, maxCell, KitList.CellGap, KitList.GridPad)
                : KitGridMath.Fit(viewH, least, maxCell, KitList.CellGap, KitList.GridPad, out _);
            if (Mathf.Abs(fitted - tall) < 1f) return false;
            tall = fitted;
            Resize();
            Host.Relayout();
            return true;
        }

        private void Around(int p, int count)
        {
            if (p < 0) return;
            if (p > 0) need.Add(p - 1);
            if (p < count - 1) need.Add(p + 1);
            if (grid)
            {
                if (p - cols >= 0) need.Add(p - cols);
                if (p + cols < count) need.Add(p + cols);
                else if (p / cols < (count - 1) / cols) need.Add(count - 1);
            }
        }

        private int Pos(KitRowView v)
        {
            var it = v.Spec?.Item;
            if (it == null || !keyIndex.TryGetValue(it.Key ?? "", out int i)) return int.MaxValue;
            // Two items may share a key: find this row's own index.
            if (!realized.TryGetValue(i, out var at) || at != v)
                foreach (var kv in realized) if (kv.Value == v) { i = kv.Key; break; }
            return i < posOf.Length ? posOf[i] : int.MaxValue;
        }

        /// <summary>The drawn cell at this place among the items shown, or null.</summary>
        private Selectable CellAt(int p) =>
            p >= 0 && p < shown.Count && realized.TryGetValue(shown[p], out var v) && v.Sel ? v.Sel : null;

        /// <summary>Asks the drawn icon cells' pictures again: all of them, or those of items with this tag.</summary>
        internal void RedrawCells(object tag)
        {
            if (icons == null) return;
            foreach (var kv in realized)
                if (kv.Value is GridCellView c && c.Spec?.Item != null && (tag == null || Equals(c.Spec.Item.Tag, tag)))
                {
                    c.Spec.Icon = IconOf(c.Spec.Item);
                    c.Redraw();
                }
        }

        private ModIcon IconOf(MenuListItem item)
        {
            ModIcon icon = null;
            var ask = icons?.Icon;
            if (ask != null) Callbacks.Guard(list.Owner, $"the icon of '{item.Label}'", () => icon = ask(item));
            return icon ?? item.Icon;
        }

        private KitRowView Take()
        {
            if (free.Count > 0)
            {
                var v = free[free.Count - 1];
                free.RemoveAt(free.Count - 1);
                if (v.Root) return v;
            }
            KitRowView made = null;
            var stats = icons != null ? Host.OpenStats : null;
            long from = stats != null ? Stopwatch.GetTimestamp() : 0;
            try { made = grid ? (KitRowView)GridCellView.Make(Host, cell, icons == null) : ItemRowView.Make(Host); }
            catch (Exception e) { KitPrefabs.Once("make list row", "Kit list: making a row failed: " + e); }
            if (stats != null) { stats.Made++; stats.CellTicks += Stopwatch.GetTimestamp() - from; }
            if (made == null || !made.Root) return null;
            made.Root.SetParent(Root, false);
            var le = made.Root.GetComponent<LayoutElement>();
            if (le) le.ignoreLayout = true;
            return made;
        }

        private void Free(KitRowView v)
        {
            if (v.Spec != null && ReferenceEquals(v.Spec.View, v)) v.Spec.View = null;
            if (Host.Hovered == v) Host.Hovered = null;
            if (v.Root) v.Root.gameObject.SetActive(false);
            free.Add(v);
        }

        private void BindRow(KitRowView v, int i)
        {
            var spec = itemSpecs[i] ?? (itemSpecs[i] = KitBuild.ItemSpec(list, list.Items[i]));
            if (!v.Root.gameObject.activeSelf) v.Root.gameObject.SetActive(true);
            if (icons != null) spec.Icon = IconOf(list.Items[i]);
            try { v.Bind(spec); }
            catch (Exception e) { KitPrefabs.Once("bind list row", $"Kit list: drawing the item '{spec.Label}' failed: {e}"); }
            spec.View = v;
        }

        private void Place(KitRowView v, int p)
        {
            var rt = v.Root;
            if (!rt || p < 0) return;
            if (grid)
            {
                int line = p / cols, c = p % cols;
                float span = cols * cell + (cols - 1) * KitList.CellGap;
                float left = Mathf.Max(KitLayout.LeftInset, (Width - span) / 2f);
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.sizeDelta = new Vector2(cell, cell);
                rt.anchoredPosition = new Vector2(left + c * (cell + KitList.CellGap), -(KitList.GridPad + line * LineHeight));
            }
            else
            {
                rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.sizeDelta = new Vector2(0f, KitLayout.ItemHeight);
                rt.anchoredPosition = new Vector2(0f, -p * KitLayout.ItemHeight);
            }
        }

        // ---- what the host reads ----

        /// <summary>The drawn rows that take the cursor, in item order.</summary>
        internal void AddSelectables(List<KitRowView> into)
        {
            foreach (var v in ordered) if (v.Sel && v.Root && v.Root.gameObject.activeSelf) into.Add(v);
        }

        /// <summary>The drawn rows in item order, or the "No matches." line.</summary>
        internal void AddDrawn(List<KitRowView> into)
        {
            if (none != null && none.Root && none.Root.gameObject.activeSelf) into.Add(none);
            foreach (var v in ordered) if (v.Root && v.Root.gameObject.activeSelf) into.Add(v);
        }

        internal KitRowView ViewOf(GameObject go)
        {
            if (!go) return null;
            foreach (var v in ordered) if (v.Root && v.Root.gameObject == go) return v;
            return null;
        }

        internal void RelabelRows()
        {
            foreach (var v in ordered) v.Relabel();
        }

        /// <summary>Draws the item with this cursor key (drawer, then the item's key) and returns its row, or null.</summary>
        internal KitRowView Realize(string cursorKey)
        {
            if (string.IsNullOrEmpty(cursorKey)) return null;
            int nl = cursorKey.IndexOf('\n');
            if (nl < 0 || cursorKey.Substring(0, nl) != (grid ? "cell" : "item")) return null;
            string reuse = cursorKey.Substring(nl + 1);
            if (reuse.Length == 0 || reuse[0] != KitCursorKey.Item) return null;
            return keyIndex.TryGetValue(reuse.Substring(1), out int i) ? RealizeIndex(i) : null;
        }

        /// <summary>The place among the items shown of the one with this cursor key, or -1.</summary>
        internal int PlaceOf(string cursorKey)
        {
            string lead = (grid ? "cell\n" : "item\n") + KitCursorKey.Item;
            if (cursorKey == null || !cursorKey.StartsWith(lead, StringComparison.Ordinal)) return -1;
            return keyIndex.TryGetValue(cursorKey.Substring(lead.Length), out int i) && i < posOf.Length ? posOf[i] : -1;
        }

        /// <summary>The drawn row at this place among the items shown, or null.</summary>
        internal KitRowView DrawnAt(int place) => place >= 0 && place < shown.Count && realized.TryGetValue(shown[place], out var v) ? v : null;

        /// <summary>Right from the cells with nothing of the grid there leads to <paramref name="into"/> (after <see cref="LinkGrid"/>).</summary>
        internal void LinkRight(Selectable into)
        {
            foreach (var v in ordered)
            {
                var s = v.Sel;
                if (!s || !KitGridMath.Crosses(Pos(v), shown.Count, cols)) continue;
                var nav = s.navigation;
                nav.selectOnRight = into;
                s.navigation = nav;
            }
        }

        /// <summary>A drawn row's place among the items shown.</summary>
        internal int PlaceOfRow(KitRowView v) => Pos(v);

        /// <summary>Draws the first item the search shows with this label and returns its row, or null (the test seam).</summary>
        internal KitRowView RealizeLabel(string label)
        {
            var items = list?.Items;
            if (items == null) return null;
            foreach (int i in shown) if (GameFont.Clean(items[i].Label ?? "") == label) return RealizeIndex(i);
            return null;
        }

        /// <summary>Draws the first item the search shows and returns its row, or null.</summary>
        internal KitRowView RealizeFirst() => shown.Count > 0 ? RealizeIndex(shown[0]) : null;

        private KitRowView RealizeIndex(int i)
        {
            if (i < 0 || i >= posOf.Length || posOf[i] < 0) return null;
            want = i;
            Sync(true);
            return realized.TryGetValue(i, out var v) ? v : null;
        }

        /// <summary>
        /// A grid's two-way navigation, after the host linked every row in one chain: left and right along a line, up and down
        /// a column; above the first line and below the last, where the chain led (the rows around the grid).
        /// </summary>
        internal void LinkGrid()
        {
            if (!grid || ordered.Count == 0) return;
            int count = shown.Count;
            KitRowView first = null, last = null;
            foreach (var v in ordered) { int p = Pos(v); if (p == 0) first = v; if (p == count - 1) last = v; }
            Selectable before = first?.Sel ? first.Sel.navigation.selectOnUp : null;
            Selectable after = last?.Sel ? last.Sel.navigation.selectOnDown : null;
            var byPos = new Dictionary<int, KitRowView>();
            foreach (var v in ordered) byPos[Pos(v)] = v;
            // Between two icon grids the cursor keeps its column.
            var up = icons != null ? Host.NeighbourGrid(this, -1) : null;
            var down = icons != null ? Host.NeighbourGrid(this, 1) : null;
            Selectable At(int p) => byPos.TryGetValue(p, out var v) && v.Sel ? v.Sel : null;
            foreach (var kv in byPos)
            {
                int p = kv.Key;
                var s = kv.Value.Sel;
                if (!s) continue;
                int c = p % cols, lastLine = (count - 1) / cols;
                var nav = new Navigation { mode = Navigation.Mode.Explicit };
                nav.selectOnLeft = c > 0 ? At(p - 1) : null;
                nav.selectOnRight = c < cols - 1 && p + 1 < count ? At(p + 1) : null;
                Selectable above = up != null ? up.CellAt(KitGridMath.Enter(c, up.shown.Count, up.cols, true)) : null;
                Selectable below = down != null ? down.CellAt(KitGridMath.Enter(c, down.shown.Count, down.cols, false)) : null;
                nav.selectOnUp = p - cols >= 0 ? At(p - cols) ?? At(p - 1) : above ?? before;
                nav.selectOnDown = p + cols < count ? At(p + cols) ?? At(p + 1) : p / cols < lastLine ? At(count - 1) : below ?? after;
                s.navigation = nav;
            }
        }
    }

    /// <summary>
    /// A grid cell, 150x150: a copy of the Sandbox menu's icon button (the text button when that isn't there) with the item's
    /// icon, its label under it on a dark strip, its value as a price band at the top ("Owned" for an owned item with no
    /// value), its badge in the top corner, a checkbox in the other one when the item has one, and the Selected tint.
    /// The press is the button's own.
    /// </summary>
    internal sealed class GridCellView : KitRowView
    {
        private TextMeshProUGUI band;
        private Image bandBack, tint, kept;
        private KitText.Badge badge;
        private Image cross;
        private UIButtonCheckbox box;
        private bool badgeMade, boxTried;                               // made on first need: most cells never have them
        private float size = KitList.CellSize;
        private int openBinds;                                          // binds while its window opens (KitOpenStats)

        internal override string Drawer => "cell";
        internal override float Height => size;

        /// <summary>A cell <paramref name="size"/> wide and tall; without <paramref name="label"/> the picture takes its middle.</summary>
        internal static GridCellView Make(KitHost host, float size, bool label)
        {
            var v = new GridCellView { Host = host, size = size };
            var iconButton = KitPrefabs.IconButton();
            Button btn;
            if (iconButton)
            {
                var c = KitPrefabs.Clone(iconButton, host.Content, "Kit grid cell (ModdingToolkit)");
                v.Root = (RectTransform)c.transform;
                btn = c.GetComponent<Button>();
                // Its own picture slots stay empty (the kit draws the item's icon); the button's highlight graphic stays.
                var keep = btn ? btn.targetGraphic : null;
                foreach (Transform ch in v.Root)
                    if (!keep || (keep.transform != ch && !keep.transform.IsChildOf(ch))) ch.gameObject.SetActive(false);
                if (btn) btn.onClick.AddListener(GameDelegate.Ui(() => host.Press(v)));
            }
            else
            {
                if (!host.ButtonPrefab) return null;
                var b = KitPrefabs.Clone(host.ButtonPrefab, host.Content, "Kit grid cell (ModdingToolkit)");
                v.Root = (RectTransform)b.transform;
                btn = b.GetComponent<Button>();
                var title = KitPrefabs.ButtonTitle[b];
                if (title) title.gameObject.SetActive(false);
                if (host.Pc) b.Set("", GameDelegate.Of<SandboxMenuItemCallback>((Action<PlayerController>)(pc => host.Press(v))), host.Pc);
                else { b.Set("", null, null); if (btn) btn.onClick.AddListener(GameDelegate.Ui(() => host.Press(v))); }
            }
            v.Sel = btn ? (Selectable)btn : v.Root.GetComponent<Selectable>();
            foreach (var f in v.Root.GetComponents<ContentSizeFitter>()) UnityEngine.Object.DestroyImmediate(f);
            var le = v.Root.GetComponent<LayoutElement>() ?? v.Root.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
            v.Root.sizeDelta = new Vector2(size, size);
            var style = host.Style;

            v.tint = Part(v.Root, "Selected").gameObject.AddComponent<Image>();
            KitText.Stretch(v.tint.rectTransform, 4f, 4f, 4f, 4f);
            v.tint.color = KitLayout.SelectedTint;
            v.tint.raycastTarget = false;

            v.IconImage = v.MakeIcon(v.Root);
            v.IconImage.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var irt = v.IconImage.rectTransform;
            irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f); irt.pivot = new Vector2(0.5f, 0.5f);
            irt.sizeDelta = label ? new Vector2(96f, 96f) : new Vector2(size - 24f, size - 24f);
            irt.anchoredPosition = new Vector2(0f, label ? 10f : 0f);
            if (label) v.MakeLabel(style);

            v.Root.gameObject.AddComponent<KitRowHover>().View = v;
            return v;
        }

        /// <summary>The rim of the button's selected look, fainter: the cursor is in the side panel and comes back here.</summary>
        internal void MarkKept(bool on)
        {
            if (!Root) return;
            if (!kept)
            {
                var rim = on && Sel ? Sel.spriteState.selectedSprite : null;
                if (!rim) return;
                kept = Part(Root, "Kept").gameObject.AddComponent<Image>();
                KitText.Stretch(kept.rectTransform, 0f, 0f, 0f, 0f);
                kept.sprite = rim;
                kept.type = Image.Type.Sliced;
                kept.fillCenter = false;
                kept.color = new Color(1f, 1f, 1f, 0.7f);
                kept.raycastTarget = false;
            }
            kept.gameObject.SetActive(on);
        }

        /// <summary>The price band along the top.</summary>
        private void MakeBand()
        {
            var top = Part(Root, "Value band");
            top.anchorMin = new Vector2(0f, 1f); top.anchorMax = new Vector2(1f, 1f); top.pivot = new Vector2(0.5f, 1f);
            top.sizeDelta = new Vector2(-10f, 30f); top.anchoredPosition = new Vector2(0f, -5f);
            bandBack = top.gameObject.AddComponent<Image>(); bandBack.color = new Color(0.08f, 0.32f, 0.12f, 0.85f); bandBack.raycastTarget = false;
            band = KitText.NewText("Value", top, "", 21f, KitLayout.Paper, TextAlignmentOptions.Center, Host.Style);
            band.enableWordWrapping = false; band.overflowMode = TextOverflowModes.Ellipsis; band.fontStyle = FontStyles.Bold;
            KitText.Stretch(band.rectTransform, 4f, 0f, 4f, 0f);
            if (box) top.SetSiblingIndex(box.transform.GetSiblingIndex());   // under a checkbox made before it
        }

        /// <summary>The badge in the top right corner, under a checkbox made before it.</summary>
        private void MakeBadge()
        {
            badge = KitText.Badge.Make(Root, Host.Style);
            badgeMade = true;
            if (box) badge.Root.SetSiblingIndex(box.transform.GetSiblingIndex());
        }

        private void MakeBox()
        {
            boxTried = true;
            var prefab = KitPrefabs.CheckboxPrefab();
            if (!prefab) return;
            box = KitPrefabs.Clone(prefab, Root, "Checkbox");
            var brt = (RectTransform)box.transform;
            brt.anchorMin = brt.anchorMax = new Vector2(0f, 1f); brt.pivot = new Vector2(0f, 1f);
            brt.sizeDelta = new Vector2(34f, 34f);
            box.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var bb = box.GetComponent<Button>();
            if (bb) { bb.navigation = new Navigation { mode = Navigation.Mode.None }; bb.onClick = new Button.ButtonClickedEvent(); }
            foreach (var g in box.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
        }

        /// <summary>A fitted icon grid's cell at another size.</summary>
        internal void SetSize(float s)
        {
            size = s;
            if (!Root) return;
            Root.sizeDelta = new Vector2(s, s);
            if (IconImage && !LabelText) IconImage.rectTransform.sizeDelta = new Vector2(s - 24f, s - 24f);
            if (badgeMade) Relabel();   // its width is cut to the cell's
        }

        /// <summary>The label on a dark strip along the bottom.</summary>
        private void MakeLabel(TMP_Text style)
        {
            var strip = Part(Root, "Label strip");
            strip.anchorMin = new Vector2(0f, 0f); strip.anchorMax = new Vector2(1f, 0f); strip.pivot = new Vector2(0.5f, 0f);
            strip.sizeDelta = new Vector2(-10f, 34f); strip.anchoredPosition = new Vector2(0f, 5f);
            var sb = strip.gameObject.AddComponent<Image>(); sb.color = new Color(0f, 0f, 0f, 0.55f); sb.raycastTarget = false;
            LabelText = KitText.NewText("Label", strip, "", 21f, KitLayout.Paper, TextAlignmentOptions.Center, style);
            LabelText.enableWordWrapping = false; LabelText.overflowMode = TextOverflowModes.Ellipsis;
            KitText.Stretch(LabelText.rectTransform, 4f, 0f, 4f, 0f);
        }

        /// <summary>The picture changed: draw it and the rest again.</summary>
        internal void Redraw()
        {
            ShowIcon(Spec);
            Relabel();
        }

        private static RectTransform Part(RectTransform parent, string name)
        {
            var rt = KitText.NewUI(name, parent);
            rt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            return rt;
        }

        internal override void Bind(RowSpec s)
        {
            Spec = s;
            var stats = !LabelText ? Host.OpenStats : null;
            if (stats != null) { stats.Binds++; stats.MostOnOne = Math.Max(stats.MostOnOne, ++openBinds); }
            Root.name = "Kit grid cell: " + s.Label + " (ModdingToolkit)";
            ShowIcon(s);
            if (LabelText) LabelText.text = Clean(s.Label);
            Root.sizeDelta = new Vector2(size, size);
            Grey(s.Enabled);
            Relabel();
        }

        internal override void Relabel()
        {
            var it = Spec?.Item;
            if (it == null) return;
            string v = Clean(string.IsNullOrEmpty(it.Value) && it.Owned ? "Owned" : it.Value);
            if (v.Length > 0 && !bandBack) MakeBand();
            if (bandBack) { bandBack.gameObject.SetActive(v.Length > 0); band.text = v; }
            if (!string.IsNullOrEmpty(Spec.Badge) && !badgeMade) MakeBadge();
            float grow = Host.Extra?.K ?? 1f;
            if (badgeMade) badge.Text.fontSize = KitLayout.BadgeSize * grow;
            float bw = badgeMade ? badge.Set(Spec.Badge, Spec.BadgeColor, 0f) : 0f;
            if (bw > 0f)
            {
                badge.Root.anchorMin = badge.Root.anchorMax = new Vector2(1f, 1f);
                badge.Root.pivot = new Vector2(1f, 1f);
                badge.Root.sizeDelta = new Vector2(Mathf.Min(bw, size - 12f), 30f * grow);
                badge.Root.anchoredPosition = new Vector2(-6f, v.Length > 0 ? -38f : -6f);
            }
            if (it.Checked.HasValue && !boxTried) MakeBox();
            bool check = it.Checked.HasValue && box;
            if (box)
            {
                box.gameObject.SetActive(check);
                ((RectTransform)box.transform).anchoredPosition = new Vector2(6f, v.Length > 0 ? -38f : -6f);
                if (check) box.SetChecked(it.Checked.Value);
            }
            if (it.CrossMark && !cross)
            {
                cross = Part(Root, "Cross mark").gameObject.AddComponent<Image>();
                cross.sprite = KitChips.CrossSprite();
                cross.raycastTarget = false;
                var crt = cross.rectTransform;
                crt.anchorMin = crt.anchorMax = new Vector2(0f, 1f); crt.pivot = new Vector2(0f, 1f);
                crt.sizeDelta = new Vector2(28f, 28f);
            }
            if (cross)
            {
                cross.gameObject.SetActive(it.CrossMark);
                // Under the value band, and beside a checkbox.
                cross.rectTransform.anchoredPosition = new Vector2(check ? 44f : 6f, v.Length > 0 ? -38f : -6f);
            }
            if (tint) tint.gameObject.SetActive(it.Selected);
        }

        internal override string ShownValue => Spec?.Item == null ? "" : Clean(string.IsNullOrEmpty(Spec.Item.Value) && Spec.Item.Owned ? "Owned" : Spec.Item.Value);
    }
}
