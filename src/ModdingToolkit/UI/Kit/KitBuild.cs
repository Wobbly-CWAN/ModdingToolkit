using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx;

namespace ModdingToolkit
{
    /// <summary>
    /// Runs a page's build callback and turns what it asked for into the rows to draw, for every host (the Tab menu, windows,
    /// the main menu's window): Info lines and a leading run of Text go to the text area, a later Text is a note, and a list
    /// becomes its header row and one row per item (or its Empty line). No game types here.
    /// </summary>
    internal static class KitBuild
    {
        private const double SlowBuildMs = 5.0;
        private static readonly HashSet<string> logged = new HashSet<string>();

        /// <summary>Builds a page for <paramref name="player"/> (null on the main menu) and returns its rows; the text area's lines go to <paramref name="info"/>.</summary>
        internal static List<RowSpec> Run(PluginBase owner, ModPlayer player, string title, Action<MenuPage> build, ModWindow window, List<string> info)
        {
            var page = new MenuPage(owner, player, title, window);
            var sw = Stopwatch.StartNew();
            Callbacks.Guard(owner, $"menu page '{title}'", () => build?.Invoke(page));
            sw.Stop();
            if (sw.Elapsed.TotalMilliseconds > SlowBuildMs && logged.Add("slow " + Callbacks.Name(owner) + "/" + title))
                ModdingToolkitPlugin.LogSource?.LogInfo($"[{Callbacks.Name(owner)}] the menu page '{title}' took {sw.Elapsed.TotalMilliseconds:0.0} ms to build; it runs on every refresh, so keep builds cheap");
            return Map(page.Rows, info);
        }

        /// <summary>The rows to draw from what a build asked for.</summary>
        internal static List<RowSpec> Map(List<RowSpec> asked, List<string> info)
        {
            var rows = new List<RowSpec>();
            bool leading = true;
            int lists = 0, plain = 0;   // every list and grid (the bodies' reuse); the lists alone (their saved searches: grids have none)
            foreach (var r in asked)
            {
                if (r == null) continue;
                if (r.Side) { rows.Add(r); continue; }   // the panel's rows count for nothing among the page's
                if (r.Kind == RowKind.Info) { info.Add(r.Label ?? ""); r.Expired = true; continue; }
                if (r.Kind == RowKind.Text)
                {
                    if (leading) { info.Add(r.Label ?? ""); r.Expired = true; continue; }
                    r.Kind = RowKind.Note;
                }
                leading = false;
                if (r.Kind == RowKind.List || r.Kind == RowKind.Grid) { Expand(r, rows, lists++, r.Kind == RowKind.Grid ? -1 : plain++); continue; }
                if (r.Kind == RowKind.Search) r.Pinned = NoMain(rows);
                rows.Add(r);
            }
            var door = rows.Find(x => x.SideDoor);
            if (door != null) rows.Remove(door);
            PinChips(asked, rows);
            if (door != null)
            {
                // After what's pinned above the rows: a search or chips stay first.
                int at = 0;
                for (int i = 0; i < rows.Count; i++) if (!rows[i].Side) { if (!rows[i].Pinned) break; at = i + 1; }
                rows.Insert(door.Pinned ? at : DoorPlace(asked, rows, door), door);
            }
            if (info.Count == 0 && !rows.Exists(x => !x.Side)) info.Add(ToolkitMenuPageText.NothingHere);
            return rows;
        }

        /// <summary>No row of the page's own yet (a search then is its first row).</summary>
        private static bool NoMain(List<RowSpec> rows) => !rows.Exists(x => !x.Side && !x.SideDoor);

        /// <summary>A door that isn't pinned stays where the build asked for it: before the first row asked after it.</summary>
        private static int DoorPlace(List<RowSpec> asked, List<RowSpec> rows, RowSpec door)
        {
            int from = asked.IndexOf(door);
            for (int i = 0; i < rows.Count; i++)
            {
                var source = rows[i].ListSpec ?? rows[i];
                if (asked.IndexOf(source) > from) return i;
            }
            return rows.Count;
        }

        /// <summary>A line of chips is pinned when every row above it is and a grid comes after it (an empty one too).</summary>
        private static void PinChips(List<RowSpec> asked, List<RowSpec> rows)
        {
            int grid = -1;
            for (int i = 0; i < asked.Count; i++) if (asked[i] != null && asked[i].Kind == RowKind.Grid) grid = i;
            foreach (var r in rows)
            {
                if (r.Side) continue;
                if (r.Chips && asked.IndexOf(r) < grid) r.Pinned = true;
                if (!r.Pinned) break;
            }
        }

        /// <summary>
        /// A list's rows: its search field (when on), its column header (when it has columns and items), and one body that
        /// draws the items (KitList.cs: all of them up to <see cref="KitList.RealAll"/>, else the ones in view, reused as it
        /// scrolls); or its Empty line. A grid is a body of cells. The list's own spec isn't drawn; its handle reaches the items.
        /// </summary>
        private static void Expand(RowSpec list, List<RowSpec> rows, int ordinal, int searchOrdinal)
        {
            var items = list.Items ?? (list.Items = new List<MenuListItem>());
            items.RemoveAll(it => it == null);
            bool grid = list.Kind == RowKind.Grid;
            var cols = grid ? null : list.ListOptions?.Columns;
            if (items.Count == 0)
            {
                rows.Add(new RowSpec(list.Owner, RowKind.Note) { Label = list.ListOptions?.Empty ?? "Nothing here.", ListSpec = list });
                return;
            }
            bool search = !grid && (list.ListOptions?.Search ?? items.Count >= KitList.SearchFrom);
            var state = new KitListState(list, searchOrdinal) { Searchable = search };
            if (!search) state.Query = "";   // no field: no filter (the host clears the page's saved one too)
            list.ListState = state;
            if (search)
                rows.Add(new RowSpec(list.Owner, RowKind.Search)
                {
                    Label = KitList.SearchLabel, ListSpec = list, ListState = state, Pinned = NoMain(rows), Enabled = list.Enabled,
                    Help = "Filters the list as you type: label, columns and value.",
                    GetString = () => state.Query ?? "", SetString = state.SetQuery, Live = state.SetQuery,
                    InputOptions = new MenuInputOptions { Placeholder = KitList.SearchLabel, MaxLength = 60 },
                });
            if (cols != null && cols.Count > 0)
                rows.Add(new RowSpec(list.Owner, RowKind.ListHeader) { Label = "", Columns = new List<string>(cols), ListSpec = list });
            rows.Add(new RowSpec(list.Owner, RowKind.ListBody) { Label = "\u0002list " + ordinal, ListSpec = list, ListState = state });
        }

        /// <summary>The row an item draws as, made when the list's body first shows it.</summary>
        internal static RowSpec ItemSpec(RowSpec list, MenuListItem it)
        {
            return new RowSpec(list.Owner, list.Kind == RowKind.Grid ? RowKind.Cell : RowKind.Item)
            {
                Label = it.Label, Value = string.IsNullOrEmpty(it.Value) && it.Owned ? "Owned" : it.Value, Icon = it.Icon, Badge = it.Locked && string.IsNullOrEmpty(it.Badge) ? "Locked" : it.Badge,
                BadgeColor = it.BadgeColor, Help = it.Help, Item = it, ListSpec = list, Columns = new List<string>(it.Columns),
                Enabled = list.Enabled && !it.Locked,
            };
        }
    }

    /// <summary>Texts shared by the hosts.</summary>
    internal static class ToolkitMenuPageText
    {
        internal const string NothingHere = "Nothing here.";
    }
}
