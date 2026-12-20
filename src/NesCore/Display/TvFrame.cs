namespace NesCore.Display;

/// <summary>
/// Retro TV frames for the CRT filter: a TV set (or arcade bezel) drawn procedurally around the picture, shared by the desktop
/// and Android renderers. <see cref="Layout"/> is cheap arithmetic (it decides where the picture goes, so pointer mapping uses
/// it too); <see cref="Render"/> paints the frame into a premultiplied ARGB image of the whole view once per style and size
/// (<see cref="TvFrameCache"/>): opaque around the TV, transparent in the screen opening apart from the glass (inner shadow,
/// reflection), so it is blended over the picture. All artwork is generated here, nothing is loaded.
/// </summary>
public static partial class TvFrame
{
    /// <summary>Menu names, indexed by <see cref="TvFrameStyle"/>.</summary>
    public static readonly string[] Names = ["None", "70s wood console", "80s silver portable", "90s black TV", "Arcade cabinet",
                                             "Grey brick handheld", "Pocket colour handheld", "Wide handheld", "The platform's own frame", "Tiny handheld"];

    /// <summary>A handheld console (an LCD in a hand-held case) rather than a TV set: TvFrame.Handheld.cs.</summary>
    public static bool IsHandheld(TvFrameStyle s) => s is TvFrameStyle.HandheldBrick or TvFrameStyle.HandheldPocket or TvFrameStyle.HandheldWide
        or TvFrameStyle.HandheldTiny;

    /// <summary>Display name of a style.</summary>
    public static string Name(TvFrameStyle s) => (int)s >= 0 && (int)s < Names.Length ? Names[(int)s] : Names[0];

    /// <summary>
    /// Proportions of one style. Tube: the dark glass border between picture and opening edge, as a fraction of the picture
    /// height. Margins: the body around the opening, in opening heights. Pad: free room around the body, as a fraction of
    /// the view's shorter side (0 = the frame fills the view, as the arcade cabinet does). Radius: the opening's corner
    /// radius in opening heights (the tube's shape: rounder on the older sets, squarer on the 90s flat-square tube). MinOpening:
    /// a portrait opening's body is at least as wide as an opening this many opening heights wide (the arcade cabinet keeps its width, and room
    /// for its controls, when a vertical game's monitor is turned on its side: the bezel fills the sides).
    /// </summary>
    readonly record struct Geom(float Tube, float Left, float Right, float Top, float Bottom, float Pad, float Radius, float MinOpening = 0);

    static Geom GeomOf(TvFrameStyle s) => s switch
    {
        TvFrameStyle.WoodConsole => new(0.035f, 0.15f, 0.62f, 0.13f, 0.27f, 0.035f, 0.06f),
        TvFrameStyle.SilverPortable => new(0.035f, 0.10f, 0.42f, 0.20f, 0.12f, 0.04f, 0.06f),
        TvFrameStyle.BlackTv => new(0.035f, 0.075f, 0.075f, 0.075f, 0.20f, 0.04f, 0.035f),
        _ => new(0.03f, 0.10f, 0.10f, 0.48f, 0.50f, 0f, 0.06f, 1.39f), // 4:3 plus the tube border
    };

    /// <summary>Width of the body's middle part: the opening, or for a portrait opening the narrowest the style allows.</summary>
    static double Middle(in Geom g, double ow, double oh) => ow >= oh ? ow : Math.Max(ow, g.MinOpening * oh);

    /// <summary>
    /// Where the picture, the opening and the body go for a style in a viewW x viewH view. The picture keeps the options'
    /// aspect ratio and integer scaling inside the opening. Not <see cref="TvFrameLayout.Valid"/> for None or a view too small
    /// for a frame (the picture is then drawn without one).
    /// </summary>
    public static TvFrameLayout Layout(TvFrameStyle s, DisplayOptions o, int viewW, int viewH)
    {
        if (s == TvFrameStyle.None || !Enum.IsDefined(s) || viewW < 64 || viewH < 64) return default;
        ArgumentNullException.ThrowIfNull(o);
        if (IsHandheld(s)) return HandheldLayout(s, o, viewW, viewH);
        if (s == TvFrameStyle.PlatformFrame) return PlatformLayout(o, viewW, viewH);
        var g = GeomOf(s);
        double a = DisplayGeometry.DisplayAspect(o), t = g.Tube;
        // per unit of picture height: opening (a + 2t) x (1 + 2t), body around it
        double kw = Middle(g, a + 2 * t, 1 + 2 * t) + (g.Left + g.Right) * (1 + 2 * t), kh = (1 + 2 * t) * (1 + g.Top + g.Bottom);
        double pad = g.Pad * Math.Min(viewW, viewH);
        // (a pixel to spare: the rounding of the tube border must not push a frame that fills the view past its edge)
        double p = Math.Min((viewW - 2 * pad - 1) / kw, (viewH - 2 * pad - 1) / kh);
        if (p < 32) return default;
        var fit = DisplayGeometry.FitRect(o, (int)Math.Floor(p * a), (int)Math.Floor(p));
        if (fit.W <= 0 || fit.H <= 0) return default;
        int tube = (int)Math.Round(fit.H * t);
        int ow = fit.W + 2 * tube, oh = fit.H + 2 * tube;
        double mid = Middle(g, ow, oh), bw = mid + (g.Left + g.Right) * oh, bh = oh * (1 + g.Top + g.Bottom);
        double bx = (viewW - bw) / 2, by = (viewH - bh) / 2;
        int ox = (int)Math.Round(bx + g.Left * oh + (mid - ow) / 2), oy = (int)Math.Round(by + g.Top * oh);
        return new TvFrameLayout(true, new IntRect(ox + tube, oy + tube, fit.W, fit.H), new IntRect(ox, oy, ow, oh),
            (float)bx, (float)by, (float)bw, (float)bh, oh)
        {
            Warp = DisplayGeometry.Curved(o) ? DisplayGeometry.CrtWarpAmount : 0,
            VerticalTube = DisplayGeometry.Curved(o) && o.VerticalScan,
            Glass = o.TvGlass,
        };
    }

    /// <summary>
    /// The view size (at least) that shows the picture at exactly <paramref name="picW"/> x <paramref name="picH"/> inside the
    /// frame, for sizing a window to "Nx" with a frame on. Returns the picture size itself for None.
    /// </summary>
    public static (int W, int H) ViewSizeFor(TvFrameStyle s, int picW, int picH)
    {
        if (s == TvFrameStyle.None || !Enum.IsDefined(s)) return (picW, picH);
        if (IsHandheld(s)) return HandheldViewSize(s, picW, picH);
        if (s == TvFrameStyle.PlatformFrame) return (picW * 3 / 2, picH * 3 / 2); // room for a plugin's case (its layout decides)
        var g = GeomOf(s);
        int tube = (int)Math.Round(picH * g.Tube);
        double ow = picW + 2 * tube, oh = picH + 2 * tube;
        double bw = Middle(g, ow, oh) + (g.Left + g.Right) * oh, bh = oh * (1 + g.Top + g.Bottom);
        // the padding is a fraction of the shorter view side
        double vw, vh;
        if (bw >= bh) { vh = bh / (1 - 2 * g.Pad); vw = bw + 2 * g.Pad * vh; }
        else { vw = bw / (1 - 2 * g.Pad); vh = bh + 2 * g.Pad * vw; }
        return ((int)Math.Ceiling(vw) + 5, (int)Math.Ceiling(vh) + 5);
    }

    /// <summary>
    /// Paints the frame for a layout into <paramref name="dst"/> (premultiplied 0xAARRGGBB, w x h, overwritten). Takes a few
    /// to a few dozen milliseconds: call it when the style or size changes, never per frame (<see cref="TvFrameCache"/>).
    /// </summary>
    public static void Render(TvFrameStyle s, in TvFrameLayout l, uint[] dst, int w, int h)
    {
        ArgumentNullException.ThrowIfNull(dst);
        if ((long)w * h > dst.Length || w <= 0 || h <= 0) throw new ArgumentException($"buffer too small for {w}x{h}");
        Array.Clear(dst, 0, w * h);
        if (!l.Valid) return;
        if (s == TvFrameStyle.PlatformFrame) { PaintPlatform(l, dst, w, h); return; }
        Paint(s, l, new TvPainter(dst, w, h));
    }

    /// <summary>
    /// The frame's parts (body, screen surround, knobs with their tick rings, plates, grilles, buttons...) with the part each
    /// sits on, without painting anything: for the layout checks (parts stay inside their parent and clear of each other).
    /// </summary>
    public static IReadOnlyList<TvPart> PartsOf(TvFrameStyle s, in TvFrameLayout l, int w, int h)
    {
        var p = new TvPainter(null, w, h) { Parts = [] };
        if (l.Valid && s != TvFrameStyle.PlatformFrame) Paint(s, l, p);
        return p.Parts;
    }

    static void Paint(TvFrameStyle s, in TvFrameLayout l, TvPainter p)
    {
        if (IsHandheld(s)) { PaintHandheld(s, l, p); return; }
        var f = new Frame(l, GeomOf(s).Radius);
        switch (s)
        {
            case TvFrameStyle.WoodConsole: PaintWood(p, f); break;
            case TvFrameStyle.SilverPortable: PaintSilver(p, f); break;
            case TvFrameStyle.BlackTv: PaintBlack(p, f); break;
            case TvFrameStyle.Arcade: PaintArcade(p, f); break;
            default: return;
        }
        PaintGlass(p, f);
    }
}
