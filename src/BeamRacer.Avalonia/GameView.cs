using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The game picture: the shader path (<see cref="GpuPicture"/>, View &gt; Renderer &gt; GPU shaders, where Skia has a GPU) or the CPU path
/// (<see cref="PictureComposer"/>) into a bitmap that Avalonia scales to the destination rectangle, then the TV frame when one
/// is shown (the shared <see cref="NesCore.Display.TvFrameBaker"/>). Each finished frame (<see cref="EmulatorHost.FrameReady"/>, emulation thread)
/// asks for one repaint on the UI thread; frames that arrive before it are folded into it. The slowdown indicator is drawn as
/// in the Windows app: a red square at the picture's top left.
/// </summary>
sealed partial class GameView : Control
{
    readonly AppSession _session;
    readonly PictureComposer _composer = new();
    readonly GpuPicture _gpu = new();
    readonly NesCore.Display.TvFrameBaker _tv = new();
    WriteableBitmap? _tvBitmap;
    int _tvVersion = -1;
    WriteableBitmap? _bitmap;
    int _repaintQueued;
    static readonly IBrush AlertBrush = new SolidColorBrush(Color.FromRgb(255, 32, 32));
    static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xDC));
    const int AlertSize = 4; // console pixels, as the Windows app's DisplayControl.AlertSize

    public GameView(AppSession session)
    {
        _session = session;
        Focusable = true;
        ClipToBounds = true;
        session.Host.FrameReady += OnFrameReady;
        GpuPicture.GpuUnavailable += OnFrameReady; // the CPU path draws the picture again
        InitD3D(); // GameView.D3D.cs: the Direct3D 11 view on Windows
    }

    // Scripts' mouse (emu.getMouseState, input.get, gui.mouse, the bars' m:mouse()) is reported by the shared PointerDevices
    // with the light guns and the paddle (GameView.Pointer.cs: the pointer in device pixels).

    /// <summary>The text shown while no game is loaded.</summary>
    public string Message { get; set; } = "No game loaded.\nFile > Open game… or File > Library…";

    void OnFrameReady()
    {
        if (Interlocked.Exchange(ref _repaintQueued, 1) == 0)
            Dispatcher.UIThread.Post(() =>
            {
                Volatile.Write(ref _repaintQueued, 0);
                if (D3DShown) UpdateD3DHud(); // Direct3D draws the picture itself (GameView.D3D.cs); only its HUD image is made here
                else InvalidateVisual();
            }, DispatcherPriority.Render);
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, bounds);
        if (D3DShown)
        {
            // the native window covers this control: Direct3D draws the picture and everything over it
            D3D?.Invalidate();
            UpdateD3DHud();
            return;
        }
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var host = _session.Host;
        var o = _session.View;
        int vw = (int)(bounds.Width * scale), vh = (int)(bounds.Height * scale);
        var gpu = UsesGpu ? _gpu.Prepare(host, o, vw, vh, scale) : null;
        GpuDrawn = gpu != null;
        if (GpuDrawn) GpuFrames++;
        Rect dest;
        if (gpu != null)
        {
            context.Custom(gpu);
            var g = NesCore.Display.DisplayGeometry.ComputeDestRect(o, vw, vh);
            dest = new Rect(g.X / scale, g.Y / scale, g.W / scale, g.H / scale);
        }
        else
        {
            if (!_composer.Compose(host, o, vw, vh))
            {
                var text = new FormattedText(Message, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 15, TextBrush);
                context.DrawText(text, new Point(Math.Max(0, (bounds.Width - text.Width) / 2), Math.Max(0, (bounds.Height - text.Height) / 2)));
                return;
            }
            var src = _composer.Source;
            if (src.W <= 0 || src.H <= 0) return;
            Upload(src.W, src.H);
            var d = _composer.Dest;
            dest = new Rect(d.X / scale, d.Y / scale, d.W / scale, d.H / scale);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = _composer.Smooth ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None }))
                context.DrawImage(_bitmap!, new Rect(0, 0, src.W, src.H), dest);
        }
        DrawTvFrame(context, o, vw, vh, scale);
        DrawScriptOverlay(context, host, o, vw, vh, scale);
        if (host.AlertActive)
        {
            double px = dest.Height / Math.Max(1, NesCore.Display.DisplayGeometry.ScreenRows(o));
            context.FillRectangle(AlertBrush, new Rect(dest.X, dest.Y, AlertSize * px, AlertSize * px));
        }
        DrawHud(context); // GameView.Hud.cs
    }

    /// <summary>The shader path is chosen (View &gt; Renderer) and Skia draws on a GPU.</summary>
    public bool UsesGpu => _session.Settings.SkiaShaders && !GpuPicture.NoGpu;

    /// <summary>The last frame was drawn by the shader path (false: the CPU path, by choice or because the program did not compile).</summary>
    public bool GpuDrawn { get; private set; }

    /// <summary>Frames handed to the shader path so far (selftest).</summary>
    public int GpuFrames { get; private set; }

    /// <summary>The shader path's last program (selftest).</summary>
    public int GpuProgram => _gpu.Program;

    /// <summary>The TV frame around the picture (CRT filter, a frame style chosen), when its image is ready.</summary>
    unsafe void DrawTvFrame(DrawingContext context, NesCore.Display.DisplayOptions o, int vw, int vh, double scale)
    {
        var img = WaitForTvFrame ? _tv.GetOrWait(o, vw, vh, 10000) : _tv.Get(o, vw, vh);
        if (img == null || img.Width != vw || img.Height != vh) return;
        if (_tvBitmap == null || _tvBitmap.PixelSize.Width != vw || _tvBitmap.PixelSize.Height != vh || img.Version != _tvVersion)
        {
            if (_tvBitmap == null || _tvBitmap.PixelSize.Width != vw || _tvBitmap.PixelSize.Height != vh)
            {
                _tvBitmap?.Dispose();
                _tvBitmap = new WriteableBitmap(new PixelSize(vw, vh), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            }
            using (var fb = _tvBitmap.Lock())
                for (int y = 0; y < vh; y++)
                    new ReadOnlySpan<uint>(img.Pixels, y * vw, vw).CopyTo(new Span<uint>((byte*)fb.Address + (long)y * fb.RowBytes, vw));
            _tvVersion = img.Version;
        }
        TvFrameDrawn = true;
        context.DrawImage(_tvBitmap, new Rect(0, 0, vw, vh), new Rect(0, 0, vw / scale, vh / scale));
    }

    /// <summary>Selftest: wait for the TV frame's image instead of drawing without it until it is ready.</summary>
    public bool WaitForTvFrame { get; set; }

    /// <summary>A TV frame was drawn (selftest).</summary>
    public bool TvFrameDrawn { get; set; }

    WriteableBitmap? _overlayBitmap;
    uint[] _overlayPx = [];
    NesCore.Scripting.OverlayFrame? _overlayDrawn, _inputDrawn;
    int _overlayKey;

    /// <summary>A Lua script's drawing and the input display over the picture (any system), rendered by the shared CPU renderer at the view's device
    /// pixels, so text stays sharp; drawn again only when the script publishes a new frame or the view changes.</summary>
    unsafe void DrawScriptOverlay(DrawingContext context, EmulatorHost host, NesCore.Display.DisplayOptions o, int vw, int vh, double scale)
    {
        var frame = host.Lua.Overlay;
        var input = host.InputDisplay.Frame(host.Core, o); // the input display: cached per input state, the same object while nothing changes
        if (vw <= 0 || vh <= 0) return;
        var view = NesCore.Scripting.OverlayView.From(o, vw, vh);
        NesCore.Scripting.ScriptMargins.Report(view); // gui.margin sizes
        if (frame.IsEmpty && input.IsEmpty) return;
        int key = HashCode.Combine(vw, vh, view.DestX, view.DestY, view.DestW, view.DestH, view.CropLeft, view.CropTop);
        if (_overlayBitmap == null || _overlayBitmap.PixelSize.Width != vw || _overlayBitmap.PixelSize.Height != vh)
        {
            _overlayBitmap?.Dispose();
            _overlayBitmap = new WriteableBitmap(new PixelSize(vw, vh), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _overlayDrawn = null;
        }
        if (!ReferenceEquals(frame, _overlayDrawn) || !ReferenceEquals(input, _inputDrawn) || key != _overlayKey)
        {
            if (_overlayPx.Length != vw * vh) _overlayPx = new uint[vw * vh];
            NesCore.Scripting.OverlayRenderer.Render(frame, view, _overlayPx);
            NesCore.Scripting.OverlayRenderer.RenderOnto(input, view, _overlayPx);
            _inputDrawn = input;
            using (var fb = _overlayBitmap.Lock())
                for (int y = 0; y < vh; y++)
                    new ReadOnlySpan<uint>(_overlayPx, y * vw, vw).CopyTo(new Span<uint>((byte*)fb.Address + (long)y * fb.RowBytes, vw));
            _overlayDrawn = frame;
            _overlayKey = key;
        }
        context.DrawImage(_overlayBitmap, new Rect(0, 0, vw, vh), new Rect(0, 0, vw / scale, vh / scale));
    }

    /// <summary>Copies the composer's source rectangle into the bitmap (opaque BGRA: 0xFFRRGGBB as little-endian words).</summary>
    unsafe void Upload(int w, int h)
    {
        if (_bitmap == null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }
        var px = _composer.Pixels;
        var src = _composer.Source;
        int stride = _composer.Stride;
        using var fb = _bitmap.Lock();
        for (int y = 0; y < h; y++)
        {
            uint* row = (uint*)((byte*)fb.Address + (long)y * fb.RowBytes);
            int s = (src.Y + y) * stride + src.X;
            for (int x = 0; x < w; x++) row[x] = 0xFF000000u | px[s + x];
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ShutdownD3D();
        _session.Host.FrameReady -= OnFrameReady;
        GpuPicture.GpuUnavailable -= OnFrameReady;
        _bitmap?.Dispose();
        _bitmap = null;
        _overlayBitmap?.Dispose();
        _overlayBitmap = null;
        _tvBitmap?.Dispose();
        _tvBitmap = null;
        base.OnDetachedFromVisualTree(e);
    }
}
