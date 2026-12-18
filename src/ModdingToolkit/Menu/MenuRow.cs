using UnityEngine;

namespace ModdingToolkit
{
    /// <summary>
    /// A row on a built menu page, returned by the <c>Add…</c> members of <see cref="MenuPage"/>. Set its parts in the build
    /// callback or later (a button's own press, say). Valid until that page's next build or until it's left or closed; after
    /// that <see cref="Active"/> is false and the setters do nothing. Main thread.
    /// </summary>
    public sealed class MenuRow
    {
        private readonly RowSpec spec;

        internal MenuRow(RowSpec spec) { this.spec = spec; }

        /// <summary>False once its page was built again, left or closed.</summary>
        public bool Active => !spec.Expired;

        public string Label
        {
            get => spec.Label;
            set { if (Settable) { spec.Label = value; Redraw(); } }
        }

        /// <summary>
        /// The right slot of a button or submenu: status and numbers only ("12/40", "On", a price). Empty on plain actions.
        /// Arrow rows (toggle, choice, stepper) ignore it.
        /// </summary>
        public string Value
        {
            get => spec.Value;
            set { if (Settable) { spec.Value = value; Redraw(); } }
        }

        /// <summary>The image before the label; null for none. Rows with and without an icon start at the same left edge.</summary>
        public ModIcon Icon
        {
            get => spec.Icon;
            set { if (Settable) { spec.Icon = value; Redraw(); } }
        }

        /// <summary>The help line's text at the bottom of the menu while this row has the cursor or the mouse.</summary>
        public string Help
        {
            get => spec.Help;
            set { if (Settable) { spec.Help = value; Redraw(); } }
        }

        /// <summary>A small tag before the right slot ("Host only", "New"); null for none.</summary>
        public string Badge
        {
            get => spec.Badge;
            set { if (Settable) { spec.Badge = value; Redraw(); } }
        }

        /// <summary>The badge's colour; null for the default dark tag.</summary>
        public Color? BadgeColor
        {
            get => spec.BadgeColor;
            set { if (Settable) { spec.BadgeColor = value; Redraw(); } }
        }

        /// <summary>
        /// False: greyed, presses and left/right ignored, but the cursor still stops on it so its help shows. The
        /// <c>readOnly</c> arguments start it false.
        /// </summary>
        public bool Enabled
        {
            get => spec.Enabled;
            set { if (Settable) { spec.Enabled = value; Redraw(); } }
        }

        /// <summary>
        /// When set, a press asks "<see cref="Label"/>" with this text and Yes / Cancel, and acts only on Yes (and only if the
        /// row is still <see cref="Active"/> then). A second press is ignored while the question is up.
        /// </summary>
        public string Confirm
        {
            get => spec.Confirm;
            set { if (Settable) spec.Confirm = value; }
        }

        /// <summary>Moves this player's cursor to this row, at the end of the frame.</summary>
        public void Focus()
        {
            if (Settable) MenuFeature.Focus(spec);
        }

        private bool Settable => !spec.Expired && NetFeature.OnMain;

        private void Redraw()
        {
            if (spec.View != null) MenuFeature.Redraw(spec);
        }

        public override string ToString() => $"menu row '{spec.Label}' ({(Active ? "on" : "gone")})";
    }
}
