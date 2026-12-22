using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>
/// A handheld frame for the Lynx, drawn in code in the app's procedural style: an original design (a wide dark case with
/// rounded grips, the screen in a bezel in the middle, a direction pad on the left, two round buttons on the right, the option
/// and pause keys around the screen, speaker slots). No logos or names. A picture turned on its side (a game played with the
/// Lynx held upright) gets no frame.
/// </summary>
sealed class LynxFrame : IFramePainter
{
    const uint CaseEdge = 0xFF101214, Case = 0xFF2B2E33, Grip = 0xFF232529, Bezel = 0xFF0E0F11, Key = 0xFF4A4E55, KeyDark = 0xFF3A3D43,
        Slot = 0xFF17191C, Lamp = 0xFF5BC26A;

    const double BodyUnits = 2.9;

    public FrameLayout Layout(int viewWidth, int viewHeight, double pictureAspect)
    {
        if (pictureAspect < 1) return default;
        // the case is 2.9 units wide by 1.15 tall; the screen opening 1.3 units wide in the middle
        double unit = Math.Min(viewWidth / BodyUnits, viewHeight / 1.15);
        if (unit < 70) return default;
        int bw = (int)(unit * BodyUnits), bh = (int)(unit * 1.15);
        int bx = (viewWidth - bw) / 2, by = (viewHeight - bh) / 2;
        int sw = (int)(unit * 1.3), sh = (int)(sw / pictureAspect);
        var screen = new PixelRect(bx + (bw - sw) / 2, by + (bh - sh) / 2 - (int)(unit * 0.03), sw, sh);
        return new FrameLayout(screen, new PixelRect(bx, by, bw, bh));
    }

    public void Paint(Span<uint> p, int w, int h, FrameLayout layout, PixelRect picture)
    {
        var b = layout.Body;
        double u = b.Width / BodyUnits;
        int r = (int)(u * 0.32);
        Shapes.RoundRect(p, w, h, b.X, b.Y, b.Width, b.Height, r, CaseEdge);
        Shapes.RoundRect(p, w, h, b.X + 3, b.Y + 3, b.Width - 6, b.Height - 6, r - 2, Case);
        // the grips: darker bands at both ends
        Shapes.RoundRect(p, w, h, b.X + 6, b.Y + (int)(u * 0.08), (int)(u * 0.5), b.Height - (int)(u * 0.16), r - 6, Grip);
        Shapes.RoundRect(p, w, h, b.X + b.Width - 6 - (int)(u * 0.5), b.Y + (int)(u * 0.08), (int)(u * 0.5), b.Height - (int)(u * 0.16), r - 6, Grip);
        var s = layout.Screen;
        int m = (int)(u * 0.07);
        Shapes.RoundRect(p, w, h, s.X - m, s.Y - m, s.Width + 2 * m, s.Height + 2 * m, m, Bezel);
        // the power lamp under the screen's left corner
        Shapes.Disc(p, w, h, s.X - m / 2, s.Y + s.Height + m / 2, Math.Max(2, (int)(u * 0.018)), Lamp);
        // the direction pad
        int cx = b.X + (int)(u * 0.55), cy = b.Y + b.Height / 2, arm = (int)(u * 0.09);
        Shapes.Disc(p, w, h, cx, cy, (int)(arm * 2.2), KeyDark);
        Shapes.Rect(p, w, h, cx - arm * 3 / 2, cy - arm / 2, arm * 3, arm, Key);
        Shapes.Rect(p, w, h, cx - arm / 2, cy - arm * 3 / 2, arm, arm * 3, Key);
        // A and B
        int br = (int)(u * 0.085);
        Shapes.Disc(p, w, h, b.X + b.Width - (int)(u * 0.62), cy + (int)(u * 0.12), br, Key);
        Shapes.Disc(p, w, h, b.X + b.Width - (int)(u * 0.40), cy - (int)(u * 0.12), br, Key);
        // option 1, option 2 and pause: small keys beside the screen
        int kw = (int)(u * 0.1), kh = Math.Max(3, (int)(u * 0.045));
        Shapes.RoundRect(p, w, h, s.X + s.Width + m + (int)(u * 0.08), s.Y + (int)(u * 0.05), kw, kh, kh / 2, Key);
        Shapes.RoundRect(p, w, h, s.X + s.Width + m + (int)(u * 0.08), s.Y + s.Height - kh - (int)(u * 0.05), kw, kh, kh / 2, Key);
        Shapes.RoundRect(p, w, h, s.X - m - (int)(u * 0.08) - kw, s.Y + s.Height - kh - (int)(u * 0.05), kw, kh, kh / 2, Key);
        // speaker slots on the right grip
        for (int i = 0; i < 5; i++)
            Shapes.Rect(p, w, h, b.X + b.Width - (int)(u * 0.46) + i * (int)(u * 0.06), b.Y + b.Height - (int)(u * 0.24),
                Math.Max(1, (int)(u * 0.02)), (int)(u * 0.12), Slot);
        _ = picture;
    }
}

/// <summary>Filled shapes for the frames.</summary>
static class Shapes
{
    public static void Rect(Span<uint> p, int w, int h, int x, int y, int rw, int rh, uint c)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(w, x + rw), y1 = Math.Min(h, y + rh);
        for (int yy = y0; yy < y1; yy++) if (x1 > x0) p.Slice(yy * w + x0, x1 - x0).Fill(c);
    }

    public static void RoundRect(Span<uint> p, int w, int h, int x, int y, int rw, int rh, int radius, uint c)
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

    public static void Disc(Span<uint> p, int w, int h, int cx, int cy, int r, uint c)
    {
        for (int yy = Math.Max(0, cy - r); yy <= Math.Min(h - 1, cy + r); yy++)
        {
            int dx = (int)Math.Sqrt(Math.Max(0, r * r - (yy - cy) * (yy - cy)));
            int x0 = Math.Max(0, cx - dx), x1 = Math.Min(w, cx + dx + 1);
            if (x1 > x0) p.Slice(yy * w + x0, x1 - x0).Fill(c);
        }
    }
}
