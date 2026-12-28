using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// A picture of console pixels for the viewers: 0xAARRGGBB pixels copied into a bitmap, drawn at a whole zoom with sharp
/// pixels, an overlay drawn in picture pixels (grids, the scroll viewport, a selection) and the picture pixel under the pointer.
/// </summary>
sealed class PixelCanvas : Control
{
    WriteableBitmap? _bitmap;
    uint[] _pixels = [];

    public PixelCanvas(int width, int height, int zoom)
    {
        Zoom = zoom;
        SetSize(width, height);
        ClipToBounds = true;
    }

    public int ImageWidth { get; private set; }
    public int ImageHeight { get; private set; }

    /// <summary>The pixels to fill, row-major, then <see cref="Flush"/>.</summary>
    public uint[] Pixels => _pixels;

    int _zoom = 1;

    /// <summary>Screen pixels per picture pixel.</summary>
    public int Zoom
    {
        get => _zoom;
        set { _zoom = Math.Max(1, value); InvalidateMeasure(); InvalidateVisual(); }
    }

    /// <summary>Drawn over the picture, in picture pixels (the context is scaled by the zoom).</summary>
    public Action<DrawingContext>? Overlay { get; set; }

    /// <summary>The picture pixel under the pointer, (-1, -1) when it leaves.</summary>
    public event Action<int, int>? PixelHover;

    /// <summary>A click on a picture pixel.</summary>
    public event Action<int, int>? PixelClick;

    /// <summary>Changes the picture's size (the pixels are cleared).</summary>
    public void SetSize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == ImageWidth && height == ImageHeight) return;
        ImageWidth = width;
        ImageHeight = height;
        _pixels = new uint[width * height];
        _bitmap?.Dispose();
        _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        InvalidateMeasure();
    }

    /// <summary>Copies the pixels into the bitmap and draws again.</summary>
    public unsafe void Flush()
    {
        if (_bitmap == null) return;
        using (var fb = _bitmap.Lock())
        fixed (uint* src = _pixels)
        {
            int row = ImageWidth * 4;
            for (int y = 0; y < ImageHeight; y++) Buffer.MemoryCopy(src + y * ImageWidth, (byte*)fb.Address + y * fb.RowBytes, row, row);
        }
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(ImageWidth * Zoom, ImageHeight * Zoom);

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_bitmap == null) return;
        var dest = new Rect(0, 0, ImageWidth * Zoom, ImageHeight * Zoom);
        RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
        context.DrawImage(_bitmap, new Rect(0, 0, ImageWidth, ImageHeight), dest);
        if (Overlay == null) return;
        using (context.PushClip(dest))
        using (context.PushTransform(Matrix.CreateScale(Zoom, Zoom)))
            Overlay(context);
    }

    (int X, int Y) At(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        int x = (int)(p.X / Zoom), y = (int)(p.Y / Zoom);
        return x >= 0 && y >= 0 && x < ImageWidth && y < ImageHeight ? (x, y) : (-1, -1);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        var (x, y) = At(e);
        PixelHover?.Invoke(x, y);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        PixelHover?.Invoke(-1, -1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        var (x, y) = At(e);
        if (x >= 0) PixelClick?.Invoke(x, y);
    }

    /// <summary>The selftest: one picture pixel as the canvas holds it.</summary>
    internal uint PixelAt(int x, int y) => _pixels[y * ImageWidth + x];
}
