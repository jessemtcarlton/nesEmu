using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NesEmu.Controls;

/// <summary>Double-buffered view of an int[] ARGB pixel buffer drawn with nearest-neighbour scaling.</summary>
public class PixelView : Control
{
    Bitmap _bmp;
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ImgW { get; private set; }
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ImgH { get; private set; }
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int[] Pixels { get; private set; }
    int _scale;

    /// <summary>Image-space overlay drawn on top (graphics is scaled so 1 unit = 1 image pixel).</summary>
    public Action<Graphics>? Overlay;
    /// <summary>Hover in image coordinates; (-1,-1) when the mouse leaves.</summary>
    public event Action<int, int>? PixelHover;
    public event Action<int, int, MouseButtons>? PixelClick;

    public PixelView(int w, int h, int scale)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        _scale = scale;
        ImgW = w; ImgH = h;
        Pixels = new int[w * h];
        _bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        FitSize();
    }

    /// <summary>Zoom at 96 DPI (100%); the image is drawn at <see cref="PixelScale"/> device pixels per image pixel.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Zoom
    {
        get => _scale;
        set { _scale = value; FitSize(); Invalidate(); }
    }

    /// <summary>Device pixels per image pixel: the zoom scaled to the monitor's DPI, rounded down to a whole number (sharp
    /// pixels, never larger than the DPI-scaled layout around it).</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int PixelScale => Math.Max(1, _scale * DeviceDpi / 96);

    void FitSize() => Size = new Size(ImgW * PixelScale, ImgH * PixelScale);

    // the form's DPI scaling must not stretch the control: its size follows the whole-number pixel scale
    protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
    {
        base.ScaleControl(factor, specified);
        FitSize();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        FitSize();
        Invalidate();
    }

    public void SetImageSize(int w, int h)
    {
        if (w == ImgW && h == ImgH) return;
        ImgW = w; ImgH = h;
        Pixels = new int[w * h];
        _bmp.Dispose();
        _bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        FitSize();
    }

    /// <summary>Uploads Pixels to the bitmap and repaints.</summary>
    public void Flush()
    {
        var bd = _bmp.LockBits(new Rectangle(0, 0, ImgW, ImgH), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(Pixels, 0, bd.Scan0, ImgW * ImgH); }
        finally { _bmp.UnlockBits(bd); }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        int k = PixelScale;
        g.DrawImage(_bmp, new Rectangle(0, 0, ImgW * k, ImgH * k), 0, 0, ImgW, ImgH, GraphicsUnit.Pixel);
        if (Overlay != null)
        {
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.ScaleTransform(k, k);
            Overlay(g);
            g.ResetTransform();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int x = e.X / PixelScale, y = e.Y / PixelScale;
        if (x >= 0 && y >= 0 && x < ImgW && y < ImgH) PixelHover?.Invoke(x, y);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        PixelHover?.Invoke(-1, -1);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int x = e.X / PixelScale, y = e.Y / PixelScale;
        if (x >= 0 && y >= 0 && x < ImgW && y < ImgH) PixelClick?.Invoke(x, y, e.Button);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bmp.Dispose();
        base.Dispose(disposing);
    }
}
