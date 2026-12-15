using System.Drawing.Imaging;
using NesCore;
using NesCore.Display;
using NesCore.Scripting;

namespace NesEmu.Controls;

/// <summary>
/// Direct3D 11 path of the game view. A child window (the swap chain's target) covers the control while a ROM is loaded;
/// it is transparent to the mouse, so Zapper / paddle / fullscreen-menu handling stays on this control. The emulation thread
/// draws and presents (and, vsync-locked, waits on the swap chain) through <see cref="IFramePresenter"/>; the GDI paint
/// path remains as the fallback (D3D11 unavailable, device lost) and as a setting.
/// </summary>
public sealed unsafe partial class DisplayControl : IFramePresenter
{
    /// <summary>The swap chain's window: never painted by GDI, mouse goes to the parent.</summary>
    sealed class GpuSurface : Control
    {
        public GpuSurface()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }
        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1;
            if (m.Msg == WM_NCHITTEST) { m.Result = (IntPtr)HTTRANSPARENT; return; }
            base.WndProc(ref m);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) => Exposed?.Invoke();
        public event Action? Exposed;
    }

    GpuSurface? _surface;
    volatile D3DRenderer? _gpu;
    volatile bool _gpuDirty = true, _surfaceShown, _minimized;
    volatile int _viewW, _viewH;
    double _refreshHz;
    (double Min, double Max) _vrrRange;
    readonly GpuFrame _gf = new();
    readonly FrameFilter _gpuFilter = new();
    readonly ushort[] _gpuIdx = new ushort[Ppu.Width * Ppu.Height];
    OverlayFrame? _gpuOvFrame;
    int _gpuOvKey;
    string _hudText = "";

    /// <summary>Raised (UI thread) when the GPU path failed and the view fell back to GDI.</summary>
    public event Action<string>? RendererFallback;

    /// <summary>"Direct3D 11 (adapter)" or "GDI".</summary>
    public string RendererName => _gpu is { } g ? "Direct3D 11 (" + g.AdapterName + ")" : "GDI";
    public bool GpuActive => _gpu != null;
    internal D3DRenderer? Gpu => _gpu;

    /// <summary>Switches between the Direct3D 11 renderer and GDI (UI thread). Returns false (and the reason) if D3D11 could not start.</summary>
    public bool SetRenderer(bool d3d, out string? error)
    {
        error = null;
        if (d3d == (_gpu != null)) return true;
        if (!d3d) { ShutdownGpu(); Invalidate(); return true; }
        if (!IsHandleCreated) CreateControl();
        var s = new GpuSurface { Dock = DockStyle.Fill, Visible = false };
        Controls.Add(s);
        s.CreateControl();
        var r = D3DRenderer.TryCreate(s.Handle, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height), out error);
        if (r == null) { Controls.Remove(s); s.Dispose(); return false; }
        _surface = s;
        s.Resize += (_, _) => SurfaceResized();
        s.Exposed += () => _gpuDirty = true;
        _gpu = r;
        SurfaceResized();
        UpdateRefresh();
        SyncSurface();
        _host.Presenter = this;
        return true;
    }

    void ShutdownGpu()
    {
        _host.Presenter = null;
        var g = _gpu;
        _gpu = null;
        _surfaceShown = false;
        g?.Dispose(); // waits for a draw in progress
        if (_surface != null) { Controls.Remove(_surface); _surface.Dispose(); _surface = null; }
    }

    void SurfaceResized()
    {
        if (_surface == null) return;
        _viewW = _surface.ClientSize.Width; _viewH = _surface.ClientSize.Height;
        _gpu?.RequestResize(_viewW, _viewH);
        _gpuDirty = true;
    }

    /// <summary>Refresh rate of the monitor the view is on (call after moves / display changes).</summary>
    public void UpdateRefresh()
    {
        if (IsHandleCreated) { _refreshHz = DisplayTiming.RefreshRate(Handle); _vrrRange = DisplayTiming.VrrRange(Handle); }
        var f = FindForm();
        _minimized = f != null && f.WindowState == FormWindowState.Minimized;
    }

    /// <summary>The swap chain window covers the view while a game is loaded; otherwise GDI shows the message.</summary>
    void SyncSurface()
    {
        if (_surface == null) return;
        bool want = _gpu != null && _host.IsLoaded;
        if (_surface.Visible != want) { _surface.Visible = want; _gpuDirty = true; }
        _surfaceShown = want;
    }

    protected override void OnInvalidated(InvalidateEventArgs e)
    {
        base.OnInvalidated(e);
        _gpuDirty = true;
        if (_surface != null && _surface.Visible != (_gpu != null && _host.IsLoaded)) SyncSurface();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        ShutdownGpu();
        base.OnHandleDestroyed(e);
    }

    // ------------------------------------------------------------------ IFramePresenter (emulation thread)
    bool IFramePresenter.Active => _gpu != null && _surfaceShown;
    bool IFramePresenter.CanWaitVBlank => _gpu != null && _surfaceShown && !_minimized && _viewW > 0 && _viewH > 0;
    double IFramePresenter.RefreshHz => _refreshHz;
    (double Min, double Max) IFramePresenter.VrrRange => _vrrRange;
    bool IFramePresenter.TearingSupported => _gpu?.TearingSupported ?? false;
    bool IFramePresenter.WaitForVBlank(int timeoutMs) => _gpu?.WaitForVBlank(timeoutMs) ?? false;

    void IFramePresenter.PresentIfDirty()
    {
        if (!_gpuDirty || !_surfaceShown) return;
        _gpuDirty = false;
        ((IFramePresenter)this).Present(0, false);
    }

    void IFramePresenter.Present(int syncInterval, bool tearing)
    {
        var g = _gpu;
        if (g == null) return;
        bool ok;
        lock (g.Lock) ok = g.Render(BuildGpuFrame(Options, _viewW, _viewH), syncInterval, tearing); // _gf is shared with captures
        if (!ok && g.Failure is { } why)
            BeginInvoke(() => { if (_gpu != g) return; ShutdownGpu(); Invalidate(); RendererFallback?.Invoke(why); });
    }

    /// <summary>Gathers the frame, the NTSC decode, the Lua overlay and the FPS HUD for one draw (emulation thread, or UI thread for captures).</summary>
    GpuFrame BuildGpuFrame(DisplayOptions o, int viewW, int viewH)
    {
        var f = _gf;
        f.Options = o;
        bool ntsc = o.Filter == FilterMode.Ntsc;
        _host.Nes.Ppu.CaptureIndices = ntsc;
        int phase = 0;
        bool idxValid;
        lock (_host.FrontLock)
        {
            Buffer.BlockCopy(_host.Front, 0, f.Frame, 0, f.Frame.Length * 4);
            idxValid = ntsc && _host.FrontIdxValid;
            if (idxValid) { Buffer.BlockCopy(_host.FrontIdx, 0, _gpuIdx, 0, _gpuIdx.Length * 2); phase = _host.FrontPhase; }
        }
        f.Ntsc = null;
        if (idxValid && _gpuFilter.Apply(o, f.Frame, _gpuIdx, phase, 1))
        {
            f.Ntsc = _gpuFilter.Output; f.NtscW = _gpuFilter.OutW; f.NtscH = _gpuFilter.OutH;
        }

        // Lua overlay at view resolution (re-rasterized only when the script drew something new or the view changed)
        var lua = _host.Lua.Overlay;
        if (lua.IsEmpty || viewW <= 0 || viewH <= 0) { f.Overlay = null; _gpuOvFrame = null; }
        else
        {
            int key = HashCode.Combine(o.Aspect, o.IntegerScaling, o.CropLeft, o.CropTop, o.CropRight, o.CropBottom);
            if (!ReferenceEquals(lua, _gpuOvFrame) || f.OverlayW != viewW || f.OverlayH != viewH || key != _gpuOvKey || f.Overlay == null)
            {
                if (f.Overlay == null || f.Overlay.Length != viewW * viewH) f.Overlay = new uint[viewW * viewH];
                else Array.Clear(f.Overlay);
                OverlayRenderer.Render(lua, OverlayView.From(o, viewW, viewH), f.Overlay);
                f.OverlayW = viewW; f.OverlayH = viewH; f.OverlayChanged = true;
                _gpuOvFrame = lua; _gpuOvKey = key;
            }
        }

        // FPS counter
        if (ShowFps)
        {
            string t = $"{_host.Fps:0.0} fps" + (_host.Paused ? " (paused)" : _host.IsFastForwarding ? " (FF)" : _host.PacingLocked ? " (vsync)" : "");
            if (t != _hudText || f.Hud == null) { RenderHud(f, t); _hudText = t; }
        }
        else { f.Hud = null; _hudText = ""; }
        return f;
    }

    void RenderHud(GpuFrame f, string text)
    {
        // pixel-sized font at the view's DPI (a bitmap's Graphics measures points at 96 DPI)
        int dpi = DeviceDpi;
        using var font = new Font("Segoe UI", 11f * dpi / 72f, GraphicsUnit.Pixel);
        int sh = Math.Max(1, dpi / 96);
        SizeF sz;
        using (var mb = new Bitmap(1, 1)) using (var mg = Graphics.FromImage(mb)) sz = mg.MeasureString(text, font);
        int w = (int)Math.Ceiling(sz.Width) + sh + 2, h = (int)Math.Ceiling(sz.Height) + sh + 1;
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text, font, Brushes.Black, sh, sh);
            g.DrawString(text, font, Brushes.Yellow, 0, 0);
        }
        f.HudX = f.HudY = 4 * dpi / 96;
        var px = new uint[w * h];
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try { fixed (uint* p = px) Buffer.MemoryCopy((void*)bd.Scan0, p, (long)w * h * 4, (long)w * h * 4); }
        finally { bmp.UnlockBits(bd); }
        f.Hud = px; f.HudW = w; f.HudH = h; f.HudChanged = true;
    }

    /// <summary>
    /// GPU filtered capture: the picture exactly as the shaders draw it, at least 3x the cropped height (or the on-screen size
    /// if larger), with the Lua overlay when <paramref name="overlay"/>. Null when the GPU path is off.
    /// </summary>
    public uint[]? CaptureGpu(DisplayOptions o, bool overlay, out int w, out int h, int height = 0)
    {
        w = h = 0;
        var g = _gpu;
        if (g == null) return null;
        var d = GetDisplayRect();
        h = height > 0 ? height : Math.Max(d.Height, o.CroppedHeight * 3);
        w = (int)Math.Round(h * DisplayGeometry.DisplayAspect(o));
        var opt = o.Clone(); opt.IntegerScaling = false;
        lock (g.Lock) // the emulation thread builds frames under the same lock: _gf / filter state are shared
        {
            var f = BuildGpuFrame(opt, overlay ? w : 0, overlay ? h : 0);
            var hud = f.Hud; var ov = f.Overlay; var ow = f.OverlayW; var oh = f.OverlayH;
            try
            {
                f.Hud = null;
                if (!overlay) f.Overlay = null;
                return g.RenderToArgb(f, w, h);
            }
            finally
            {
                f.Hud = hud; f.Overlay = ov; f.OverlayW = ow; f.OverlayH = oh; f.OverlayChanged = true; _gpuOvFrame = null;
            }
        }
    }
}
