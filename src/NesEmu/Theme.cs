using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Brand = NesCore.Branding.Theme;

namespace NesEmu;

/// <summary>Which bundled font a piece of text uses (NesCore.Branding.Theme.Font*).</summary>
enum FontRole
{
    /// <summary>Body text and labels (Chakra Petch Medium).</summary>
    Body,
    /// <summary>Buttons and emphasised labels (Chakra Petch SemiBold).</summary>
    Semi,
    /// <summary>Titles (Chakra Petch Bold).</summary>
    Title,
    /// <summary>The wordmark (Chakra Petch Bold Italic).</summary>
    Display,
    /// <summary>Pixel captions, caps only (Silkscreen).</summary>
    Pixel,
    /// <summary>Numbers, shortcuts and data (JetBrains Mono).</summary>
    Mono,
}

/// <summary>
/// The desktop side of the "Night Drive" theme (NesCore.Branding.Theme): its colours as System.Drawing colours, the
/// bundled fonts, the dark window title bar and <see cref="Apply"/>, which themes a form and every standard control in
/// it (and those added later). Custom-drawn controls (the game picture, hex view, piano roll, editors) keep their own
/// drawing; only their standard children are themed.
/// </summary>
static partial class Theme
{
    public static readonly Color Void = C(Brand.Void), Night = C(Brand.Night), Raised = C(Brand.Raised), Rim = C(Brand.Rim);
    public static readonly Color Ink = C(Brand.Ink), Dim = C(Brand.Dim), Cyan = C(Brand.Cyan), Magenta = C(Brand.Magenta);
    /// <summary>Disabled text and inactive marks (readable: 4.5:1 on panels and buttons).</summary>
    public static readonly Color Muted = C(Brand.Muted);
    /// <summary>Outline of a control with nothing else marking its edge (3:1).</summary>
    public static readonly Color Edge = C(Brand.Edge);
    /// <summary>Selected row in a focused list / in a list without the focus (Ink text on both).</summary>
    public static readonly Color Selection = C(Brand.Selection), SelectionIdle = C(Brand.SelectionIdle);
    public static readonly Color Orange = C(Brand.Orange), Amber = C(Brand.Amber), Hot = C(Brand.Hot), Red = C(Brand.Red), Green = C(Brand.Green);
    /// <summary>A button waiting for input (amber tint on Raised; text stays Ink).</summary>
    public static readonly Color Waiting = C(Brand.Mix(Brand.Raised, Brand.Amber, 0.35f));
    /// <summary>A live "on" light or row (green tint on Raised; text stays Ink).</summary>
    public static readonly Color Lit = C(Brand.Mix(Brand.Raised, Brand.Green, 0.4f));
    /// <summary>Hover / pressed fill of buttons and menu items.</summary>
    public static readonly Color Hover = C(Brand.Mix(Brand.Raised, Brand.Rim, 0.6f));

    /// <summary>A Theme colour (0xAARRGGBB) as a System.Drawing colour.</summary>
    public static Color C(uint argb) => Color.FromArgb(unchecked((int)argb));

    // ------------------------------------------------------------------ fonts
    static PrivateFontCollection? _collection;
    static readonly Dictionary<(FontRole, float, FontStyle), Font> _fonts = new();
    static readonly List<IntPtr> _gdiFonts = new();

    /// <summary>
    /// Loads the embedded fonts once: into a PrivateFontCollection for GDI+ (Graphics.DrawString) and with
    /// AddFontMemResourceEx for GDI (TextRenderer, which most WinForms controls use), so both renderers find them by name.
    /// </summary>
    /// <summary>How many bundled font files GDI+ and GDI both accepted (selftest: 0 means every text falls back to Segoe UI).</summary>
    public static string BundledFontsLoaded => $"{Collection().Families.Length} families ({string.Join(", ", Collection().Families.Select(f => f.Name))}), {_gdiFonts.Count} for GDI";

    static PrivateFontCollection Collection()
    {
        if (_collection != null) return _collection;
        var files = new List<byte[]>();
        foreach (var file in Brand.FontFiles)
        {
            using var s = typeof(Theme).Assembly.GetManifestResourceStream("BeamRacer.Fonts." + file);
            if (s == null) continue;
            var data = new byte[s.Length];
            s.ReadExactly(data);
            files.Add(data);
        }
        // GDI (TextRenderer, which most WinForms controls use): once, from memory that stays for the whole run
        foreach (var data in files)
        {
            uint count = 0;
            IntPtr h = AddFontMemResourceEx(Keep(data), (uint)data.Length, IntPtr.Zero, ref count);
            if (h != IntPtr.Zero) _gdiFonts.Add(h);
        }
        // GDI+: now and then a collection came back with one family of the four (the selftest then drew every window in
        // Segoe UI, unverified why): built again, a few times at most, until it holds every family
        static bool Complete(PrivateFontCollection p) => Enum.GetValues<FontRole>().All(r => p.Families.Any(f => f.Name == Face(r).family));
        PrivateFontCollection? pfc = null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            pfc?.Dispose();
            pfc = new PrivateFontCollection();
            foreach (var data in files) pfc.AddMemoryFont(Keep(data), data.Length); // the collection reads this memory for as long as it lives
            if (Complete(pfc)) break;
        }
        return _collection = pfc!;
    }

    /// <summary>A copy of a font file in memory that is never freed (fonts are read from it for the whole run).</summary>
    static IntPtr Keep(byte[] data)
    {
        IntPtr mem = Marshal.AllocCoTaskMem(data.Length);
        Marshal.Copy(data, 0, mem, data.Length);
        return mem;
    }

    static (string family, FontStyle style) Face(FontRole role) => role switch
    {
        FontRole.Semi => ("Chakra Petch SemiBold", FontStyle.Regular),
        FontRole.Title => ("Chakra Petch", FontStyle.Bold),
        FontRole.Display => ("Chakra Petch", FontStyle.Bold | FontStyle.Italic),
        FontRole.Pixel => ("Silkscreen", FontStyle.Regular),
        FontRole.Mono => ("JetBrains Mono", FontStyle.Regular),
        _ => ("Chakra Petch Medium", FontStyle.Regular),
    };

    /// <summary>A bundled font at a size in points, made once and kept (callers must not dispose it). Falls back to
    /// Segoe UI / Consolas when a font is missing.</summary>
    public static Font Font(FontRole role, float points, FontStyle extra = FontStyle.Regular)
    {
        if (_fonts.TryGetValue((role, points, extra), out var f)) return f;
        var (name, style) = Face(role);
        style |= extra;
        var family = Collection().Families.FirstOrDefault(x => x.Name == name);
        if (family != null && family.IsStyleAvailable(style)) f = new Font(family, points, style, GraphicsUnit.Point);
        else if (family != null && family.IsStyleAvailable(FontStyle.Regular)) f = new Font(family, points, extra, GraphicsUnit.Point);
        else f = new Font(role == FontRole.Mono ? "Consolas" : "Segoe UI", points, style, GraphicsUnit.Point);
        _fonts[(role, points, extra)] = f;
        return f;
    }

    /// <summary>The standard UI font (Chakra Petch Medium).</summary>
    public static Font UiFont => Font(FontRole.Body, 8.5f); // Chakra Petch is wider than Segoe UI: 8.5 pt fits the same layouts

    // ------------------------------------------------------------------ windows and controls
    /// <summary>
    /// Themes a form: dark title bar, Night background, Ink text, and every standard control inside it, now and when
    /// added later. <paramref name="keepFont"/>: leave the form's font alone (dense tool windows such as the debugger).
    /// </summary>
    public static void Apply(Form f, bool keepFont = false)
    {
        f.BackColor = Night;
        f.ForeColor = Ink;
        if (!keepFont) f.Font = UiFont;
        if (f.IsHandleCreated) DarkTitleBar(f.Handle);
        f.HandleCreated += (_, _) => DarkTitleBar(f.Handle);
        Walk(f);
        // labels onto their controls' centre lines once the controls have their final (DPI-scaled) sizes (Theme.Controls.cs)
        f.Load += (_, _) => AlignRows(f);
        f.DpiChanged += (_, _) => f.BeginInvoke(() => { if (!f.IsDisposed) AlignRows(f); });
        // and again once shown: flows and tables have laid out their lines by then (a wrapping flow is aligned line by line)
        f.Shown += (_, _) => { AlignRows(f); ShownHook?.Invoke(f); };
        ContextHelp.Attach(f); // F1 opens the window's page of the help (every window comes through here)
    }

    /// <summary>Themes one control and its children (and children added later).</summary>
    public static void Walk(Control root)
    {
        Style(root);
        foreach (Control c in root.Controls) Walk(c);
        root.ControlAdded -= OnControlAdded;
        root.ControlAdded += OnControlAdded;
    }

    static void OnControlAdded(object? sender, ControlEventArgs e)
    {
        if (e.Control == null) return;
        Walk(e.Control);
        // added to a window already on screen (a page built on demand): align its rows too
        if (sender is Control parent && parent.FindForm() is { IsHandleCreated: true, Visible: true } f && _alignPending.TryAdd(f, f))
            f.BeginInvoke(() => { _alignPending.Remove(f); if (!f.IsDisposed) AlignRows(f); });
    }

    // weak: a window closed before its queued alignment ran (the message is dropped with it) is not kept alive here
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Form, object> _alignPending = new();

    /// <summary>Text colours the forms set for meaning, mapped to the theme: red-ish = warning amber, green = success.</summary>
    public static Color MapText(Color c)
    {
        if (c == SystemColors.ControlText || c == SystemColors.WindowText || c == Color.Black) return Ink;
        if (c == SystemColors.GrayText || c == Color.Gray || c == Color.DimGray) return Dim;
        if (c == Color.DarkRed || c == Color.Firebrick || c == Color.Red || c == Color.DarkOrange) return Amber;
        if (c == Color.DarkGreen || c == Color.ForestGreen || c == Color.Green) return Green;
        if (c == Color.DarkBlue || c == Color.Blue) return Cyan;
        return c;
    }

    static void Style(Control c)
    {
        // only the standard controls: custom-drawn ones (game picture, hex view, piano roll, editors) draw themselves
        if (c is Form || !Standard(c)) return;
        if (_themed.TryGetValue(c, out _)) return; // once per control: the walk runs again when it moves to another parent
        _themed.Add(c, Themed);
        UnifyFont(c);
        // a scrolling panel's scroll bars dark like the lists' (Windows draws them light)
        if (c is Panel { AutoScroll: true } or FlowLayoutPanel { AutoScroll: true } or TableLayoutPanel { AutoScroll: true }) DarkControlTheme(c, "DarkMode_Explorer");
        switch (c)
        {
            case MenuStrip or StatusStrip or ToolStrip:
                var ts = (ToolStrip)c; // drawn by the ToolStripManager renderer (Program.Main)
                if (ts.RenderMode == ToolStripRenderMode.System) ts.RenderMode = ToolStripRenderMode.ManagerRenderMode;
                ts.BackColor = c is StatusStrip ? Void : Night;
                ts.Font = c is MenuStrip ? Font(FontRole.Body, 9f) : UiFont; // tool strips don't take the form's font
                ts.ForeColor = Ink;
                break;
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Edge; // Raised on Night alone is too faint to show where the button is
                b.FlatAppearance.MouseOverBackColor = Hover;
                b.FlatAppearance.MouseDownBackColor = Rim;
                b.BackColor = Raised;
                b.ForeColor = Ink;
                b.UseVisualStyleBackColor = false;
                AttachButton(b); // focus and disabled outlines (Theme.Controls.cs)
                break;
            case TextBoxBase or ListBox:
                c.BackColor = Raised;
                c.ForeColor = Ink;
                switch (c)
                {
                    case TextBox tb: tb.BorderStyle = BorderStyle.FixedSingle; if (tb.Parent is not UpDownBase) { AttachTextInset(tb); HintPainter.Attach(tb); } break;
                    case RichTextBox rtb when rtb.BorderStyle != BorderStyle.None: rtb.BorderStyle = BorderStyle.FixedSingle; break;
                    case ListBox lb when lb.BorderStyle != BorderStyle.None: lb.BorderStyle = BorderStyle.FixedSingle; OwnListBox(lb); break;
                    case ListBox lb: OwnListBox(lb); break;
                }
                DarkControlTheme(c, "DarkMode_Explorer"); // dark scroll bars
                if (c is not (TextBoxBase { BorderStyle: BorderStyle.None } or ListBox { BorderStyle: BorderStyle.None }) && c.Parent is not UpDownBase)
                    EdgePainter.Attach(c);
                break;
            case UpDownBase ud:
                ud.BackColor = Raised;
                ud.ForeColor = Ink;
                DarkControlTheme(c, "DarkMode_Explorer");
                AttachUpDown(ud);
                AttachTextInset(ud);
                break;
            case ComboBox cb:
                cb.BackColor = Raised;
                cb.ForeColor = Ink;
                DarkControlTheme(c, "DarkMode_CFD"); // the open list's dark scroll bar; the control itself is drawn by AttachCombo
                AttachCombo(cb);
                AttachTextInset(cb);
                break;
            case ListView lv:
                lv.BackColor = Void;
                lv.ForeColor = Ink;
                lv.BorderStyle = BorderStyle.None;
                // Details lists draw their own headers below: the header's own dark theme (DarkMode_ItemsView) would paint over them in
                // near-black text, which is what the RetroAchievements window showed
                DarkControlTheme(c, "DarkMode_Explorer", lv.View == View.Details && !lv.OwnerDraw ? null : "DarkMode_ItemsView");
                if (!lv.OwnerDraw && lv.View == View.Details)
                {
                    // column headers (Dim on Night) and rows are drawn here: Windows' dark list theme draws a selected row in
                    // a list without the focus as grey on grey. Lists with check boxes or icons keep the list's own drawing.
                    lv.OwnerDraw = true;
                    // grid lines in Rim under and between the rows drawn here: Windows draws them in its light grey, across
                    // the empty part of the list too
                    if (lv.GridLines) { lv.GridLines = false; _rowLines.AddOrUpdate(lv, Themed); }
                    lv.DrawItem += (_, e) => e.DrawDefault = OwnRows(lv) == false;
                    lv.DrawSubItem += DrawRow;
                    lv.DrawColumnHeader += (_, e) => e.DrawDefault = true; // the header window is painted by HeaderPainter instead
                    HeaderPainter.Attach(lv);
                    lv.GotFocus += (_, _) => lv.Invalidate(); // the selection's colour follows the focus
                    lv.LostFocus += (_, _) => lv.Invalidate();
                }
                ScaleColumns(lv);
                break;
            case TreeView tv:
                tv.BackColor = Void;
                tv.ForeColor = Ink;
                tv.LineColor = Rim;
                DarkControlTheme(c, "DarkMode_Explorer");
                break;
            case DataGridView g:
                g.BackgroundColor = Void;
                g.GridColor = Rim;
                // single lines in Rim: the 3-D borders are drawn in the system's light colours
                if (g.CellBorderStyle != DataGridViewCellBorderStyle.None) g.CellBorderStyle = DataGridViewCellBorderStyle.Single;
                g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
                g.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
                g.BorderStyle = BorderStyle.None;
                g.EnableHeadersVisualStyles = false;
                g.DefaultCellStyle.BackColor = Void;
                g.DefaultCellStyle.ForeColor = Ink;
                g.DefaultCellStyle.SelectionBackColor = Raised;
                g.DefaultCellStyle.SelectionForeColor = Cyan;
                g.ColumnHeadersDefaultCellStyle.BackColor = Night;
                g.ColumnHeadersDefaultCellStyle.ForeColor = Dim;
                g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Night;
                g.RowHeadersDefaultCellStyle.BackColor = Night;
                g.RowHeadersDefaultCellStyle.ForeColor = Dim;
                AttachGridCells(g);
                DarkControlTheme(c, "DarkMode_Explorer");
                break;
            case ButtonBase { } bb when bb is CheckBox { Appearance: Appearance.Button } or RadioButton { Appearance: Appearance.Button }:
                // a toggle button: themed like a button, cyan-tinted while on
                bb.FlatStyle = FlatStyle.Flat;
                bb.FlatAppearance.BorderColor = Edge;
                bb.FlatAppearance.CheckedBackColor = C(NesCore.Branding.ControlTokens.FillOn);
                bb.FlatAppearance.MouseOverBackColor = Hover;
                bb.FlatAppearance.MouseDownBackColor = Rim;
                bb.BackColor = Raised;
                bb.ForeColor = Ink;
                AttachButton(bb);
                break;
            case CheckBox or RadioButton:
                c.ForeColor = MapText(c.ForeColor);
                c.BackColor = Color.Transparent;
                AttachCheck((ButtonBase)c); // the theme's box and tick (Theme.Controls.cs)
                break;
            case GroupBox gb:
                gb.ForeColor = Dim;
                break;
            case LinkLabel ll:
                ll.LinkColor = Cyan;
                ll.ActiveLinkColor = Hot;
                ll.VisitedLinkColor = Cyan;
                break;
            case Label l:
                l.ForeColor = MapText(l.ForeColor);
                if (l.BackColor != Color.Transparent && l.BackColor != SystemColors.Control && l.BackColor.A == 255) break; // a colour swatch or preview
                l.BackColor = Color.Transparent;
                break;
            case TabPage or Panel or SplitContainer or SplitterPanel or TableLayoutPanel or FlowLayoutPanel or TrackBar or PictureBox:
                if (c.BackColor == SystemColors.Control || c.BackColor == SystemColors.Window || c.BackColor == Color.White
                    || c.BackColor == Color.Transparent || c is TabPage or TrackBar)
                    c.BackColor = c is PictureBox ? c.BackColor : Night;
                c.ForeColor = Ink;
                if (c is TrackBar track) AttachTrackBar(track);
                break;
            case TabControl tc when tc.DrawMode == TabDrawMode.Normal:
                // tabs drawn as the theme's section tabs: Dim names, the open one in Ink on Raised with a cyan underline;
                // the strip beside the tabs (which Windows paints white) is painted Night
                tc.DrawMode = TabDrawMode.OwnerDrawFixed;
                // the tokens' padding around a tab's name (Windows' default is tight at the bundled font)
                tc.Padding = new Point(tc.LogicalToDeviceUnits(NesCore.Branding.ControlTokens.DesktopPadX + 4), tc.LogicalToDeviceUnits(4));
                tc.DrawItem += DrawTab;
                TabStripPainter.Attach(tc);
                break;
            case PropertyGrid pg:
                pg.ViewBackColor = Void;
                pg.ViewForeColor = Ink;
                pg.LineColor = Night;
                pg.HelpBackColor = Night;
                pg.HelpForeColor = Ink;
                pg.CategoryForeColor = Cyan;
                break;
        }
        if (c.ContextMenuStrip is { } menu) menu.Font = UiFont;
    }

    static void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (sender is not TabControl tc || e.Index < 0 || e.Index >= tc.TabCount) return;
        bool on = e.Index == tc.SelectedIndex;
        var r = e.Bounds;
        using (var b = new SolidBrush(on ? Raised : Night)) e.Graphics.FillRectangle(b, r);
        if (on)
        {
            using var cyan = new SolidBrush(Cyan);
            int h = Math.Max(2, tc.LogicalToDeviceUnits(2));
            e.Graphics.FillRectangle(cyan, r.Left, r.Bottom - h, r.Width, h);
        }
        TextRenderer.DrawText(e.Graphics, tc.TabPages[e.Index].Text, e.Font ?? UiFont, r, on ? Ink : Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    /// <summary>Rows are drawn by <see cref="DrawRow"/> (small icons included); lists with check boxes keep the list's own drawing.</summary>
    static bool OwnRows(ListView lv) => lv.StateImageList == null;

    /// <summary>A list box's rows drawn in the theme: the chosen row on the "on" fill with a cyan mark (Windows draws it in its
    /// blue). Check box lists keep Windows' drawing (they can't be owner-drawn).</summary>
    static void OwnListBox(ListBox lb)
    {
        if (lb is CheckedListBox || lb.DrawMode != DrawMode.Normal) return;
        lb.DrawMode = DrawMode.OwnerDrawFixed;
        lb.ItemHeight = Math.Max(lb.ItemHeight, TextRenderer.MeasureText("Ag", lb.Font).Height + lb.LogicalToDeviceUnits(2));
        lb.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= lb.Items.Count) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? C(NesCore.Branding.ControlTokens.FillOn) : lb.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
            if (sel)
            {
                using var mark = new SolidBrush(lb.Focused ? Cyan : Dim);
                e.Graphics.FillRectangle(mark, e.Bounds.Left, e.Bounds.Top, Math.Max(2, lb.LogicalToDeviceUnits(3)), e.Bounds.Height);
            }
            var r = Rectangle.FromLTRB(e.Bounds.Left + lb.LogicalToDeviceUnits(6), e.Bounds.Top, e.Bounds.Right - 2, e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, lb.GetItemText(lb.Items[e.Index]), lb.Font, r, lb.Enabled ? Ink : Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        };
    }

    /// <summary>
    /// Column widths are written in 96-DPI units throughout the app; Windows does not scale a list's columns with the form, so
    /// at 150% every column was two thirds of its intended width (text cut off with "…"). Scales them once, when the list's
    /// handle (and so its DPI) exists.
    /// </summary>
    static void ScaleColumns(ListView lv)
    {
        void Scale()
        {
            if (lv.DeviceDpi == 96 || _scaledLists.TryGetValue(lv, out _)) return;
            _scaledLists.Add(lv, lv);
            foreach (ColumnHeader c in lv.Columns) if (c.Width > 0) c.Width = lv.LogicalToDeviceUnits(c.Width);
        }
        if (lv.IsHandleCreated) Scale(); else lv.HandleCreated += (_, _) => Scale();
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, ListView> _scaledLists = new();

    /// <summary>
    /// One cell of a themed list. A selected row is Ink on <see cref="Selection"/> with a cyan mark at its start while the
    /// list has the focus, and Ink on <see cref="SelectionIdle"/> with a <see cref="Dim"/> mark when it doesn't; other rows
    /// keep their own colours (mapped to the theme). Every pair meets WCAG AA (NesCore.Branding.Theme.ContrastPairs).
    /// </summary>
    /// <summary>Lists that asked for grid lines: <see cref="DrawRow"/> draws them in Rim.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, object> _rowLines = new();

    static void DrawRow(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (sender is not ListView lv || e.Item == null || !OwnRows(lv)) { e.DrawDefault = true; return; }
        var g = e.Graphics;
        bool sel = e.Item.Selected;
        var sub = e.SubItem;
        Color back = sel ? (lv.Focused ? Selection : SelectionIdle)
            : sub != null && !e.Item.UseItemStyleForSubItems ? sub.BackColor : e.Item.BackColor;
        if (back.IsEmpty || back == SystemColors.Window) back = lv.BackColor;
        using (var b = new SolidBrush(back)) g.FillRectangle(b, e.Bounds);
        if (_rowLines.TryGetValue(lv, out _))
        {
            using var line = new Pen(Rim);
            g.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
            g.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
        }
        if (sel && e.ColumnIndex == 0)
        {
            using var mark = new SolidBrush(lv.Focused ? Cyan : Dim);
            g.FillRectangle(mark, e.Bounds.Left, e.Bounds.Top, Math.Max(2, lv.LogicalToDeviceUnits(3)), e.Bounds.Height);
        }
        Color fore = sel ? Ink : MapText(sub != null && !e.Item.UseItemStyleForSubItems ? sub.ForeColor : e.Item.ForeColor);
        if (fore.IsEmpty || fore == SystemColors.WindowText) fore = Ink;
        var align = e.ColumnIndex < lv.Columns.Count ? lv.Columns[e.ColumnIndex].TextAlign : HorizontalAlignment.Left;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | align switch
        {
            HorizontalAlignment.Right => TextFormatFlags.Right,
            HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
            _ => TextFormatFlags.Left,
        };
        int pad = lv.LogicalToDeviceUnits(e.ColumnIndex == 0 ? 6 : 4);
        if (e.ColumnIndex == 0 && lv.CheckBoxes)
        {
            // the row's check box in the theme (Edge box on the fill, Cyan with a Void tick when ticked), where Windows puts its own
            int bs = lv.LogicalToDeviceUnits(13), bx = e.Bounds.Left + lv.LogicalToDeviceUnits(3), by = e.Bounds.Top + (e.Bounds.Height - bs) / 2;
            DrawCheckMark(g, new Rectangle(bx, by, bs, bs), e.Item.Checked, lv.Enabled);
            pad = lv.LogicalToDeviceUnits(3) + bs + lv.LogicalToDeviceUnits(6);
        }
        if (e.ColumnIndex == 0 && lv.SmallImageList is { } icons)
        {
            // the row's icon (e.g. an achievement badge), centred in its slot; the slot stays empty until the image arrives
            int iw = icons.ImageSize.Width, ih = icons.ImageSize.Height;
            int idx = e.Item.ImageIndex >= 0 ? e.Item.ImageIndex : e.Item.ImageKey is { Length: > 0 } k ? icons.Images.IndexOfKey(k) : -1;
            if (idx >= 0 && idx < icons.Images.Count)
                icons.Draw(g, e.Bounds.Left + pad, e.Bounds.Top + Math.Max(0, (e.Bounds.Height - ih) / 2), idx);
            pad += iw + lv.LogicalToDeviceUnits(6);
        }
        var r = new Rectangle(e.Bounds.Left + pad, e.Bounds.Top, Math.Max(0, e.Bounds.Width - pad - lv.LogicalToDeviceUnits(2)), e.Bounds.Height);
        var font = (sub != null && !e.Item.UseItemStyleForSubItems ? sub.Font : e.Item.Font) ?? lv.Font;
        TextRenderer.DrawText(g, sub?.Text ?? e.Item.Text, font, r, fore, flags);
    }

    /// <summary>
    /// Paints the strip beside a tab control's tabs: Windows draws it (and the border under it) in the system's light colour, which
    /// owner-drawn tabs don't cover. Runs after the control's own painting.
    /// </summary>
    sealed class TabStripPainter : NativeWindow
    {
        const int WmPaint = 0x000F, WmPrint = 0x0317, WmPrintClient = 0x0318;
        readonly TabControl _tc;
        TabStripPainter(TabControl tc) { _tc = tc; }

        public static void Attach(TabControl tc)
        {
            var p = new TabStripPainter(tc);
            if (tc.IsHandleCreated) p.AssignHandle(tc.Handle);
            tc.HandleCreated += (_, _) => { if (p.Handle == IntPtr.Zero) p.AssignHandle(tc.Handle); };
            tc.HandleDestroyed += (_, _) => p.ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg is not (WmPaint or WmPrint or WmPrintClient) || _tc.TabCount == 0 || _tc.Alignment != TabAlignment.Top) return;
            // on screen: the control's own surface; printed (DrawToBitmap, PrintWindow): the device context the caller passed
            using var g = m.Msg == WmPaint ? _tc.CreateGraphics() : Graphics.FromHdc(m.WParam);
            int stripBottom = _tc.DisplayRectangle.Top;
            using var night = new SolidBrush(Night);
            // the whole strip, then every tab again: Windows draws light 3-D edges around the tabs (and the open one larger)
            // that the owner-drawn insides don't cover, so the tabs looked unlike every other tab strip in the app
            g.FillRectangle(night, 0, 0, _tc.Width, stripBottom);
            for (int i = 0; i < _tc.TabCount; i++)
            {
                var r = _tc.GetTabRect(i);
                bool on = i == _tc.SelectedIndex;
                if (on) r = Rectangle.FromLTRB(r.Left, Math.Max(0, r.Top - 2), r.Right, stripBottom);
                using (var b = new SolidBrush(on ? Raised : Night)) g.FillRectangle(b, r);
                if (on)
                {
                    using var cyan = new SolidBrush(Cyan);
                    int h = Math.Max(2, _tc.LogicalToDeviceUnits(2));
                    g.FillRectangle(cyan, r.Left, r.Bottom - h, r.Width, h);
                }
                TextRenderer.DrawText(g, _tc.TabPages[i].Text, _tc.Font, r, on ? Ink : Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            // the frame Windows draws round the page (light 3-D edges between the page and the control's edge): painted the
            // window's colour with no line, so the page reads as part of the window, not a panel set inside it
            var page = _tc.DisplayRectangle;
            using (var under = new SolidBrush(_tc.Parent?.BackColor ?? Night))
            {
                g.FillRectangle(under, 0, stripBottom, page.Left, _tc.Height - stripBottom);
                g.FillRectangle(under, page.Right, stripBottom, _tc.Width - page.Right, _tc.Height - stripBottom);
                g.FillRectangle(under, page.Left, page.Bottom, page.Width, _tc.Height - page.Bottom);
                g.FillRectangle(under, page.Left, stripBottom, page.Width, Math.Max(0, page.Top - stripBottom));
            }
        }
    }

    /// <summary>
    /// Paints a Details list's column header window itself (Night, Rim separators, Dim names): neither the header's dark theme
    /// (near-black text) nor the list's header custom draw (skipped under the theme and when printed) gave readable headers.
    /// Handles WM_PAINT and printing (DrawToBitmap / PrintWindow) the same way.
    /// </summary>
    sealed class HeaderPainter : NativeWindow
    {
        const int WmPaint = 0x000F, WmEraseBkgnd = 0x0014, WmPrintClient = 0x0318, LvmGetHeader = 0x101F, HdmGetItemCount = 0x1200, HdmGetItemRect = 0x1207;
        readonly ListView _lv;
        HeaderPainter(ListView lv) { _lv = lv; }

        public static void Attach(ListView lv)
        {
            var p = new HeaderPainter(lv);
            void Hook()
            {
                IntPtr h = SendMessage(lv.Handle, LvmGetHeader, IntPtr.Zero, IntPtr.Zero);
                if (h != IntPtr.Zero && p.Handle != h) { if (p.Handle != IntPtr.Zero) p.ReleaseHandle(); p.AssignHandle(h); }
            }
            if (lv.IsHandleCreated) Hook();
            lv.HandleCreated += (_, _) => Hook();
            lv.HandleDestroyed += (_, _) => { if (p.Handle != IntPtr.Zero) p.ReleaseHandle(); };
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WmEraseBkgnd:
                    m.Result = 1;
                    return;
                case WmPaint:
                {
                    var ps = new PaintStruct();
                    IntPtr hdc = BeginPaint(Handle, ref ps);
                    try { using var g = Graphics.FromHdc(hdc); Paint(g); }
                    finally { EndPaint(Handle, ref ps); }
                    m.Result = IntPtr.Zero;
                    return;
                }
                case WmPrintClient:
                {
                    using var g = Graphics.FromHdc(m.WParam);
                    Paint(g);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        void Paint(Graphics g)
        {
            _ = GetClientRect(Handle, out var cr);
            var all = Rectangle.FromLTRB(cr.Left, cr.Top, cr.Right, cr.Bottom);
            using (var b = new SolidBrush(Night)) g.FillRectangle(b, all);
            int n = (int)SendMessage(Handle, HdmGetItemCount, IntPtr.Zero, IntPtr.Zero);
            using var sep = new Pen(Rim);
            for (int i = 0; i < n && i < _lv.Columns.Count; i++)
            {
                var ir = new Rect();
                if (SendMessageRect(Handle, HdmGetItemRect, (IntPtr)i, ref ir) == IntPtr.Zero) continue;
                var r = Rectangle.FromLTRB(ir.Left, ir.Top, ir.Right, ir.Bottom);
                g.DrawLine(sep, r.Right - 1, r.Top + 3, r.Right - 1, r.Bottom - 4);
                var col = _lv.Columns[i];
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | (col.TextAlign switch
                {
                    HorizontalAlignment.Right => TextFormatFlags.Right,
                    HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
                    _ => TextFormatFlags.Left,
                });
                int pad = _lv.LogicalToDeviceUnits(i == 0 ? 6 : 4);
                TextRenderer.DrawText(g, col.Text, _lv.Font, Rectangle.FromLTRB(r.Left + pad, r.Top, r.Right - pad, r.Bottom), Dim, flags);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct PaintStruct
    {
        public IntPtr Hdc;
        public int Erase;
        public Rect Paint;
        public int Restore, IncUpdate;
        public long Reserved0, Reserved1, Reserved2, Reserved3;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr BeginPaint(IntPtr hwnd, ref PaintStruct ps);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EndPaint(IntPtr hwnd, ref PaintStruct ps);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(IntPtr hwnd, out Rect r);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessageRect(IntPtr hwnd, int msg, IntPtr wParam, ref Rect lParam);

    /// <summary>The shared menu / tool / status bar renderer.</summary>
    public static readonly BeamToolStripRenderer Renderer = new();

    /// <summary>Dark title bar through DWM (immersive dark mode, Windows 10 20H1+; caption colour, Windows 11). A no-op
    /// where unsupported.</summary>
    public static void DarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        int caption = Night.R | (Night.G << 8) | (Night.B << 16);    // COLORREF 0x00BBGGRR
        _ = DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
        int text = Ink.R | (Ink.G << 8) | (Ink.B << 16);
        _ = DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));    // DWMWA_TEXT_COLOR
        int border = Edge.R | (Edge.G << 8) | (Edge.B << 16);
        _ = DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int)); // DWMWA_BORDER_COLOR: the same edge focused or not (Windows 11)
    }

    /// <summary>
    /// Windows' own dark variants of the common controls (the themes File Explorer uses: dark scroll bars, list headers,
    /// combo boxes), applied when the control's window exists. Undocumented theme names; where they are missing the
    /// control keeps its normal look with the colours set above.
    /// </summary>
    internal static void DarkControlTheme(Control c, string theme, string? headerTheme = null)
    {
        void Set()
        {
            _ = SetWindowTheme(c.Handle, theme, null);
            if (headerTheme != null)
            {
                IntPtr header = SendMessage(c.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); // LVM_GETHEADER
                if (header != IntPtr.Zero) _ = SetWindowTheme(header, headerTheme, null);
            }
        }
        if (c.IsHandleCreated) Set();
        c.HandleCreated += (_, _) => Set();
    }

    [LibraryImport("uxtheme.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr AddFontMemResourceEx(IntPtr font, uint size, IntPtr reserved, ref uint fonts);

    // ------------------------------------------------------------------ shapes
    /// <summary>The theme's racing-number shape: a rectangle with the top-left and bottom-right corners cut at 45°.</summary>
    public static GraphicsPath CutRect(RectangleF r, float cut)
    {
        cut = Math.Min(cut, Math.Min(r.Width, r.Height) / 2);
        var p = new GraphicsPath();
        p.AddPolygon(new[]
        {
            new PointF(r.Left + cut, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom - cut),
            new PointF(r.Right - cut, r.Bottom), new PointF(r.Left, r.Bottom), new PointF(r.Left, r.Top + cut),
        });
        return p;
    }

    /// <summary>A parallelogram leaning right (toggle thumbs, check marks, separators): the top edge is shifted by slant x height.</summary>
    public static PointF[] Slanted(RectangleF r, float slant)
    {
        float s = r.Height * slant;
        return new[] { new PointF(r.Left + s, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right - s, r.Bottom), new PointF(r.Left, r.Bottom) };
    }

    /// <summary>The beam gradient brush across a rectangle (magenta to orange to amber to hot), left to right.</summary>
    public static LinearGradientBrush BeamBrush(RectangleF r)
    {
        var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y, r.Width + 2, Math.Max(1, r.Height)), Magenta, Hot, LinearGradientMode.Horizontal);
        var stops = Brand.Beam;
        b.InterpolationColors = new ColorBlend(stops.Length)
        {
            Colors = stops.Select(s => C(s.Color)).ToArray(),
            Positions = stops.Select(s => s.At).ToArray(),
        };
        return b;
    }
}
