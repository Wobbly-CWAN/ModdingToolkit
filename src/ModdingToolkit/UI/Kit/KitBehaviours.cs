using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ModdingToolkit
{
    // The kit's only MonoBehaviours: thin forwarders to the page view (knowledge/ui-kit.md, "New MonoBehaviour types").

    /// <summary>A press on an arrow row (pad A, Enter, a click on the row): nothing else on that row handles submit.</summary>
    internal sealed class KitRowPress : MonoBehaviour, ISubmitHandler, IPointerClickHandler
    {
        internal KitRowView View;

        public void OnSubmit(BaseEventData e) => Press();

        public void OnPointerClick(PointerEventData e)
        {
            if (e == null || e.button == PointerEventData.InputButton.Left) Press();
        }

        private void Press()
        {
            try { View?.Host?.Press(View); }
            catch (Exception e) { ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu press failed: " + e); }
        }
    }

    /// <summary>The mouse over a row: its help shows on the help line.</summary>
    internal sealed class KitRowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        internal KitRowView View;

        public void OnPointerEnter(PointerEventData e) { if (View?.Host != null) View.Host.Hovered = View; }

        public void OnPointerExit(PointerEventData e) { if (View?.Host != null && View.Host.Hovered == View) View.Host.Hovered = null; }
    }

    /// <summary>
    /// The right stick, on the rows' container: scrolls the focused text view, else the page's text area, while the cursor
    /// stays on its row. The player's event system finds it above the selected row.
    /// </summary>
    internal sealed class KitScroll : MonoBehaviour, IUIRightMove
    {
        internal KitPageView Host;

        public void OnUIRightMove(AxisEventData e)
        {
            try
            {
                if (Host == null || e == null || Mathf.Abs(e.moveVector.y) < 0.2f) return;
                Host.ScrollText(e.moveVector.y);
            }
            catch (Exception ex) { ModdingToolkitPlugin.LogSource?.LogWarning("Mods menu scroll failed: " + ex); }
        }

        public UIMoveDirectionHold GetHoldingRightButtonDirection() => UIMoveDirectionHold.Vertical;
    }
}
