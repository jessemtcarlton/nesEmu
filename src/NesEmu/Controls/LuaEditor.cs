using System.Runtime.InteropServices;
using NesCore.Scripting;

namespace NesEmu.Controls;

/// <summary>
/// Lua code editor: a plain-text RichTextBox (monospace, no wrapping) with a line-number gutter and syntax highlighting of the
/// visible lines only (keywords, strings, comments, numbers, API names), so it stays fast on large files. Colouring runs a short
/// moment after typing / scrolling stops, with the RichEdit undo stack suspended (TOM), so Ctrl+Z only undoes edits.
/// </summary>
public sealed class LuaEditor : UserControl
{
    public static readonly Color Back = Color.FromArgb(30, 30, 34), Fore = Color.FromArgb(220, 220, 220);
    static readonly Color[] Colors =
    {
        Color.FromArgb(86, 156, 214),   // keyword
        Color.FromArgb(214, 157, 133),  // string
        Color.FromArgb(106, 153, 85),   // comment
        Color.FromArgb(181, 206, 168),  // number
        Color.FromArgb(78, 201, 176),   // api
    };

    readonly CodeBox _box;
    readonly Gutter _gutter;
    readonly System.Windows.Forms.Timer _hl = new() { Interval = 90 };
    readonly List<LuaToken> _tokens = new();
    ITextDocument? _tom;
    bool _tomTried, _coloring, _loading;
    int _errorLine;

    /// <summary>The user changed the text (not raised for loading / colouring).</summary>
    public event EventHandler? TextEdited;
    /// <summary>Caret moved (for a "Ln, Col" display).</summary>
    public event EventHandler? CaretMoved;

    public LuaEditor()
    {
        _box = new CodeBox(this)
        {
            Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, WordWrap = false, AcceptsTab = true, DetectUrls = false,
            ScrollBars = RichTextBoxScrollBars.ForcedBoth, HideSelection = false, BackColor = Back, ForeColor = Fore,
            Font = new Font("Consolas", 10f), ShortcutsEnabled = true, LanguageOption = (RichTextBoxLanguageOptions)0,
        };
        _gutter = new Gutter(this) { Dock = DockStyle.Left, Width = 44 };
        Controls.Add(_box);
        Controls.Add(_gutter);
        BackColor = Back;
        _box.TextChanged += (_, _) =>
        {
            if (_coloring) return;
            _gutter.UpdateWidth();
            _gutter.Invalidate();
            ScheduleColor();
            if (_loading) return;
            if (_errorLine != 0) { _errorLine = 0; }
            Modified = true;
            TextEdited?.Invoke(this, EventArgs.Empty);
        };
        _box.VScroll += (_, _) => { _gutter.Invalidate(); ScheduleColor(); };
        _box.Resize += (_, _) => { _gutter.Invalidate(); ScheduleColor(); };
        _box.SelectionChanged += (_, _) => { if (!_coloring) CaretMoved?.Invoke(this, EventArgs.Empty); };
        _hl.Tick += (_, _) => { _hl.Stop(); ColorVisible(); };
        Disposed += (_, _) => { _hl.Dispose(); if (_tom != null) Marshal.ReleaseComObject(_tom); _tom = null; };
    }

    /// <summary>The editing control (focus, selection).</summary>
    public RichTextBox Box => _box;
    /// <summary>Unsaved changes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Modified { get; set; }
    /// <summary>Line (1-based) marked as the location of the last script error, 0 = none.</summary>
    public int ErrorLine => _errorLine;
    /// <summary>Lines visible + 1-based caret line / column.</summary>
    public int CaretLine => _box.GetLineFromCharIndex(_box.SelectionStart) + 1;
    public int CaretColumn => _box.SelectionStart - _box.GetFirstCharIndexFromLine(CaretLine - 1) + 1;

    /// <summary>The script text ("\n" line ends).</summary>
    public string Code => _box.Text;

    /// <summary>Replaces the whole text (loading a file): not an edit, undo history cleared.</summary>
    public void SetCode(string code, bool keepView = false)
    {
        if (!_box.IsHandleCreated)
        {
            // not shown yet: the text is applied when the window is created, coloured then (CodeBox.OnHandleCreated)
            _loading = true;
            try { _box.Text = code.Replace("\r\n", "\n").Replace('\r', '\n'); } finally { _loading = false; }
            Modified = false;
            _errorLine = 0;
            return;
        }
        int sel = _box.SelectionStart;
        var scroll = keepView ? GetScroll() : Point.Empty;
        _loading = true;
        try
        {
            _box.Text = code.Replace("\r\n", "\n").Replace('\r', '\n');
            _box.SelectAll();
            _box.SelectionColor = Fore;
            _box.Select(keepView ? Math.Min(sel, _box.TextLength) : 0, 0);
            if (keepView) SetScroll(scroll);
            _box.ClearUndo();
        }
        finally { _loading = false; }
        Modified = false;
        _errorLine = 0;
        _gutter.UpdateWidth();
        _gutter.Invalidate();
        ColorVisible();
    }

    /// <summary>Moves the caret to a line (1-based), scrolls it into view and selects it; <paramref name="error"/> also marks it in the gutter.</summary>
    public void GoToLine(int line, bool error)
    {
        int count = _box.GetLineFromCharIndex(_box.TextLength) + 1;
        line = Math.Clamp(line, 1, Math.Max(1, count));
        int start = _box.GetFirstCharIndexFromLine(line - 1);
        if (start < 0) return;
        int end = line < count ? _box.GetFirstCharIndexFromLine(line) - 1 : _box.TextLength;
        _box.Select(start, Math.Max(0, end - start));
        _box.ScrollToCaret();
        if (error) _errorLine = line;
        _gutter.Invalidate();
        ScheduleColor();
    }

    public void ClearError() { if (_errorLine != 0) { _errorLine = 0; _gutter.Invalidate(); } }

    void ScheduleColor() { _hl.Stop(); _hl.Start(); }

    // ------------------------------------------------------------------ highlighting

    const int WM_SETREDRAW = 0x000B, EM_GETEVENTMASK = 0x043B, EM_SETEVENTMASK = 0x0445, EM_GETSCROLLPOS = 0x04DD, EM_SETSCROLLPOS = 0x04DE,
              EM_GETOLEINTERFACE = 0x043C, EM_FORMATRANGE = 0x0439;
    const int TomSuspend = -9999995, TomResume = -9999994;

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref Point l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, out IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref FORMATRANGE l);

    Point GetScroll() { var p = Point.Empty; if (_box.IsHandleCreated) SendMessage(_box.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref p); return p; }
    void SetScroll(Point p) { if (_box.IsHandleCreated) SendMessage(_box.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref p); }

    /// <summary>The RichEdit text object model, used to keep colouring out of the undo stack (null if unavailable).</summary>
    ITextDocument? Tom()
    {
        if (_tomTried || !_box.IsHandleCreated) return _tom;
        _tomTried = true;
        try
        {
            SendMessage(_box.Handle, EM_GETOLEINTERFACE, IntPtr.Zero, out IntPtr ole);
            if (ole == IntPtr.Zero) return null;
            var iid = typeof(ITextDocument).GUID;
            int hr = Marshal.QueryInterface(ole, in iid, out IntPtr doc);
            Marshal.Release(ole);
            if (hr != 0 || doc == IntPtr.Zero) return null;
            _tom = (ITextDocument)Marshal.GetObjectForIUnknown(doc);
            Marshal.Release(doc);
        }
        catch { _tom = null; }
        return _tom;
    }

    /// <summary>True when colouring can bypass the undo stack (TOM available).</summary>
    public bool UndoSafeColoring => Tom() != null;

    /// <summary>(Re)colours the lines currently visible.</summary>
    public void ColorVisible()
    {
        if (!_box.IsHandleCreated || _box.TextLength == 0) return;
        int first = _box.GetCharIndexFromPosition(new Point(1, 1));
        int firstLine = Math.Max(0, _box.GetLineFromCharIndex(first) - 1);
        int last = _box.GetCharIndexFromPosition(new Point(_box.ClientSize.Width - 1, _box.ClientSize.Height - 1));
        int lineCount = _box.GetLineFromCharIndex(_box.TextLength) + 1;
        int lastLine = Math.Min(lineCount - 1, _box.GetLineFromCharIndex(last) + 2);
        int start = _box.GetFirstCharIndexFromLine(firstLine);
        int end = lastLine + 1 < lineCount ? _box.GetFirstCharIndexFromLine(lastLine + 1) : _box.TextLength;
        if (start < 0 || end <= start) return;
        string text = _box.Text;
        _tokens.Clear();
        LuaSyntax.Tokenize(text, start, end, _tokens);

        var tom = Tom();
        _coloring = true;
        IntPtr mask = SendMessage(_box.Handle, EM_GETEVENTMASK, IntPtr.Zero, IntPtr.Zero);
        SendMessage(_box.Handle, EM_SETEVENTMASK, IntPtr.Zero, IntPtr.Zero);
        SendMessage(_box.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        var scroll = GetScroll();
        int selStart = _box.SelectionStart, selLen = _box.SelectionLength;
        try
        {
            tom?.Undo(TomSuspend, out _);
            _box.Select(start, end - start);
            _box.SelectionColor = Fore;
            foreach (var t in _tokens)
            {
                _box.Select(t.Start, t.Length);
                _box.SelectionColor = Colors[(int)t.Kind];
            }
        }
        finally
        {
            _box.Select(selStart, selLen);
            SetScroll(scroll);
            try { tom?.Undo(TomResume, out _); } catch { }
            SendMessage(_box.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            SendMessage(_box.Handle, EM_SETEVENTMASK, IntPtr.Zero, mask);
            _coloring = false;
            _box.Invalidate();
            _gutter.Invalidate();
        }
    }

    // ------------------------------------------------------------------ capture (selftest screenshots: DrawToBitmap cannot draw RichEdit text)

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct CHARRANGE { public int Min, Max; }
    [StructLayout(LayoutKind.Sequential)] struct FORMATRANGE { public IntPtr Hdc, HdcTarget; public RECT Rc, RcPage; public CHARRANGE Chrg; }

    /// <summary>Draws the gutter and the visible text (with its colours) into <paramref name="g"/> at <paramref name="at"/>.</summary>
    public void RenderTo(Graphics g, Point at)
    {
        using (var gb = new Bitmap(_gutter.Width, _gutter.Height))
        {
            _gutter.DrawToBitmap(gb, new Rectangle(0, 0, gb.Width, gb.Height));
            g.DrawImageUnscaled(gb, at.X + _gutter.Left, at.Y + _gutter.Top);
        }
        var r = new Rectangle(at.X + _box.Left, at.Y + _box.Top, _box.ClientSize.Width, _box.ClientSize.Height);
        using (var b = new SolidBrush(Back)) g.FillRectangle(b, r);
        if (!_box.IsHandleCreated || _box.TextLength == 0 || r.Width <= 0 || r.Height <= 0) return;
        int first = _box.GetFirstCharIndexFromLine(_box.GetLineFromCharIndex(_box.GetCharIndexFromPosition(new Point(1, 1))));
        // print into a much wider bitmap (EM_FORMATRANGE wraps at the rectangle's width), then copy the visible part
        using var wide = new Bitmap(r.Width * 6, r.Height);
        using (var wg = Graphics.FromImage(wide))
        {
            wg.Clear(Back);
            float dx = wg.DpiX, dy = wg.DpiY;
            IntPtr hdc = wg.GetHdc();
            try
            {
                var fr = new FORMATRANGE
                {
                    Hdc = hdc, HdcTarget = hdc,
                    Rc = new RECT { Left = (int)(2 * 1440 / dx), Top = 0, Right = (int)(wide.Width * 1440 / dx), Bottom = (int)(wide.Height * 1440 / dy) },
                    Chrg = new CHARRANGE { Min = first, Max = -1 },
                };
                fr.RcPage = fr.Rc;
                SendMessage(_box.Handle, EM_FORMATRANGE, (IntPtr)1, ref fr);
                SendMessage(_box.Handle, EM_FORMATRANGE, IntPtr.Zero, IntPtr.Zero);
            }
            finally { wg.ReleaseHdc(hdc); }
        }
        g.DrawImage(wide, r, new Rectangle(0, 0, r.Width, r.Height), GraphicsUnit.Pixel);
    }

    // ------------------------------------------------------------------ parts

    /// <summary>RichEdit with plain-text paste, two-space tabs and auto-indent.</summary>
    sealed class CodeBox : RichTextBox
    {
        readonly LuaEditor _ed;
        public CodeBox(LuaEditor ed) { _ed = ed; }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetTabs();
            ClearUndo();
            _ed._gutter.UpdateWidth();
            _ed.ScheduleColor();
        }

        void SetTabs()
        {
            int w = TextRenderer.MeasureText("  ", Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            SelectionTabs = Enumerable.Range(1, 32).Select(i => i * Math.Max(4, w)).ToArray();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.V:
                case Keys.Shift | Keys.Insert:
                    if (Clipboard.ContainsText()) SelectedText = Clipboard.GetText().Replace("\r\n", "\n");
                    return true;
                case Keys.Tab:
                    if (SelectionLength == 0) { SelectedText = "  "; return true; }
                    break;
                case Keys.Enter:
                {
                    int line = GetLineFromCharIndex(SelectionStart);
                    int ls = GetFirstCharIndexFromLine(line);
                    string text = Text;
                    int k = ls;
                    while (k < text.Length && k < SelectionStart && (text[k] == ' ' || text[k] == '\t')) k++;
                    SelectedText = string.Concat("\n", text.AsSpan(ls, k - ls));
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    /// <summary>Line numbers; the error line is marked red.</summary>
    sealed class Gutter : Control
    {
        readonly LuaEditor _ed;
        public Gutter(LuaEditor ed)
        {
            _ed = ed;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(37, 37, 42);
            ForeColor = Color.FromArgb(120, 120, 130);
            Cursor = Cursors.Arrow;
        }

        public void UpdateWidth()
        {
            var box = _ed._box;
            int lines = box.GetLineFromCharIndex(box.TextLength) + 1;
            int digits = Math.Max(3, lines.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
            int w = TextRenderer.MeasureText(new string('9', digits), box.Font).Width + 10;
            if (Math.Abs(w - Width) > 2) Width = w;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // click: select that line
            var box = _ed._box;
            int idx = box.GetCharIndexFromPosition(new Point(1, e.Y));
            int line = box.GetLineFromCharIndex(idx);
            _ed.GoToLine(line + 1, false);
            box.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var box = _ed._box;
            if (!box.IsHandleCreated) return;
            int count = box.GetLineFromCharIndex(box.TextLength) + 1;
            int line = box.GetLineFromCharIndex(box.GetCharIndexFromPosition(new Point(1, 1)));
            int lh = TextRenderer.MeasureText("0", box.Font).Height;
            int prevY = int.MinValue;
            int caret = box.GetLineFromCharIndex(box.SelectionStart);
            for (; line < count; line++)
            {
                int ci = box.GetFirstCharIndexFromLine(line);
                if (ci < 0) break;
                int y = box.GetPositionFromCharIndex(ci).Y;
                if (ci >= box.TextLength && line > 0 && y <= prevY) y = prevY + lh; // the empty last line
                if (y > Height) break;
                prevY = y;
                var rc = new Rectangle(0, y, Width - 6, lh);
                bool err = line + 1 == _ed._errorLine;
                if (err) using (var b = new SolidBrush(Color.FromArgb(150, 40, 40))) g.FillRectangle(b, 0, y, Width, lh);
                TextRenderer.DrawText(g, (line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), box.Font, rc, err ? Color.White : line == caret ? Color.FromArgb(200, 200, 200) : ForeColor,
                    TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.Top);
            }
        }
    }

    /// <summary>The RichEdit text object model document (tom.h); only Undo (suspend / resume) is called, the rest reserve vtable slots.</summary>
    [ComImport, Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface ITextDocument
    {
        void GetName(); void GetSelection(); void GetStoryCount(); void GetStoryRanges(); void GetSaved(); void SetSaved();
        void GetDefaultTabStop(); void SetDefaultTabStop(); void New(); void Open(); void Save();
        [PreserveSig] int Freeze(out int count);
        [PreserveSig] int Unfreeze(out int count);
        [PreserveSig] int BeginEditCollection();
        [PreserveSig] int EndEditCollection();
        [PreserveSig] int Undo(int count, out int done);
    }
}
