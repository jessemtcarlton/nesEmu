namespace NesCore.Display;

/// <summary>
/// One finished TV frame image (<see cref="TvFrameBaker"/>): never changes once published, so a drawing thread can use it
/// while the next one is generated.
/// </summary>
public sealed class TvFrameImage
{
    /// <summary>Premultiplied pixels, <see cref="Width"/> x <see cref="Height"/>: 0xAARRGGBB, or R,G,B,A byte order when the
    /// baker was made with rgbaOrder. Empty when the baker was told not to keep them (the host copied them in its prepare step).</summary>
    public uint[] Pixels { get; internal set; } = [];
    public int Width { get; init; }
    public int Height { get; init; }
    public TvFrameStyle Style { get; init; }
    public TvFrameLayout Layout { get; init; }
    /// <summary>Process-wide unique: a renderer keeps a texture per version.</summary>
    public int Version { get; init; }
    /// <summary>The parts that aren't fully transparent (<see cref="TvFrameCache.Regions"/>).</summary>
    public IReadOnlyList<TvFrameRegion> Regions { get; init; } = [];
    /// <summary>Whatever the host's prepare step made from the pixels (a direct buffer for an upload), set before publishing.</summary>
    public object? HostData { get; set; }
    /// <summary>Milliseconds the render and the region search took.</summary>
    public double RenderMs { get; init; }

    internal bool Matches(TvFrameStyle s, in TvFrameLayout l, int w, int h) => s == Style && w == Width && h == Height && l == Layout;
}

/// <summary>
/// TV frame images generated on a background thread, for a drawing thread that must never wait for one. A new image takes
/// from tens to hundreds of milliseconds (more on a phone), which on the drawing thread meant a run of missed frames and an
/// audio gap on every rotation or resize. <see cref="Get"/> returns the image for the current style, layout and view size
/// when it is ready and otherwise starts making it and returns null (the caller draws the picture without its frame for
/// those few frames). The last <see cref="Keep"/> images are kept, so turning a phone back to the previous orientation
/// finds its image ready. Thread-safe.
/// </summary>
public sealed class TvFrameBaker
{
    /// <summary>Images kept (portrait and landscape).</summary>
    public const int Keep = 2;

    readonly bool _rgba, _keepPixels;
    readonly Action<TvFrameImage>? _prepare;
    readonly object _lk = new();
    readonly List<TvFrameImage> _ready = new(); // most recently used first
    (TvFrameStyle Style, TvFrameLayout Layout, int W, int H)? _wanted;
    bool _running;
    static int _nextVersion;

    /// <param name="rgbaOrder">Store pixels as R,G,B,A bytes (OpenGL ES, Android bitmaps) instead of 0xAARRGGBB.</param>
    /// <param name="prepare">Runs on the background thread after rendering, before the image is published (e.g. copies the
    /// pixels into an upload buffer and sets <see cref="TvFrameImage.HostData"/>).</param>
    /// <param name="keepPixels">False: drop <see cref="TvFrameImage.Pixels"/> after the prepare step (it made its own copy).</param>
    public TvFrameBaker(bool rgbaOrder = false, Action<TvFrameImage>? prepare = null, bool keepPixels = true)
    {
        _rgba = rgbaOrder; _prepare = prepare; _keepPixels = keepPixels || prepare == null;
    }

    /// <summary>Layout of the frame for the last <see cref="Get"/> (valid as soon as it is known, before its image is ready).</summary>
    public TvFrameLayout Layout { get; private set; }

    /// <summary>The last background failure, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Raised on the background thread when a new image is ready: a paused view repaints to show it.</summary>
    public event Action? Ready;

    /// <summary>True while an image is being generated.</summary>
    public bool Busy { get { lock (_lk) return _running; } }

    /// <summary>
    /// The frame image for these options and view size, or null: no frame is shown (another filter than CRT, style None, a
    /// view too small) or its image is still being generated (started here if needed). Cheap: call it every frame.
    /// </summary>
    public TvFrameImage? Get(DisplayOptions o, int viewW, int viewH)
    {
        ArgumentNullException.ThrowIfNull(o);
        var style = o.ActiveTvFrame;
        var l = style == TvFrameStyle.None || viewW <= 0 || viewH <= 0 ? default : TvFrame.Layout(style, o, viewW, viewH);
        Layout = l;
        if (!l.Valid) return null;
        lock (_lk)
        {
            for (int i = 0; i < _ready.Count; i++)
            {
                var img = _ready[i];
                if (!img.Matches(style, l, viewW, viewH)) continue;
                if (i > 0) { _ready.RemoveAt(i); _ready.Insert(0, img); }
                return img;
            }
            _wanted = (style, l, viewW, viewH); // the latest request wins: a resize drag asks for many sizes, only the last is made
            if (!_running)
            {
                _running = true;
                ThreadPool.UnsafeQueueUserWorkItem(_ => Work(), null);
            }
            return null;
        }
    }

    /// <summary>
    /// <see cref="Get"/>, waiting up to <paramref name="timeoutMs"/> for the image: for one-off captures (a screenshot of the
    /// whole view), never for the drawing loop.
    /// </summary>
    public TvFrameImage? GetOrWait(DisplayOptions o, int viewW, int viewH, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (Get(o, viewW, viewH) is { } img) return img;
            if (!Layout.Valid) return null;
            lock (_lk)
            {
                long left = timeoutMs - sw.ElapsedMilliseconds;
                if (left <= 0) return null;
                if (_running) Monitor.Wait(_lk, (int)Math.Min(left, 100));
            }
        }
    }

    /// <summary>Generates until no request is outstanding (background thread).</summary>
    void Work()
    {
        while (true)
        {
            (TvFrameStyle Style, TvFrameLayout Layout, int W, int H) k;
            lock (_lk)
            {
                if (_wanted is not { } w || _ready.Exists(r => r.Matches(w.Style, w.Layout, w.W, w.H))) { _wanted = null; _running = false; Monitor.PulseAll(_lk); return; }
                k = w;
            }
            try
            {
                var img = Make(k.Style, k.Layout, k.W, k.H);
                lock (_lk)
                {
                    _ready.Insert(0, img);
                    if (_ready.Count > Keep) _ready.RemoveRange(Keep, _ready.Count - Keep);
                    Error = null;
                    Monitor.PulseAll(_lk);
                }
                Ready?.Invoke();
            }
            catch (Exception ex)
            {
                lock (_lk) { Error = ex.Message; _wanted = null; _running = false; Monitor.PulseAll(_lk); }
                return;
            }
        }
    }

    TvFrameImage Make(TvFrameStyle style, in TvFrameLayout l, int w, int h)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var px = new uint[w * h];
        TvFrame.Render(style, l, px, w, h);
        var regions = TvFrameCache.FindRegions(px, w, h); // alpha is the top byte in both orders, so before or after the swap
        if (_rgba)
            for (int i = 0; i < px.Length; i++) { uint v = px[i]; px[i] = (v & 0xFF00FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu); }
        var img = new TvFrameImage
        {
            Pixels = px, Width = w, Height = h, Style = style, Layout = l, Regions = regions,
            Version = Interlocked.Increment(ref _nextVersion), RenderMs = sw.Elapsed.TotalMilliseconds,
        };
        if (_prepare != null)
        {
            _prepare(img);
            if (!_keepPixels) img.Pixels = [];
        }
        return img;
    }
}
