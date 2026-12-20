using BeamRacer.Sdk;

namespace Glimmer;

/// <summary>
/// Glimmer's own handheld frame, drawn in code: a rounded teal case with the screen in its upper part, a d-pad and two buttons
/// below. <see cref="Layout"/> says where the screen goes for a view size; <see cref="Paint"/> draws the case into the app's
/// bitmap (the picture's rectangle is left alone: the app draws the game there).
/// </summary>
sealed class GlimmerFrame : IFramePainter
{
    const uint Case = 0xFF2A9D8F, Edge = 0xFF1E7067, Bezel = 0xFF203040, Dark = 0xFF16222E, Accent = 0xFFE9C46A;

    public FrameLayout Layout(int viewWidth, int viewHeight, double pictureAspect)
    {
        // the case is 1.0 wide by 1.55 tall (units of its width); the screen opening is 0.78 wide at 0.11 from the top
        double unit = Math.Min(viewWidth, viewHeight / 1.55);
        if (unit < 64) return default; // too small for a frame: the picture alone
        int bw = (int)unit, bh = (int)(unit * 1.55);
        int bx = (viewWidth - bw) / 2, by = (viewHeight - bh) / 2;
        int sw = (int)(unit * 0.78), sh = (int)(sw / Math.Max(0.5, pictureAspect));
        var screen = new PixelRect(bx + (bw - sw) / 2, by + (int)(unit * 0.11), sw, sh);
        return new FrameLayout(screen, new PixelRect(bx, by, bw, bh));
    }

    public void Paint(Span<uint> pixels, int width, int height, FrameLayout layout, PixelRect picture)
    {
        var b = layout.Body;
        double u = b.Width;
        RoundRect(pixels, width, height, b.X, b.Y, b.Width, b.Height, (int)(u * 0.08), Edge);
        RoundRect(pixels, width, height, b.X + 3, b.Y + 3, b.Width - 6, b.Height - 6, (int)(u * 0.08) - 2, Case);
        var s = layout.Screen;
        int m = (int)(u * 0.04);
        RoundRect(pixels, width, height, s.X - m, s.Y - m, s.Width + 2 * m, s.Height + 2 * m, m, Bezel);
        // the power light
        Disc(pixels, width, height, s.X - m / 2, s.Y + s.Height / 3, Math.Max(2, m / 4), Accent);
        int cy = s.Y + s.Height + (int)(u * 0.28);
        // d-pad
        int arm = (int)(u * 0.06), cx = b.X + (int)(u * 0.25);
        Rect(pixels, width, height, cx - arm * 3 / 2, cy - arm / 2, arm * 3, arm, Dark);
        Rect(pixels, width, height, cx - arm / 2, cy - arm * 3 / 2, arm, arm * 3, Dark);
        // A and B
        int r = (int)(u * 0.055);
        Disc(pixels, width, height, b.X + (int)(u * 0.68), cy + r / 2, r, Dark);
        Disc(pixels, width, height, b.X + (int)(u * 0.82), cy - r, r, Dark);
        // Select and Start
        int py = cy + (int)(u * 0.2);
        RoundRect(pixels, width, height, b.X + (int)(u * 0.36), py, (int)(u * 0.11), Math.Max(2, (int)(u * 0.03)), 2, Edge);
        RoundRect(pixels, width, height, b.X + (int)(u * 0.53), py, (int)(u * 0.11), Math.Max(2, (int)(u * 0.03)), 2, Edge);
        // speaker slots
        for (int i = 0; i < 4; i++)
            Rect(pixels, width, height, b.X + (int)(u * (0.72 + i * 0.05)), b.Y + b.Height - (int)(u * 0.16), Math.Max(1, (int)(u * 0.015)), (int)(u * 0.09), Edge);
        _ = picture; // the app draws the game into the picture rectangle after this
    }

    static void Rect(Span<uint> p, int w, int h, int x, int y, int rw, int rh, uint c)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(w, x + rw), y1 = Math.Min(h, y + rh);
        for (int yy = y0; yy < y1; yy++) p.Slice(yy * w + x0, Math.Max(0, x1 - x0)).Fill(c);
    }

    static void RoundRect(Span<uint> p, int w, int h, int x, int y, int rw, int rh, int radius, uint c)
    {
        radius = Math.Clamp(radius, 0, Math.Min(rw, rh) / 2);
        for (int yy = Math.Max(0, y); yy < Math.Min(h, y + rh); yy++)
        {
            int dy = yy < y + radius ? y + radius - yy : yy >= y + rh - radius ? yy - (y + rh - radius - 1) : 0;
            int inset = dy == 0 ? 0 : radius - (int)Math.Sqrt(Math.Max(0, radius * radius - dy * dy));
            int x0 = Math.Max(0, x + inset), x1 = Math.Min(w, x + rw - inset);
            if (x1 > x0) p.Slice(yy * w + x0, x1 - x0).Fill(c);
        }
    }

    static void Disc(Span<uint> p, int w, int h, int cx, int cy, int r, uint c)
    {
        for (int yy = Math.Max(0, cy - r); yy <= Math.Min(h - 1, cy + r); yy++)
        {
            int dx = (int)Math.Sqrt(Math.Max(0, r * r - (yy - cy) * (yy - cy)));
            int x0 = Math.Max(0, cx - dx), x1 = Math.Min(w, cx + dx + 1);
            if (x1 > x0) p.Slice(yy * w + x0, x1 - x0).Fill(c);
        }
    }
}
