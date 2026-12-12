using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using NesCore;

namespace NesEmu.Controls;

/// <summary>The emulator screen: draws the host's front buffer scaled with nearest neighbour.</summary>
public sealed class DisplayControl : Control
{
    readonly EmulatorHost _host;
    readonly Bitmap _bmp = new(Ppu.Width, Ppu.Height, PixelFormat.Format32bppRgb);
    public bool IntegerScaling = true;
    public bool ShowFps;
    public string Message = "";

    public DisplayControl(EmulatorHost host)
    {
        _host = host;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        BackColor = Color.Black;
        Font = new Font("Segoe UI", 11f);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.Black);
        if (!_host.IsLoaded)
        {
            using var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(Message.Length > 0 ? Message : "No ROM loaded.\nUse File > Open ROM... or drag a .nes file here.",
                Font, Brushes.Gainsboro, ClientRectangle, f);
            return;
        }
        var bd = _bmp.LockBits(new Rectangle(0, 0, Ppu.Width, Ppu.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try { lock (_host.FrontLock) Marshal.Copy(_host.Front, 0, bd.Scan0, _host.Front.Length); }
        finally { _bmp.UnlockBits(bd); }

        int cw = ClientSize.Width, ch = ClientSize.Height;
        if (cw <= 0 || ch <= 0) return;
        double s = Math.Min(cw / (double)Ppu.Width, ch / (double)Ppu.Height);
        if (IntegerScaling) s = Math.Max(1, Math.Floor(s));
        int w = (int)(Ppu.Width * s), h = (int)(Ppu.Height * s);
        var dest = new Rectangle((cw - w) / 2, (ch - h) / 2, w, h);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_bmp, dest, 0, 0, Ppu.Width, Ppu.Height, GraphicsUnit.Pixel);

        if (ShowFps)
        {
            string t = $"{_host.Fps:0.0} fps" + (_host.Paused ? " (paused)" : _host.IsFastForwarding ? " (FF)" : "");
            g.DrawString(t, Font, Brushes.Black, 5, 5);
            g.DrawString(t, Font, Brushes.Yellow, 4, 4);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bmp.Dispose();
        base.Dispose(disposing);
    }
}
