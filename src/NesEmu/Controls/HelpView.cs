using System.Text;
using NesCore.Help;

namespace NesEmu.Controls;

/// <summary>
/// Draws a help page (<see cref="HelpPage"/>, the platform-neutral model of NesCore.Help) in the Night Drive theme: headings,
/// paragraphs with bold, italic and code, code blocks, nested lists, tables, pictures and links. Links are cyan and
/// underlined; Tab and Shift+Tab move between them, Enter or a click follows one (<see cref="LinkClicked"/>). The arrow keys,
/// Page Up / Down, Home / End, Space and the wheel scroll. Right-click copies a code block, a link's address or the page.
/// </summary>
public sealed partial class HelpView : ScrollableControl
{
    HelpPage? _page;
    HelpLibrary? _library;
    int _hover = -1, _focus = -1;
    readonly ContextMenuStrip _menu = new();
    readonly ToolStripMenuItem _copyCode = new("Copy code"), _copyLink = new("Copy link address"), _copyPage = new("Copy page text");
    string? _menuCode, _menuLink;

    /// <summary>A link was followed: its target as written on the page.</summary>
    public event Action<string>? LinkClicked;
    /// <summary>The pointer or the focus moved onto a link (its target as written) or off every link (null).</summary>
    public event Action<string?>? LinkHovered;
    /// <summary>The picture for a path under docs/site, or null (the form decodes and keeps them).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, Image?>? PictureFor { get; set; }

    public HelpView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        AutoScroll = true;
        BackColor = Theme.Void;
        ForeColor = Theme.Ink;
        _menu.Items.AddRange(new ToolStripItem[] { _copyCode, _copyLink, _copyPage });
        _copyCode.Click += (_, _) => Copy(_menuCode);
        _copyLink.Click += (_, _) => Copy(_menuLink);
        _copyPage.Click += (_, _) => Copy(PageText());
        ContextMenuStrip = _menu;
        _menu.Opening += (_, _) =>
        {
            var p = PointToClient(Cursor.Position);
            var at = new Point(p.X - AutoScrollPosition.X, p.Y - AutoScrollPosition.Y);
            _menuCode = _codes.FirstOrDefault(c => c.R.Contains(at))?.Text;
            int link = LinkAt(p);
            _menuLink = link >= 0 ? _linkHrefs[link] : null;
            _copyCode.Visible = _menuCode != null;
            _copyLink.Visible = _menuLink != null;
        };
    }

    /// <summary>The page shown, or null.</summary>
    public HelpPage? Page => _page;

    /// <summary>The links on the page, in reading order (selftest).</summary>
    internal IReadOnlyList<string> LinkTargets => _linkHrefs;

    /// <summary>How far down the page is scrolled, in pixels.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ScrollY
    {
        get => -AutoScrollPosition.Y;
        set => AutoScrollPosition = new Point(-AutoScrollPosition.X, Math.Max(0, value));
    }

    /// <summary>Shows a page, at the heading <paramref name="anchor"/> when it has one ("" = the top).</summary>
    public void ShowPage(HelpLibrary library, HelpPage page, string anchor)
    {
        _library = library;
        _page = page;
        _hover = _focus = -1;
        _measure.Clear();
        AutoScrollPosition = Point.Empty;
        LayoutPage();
        if (anchor.Length > 0) ScrollToAnchor(anchor);
        Invalidate();
    }

    /// <summary>Scrolls a heading to the top of the view; false when the page has no such heading.</summary>
    public bool ScrollToAnchor(string anchor)
    {
        if (!_anchorY.TryGetValue(anchor, out int y)) return false;
        AutoScrollPosition = new Point(0, y);
        Invalidate();
        return true;
    }

    /// <summary>Whether the page has a heading with this anchor (laid out).</summary>
    public bool HasAnchor(string anchor) => _anchorY.ContainsKey(anchor);

    /// <summary>How many pictures the laid-out page shows (pictures that failed to load are not counted).</summary>
    public int PictureCount => _pics.Count;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkControlTheme(this, "DarkMode_Explorer"); // dark scroll bars
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_page != null && ClientSize.Width != _laidOutWidth && ClientSize.Width > 0)
        {
            // keep the same text at the top while the lines re-wrap
            double at = AutoScrollMinSize.Height > 0 ? (double)ScrollY / AutoScrollMinSize.Height : 0;
            LayoutPage();
            ScrollY = (int)(at * AutoScrollMinSize.Height);
            Invalidate();
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        _measure.Clear();
        if (_page != null) LayoutPage();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Void);
        int ox = AutoScrollPosition.X, oy = AutoScrollPosition.Y;
        var clip = e.ClipRectangle;
        clip.Offset(-ox, -oy);
        foreach (var b in _boxes)
        {
            if (!b.R.IntersectsWith(clip)) continue;
            var r = b.R with { X = b.R.X + ox, Y = b.R.Y + oy };
            if (!b.Fill.IsEmpty) { using var br = new SolidBrush(b.Fill); g.FillRectangle(br, r); }
            if (!b.Border.IsEmpty) { using var pen = new Pen(b.Border); g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1); }
        }
        foreach (var p in _pics)
        {
            if (!p.R.IntersectsWith(clip)) continue;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(p.Image, p.R with { X = p.R.X + ox, Y = p.R.Y + oy });
        }
        using var code = new SolidBrush(Theme.Raised);
        using var under = new Pen(Theme.Cyan, Math.Max(1, D(1)));
        using var hoverUnder = new Pen(Theme.Hot, Math.Max(1, D(1)));
        var shift = new Size(ox, oy);
        // inline code first, one background per run of code on a line, so it never covers the letters beside it
        for (int i = 0; i < _frags.Count; i++)
        {
            if (!_frags[i].Code) continue;
            int j = i;
            while (j + 1 < _frags.Count && _frags[j + 1].Code && _frags[j + 1].R.Y == _frags[i].R.Y) j++;
            var band = Rectangle.Union(InkBand(_frags[i]), InkBand(_frags[j]));
            band = Rectangle.FromLTRB(band.Left - CodePad, band.Top, band.Right + CodePad, band.Bottom);
            if (band.IntersectsWith(clip)) g.FillRectangle(code, band with { Location = band.Location + shift });
            i = j;
        }
        foreach (var f in _frags)
        {
            if (!f.R.IntersectsWith(clip)) continue;
            bool hot = f.Link >= 0 && (f.Link == _hover || f.Link == _focus);
            TextRenderer.DrawText(g, f.Text, f.Font, f.R.Location + shift, hot ? Theme.Hot : f.Color, Flags);
        }
        // one underline per link per line, through the spaces between its words
        for (int i = 0; i < _frags.Count; i++)
        {
            var f = _frags[i];
            if (f.Link < 0) continue;
            int j = i;
            while (j + 1 < _frags.Count && _frags[j + 1].Link == f.Link && _frags[j + 1].R.Y == f.R.Y) j++;
            var band = Rectangle.Union(InkBand(f), InkBand(_frags[j]));
            int uy = f.R.Y + Ascent(f.Font) + Math.Max(D(2), (int)Math.Round(Em(f.Font) * 0.16)) + oy;
            if (band.IntersectsWith(clip))
            {
                bool hot = f.Link == _hover || f.Link == _focus;
                g.DrawLine(hot ? hoverUnder : under, band.Left + ox, uy, band.Right - 1 + ox, uy);
            }
            i = j;
        }
        if (_focus >= 0 && Focused)
        {
            using var ring = new Pen(Theme.Cyan, Math.Max(1, D(2)));
            foreach (var f in _frags.Where(f => f.Link == _focus))
                g.DrawRectangle(ring, Rectangle.Inflate(InkBand(f) with { Location = InkBand(f).Location + shift }, D(2), D(1)));
        }
    }

    int LinkAt(Point client)
    {
        var at = new Point(client.X - AutoScrollPosition.X, client.Y - AutoScrollPosition.Y);
        foreach (var f in _frags)
            if (f.Link >= 0 && Rectangle.Inflate(f.R, 0, D(1)).Contains(at)) return f.Link;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int link = LinkAt(e.Location);
        if (link == _hover) return;
        _hover = link;
        Cursor = link >= 0 ? Cursors.Hand : Cursors.Default;
        LinkHovered?.Invoke(link >= 0 ? _linkHrefs[link] : null);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        _hover = -1;
        LinkHovered?.Invoke(null);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        int link = LinkAt(e.Location);
        if (link >= 0) Follow(link);
    }

    void Follow(int link)
    {
        if (link >= 0 && link < _linkHrefs.Count) LinkClicked?.Invoke(_linkHrefs[link]);
    }

    /// <summary>Selftest: follows the n-th link of the page.</summary>
    internal void FollowForTest(int link) => Follow(link);

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End
        || base.IsInputKey(keyData);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Focused && keyData is Keys.Tab or (Keys.Tab | Keys.Shift))
        {
            // Tab walks the links; past the last (or before the first) it leaves the page as usual
            int next = _focus + (keyData == Keys.Tab ? 1 : -1);
            if (_focus < 0 && keyData != Keys.Tab) next = -1;
            if (next >= 0 && next < _linkHrefs.Count && FirstFrag(next) is { } f)
            {
                _focus = next;
                ScrollIntoView(f.R);
                LinkHovered?.Invoke(_linkHrefs[next]);
                Invalidate();
                return true;
            }
            _focus = -1;
            Invalidate();
        }
        if (Focused && keyData is Keys.Enter && _focus >= 0) { Follow(_focus); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    Frag? FirstFrag(int link) => _frags.FirstOrDefault(f => f.Link == link);

    void ScrollIntoView(Rectangle r)
    {
        int top = ScrollY, h = ClientSize.Height;
        if (r.Top < top + D(10)) ScrollY = r.Top - D(30);
        else if (r.Bottom > top + h - D(10)) ScrollY = r.Bottom - h + D(30);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int line = D(40), page = Math.Max(line, ClientSize.Height - D(40));
        int? to = e.KeyCode switch
        {
            Keys.Down => ScrollY + line,
            Keys.Up => ScrollY - line,
            Keys.PageDown or Keys.Space when !e.Shift => ScrollY + page,
            Keys.PageUp => ScrollY - page,
            Keys.Space when e.Shift => ScrollY - page,
            Keys.Home => 0,
            Keys.End => AutoScrollMinSize.Height,
            _ => null,
        };
        if (to is int y) { ScrollY = y; Invalidate(); e.Handled = true; }
        if (e.Control && e.KeyCode == Keys.C) { Copy(PageText()); e.Handled = true; }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    /// <summary>The page as plain text: paragraphs, list items, table rows (cells tab-separated) and code.</summary>
    public string PageText()
    {
        var sb = new StringBuilder();
        void Blocks(IEnumerable<HelpBlock> blocks, string indent)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case HelpBlock.Heading h: sb.Append(indent).AppendLine(HelpRun.Plain(h.Text)).AppendLine(); break;
                    case HelpBlock.Paragraph p: sb.Append(indent).AppendLine(HelpRun.Plain(p.Text)).AppendLine(); break;
                    case HelpBlock.CodeBlock c: sb.AppendLine(c.Text.Replace("\n", Environment.NewLine, StringComparison.Ordinal)).AppendLine(); break;
                    case HelpBlock.Picture pic: sb.Append(indent).AppendLine("[" + pic.Alt + "]").AppendLine(); break;
                    case HelpBlock.ItemList l:
                        for (int k = 0; k < l.Items.Count; k++)
                        {
                            sb.Append(indent).Append(l.Ordered ? (l.Start + k).ToString(System.Globalization.CultureInfo.InvariantCulture) + ". " : "- ");
                            int mark = sb.Length;
                            Blocks(l.Items[k], indent + "  ");
                            // the item's first line follows its marker
                            if (sb.Length > mark + indent.Length + 2 && sb.ToString(mark, indent.Length + 2) == indent + "  ") sb.Remove(mark, indent.Length + 2);
                        }
                        break;
                    case HelpBlock.Table t:
                        sb.AppendLine(string.Join("\t", t.Header.Select(HelpRun.Plain)));
                        foreach (var row in t.Rows) sb.AppendLine(string.Join("\t", row.Select(HelpRun.Plain)));
                        sb.AppendLine();
                        break;
                }
            }
        }
        if (_page != null) Blocks(_page.Blocks, "");
        return sb.ToString();
    }

    static void Copy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { } // the clipboard is busy in another program: nothing copied
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
    }
}
