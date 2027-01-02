using NesCore.Display;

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
    /// <summary>The frame of each draw (the shared <see cref="GpuFrameBuilder"/>, as the cross-platform app's Direct3D view); the HUD
    /// is drawn by <see cref="UpdateGpuHud"/> (DisplayControl.Hud.cs). Made in the constructor.</summary>
    readonly GpuFrameBuilder _gpuFrames;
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
        _hdr.Forget();
        SurfaceResized();
        UpdateRefresh();
        _hdrTimer ??= new System.Windows.Forms.Timer { Interval = 1000 };
        _hdrTimer.Tick -= HdrTick; _hdrTimer.Tick += HdrTick;
        _hdrTimer.Start();
        SyncSurface();
        _host.Presenter = this;
        return true;
    }

    void ShutdownGpu()
    {
        _hdrTimer?.Stop();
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
        UpdateHdr();
    }

    // ------------------------------------------------------------------ HDR output (see HdrOutput)
    /// <summary>The monitor's HDR state and the output mode asked of the renderer (shared with the cross-platform app's view).</summary>
    readonly HdrMonitor _hdr = new();
    System.Windows.Forms.Timer? _hdrTimer;

    /// <summary>Settings.HdrOutput (0 automatic, 1 always SDR) and Settings.HdrWhiteNits (0 = Windows' SDR brightness).</summary>
    public void SetHdrOptions(int mode, int nits)
    {
        _hdr.SetOptions(mode, nits);
        UpdateHdr();
    }

    /// <summary>Raised (UI thread) when the output mode or white level changed.</summary>
    public event Action? HdrChanged;

    /// <summary>The DXGI output (monitor) showing the view, as last detected.</summary>
    public HdrOutput.OutputInfo? Output => _hdr.Output;
    /// <summary>Windows' SDR content brightness for the view's monitor (nits), 0 if unknown.</summary>
    public double WindowsSdrWhiteNits => _hdr.WindowsSdrWhiteNits;
    /// <summary>The swap chain is FP16 scRGB.</summary>
    public bool HdrActive => _gpu?.HdrActive == true;

    /// <summary>One line for the menu: what the view outputs and why.</summary>
    public string HdrStatus => _hdr.Status(_gpu);

    /// <summary>Re-detects the monitor's HDR state and SDR white level and tells the renderer (UI thread; cheap, no present).</summary>
    public void UpdateHdr()
    {
        var g = _gpu;
        if (g == null || !IsHandleCreated) return;
        if (!_hdr.Update(g, Handle)) return;
        _gpuDirty = true;
        HdrChanged?.Invoke();
    }

    /// <summary>Once a second: a display change (the DXGI factory went stale) or a new SDR brightness setting.</summary>
    void HdrTick(object? sender, EventArgs e)
    {
        if (_gpu == null || !IsHandleCreated) return;
        if (_hdr.NeedsUpdate(Handle)) UpdateHdr();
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
        _hdrTimer?.Dispose(); _hdrTimer = null;
        _hdr.Dispose();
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
        lock (g.Lock) ok = g.Render(_gpuFrames.Build(View, _viewW, _viewH, live: true), syncInterval, tearing); // the frame is shared with captures
        if (!ok && g.Failure is { } why)
            BeginInvoke(() => { if (_gpu != g) return; ShutdownGpu(); Invalidate(); RendererFallback?.Invoke(why); });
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
        int hdScale; lock (_host.FrontLock) hdScale = _host.HdShownWith(o) ? _host.HdScale : 0;
        h = height > 0 ? height : Math.Max(d.Height, DisplayGeometry.ScreenRows(o) * Math.Max(3, hdScale));
        w = (int)Math.Round(h * DisplayGeometry.DisplayAspect(o));
        var opt = o.WithoutFrame(); opt.IntegerScaling = false; // the picture only, never the TV set or handheld
        lock (g.Lock) // the emulation thread builds frames under the same lock: _gf / filter state are shared
        {
            var f = _gpuFrames.Build(opt, overlay ? w : 0, overlay ? h : 0);
            var hud = f.Hud; var ov = f.Overlay; var ow = f.OverlayW; var oh = f.OverlayH;
            try
            {
                f.Hud = null;
                if (!overlay) f.Overlay = null;
                return g.RenderToArgb(f, w, h);
            }
            finally
            {
                f.Hud = hud; f.Overlay = ov; f.OverlayW = ow; f.OverlayH = oh;
                _gpuFrames.ForgetOverlay();
            }
        }
    }

    /// <summary>
    /// The whole view as the GPU draws it at w x h with these options (picture, TV frame, Lua overlay, with
    /// <paramref name="inputDisplay"/> the input display; no HUD), for the selftest. Null when the GPU path is off.
    /// </summary>
    public uint[]? CaptureGpuView(DisplayOptions o, int w, int h, bool inputDisplay = false)
    {
        var g = _gpu;
        if (g == null) return null;
        lock (g.Lock)
        {
            _gpuFrames.CaptureInputDisplay = inputDisplay;
            try
            {
                var f = _gpuFrames.Build(o, w, h);
                try { return g.RenderToArgb(f, w, h); }
                finally { _gpuFrames.ForgetOverlay(); }
            }
            finally { _gpuFrames.CaptureInputDisplay = false; }
        }
    }
}
