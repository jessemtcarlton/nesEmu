using System.Runtime.Versioning;
using System.Text.Json;
using NesCore.Display;
using NesEmu;
using NesEmu.Controls;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The Direct3D 11 game view of the cross-platform app on Windows, drawn with the Windows app's code (src/BeamRacer.D3D): the
/// <see cref="D3DRenderer"/> (flip-model swap chain, the shared filter shaders, the HDR pass) on a <see cref="SurfaceWindow"/>,
/// each frame from the shared <see cref="GpuFrameBuilder"/>, the HDR choice from the shared <see cref="HdrMonitor"/>. It is the
/// host's <see cref="IFramePresenter"/>: the emulation thread draws and presents every frame and, with Sync: lock to display
/// refresh, waits on the swap chain's vblank, as in the Windows app. The HUD is drawn by the window (Avalonia text) into an
/// image handed over with <see cref="SetHud"/>. Thread model: made, followed and disposed on the UI thread; the presenter's
/// members run on the emulation thread under the renderer's lock.
/// </summary>
[SupportedOSPlatform("windows")]
sealed class D3DView : IFramePresenter, IDisposable
{
    readonly D3DRenderer _gpu;
    readonly GpuFrameBuilder _frames;
    readonly HdrMonitor _hdr = new();
    readonly IntPtr _hwnd;
    volatile DisplayOptions _options;
    string _optionsKey = "";
    volatile bool _dirty = true, _shown, _minimized;
    volatile int _viewW, _viewH;
    double _refreshHz;
    (double Min, double Max) _vrr;
    volatile HudImage? _hud;
    HudImage? _hudDrawn;

    /// <summary>A HUD picture (premultiplied 0xAARRGGBB, <paramref name="W"/> x <paramref name="H"/>) drawn at the view's top left.</summary>
    public sealed record HudImage(uint[] Pixels, int W, int H);

    D3DView(EmulatorHost host, D3DRenderer gpu, IntPtr hwnd, DisplayOptions options, int w, int h)
    {
        _gpu = gpu;
        _hwnd = hwnd;
        _options = options.Clone();
        _viewW = Math.Max(1, w);
        _viewH = Math.Max(1, h);
        _frames = new GpuFrameBuilder(host) { Hud = FillHud };
        _frames.Tv.Ready += () => _dirty = true; // a TV frame finished in the background: a paused game shows it too
    }

    /// <summary>The view on <paramref name="hwnd"/> (<paramref name="w"/> x <paramref name="h"/> device pixels), or null with the
    /// reason (no Direct3D 11 device, a shader error...): the app then draws with Skia.</summary>
    public static D3DView? TryCreate(EmulatorHost host, IntPtr hwnd, DisplayOptions options, int w, int h, out string? error)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        if (hwnd == IntPtr.Zero) { error = "no window for the swap chain"; return null; }
        var gpu = D3DRenderer.TryCreate(hwnd, Math.Max(1, w), Math.Max(1, h), out error);
        return gpu == null ? null : new D3DView(host, gpu, hwnd, options, w, h);
    }

    /// <summary>"Direct3D 11 (adapter)".</summary>
    public string Name => "Direct3D 11 (" + _gpu.AdapterName + ")";

    /// <summary>The renderer (selftest, HDR checks).</summary>
    internal D3DRenderer Renderer => _gpu;

    /// <summary>The frame builder (selftest: captures with the input display).</summary>
    internal GpuFrameBuilder Frames => _frames;

    /// <summary>The draw failed (device lost, a Direct3D error): the reason, raised on the emulation thread. The owner goes back to Skia.</summary>
    public event Action<string>? Failed;

    /// <summary>The surface covers the game view (a game is running and the view is shown); only then the host presents here.</summary>
    public bool Shown { get => _shown; set { if (_shown != value) { _shown = value; _dirty = true; } } }

    /// <summary>The options the picture is drawn with (UI thread, whenever they may have changed): kept as a copy, so the emulation
    /// thread never reads options the window is changing; a change draws a paused game again.</summary>
    public void SetOptions(DisplayOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        string key = JsonSerializer.Serialize(o);
        if (key == _optionsKey) return;
        _optionsKey = key;
        _options = o.Clone();
        _dirty = true;
    }

    /// <summary>The options drawn now.</summary>
    public DisplayOptions Options => _options;

    /// <summary>The surface window's client area changed (device pixels).</summary>
    public void Resize(int w, int h)
    {
        _viewW = Math.Max(1, w);
        _viewH = Math.Max(1, h);
        _gpu.RequestResize(_viewW, _viewH);
        _dirty = true;
    }

    /// <summary>Draw again at the next chance (the window was uncovered, the HUD changed).</summary>
    public void Invalidate() => _dirty = true;

    /// <summary>UI thread, a few times a second: the monitor's refresh and variable-refresh range, the window minimized or not, and
    /// the HDR output (a display change or a new SDR brightness). True when the HDR output changed.</summary>
    public bool Follow(bool minimized)
    {
        _minimized = minimized;
        _refreshHz = DisplayTiming.RefreshRate(_hwnd);
        _vrr = DisplayTiming.VrrRange(_hwnd);
        return _hdr.NeedsUpdate(_hwnd) && UpdateHdr();
    }

    /// <summary>Settings.HdrOutput and Settings.HdrWhiteNits changed (or the view is new). True when the output changed.</summary>
    public bool SetHdrOptions(int mode, int nits)
    {
        _hdr.SetOptions(mode, nits);
        return UpdateHdr();
    }

    bool UpdateHdr()
    {
        if (!_hdr.Update(_gpu, _hwnd)) return false;
        _dirty = true;
        return true;
    }

    /// <summary>The HDR line of the Settings window (Video output &gt; HDR status).</summary>
    public string HdrStatus => _hdr.Status(_gpu);

    /// <summary>The swap chain is FP16 scRGB.</summary>
    public bool HdrActive => _gpu.HdrActive;

    /// <summary>The HDR checks' monitor (selftest).</summary>
    internal HdrMonitor Hdr => _hdr;

    /// <summary>A new HUD picture (UI thread), or null for none; drawn from the next frame.</summary>
    public void SetHud(HudImage? hud)
    {
        _hud = hud;
        _dirty = true;
    }

    /// <summary>The HUD as the builder asks for it (emulation thread): the window's last picture, uploaded again only when new.</summary>
    void FillHud(GpuFrame f)
    {
        var h = _hud;
        if (h == null) { f.Hud = null; _hudDrawn = null; return; }
        f.HudX = f.HudY = 0;
        if (ReferenceEquals(h, _hudDrawn) && f.Hud != null) return;
        _hudDrawn = h;
        f.Hud = h.Pixels; f.HudW = h.W; f.HudH = h.H; f.HudChanged = true;
    }

    // ------------------------------------------------------------------ IFramePresenter (emulation thread)
    public bool Active => _shown && _gpu.Failure == null;
    public bool CanWaitVBlank => Active && !_minimized && _viewW > 0 && _viewH > 0;
    public double RefreshHz => _refreshHz;
    public (double Min, double Max) VrrRange => _vrr;
    public bool TearingSupported => _gpu.TearingSupported;
    public bool WaitForVBlank(int timeoutMs) => _gpu.WaitForVBlank(timeoutMs);

    public void PresentIfDirty()
    {
        if (!_dirty || !_shown) return;
        _dirty = false;
        Present(0, false);
    }

    public void Present(int syncInterval, bool tearing)
    {
        bool ok;
        lock (_gpu.Lock) ok = _gpu.Render(_frames.Build(_options, _viewW, _viewH, live: true), syncInterval, tearing); // the frame is shared with captures
        if (!ok && _gpu.Failure is { } why) Failed?.Invoke(why);
    }

    /// <summary>
    /// The whole view as Direct3D draws it at <paramref name="w"/> x <paramref name="h"/> with <paramref name="o"/> (picture, TV
    /// frame, Lua overlay, with <paramref name="inputDisplay"/> the input display, the HUD when <paramref name="hud"/>), read back
    /// as 0xFFRRGGBB, without presenting anything (selftest, screenshots).
    /// </summary>
    public uint[] Capture(DisplayOptions o, int w, int h, bool inputDisplay = false, bool hud = false)
    {
        ArgumentNullException.ThrowIfNull(o);
        lock (_gpu.Lock) // the emulation thread builds frames under the same lock: the frame and the filter state are shared
        {
            _frames.CaptureInputDisplay = inputDisplay;
            try
            {
                var f = _frames.Build(o, w, h);
                return hud ? _gpu.RenderToArgbWithHud(f, w, h) : _gpu.RenderToArgb(f, w, h);
            }
            finally
            {
                _frames.CaptureInputDisplay = false;
                _frames.ForgetOverlay();
            }
        }
    }

    public void Dispose()
    {
        _shown = false;
        _gpu.Dispose(); // waits for a draw in progress
        _hdr.Dispose();
    }
}
