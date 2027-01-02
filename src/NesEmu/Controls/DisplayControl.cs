using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using NesCore;
using NesCore.Display;

namespace NesEmu.Controls;

/// <summary>The emulator screen: draws the host's front buffer with the configured aspect, cropping and filter.</summary>
public sealed unsafe partial class DisplayControl : Control
{
    readonly EmulatorHost _host;
    readonly Bitmap _bmp = new(Ppu.Width, Ppu.Height, PixelFormat.Format32bppRgb);
    Bitmap? _fbmp;
    readonly FrameFilter _filter = new();
    readonly uint[] _frame = new uint[Ppu.Width * Ppu.Height];
    readonly ushort[] _idx = new ushort[Ppu.Width * Ppu.Height];
    bool _idxValid;
    int _phase;

    /// <summary>Current display settings. Replace the instance to change them (it is never mutated while painting).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public DisplayOptions Options { get; set; } = new();

    /// <summary>The options as drawn: <see cref="Options"/> for the running console's picture (the Game Boy's 160x144 has no crop,
    /// square pixels and no NTSC filter; the Super NES's 256-pixel lines keep the aspect choice; see <see cref="DisplayOptions.ForSystem"/>, which picks the system's frame: a handheld for the Game Boy family). Read from the UI and the emulation thread:
    /// the cache is one immutable record swapped whole.</summary>
    DisplayOptions View
    {
        get
        {
            var o = Options;
            var (w, h) = _host.FrameSource;
            var sys = _host.RunningSystem;
            double widen = _host.PictureWiden; // a PlayStation game in widescreen
            var c = _view;
            if (c != null && ReferenceEquals(c.User, o) && c.W == w && c.H == h && c.System == sys && c.Widen == widen) return c.Drawn;
            var drawn = o.ForSystem(sys, w, h).Widened(widen);
            _view = new ViewCache(o, w, h, sys, widen, drawn);
            return drawn;
        }
    }
    /// <summary>The options as drawn for the running console (window sizing).</summary>
    public DisplayOptions DrawnOptions => View;
    sealed record ViewCache(DisplayOptions User, int W, int H, NesCore.Systems.ConsoleSystem System, double Widen, DisplayOptions Drawn);
    volatile ViewCache? _view;
    public bool ShowFps;
    public string Message = "";

    public DisplayControl(EmulatorHost host)
    {
        _host = host;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        BackColor = Color.Black;
        Font = new Font("Segoe UI", 11f);
        // a TV frame finished in the background: repaint, so a paused game shows it too
        _gdiTv.Ready += TvFrameReady;
        _gpuFrames = new GpuFrameBuilder(host) { Hud = UpdateGpuHud };
        _gpuFrames.Tv.Ready += TvFrameReady;
    }

    void TvFrameReady()
    {
        if (IsHandleCreated && !IsDisposed) try { BeginInvoke(Redraw); } catch (InvalidOperationException) { } // closing
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

    // Text on the game view (FPS counter, "No ROM loaded"): 11 pt at the view's own DPI, as a pixel-sized font so it is the
    // same size on screen (GDI) and in the Direct3D HUD bitmap (whose Graphics would otherwise assume 96 DPI).
    Font? _viewFont;
    int _viewFontDpi;
    Font ViewFont()
    {
        int dpi = DeviceDpi;
        if (_viewFont == null || _viewFontDpi != dpi) { _viewFont?.Dispose(); _viewFont = new Font("Segoe UI", 11f * dpi / 72f, GraphicsUnit.Pixel); _viewFontDpi = dpi; }
        return _viewFont;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        _hudText = ""; // re-render the Direct3D FPS bitmap at the new size
        Invalidate();
    }

    /// <summary>Single source of truth for where the (cropped) NES image is drawn, in client coordinates.</summary>
    public Rectangle GetDisplayRect()
    {
        var r = DisplayGeometry.ComputeDestRect(View, ClientSize.Width, ClientSize.Height);
        return new Rectangle(r.X, r.Y, r.W, r.H);
    }

    /// <summary>Maps a client-area point to NES frame coordinates (0..255, 0..239); false when outside the picture.</summary>
    public bool ClientToNes(Point p, out int nx, out int ny) =>
        DisplayGeometry.ViewToNes(View, ClientSize.Width, ClientSize.Height, p.X, p.Y, out nx, out ny, crtWarp: _gpu != null && D3DRenderer.Curved(View));

    uint[] _hd = [];
    uint[] _hdTurned = []; // the HD picture's crop turned (GDI path, a turned picture)
    int _hdW, _hdH, _hdScale;
    Bitmap? _hdBmp;

    void SnapshotFront(DisplayOptions o)
    {
        bool wantIdx = o.WantsNesIndices;
        lock (_host.FrontLock)
        {
            Buffer.BlockCopy(_host.Front, 0, _frame, 0, _frame.Length * 4);
            _hdScale = _host.HdShownWith(o) ? _host.HdScale : 0;
            if (_hdScale > 0)
            {
                _hdW = _host.HdW; _hdH = _host.HdH;
                if (_hd.Length != _hdW * _hdH) _hd = new uint[_hdW * _hdH];
                Buffer.BlockCopy(_host.HdFront, 0, _hd, 0, _hd.Length * 4);
                wantIdx = false;
            }
            _idxValid = wantIdx && _host.FrontIdxValid;
            if (_idxValid) { Buffer.BlockCopy(_host.FrontIdx, 0, _idx, 0, _idx.Length * 2); _phase = _host.FrontPhase; }
            _signalFrame = _host.FrontFrameNumber;
        }
    }

    long _signalFrame; // the front picture's frame number (the signal stage's carrier phase and noise)

    /// <summary>The signal stage of <paramref name="f"/> follows the running console's timing and the front picture's frame.</summary>
    void SignalSource(FrameFilter f)
    {
        f.Timing = _host.SignalTiming;
        f.Frame = _signalFrame;
    }

    static void Upload(Bitmap bmp, uint[] px, int w, int h)
    {
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try { fixed (uint* p = px) Buffer.MemoryCopy(p, (void*)bd.Scan0, (long)w * h * 4, (long)w * h * 4); }
        finally { bmp.UnlockBits(bd); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.Black);
        if (!_host.IsLoaded)
        {
            using var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(Message.Length > 0 ? Message : "No game loaded.\nUse File > Open game… or drag a game file (.nes, .gb, .gbc, .sfc, .gba, .zip) here.",
                ViewFont(), Brushes.Gainsboro, ClientRectangle, f);
            return;
        }
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        if (_gpu != null) { SyncSurface(); if (_surfaceShown) return; } // the Direct3D child window shows the game
        var o = View;
        if (_host.NesActive) _host.Nes.Ppu.CaptureIndices = o.WantsNesIndices || _host.VideoWantsIndices; // zero cost for every other signal (a recording of the composite picture needs them too)
        SnapshotFront(o);
        var dest = GetDisplayRect();
        DrawFrame(g, o, dest);
        bool tv = DrawTvFrame(g, o);
        if (_host.AlertActive) // slowdown indicator, as the GPU path draws it (DisplayControl.Hud.cs)
        {
            float px = dest.Height / (float)Math.Max(1, DisplayGeometry.ScreenRows(o));
            using var red = new SolidBrush(Color.FromArgb(255, 32, 32));
            if (tv) { var a = _gdiTv.Layout.AlertRect(AlertSize, DisplayGeometry.ScreenRows(o)); g.FillRectangle(red, a.X, a.Y, a.W, a.H); }
            else g.FillRectangle(red, dest.X, dest.Y, AlertSize * px, AlertSize * px);
        }
        DrawLuaOverlay(g, o);

        DrawHud(g); // FPS counter + TAS OSD (DisplayControl.Hud.cs)
        _host.Stats?.Present(System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
    }

    void DrawFrame(Graphics g, DisplayOptions o, Rectangle dest)
    {
        g.PixelOffsetMode = PixelOffsetMode.Half;
        if (_hdScale > 0)
        {
            // HD pack picture: drawn scaled (nearest when the size matches exactly, else bilinear), the crop turned on the CPU
            // across: HdW / 256 texels per front pixel (the HD scale, or 1.25 for the Mega Drive's 320-pixel mode)
            int hk = _hdScale;
            var (hx, hy, hw, hh) = (o.CropLeft * _hdW / Ppu.Width, o.CropTop * hk, o.CroppedWidth * _hdW / Ppu.Width, o.CroppedHeight * hk);
            uint[] hpx = _hd; int bw = _hdW, bh = _hdH;
            if (o.QuarterTurns != 0)
            {
                if (_hdTurned.Length < hw * hh) _hdTurned = new uint[hw * hh];
                (bw, bh) = FrameFilter.Turn(_hd, _hdW, hx, hy, hw, hh, o.QuarterTurns, _hdTurned);
                hpx = _hdTurned; (hx, hy, hw, hh) = (0, 0, bw, bh);
            }
            _hdBmp = Ensure(_hdBmp, bw, bh);
            Upload(_hdBmp, hpx, bw, bh);
            bool exact = dest.Width == hw && dest.Height == hh;
            g.InterpolationMode = exact || o.Filter == FilterMode.Nearest && dest.Height % hh == 0 && dest.Width % hw == 0 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            using var hia = new ImageAttributes();
            hia.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(_hdBmp, dest, hx, hy, hw, hh, GraphicsUnit.Pixel, hia);
            return;
        }
        int k = Math.Max(o.Filter == FilterMode.SharpBilinear ? 1 : 2, (int)DisplayGeometry.LineScale(o, new IntRect(dest.X, dest.Y, dest.Width, dest.Height)));
        SignalSource(_filter);
        if (o.NeedsCpuPass && _filter.Apply(o, _frame, _idxValid ? _idx : null, _phase, k))
        {
            _fbmp = Ensure(_fbmp, _filter.OutW, _filter.OutH);
            Upload(_fbmp, _filter.Output, _filter.OutW, _filter.OutH);
            bool exact = dest.Width == _filter.OutW && dest.Height == _filter.OutH;
            // a turned picture under nearest / smooth comes here at 1x: scaled as that filter scales (a decoded signal's columns
            // smoothly, as the composite filter always was)
            g.InterpolationMode = exact || o.Filter == FilterMode.Nearest && !o.SignalActive ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            using var ia = new ImageAttributes();
            ia.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(_fbmp, dest, 0, 0, _filter.OutW, _filter.OutH, GraphicsUnit.Pixel, ia);
            return;
        }
        Upload(_bmp, _frame, Ppu.Width, Ppu.Height);
        if (o.Filter == FilterMode.Smooth)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            using var ia = new ImageAttributes();
            ia.SetWrapMode(WrapMode.TileFlipXY); // no edge bleed
            g.DrawImage(_bmp, dest, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight, GraphicsUnit.Pixel, ia);
        }
        else
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(_bmp, dest, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight, GraphicsUnit.Pixel);
        }
    }

    /// <summary>TV frame images for the GDI path, generated in the background (DisplayControl.Gpu.cs has the GPU path's).</summary>
    readonly TvFrameBaker _gdiTv = new();
    Bitmap? _tvBmp;
    int _tvBmpVersion;

    /// <summary>
    /// GDI path of the TV frame (CRT filter): the cached frame image as a premultiplied bitmap (copied only when it changes).
    /// The opaque parts are copied without blending; only the screen opening is alpha-blended over the picture.
    /// </summary>
    bool DrawTvFrame(Graphics g, DisplayOptions o)
    {
        if (_gdiTv.Get(o, ClientSize.Width, ClientSize.Height) is not { } img) return false; // none, or still being generated
        int w = img.Width, h = img.Height;
        if (_tvBmp == null || _tvBmp.Width != w || _tvBmp.Height != h) { _tvBmp?.Dispose(); _tvBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb); _tvBmpVersion = 0; }
        if (_tvBmpVersion != img.Version)
        {
            var bd = _tvBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                fixed (uint* p = img.Pixels)
                    for (int y = 0; y < h; y++) Buffer.MemoryCopy(p + (long)y * w, (byte*)bd.Scan0 + (long)y * bd.Stride, w * 4L, w * 4L);
            }
            finally { _tvBmp.UnlockBits(bd); }
            _tvBmpVersion = img.Version;
        }
        var op = img.Layout.Opening;
        var glass = Rectangle.Intersect(new Rectangle(op.X - 1, op.Y - 1, op.W + 2, op.H + 2), new Rectangle(0, 0, w, h));
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.None;
        g.CompositingMode = CompositingMode.SourceCopy;
        foreach (var r in new[] { new Rectangle(0, 0, w, glass.Y), new Rectangle(0, glass.Bottom, w, h - glass.Bottom),
                                  new Rectangle(0, glass.Y, glass.X, glass.Height), new Rectangle(glass.Right, glass.Y, w - glass.Right, glass.Height) })
            if (r.Width > 0 && r.Height > 0) g.DrawImage(_tvBmp, r, r, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
        g.DrawImage(_tvBmp, glass, glass, GraphicsUnit.Pixel);
        return true;
    }

    static Bitmap Ensure(Bitmap? b, int w, int h)
    {
        if (b != null && b.Width == w && b.Height == h) return b;
        b?.Dispose();
        return new Bitmap(w, h, PixelFormat.Format32bppRgb);
    }

    /// <summary>The raw HD pack picture (256*scale x 240*scale, no cropping, no filter), or null when no HD frame is shown.</summary>
    public uint[]? CaptureRawHd(out int w, out int h) => _host.CaptureRawHd(out w, out h); // a narrow artwork's part only (EmulatorHost.HdPack.cs)

    /// <summary>The raw console picture as ARGB (no cropping, no filter): 256x240 for the NES, 160x144 for the Game Boy, 240x160 for the
    /// GBA, the Super NES's low-resolution 256 x 224 / 239 (its hi-res frames: <see cref="CaptureRawHd"/>), the Mega Drive's 320 or 256
    /// x 224 / 240 / 448 / 480, the Virtual Boy's 384 or 768 x 224 (from its exact HD picture).</summary>
    public uint[] CaptureRaw(out int w, out int h)
    {
        if (_host.MdActive)
        {
            // the Mega Drive's own picture (320 or 256 wide), not the front's narrowed copy
            lock (_host.EmuLock)
            {
                var c = _host.Core;
                (w, h) = (c.FrameWidth, c.FrameHeight);
                return c.FrameBuffer.AsSpan(0, w * h).ToArray();
            }
        }
        (w, h) = _host.FrameSource;
        if (w > Ppu.Width)
            lock (_host.FrontLock) return FrontFrame.FromWideHd(_host.HdFront, w, h);
        var px = new uint[w * h];
        lock (_host.FrontLock)
            for (int y = 0; y < h; y++) Buffer.BlockCopy(_host.Front, y * Ppu.Width * 4, px, y * w * 4, w * 4);
        return px;
    }

    /// <summary>The frame with the current crop and filter applied (scanline/CRT filters at 3x), for screenshots.</summary>
    public uint[] CaptureFiltered(out int w, out int h)
    {
        var o = View;
        SnapshotFront(o);
        if (_hdScale > 0)
        {
            // HD pack picture, cropped and turned (the CPU filters are made for 256x240)
            int k = _hdScale, kw = o.CroppedWidth * _hdW / Ppu.Width;
            var hp = new uint[kw * o.CroppedHeight * k];
            (w, h) = FrameFilter.Turn(_hd, _hdW, o.CropLeft * _hdW / Ppu.Width, o.CropTop * k, kw, o.CroppedHeight * k, o.QuarterTurns, hp);
            return hp;
        }
        var f = new FrameFilter();
        SignalSource(f);
        if (o.NeedsCpuPass && f.Apply(o, _frame, _idxValid ? _idx : null, _phase, 3))
        {
            w = f.OutW; h = f.OutH;
            return f.Output.AsSpan(0, w * h).ToArray();
        }
        var px = new uint[o.CroppedWidth * o.CroppedHeight];
        (w, h) = FrameFilter.Turn(_frame, Ppu.Width, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight, o.QuarterTurns, px);
        return px;
    }

    /// <summary>
    /// Filtered screenshot: with the Direct3D renderer the picture exactly as the shaders draw it (overlay drawn by the GPU too),
    /// otherwise the CPU filter at 3x (overlay burnt in by the core rasterizer).
    /// </summary>
    public uint[] CaptureFilteredWithOverlay(bool overlay, out int w, out int h)
    {
        try { if (CaptureGpu(View, overlay, out w, out h) is { } gpx) return gpx; }
        catch { }
        var px = CaptureFiltered(out w, out h);
        return overlay ? ApplyOverlay(px, ref w, ref h, true) : px;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _bmp.Dispose(); _fbmp?.Dispose(); _hdBmp?.Dispose(); _viewFont?.Dispose(); _monoFont?.Dispose(); _ovBmp?.Dispose(); _ovBmp = null; _tvBmp?.Dispose(); _tvBmp = null; }
        base.Dispose(disposing);
    }
}
