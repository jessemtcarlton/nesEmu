namespace DocDiagrams;

/// <summary>
/// Places a diagram: boxes sized to their text, rows left to right and centred (or stretched with "fill"), groups around
/// their rows, buses across their container; then routes every arrow on a 4-pixel grid (A*, right angles only) around
/// the boxes, keeping arrows apart, and puts each label where it covers no box and no other label.
/// </summary>
sealed class Layout(Diagram d, Look look)
{
    public float Width, Height;
    public float ContentTop, ContentBottom;
    public readonly List<string> Warnings = [];
    readonly Diagram _d = d;
    readonly Look _look = look;

    public void Run()
    {
        foreach (var n in _d.AllNodes()) if (n.Type == NodeType.Box) MeasureText(n);
        var (cw, ch) = Measure(_d.Root);
        float top = Look.Margin + _look.Title.LineHeight + (_d.Subtitle.Length > 0 ? _look.Subtitle.LineHeight + 4 : 0) + 16;
        Width = cw + 2 * Look.Margin;
        if (Width > Look.MaxWidth)
            throw new InvalidDataException($"{_d.Name}: {Width:0} pixels wide, more than {Look.MaxWidth}: split it or narrow its rows");
        Width = Math.Max(Width, Math.Min(Look.MaxWidth, Math.Max(_look.Title.Measure(_d.Title), _look.Subtitle.Measure(_d.Subtitle)) + 2 * Look.Margin));
        cw = Width - 2 * Look.Margin;
        _d.Root.X = Look.Margin; _d.Root.Y = top; _d.Root.W = cw; _d.Root.H = ch;
        PlaceRows(_d.Root, Look.Margin, top, cw);
        ContentTop = top;
        ContentBottom = top + ch;
        Height = ContentBottom; // the renderer adds the legend and sources
        Route();
        PlaceLabels();
    }

    void MeasureText(Node n)
    {
        float maxW = n.FixedWidth > 0 ? n.FixedWidth - 2 * Look.PadX : Look.MaxTextWidth;
        n.TitleLines = _look.BoxTitle.Wrap(n.Title, maxW);
        n.DetailLines = [];
        foreach (var det in n.Details)
        {
            // a detail that starts with code (files, types) sets that code in the code font, and the words after it in the
            // detail font on lines of their own
            var (code, prose) = SplitCode(det);
            if (code.Length > 0) foreach (var l in _look.Mono.Wrap(code, maxW)) n.DetailLines.Add((l, true));
            if (prose.Length > 0) foreach (var l in _look.Detail.Wrap(prose, maxW)) n.DetailLines.Add((l, false));
        }
        float w = n.TitleLines.Select(_look.BoxTitle.Measure).DefaultIfEmpty(0).Max();
        foreach (var (t, mono) in n.DetailLines) w = Math.Max(w, (mono ? _look.Mono : _look.Detail).Measure(t));
        n.W = n.FixedWidth > 0 ? n.FixedWidth : Math.Max(Look.MinBoxWidth, MathF.Ceiling(w + 2 * Look.PadX));
        n.H = MathF.Ceiling(2 * Look.PadY + n.TitleLines.Count * _look.BoxTitle.LineHeight
            + n.DetailLines.Sum(l => (l.Mono ? _look.Mono : _look.Detail).LineHeight) + (n.DetailLines.Count > 0 ? 2 : 0));
    }

    /// <summary>Splits a detail into its leading code (backtick spans and the separators between them, backticks removed) and
    /// the words after it (backticks removed).</summary>
    internal static (string Code, string Prose) SplitCode(string det)
    {
        int end = 0, i = 0;
        while (i < det.Length && det[i] == '`')
        {
            int close = det.IndexOf('`', i + 1);
            if (close < 0) break;
            end = close + 1;
            i = end;
            while (i < det.Length && (det[i] is ',' or ' ' or '/' or '+')) i++;
        }
        string code = det[..end].Replace("`", "", StringComparison.Ordinal).Trim();
        string prose = det[end..].Replace("`", "", StringComparison.Ordinal).Trim().TrimStart(',', ';', ':').Trim();
        return (code, prose);
    }

    /// <summary>The size a node needs (a group: its rows inside the frame; the root: its rows).</summary>
    (float W, float H) Measure(Node n)
    {
        if (n.Type == NodeType.Box) return (n.W, n.H);
        if (n.Type == NodeType.Bus)
        {
            n.H = Look.BusHeight;
            n.W = _look.GroupTitle.Measure(n.Title) + 40;
            return (n.W, n.H);
        }
        float w = 0, h = 0;
        foreach (var r in n.Rows)
        {
            float rw = 0, rh = 0;
            foreach (var i in r.Items)
            {
                var (iw, ih) = Measure(i);
                rw += iw; rh = Math.Max(rh, ih);
            }
            rw += _d.GapX * Math.Max(0, r.Items.Count - 1);
            // boxes of one row share a height
            float boxH = r.Items.Where(i => i.Type == NodeType.Box).Select(i => i.H).DefaultIfEmpty(0).Max();
            foreach (var i in r.Items) if (i.Type == NodeType.Box) i.H = boxH;
            r.H = rh;
            w = Math.Max(w, rw);
            h += rh;
        }
        h += _d.GapY * Math.Max(0, n.Rows.Count - 1);
        if (n == _d.Root) return (w, h);
        w = Math.Max(w, _look.GroupTitle.Measure(n.Title) + 2 * Look.GroupPad);
        n.W = w + 2 * Look.GroupPad;
        n.H = h + Look.GroupTitleHeight + 2 * Look.GroupPad - 4;
        return (n.W, n.H);
    }

    void PlaceRows(Node n, float x, float y, float width)
    {
        foreach (var r in n.Rows)
        {
            r.Y = y;
            float natural = r.Items.Sum(i => i.Type == NodeType.Bus ? 0 : i.W) + _d.GapX * Math.Max(0, r.Items.Count - 1);
            int buses = r.Items.Count(i => i.Type == NodeType.Bus);
            float extra = width - natural;
            float cx;
            float add = 0;
            if (buses > 0) cx = x; // buses take the room the other items leave
            else if (r.Fill && r.Items.Count > 0) { cx = x; add = extra / r.Items.Count; }
            else cx = x + extra / 2;
            foreach (var i in r.Items)
            {
                float iw = i.Type == NodeType.Bus ? extra / buses : i.W + add;
                i.X = cx; i.Y = y; i.W = iw;
                if (i.Type == NodeType.Group) PlaceRows(i, i.X + Look.GroupPad, i.Y + Look.GroupTitleHeight + Look.GroupPad - 4, i.W - 2 * Look.GroupPad);
                if (i.Type == NodeType.Bus) i.Y = y + (r.H - i.H) / 2;
                cx += iw + _d.GapX;
            }
            y += r.H + _d.GapY;
        }
    }

    // ---------------------------------------------------------------- routing

    const int Cell = 4;
    const float Clear = 8; // pixels kept free around a box
    int _gw, _gh;
    bool[] _blocked = [];
    float[] _base = [];
    int[] _occH = [], _occV = [];

    (int X0, int Y0, int X1, int Y1) Cells(Node n, float inflate)
    {
        int x0 = (int)MathF.Floor((n.X - inflate) / Cell), y0 = (int)MathF.Floor((n.Y - inflate) / Cell);
        int x1 = (int)MathF.Floor((n.Right + inflate) / Cell), y1 = (int)MathF.Floor((n.Bottom + inflate) / Cell);
        return (Math.Max(0, x0), Math.Max(0, y0), Math.Min(_gw - 1, x1), Math.Min(_gh - 1, y1));
    }

    void Route()
    {
        if (_d.Edges.Count == 0) return;
        _gw = (int)MathF.Ceiling(Width / Cell) + 1;
        _gh = (int)MathF.Ceiling((ContentBottom + Look.Margin) / Cell) + 1;
        _blocked = new bool[_gw * _gh];
        _base = new float[_gw * _gh];
        _occH = new int[_gw * _gh];
        _occV = new int[_gw * _gh];
        foreach (var n in _d.AllNodes())
        {
            if (n.Type == NodeType.Group)
            {
                // the frame costs a little to cross; the title strip is solid
                var (x0, y0, x1, y1) = Cells(n, 2);
                for (int x = x0; x <= x1; x++) { _base[y0 * _gw + x] += 6; _base[y1 * _gw + x] += 6; }
                for (int y = y0; y <= y1; y++) { _base[y * _gw + x0] += 6; _base[y * _gw + x1] += 6; }
                int ty1 = (int)MathF.Floor((n.Y + Look.GroupTitleHeight) / Cell);
                float titleRight = n.X + Look.GroupPad + _look.GroupTitle.Measure(n.Title) + 6;
                int tx1 = Math.Min(_gw - 1, (int)MathF.Floor(titleRight / Cell));
                for (int y = y0 + 1; y <= ty1; y++) for (int x = x0 + 1; x <= tx1; x++) _blocked[y * _gw + x] = true;
                continue;
            }
            var (bx0, by0, bx1, by1) = Cells(n, Clear);
            for (int y = by0; y <= by1; y++) for (int x = bx0; x <= bx1; x++) _blocked[y * _gw + x] = true;
        }
        // keep arrows off the outer margin
        for (int x = 0; x < _gw; x++) for (int y = 0; y < _gh; y++)
                if (x * Cell < Look.Margin / 2 || (x + 1) * Cell > Width - Look.Margin / 2 || y * Cell < ContentTop - 12 || (y + 1) * Cell > ContentBottom + 12)
                    _base[y * _gw + x] += 20;
        foreach (var e in _d.Edges) RouteEdge(e);
    }

    static readonly int[] Dx = [0, 1, 0, -1], Dy = [-1, 0, 1, 0]; // up, right, down, left

    void RouteEdge(Edge e)
    {
        var a = _d.Nodes[e.From];
        var b = _d.Nodes[e.To];
        var (sx0, sy0, sx1, sy1) = Cells(a, a.Type == NodeType.Group ? 0 : Clear);
        var (tx0, ty0, tx1, ty1) = Cells(b, b.Type == NodeType.Group ? 0 : Clear);
        int states = _gw * _gh * 4;
        var g = new float[states];
        Array.Fill(g, float.MaxValue);
        var from = new int[states];
        var pq = new PriorityQueue<int, float>();
        float H(int x, int y)
        {
            int dx = x < tx0 ? tx0 - x : x > tx1 ? x - tx1 : 0;
            int dy = y < ty0 ? ty0 - y : y > ty1 ? y - ty1 : 0;
            return dx + dy;
        }
        void Start(int x, int y, int dir, float cost)
        {
            if (_blocked[y * _gw + x] && a.Type == NodeType.Group) return; // a group's title
            int s = (y * _gw + x) * 4 + dir;
            if (cost >= g[s]) return;
            g[s] = cost; from[s] = -1;
            pq.Enqueue(s, cost + H(x, y));
        }
        float midX = (sx0 + sx1) / 2f, midY = (sy0 + sy1) / 2f;
        bool spread = a.Type != NodeType.Bus;
        for (int x = sx0 + 1; x < sx1; x++)
        {
            float c = spread ? MathF.Abs(x - midX) * 0.35f : 0;
            Start(x, sy0, 0, c); Start(x, sy1, 2, c);
        }
        for (int y = sy0 + 1; y < sy1; y++)
        {
            float c = spread ? MathF.Abs(y - midY) * 0.35f + 4 : 4; // a side port costs a little more than top / bottom
            Start(sx1, y, 1, c); Start(sx0, y, 3, c);
        }
        float tmidX = (tx0 + tx1) / 2f, tmidY = (ty0 + ty1) / 2f;
        bool tspread = b.Type != NodeType.Bus;
        // groups that hold neither end: crossing them is allowed but costs, so arrows go round them when they can
        var foreign = _d.AllNodes().Where(n => n.Type == NodeType.Group && !Diagram.Within(a, n) && !Diagram.Within(b, n))
            .Select(n => Cells(n, 0)).ToArray();
        float Foreign(int x, int y)
        {
            float c = 0;
            foreach (var (gx0, gy0, gx1, gy1) in foreign) if (x > gx0 && x < gx1 && y > gy0 && y < gy1) c += 3;
            return c;
        }
        int goal = -1, goalCell = -1;
        float best = float.MaxValue;
        bool InStart(int x, int y) => x >= sx0 && x <= sx1 && y >= sy0 && y <= sy1;
        while (pq.TryDequeue(out int s, out float f))
        {
            if (f >= best) break;
            int dir = s & 3, cell = s >> 2, x = cell % _gw, y = cell / _gw;
            float gs = g[s];
            if (gs + H(x, y) < f - 0.001f) continue; // stale
            for (int nd = 0; nd < 4; nd++)
            {
                if (nd == (dir + 2) % 4) continue;
                int nx = x + Dx[nd], ny = y + Dy[nd];
                if (nx < 0 || ny < 0 || nx >= _gw || ny >= _gh) continue;
                int nc = ny * _gw + nx;
                float step = 1 + (nd != dir ? 10 : 0);
                bool inTarget = nx >= tx0 && nx <= tx1 && ny >= ty0 && ny <= ty1;
                if (inTarget)
                {
                    // arrive through a side, not a corner, heading into the box
                    bool ok = nd switch
                    {
                        0 => ny == ty1 && nx > tx0 && nx < tx1,
                        2 => ny == ty0 && nx > tx0 && nx < tx1,
                        1 => nx == tx0 && ny > ty0 && ny < ty1,
                        _ => nx == tx1 && ny > ty0 && ny < ty1,
                    };
                    if (ok && b.Type == NodeType.Group && _blocked[nc]) ok = false; // never on a group's title
                    if (!ok) { if (b.Type != NodeType.Group) continue; }
                    else
                    {
                        float pc = !tspread ? 0 : nd is 0 or 2 ? MathF.Abs(nx - tmidX) * 0.35f : MathF.Abs(ny - tmidY) * 0.35f + 4;
                        float total = gs + step + pc + Occupancy(nc, nd);
                        if (total < best) { best = total; goal = s; goalCell = nc * 4 + nd; }
                        continue;
                    }
                }
                if (_blocked[nc] && !inTarget) continue;
                if (InStart(nx, ny) && a.Type != NodeType.Group) continue;
                float ng = gs + step + _base[nc] + Occupancy(nc, nd) + Foreign(nx, ny);
                int ns = nc * 4 + nd;
                if (ng >= g[ns]) continue;
                g[ns] = ng; from[ns] = s;
                pq.Enqueue(ns, ng + H(nx, ny));
            }
        }
        if (goal < 0)
        {
            Warnings.Add($"{_d.Name}.txt line {e.Line}: no route from {e.From} to {e.To}");
            e.Points = [(a.X + a.W / 2, a.Bottom), (b.X + b.W / 2, b.Y)];
            return;
        }
        var cells = new List<int> { goalCell >> 2 };
        for (int s = goal; s >= 0; s = from[s]) cells.Add(s >> 2);
        cells.Reverse();
        // mark the route
        for (int i = 1; i < cells.Count; i++)
        {
            int p = cells[i - 1], q = cells[i];
            bool horiz = p / _gw == q / _gw;
            if (horiz) { _occH[p]++; _occH[q]++; } else { _occV[p]++; _occV[q]++; }
        }
        var pts = new List<(float X, float Y)>();
        (float, float) Center(int c) => ((c % _gw + 0.5f) * Cell, (c / _gw + 0.5f) * Cell);
        foreach (var c in cells) pts.Add(Center(c));
        // ends on the boxes' edges
        pts[0] = Snap(a, pts[0], pts[1]);
        pts[^1] = Snap(b, pts[^1], pts[^2]);
        e.Points = Simplify(pts);
    }

    /// <summary>Moves a route's end from its first cell onto the box's outline, along the route's first step.</summary>
    static (float X, float Y) Snap(Node n, (float X, float Y) end, (float X, float Y) next)
    {
        if (MathF.Abs(end.X - next.X) < 0.01f) // vertical step
            return (end.X, end.Y < n.Y + n.H / 2 ? n.Y : n.Bottom);
        return (end.X < n.X + n.W / 2 ? n.X : n.Right, end.Y);
    }

    float Occupancy(int c, int dir)
    {
        bool horiz = dir is 1 or 3;
        float cost = horiz ? _occH[c] * 80 + _occV[c] * 14 : _occV[c] * 80 + _occH[c] * 14;
        // keep a cell of space beside another arrow running the same way
        int x = c % _gw, y = c / _gw;
        if (horiz)
        {
            if (y > 0) cost += _occH[c - _gw] * 6;
            if (y < _gh - 1) cost += _occH[c + _gw] * 6;
        }
        else
        {
            if (x > 0) cost += _occV[c - 1] * 6;
            if (x < _gw - 1) cost += _occV[c + 1] * 6;
        }
        return cost;
    }

    static List<(float X, float Y)> Simplify(List<(float X, float Y)> p)
    {
        var r = new List<(float X, float Y)> { p[0] };
        for (int i = 1; i < p.Count - 1; i++)
        {
            var a = r[^1]; var b = p[i]; var c = p[i + 1];
            bool col = (MathF.Abs(a.X - b.X) < 0.01f && MathF.Abs(b.X - c.X) < 0.01f) || (MathF.Abs(a.Y - b.Y) < 0.01f && MathF.Abs(b.Y - c.Y) < 0.01f);
            if (!col) r.Add(b);
        }
        r.Add(p[^1]);
        return r;
    }

    // ---------------------------------------------------------------- labels

    void PlaceLabels()
    {
        var placed = new List<(float X, float Y, float W, float H)>();
        var solid = _d.AllNodes().Where(n => n.Type != NodeType.Group).Select(n => (n.X - 3, n.Y - 3, n.W + 6, n.H + 6)).ToList();
        foreach (var n in _d.AllNodes().Where(n => n.Type == NodeType.Group))
            solid.Add((n.X, n.Y, Look.GroupPad + _look.GroupTitle.Measure(n.Title) + 8, Look.GroupTitleHeight));
        foreach (var e in _d.Edges)
        {
            if (e.Label == null || e.Points.Count < 2) continue;
            float lw = MathF.Ceiling(_look.Label.Measure(e.Label) + 10), lh = MathF.Ceiling(_look.Label.LineHeight + 4);
            float total = 0;
            for (int i = 1; i < e.Points.Count; i++) total += Dist(e.Points[i - 1], e.Points[i]);
            float bestScore = float.MaxValue;
            (float, float, float, float)? best = null;
            float along = 0;
            for (int i = 1; i < e.Points.Count; i++)
            {
                var p = e.Points[i - 1]; var q = e.Points[i];
                float len = Dist(p, q);
                bool horiz = MathF.Abs(p.Y - q.Y) < 0.01f;
                for (float t = 0; t <= len; t += 4)
                {
                    float px = p.X + (q.X - p.X) * t / Math.Max(len, 0.001f), py = p.Y + (q.Y - p.Y) * t / Math.Max(len, 0.001f);
                    // on a horizontal run the label sits on the line; on a vertical run, beside it to the right, then the left
                    foreach (var side in horiz ? [0] : new[] { 1, -1, 0 })
                    {
                        float lx = side == 0 ? px - lw / 2 : side > 0 ? px + 5 : px - 5 - lw;
                        float ly = py - lh / 2;
                        var r = (lx, ly, lw, lh);
                        if (lx < 2 || lx + lw > Width - 2) continue;
                        if (solid.Any(s => Overlap(s, r)) || placed.Any(s => Overlap(s, (lx - 4, ly - 2, lw + 8, lh + 4)))) continue;
                        float score = MathF.Abs(along + t - total / 2) * 0.05f + (side != 0 ? 3 : 0);
                        foreach (var o in _d.Edges)
                        {
                            if (o == e) continue;
                            for (int k = 1; k < o.Points.Count; k++) if (SegHits(o.Points[k - 1], o.Points[k], r)) score += 40;
                        }
                        // never on the ends, where the arrowheads and the boxes' edges are
                        float pos = along + t;
                        if (side == 0 ? (horiz ? pos - lw / 2 < 10 || total - pos - lw / 2 < 14 : pos - lh / 2 < 10 || total - pos - lh / 2 < 14)
                                      : pos - lh / 2 < 8 || total - pos - lh / 2 < 12) continue;
                        if (score < bestScore) { bestScore = score; best = r; }
                    }
                }
                along += len;
            }
            if (best == null)
            {
                Warnings.Add($"{_d.Name}.txt line {e.Line}: no free place for the label \"{e.Label}\"");
                var mid = e.Points[e.Points.Count / 2];
                best = (mid.X - lw / 2, mid.Y - lh / 2, lw, lh);
            }
            e.LabelBox = best;
            placed.Add(best.Value);
        }
    }

    static float Dist((float X, float Y) a, (float X, float Y) b) => MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y);

    static bool Overlap((float X, float Y, float W, float H) a, (float X, float Y, float W, float H) b) =>
        a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    static bool SegHits((float X, float Y) p, (float X, float Y) q, (float X, float Y, float W, float H) r)
    {
        float x0 = Math.Min(p.X, q.X) - 1, x1 = Math.Max(p.X, q.X) + 1, y0 = Math.Min(p.Y, q.Y) - 1, y1 = Math.Max(p.Y, q.Y) + 1;
        return Overlap((x0, y0, x1 - x0, y1 - y0), r);
    }

    /// <summary>Checks the finished layout: no two boxes overlap, no route crosses a box, no label covers a box.</summary>
    public IEnumerable<string> Problems()
    {
        var solid = _d.AllNodes().Where(n => n.Type != NodeType.Group).ToList();
        for (int i = 0; i < solid.Count; i++)
            for (int j = i + 1; j < solid.Count; j++)
                if (Overlap((solid[i].X, solid[i].Y, solid[i].W, solid[i].H), (solid[j].X, solid[j].Y, solid[j].W, solid[j].H)))
                    yield return $"{_d.Name}: {solid[i].Id} and {solid[j].Id} overlap";
        foreach (var e in _d.Edges)
            for (int k = 1; k < e.Points.Count; k++)
                foreach (var n in solid)
                {
                    if (n.Id == e.From || n.Id == e.To) continue;
                    if (SegHits(e.Points[k - 1], e.Points[k], (n.X + 1, n.Y + 1, n.W - 2, n.H - 2)))
                        yield return $"{_d.Name}: the arrow {e.From} -> {e.To} crosses {n.Id}";
                }
        foreach (var w in Warnings) yield return w;
    }
}
