using NesCore.Branding;

namespace DocDiagrams;

/// <summary>A matrix diagram: a name column, then one column per feature with a mark in each cell (y: a check, p: a
/// diamond for "partly", -: a dash, anything else: the text itself), section bands between groups of rows.</summary>
sealed class TableLayout(Diagram d, Look look)
{
    readonly Table _t = d.Table!;
    readonly Look _look = look;
    readonly string _name = d.Name;
    float _x0, _y0, _nameW, _headH;
    readonly List<float> _colW = [];
    readonly List<List<string>> _headLines = [];
    public float Width, Bottom;
    public readonly List<string> Problems = [];
    const float RowH = 23, BandH = 25, MaxHead = 78;

    public void Run(float top = 0)
    {
        _x0 = Look.Margin;
        _y0 = top > 0 ? top : Look.Margin + _look.Title.LineHeight + 34;
        _nameW = Math.Max(_look.Small.Measure(_t.Corner), _t.Rows.Where(r => r.Cells != null).Select(r => _look.Small.Measure(r.Name)).DefaultIfEmpty(60).Max()) + 18;
        foreach (var (c, i) in _t.Columns.Select((c, i) => (c, i)))
        {
            var lines = _look.Header.Wrap(c, MaxHead);
            _headLines.Add(lines);
            float w = lines.Select(_look.Header.Measure).Max();
            foreach (var r in _t.Rows)
                if (r.Cells != null && r.Cells[i] is { Length: > 1 } text) w = Math.Max(w, _look.Small.Measure(text));
            _colW.Add(MathF.Ceiling(Math.Max(w, 22) + 12));
        }
        _headH = _headLines.Max(l => l.Count) * _look.Header.LineHeight + 10;
        Width = 2 * Look.Margin + _nameW + _colW.Sum();
        if (Width > Look.MaxWidth) throw new InvalidDataException($"{_name}: the table is {Width:0} pixels wide, more than {Look.MaxWidth}: split it");
        Width = Math.Max(Width, Math.Min(Look.MaxWidth, _look.Title.Measure(d.Title) + 2 * Look.Margin));
        Bottom = _y0 + _headH + _t.Rows.Sum(r => r.Cells == null ? BandH : RowH);
    }

    public void Paint(ISurface s)
    {
        float tableW = _nameW + _colW.Sum();
        // header
        float x = _x0 + _nameW;
        s.Text(_look.Header, _t.Corner, _x0 + 6, _y0 + _headH - 7 - _look.Header.LineHeight + _look.Header.Ascent, Look.Dim);
        for (int i = 0; i < _t.Columns.Count; i++)
        {
            var lines = _headLines[i];
            float y = _y0 + _headH - 7 - lines.Count * _look.Header.LineHeight;
            foreach (var l in lines)
            {
                s.Text(_look.Header, l, x + (_colW[i] - _look.Header.Measure(l)) / 2, y + _look.Header.Ascent, Look.Ink);
                y += _look.Header.LineHeight;
            }
            x += _colW[i];
        }
        s.Polygon(Painter.Rect(_x0, _y0 + _headH - 1, tableW, 1.5f), Theme.Edge);
        float ry = _y0 + _headH;
        int stripe = 0;
        foreach (var (name, cells) in _t.Rows)
        {
            if (cells == null)
            {
                s.Polygon(Painter.Rect(_x0, ry, tableW, BandH), Look.TableBand);
                s.Text(_look.Header, name, _x0 + 6, ry + (BandH - _look.Header.LineHeight) / 2 + _look.Header.Ascent, Theme.Cyan);
                ry += BandH;
                stripe = 0;
                continue;
            }
            if (stripe++ % 2 == 1) s.Polygon(Painter.Rect(_x0, ry, tableW, RowH), Look.TableStripe);
            float ty = ry + (RowH - _look.Small.LineHeight) / 2 + _look.Small.Ascent;
            s.Text(_look.Small, name, _x0 + 6, ty, Look.Ink);
            float cx = _x0 + _nameW;
            for (int i = 0; i < cells.Length; i++)
            {
                float mx = cx + _colW[i] / 2, my = ry + RowH / 2;
                switch (cells[i])
                {
                    case "y": Check(s, mx, my); break;
                    case "p": Partial(s, mx, my); break;
                    case "-": No(s, mx, my); break;
                    case "": break;
                    default: s.Text(_look.Small, cells[i], mx - _look.Small.Measure(cells[i]) / 2, ty, Look.Ink); break;
                }
                cx += _colW[i];
            }
            ry += RowH;
        }
        // column rules
        float lx = _x0 + _nameW;
        for (int i = 0; i <= _colW.Count; i++)
        {
            s.Polygon(Painter.Rect(lx - 0.5f, _y0 + _headH, 1, ry - _y0 - _headH), Theme.Rim);
            if (i < _colW.Count) lx += _colW[i];
        }
    }

    /// <summary>"Yes": a check mark.</summary>
    public static void Check(ISurface s, float cx, float cy) =>
        s.Polygon([(cx - 6, cy - 0.5f), (cx - 4, cy - 2.5f), (cx - 1.5f, cy), (cx + 4.5f, cy - 6), (cx + 6.5f, cy - 4), (cx - 1.5f, cy + 4)], Theme.Green);

    /// <summary>"Partly": a hollow diamond.</summary>
    public static void Partial(ISurface s, float cx, float cy) =>
        s.Ring([(cx, cy - 6), (cx + 6, cy), (cx, cy + 6), (cx - 6, cy)], [(cx, cy - 3), (cx + 3, cy), (cx, cy + 3), (cx - 3, cy)], Theme.Amber);

    /// <summary>"No": a short dash.</summary>
    public static void No(ISurface s, float cx, float cy) => s.Polygon(Painter.Rect(cx - 5, cy - 1, 10, 2), Look.Muted);
}
