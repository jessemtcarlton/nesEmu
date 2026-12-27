using NesCore.Help;

namespace NesEmu.Controls;

// Layout: the page's blocks become positioned pieces of text, boxes and pictures, in device pixels, once per page and width.
public sealed partial class HelpView
{
    /// <summary>A piece of text on a line.</summary>
    sealed record Frag(Rectangle R, string Text, Font Font, Color Color, int Link, bool Code);
    /// <summary>A filled or outlined rectangle (code block, table cell, rule).</summary>
    sealed record Box(Rectangle R, Color Fill, Color Border);
    sealed record Pic(Rectangle R, Image Image);
    /// <summary>A code block's area and text (right-click copies it).</summary>
    sealed record CodeArea(Rectangle R, string Text);

    /// <summary>The fonts of one kind of text: plain, bold, italic, bold italic and code.</summary>
    sealed record Fonts(Font Plain, Font Bold, Font Italic, Font BoldItalic, Font Code, Color Ink, Color Strong);

    /// <summary>A run cut at its spaces: a word (or part of one) or the spaces after it.</summary>
    readonly record struct Piece(string Text, Font Font, Color Color, int Link, bool Code, bool Space);

    readonly List<Frag> _frags = [];
    readonly List<Box> _boxes = [];
    readonly List<Pic> _pics = [];
    readonly List<CodeArea> _codes = [];
    readonly List<string> _linkHrefs = [];
    readonly Dictionary<string, int> _anchorY = new(StringComparer.Ordinal);
    readonly Dictionary<(Font, string), Size> _measure = [];
    int _laidOutWidth = -1, _contentRight;
    Graphics? _g;

    const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.Top | TextFormatFlags.Left;

    int D(int logical) => LogicalToDeviceUnits(logical);

    Size Measure(string text, Font font)
    {
        if (_measure.TryGetValue((font, text), out var s)) return s;
        s = TextRenderer.MeasureText(_g!, text, font, new Size(int.MaxValue, int.MaxValue), Flags);
        return _measure[(font, text)] = s;
    }

    /// <summary>A font's ascent in pixels at the current size, for putting different fonts on one baseline.</summary>
    /// <summary>The font's size in device pixels (one em).</summary>
    float Em(Font f) => f.SizeInPoints * DeviceDpi / 72f;

    /// <summary>The distance from one line's baseline to the next: the bundled faces' line cells are about 1.8 em high,
    /// so a line takes 0.8 of its cell (about 1.45 em), which reads as normal body text.</summary>
    int Advance(Font f) => (int)Math.Round(Measure("Ag", f).Height * 0.8);

    /// <summary>The band a fragment's letters fill (from above the capitals to below the descenders), for the code background,
    /// the focus ring and the underline.</summary>
    Rectangle InkBand(Frag f)
    {
        float em = Em(f.Font);
        int baseline = f.R.Y + Ascent(f.Font);
        int top = baseline - (int)Math.Round(em * 0.95);
        return new Rectangle(f.R.X, top, f.R.Width, baseline + (int)Math.Round(em * 0.32) - top);
    }

    /// <summary>Space beside inline code, inside its background.</summary>
    int CodePad => D(3);

    int Ascent(Font f)
    {
        var fam = f.FontFamily;
        int em = fam.GetEmHeight(f.Style), lineSp = fam.GetLineSpacing(f.Style);
        int h = Measure("Ag", f).Height;
        return lineSp > 0 && em > 0 ? (int)Math.Round(h * (double)fam.GetCellAscent(f.Style) / lineSp) : h * 4 / 5;
    }

    void LayoutPage()
    {
        _frags.Clear(); _boxes.Clear(); _pics.Clear(); _codes.Clear(); _linkHrefs.Clear(); _anchorY.Clear();
        int width = Math.Max(D(240), ClientSize.Width - (VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth));
        _laidOutWidth = ClientSize.Width;
        if (_page == null) { AutoScrollMinSize = Size.Empty; return; }
        using var g = CreateGraphics();
        _g = g;
        try
        {
            int pad = D(20), x = pad, w = Math.Min(width - 2 * pad, D(MaxTextWidth));
            _contentRight = x + w;
            int y = D(14);
            bool first = true;
            foreach (var b in _page.Blocks)
            {
                y = Block(b, x, w, y, first, 0);
                first = false;
            }
            AutoScrollMinSize = new Size(_contentRight + pad, y + D(40));
        }
        finally { _g = null; }
    }

    /// <summary>The widest a line of text gets (logical pixels): long lines are hard to read on a wide window.</summary>
    const int MaxTextWidth = 980;

    Fonts BodyFonts() => new(Theme.Font(FontRole.Body, 10f), Theme.Font(FontRole.Semi, 10f), ItalicFont(10f), Theme.Font(FontRole.Display, 10f),
        Theme.Font(FontRole.Mono, 9f), Theme.Ink, Theme.Hot);

    static Fonts Heading(int level)
    {
        float size = level switch { 1 => 18f, 2 => 14f, 3 => 12f, _ => 10.5f };
        var f = Theme.Font(FontRole.Title, size);
        return new Fonts(f, f, f, f, Theme.Font(FontRole.Mono, size * 0.9f), Theme.Ink, Theme.Ink);
    }

    static Fonts HeaderCellFonts() => new(Theme.Font(FontRole.Semi, 9.5f), Theme.Font(FontRole.Semi, 9.5f), Theme.Font(FontRole.Display, 9.5f),
        Theme.Font(FontRole.Display, 9.5f), Theme.Font(FontRole.Mono, 8.5f), Theme.Ink, Theme.Ink);

    Fonts CellFonts() => new(Theme.Font(FontRole.Body, 9.5f), Theme.Font(FontRole.Semi, 9.5f), ItalicFont(9.5f), Theme.Font(FontRole.Display, 9.5f),
        Theme.Font(FontRole.Mono, 8.5f), Theme.Ink, Theme.Hot);

    static readonly Dictionary<float, Font> _italic = [];

    /// <summary>Italics: the bundled body face has no italic (GDI+ refuses to slant a private font), so emphasis is in Segoe UI
    /// Italic at the same size; bold italic uses the bundled Chakra Petch Bold Italic.</summary>
    static Font ItalicFont(float size)
    {
        if (!_italic.TryGetValue(size, out var f)) _italic[size] = f = new Font("Segoe UI", size, FontStyle.Italic, GraphicsUnit.Point);
        return f;
    }

    int Block(HelpBlock b, int x, int w, int y, bool first, int depth)
    {
        int para = D(depth > 0 ? 4 : 10);
        switch (b)
        {
            case HelpBlock.Heading h:
            {
                int top = first ? y : y + D(h.Level switch { 1 => 8, 2 => 22, 3 => 16, _ => 12 });
                if (h.Anchor.Length > 0) _anchorY.TryAdd(h.Anchor, Math.Max(0, top - D(8)));
                int bottom = Inline(h.Text, x, w, top, Heading(h.Level));
                if (h.Level <= 2)
                {
                    _boxes.Add(new Box(new Rectangle(x, bottom + D(4), w, Math.Max(1, D(1))), Theme.Rim, Color.Empty));
                    bottom += D(6);
                }
                return bottom + D(8);
            }
            case HelpBlock.Paragraph p:
                return Inline(p.Text, x, w, y, BodyFonts()) + para;
            case HelpBlock.CodeBlock c:
            {
                var font = Theme.Font(FontRole.Mono, 9f);
                int pad = D(10), lineH = Measure("Ag", font).Height + D(2);
                var lines = c.Text.Split('\n');
                int widest = lines.Max(l => l.Length == 0 ? 0 : Measure(l, font).Width);
                int boxW = Math.Max(w, widest + 2 * pad), boxH = lines.Length * lineH + 2 * pad - D(2);
                var r = new Rectangle(x, y, boxW, boxH);
                _boxes.Add(new Box(r, Theme.Night, Theme.Rim));
                _codes.Add(new CodeArea(r, c.Text));
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Length > 0)
                        _frags.Add(new Frag(new Rectangle(new Point(x + pad, y + pad + i * lineH), Measure(lines[i], font)), lines[i], font, Theme.Ink, -1, false));
                _contentRight = Math.Max(_contentRight, r.Right);
                return r.Bottom + para + D(2);
            }
            case HelpBlock.ItemList l:
            {
                var fonts = BodyFonts();
                int indent = D(24);
                for (int k = 0; k < l.Items.Count; k++)
                {
                    string marker = l.Ordered ? (l.Start + k).ToString(System.Globalization.CultureInfo.InvariantCulture) + "." : (depth % 3) switch { 0 => "\u2022", 1 => "\u25E6", _ => "\u25AA" };
                    var size = Measure(marker, fonts.Plain);
                    int mx = x + indent - D(8) - size.Width;
                    int itemTop = y;
                    bool firstInItem = true;
                    foreach (var ib in l.Items[k])
                    {
                        int before = y;
                        y = Block(ib, x + indent, w - indent, y, firstInItem, depth + 1);
                        if (firstInItem)
                        {
                            // the marker on the first line of the item's first block
                            int ascentGap = ib is HelpBlock.Paragraph ? 0 : D(2);
                            _frags.Add(new Frag(new Rectangle(new Point(mx, before + ascentGap), size), marker, fonts.Plain, l.Ordered ? Theme.Dim : Theme.Cyan, -1, false));
                        }
                        firstInItem = false;
                    }
                    if (y == itemTop) y += Measure("Ag", fonts.Plain).Height; // an empty item still takes its line
                }
                return y + (depth == 0 ? D(6) : 0);
            }
            case HelpBlock.Table t:
                return Table(t, x, w, y) + D(12);
            case HelpBlock.Picture pic:
            {
                var img = _page == null || _library == null ? null : PictureFor?.Invoke(_library.Resolve(_page.Path, pic.Source).Path);
                if (img == null)
                    return Inline([new HelpRun { Text = "[picture: " + pic.Alt + "]", Style = HelpStyle.Italic }], x, w, y, BodyFonts()) + para;
                // the screenshots are at their pixel size; larger than the column they are scaled down to fit
                int iw = img.Width, ih = img.Height;
                if (iw > w - D(2)) { ih = (int)((long)ih * (w - D(2)) / iw); iw = w - D(2); }
                var r = new Rectangle(x + D(1), y + D(1), iw, ih);
                _boxes.Add(new Box(Rectangle.Inflate(r, D(1), D(1)), Color.Empty, Theme.Rim));
                _pics.Add(new Pic(r, img));
                int bottom = r.Bottom + D(4);
                bottom = Inline([new HelpRun { Text = pic.Alt }], x, w, bottom, BodyFonts() with { Plain = ItalicFont(9f), Ink = Theme.Dim }) + para;
                return bottom;
            }
            case HelpBlock.Rule:
                _boxes.Add(new Box(new Rectangle(x, y + D(8), w, Math.Max(1, D(1))), Theme.Rim, Color.Empty));
                return y + D(18);
        }
        return y;
    }

    /// <summary>The runs cut into words and spaces, each with its font, colour and link number.</summary>
    List<Piece> Pieces(IReadOnlyList<HelpRun> runs, Fonts f, bool links)
    {
        var pieces = new List<Piece>();
        string? lastHref = null;
        int link = -1;
        foreach (var r in runs)
        {
            if (links && r.Link != null)
            {
                // one number per link: the runs of one link (text, then bold text) share it
                if (r.Link != lastHref || link < 0) { _linkHrefs.Add(r.Link); link = _linkHrefs.Count - 1; }
            }
            else link = -1;
            lastHref = r.Link;
            var font = r.Code ? f.Code : r.Bold && r.Italic ? f.BoldItalic : r.Bold ? f.Bold : r.Italic ? f.Italic : f.Plain;
            var color = link >= 0 ? Theme.Cyan : r.Bold && !r.Code ? f.Strong : f.Ink;
            string s = r.Text;
            int i = 0;
            while (i < s.Length)
            {
                int j = i;
                bool space = s[i] == ' ';
                while (j < s.Length && (s[j] == ' ') == space) j++;
                pieces.Add(new Piece(s[i..j], font, color, link, r.Code, space));
                i = j;
            }
        }
        return pieces;
    }

    /// <summary>Lays out a paragraph's runs from (x, y) in a column <paramref name="w"/> wide; returns the bottom.</summary>
    int Inline(IReadOnlyList<HelpRun> runs, int x, int w, int y, Fonts f) => Place(Pieces(runs, f, true), x, w, y, f.Plain);

    int Place(List<Piece> pieces, int x, int w, int y, Font baseFont)
    {
        var line = new List<(Piece P, int X, Size S)>();
        int cx = x, right = x + w, pendingSpace = 0;
        Piece? spacePiece = null;
        int lineGap = D(1);
        void Flush()
        {
            if (line.Count == 0) { y += Advance(baseFont) + lineGap; return; }
            int asc = line.Max(l => Ascent(l.P.Font)), height = Math.Max(line.Max(l => Advance(l.P.Font)), Advance(baseFont));
            foreach (var (p, px, s) in line)
                _frags.Add(new Frag(new Rectangle(px, y + asc - Ascent(p.Font), s.Width, s.Height), p.Text, p.Font, p.Color, p.Link, p.Code));
            _contentRight = Math.Max(_contentRight, line.Max(l => l.X + l.S.Width));
            y += height + lineGap;
            line.Clear();
            cx = x;
        }
        int i = 0;
        while (i < pieces.Count)
        {
            var p = pieces[i];
            if (p.Space)
            {
                if (line.Count > 0) { pendingSpace = Measure(p.Text.Replace(' ', '\u00A0'), p.Font).Width; spacePiece = p; }
                i++;
                continue;
            }
            int j = i, unit = 0;
            for (; j < pieces.Count && !pieces[j].Space; j++) unit += Measure(pieces[j].Text, pieces[j].Font).Width;
            if (line.Count > 0 && cx + pendingSpace + unit > right) { Flush(); pendingSpace = 0; spacePiece = null; }
            if (line.Count > 0 && pendingSpace > 0)
            {
                // a space inside code or a link is drawn (the code background and the underline run through it)
                if (spacePiece is { } sp && (sp.Code || sp.Link >= 0) && pieces[i].Link == sp.Link && pieces[i].Code == sp.Code)
                    line.Add((sp with { Text = new string('\u00A0', sp.Text.Length) }, cx, new Size(pendingSpace, Measure("Ag", sp.Font).Height)));
                cx += pendingSpace;
            }
            pendingSpace = 0;
            spacePiece = null;
            for (; i < j; i++)
            {
                var q = pieces[i];
                var s = Measure(q.Text, q.Font);
                if (cx + s.Width > right && s.Width > w)
                {
                    // one word wider than the column (a long path or address): broken where it must be
                    string rest = q.Text;
                    while (rest.Length > 0)
                    {
                        int fit = Fit(rest, q.Font, right - cx);
                        if (fit == 0 && line.Count > 0) { Flush(); continue; }
                        fit = Math.Max(1, fit);
                        var part = q with { Text = rest[..fit] };
                        var ps = Measure(part.Text, q.Font);
                        line.Add((part, cx, ps));
                        cx += ps.Width;
                        rest = rest[fit..];
                        if (rest.Length > 0) Flush();
                    }
                    continue;
                }
                if (cx + s.Width > right && line.Count > 0) Flush(); // the rest of a unit that runs over: on the next line
                if (q.Code && (line.Count == 0 || !line[^1].P.Code)) cx += CodePad; // room inside the code background
                line.Add((q, cx, s));
                cx += s.Width;
                if (q.Code && (i + 1 >= pieces.Count || !pieces[i + 1].Code)) cx += CodePad;
            }
        }
        if (line.Count > 0) Flush();
        // the last line's letters reach below its advance (the cell is taller): the block ends under them
        return y - lineGap + (int)Math.Round(Em(baseFont) * 0.25);
    }

    /// <summary>How many characters of <paramref name="s"/> fit in <paramref name="width"/> pixels.</summary>
    int Fit(string s, Font f, int width)
    {
        int lo = 0, hi = s.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Measure(s[..mid], f).Width <= width) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// <summary>The widest word and the width on one line of a cell's text.</summary>
    (int Min, int Max) Widths(List<Piece> pieces)
    {
        int min = 0, total = 0, unit = 0;
        foreach (var p in pieces)
        {
            int pw = Measure(p.Space ? p.Text.Replace(' ', '\u00A0') : p.Text, p.Font).Width;
            total += pw;
            if (p.Space) { min = Math.Max(min, unit); unit = 0; }
            else unit += pw;
        }
        return (Math.Max(min, unit), total);
    }

    int Table(HelpBlock.Table t, int x, int w, int y)
    {
        int cols = t.Header.Count;
        if (cols == 0) return y;
        int pad = D(7), border = Math.Max(1, D(1));
        var rows = new List<(IReadOnlyList<IReadOnlyList<HelpRun>> Cells, Fonts F, bool Head)> { (t.Header, HeaderCellFonts(), true) };
        rows.AddRange(t.Rows.Select(r => (r, CellFonts(), false)));
        // the links are numbered in reading order when the cells are placed, so the widths are measured without them
        int keep = _linkHrefs.Count;
        var min = new int[cols];
        var max = new int[cols];
        foreach (var (cells, f, _) in rows)
            for (int c = 0; c < cols; c++)
            {
                var (mn, mx) = Widths(Pieces(c < cells.Count ? cells[c] : [], f, false));
                min[c] = Math.Max(min[c], mn + 2 * pad);
                max[c] = Math.Max(max[c], mx + 2 * pad);
            }
        _linkHrefs.RemoveRange(keep, _linkHrefs.Count - keep);
        int avail = w - (cols + 1) * border;
        var colW = new int[cols];
        if (max.Sum() <= avail) Array.Copy(max, colW, cols);
        else if (min.Sum() >= avail) Array.Copy(min, colW, cols);
        else
        {
            double extra = avail - min.Sum(), spread = Math.Max(1, max.Sum() - min.Sum());
            for (int c = 0; c < cols; c++) colW[c] = min[c] + (int)(extra * (max[c] - min[c]) / spread);
        }
        int tableW = colW.Sum() + (cols + 1) * border;
        int top = y;
        foreach (var (cells, f, head) in rows)
        {
            int cx = x + border, bottom = y + pad;
            int boxStart = _boxes.Count;
            for (int c = 0; c < cols; c++)
            {
                var runs = c < cells.Count ? cells[c] : [];
                int cellBottom = runs.Count == 0 ? y + pad : Place(Pieces(runs, f, true), cx + pad, colW[c] - 2 * pad, y + border + pad, f.Plain);
                bottom = Math.Max(bottom, cellBottom);
                cx += colW[c] + border;
            }
            int rowH = bottom + pad - y;
            cx = x + border;
            for (int c = 0; c < cols; c++)
            {
                _boxes.Insert(boxStart++, new Box(new Rectangle(cx, y + border, colW[c], rowH - border), head ? Theme.Raised : Theme.Night, Color.Empty));
                cx += colW[c] + border;
            }
            y += rowH;
        }
        // the grid: one rim-coloured rectangle under the cells, showing through the gaps between them
        _boxes.Insert(_boxes.Count - rows.Count * cols, new Box(new Rectangle(x, top, tableW, y - top + border), Theme.Rim, Color.Empty));
        _contentRight = Math.Max(_contentRight, x + tableW);
        return y + border;
    }
}
