namespace NesCore.Scripting;

/// <summary>
/// Software rasterizer for <see cref="OverlayFrame"/>s: identical output on every host (desktop, Android, headless screenshots).
/// Renders at the display's output resolution into a premultiplied 0xAARRGGBB buffer. Rects/text/pixels snap to the output pixel
/// grid (crisp, pixel-art look at any scale); lines and circles are anti-aliased.
/// </summary>
public static class OverlayRenderer
{
    /// <summary>Clears <paramref name="buf"/> (ViewW*ViewH, premultiplied ARGB) and draws the frame into it.</summary>
    public static void Render(OverlayFrame frame, in OverlayView v, uint[] buf)
    {
        Array.Clear(buf, 0, v.ViewW * v.ViewH);
        RenderOnto(frame, v, buf);
    }

    /// <summary>Draws the frame over the existing contents of <paramref name="buf"/> (premultiplied ARGB; e.g. a Lua canvas).</summary>
    public static void RenderOnto(OverlayFrame frame, in OverlayView v, uint[] buf)
    {
        if (frame.Cmds.Length == 0) return;
        var r = new Raster(buf, v.ViewW, v.ViewH);
        float sx = v.ScaleX, sy = v.ScaleY;
        float unit = sy;
        var cursor = new float[8];
        foreach (ref readonly var c in frame.Cmds.AsSpan())
        {
            if (c.Space == OverlaySpace.Nes)
                r.SetClip(v.DestX, v.DestY, v.DestX + v.DestW, v.DestY + v.DestH);
            else if (ScriptMargins.IsMargin(c.Space))
            {
                var bar = ScriptMargins.Bar(v, c.Space);
                r.SetClip(bar.X, bar.Y, bar.Right, bar.Bottom);
            }
            else
                r.SetClip(0, 0, v.ViewW, v.ViewH);
            switch (c.Kind)
            {
                case OverlayKind.Rect:
                {
                    bool nes = c.Space == OverlaySpace.Nes;
                    float x1 = MapX(c, c.X1, v), y1 = MapY(c, c.Y1, v), x2 = MapX(c, c.X2, v) + (nes ? sx : 1), y2 = MapY(c, c.Y2, v) + (nes ? sy : 1);
                    if (x2 < x1) (x1, x2) = (x2, x1);
                    if (y2 < y1) (y1, y2) = (y2, y1);
                    float t = Math.Max(1, Math.Max(1, c.Size) * (c.Space == OverlaySpace.Nes ? Math.Min(sx, sy) : 1));
                    int ix1 = Snap(x1), iy1 = Snap(y1), ix2 = Math.Max(ix1 + 1, Snap(x2)), iy2 = Math.Max(iy1 + 1, Snap(y2));
                    int it = Math.Max(1, (int)MathF.Round(t));
                    bool stroke = A(c.Outline) != 0;
                    if (A(c.Color) != 0)
                    {
                        if (stroke) r.Fill(ix1 + it, iy1 + it, ix2 - it, iy2 - it, c.Color);
                        else r.Fill(ix1, iy1, ix2, iy2, c.Color);
                    }
                    if (stroke)
                    {
                        if (ix2 - ix1 <= 2 * it || iy2 - iy1 <= 2 * it) r.Fill(ix1, iy1, ix2, iy2, c.Outline);
                        else
                        {
                            r.Fill(ix1, iy1, ix2, iy1 + it, c.Outline);
                            r.Fill(ix1, iy2 - it, ix2, iy2, c.Outline);
                            r.Fill(ix1, iy1 + it, ix1 + it, iy2 - it, c.Outline);
                            r.Fill(ix2 - it, iy1 + it, ix2, iy2 - it, c.Outline);
                        }
                    }
                    break;
                }
                case OverlayKind.Pixel:
                {
                    int x1 = Snap(MapX(c, c.X1, v)), y1 = Snap(MapY(c, c.Y1, v));
                    bool nes = c.Space == OverlaySpace.Nes;
                    int x2 = Math.Max(x1 + 1, Snap(MapX(c, c.X1, v) + (nes ? sx : 1))), y2 = Math.Max(y1 + 1, Snap(MapY(c, c.Y1, v) + (nes ? sy : 1)));
                    r.Fill(x1, y1, x2, y2, c.Color);
                    break;
                }
                case OverlayKind.Line:
                {
                    float w = Math.Max(1f, Math.Max(0.01f, c.Size) * (c.Space == OverlaySpace.Nes ? Math.Min(sx, sy) : 1));
                    r.Line(MapX(c, c.X1 + 0.5f, v), MapY(c, c.Y1 + 0.5f, v), MapX(c, c.X2 + 0.5f, v), MapY(c, c.Y2 + 0.5f, v), w, c.Color);
                    break;
                }
                case OverlayKind.Circle:
                {
                    float k = c.Space == OverlaySpace.Nes ? Math.Min(sx, sy) : 1;
                    float cx = MapX(c, c.X1 + 0.5f, v), cy = MapY(c, c.Y1 + 0.5f, v), rad = Math.Max(0.5f, c.X2 * k + 0.5f * k);
                    float w = Math.Max(1f, Math.Max(0.01f, c.Size) * k);
                    r.Circle(cx, cy, rad, w, c.Color, c.Outline);
                    break;
                }
                case OverlayKind.Text:
                    DrawText(r, c, v, unit, cursor);
                    break;
                case OverlayKind.Image:
                {
                    if (c.Pixels == null || c.ImageW <= 0 || c.ImageH <= 0 || c.Pixels.Length < c.ImageW * c.ImageH) break;
                    float x1 = MapX(c, c.X1, v), y1 = MapY(c, c.Y1, v), x2 = MapX(c, c.X1 + c.X2, v), y2 = MapY(c, c.Y1 + c.Y2, v);
                    r.Image(Snap(x1), Snap(y1), Snap(x2), Snap(y2), c.Pixels, c.ImageW, c.ImageH);
                    break;
                }
            }
        }
    }

    static int A(uint c) => (int)(c >> 24);
    static int Snap(float f) => (int)MathF.Round(f);

    static float MapX(in OverlayCmd c, float x, in OverlayView v)
    {
        if (c.Space == OverlaySpace.Nes) return v.DestX + (x - v.CropLeft) * v.ScaleX;
        if (ScriptMargins.IsMargin(c.Space)) { var bar = ScriptMargins.Bar(v, c.Space); return bar.X + (x < 0 ? bar.W + x : x); }
        return x < 0 ? v.ViewW + x : x;
    }

    static float MapY(in OverlayCmd c, float y, in OverlayView v)
    {
        if (c.Space == OverlaySpace.Nes) return v.DestY + (y - v.CropTop) * v.ScaleY;
        if (ScriptMargins.IsMargin(c.Space)) { var bar = ScriptMargins.Bar(v, c.Space); return bar.Y + (y < 0 ? bar.H + y : y); }
        return y < 0 ? v.ViewH + y : y;
    }

    // ---------------------------------------------------------------- text

    /// <summary>Measures text in font pixels (width excludes trailing spacing).</summary>
    public static void Measure(string s, out int cols, out int lines)
    {
        cols = 0; lines = 1;
        int cur = 0;
        foreach (char ch in s)
        {
            if (ch == '\n') { lines++; cur = 0; continue; }
            if (ch == '\r') continue;
            cur++;
            if (cur > cols) cols = cur;
        }
        if (cols == 0) lines = Math.Max(1, lines);
    }

    static void DrawText(Raster r, in OverlayCmd c, in OverlayView v, float unit, float[] cursor)
    {
        string s = c.Text ?? "";
        if (s.Length == 0) return;
        if (c.Font == 1 && c.Space == OverlaySpace.Nes) { DrawMesenText(r, c, v, unit); return; }
        if (c.Font == 2) { DrawSmoothText(r, c, v, unit, cursor); return; }
        float size = Math.Max(0.05f, c.Size <= 0 ? 1 : c.Size);
        float f; // output pixels per font pixel
        float ox, oy;
        Measure(s, out int cols, out int lines);
        if (c.Space == OverlaySpace.Nes)
        {
            f = unit * size;
            ox = MapX(c, c.X1, v); oy = MapY(c, c.Y1, v);
        }
        else if (c.Space == OverlaySpace.Screen || ScriptMargins.IsMargin(c.Space))
        {
            f = size;
            ox = MapX(c, c.X1, v); oy = MapY(c, c.Y1, v);
            if (c.X1 < 0) ox -= (cols * Font5x7.Advance - 1) * f; // right aligned when anchored to the right edge
            if (c.Y1 < 0) oy -= (lines * Font5x7.LineHeight - 1) * f;
        }
        else
        {
            f = unit * size;
            float tw = (cols * Font5x7.Advance - 1) * f, th = (lines * Font5x7.LineHeight - 1) * f;
            float m = 3 * unit, gap = 2 * f;
            float left = v.DestX + m, right = v.DestX + v.DestW - m - tw, top = v.DestY + m, bottom = v.DestY + v.DestH - m - th;
            int ai = (int)c.Anchor;
            switch (c.Anchor)
            {
                case HudAnchor.TopLeft: ox = left; oy = top + cursor[ai]; break;
                case HudAnchor.TopRight: ox = right; oy = top + cursor[ai]; break;
                case HudAnchor.Top: ox = v.DestX + (v.DestW - tw) / 2; oy = top + cursor[ai]; break;
                case HudAnchor.BottomLeft: ox = left; oy = bottom - cursor[ai]; break;
                case HudAnchor.BottomRight: ox = right; oy = bottom - cursor[ai]; break;
                case HudAnchor.Bottom: ox = v.DestX + (v.DestW - tw) / 2; oy = bottom - cursor[ai]; break;
                default: ox = v.DestX + (v.DestW - tw) / 2; oy = v.DestY + (v.DestH - th) / 2 + cursor[ai]; break;
            }
            ox += c.X1 * unit; oy += c.Y1 * unit;
            cursor[ai] += th + gap;
        }
        if (A(c.Back) != 0)
        {
            float tw = (cols * Font5x7.Advance - 1) * f, th = (lines * Font5x7.LineHeight - 1) * f;
            r.Fill(Snap(ox - 2 * f), Snap(oy - f), Snap(ox + tw + 2 * f), Snap(oy + th + f), c.Back);
        }
        if (A(c.Outline) != 0)
        {
            int o = Math.Max(1, Snap(f));
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (dx != 0 || dy != 0) Glyphs(r, s, ox + dx * o, oy + dy * o, f, c.Outline);
        }
        Glyphs(r, s, ox, oy, f, c.Color);
    }

    /// <summary>Smooth text (<see cref="SmoothFont"/>): the em is <see cref="OverlayCmd.Size"/> picture pixels (or output pixels in
    /// the screen and the bars), drawn at the output resolution; X1 is the left edge, centre or right edge by
    /// <see cref="OverlayCmd.Align"/>, Y1 the top of the first line. The box (<see cref="OverlayCmd.Back"/>) has a margin of a
    /// fifth of the em; the outline is a ring of a twelfth of the em (at least one output pixel), the shadow is offset by as much.</summary>
    static void DrawSmoothText(Raster r, in OverlayCmd c, in OverlayView v, float unit, float[] cursor)
    {
        string s = c.Text!;
        float size = c.Size <= 0 ? 10 : Math.Min(c.Size, 2048);
        bool output = c.Space == OverlaySpace.Screen || ScriptMargins.IsMargin(c.Space);
        float k = output ? 1 : unit;           // output pixels per unit
        float px = size * k;                   // pixels per em
        if (px < 1) return;
        var face = c.Face;
        var (twU, thU) = SmoothFont.Measure(face, s, size);
        float tw = twU * k, th = thU * k;
        float ox, oy;
        if (c.Space == OverlaySpace.Hud)
        {
            float m = 3 * unit, gap = 0.2f * px;
            float left = v.DestX + m, right = v.DestX + v.DestW - m - tw, top = v.DestY + m, bottom = v.DestY + v.DestH - m - th;
            int ai = (int)c.Anchor;
            switch (c.Anchor)
            {
                case HudAnchor.TopLeft: ox = left; oy = top + cursor[ai]; break;
                case HudAnchor.TopRight: ox = right; oy = top + cursor[ai]; break;
                case HudAnchor.Top: ox = v.DestX + (v.DestW - tw) / 2; oy = top + cursor[ai]; break;
                case HudAnchor.BottomLeft: ox = left; oy = bottom - cursor[ai]; break;
                case HudAnchor.BottomRight: ox = right; oy = bottom - cursor[ai]; break;
                case HudAnchor.Bottom: ox = v.DestX + (v.DestW - tw) / 2; oy = bottom - cursor[ai]; break;
                default: ox = v.DestX + (v.DestW - tw) / 2; oy = v.DestY + (v.DestH - th) / 2 + cursor[ai]; break;
            }
            ox += c.X1 * unit; oy += c.Y1 * unit;
            cursor[ai] += th + gap;
        }
        else
        {
            ox = MapX(c, c.X1, v); oy = MapY(c, c.Y1, v);
            if (output && c.X1 < 0 && c.Align == 0) ox -= tw; // anchored to the right edge
            if (output && c.Y1 < 0) oy -= th;
            if (c.Align == 1) ox -= tw / 2; else if (c.Align == 2) ox -= tw;
        }
        float ring = Math.Max(1, MathF.Round(px / 12));
        if (A(c.Back) != 0)
        {
            float pad = 0.2f * px;
            r.Fill(Snap(ox - pad), Snap(oy - pad * 0.5f), Snap(ox + tw + pad), Snap(oy + th + pad * 0.5f), c.Back);
        }
        if (A(c.Shadow) != 0) SmoothRun(r, face, s, ox + ring, oy + ring, px, c.Align, tw, c.Shadow, 0);
        if (A(c.Outline) != 0) SmoothRun(r, face, s, ox, oy, px, c.Align, tw, c.Outline, (int)ring);
        SmoothRun(r, face, s, ox, oy, px, c.Align, tw, c.Color, 0);
    }

    /// <summary>Draws the lines of smooth text (each aligned inside the block's width), or with <paramref name="ring"/> &gt; 0 the
    /// ring around them.</summary>
    static void SmoothRun(Raster r, SmoothFace face, string s, float ox, float oy, float px, byte align, float blockW, uint color, int ring)
    {
        float ascent = SmoothFont.Ascent(face, px), step = SmoothFont.LineStep(face, px);
        int li = 0;
        foreach (var line in s.Split('\n'))
        {
            float lx = ox;
            if (align != 0)
            {
                float lw = SmoothFont.LineWidth(face, line, px);
                lx += align == 1 ? (blockW - lw) / 2 : blockW - lw;
            }
            float baseline = MathF.Round(oy + li * step + ascent);
            float pen = lx;
            foreach (var rune in line.EnumerateRunes())
            {
                int cp = rune.Value;
                if (cp == '\r') continue;
                int ix = (int)MathF.Floor(pen);
                int phase = (int)((pen - ix) * 4);
                if (SmoothFont.Glyph(face, cp, px, phase) is { } g)
                {
                    if (ring == 0) r.Mask(ix + g.Left, (int)baseline + g.Top, g, color);
                    else
                        for (int dy = -ring; dy <= ring; dy += ring)
                            for (int dx = -ring; dx <= ring; dx += ring)
                                if (dx != 0 || dy != 0) r.Mask(ix + g.Left + dx, (int)baseline + g.Top + dy, g, color);
                }
                pen += SmoothFont.Advance(face, cp, px);
            }
            li++;
        }
    }

    /// <summary>emu.drawString: Mesen's proportional layout (<see cref="MesenText"/>) with our glyph shapes.</summary>
    static void DrawMesenText(Raster r, in OverlayCmd c, in OverlayView v, float unit)
    {
        float f = unit * Math.Max(0.05f, c.Size <= 0 ? 1 : c.Size);
        float ox = MapX(c, c.X1, v), oy = MapY(c, c.Y1, v);
        var lines = MesenText.Lines(c.Text!, 0);
        for (int li = 0; li < lines.Count; li++)
        {
            string line = lines[li];
            float ly = oy + li * MesenText.LineHeight * f;
            if (A(c.Back) != 0)
            {
                int w = MesenText.LineWidth(line);
                if (w > 0) r.Fill(Snap(ox), Snap(ly - f), Snap(ox + w * f), Snap(ly + 8 * f), c.Back);
            }
            int x = 0;
            foreach (char ch in line)
            {
                if (ch == '\t') { x = x + 4 - ((x / 8) % 4) * 8; continue; }
                if (ch == ' ') { x += MesenText.SpaceWidth; continue; }
                var g = Font5x7.Glyph(ch);
                float gx = ox + (x - MesenText.GlyphLeft(ch)) * f;
                for (int y = 0; y < 7; y++)
                {
                    int bits = g[y];
                    if (bits == 0) continue;
                    int y1 = Snap(ly + y * f), y2 = Math.Max(y1 + 1, Snap(ly + (y + 1) * f));
                    for (int px = 0; px < 5;)
                    {
                        if ((bits & (0x10 >> px)) == 0) { px++; continue; }
                        int x0 = px;
                        while (px < 5 && (bits & (0x10 >> px)) != 0) px++;
                        int px1 = Snap(gx + x0 * f), px2 = Math.Max(px1 + 1, Snap(gx + px * f));
                        r.Fill(px1, y1, px2, y2, c.Color);
                    }
                }
                x += MesenText.Advance(ch);
            }
        }
    }

    static void Glyphs(Raster r, string s, float ox, float oy, float f, uint color)
    {
        int col = 0, line = 0;
        foreach (char ch in s)
        {
            if (ch == '\n') { line++; col = 0; continue; }
            if (ch == '\r') continue;
            if (ch != ' ')
            {
                var g = Font5x7.Glyph(ch);
                float gx = ox + col * Font5x7.Advance * f, gy = oy + line * Font5x7.LineHeight * f;
                for (int y = 0; y < 7; y++)
                {
                    int bits = g[y];
                    if (bits == 0) continue;
                    int y1 = Snap(gy + y * f), y2 = Math.Max(y1 + 1, Snap(gy + (y + 1) * f));
                    for (int x = 0; x < 5;)
                    {
                        if ((bits & (0x10 >> x)) == 0) { x++; continue; }
                        int x0 = x;
                        while (x < 5 && (bits & (0x10 >> x)) != 0) x++;
                        int px1 = Snap(gx + x0 * f), px2 = Math.Max(px1 + 1, Snap(gx + x * f));
                        r.Fill(px1, y1, px2, y2, color);
                    }
                }
            }
            col++;
        }
    }

    // ---------------------------------------------------------------- raster

    sealed class Raster
    {
        readonly uint[] _b; readonly int _w, _h;
        int _cx1, _cy1, _cx2, _cy2;
        public Raster(uint[] b, int w, int h) { _b = b; _w = w; _h = h; SetClip(0, 0, w, h); }
        public void SetClip(int x1, int y1, int x2, int y2)
        {
            _cx1 = Math.Max(0, x1); _cy1 = Math.Max(0, y1); _cx2 = Math.Min(_w, x2); _cy2 = Math.Min(_h, y2);
        }

        void Blend(int i, uint c, int a)
        {
            // c straight RGB, a 0..255 effective alpha
            if (a <= 0) return;
            uint d = _b[i];
            if (a >= 255) { _b[i] = 0xFF000000 | (c & 0xFFFFFF); return; }
            int ia = 255 - a;
            uint r = (((c >> 16) & 255) * (uint)a + 127) / 255 + (((d >> 16) & 255) * (uint)ia + 127) / 255;
            uint g = (((c >> 8) & 255) * (uint)a + 127) / 255 + (((d >> 8) & 255) * (uint)ia + 127) / 255;
            uint bl = ((c & 255) * (uint)a + 127) / 255 + ((d & 255) * (uint)ia + 127) / 255;
            uint al = (uint)a + ((d >> 24) * (uint)ia + 127) / 255;
            _b[i] = (Math.Min(al, 255u) << 24) | (Math.Min(r, 255u) << 16) | (Math.Min(g, 255u) << 8) | Math.Min(bl, 255u);
        }

        public void Fill(int x1, int y1, int x2, int y2, uint c)
        {
            x1 = Math.Max(x1, _cx1); y1 = Math.Max(y1, _cy1); x2 = Math.Min(x2, _cx2); y2 = Math.Min(y2, _cy2);
            int a = (int)(c >> 24);
            if (a == 0) return;
            for (int y = y1; y < y2; y++)
            {
                int row = y * _w;
                if (a == 255) { uint o = 0xFF000000 | (c & 0xFFFFFF); for (int x = x1; x < x2; x++) _b[row + x] = o; }
                else for (int x = x1; x < x2; x++) Blend(row + x, c, a);
            }
        }

        /// <summary>A glyph's coverage in <paramref name="color"/>, its top-left corner at (x, y).</summary>
        public void Mask(int x, int y, SmoothFont.Mask m, uint color)
        {
            int a0 = (int)(color >> 24);
            if (a0 == 0) return;
            int y1 = Math.Max(y, _cy1), y2 = Math.Min(y + m.Height, _cy2), x1 = Math.Max(x, _cx1), x2 = Math.Min(x + m.Width, _cx2);
            for (int py = y1; py < y2; py++)
            {
                int row = py * _w, src = (py - y) * m.Width - x;
                for (int px = x1; px < x2; px++)
                {
                    int cov = m.Alpha[src + px];
                    if (cov == 0) continue;
                    Blend(row + px, color, cov == 255 ? a0 : (a0 * cov + 127) / 255);
                }
            }
        }

        /// <summary>Nearest-neighbour scaled image (straight ARGB) into the rectangle [x1,x2) x [y1,y2).</summary>
        public void Image(int x1, int y1, int x2, int y2, uint[] px, int iw, int ih)
        {
            if (x2 <= x1 || y2 <= y1) return;
            int w = x2 - x1, h = y2 - y1;
            int cx1 = Math.Max(x1, _cx1), cy1 = Math.Max(y1, _cy1), cx2 = Math.Min(x2, _cx2), cy2 = Math.Min(y2, _cy2);
            for (int y = cy1; y < cy2; y++)
            {
                int sy = (int)((long)(y - y1) * ih / h), row = y * _w, srow = sy * iw;
                for (int x = cx1; x < cx2; x++)
                {
                    uint c = px[srow + (int)((long)(x - x1) * iw / w)];
                    int a = (int)(c >> 24);
                    if (a == 0) continue;
                    if (a == 255) _b[row + x] = c;
                    else Blend(row + x, c, a);
                }
            }
        }

        void Plot(int x, int y, uint c, float cov)
        {
            if (x < _cx1 || x >= _cx2 || y < _cy1 || y >= _cy2) return;
            int a = (int)((c >> 24) * Math.Clamp(cov, 0f, 1f) + 0.5f);
            Blend(y * _w + x, c, a);
        }

        public void Line(float x1, float y1, float x2, float y2, float w, uint c)
        {
            if ((c >> 24) == 0) return;
            float dx = x2 - x1, dy = y2 - y1;
            float len2 = dx * dx + dy * dy;
            float hw = w / 2;
            int pad = (int)MathF.Ceiling(hw) + 1;
            if (len2 < 1e-6f)
            {
                Circle(x1, y1, hw, 0, c, 0);
                return;
            }
            bool steepX = Math.Abs(dx) >= Math.Abs(dy);
            if (steepX)
            {
                if (x2 < x1) { (x1, x2) = (x2, x1); y1 = y2; dx = -dx; dy = -dy; } // y2 is not needed below
                int xs = (int)MathF.Floor(x1 - hw) - 1, xe = (int)MathF.Ceiling(x2 + hw) + 1;
                for (int x = Math.Max(xs, _cx1); x <= Math.Min(xe, _cx2 - 1); x++)
                {
                    float t = Math.Clamp((x + 0.5f - x1) / dx, 0, 1);
                    float yc = y1 + t * dy;
                    for (int y = (int)MathF.Floor(yc) - pad - (int)Math.Abs(dy / dx) - 1; y <= (int)MathF.Floor(yc) + pad + (int)Math.Abs(dy / dx) + 1; y++)
                        Plot(x, y, c, hw + 0.5f - Dist(x + 0.5f, y + 0.5f, x1, y1, dx, dy, len2));
                }
            }
            else
            {
                if (y2 < y1) { x1 = x2; (y1, y2) = (y2, y1); dx = -dx; dy = -dy; } // x2 is not needed below
                int ys = (int)MathF.Floor(y1 - hw) - 1, ye = (int)MathF.Ceiling(y2 + hw) + 1;
                for (int y = Math.Max(ys, _cy1); y <= Math.Min(ye, _cy2 - 1); y++)
                {
                    float t = Math.Clamp((y + 0.5f - y1) / dy, 0, 1);
                    float xc = x1 + t * dx;
                    for (int x = (int)MathF.Floor(xc) - pad - (int)Math.Abs(dx / dy) - 1; x <= (int)MathF.Floor(xc) + pad + (int)Math.Abs(dx / dy) + 1; x++)
                        Plot(x, y, c, hw + 0.5f - Dist(x + 0.5f, y + 0.5f, x1, y1, dx, dy, len2));
                }
            }
        }

        static float Dist(float px, float py, float x1, float y1, float dx, float dy, float len2)
        {
            float t = Math.Clamp(((px - x1) * dx + (py - y1) * dy) / len2, 0, 1);
            float qx = x1 + t * dx - px, qy = y1 + t * dy - py;
            return MathF.Sqrt(qx * qx + qy * qy);
        }

        public void Circle(float cx, float cy, float rad, float w, uint fill, uint outline)
        {
            bool hasFill = (fill >> 24) != 0, hasLine = (outline >> 24) != 0 && w > 0;
            if (!hasFill && !hasLine) return;
            float ext = rad + w + 1;
            for (int y = (int)MathF.Floor(cy - ext); y <= (int)MathF.Ceiling(cy + ext); y++)
            {
                if (y < _cy1 || y >= _cy2) continue;
                for (int x = (int)MathF.Floor(cx - ext); x <= (int)MathF.Ceiling(cx + ext); x++)
                {
                    if (x < _cx1 || x >= _cx2) continue;
                    float d = MathF.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    if (hasFill) Plot(x, y, fill, rad - d + 0.5f);
                    if (hasLine) Plot(x, y, outline, w / 2 + 0.5f - Math.Abs(d - (hasFill ? rad - w / 2 : rad)));
                }
            }
        }
    }

    // ---------------------------------------------------------------- compositing helpers

    /// <summary>Alpha-composites a premultiplied overlay buffer onto an opaque 0x00RRGGBB / 0xFFRRGGBB frame of the same size (screenshots).</summary>
    public static void CompositeOnto(uint[] dstOpaque, uint[] overlayPremul, int count)
    {
        for (int i = 0; i < count; i++)
        {
            uint o = overlayPremul[i];
            uint a = o >> 24;
            if (a == 0) continue;
            if (a == 255) { dstOpaque[i] = o | 0xFF000000; continue; }
            uint d = dstOpaque[i], ia = 255 - a;
            uint r = ((o >> 16) & 255) + (((d >> 16) & 255) * ia + 127) / 255;
            uint g = ((o >> 8) & 255) + (((d >> 8) & 255) * ia + 127) / 255;
            uint b = (o & 255) + ((d & 255) * ia + 127) / 255;
            dstOpaque[i] = 0xFF000000 | (Math.Min(r, 255u) << 16) | (Math.Min(g, 255u) << 8) | Math.Min(b, 255u);
        }
    }
}
