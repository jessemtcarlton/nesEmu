using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tok = NesCore.Branding.ControlTokens;

namespace NesEmu;

// The control tokens (NesCore.Branding.ControlTokens) applied to the standard WinForms controls: one fill, outline, focus ring and
// height for buttons, text boxes, drop-downs, up-downs and sliders; check boxes, radio buttons and sliders drawn in the theme's
// colours instead of Windows' blue; and AlignRows, which puts every label on the centre line of the control it names. Style
// (Theme.cs) calls the Attach methods here; Audit is the selftest's check that every standard control went through them.
static partial class Theme
{
    static readonly Color TokFill = C(Tok.Fill), TokFillDisabled = C(Tok.FillDisabled), TokEdge = C(Tok.Edge), TokEdgeFocus = C(Tok.EdgeFocus),
        TokEdgeDisabled = C(Tok.EdgeDisabled), TokText = C(Tok.Text), TokTextDisabled = C(Tok.TextDisabled), TokAccent = C(Tok.Accent), TokOnAccent = C(Tok.OnAccent);

    /// <summary>Standard controls <see cref="Walk"/> has themed (the selftest's <see cref="Audit"/> looks for any it has not).</summary>
    static readonly ConditionalWeakTable<Control, object> _themed = new();
    static readonly object Themed = new();

    /// <summary>Controls that got the theme's own drawing (outline, drop-down, box and tick, slider): the audit checks each kind
    /// that needs it has it, not only that its colours were set.</summary>
    static readonly ConditionalWeakTable<Control, object> _drawn = new();

    static void Drawn(Control c) => _drawn.AddOrUpdate(c, Themed);

    /// <summary>A standard WinForms control, or one of ours that only changes how its window is made (styled the same).</summary>
    /// <summary>See <see cref="HintPainter.HintFits"/>.</summary>
    internal static bool HintFits(TextBox tb) => HintPainter.HintFits(tb);

    static bool Standard(Control c) => c.GetType().Namespace == "System.Windows.Forms" || c is Controls.NoSideScrollTree;
    static readonly Dictionary<Font, int> _inputHeights = new();

    /// <summary>
    /// Height of a one-line input at a font: what a one-line text box with a single border is at that font (WinForms sizes it
    /// from the font and it can't be made taller without its text leaving the centre). Drop-downs, up-downs, sliders and the
    /// buttons in a row with them are made this height, so the row shares one height and one centre line.
    /// </summary>
    public static int InputHeight(Control c)
    {
        if (!_inputHeights.TryGetValue(c.Font, out int h))
        {
            using var tb = new TextBox { Font = c.Font, BorderStyle = BorderStyle.FixedSingle };
            _inputHeights[c.Font] = h = tb.PreferredHeight;
        }
        return h;
    }

    /// <summary>Height of a button of one line: the input height, at least <see cref="Tok.DesktopHeight"/> (96-DPI px) scaled.</summary>
    public static int ButtonHeight(Control c) => Math.Max(InputHeight(c), c.LogicalToDeviceUnits(Tok.DesktopHeight));

    // ------------------------------------------------------------------ buttons
    /// <summary>A button (or toggle button): outline Edge at rest, Cyan with the focus, Rim and the panel's fill when disabled.</summary>
    static void AttachButton(ButtonBase b)
    {
        Drawn(b);
        void Refresh()
        {
            bool on = b.Enabled;
            b.FlatAppearance.BorderColor = !on ? TokEdgeDisabled : b.Focused ? TokEdgeFocus : TokEdge;
            if (b.BackColor == TokFill || b.BackColor == TokFillDisabled) b.BackColor = on ? TokFill : TokFillDisabled;
        }
        b.GotFocus += (_, _) => Refresh();
        b.LostFocus += (_, _) => Refresh();
        b.EnabledChanged += (_, _) => Refresh();
        Refresh();
        // The text is drawn again here, centred on the button's middle like a drop-down's: Windows lays a flat button's text out
        // from the font's whole line (tall at the bundled font) and, when that is taller than the button, puts it at the top and
        // cuts its bottom off; and it draws a disabled button's text dark grey on the dark fill (about 1.5:1), here Muted (4.5:1).
        b.Paint += (_, e) =>
        {
            if (b.Image != null || b.Text.Length == 0 || _dropButtons.TryGetValue(b, out _)) return;
            int k = Math.Max(1, b.FlatAppearance.BorderSize);
            var inner = Rectangle.Inflate(b.ClientRectangle, -k, -k);
            using (var fill = new SolidBrush(ButtonFill(b))) e.Graphics.FillRectangle(fill, inner);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | (b.UseMnemonic ? TextFormatFlags.HidePrefix : TextFormatFlags.NoPrefix)
                | (b.TextAlign is ContentAlignment.TopLeft or ContentAlignment.MiddleLeft or ContentAlignment.BottomLeft ? TextFormatFlags.Left
                    : b.TextAlign is ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight ? TextFormatFlags.Right
                    : TextFormatFlags.HorizontalCenter);
            var color = !b.Enabled ? TokTextDisabled : b.ForeColor;
            TextRenderer.DrawText(e.Graphics, b.Text, b.Font, Rectangle.Inflate(inner, -b.LogicalToDeviceUnits(3), 0), color, flags);
        };
    }

    /// <summary>A themed button's fill now: disabled, pressed, under the mouse, on (a toggle) or normal.</summary>
    static Color ButtonFill(ButtonBase b)
    {
        if (!b.Enabled) return b.BackColor == TokFill ? TokFillDisabled : b.BackColor;
        bool over = b.ClientRectangle.Contains(b.PointToClient(Cursor.Position));
        var fa = b.FlatAppearance;
        if (over && b.Capture && (Control.MouseButtons & MouseButtons.Left) != 0 && !fa.MouseDownBackColor.IsEmpty) return fa.MouseDownBackColor;
        if (b is CheckBox { Checked: true } or RadioButton { Checked: true } && !fa.CheckedBackColor.IsEmpty) return fa.CheckedBackColor;
        if (over && !fa.MouseOverBackColor.IsEmpty) return fa.MouseOverBackColor;
        return b.BackColor;
    }

    /// <summary>Buttons drawn as drop-downs (<see cref="AttachDropButton"/>): they draw their own text.</summary>
    static readonly ConditionalWeakTable<Control, object> _dropButtons = new();

    /// <summary>
    /// Explicit Segoe UI fonts on inputs and buttons (left from before the theme's fonts) give a row two heights and two
    /// baselines: they take their container's font instead. Monospaced fonts (codes, addresses) are kept on purpose.
    /// </summary>
    static void UnifyFont(Control c)
    {
        if (c.Parent is not { } p || !c.Font.Name.StartsWith("Segoe UI", StringComparison.Ordinal) || c.Font.Equals(p.Font)) return;
        if (c is ButtonBase or ComboBox or UpDownBase or TextBox { Multiline: false }) c.Font = p.Font;
    }

    // ------------------------------------------------------------------ text boxes, lists, up-downs
    /// <summary>The one-pixel outline of a text box, text area or list: Windows draws it grey; drawn here in Edge (Cyan with the focus).</summary>
    sealed class EdgePainter : NativeWindow
    {
        const int WmNcPaint = 0x0085, WmPrint = 0x0317, PrfNonClient = 0x0002;
        readonly Control _c;
        EdgePainter(Control c) { _c = c; }

        public static void Attach(Control c)
        {
            Drawn(c);
            var p = new EdgePainter(c);
            if (c.IsHandleCreated) p.AssignHandle(c.Handle);
            c.HandleCreated += (_, _) => { if (p.Handle == IntPtr.Zero) p.AssignHandle(c.Handle); };
            c.HandleDestroyed += (_, _) => p.ReleaseHandle();
            void Frame() { if (c.IsHandleCreated) _ = RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero, 0x0400 | 0x0001); } // RDW_FRAME | RDW_INVALIDATE
            c.GotFocus += (_, _) => Frame();
            c.LostFocus += (_, _) => Frame();
            c.EnabledChanged += (_, _) => Frame();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WmNcPaint)
            {
                IntPtr dc = GetWindowDC(Handle);
                if (dc == IntPtr.Zero) return;
                try { using var g = Graphics.FromHdc(dc); Draw(g); }
                finally { _ = ReleaseDC(Handle, dc); }
            }
            else if (m.Msg == WmPrint && ((long)m.LParam & PrfNonClient) != 0)
            {
                using var g = Graphics.FromHdc(m.WParam);
                Draw(g);
            }
        }

        void Draw(Graphics g)
        {
            using var pen = new Pen(!_c.Enabled ? TokEdgeDisabled : _c.Focused ? TokEdgeFocus : TokEdge);
            g.DrawRectangle(pen, 0, 0, _c.Width - 1, _c.Height - 1);
        }
    }

    /// <summary>Text boxes whose hint (<see cref="TextBox.PlaceholderText"/>) <see cref="HintPainter"/> draws (the audit checks).</summary>
    static readonly ConditionalWeakTable<Control, object> _hinted = new();

    /// <summary>
    /// An empty text box's hint, in Dim (4.5:1 on the control fill), also while it has the focus. WinForms draws the hint
    /// itself only without the focus and in the system's grey text colour, which on the dark fill could not be seen; it is
    /// painted over here after every paint (and every print, so window shots show it), from the edit's own text edge.
    /// </summary>
    sealed class HintPainter : NativeWindow
    {
        const int WmPaint = 0x000F, WmPrintClient = 0x0318, EmGetRect = 0x00B2;
        readonly TextBox _tb;
        HintPainter(TextBox tb) { _tb = tb; }

        public static void Attach(TextBox tb)
        {
            _hinted.AddOrUpdate(tb, Themed);
            var p = new HintPainter(tb);
            if (tb.IsHandleCreated) p.AssignHandle(tb.Handle);
            tb.HandleCreated += (_, _) => { if (p.Handle == IntPtr.Zero) p.AssignHandle(tb.Handle); };
            tb.HandleDestroyed += (_, _) => p.ReleaseHandle();
            // the edit draws a typed letter straight away, not through a paint: the whole box is painted again, without the hint
            void Again(object? sender, EventArgs e) { if (tb.PlaceholderText.Length > 0) tb.Invalidate(); }
            tb.TextChanged += Again;
            tb.GotFocus += Again;
            tb.LostFocus += Again;
        }

        bool Shows => _tb.TextLength == 0 && _tb.PlaceholderText.Length > 0;

        /// <summary>Whether a one-line box's hint fits whole between its text edges (the selftest audit: a hint cut short with
        /// an ellipsis hides what to type).</summary>
        public static bool HintFits(TextBox tb)
        {
            if (tb.Multiline || !tb.IsHandleCreated || tb.PlaceholderText.Length == 0) return true;
            var r = new Rect();
            _ = SendMessage(tb.Handle, EmGetRect, IntPtr.Zero, ref r);
            int room = r.Right > r.Left ? r.Right - r.Left : tb.ClientSize.Width;
            return TextRenderer.MeasureText(tb.PlaceholderText, tb.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width <= room;
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WmPaint && Shows)
            {
                bool caret = HideCaret(Handle); // drawn over, then shown again where it was
                try { using var g = Graphics.FromHwnd(Handle); Draw(g); }
                finally { if (caret) ShowCaret(Handle); }
            }
            else if (m.Msg == WmPrintClient && Shows)
            {
                using var g = Graphics.FromHdc(m.WParam);
                Draw(g);
            }
        }

        void Draw(Graphics g)
        {
            var client = _tb.ClientRectangle;
            using (var fill = new SolidBrush(_tb.BackColor)) g.FillRectangle(fill, client);
            var r = new Rect();
            _ = SendMessage(Handle, EmGetRect, IntPtr.Zero, ref r);
            var text = Rectangle.FromLTRB(r.Left, r.Top, Math.Max(r.Left + 1, r.Right), Math.Max(r.Top + 1, _tb.Multiline ? client.Bottom : r.Bottom));
            if (text.Width <= 1) text = client;
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl
                | (_tb.Multiline ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis)
                | (_tb.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : _tb.TextAlign == HorizontalAlignment.Center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
            TextRenderer.DrawText(g, _tb.PlaceholderText, _tb.Font, text, _tb.Enabled ? Dim : Muted, flags);
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, ref Rect r);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HideCaret(IntPtr hwnd);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowCaret(IntPtr hwnd);

    /// <summary>An up-down: the Edge outline around it and its arrow buttons drawn on the control fill (Windows draws them light).</summary>
    static void AttachUpDown(UpDownBase ud)
    {
        Drawn(ud);
        ud.BorderStyle = BorderStyle.FixedSingle;
        // an up-down sizes itself a few pixels shorter than a text box at the same font: given the row's height once the form
        // has its DPI (on handle creation, after the form's scaling)
        ud.HandleCreated += (_, _) =>
        {
            int h = InputHeight(ud);
            if (ud.Height == h) return;
            ud.AutoSize = false;
            ud.Height = h;
            Realign(ud);
        };
        ud.Paint += (_, e) =>
        {
            using var pen = new Pen(!ud.Enabled ? TokEdgeDisabled : ud.ContainsFocus ? TokEdgeFocus : TokEdge);
            e.Graphics.DrawRectangle(pen, 0, 0, ud.Width - 1, ud.Height - 1);
        };
        ud.Enter += (_, _) => ud.Invalidate();
        ud.Leave += (_, _) => ud.Invalidate();
        foreach (Control child in ud.Controls)
        {
            if (child is TextBoxBase) continue;
            var buttons = child; // UpDownBase's arrow buttons (an internal control): painted over after Windows draws them
            buttons.Paint += (_, e) =>
            {
                var r = buttons.ClientRectangle;
                using (var b = new SolidBrush(ud.Enabled ? TokFill : TokFillDisabled)) e.Graphics.FillRectangle(b, r);
                using var edge = new Pen(TokEdge);
                e.Graphics.DrawLine(edge, r.Left, r.Top, r.Left, r.Bottom); // between the number and the arrows
                int mid = r.Height / 2;
                Chevron(e.Graphics, new Rectangle(r.Left + 1, r.Top, r.Width - 1, mid), true, ud.Enabled ? Dim : Muted, buttons);
                Chevron(e.Graphics, new Rectangle(r.Left + 1, r.Top + mid, r.Width - 1, r.Height - mid), false, ud.Enabled ? Dim : Muted, buttons);
            };
        }
    }

    /// <summary>
    /// A button that opens a choice, drawn like a drop-down: the control fill, the Edge outline (Cyan with the focus), its text
    /// from the drop-downs' text edge and their chevron at the right.
    /// </summary>
    internal static void AttachDropButton(Button b)
    {
        b.TextAlign = ContentAlignment.MiddleLeft;
        _dropButtons.AddOrUpdate(b, Themed);
        b.Paint += (_, e) =>
        {
            var r = b.ClientRectangle;
            using (var fill = new SolidBrush(b.Enabled ? TokFill : TokFillDisabled)) e.Graphics.FillRectangle(fill, r);
            int arrow = b.LogicalToDeviceUnits(18);
            var text = Rectangle.FromLTRB(r.Left + b.LogicalToDeviceUnits(Tok.DesktopPadX - 2), r.Top, r.Right - arrow, r.Bottom);
            TextRenderer.DrawText(e.Graphics, b.Text, b.Font, text, b.Enabled ? TokText : TokTextDisabled,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            Chevron(e.Graphics, Rectangle.FromLTRB(r.Right - arrow, r.Top, r.Right, r.Bottom), false, Dim, b);
            using var pen = new Pen(b.Focused ? TokEdgeFocus : b.Enabled ? TokEdge : TokEdgeDisabled);
            e.Graphics.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
        };
    }

    /// <summary>The width a drop-down button needs for its text and chevron.</summary>
    internal static int DropButtonWidth(Button b, string text) =>
        TextRenderer.MeasureText(text, b.Font).Width + b.LogicalToDeviceUnits(Tok.DesktopPadX - 2 + 18 + 4);

    /// <summary>A small chevron centred in a rectangle, pointing up or down.</summary>
    static void Chevron(Graphics g, Rectangle r, bool up, Color color, Control dpiOf)
    {
        float w = dpiOf.LogicalToDeviceUnits(4), h = w / 2f + 0.5f;
        float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
        var old = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new Pen(color, Math.Max(1.2f, dpiOf.LogicalToDeviceUnits(1) * 1.3f));
        if (up) g.DrawLines(pen, new[] { new PointF(cx - w, cy + h / 2), new PointF(cx, cy - h / 2), new PointF(cx + w, cy + h / 2) });
        else g.DrawLines(pen, new[] { new PointF(cx - w, cy - h / 2), new PointF(cx, cy + h / 2), new PointF(cx + w, cy - h / 2) });
        g.SmoothingMode = old;
    }

    // ------------------------------------------------------------------ drop-downs
    /// <summary>
    /// A drop-down: the control fill, the Edge outline (Cyan with the focus or open), the item's text and a chevron, so it looks
    /// like the text boxes next to it; lists that only offer choices are owner-drawn at the text box's height and their open list
    /// uses the theme's selection colours.
    /// </summary>
    static void AttachCombo(ComboBox cb)
    {
        Drawn(cb);
        if (cb.DropDownStyle == ComboBoxStyle.DropDownList && cb.DrawMode == DrawMode.Normal)
        {
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            cb.DrawItem += DrawComboItem;
            bool fitting = false;
            void Fit()
            {
                // a new item height recreates the control's window (HandleCreated again): once, not in a loop
                if (fitting || !cb.IsHandleCreated || cb.IsDisposed) return;
                int d = InputHeight(cb) - cb.Height;
                if (d == 0) return;
                fitting = true;
                try { cb.ItemHeight = Math.Max(8, cb.ItemHeight + d); }
                finally { fitting = false; }
                Realign(cb);
            }
            cb.HandleCreated += (_, _) => Fit();
            cb.FontChanged += (_, _) => Fit();
            cb.DpiChangedAfterParent += (_, _) => { if (cb.IsHandleCreated) cb.BeginInvoke(Fit); };
            Fit();
        }
        ComboPainter.Attach(cb);
        cb.GotFocus += (_, _) => cb.Invalidate();
        cb.LostFocus += (_, _) => cb.Invalidate();
        cb.DropDown += (_, _) => cb.Invalidate();
        cb.DropDownClosed += (_, _) => cb.Invalidate();
    }

    static void DrawComboItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox cb) return;
        bool field = (e.State & DrawItemState.ComboBoxEdit) != 0, sel = !field && (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(sel ? Selection : cb.Enabled ? TokFill : TokFillDisabled)) e.Graphics.FillRectangle(b, e.Bounds);
        if (e.Index < 0 || e.Index >= cb.Items.Count) return;
        var r = Rectangle.FromLTRB(e.Bounds.Left + cb.LogicalToDeviceUnits(field ? Tok.DesktopPadX - 2 : 4), e.Bounds.Top, e.Bounds.Right - 2, e.Bounds.Bottom);
        TextRenderer.DrawText(e.Graphics, cb.GetItemText(cb.Items[e.Index]), e.Font ?? cb.Font, r, cb.Enabled ? TokText : TokTextDisabled,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    sealed class ComboPainter : NativeWindow
    {
        const int WmPaint = 0x000F, WmPrint = 0x0317, WmPrintClient = 0x0318;
        readonly ComboBox _cb;
        ComboPainter(ComboBox cb) { _cb = cb; }

        public static void Attach(ComboBox cb)
        {
            var p = new ComboPainter(cb);
            if (cb.IsHandleCreated) p.AssignHandle(cb.Handle);
            cb.HandleCreated += (_, _) => { if (p.Handle == IntPtr.Zero) p.AssignHandle(cb.Handle); };
            cb.HandleDestroyed += (_, _) => p.ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            bool list = _cb.DropDownStyle == ComboBoxStyle.DropDownList;
            if (list && m.Msg == WmPaint)
            {
                // the whole control is drawn here: Windows' own drawing (light frame, grey button) would show between paints
                var ps = new PaintStruct();
                IntPtr hdc = BeginPaint(Handle, ref ps);
                try { using var g = Graphics.FromHdc(hdc); Draw(g, true); }
                finally { EndPaint(Handle, ref ps); }
                m.Result = IntPtr.Zero;
                return;
            }
            if (list && m.Msg is WmPrint or WmPrintClient)
            {
                using var g = Graphics.FromHdc(m.WParam);
                Draw(g, true);
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (!list && m.Msg is WmPaint or WmPrint or WmPrintClient && _cb.DropDownStyle == ComboBoxStyle.DropDown)
            {
                using var g = m.Msg == WmPaint ? _cb.CreateGraphics() : Graphics.FromHdc(m.WParam);
                Draw(g, false);
            }
        }

        void Draw(Graphics g, bool whole)
        {
            var r = new Rectangle(0, 0, _cb.Width, _cb.Height);
            bool on = _cb.Enabled, focus = _cb.Focused || _cb.DroppedDown;
            var fill = on ? TokFill : TokFillDisabled;
            int btn = _cb.LogicalToDeviceUnits(18);
            using var fb = new SolidBrush(fill);
            if (whole)
            {
                g.FillRectangle(fb, r);
                string text = (_cb.SelectedIndex >= 0 ? _cb.GetItemText(_cb.SelectedItem) : _cb.Text) ?? "";
                var tr = Rectangle.FromLTRB(_cb.LogicalToDeviceUnits(Tok.DesktopPadX), 0, r.Right - btn, r.Bottom);
                TextRenderer.DrawText(g, text, _cb.Font, tr, on ? TokText : TokTextDisabled,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            else
            {
                // an editable drop-down: its edit box draws itself; the frame around it and the button are painted over
                int k = Math.Max(2, _cb.LogicalToDeviceUnits(2));
                g.FillRectangle(fb, 0, 0, r.Width, k);
                g.FillRectangle(fb, 0, r.Height - k, r.Width, k);
                g.FillRectangle(fb, 0, 0, k, r.Height);
                g.FillRectangle(fb, r.Right - btn, 0, btn, r.Height);
            }
            Chevron(g, new Rectangle(r.Right - btn, 0, btn, r.Height), false, on ? (focus ? Ink : Dim) : Muted, _cb);
            using var pen = new Pen(!on ? TokEdgeDisabled : focus ? TokEdgeFocus : TokEdge);
            g.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
        }
    }

    // ------------------------------------------------------------------ check boxes and radio buttons
    /// <summary>
    /// The mark of a check box or radio button in the theme: an Edge-outlined box on the control fill, Cyan with a Void tick when
    /// checked (Windows draws a white box and a blue tick). Drawn over Windows' mark after it paints.
    /// </summary>
    /// <summary>A check box mark as <see cref="AttachCheck"/> draws it (for rows of lists with check boxes).</summary>
    internal static void DrawCheckMark(Graphics g, Rectangle r, bool on, bool enabled)
    {
        int s = r.Width;
        var box = new Rectangle(r.X, r.Y, s - 1, s - 1);
        using (var fill = new SolidBrush(!enabled ? TokFillDisabled : on ? TokAccent : TokFill)) g.FillRectangle(fill, box);
        using (var pen = new Pen(!enabled ? TokEdgeDisabled : on ? TokAccent : TokEdge)) g.DrawRectangle(pen, box);
        if (!on) return;
        var old = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var tick = new Pen(enabled ? TokOnAccent : Muted, Math.Max(1.5f, s / 7f));
        g.DrawLines(tick, new[] { new PointF(box.Left + s * 0.22f, box.Top + s * 0.52f), new PointF(box.Left + s * 0.42f, box.Top + s * 0.72f), new PointF(box.Left + s * 0.78f, box.Top + s * 0.28f) });
        g.SmoothingMode = old;
    }

    static readonly ConditionalWeakTable<DataGridView, object> _gridCells = new();

    /// <summary>
    /// A grid's check box and drop-down cells in the theme: Windows draws them as white boxes and a white drop-down button
    /// whatever the cell colours. A check box cell gets the theme's mark (<see cref="DrawCheckMark"/>); a drop-down cell its
    /// value in the cell's colours and a chevron at its right, like the drop-downs (the list itself opens on a click as before).
    /// </summary>
    internal static void AttachGridCells(DataGridView g)
    {
        if (_gridCells.TryGetValue(g, out _)) return;
        _gridCells.Add(g, Themed);
        g.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics is not { } gr) return;
            var cell = g[e.ColumnIndex, e.RowIndex];
            if (cell is not (DataGridViewCheckBoxCell or DataGridViewComboBoxCell) || g.IsCurrentCellInEditMode && g.CurrentCell == cell && cell is DataGridViewComboBoxCell) return;
            bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
            e.PaintBackground(e.ClipBounds, selected);
            e.Paint(e.ClipBounds, DataGridViewPaintParts.Border);
            var r = e.CellBounds;
            var style = e.CellStyle!;
            if (cell is DataGridViewCheckBoxCell)
            {
                int s = g.LogicalToDeviceUnits(Tok.DesktopMark);
                bool on = e.FormattedValue is true || e.FormattedValue is CheckState.Checked;
                DrawCheckMark(gr, new Rectangle(r.Left + (r.Width - s) / 2, r.Top + (r.Height - s) / 2, s, s), on, g.Enabled && !cell.ReadOnly);
            }
            else
            {
                int arrow = g.LogicalToDeviceUnits(18);
                var text = Rectangle.FromLTRB(r.Left + style.Padding.Left + 2, r.Top, r.Right - arrow, r.Bottom - 1);
                TextRenderer.DrawText(gr, e.FormattedValue?.ToString() ?? "", style.Font ?? g.Font, text, selected ? style.SelectionForeColor : style.ForeColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                Chevron(gr, Rectangle.FromLTRB(r.Right - arrow, r.Top, r.Right, r.Bottom - 1), false, cell.ReadOnly ? Muted : Dim, g);
            }
            e.Handled = true;
        };
    }

    static void AttachCheck(ButtonBase c)
    {
        Drawn(c);
        c.Paint += (_, e) =>
        {
            var align = c is CheckBox cb ? cb.CheckAlign : ((RadioButton)c).CheckAlign;
            if (align is not (ContentAlignment.MiddleLeft or ContentAlignment.TopLeft)) return;
            int s = c.LogicalToDeviceUnits(Tok.DesktopMark);
            int y = align == ContentAlignment.TopLeft ? Math.Max(0, (TextRenderer.MeasureText("Ag", c.Font).Height - s) / 2 + 1) : (c.ClientSize.Height - s) / 2;
            int x = c.Padding.Left;
            var g = e.Graphics;
            var back = Ancestral(c);
            using (var b = new SolidBrush(back)) g.FillRectangle(b, x, y - 1, s + 2, s + 2);
            bool on = c is CheckBox ck ? ck.CheckState != CheckState.Unchecked : ((RadioButton)c).Checked;
            var box = new Rectangle(x, y, s - 1, s - 1);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var edge = !c.Enabled ? TokEdgeDisabled : on ? TokAccent : c.Focused ? TokEdgeFocus : TokEdge;
            using var fill = new SolidBrush(!c.Enabled ? TokFillDisabled : on ? TokAccent : TokFill);
            using var pen = new Pen(edge);
            if (c is RadioButton)
            {
                using (var rb = new SolidBrush(c.Enabled ? TokFill : TokFillDisabled)) g.FillEllipse(rb, box);
                g.DrawEllipse(pen, box);
                if (on)
                {
                    int inset = Math.Max(3, s / 4);
                    using var dot = new SolidBrush(c.Enabled ? TokAccent : Muted);
                    g.FillEllipse(dot, box.Left + inset, box.Top + inset, box.Width - 2 * inset + 1, box.Height - 2 * inset + 1);
                }
            }
            else
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                g.FillRectangle(fill, box);
                g.DrawRectangle(pen, box);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                if (on)
                {
                    using var tick = new Pen(c.Enabled ? TokOnAccent : Muted, Math.Max(1.5f, s / 7f));
                    if (((CheckBox)c).CheckState == CheckState.Indeterminate) g.DrawLine(tick, box.Left + s / 4f, box.Top + s / 2f, box.Right - s / 4f, box.Top + s / 2f);
                    else g.DrawLines(tick, new[] { new PointF(box.Left + s * 0.22f, box.Top + s * 0.52f), new PointF(box.Left + s * 0.42f, box.Top + s * 0.72f), new PointF(box.Left + s * 0.78f, box.Top + s * 0.28f) });
                }
            }
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        };
        c.GotFocus += (_, _) => c.Invalidate();
        c.LostFocus += (_, _) => c.Invalidate();
    }

    /// <summary>The colour a control with a transparent background shows: the nearest ancestor's background.</summary>
    static Color Ancestral(Control c)
    {
        for (var p = c; p != null; p = p.Parent)
            if (p.BackColor.A == 255) return p.BackColor;
        return Night;
    }

    // ------------------------------------------------------------------ sliders
    /// <summary>
    /// A slider in the theme: one row high like the other controls, no tick marks (a value label beside it says where it is), the
    /// track Edge with its filled part Cyan, the thumb Cyan with the theme's cut corners and an Ink ring with the focus. Drawn
    /// through the track bar's custom draw (NM_CUSTOMDRAW, reflected to the control by WinForms).
    /// </summary>
    static void AttachTrackBar(TrackBar tb)
    {
        Drawn(tb);
        if (tb.Orientation == Orientation.Horizontal)
        {
            tb.AutoSize = false;
            tb.TickStyle = TickStyle.None; // before the window exists: a new tick style recreates it
        }
        void Fit()
        {
            if (tb.IsDisposed || tb.Orientation != Orientation.Horizontal) return;
            int h = InputHeight(tb);
            if (tb.Height == h) return;
            tb.Height = h;
            Realign(tb);
        }
        // on handle creation: the form has been scaled for its DPI by then (sizes set earlier would be scaled a second time)
        tb.HandleCreated += (_, _) => { Fit(); HideFocusRect(tb); };
        if (tb.IsHandleCreated) { Fit(); HideFocusRect(tb); }
        TrackPainter.Attach(tb);
        // the dotted focus rectangle comes back when the keyboard moves the focus (WM_UPDATEUISTATE): hidden again each time
        tb.GotFocus += (_, _) => { HideFocusRect(tb); tb.Invalidate(); };
        tb.KeyUp += (_, _) => HideFocusRect(tb);
        tb.LostFocus += (_, _) => tb.Invalidate();
    }

    /// <summary>No dotted focus rectangle around a slider: its thumb's Ink ring shows the focus (WM_CHANGEUISTATE, UISF_HIDEFOCUS).</summary>
    static void HideFocusRect(Control c) { _ = SendMessage(c.Handle, 0x0127, (IntPtr)(1 | (1 << 16)), IntPtr.Zero); }

    sealed class TrackPainter : NativeWindow
    {
        const int WmReflectNotify = 0x2000 + 0x004E, NmCustomDraw = -12;
        const int CddsPrePaint = 0x1, CddsItemPrePaint = 0x10001, CdrfDoDefault = 0, CdrfSkipDefault = 0x4, CdrfNotifyItemDraw = 0x20;
        const int TbcdTics = 1, TbcdThumb = 2, TbcdChannel = 3, TbmGetThumbRect = 0x0419;
        readonly TrackBar _tb;
        TrackPainter(TrackBar tb) { _tb = tb; }

        public static void Attach(TrackBar tb)
        {
            var p = new TrackPainter(tb);
            if (tb.IsHandleCreated) p.AssignHandle(tb.Handle);
            tb.HandleCreated += (_, _) => { if (p.Handle == IntPtr.Zero) p.AssignHandle(tb.Handle); };
            tb.HandleDestroyed += (_, _) => p.ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmReflectNotify && Marshal.PtrToStructure<NmHdr>(m.LParam).Code == NmCustomDraw)
            {
                var cd = Marshal.PtrToStructure<NmCustomDrawInfo>(m.LParam);
                if (cd.DrawStage == CddsPrePaint) { m.Result = CdrfNotifyItemDraw; return; }
                if (cd.DrawStage == CddsItemPrePaint)
                {
                    int item = (int)cd.ItemSpec;
                    if (item == TbcdTics) { m.Result = CdrfSkipDefault; return; }
                    if (item is TbcdChannel or TbcdThumb)
                    {
                        using var g = Graphics.FromHdc(cd.Hdc);
                        var rc = Rectangle.FromLTRB(cd.Rc.Left, cd.Rc.Top, cd.Rc.Right, cd.Rc.Bottom);
                        if (item == TbcdChannel) DrawChannel(g, rc); else DrawThumb(g, rc);
                        m.Result = CdrfSkipDefault;
                        return;
                    }
                }
                m.Result = CdrfDoDefault;
                return;
            }
            base.WndProc(ref m);
        }

        Rectangle Thumb()
        {
            var r = new Rect();
            _ = SendMessageRect(Handle, TbmGetThumbRect, IntPtr.Zero, ref r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }

        void DrawChannel(Graphics g, Rectangle rc)
        {
            var thumb = Thumb();
            bool horiz = _tb.Orientation == Orientation.Horizontal;
            int t = Math.Max(2, _tb.LogicalToDeviceUnits(Tok.DesktopTrack));
            using var rest = new SolidBrush(_tb.Enabled ? TokEdge : TokEdgeDisabled);
            using var done = new SolidBrush(_tb.Enabled ? TokAccent : Muted);
            if (horiz)
            {
                int cy = thumb.Height > 0 ? thumb.Top + thumb.Height / 2 : rc.Top + rc.Height / 2;
                int x0 = rc.Left, x1 = rc.Right, xm = Math.Clamp(thumb.Left + thumb.Width / 2, x0, x1);
                g.FillRectangle(done, x0, cy - t / 2, xm - x0, t);
                g.FillRectangle(rest, xm, cy - t / 2, x1 - xm, t);
            }
            else
            {
                int cx = thumb.Width > 0 ? thumb.Left + thumb.Width / 2 : rc.Left + rc.Width / 2;
                int y0 = rc.Top, y1 = rc.Bottom, ym = Math.Clamp(thumb.Top + thumb.Height / 2, y0, y1);
                g.FillRectangle(rest, cx - t / 2, y0, t, ym - y0);
                g.FillRectangle(done, cx - t / 2, ym, t, y1 - ym);
            }
        }

        void DrawThumb(Graphics g, Rectangle rc)
        {
            bool horiz = _tb.Orientation == Orientation.Horizontal;
            int w = _tb.LogicalToDeviceUnits(horiz ? Tok.DesktopThumbW : Tok.DesktopThumbH), h = _tb.LogicalToDeviceUnits(horiz ? Tok.DesktopThumbH : Tok.DesktopThumbW);
            w = Math.Min(w, rc.Width); h = Math.Min(h, Math.Max(rc.Height, _tb.Height - 2));
            var r = new RectangleF(rc.Left + (rc.Width - w) / 2f, rc.Top + (rc.Height - h) / 2f, w, h);
            if (horiz) r.Y = Math.Max(0, Math.Min(_tb.Height - h, (_tb.Height - h) / 2f));
            using (var back = new SolidBrush(Ancestral(_tb))) g.FillRectangle(back, rc);
            DrawChannel(g, rc); // the thumb's rectangle covers part of the track: draw the track again under it
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = CutRect(r, Math.Min(w, h) / 3f);
            using (var fill = new SolidBrush(_tb.Enabled ? TokAccent : Muted)) g.FillPath(fill, path);
            if (_tb.Focused)
            {
                using var ring = new Pen(Ink, Math.Max(1f, _tb.LogicalToDeviceUnits(Tok.FocusBorder) / 2f + 0.5f));
                g.DrawPath(ring, path);
            }
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NmHdr { public IntPtr HwndFrom; public UIntPtr IdFrom; public int Code; }

    [StructLayout(LayoutKind.Sequential)]
    struct NmCustomDrawInfo
    {
        public NmHdr Hdr;
        public int DrawStage;
        public IntPtr Hdc;
        public Rect Rc;
        public UIntPtr ItemSpec;
        public uint ItemState;
        public IntPtr ItemLParam;
    }

    // ------------------------------------------------------------------ alignment
    /// <summary>
    /// Puts every label on the centre line of the control it names, and gives the one-line controls of a row one height: labels
    /// beside a text box, drop-down, up-down, slider or button (same parent, overlapping rows) are centred on it; in a table, labels
    /// and one-line controls are centred in their cell; in a one-line flow, every control is centred on the row's tallest. Runs when
    /// a themed form loads and after its DPI changes (control heights follow the DPI's font, so the centres move).
    /// </summary>
    public static void AlignRows(Control root)
    {
        if (root is ToolStrip or UpDownBase or ComboBox or DataGridView or PropertyGrid or ListView or TreeView) return;
        root.SuspendLayout();
        foreach (Control c in root.Controls)
        {
            if (c is Button b) FitButton(b);
            if (c.HasChildren) AlignRows(c);
        }
        switch (root)
        {
            case TableLayoutPanel t: AlignTable(t); break;
            case FlowLayoutPanel { WrapContents: false, FlowDirection: FlowDirection.LeftToRight or FlowDirection.RightToLeft } f: AlignFlow(f); break;
            // a wrapping flow that holds one line (every control on the same top) is a row too
            case FlowLayoutPanel { FlowDirection: FlowDirection.LeftToRight or FlowDirection.RightToLeft } f when OneLine(f): AlignFlow(f); break;
            case FlowLayoutPanel: break;
            default: AlignAbsolute(root); break;
        }
        root.ResumeLayout(true);
    }

    /// <summary>
    /// A button with one line of text is one row high (<see cref="InputHeight"/>), like the text boxes and drop-downs: the forms
    /// gave them 23 to 28 px at 96 DPI, and forms scaled by their font made them taller still. It keeps its centre. Buttons with
    /// a picture, more than one line, docked or auto-sized ones keep their size.
    /// </summary>
    static void FitButton(Button b)
    {
        if (b.Image != null || b.Dock != DockStyle.None || b.AutoSize || (b.Text ?? "").Contains('\n')) return;
        int h = Math.Max(ButtonHeight(b), GlyphFit(b));
        if (b.Height <= h || b.Height > h * 2 + h / 3) return;
        int textW = TextRenderer.MeasureText(b.Text, b.Font).Width + b.LogicalToDeviceUnits(2 * Tok.DesktopPadX);
        if (textW > b.Width) return; // its text wraps onto a second line: it needs the height
        b.SetBounds(b.Left, b.Top + (b.Height - h) / 2, b.Width, h);
    }

    static int Border(ButtonBase b) => b.FlatStyle == FlatStyle.Flat ? Math.Max(1, b.FlatAppearance.BorderSize) : 2;

    /// <summary>A button that can take a row's height: one line of text, no picture, not docked.</summary>
    static bool IsRowButton(Control c) => c is Button { Image: null, Dock: DockStyle.None } b && b.Text is { Length: > 0 } t && !t.Contains('\n')
        && (b.AutoSize || TextRenderer.MeasureText(t, b.Font).Width <= b.Width); // its text on one line (not wrapped onto two)

    /// <summary>
    /// The height of a button in a row with an input: the input's, or more when the text needs it (never cut). An auto-sized
    /// button stops sizing itself, so the row keeps one height.
    /// </summary>
    static int RowButtonHeight(Button b, Control input) => Math.Max(input.Height, GlyphFit(b));

    /// <summary>The least height that shows a line of a themed button's text whole (it is drawn centred, AttachButton): the font's
    /// em and the borders, with a pixel of air.</summary>
    internal static int GlyphFit(ButtonBase b) => (int)Math.Ceiling(b.Font.SizeInPoints * b.DeviceDpi / 72f) + 2 * Border(b) + b.LogicalToDeviceUnits(2);

    static void FitRowButton(Button b, Control input)
    {
        int h = RowButtonHeight(b, input);
        StopSizing(b);
        int top = input.Top + (input.Height - h) / 2; // on the input's centre line
        if (b.Height != h || b.Top != top) b.SetBounds(b.Left, top, b.Width, h);
    }

    /// <summary>A button taking a row's height: no longer auto-sized, and without the 23 px least height DpiUi gives auto-sized
    /// buttons (taller than a text box at the bundled font).</summary>
    static void StopSizing(Button b)
    {
        if (b.AutoSize) { int w = b.Width; b.AutoSize = false; b.Width = w; }
        if (b.MinimumSize.Height > 0) b.MinimumSize = new Size(b.MinimumSize.Width, 0);
    }

    static bool IsInput(Control c) => c is TextBox { Multiline: false } or ComboBox or UpDownBase;

    /// <summary>
    /// A control changed its height after its form was aligned (its window is made only when its tab page first shows):
    /// aligns its row again, once per container, after the current message.
    /// </summary>
    static void Realign(Control c)
    {
        if (c.Parent is not { } p || !p.IsHandleCreated || !_realign.TryAdd(p, p)) return;
        p.BeginInvoke(() => { _realign.Remove(p); if (!p.IsDisposed) AlignRows(p); });
    }

    // weak: a container closed before its queued alignment ran (the message is dropped with its window) is not kept alive here
    static readonly ConditionalWeakTable<Control, object> _realign = new();

    /// <summary>The height of a line of a control's text: the font's whole line, tall at the bundled font.</summary>
    static int LineHeight(Control l) => TextRenderer.MeasureText("Ag", l.Font).Height;

    /// <summary>
    /// The centre of a label's text line (what the audit compares with the field's centre). A label draws its line at its top
    /// when it is top-aligned, and also when the line is taller than the label (Windows then puts it at the top, not centred);
    /// otherwise centred. A check box centres its text itself.
    /// </summary>
    static int LineCentre(Control c)
    {
        if (c is not Label l) return c.Top + c.Height / 2;
        int line = LineHeight(l), inner = l.Height - l.Padding.Vertical;
        bool top = l.AutoSize || line > inner || l.TextAlign is ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight;
        return top ? l.Top + l.Padding.Top + line / 2 : l.Top + l.Padding.Top + inner / 2;
    }

    /// <summary>A fixed-size label on a field's line: at least a text line high (so its text is centred, not put at the top),
    /// centred on the field, its text centred in it.</summary>
    static void CentreFixedLabel(Label l, Control f)
    {
        int h = Math.Max(f.Height, LineHeight(l) + l.Padding.Vertical);
        l.SetBounds(l.Left, f.Top + (f.Height - h) / 2, l.Width, h);
        l.TextAlign = l.TextAlign switch
        {
            ContentAlignment.TopRight or ContentAlignment.BottomRight or ContentAlignment.MiddleRight => ContentAlignment.MiddleRight,
            ContentAlignment.TopCenter or ContentAlignment.BottomCenter or ContentAlignment.MiddleCenter => ContentAlignment.MiddleCenter,
            _ => ContentAlignment.MiddleLeft,
        };
    }

    /// <summary>A one-line control a label can name.</summary>
    static bool IsField(Control c) => c is ComboBox or UpDownBase or TrackBar or TextBox { Multiline: false } or Button
        || c is CheckBox { Appearance: Appearance.Button } || c is RadioButton { Appearance: Appearance.Button };

    /// <summary>A label (or check box) of one line, which can be centred on a control.</summary>
    static bool IsLineLabel(Control c) => (c is Label || c is CheckBox { Appearance: Appearance.Normal } || c is RadioButton { Appearance: Appearance.Normal })
        && !(c.Text ?? "").Contains('\n') && c.Height <= c.Font.Height * 2 + c.LogicalToDeviceUnits(4);

    /// <summary>The field in the same row as a label (the label's centre line within the field's height), nearest to it across:
    /// the one it names. A column heading above a row only touches it, so it is left where it is.</summary>
    static Control? FieldFor(Control label, IEnumerable<Control> fields)
    {
        Control? best = null;
        int bestGap = label.LogicalToDeviceUnits(240), mid = label.Top + label.Height / 2;
        foreach (var f in fields)
        {
            if (f == label || mid < f.Top || mid >= f.Bottom) continue;
            int gap = f.Left >= label.Left ? f.Left - label.Right : label.Left - f.Right;
            if (gap < -label.LogicalToDeviceUnits(2) || gap >= bestGap) continue;
            best = f; bestGap = gap;
        }
        return best;
    }

    static void AlignAbsolute(Control parent)
    {
        var kids = parent.Controls.Cast<Control>().Where(c => c.Dock == DockStyle.None).ToList();
        var fields = kids.Where(IsField).ToList();
        if (fields.Count == 0) return;
        // a button beside a text box or drop-down sits on its centre line and takes its height (more if its text needs it)
        foreach (var b in fields.OfType<Button>().Where(IsRowButton).ToList())
        {
            int mid = b.Top + b.Height / 2;
            if (fields.FirstOrDefault(f => IsInput(f) && mid >= f.Top && mid < f.Bottom) is { } input) FitRowButton(b, input);
        }
        foreach (var l in kids.Where(IsLineLabel).ToList())
        {
            if (FieldFor(l, fields) is not { } f) continue;
            if (l is Label { AutoSize: false } fixedLabel) CentreFixedLabel(fixedLabel, f);
            else l.Top = f.Top + (f.Height - LineHeight(l)) / 2 - (l is Label ? l.Padding.Top : 0) + (l is Label ? 0 : (LineHeight(l) - l.Height) / 2); // its line on the field's
        }
    }

    static void AlignTable(TableLayoutPanel t)
    {
        foreach (Control c in t.Controls)
        {
            if (c.Dock != DockStyle.None || (c.Anchor & (AnchorStyles.Top | AnchorStyles.Bottom)) == (AnchorStyles.Top | AnchorStyles.Bottom)) continue;
            if (!IsField(c) && !IsLineLabel(c)) continue;
            var across = c.Anchor & (AnchorStyles.Left | AnchorStyles.Right);
            c.Anchor = across != 0 ? across : AnchorStyles.Left; // no top / bottom anchor: centred in the row
            if (c is Label)
            {
                int v = c.LogicalToDeviceUnits(3);
                c.Margin = new Padding(c.Margin.Left, v, Math.Max(c.Margin.Right, c.LogicalToDeviceUnits(Tok.DesktopGap)), v);
            }
        }
        // a one-line label beside a field takes the field's height and margins, its text centred: an auto-sized label is as
        // high as the font's whole line (taller than the drop-down at the bundled font) with its text at the top, so centring
        // the label's box alone left its text below the field's
        var kids = t.Controls.Cast<Control>().ToList();
        foreach (var l in kids.OfType<Label>().Where(IsLineLabel))
        {
            if (l.Dock != DockStyle.None || l.Text.Contains('\n')) continue;
            var pos = t.GetPositionFromControl(l);
            // the row's input if it has one (the buttons beside it follow it), else its other one-line control
            var inRow = kids.Where(k => k != l && IsField(k) && t.GetRowSpan(k) == 1 && t.GetPositionFromControl(k).Row == pos.Row).ToList();
            if ((inRow.FirstOrDefault(IsInput) ?? inRow.FirstOrDefault()) is not { } f) continue;
            int w = l.PreferredWidth, h = Math.Max(f.Height, LineHeight(l) + l.Padding.Vertical);
            l.AutoSize = false;
            l.Size = new Size(w, h);
            int up = (h - f.Height) / 2; // a label taller than its field starts that much higher
            if (up > f.Margin.Top) f.Margin = new Padding(f.Margin.Left, up, f.Margin.Right, f.Margin.Bottom);
            l.Margin = new Padding(l.Margin.Left, f.Margin.Top - up, l.Margin.Right, f.Margin.Bottom);
            l.TextAlign = l.TextAlign is ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight
                ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            // both at the top of the row: a drop-down asks the table for more height than it draws (its own measure of the font),
            // so the table would centre the label in the taller cell and leave the drop-down at its top
            l.Anchor = (l.Anchor & (AnchorStyles.Left | AnchorStyles.Right)) | AnchorStyles.Top;
            f.Anchor = (f.Anchor & (AnchorStyles.Left | AnchorStyles.Right)) | AnchorStyles.Top;
        }
        // a button in a row with an input: the input's height, placed in its cell the way the input is
        foreach (var b in kids.OfType<Button>().Where(IsRowButton))
        {
            var pos = t.GetPositionFromControl(b);
            if (pos.Row < 0 || t.GetRowSpan(b) != 1) continue;
            if (kids.FirstOrDefault(k => IsInput(k) && t.GetRowSpan(k) == 1 && t.GetPositionFromControl(k).Row == pos.Row) is not { } input) continue;
            int h = RowButtonHeight(b, input);
            StopSizing(b);
            if (b.Height != h) b.Height = h;
            b.Anchor = (b.Anchor & (AnchorStyles.Left | AnchorStyles.Right)) | (input.Anchor & (AnchorStyles.Top | AnchorStyles.Bottom));
            if ((b.Anchor & (AnchorStyles.Top | AnchorStyles.Bottom)) == (AnchorStyles.Top | AnchorStyles.Bottom)) b.Anchor &= ~AnchorStyles.Bottom;
            b.Margin = new Padding(b.Margin.Left, input.Margin.Top + (input.Height - h) / 2, b.Margin.Right, input.Margin.Bottom);
        }
    }

    static bool OneLine(FlowLayoutPanel f) => f.Controls.Count > 1;

    /// <summary>The lines of a flow (controls whose rows overlap), in order; one line before the flow is laid out.</summary>
    static List<List<Control>> FlowLines(FlowLayoutPanel f)
    {
        var kids = f.Controls.Cast<Control>().Where(c => c.Visible || !f.IsHandleCreated).ToList();
        var lines = new List<List<Control>>();
        if (!f.IsHandleCreated || !f.WrapContents) { lines.Add(kids); return lines; }
        foreach (var k in kids)
        {
            var line = lines.FirstOrDefault(l => l.Any(o => k.Top - k.Margin.Top < o.Bottom + o.Margin.Bottom && k.Bottom + k.Margin.Bottom > o.Top - o.Margin.Top));
            if (line == null) lines.Add(line = new List<Control>());
            line.Add(k);
        }
        return lines;
    }

    static void AlignFlow(FlowLayoutPanel f)
    {
        foreach (var line in FlowLines(f)) AlignFlowLine(line);
    }

    static void AlignFlowLine(List<Control> kids)
    {
        if (kids.Count < 2) return;
        // buttons in a row with an input take its height (more only if their text needs it)
        if (kids.FirstOrDefault(IsInput) is { } input)
            foreach (var b in kids.OfType<Button>().Where(IsRowButton))
            {
                int h = RowButtonHeight(b, input);
                StopSizing(b);
                if (b.Height != h) b.Height = h;
            }
        int row = kids.Max(c => c.Height);
        foreach (var c in kids)
        {
            int space = row - c.Height, top = space / 2;
            int v = c.LogicalToDeviceUnits(Tok.DesktopRowGap) / 2;
            c.Margin = new Padding(c.Margin.Left, v + top, c.Margin.Right, v + space - top);
        }
    }

    // ------------------------------------------------------------------ audit (selftest)
    /// <summary>
    /// What is off the theme in a window (for the selftest): a standard control the walk never themed, a drop-down whose height
    /// differs from a text box's at the same font, a label not centred on the control beside it. Empty when all is well.
    /// </summary>
    public static List<string> Audit(Control root)
    {
        var issues = new List<string>();
        void Visit(Control c)
        {
            if (c.Parent is UpDownBase or DataGridView or PropertyGrid) return; // their parts, themed with them
            string Name() => $"{c.GetType().Name} \"{(c.Text is { Length: > 0 } s ? (s.Length > 30 ? s[..30] + "…" : s) : c.Name)}\"";
            bool standard = Standard(c);
            if (standard && c is ButtonBase or TextBoxBase or ComboBox or ListBox or UpDownBase or TrackBar or TabControl or ListView or DataGridView or TreeView
                && !_themed.TryGetValue(c, out _))
                issues.Add("not themed: " + Name());
            if (standard && c is TextBox { PlaceholderText.Length: > 0 } && c.Parent is not UpDownBase && !_hinted.TryGetValue(c, out _))
                issues.Add("hint not drawn in the theme's colour: " + Name());
            if (c is Button { FlatStyle: not FlatStyle.Flat } && standard) issues.Add("button not in the theme's flat style: " + Name());
            bool drawnKind = c is ButtonBase or ComboBox or UpDownBase or TrackBar
                || c is TextBox { BorderStyle: not BorderStyle.None } or RichTextBox { BorderStyle: not BorderStyle.None } or ListBox { BorderStyle: not BorderStyle.None };
            if (standard && drawnKind && _themed.TryGetValue(c, out _) && !_drawn.TryGetValue(c, out _))
                issues.Add("colours only, without the theme's drawing: " + Name());
            if (c is ComboBox { DropDownStyle: ComboBoxStyle.DropDownList, IsHandleCreated: true, Visible: true } cb && cb.DrawMode == DrawMode.OwnerDrawFixed
                && Math.Abs(cb.Height - InputHeight(cb)) > 1)
                issues.Add($"drop-down {cb.Height} px high, text boxes {InputHeight(cb)} px: " + Name());
            if (c.HasChildren && c is not (TableLayoutPanel or FlowLayoutPanel or ToolStrip or UpDownBase or ComboBox))
            {
                var kids = c.Controls.Cast<Control>().Where(k => k.Visible && k.Dock == DockStyle.None).ToList();
                var fields = kids.Where(IsField).ToList();
                foreach (var l in kids.Where(IsLineLabel))
                {
                    if (FieldFor(l, fields) is not { } f) continue;
                    int lc = LineCentre(l), fc = f.Top + f.Height / 2;
                    if (Math.Abs(lc - fc) > 2) issues.Add($"label {l.Text} {lc - fc:+0;-0} px off the centre of {f.GetType().Name} beside it");
                }
            }
            if (standard && c is Button { Visible: true, Image: null } tb && tb.Text is { Length: > 0 } bt && !bt.Contains('\n') && tb.IsHandleCreated
                && GlyphFit(tb) > tb.Height)
                issues.Add($"button text taller than the button ({tb.Height} px): " + Name());
            if (c.HasChildren && c is not (ToolStrip or UpDownBase or ComboBox or DataGridView))
            {
                // a button in a row with an input: the input's height (more only when its text needs it), on its centre line
                var kids = c.Controls.Cast<Control>().Where(k => k.Visible).ToList();
                foreach (var b in kids.OfType<Button>().Where(IsRowButton))
                {
                    int mid = b.Top + b.Height / 2;
                    if (kids.FirstOrDefault(k => IsInput(k) && mid >= k.Top && mid < k.Bottom) is not { } input) continue;
                    int want = RowButtonHeight(b, input), off = mid - (input.Top + input.Height / 2);
                    if (Math.Abs(b.Height - want) > 1 || Math.Abs(off) > 2)
                        issues.Add($"button \"{b.Text}\" {b.Height} px high, {off:+0;-0} px off the line of the {input.Height} px {input.GetType().Name} beside it (want {want} px)");
                }
            }
            if (c is TableLayoutPanel { Visible: true } t)
            {
                // a label and the field in the same table row share a centre line
                var kids = t.Controls.Cast<Control>().Where(k => k.Visible && k.Dock == DockStyle.None).ToList();
                foreach (var l in kids.Where(IsLineLabel))
                {
                    int row = t.GetPositionFromControl(l).Row;
                    var inRow = kids.Where(k => k != l && IsField(k) && t.GetPositionFromControl(k).Row == row && t.GetRowSpan(k) == 1).ToList();
                    if ((inRow.FirstOrDefault(IsInput) ?? inRow.FirstOrDefault()) is not { } f) continue;
                    int lc = LineCentre(l), fc = f.Top + f.Height / 2;
                    if (Math.Abs(lc - fc) > 2)
                        issues.Add($"label {l.Text} {lc - fc:+0;-0} px off the centre of {f.GetType().Name} in its table row (label {l.Top}+{l.Height} margin {l.Margin}, field {f.Top}+{f.Height} margin {f.Margin} anchor {f.Anchor})");
                }
            }
            foreach (Control k in c.Controls) Visit(k);
        }
        Visit(root);
        return issues;
    }

    /// <summary>Selftest hook: called with every themed window when it is first shown (the selftest captures and closes dialogs
    /// that would otherwise wait for the user).</summary>
    internal static Action<Form>? ShownHook;

    /// <summary>
    /// One text edge per column: a text box's, an up-down's and an editable drop-down's text starts <see cref="Tok.DesktopPadX"/>
    /// less 2 px in, where the drawn drop-downs start theirs (EM_SETMARGINS on the edit window).
    /// </summary>
    static void AttachTextInset(Control c)
    {
        void Set()
        {
            IntPtr edit = c switch
            {
                TextBox => c.Handle,
                UpDownBase ud => ud.Controls.OfType<TextBox>().FirstOrDefault() is { IsHandleCreated: true } t ? t.Handle : IntPtr.Zero,
                ComboBox { DropDownStyle: ComboBoxStyle.DropDown } => FindWindowExW(c.Handle, IntPtr.Zero, "Edit", null),
                _ => IntPtr.Zero,
            };
            if (edit == IntPtr.Zero) return;
            int m = c.LogicalToDeviceUnits(Tok.DesktopPadX - 2) - (c is ComboBox ? c.LogicalToDeviceUnits(2) : 0);
            _ = SendMessage(edit, 0x00D3 /* EM_SETMARGINS */, (IntPtr)3 /* EC_LEFTMARGIN | EC_RIGHTMARGIN */, (IntPtr)(m | (m << 16)));
        }
        c.HandleCreated += (_, _) => c.BeginInvoke(Set);
        c.DpiChangedAfterParent += (_, _) => Set();
        c.FontChanged += (_, _) => { if (c.IsHandleCreated) Set(); }; // a new font resets the margins
        if (c.IsHandleCreated) Set();
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindowDC(IntPtr hwnd);
    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);
}
