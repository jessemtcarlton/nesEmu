namespace NesCore.Display;

/// <summary>
/// The current TV frame image of one view: regenerated only when the style, the view size or the picture's place changes
/// (style switch, resize, aspect / crop / integer-scaling change), never per frame; the pixel buffer is reused while the
/// size stays the same. Not thread-safe: each renderer owns one and uses it from its drawing thread.
/// </summary>
public sealed class TvFrameCache
{
    static int _nextVersion;

    /// <summary>Premultiplied 0xAARRGGBB, <see cref="Width"/> x <see cref="Height"/> (the buffer may be larger).</summary>
    public uint[] Pixels { get; private set; } = [];
    public int Width { get; private set; }
    public int Height { get; private set; }
    public TvFrameStyle Style { get; private set; }
    public TvFrameLayout Layout { get; private set; }
    /// <summary>Changes (process-wide unique) whenever the pixels change: renderers re-upload their texture when it differs.</summary>
    public int Version { get; private set; }
    /// <summary>Milliseconds the last regeneration took.</summary>
    public double LastRenderMs { get; private set; }

    /// <summary>
    /// Brings the image up to date for these options and view size. Returns false (and keeps nothing to draw) when no frame
    /// is shown: another filter than CRT, style None, or a view too small for a frame.
    /// </summary>
    public bool Update(DisplayOptions o, int viewW, int viewH)
    {
        ArgumentNullException.ThrowIfNull(o);
        var style = o.ActiveTvFrame;
        var l = style == TvFrameStyle.None ? default : TvFrame.Layout(style, o, viewW, viewH);
        if (!l.Valid) return false;
        if (style == Style && viewW == Width && viewH == Height && l == Layout && Version != 0) return true;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (Pixels.Length != viewW * viewH) Pixels = new uint[viewW * viewH];
        TvFrame.Render(style, l, Pixels, viewW, viewH);
        Style = style; Width = viewW; Height = viewH; Layout = l;
        Version = Interlocked.Increment(ref _nextVersion);
        LastRenderMs = sw.Elapsed.TotalMilliseconds;
        return true;
    }
}
