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

    List<TvFrameRegion>? _regions;

    /// <summary>
    /// The parts of the image that aren't fully transparent, as a few rectangles (tiles of <see cref="RegionTile"/> pixels,
    /// merged along rows and then down columns), each marked opaque when every pixel in it is. A renderer draws only these:
    /// the picture inside the screen opening is mostly left alone, and the opaque TV body needs no blending. Worked out once
    /// per image.
    /// </summary>
    public IReadOnlyList<TvFrameRegion> Regions => _regions ??= FindRegions(Pixels, Width, Height);

    /// <summary>Side of the square tiles <see cref="Regions"/> is built from, in pixels.</summary>
    public const int RegionTile = 32;

    internal static List<TvFrameRegion> FindRegions(uint[] px, int w, int h)
    {
        var done = new List<TvFrameRegion>();
        var open = new List<TvFrameRegion>(); // rectangles that reach the bottom of the previous band
        int cols = (w + RegionTile - 1) / RegionTile;
        var kind = new byte[cols]; // 0 transparent, 1 opaque, 2 partly transparent
        for (int y0 = 0; y0 < h; y0 += RegionTile)
        {
            int y1 = Math.Min(h, y0 + RegionTile);
            for (int c = 0; c < cols; c++)
            {
                int x0 = c * RegionTile, x1 = Math.Min(w, x0 + RegionTile);
                bool any = false, all = true;
                for (int y = y0; y < y1 && (all || !any); y++)
                    for (int i = y * w + x0, e = y * w + x1; i < e; i++)
                    {
                        uint a = px[i] >> 24;
                        if (a != 0) any = true;
                        if (a != 0xFF) all = false;
                    }
                kind[c] = (byte)(!any ? 0 : all ? 1 : 2);
            }
            var next = new List<TvFrameRegion>();
            for (int c = 0; c < cols;)
            {
                if (kind[c] == 0) { c++; continue; }
                int s = c;
                while (c < cols && kind[c] == kind[s]) c++;
                int x = s * RegionTile, rw = Math.Min(w, c * RegionTile) - x;
                bool opaque = kind[s] == 1;
                int k = open.FindIndex(r => r.Rect.X == x && r.Rect.W == rw && r.Opaque == opaque);
                if (k >= 0)
                {
                    var r = open[k];
                    open.RemoveAt(k);
                    next.Add(r with { Rect = r.Rect with { H = y1 - r.Rect.Y } });
                }
                else next.Add(new TvFrameRegion(new IntRect(x, y0, rw, y1 - y0), opaque));
            }
            done.AddRange(open); // not continued in this band: finished
            open = next;
        }
        done.AddRange(open);
        return done;
    }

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
        _regions = null;
        LastRenderMs = sw.Elapsed.TotalMilliseconds;
        return true;
    }
}

/// <summary>One rectangle of a TV frame image to draw (<see cref="TvFrameCache.Regions"/>); opaque when no pixel in it is
/// see-through, so it can be drawn without blending.</summary>
public readonly record struct TvFrameRegion(IntRect Rect, bool Opaque);
