namespace DocDiagrams;

/// <summary>Draws a laid-out diagram (or a table) on a surface: the panel, title, groups, buses, boxes, arrows, labels, the
/// legend and the sources line.</summary>
sealed class Painter(Diagram d, Look look)
{
    readonly Diagram _d = d;
    readonly Look _look = look;
    Layout? _layout;
    TableLayout? _table;
    float _legendY, _sourcesY;
    List<(float X, float Y, string Kind, string Text, int Mark)> _legend = [];
    List<string> _sourceLines = [];
    public int Width, Height;
    public IEnumerable<string> Problems
    {
        get
        {
            var list = (_layout?.Problems() ?? _table?.Problems ?? []).ToList();
            if (_look.Subtitle.Measure(_d.Subtitle) > Width - 2 * Look.Margin)
                list.Add($"{_d.Name}: the subtitle is wider than the picture: shorten it");
            return list;
        }
    }

    /// <summary>Lays everything out and fixes the picture's size.</summary>
    public void Prepare()
    {
        float contentBottom, width;
        if (_d.Table != null)
        {
            _table = new TableLayout(_d, _look);
            _table.Run();
            width = _table.Width; contentBottom = _table.Bottom;
        }
        else
        {
            _layout = new Layout(_d, _look);
            _layout.Run();
            width = _layout.Width; contentBottom = _layout.ContentBottom;
        }
        Width = (int)MathF.Ceiling(width);
        _legendY = contentBottom + 18;
        LayoutLegend();
        float y = _legend.Count > 0 ? _legend.Max(l => l.Y) + 22 : _legendY;
        _sourcesY = y;
        string src = "Source: " + string.Join("; ", _d.Sources.Select(x => x.TrimEnd(',', ';', ' ')));
        _sourceLines = _look.SmallMono.Wrap(src, Width - 2 * Look.Margin);
        Height = (int)MathF.Ceiling(_sourcesY + _sourceLines.Count * _look.SmallMono.LineHeight + Look.Margin - 6);
    }

    void LayoutLegend()
    {
        var entries = new List<(string Kind, string Text, int Mark)>();
        string? Words(string key, string fallback) =>
            _d.Legend.TryGetValue(key, out var t) ? (t == "-" ? null : t) : fallback;
        if (_table != null)
        {
            var used = _d.Table!.Rows.Where(r => r.Cells != null).SelectMany(r => r.Cells!).ToHashSet(StringComparer.Ordinal);
            if (used.Contains("y") && Words("y", "yes") is { } y) entries.Add(("service", y, 1));
            if (used.Contains("p") && Words("p", "partly") is { } p) entries.Add(("memory", p, 2));
            if (used.Contains("-") && Words("-", "no") is { } n) entries.Add(("plain", n, 3));
        }
        else
        {
            var kinds = _d.AllNodes().Where(n => n.Type != NodeType.Group || true).Select(n => n.Kind).ToHashSet(StringComparer.Ordinal);
            foreach (var k in Diagram.Kinds)
            {
                if (k == "plain" || !kinds.Contains(k)) continue;
                if (Words(k, Look.KindName(k)) is { } t) entries.Add((k, t, 0));
            }
            if (_d.AllNodes().Any(n => n.Shared) && Words("shared", "dashed outline: shared with other cores") is { } s) entries.Add(("plain", s, 4));
            if (_d.Edges.Any(e => e.Dashed) && _d.Legend.TryGetValue("dashed", out var dt)) entries.Add(("plain", dt, 5));
        }
        float x = Look.Margin, yy = _legendY;
        foreach (var (k, t, m) in entries)
        {
            float w = 22 + _look.Small.Measure(t) + 18;
            if (x + w > Width - Look.Margin && x > Look.Margin) { x = Look.Margin; yy += 20; }
            _legend.Add((x, yy, k, t, m));
            x += w;
        }
    }

    public void Paint(ISurface s)
    {
        s.Polygon(Rect(0, 0, Width, Height), Look.Background);
        s.Ring(Rect(0, 0, Width, Height), Rect(1, 1, Width - 2, Height - 2), Look.Frame);
        float y = Look.Margin;
        s.Text(_look.Title, _d.Title, Look.Margin, y + _look.Title.Ascent, Look.Ink);
        y += _look.Title.LineHeight;
        if (_d.Subtitle.Length > 0) s.Text(_look.Subtitle, _d.Subtitle, Look.Margin, y + 4 + _look.Subtitle.Ascent, Look.Dim);
        if (_table != null) _table.Paint(s);
        else PaintDiagram(s);
        foreach (var (x, ly, k, t, m) in _legend)
        {
            float cy = ly + 7;
            switch (m)
            {
                case 0:
                    s.Polygon(Cut(x, cy - 6, 16, 12, 3), Look.Fill(k));
                    s.Ring(Cut(x, cy - 6, 16, 12, 3), Cut(x + 1.5f, cy - 4.5f, 13, 9, 2), Look.Color(k));
                    break;
                case 1: TableLayout.Check(s, x + 8, cy); break;
                case 2: TableLayout.Partial(s, x + 8, cy); break;
                case 3: TableLayout.No(s, x + 8, cy); break;
                case 4: DashedOutline(s, Cut(x, cy - 6, 16, 12, 3), Look.Dim, 1.5f, 3, 2); break;
                case 5: Stroke(s, [(x, cy), (x + 16, cy)], Look.Dim, Look.LineWidth, true); break;
            }
            s.Text(_look.Small, t, x + 22, cy - _look.Small.LineHeight / 2 + _look.Small.Ascent, Look.Dim);
        }
        float sy = _sourcesY;
        foreach (var l in _sourceLines)
        {
            s.Text(_look.SmallMono, l, Look.Margin, sy + _look.SmallMono.Ascent, Look.Dim);
            sy += _look.SmallMono.LineHeight;
        }
    }

    void PaintDiagram(ISurface s)
    {
        // groups first (outer before inner), then arrows, then buses and boxes over the arrows' ends, then labels
        var groups = new List<Node>();
        void Walk(Node n) { foreach (var r in n.Rows) foreach (var i in r.Items) { if (i.Type == NodeType.Group) { groups.Add(i); Walk(i); } } }
        Walk(_d.Root);
        foreach (var g in groups)
        {
            var outer = Cut(g.X, g.Y, g.W, g.H, Look.Cut + 3);
            s.Polygon(outer, Look.GroupFill(g.Kind));
            if (g.Shared) DashedOutline(s, outer, Look.GroupFrame(g.Kind), 1, 6, 4);
            else s.Ring(outer, Cut(g.X + 1, g.Y + 1, g.W - 2, g.H - 2, Look.Cut + 2.6f), Look.GroupFrame(g.Kind));
            s.Text(_look.GroupTitle, g.Title, g.X + Look.GroupPad, g.Y + 6 + _look.GroupTitle.Ascent, Look.GroupTitleColor(g.Kind));
        }
        foreach (var e in _d.Edges) PaintEdge(s, e);
        foreach (var n in _d.AllNodes())
        {
            if (n.Type == NodeType.Bus) PaintBus(s, n);
            else if (n.Type == NodeType.Box) PaintBox(s, n);
        }
        foreach (var e in _d.Edges)
        {
            if (e.LabelBox is not { } r || e.Label == null) continue;
            s.Polygon(Cut(r.X, r.Y, r.W, r.H, 4), Look.LabelFill);
            s.Ring(Cut(r.X, r.Y, r.W, r.H, 4), Cut(r.X + 1, r.Y + 1, r.W - 2, r.H - 2, 3.6f), Theme(e.Kind));
            s.Text(_look.Label, e.Label, r.X + 5, r.Y + 2 + _look.Label.Ascent, Look.Ink);
        }
    }

    static uint Theme(string kind) => NesCore.Branding.Theme.Mix(Look.Background, Look.Color(kind), 0.6f);

    void PaintBox(ISurface s, Node n)
    {
        var outer = Cut(n.X, n.Y, n.W, n.H, Look.Cut);
        s.Polygon(outer, Look.Fill(n.Kind));
        uint c = Look.Color(n.Kind);
        if (n.Shared) DashedOutline(s, outer, c, Look.BorderWidth, 6, 4);
        else s.Ring(outer, Cut(n.X + Look.BorderWidth, n.Y + Look.BorderWidth, n.W - 2 * Look.BorderWidth, n.H - 2 * Look.BorderWidth, Look.Cut - 0.6f), c);
        float textH = n.TitleLines.Count * _look.BoxTitle.LineHeight + n.DetailLines.Sum(l => (l.Mono ? _look.Mono : _look.Detail).LineHeight) + (n.DetailLines.Count > 0 ? 2 : 0);
        float y = n.Y + (n.H - textH) / 2;
        foreach (var t in n.TitleLines)
        {
            s.Text(_look.BoxTitle, t, n.X + (n.W - _look.BoxTitle.Measure(t)) / 2, y + _look.BoxTitle.Ascent, Look.Ink);
            y += _look.BoxTitle.LineHeight;
        }
        if (n.DetailLines.Count > 0) y += 2;
        foreach (var (t, mono) in n.DetailLines)
        {
            var f = mono ? _look.Mono : _look.Detail;
            s.Text(f, t, n.X + (n.W - f.Measure(t)) / 2, y + f.Ascent, Look.Dim);
            y += f.LineHeight;
        }
    }

    void PaintBus(ISurface s, Node n)
    {
        var outer = Cut(n.X, n.Y, n.W, n.H, 5);
        s.Polygon(outer, Look.BusFill(n.Kind));
        s.Ring(outer, Cut(n.X + 1.5f, n.Y + 1.5f, n.W - 3, n.H - 3, 4.4f), Look.Color(n.Kind));
        float tw = _look.GroupTitle.Measure(n.Title);
        s.Text(_look.GroupTitle, n.Title, n.X + (n.W - tw) / 2, n.Y + (n.H - _look.GroupTitle.LineHeight) / 2 + _look.GroupTitle.Ascent, Look.Ink);
    }

    void PaintEdge(ISurface s, Edge e)
    {
        if (e.Points.Count < 2) return;
        var pts = new List<(float X, float Y)>(e.Points);
        uint c = Look.Color(e.Kind);
        const float head = 9, half = 4.5f;
        if (e.HeadTo) pts[^1] = Back(pts[^1], pts[^2], head - 1);
        if (e.HeadFrom) pts[0] = Back(pts[0], pts[1], head - 1);
        Stroke(s, pts, c, Look.LineWidth, e.Dashed);
        if (e.HeadTo) Arrow(s, e.Points[^1], e.Points[^2], head, half, c);
        if (e.HeadFrom) Arrow(s, e.Points[0], e.Points[1], head, half, c);
    }

    static (float X, float Y) Back((float X, float Y) tip, (float X, float Y) from, float by)
    {
        float dx = from.X - tip.X, dy = from.Y - tip.Y, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.01f) return tip;
        by = Math.Min(by, len);
        return (tip.X + dx / len * by, tip.Y + dy / len * by);
    }

    static void Arrow(ISurface s, (float X, float Y) tip, (float X, float Y) from, float len, float half, uint c)
    {
        float dx = tip.X - from.X, dy = tip.Y - from.Y, l = MathF.Sqrt(dx * dx + dy * dy);
        if (l < 0.01f) return;
        dx /= l; dy /= l;
        float bx = tip.X - dx * len, by = tip.Y - dy * len;
        s.Polygon([(tip.X, tip.Y), (bx - dy * half, by + dx * half), (bx + dy * half, by - dx * half)], c);
    }

    /// <summary>A polyline of the given width with square ends (so right-angle bends close), solid or dashed.</summary>
    internal static void Stroke(ISurface s, IReadOnlyList<(float X, float Y)> pts, uint c, float w, bool dashed)
    {
        if (!dashed)
        {
            for (int i = 1; i < pts.Count; i++) Seg(s, pts[i - 1], pts[i], w, c, i > 1 ? w / 2 : 0, i < pts.Count - 1 ? w / 2 : 0);
            return;
        }
        Dashes(s, pts, c, w, 6, 4, false);
    }

    static void Dashes(ISurface s, IReadOnlyList<(float X, float Y)> pts, uint c, float w, float on, float off, bool closed)
    {
        float phase = 0; // position within the on + off pattern
        int n = closed ? pts.Count + 1 : pts.Count;
        for (int i = 1; i < n; i++)
        {
            var p = pts[i - 1]; var q = pts[i % pts.Count];
            float dx = q.X - p.X, dy = q.Y - p.Y, len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.01f) continue;
            float t = 0;
            while (t < len)
            {
                float left = phase < on ? on - phase : on + off - phase;
                float step = Math.Min(left, len - t);
                if (phase < on)
                    Seg(s, (p.X + dx * t / len, p.Y + dy * t / len), (p.X + dx * (t + step) / len, p.Y + dy * (t + step) / len), w, c, 0, 0);
                t += step;
                phase = (phase + step) % (on + off);
            }
        }
    }

    static void Seg(ISurface s, (float X, float Y) a, (float X, float Y) b, float w, uint c, float extA, float extB)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.01f) return;
        dx /= len; dy /= len;
        float ax = a.X - dx * extA, ay = a.Y - dy * extA, bx = b.X + dx * extB, by = b.Y + dy * extB;
        float nx = -dy * w / 2, ny = dx * w / 2;
        s.Polygon([(ax + nx, ay + ny), (bx + nx, by + ny), (bx - nx, by - ny), (ax - nx, ay - ny)], c);
    }

    /// <summary>A dashed outline just inside a polygon.</summary>
    static void DashedOutline(ISurface s, List<(float X, float Y)> outer, uint c, float w, float on, float off)
    {
        // pull the path in by half the width so the dashes sit inside the shape, like the solid outline
        float cx = outer.Average(p => p.X), cy = outer.Average(p => p.Y);
        var path = outer.Select(p => (p.X + Math.Sign(cx - p.X) * w / 2, p.Y + Math.Sign(cy - p.Y) * w / 2)).ToList();
        Dashes(s, path, c, w, on, off, true);
    }

    internal static List<(float X, float Y)> Rect(float x, float y, float w, float h) => [(x, y), (x + w, y), (x + w, y + h), (x, y + h)];

    /// <summary>The Night Drive card shape: a rectangle with its top-left and bottom-right corners cut at 45 degrees.</summary>
    internal static List<(float X, float Y)> Cut(float x, float y, float w, float h, float cut)
    {
        cut = Math.Min(cut, Math.Min(w, h) / 2);
        return [(x + cut, y), (x + w, y), (x + w, y + h - cut), (x + w - cut, y + h), (x, y + h), (x, y + cut)];
    }
}
