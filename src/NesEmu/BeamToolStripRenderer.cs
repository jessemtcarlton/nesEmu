using System.Drawing.Drawing2D;

namespace NesEmu;

/// <summary>
/// "Night Drive" renderer for every menu bar, drop-down, context menu, tool bar and status bar (set as the
/// ToolStripManager renderer in Program.Main): Night surfaces, a cyan bar on the hovered item, parallelogram check
/// marks, shortcuts in mono, the beam along the top edge of an open drop-down, and slanted separators between the
/// status bar's fields. Only drawing changes; items, shortcuts and behaviour are the menus' own.
/// </summary>
sealed class BeamToolStripRenderer : ToolStripProfessionalRenderer
{
    public BeamToolStripRenderer() : base(new NightColors()) { RoundedEdges = false; }

    sealed class NightColors : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin => Theme.Night;
        public override Color MenuStripGradientEnd => Theme.Night;
        public override Color ToolStripDropDownBackground => Theme.Night;
        public override Color ImageMarginGradientBegin => Theme.Night;
        public override Color ImageMarginGradientMiddle => Theme.Night;
        public override Color ImageMarginGradientEnd => Theme.Night;
        public override Color MenuBorder => Theme.Rim;
        public override Color MenuItemBorder => Theme.Raised;
        public override Color MenuItemSelected => Theme.Raised;
        public override Color MenuItemSelectedGradientBegin => Theme.Raised;
        public override Color MenuItemSelectedGradientEnd => Theme.Raised;
        public override Color MenuItemPressedGradientBegin => Theme.Raised;
        public override Color MenuItemPressedGradientMiddle => Theme.Raised;
        public override Color MenuItemPressedGradientEnd => Theme.Raised;
        public override Color SeparatorDark => Theme.Rim;
        public override Color SeparatorLight => Theme.Night;
        public override Color StatusStripGradientBegin => Theme.Void;
        public override Color StatusStripGradientEnd => Theme.Void;
        public override Color ToolStripGradientBegin => Theme.Night;
        public override Color ToolStripGradientMiddle => Theme.Night;
        public override Color ToolStripGradientEnd => Theme.Night;
        public override Color ToolStripBorder => Theme.Rim;
        public override Color ButtonSelectedHighlight => Theme.Raised;
        public override Color ButtonSelectedGradientBegin => Theme.Raised;
        public override Color ButtonSelectedGradientMiddle => Theme.Raised;
        public override Color ButtonSelectedGradientEnd => Theme.Raised;
        public override Color ButtonPressedGradientBegin => Theme.Rim;
        public override Color ButtonPressedGradientMiddle => Theme.Rim;
        public override Color ButtonPressedGradientEnd => Theme.Rim;
        public override Color ButtonCheckedGradientBegin => Theme.Raised;
        public override Color ButtonCheckedGradientMiddle => Theme.Raised;
        public override Color ButtonCheckedGradientEnd => Theme.Raised;
        public override Color ButtonSelectedBorder => Theme.Rim;
        public override Color CheckBackground => Theme.Night;
        public override Color CheckSelectedBackground => Theme.Raised;
        public override Color CheckPressedBackground => Theme.Raised;
        public override Color GripDark => Theme.Rim;
        public override Color GripLight => Theme.Night;
        public override Color OverflowButtonGradientBegin => Theme.Night;
        public override Color OverflowButtonGradientMiddle => Theme.Night;
        public override Color OverflowButtonGradientEnd => Theme.Night;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(e.ToolStrip is StatusStrip ? Theme.Void : Theme.Night);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        var r = e.ToolStrip.ClientRectangle;
        using var rim = new Pen(Theme.Rim);
        switch (e.ToolStrip)
        {
            case ToolStripDropDown:
                g.DrawRectangle(rim, 0, 0, r.Width - 1, r.Height - 1);
                // the beam along the top edge (no red head here: red is kept for the slowdown mark)
                float h = Math.Max(2, e.ToolStrip.LogicalToDeviceUnits(2));
                var beam = new RectangleF(1, 0, r.Width - 2, h);
                using (var bb = Theme.BeamBrush(beam)) g.FillRectangle(bb, beam);
                break;
            case StatusStrip:
                g.DrawLine(rim, 0, 0, r.Width, 0);
                break;
            case MenuStrip:
                g.DrawLine(rim, 0, r.Height - 1, r.Width, r.Height - 1);
                break;
            default:
                g.DrawLine(rim, 0, r.Height - 1, r.Width, r.Height - 1);
                break;
        }
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(Theme.Night);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        if (!item.Selected && !item.Pressed) return;
        if (!item.Enabled && !item.Selected) return;
        var g = e.Graphics;
        var r = new Rectangle(Point.Empty, item.Size);
        using var fill = new SolidBrush(Theme.Raised);
        if (item.IsOnDropDown)
        {
            r.Inflate(-2, 0);
            g.FillRectangle(fill, r);
            if (item.Enabled)
            {
                using var cyan = new SolidBrush(Theme.Cyan);
                g.FillRectangle(cyan, r.Left, r.Top + 1, Math.Max(3, item.Owner?.LogicalToDeviceUnits(3) ?? 3), r.Height - 2);
            }
        }
        else
        {
            g.FillRectangle(fill, r);
            if (item.Pressed) // its drop-down is open: a cyan underline joins it to the beam on the drop-down's edge
            {
                using var cyan = new SolidBrush(Theme.Cyan);
                int h = Math.Max(2, item.Owner?.LogicalToDeviceUnits(2) ?? 2);
                g.FillRectangle(cyan, r.Left, r.Bottom - h, r.Width, h);
            }
        }
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        bool on = item is ToolStripButton { Checked: true };
        if (!item.Selected && !item.Pressed && !on) return;
        // a toggle that is on (or the view shown) has the controls' "on" fill, as toggle buttons do: a cyan outline is the focus's
        using var fill = new SolidBrush(item.Pressed ? Theme.Rim : on ? Theme.C(NesCore.Branding.ControlTokens.FillOn) : Theme.Raised);
        var r = new Rectangle(Point.Empty, item.Size);
        e.Graphics.FillRectangle(fill, r);
        if (on)
        {
            using var edge = new Pen(Theme.C(NesCore.Branding.ControlTokens.Edge));
            e.Graphics.DrawRectangle(edge, 0, 0, r.Width - 1, r.Height - 1);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var item = e.Item;
        // a menu item draws its text and its shortcut separately: the shortcut is the part that is not the item's text
        bool shortcut = item is ToolStripMenuItem && item.IsOnDropDown && e.Text != item.Text;
        if (shortcut)
        {
            e.TextFont = Theme.Font(FontRole.Mono, Math.Max(7f, (e.TextFont?.SizeInPoints ?? 9f) - 1.25f));
            e.TextColor = !item.Enabled ? Theme.Muted : item.Selected ? Theme.Cyan : Theme.Dim;
        }
        else if (!item.Enabled) e.TextColor = Theme.Muted; // readable (4.5:1), quieter than enabled text
        else if (item.Owner is StatusStrip) e.TextColor = Theme.MapText(item.ForeColor);
        else e.TextColor = item.ForeColor == SystemColors.GrayText ? Theme.Dim : Theme.Ink;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        // a cyan parallelogram (the slant of the beam head) instead of a tick
        var r = e.ImageRectangle;
        if (r.Width <= 0) return;
        var g = e.Graphics;
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = r.Width * 0.62f, h = r.Height * 0.62f;
        var box = new RectangleF(r.Left + (r.Width - w) / 2, r.Top + (r.Height - h) / 2, w, h);
        using var cyan = new SolidBrush(e.Item.Enabled ? Theme.Cyan : Theme.Muted);
        g.FillPolygon(cyan, Theme.Slanted(box, 0.35f));
        g.SmoothingMode = old;
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item is { Enabled: false } ? Theme.Muted : e.Item is { Selected: true } ? Theme.Cyan : Theme.Dim;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var r = new Rectangle(Point.Empty, e.Item.Size);
        using var rim = new Pen(Theme.Rim);
        if (e.Vertical) e.Graphics.DrawLine(rim, r.Width / 2, 4, r.Width / 2, r.Height - 4);
        else e.Graphics.DrawLine(rim, 8, r.Height / 2, r.Width - 8, r.Height / 2);
    }

    protected override void OnRenderToolStripStatusLabelBackground(ToolStripItemRenderEventArgs e)
    {
        base.OnRenderToolStripStatusLabelBackground(e);
        // status bar: a slanted rim mark before every field but the first (a HUD, not a table)
        if (e.Item is not ToolStripStatusLabel || e.ToolStrip is not StatusStrip s || s.Items.IndexOf(e.Item) <= 0) return;
        int first = -1;
        for (int i = 0; i < s.Items.Count && first < 0; i++) if (s.Items[i].Visible) first = i;
        if (s.Items.IndexOf(e.Item) == first) return;
        var g = e.Graphics;
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = e.Item.Height * 0.5f, w = Math.Max(2f, h * 0.18f);
        var box = new RectangleF(1, (e.Item.Height - h) / 2, w + h * 0.3f, h);
        using var rim = new SolidBrush(Theme.Muted);
        g.FillPolygon(rim, Theme.Slanted(box, 0.3f));
        g.SmoothingMode = old;
    }

    protected override void OnRenderStatusStripSizingGrip(ToolStripRenderEventArgs e) { }
}
