using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The game picture, drawn by the CPU path (<see cref="PictureComposer"/>) into a bitmap that Avalonia scales to the
/// destination rectangle (Skia under the hood). Each finished frame (<see cref="EmulatorHost.FrameReady"/>, emulation thread)
/// asks for one repaint on the UI thread; frames that arrive before it are folded into it. The slowdown indicator is drawn as
/// in the Windows app: a red square at the picture's top left.
/// </summary>
sealed class GameView : Control
{
    readonly AppSession _session;
    readonly PictureComposer _composer = new();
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
    }

    // Scripts' mouse (emu.getMouseState, input.get, gui.mouse, the bars' m:mouse()): the pointer in the overlay's device
    // pixels and, over the picture, in picture pixels, with the buttons held.
    bool _left, _right, _middle;

    void ReportLuaMouse(PointerEventArgs e, bool leave = false)
    {
        var host = _session.Host;
        if (leave) { _left = _right = _middle = false; host.SetLuaMouse(-1, -1, false, false, false); return; }
        var p = e.GetCurrentPoint(this);
        _left = p.Properties.IsLeftButtonPressed; _right = p.Properties.IsRightButtonPressed; _middle = p.Properties.IsMiddleButtonPressed;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int vw = (int)(Bounds.Width * scale), vh = (int)(Bounds.Height * scale);
        int vx = (int)(p.Position.X * scale), vy = (int)(p.Position.Y * scale);
        bool inView = vx >= 0 && vy >= 0 && vx < vw && vy < vh;
        var view = NesCore.Scripting.OverlayView.From(_session.View, Math.Max(1, vw), Math.Max(1, vh));
        view.ToPicture(vx, vy, out int nx, out int ny);
        host.SetLuaMouse(nx, ny, _left, _right, _middle, inView ? vx : -1, inView ? vy : -1);
    }

    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); ReportLuaMouse(e); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); ReportLuaMouse(e); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); ReportLuaMouse(e); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); ReportLuaMouse(e, true); }

    /// <summary>The text shown while no game is loaded.</summary>
    public string Message { get; set; } = "No game loaded.\nFile > Open game… or File > Library…";

    void OnFrameReady()
    {
        if (Interlocked.Exchange(ref _repaintQueued, 1) == 0)
            Dispatcher.UIThread.Post(() => { Volatile.Write(ref _repaintQueued, 0); InvalidateVisual(); }, DispatcherPriority.Render);
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, bounds);
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var host = _session.Host;
        var o = _session.View;
        if (!_composer.Compose(host, o, (int)(bounds.Width * scale), (int)(bounds.Height * scale)))
        {
            var text = new FormattedText(Message, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 15, TextBrush);
            context.DrawText(text, new Point(Math.Max(0, (bounds.Width - text.Width) / 2), Math.Max(0, (bounds.Height - text.Height) / 2)));
            return;
        }
        var src = _composer.Source;
        if (src.W <= 0 || src.H <= 0) return;
        Upload(src.W, src.H);
        var d = _composer.Dest;
        var dest = new Rect(d.X / scale, d.Y / scale, d.W / scale, d.H / scale);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = _composer.Smooth ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None }))
            context.DrawImage(_bitmap!, new Rect(0, 0, src.W, src.H), dest);
        DrawScriptOverlay(context, host, o, (int)(bounds.Width * scale), (int)(bounds.Height * scale), scale);
        if (host.AlertActive)
        {
            double px = dest.Height / Math.Max(1, NesCore.Display.DisplayGeometry.ScreenRows(o));
            context.FillRectangle(AlertBrush, new Rect(dest.X, dest.Y, AlertSize * px, AlertSize * px));
        }
    }

    WriteableBitmap? _overlayBitmap;
    uint[] _overlayPx = [];
    NesCore.Scripting.OverlayFrame? _overlayDrawn;
    int _overlayKey;

    /// <summary>A Lua script's drawing over the picture (any system), rendered by the shared CPU renderer at the view's device
    /// pixels, so text stays sharp; drawn again only when the script publishes a new frame or the view changes.</summary>
    unsafe void DrawScriptOverlay(DrawingContext context, EmulatorHost host, NesCore.Display.DisplayOptions o, int vw, int vh, double scale)
    {
        var frame = host.Lua.Overlay;
        if (vw <= 0 || vh <= 0) return;
        var view = NesCore.Scripting.OverlayView.From(o, vw, vh);
        NesCore.Scripting.ScriptMargins.Report(view); // gui.margin sizes
        if (frame.IsEmpty) return;
        int key = HashCode.Combine(vw, vh, view.DestX, view.DestY, view.DestW, view.DestH, view.CropLeft, view.CropTop);
        if (_overlayBitmap == null || _overlayBitmap.PixelSize.Width != vw || _overlayBitmap.PixelSize.Height != vh)
        {
            _overlayBitmap?.Dispose();
            _overlayBitmap = new WriteableBitmap(new PixelSize(vw, vh), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _overlayDrawn = null;
        }
        if (!ReferenceEquals(frame, _overlayDrawn) || key != _overlayKey)
        {
            if (_overlayPx.Length != vw * vh) _overlayPx = new uint[vw * vh];
            NesCore.Scripting.OverlayRenderer.Render(frame, view, _overlayPx);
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
        _session.Host.FrameReady -= OnFrameReady;
        _bitmap?.Dispose();
        _bitmap = null;
        _overlayBitmap?.Dispose();
        _overlayBitmap = null;
        base.OnDetachedFromVisualTree(e);
    }
}
