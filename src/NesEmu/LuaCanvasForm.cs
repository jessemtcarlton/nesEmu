using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using NesCore.Scripting;

namespace NesEmu;

/// <summary>
/// A Lua canvas (gui.createcanvas / gui.canvas) in its own resizable tool window: the published picture is copied once per new
/// version and scaled nearest-neighbour (whole multiples when they fit), aspect kept. Closing the window only hides it until the
/// script restarts; the script's close() or stopping closes it. Mouse position / buttons are reported to the canvas.
/// </summary>
public sealed class LuaCanvasForm : Form
{
    public readonly LuaCanvas Canvas;
    readonly View _view;
    readonly uint[] _px;
    readonly Bitmap _bmp;
    int _shown = -1;
    bool _scriptClose;

    public LuaCanvasForm(LuaCanvas canvas)
    {
        Canvas = canvas;
        _px = new uint[canvas.Width * canvas.Height];
        _bmp = new Bitmap(canvas.Width, canvas.Height, PixelFormat.Format32bppRgb);
        Text = canvas.Title;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.Sizable;
        BackColor = Color.FromArgb(16, 16, 18);
        _view = new View(this) { Dock = DockStyle.Fill };
        Controls.Add(_view);
        // start at 2x (1x for big canvases), DPI-scaled
        int k = Math.Max(canvas.Width, canvas.Height) <= 400 ? 2 : 1;
        float dpi = DeviceDpi / 96f;
        ClientSize = new Size((int)(canvas.Width * k * dpi), (int)(canvas.Height * k * dpi));
        MinimumSize = new Size(120, 80);
        FormClosing += (_, e) =>
        {
            if (_scriptClose || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true; // the user hid it; the script keeps drawing (shown again when the script restarts)
            Hide();
        };
        Disposed += (_, _) => _bmp.Dispose();
    }

    protected override bool ShowWithoutActivation => true; // keep the keyboard on the game

    /// <summary>The script closed the canvas or stopped.</summary>
    public void CloseFromScript() { _scriptClose = true; Close(); }

    /// <summary>Copies a newly published picture into the window (UI thread).</summary>
    public void Pump()
    {
        if (Text != Canvas.Title) Text = Canvas.Title;
        if (Canvas.Version == _shown || !Visible) return;
        _shown = Canvas.CopyTo(_px);
        var bd = _bmp.LockBits(new Rectangle(0, 0, _bmp.Width, _bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < _bmp.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy((int[])(object)_px, y * _bmp.Width, bd.Scan0 + y * bd.Stride, _bmp.Width);
        }
        finally { _bmp.UnlockBits(bd); }
        _view.Invalidate();
    }

    /// <summary>Where the picture is drawn in the view (aspect kept; whole multiples when at least 1x fits).</summary>
    Rectangle Dest(Size area)
    {
        int w = Canvas.Width, h = Canvas.Height;
        double s = Math.Min(area.Width / (double)w, area.Height / (double)h);
        if (s >= 1) s = Math.Floor(s);
        int dw = Math.Max(1, (int)(w * s)), dh = Math.Max(1, (int)(h * s));
        return new Rectangle((area.Width - dw) / 2, (area.Height - dh) / 2, dw, dh);
    }

    /// <summary>Selftest screenshot of the window.</summary>
    public Bitmap CaptureWindow()
    {
        Pump();
        var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        return bmp;
    }

    sealed class View : Control
    {
        readonly LuaCanvasForm _f;
        public View(LuaCanvasForm f)
        {
            _f = f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = f.BackColor;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(_f._bmp, _f.Dest(ClientSize));
        }

        void Mouse(MouseEventArgs e)
        {
            var d = _f.Dest(ClientSize);
            var c = _f.Canvas;
            if (d.Contains(e.Location))
            {
                c.MouseX = (int)((e.X - d.X) * (long)c.Width / d.Width);
                c.MouseY = (int)((e.Y - d.Y) * (long)c.Height / d.Height);
            }
            else c.MouseX = c.MouseY = -1;
            int b = 0;
            if ((MouseButtons & MouseButtons.Left) != 0) b |= 1;
            if ((MouseButtons & MouseButtons.Right) != 0) b |= 2;
            if ((MouseButtons & MouseButtons.Middle) != 0) b |= 4;
            c.MouseButtons = b;
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Mouse(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Mouse(e); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Mouse(e); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _f.Canvas.MouseX = _f.Canvas.MouseY = -1; _f.Canvas.MouseButtons = 0; }
    }
}
