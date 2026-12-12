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
        Size = new Size(w * scale, h * scale);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Zoom
    {
        get => _scale;
        set { _scale = value; Size = new Size(ImgW * _scale, ImgH * _scale); Invalidate(); }
    }

    public void SetImageSize(int w, int h)
    {
        if (w == ImgW && h == ImgH) return;
        ImgW = w; ImgH = h;
        Pixels = new int[w * h];
        _bmp.Dispose();
        _bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        Size = new Size(w * _scale, h * _scale);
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
        g.DrawImage(_bmp, new Rectangle(0, 0, ImgW * _scale, ImgH * _scale), 0, 0, ImgW, ImgH, GraphicsUnit.Pixel);
        if (Overlay != null)
        {
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.ScaleTransform(_scale, _scale);
            Overlay(g);
            g.ResetTransform();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int x = e.X / _scale, y = e.Y / _scale;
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
        int x = e.X / _scale, y = e.Y / _scale;
        if (x >= 0 && y >= 0 && x < ImgW && y < ImgH) PixelClick?.Invoke(x, y, e.Button);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bmp.Dispose();
        base.Dispose(disposing);
    }
}
