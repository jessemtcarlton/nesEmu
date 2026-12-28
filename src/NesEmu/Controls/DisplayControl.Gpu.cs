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
    uint[] _gpuHd = [];
    /// <summary>TV frame images, generated in the background (a resize never waits for one; captures do, briefly).</summary>
    readonly TvFrameBaker _gpuTv = new();
    OverlayFrame? _gpuOvFrame, _gpuOvInput;
    int _gpuOvKey;
    /// <summary>Captures include the input display (selftest); the view always shows it.</summary>
    bool _captureInputDisplay;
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
        _hdrApplied = null;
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
    Vortice.DXGI.IDXGIFactory1? _dxgi;
    System.Windows.Forms.Timer? _hdrTimer;
    (bool Hdr, double White)? _hdrApplied;
    HdrOutput.OutputInfo? _output;
    double _windowsWhite;
    int _hdrMode, _hdrNits;

    /// <summary>Settings.HdrOutput (0 automatic, 1 always SDR) and Settings.HdrWhiteNits (0 = Windows' SDR brightness).</summary>
    public void SetHdrOptions(int mode, int nits)
    {
        _hdrMode = mode; _hdrNits = nits;
        UpdateHdr();
    }

    /// <summary>Raised (UI thread) when the output mode or white level changed.</summary>
    public event Action? HdrChanged;

    /// <summary>The DXGI output (monitor) showing the view, as last detected.</summary>
    public HdrOutput.OutputInfo? Output => _output;
    /// <summary>Windows' SDR content brightness for the view's monitor (nits), 0 if unknown.</summary>
    public double WindowsSdrWhiteNits => _windowsWhite;
    /// <summary>The swap chain is FP16 scRGB.</summary>
    public bool HdrActive => _gpu?.HdrActive == true;

    /// <summary>One line for the menu: what the view outputs and why.</summary>
    public string HdrStatus
    {
        get
        {
            if (_gpu == null) return "HDR: needs the Direct3D 11 renderer";
            if (_output is not { } o) return "Display: unknown (SDR output)";
            if (!o.Hdr) return "Display: SDR - standard 8-bit output";
            if (_hdrMode == HdrOutput.ForceSdr) return "Display: HDR - SDR output forced (Windows Auto HDR may apply)";
            if (_gpu.HdrError is { } err) return "Display: HDR - scRGB unavailable (" + err + "), SDR output";
            double w = _hdrApplied?.White ?? 0;
            return $"Display: HDR - scRGB output, white {w:0} nits" + (_hdrNits > 0 ? "" : " (Windows SDR content brightness)");
        }
    }

    /// <summary>Re-detects the monitor's HDR state and SDR white level and tells the renderer (UI thread; cheap, no present).</summary>
    public void UpdateHdr()
    {
        var g = _gpu;
        if (g == null || !IsHandleCreated) return;
        try
        {
            if (_dxgi == null || !_dxgi.IsCurrent) { _dxgi?.Dispose(); _dxgi = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>(); }
            _output = HdrOutput.Find(_dxgi, Handle);
        }
        catch { _output = null; }
        _windowsWhite = DisplayTiming.SdrWhiteNits(Handle);
        bool hdr = _output?.Hdr == true && _hdrMode != HdrOutput.ForceSdr;
        double white = _hdrNits > 0 ? Math.Clamp(_hdrNits, HdrOutput.MinNits, HdrOutput.MaxNits) : _windowsWhite > 0 ? _windowsWhite : 80;
        var want = (hdr, hdr ? white : 0);
        if (_hdrApplied == want) return;
        _hdrApplied = want;
        g.SetOutput(hdr, white);
        _gpuDirty = true;
        HdrChanged?.Invoke();
    }

    /// <summary>Once a second: a display change (the DXGI factory went stale) or a new SDR brightness setting.</summary>
    void HdrTick(object? sender, EventArgs e)
    {
        if (_gpu == null || !IsHandleCreated) return;
        bool stale = _dxgi == null || !_dxgi.IsCurrent;
        if (stale || (_output?.Hdr == true && _hdrNits == 0 && Math.Abs(DisplayTiming.SdrWhiteNits(Handle) - _windowsWhite) > 0.01)) UpdateHdr();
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
        _dxgi?.Dispose(); _dxgi = null;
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
        lock (g.Lock) ok = g.Render(BuildGpuFrame(View, _viewW, _viewH, live: true), syncInterval, tearing); // _gf is shared with captures
        if (!ok && g.Failure is { } why)
            BeginInvoke(() => { if (_gpu != g) return; ShutdownGpu(); Invalidate(); RendererFallback?.Invoke(why); });
    }

    /// <summary>Gathers the frame, the NTSC decode, the Lua overlay and the FPS HUD for one draw (emulation thread, or UI thread for captures).</summary>
    GpuFrame BuildGpuFrame(DisplayOptions o, int viewW, int viewH, bool live = false)
    {
        var f = _gf;
        f.Options = o;
        bool ntsc = o.WantsNesIndices;
        if (_host.NesActive) _host.Nes.Ppu.CaptureIndices = ntsc || _host.VideoWantsIndices;
        int phase = 0;
        bool idxValid;
        lock (_host.FrontLock)
        {
            Buffer.BlockCopy(_host.Front, 0, f.Frame, 0, f.Frame.Length * 4);
            idxValid = ntsc && _host.FrontIdxValid;
            if (idxValid) { Buffer.BlockCopy(_host.FrontIdx, 0, _gpuIdx, 0, _gpuIdx.Length * 2); phase = _host.FrontPhase; }
            _gpuFilter.Frame = _host.FrontFrameNumber;
            if (_host.HdShownWith(o))
            {
                int n = _host.HdW * _host.HdH;
                if (_gpuHd.Length != n) _gpuHd = new uint[n];
                Buffer.BlockCopy(_host.HdFront, 0, _gpuHd, 0, n * 4);
                f.HdW = _host.HdW; f.HdH = _host.HdH; f.HdScale = _host.HdScale;
            }
            else f.HdScale = 0;
        }
        f.Hd = f.HdScale == 0 ? null : _gpuHd;
        // the signal stage on the CPU (not for an HD picture); the shaders draw the screen stage over it and turn it
        f.Signal = null;
        _gpuFilter.Timing = _host.SignalTiming;
        if (f.Hd == null && _gpuFilter.RenderSignal(o, f.Frame, idxValid ? _gpuIdx : null, phase))
        {
            f.Signal = _gpuFilter.Signal; f.SignalW = _gpuFilter.SignalWidth; f.SignalH = _gpuFilter.SignalHeight;
        }

        // TV frame around the picture (CRT filter), generated in the background when the style, view size or layout changes:
        // the view shows the picture without it until it is ready (a capture waits for it)
        var tvImg = viewW <= 0 || viewH <= 0 ? null : live ? _gpuTv.Get(o, viewW, viewH) : _gpuTv.GetOrWait(o, viewW, viewH, 10000);
        if (tvImg != null)
        {
            f.TvFrame = tvImg.Pixels; f.TvFrameW = tvImg.Width; f.TvFrameH = tvImg.Height; f.TvFrameVersion = tvImg.Version;
        }
        else f.TvFrame = null;

        // slowdown indicator (on screen only, never in captures); with a TV frame it is drawn over the glass, inside the screen
        f.Alert = default;
        if (live && _host.AlertActive && f.TvFrame != null) f.Alert = _gpuTv.Layout.AlertRect(AlertSize, DisplayGeometry.ScreenRows(o));
        else if (live && _host.AlertActive)
        {
            if (f.Hd != null) MarkAlert(f.Hd, f.HdW, f.HdH, o);
            else if (f.Signal != null) MarkAlert(f.Signal, f.SignalW, f.SignalH, o);
            else MarkAlert(f.Frame, Ppu.Width, Ppu.Height, o);
        }

        // Lua overlay and the input display at view resolution (re-rasterized only when the script drew something new, the input
        // shown changed or the view changed; the input display is the same object while the input is). Screenshots leave the
        // input display out, like the HUD.
        var lua = _host.Lua.Overlay;
        if (live && viewW > 0 && viewH > 0) ScriptMargins.Report(OverlayView.From(o, viewW, viewH)); // gui.margin sizes
        var input = live || _captureInputDisplay ? _host.InputDisplay.Frame(_host.Core, o) : OverlayFrame.Empty;
        if ((lua.IsEmpty && input.IsEmpty) || viewW <= 0 || viewH <= 0) { f.Overlay = null; _gpuOvFrame = _gpuOvInput = null; }
        else
        {
            int key = HashCode.Combine(o.Aspect, o.IntegerScaling, o.CropLeft, o.CropTop, o.CropRight, o.CropBottom, o.ActiveTvFrame, o.Rotation);
            if (!ReferenceEquals(lua, _gpuOvFrame) || !ReferenceEquals(input, _gpuOvInput) || f.OverlayW != viewW || f.OverlayH != viewH || key != _gpuOvKey || f.Overlay == null)
            {
                if (f.Overlay == null || f.Overlay.Length != viewW * viewH) f.Overlay = new uint[viewW * viewH];
                else Array.Clear(f.Overlay);
                var view = OverlayView.From(o, viewW, viewH);
                OverlayRenderer.Render(lua, view, f.Overlay);
                OverlayRenderer.RenderOnto(input, view, f.Overlay);
                f.OverlayW = viewW; f.OverlayH = viewH; f.OverlayChanged = true;
                _gpuOvFrame = lua; _gpuOvInput = input; _gpuOvKey = key;
            }
        }

        // FPS counter + TAS OSD (DisplayControl.Hud.cs)
        UpdateGpuHud(f);
        return f;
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
                f.Hud = hud; f.Overlay = ov; f.OverlayW = ow; f.OverlayH = oh; f.OverlayChanged = true; _gpuOvFrame = _gpuOvInput = null;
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
            _captureInputDisplay = inputDisplay;
            try
            {
                var f = BuildGpuFrame(o, w, h);
                try { return g.RenderToArgb(f, w, h); }
                finally { f.OverlayChanged = true; _gpuOvFrame = _gpuOvInput = null; }
            }
            finally { _captureInputDisplay = false; }
        }
    }
}
