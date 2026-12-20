using BeamRacer.Sdk;
using NesCore.Systems;

namespace NesCore.Display;

// A plugin platform's own frame (TvFrameStyle.PlatformFrame): the plugin's IFramePainter says where its screen goes and paints
// the case; the picture is fitted into the screen here, as for the app's frames (aspect, integer scaling). A painter that throws
// or answers nonsense gives no frame: the picture is drawn without one.
public static partial class TvFrame
{
    static TvFrameLayout PlatformLayout(DisplayOptions o, int viewW, int viewH)
    {
        if (Platforms.Find(o.System)?.Frame is not { } painter) return default;
        FrameLayout fl;
        try { fl = painter.Layout(viewW, viewH, DisplayGeometry.DisplayAspect(o)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return default; } // a broken painter: no frame
        var s = fl.Screen;
        if (fl.IsEmpty || s.X < 0 || s.Y < 0 || s.X + s.Width > viewW || s.Y + s.Height > viewH || s.Width < 16 || s.Height < 16) return default;
        var fit = DisplayGeometry.FitRect(o, s.Width, s.Height);
        if (fit.W <= 0 || fit.H <= 0) return default;
        var pic = new IntRect(s.X + (s.Width - fit.W) / 2, s.Y + (s.Height - fit.H) / 2, fit.W, fit.H);
        var b = fl.Body;
        return new TvFrameLayout(true, pic, new IntRect(s.X, s.Y, s.Width, s.Height), b.X, b.Y, b.Width, b.Height, s.Height)
        {
            Owner = (int)o.System,
        };
    }

    static void PaintPlatform(in TvFrameLayout l, uint[] dst, int w, int h)
    {
        if (Platforms.Find((ConsoleSystem)l.Owner)?.Frame is not { } painter) return;
        var pic = new PixelRect(l.Picture.X, l.Picture.Y, l.Picture.W, l.Picture.H);
        var layout = new FrameLayout(new PixelRect(l.Opening.X, l.Opening.Y, l.Opening.W, l.Opening.H),
            new PixelRect((int)l.BodyX, (int)l.BodyY, (int)l.BodyW, (int)l.BodyH));
        try { painter.Paint(dst.AsSpan(0, w * h), w, h, layout, pic); }
        catch (Exception e) when (e is not OutOfMemoryException) { Array.Clear(dst, 0, w * h); } // a broken painter: no frame
        // the picture's rectangle stays see-through whatever the painter did there, so a frame never hides the game
        for (int y = Math.Max(0, pic.Y); y < Math.Min(h, pic.Y + pic.Height); y++)
            Array.Clear(dst, y * w + Math.Max(0, pic.X), Math.Max(0, Math.Min(w, pic.X + pic.Width) - Math.Max(0, pic.X)));
    }
}
