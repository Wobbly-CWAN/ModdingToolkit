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
            ArrangeSide(width);
            sideUsed &= SideContent;
        }
    }
}
