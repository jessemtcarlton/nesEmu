using System.Diagnostics;
using System.Runtime.InteropServices;
using NesCore;
using NesCore.Display;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using MapFlags = Vortice.Direct3D11.MapFlags;

namespace NesEmu.Controls;

/// <summary>What one draw needs: options, the frame and (optionally) the CPU-decoded NTSC image, overlay and HUD.</summary>
public sealed class GpuFrame
{
    public DisplayOptions Options = new();
    /// <summary>256x240 0x00RRGGBB.</summary>
    public uint[] Frame = new uint[Ppu.Width * Ppu.Height];
    /// <summary>HD pack picture (0xFFRRGGBB, HdW x HdH = 256*HdScale x 240*HdScale; HdW 320 for a Mega Drive 320-pixel picture) replacing <see cref="Frame"/>, or null.</summary>
    public uint[]? Hd;
    public int HdW, HdH, HdScale;
    /// <summary>The signal stage's picture (0xFFRRGGBB, SignalW x SignalH: the cropped picture, about 2.7 columns per console pixel
    /// and one row per line, not turned) when Options.Signal is not RGB, or null.</summary>
    public uint[]? Signal;
    public int SignalW, SignalH;
    /// <summary>Premultiplied overlay at view resolution (OverlayW x OverlayH = the view size), or null.</summary>
    public uint[]? Overlay;
    public int OverlayW, OverlayH;
    public bool OverlayChanged;
    /// <summary>Premultiplied HUD image drawn at (4, 4), or null.</summary>
    public uint[]? Hud;
    public int HudW, HudH;
    /// <summary>HUD position in view pixels (4, 4 at 96 DPI, scaled with the view's DPI).</summary>
    public int HudX = 4, HudY = 4;
    public bool HudChanged;
    /// <summary>TV frame (premultiplied, TvFrameW x TvFrameH = the view size) blended over the picture, or null (NesCore TvFrame).</summary>
    public uint[]? TvFrame;
    public int TvFrameW, TvFrameH;
    /// <summary>Identifies the TV frame's pixels: the texture is uploaded again only when this changes.</summary>
    public int TvFrameVersion;
    /// <summary>The slowdown indicator drawn over the TV frame (view pixels), or W = 0 (without a frame it is painted into the picture).</summary>
    public IntRect Alert;
}

/// <summary>
/// Direct3D 11 renderer for the game view: a flip-model swap chain (FLIP_DISCARD, frame-latency waitable, max latency 1)
/// on a window, the frame uploaded as a 256x240 BGRA texture each frame and drawn by the shared filter shaders
/// (NesCore/Display/Shaders: nearest, smooth, sharp bilinear, scanlines, CRT (Lottes)), over the console's pixels or the
/// signal stage's picture (the CPU's TV-signal decode), then the Lua overlay / HUD alpha-blended (premultiplied) on top.
/// Thread model: created and disposed on the UI thread; <see cref="Render"/>, <see cref="RenderToArgb"/> and resizing take
/// <see cref="Lock"/> (the immediate context is single-threaded). <see cref="WaitForVBlank"/> takes no lock.
/// </summary>
public sealed unsafe class D3DRenderer : IDisposable
{
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObjectEx(IntPtr h, uint ms, bool alertable);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    public readonly object Lock = new();
    readonly ID3D11Device _dev;
    readonly ID3D11DeviceContext _ctx;
    readonly IDXGISwapChain2 _sc;
    readonly IDXGISwapChain3? _sc3;
    readonly IntPtr _waitable;
    readonly bool _tearingSupported;
    readonly SwapChainFlags _scFlags;
    ID3D11RenderTargetView? _rtv;
    readonly ID3D11VertexShader _vs;
    readonly Dictionary<int, ID3D11PixelShader> _ps = new();
    readonly ID3D11Buffer _cb;
    readonly ID3D11SamplerState _linear;
    readonly ID3D11BlendState _premul;
    readonly ID3D11RasterizerState _rs;
    Tex? _frameTex, _ntscTex, _ovTex, _hudTex, _hdTex, _tvTex, _alertTex;
    int _tvVersion;
    readonly ID3D11PixelShader _hdrPs;
    ID3D11Texture2D? _sdrTex;            // HDR: the frame is drawn here (8-bit sRGB, as in SDR), then converted to the back buffer
    ID3D11RenderTargetView? _sdrRtv;
    ID3D11ShaderResourceView? _sdrSrv;
    int _sdrW, _sdrH;
    bool _hdr;                           // the swap chain is FP16 scRGB
    float _hdrScale = 1;                 // SDR white level / 80 nits
    int _wantHdr = -1;                   // pending output mode from the UI thread (-1 none, 0 SDR, 1 HDR)
    float _wantScale = 1;
    int _w, _h, _pendW, _pendH;
    volatile bool _disposed;
    public string AdapterName { get; }
    public bool TearingSupported => _tearingSupported;
    /// <summary>Set when the device was lost or a draw failed; the owner falls back to GDI.</summary>
    public volatile string? Failure;

    sealed class Tex : IDisposable
    {
        public ID3D11Texture2D T = null!;
        public ID3D11ShaderResourceView V = null!;
        public int W, H;
        public void Dispose() { V.Dispose(); T.Dispose(); }
    }

    /// <summary>Compiled shader bytecode, shared by every renderer instance (compiled once per process).</summary>
    static Dictionary<int, byte[]>? _psCode;
    static byte[]? _vsCode, _hdrCode;
    static readonly object CompileLock = new();
    public static double CompileMs { get; private set; }

    /// <summary>Compiles every program (vs_4_0 / ps_4_0). Throws with the compiler log on error.</summary>
    public static void CompileShaders()
    {
        lock (CompileLock)
        {
            if (_psCode != null) return;
            var sw = Stopwatch.StartNew();
            var ps = new Dictionary<int, byte[]>();
            byte[]? vs = null;
            foreach (int p in ShaderSources.AllPrograms)
            {
                string src = ShaderSources.Hlsl(p);
                if (vs == null) vs = Compile(src, "VSMain", "vs_4_0", p);
                ps[p] = Compile(src, "PSMain", "ps_4_0", p);
            }
            _hdrCode = Compile(HdrOutput.Hlsl, "PSMain", "ps_4_0", -1);
            _vsCode = vs; _psCode = ps;
            CompileMs = sw.Elapsed.TotalMilliseconds;
        }
    }

    static byte[] Compile(string src, string entry, string profile, int program)
    {
        var r = Compiler.Compile(src, Array.Empty<ShaderMacro>(), null!, entry, "filter" + program, profile,
            ShaderFlags.OptimizationLevel3, out Blob? code, out Blob? err);
        try
        {
            if (r.Failure || code == null)
                throw new InvalidOperationException($"shader {program} ({profile}) failed: " + (err != null ? Marshal.PtrToStringAnsi(err.BufferPointer) : r.ToString()));
            return code.AsBytes();
        }
        finally { code?.Dispose(); err?.Dispose(); }
    }

    D3DRenderer(IntPtr hwnd, int w, int h)
    {
        CompileShaders();
        var levels = new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
        D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out var dev, out var ctx).CheckError();
        _dev = dev!; _ctx = ctx!;
        using var dxgiDev = _dev.QueryInterface<IDXGIDevice1>();
        dxgiDev.MaximumFrameLatency = 1;
        using var adapter = dxgiDev.GetAdapter();
        AdapterName = adapter.Description.Description;
        using var factory = adapter.GetParent<IDXGIFactory2>();
        using (var f5 = factory.QueryInterfaceOrNull<IDXGIFactory5>()) _tearingSupported = f5 != null && f5.PresentAllowTearing;
        _scFlags = SwapChainFlags.FrameLatencyWaitableObject | (_tearingSupported ? SwapChainFlags.AllowTearing : 0);
        _w = Math.Max(1, w); _h = Math.Max(1, h);
        var desc = new SwapChainDescription1
        {
            Width = (uint)_w, Height = (uint)_h, Format = Format.B8G8R8A8_UNorm, Stereo = false,
            SampleDescription = new SampleDescription(1, 0), BufferUsage = Usage.RenderTargetOutput, BufferCount = 3,
            Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipDiscard, AlphaMode = AlphaMode.Ignore, Flags = _scFlags,
        };
        using (var sc1 = factory.CreateSwapChainForHwnd(_dev, hwnd, desc, null, null))
        {
            _sc = sc1.QueryInterface<IDXGISwapChain2>();
            _sc3 = sc1.QueryInterfaceOrNull<IDXGISwapChain3>();
        }
        factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAll); // F11 / Alt+Enter are the app's (borderless fullscreen)
        _sc.MaximumFrameLatency = 1;
        _waitable = _sc.FrameLatencyWaitableObject;
        CreateRtv();

        _vs = _dev.CreateVertexShader(_vsCode!);
        foreach (var (id, code) in _psCode!) _ps[id] = _dev.CreatePixelShader(code);
        _hdrPs = _dev.CreatePixelShader(_hdrCode!);
        _cb = _dev.CreateBuffer(ShaderSources.ParamCount * 4, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);
        _linear = _dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, 0, 1, ComparisonFunction.Never, 0, 0));
        var bd = new BlendDescription();
        bd.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true, SourceBlend = Blend.One, DestinationBlend = Blend.InverseSourceAlpha, BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Blend.One, DestinationBlendAlpha = Blend.InverseSourceAlpha, BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All,
        };
        _premul = _dev.CreateBlendState(bd);
        _rs = _dev.CreateRasterizerState(RasterizerDescription.CullNone);
    }

    /// <summary>Creates the renderer for a window, or returns null with the reason (no D3D11 device, shader error, ...).</summary>
    public static D3DRenderer? TryCreate(IntPtr hwnd, int w, int h, out string? error)
    {
        try { error = null; return new D3DRenderer(hwnd, w, h); }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    void CreateRtv()
    {
        using var bb = _sc.GetBuffer<ID3D11Texture2D>(0);
        _rtv = _dev.CreateRenderTargetView(bb);
    }

    /// <summary>The view was resized (UI thread); applied before the next draw.</summary>
    public void RequestResize(int w, int h) { Volatile.Write(ref _pendW, Math.Max(1, w)); Volatile.Write(ref _pendH, Math.Max(1, h)); }

    void ApplyResize()
    {
        int w = Volatile.Read(ref _pendW), h = Volatile.Read(ref _pendH);
        if (w <= 0 || (w == _w && h == _h)) return;
        _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!, null);
        _rtv?.Dispose(); _rtv = null;
        _ctx.Flush();
        _sc.ResizeBuffers(3, (uint)w, (uint)h, BackFormat, _scFlags).CheckError();
        _w = w; _h = h;
        CreateRtv();
    }

    // ------------------------------------------------------------------ HDR output
    Format BackFormat => _hdr ? Format.R16G16B16A16_Float : Format.B8G8R8A8_UNorm;

    /// <summary>The swap chain is FP16 scRGB (the monitor is in HDR mode and HDR output is allowed).</summary>
    public bool HdrActive => _hdr;
    /// <summary>SDR white level the HDR pass maps sRGB white to (nits), when <see cref="HdrActive"/>.</summary>
    public double HdrWhiteNits => _hdrScale * 80.0;
    /// <summary>Why HDR output is not used although requested (colour space unsupported, error), or null.</summary>
    public string? HdrError { get; private set; }

    /// <summary>
    /// Requests the output mode (UI thread): HDR = FP16 scRGB swap chain with sRGB white at <paramref name="whiteNits"/>,
    /// otherwise the 8-bit sRGB swap chain. Applied before the next draw.
    /// </summary>
    public void SetOutput(bool hdr, double whiteNits)
    {
        Volatile.Write(ref _wantScale, (float)(Math.Clamp(whiteNits, 1, 10000) / 80.0));
        Volatile.Write(ref _wantHdr, hdr ? 1 : 0);
    }

    /// <summary>Applies a pending <see cref="SetOutput"/> now (under <see cref="Lock"/>; no present). For --hdrtest.</summary>
    public bool ApplyOutputNow()
    {
        lock (Lock) { if (_disposed) return false; ApplyOutput(); return HdrError == null; }
    }

    void ApplyOutput()
    {
        int want = Interlocked.Exchange(ref _wantHdr, -1);
        if (want < 0) return;
        _hdrScale = Volatile.Read(ref _wantScale);
        bool hdr = want == 1;
        HdrError = null;
        if (hdr && _sc3 == null) { HdrError = "IDXGISwapChain3 unavailable"; hdr = false; }
        if (hdr == _hdr) return;
        _ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!, null);
        _rtv?.Dispose(); _rtv = null;
        _ctx.Flush();
        bool old = _hdr;
        _hdr = hdr;
        // same swap chain (keeps the frame-latency waitable object and the tearing flag), new back buffer format
        var r = _sc.ResizeBuffers(3, (uint)_w, (uint)_h, BackFormat, _scFlags);
        if (r.Failure) { HdrError = "ResizeBuffers " + r; _hdr = old; _sc.ResizeBuffers(3, (uint)_w, (uint)_h, BackFormat, _scFlags).CheckError(); }
        var cs = _hdr ? ColorSpaceType.RgbFullG10NoneP709 : ColorSpaceType.RgbFullG22NoneP709;
        if (_sc3 != null)
        {
            if (_hdr && (_sc3.CheckColorSpaceSupport(cs) & SwapChainColorSpaceSupportFlags.Present) == 0)
            {
                HdrError = "scRGB colour space not supported for presentation";
                _hdr = false;
                _sc.ResizeBuffers(3, (uint)_w, (uint)_h, BackFormat, _scFlags).CheckError();
                cs = ColorSpaceType.RgbFullG22NoneP709;
            }
            _sc3.SetColorSpace1(cs);
        }
        CreateRtv();
        if (!_hdr) FreeIntermediate();
    }

    void FreeIntermediate()
    {
        _sdrSrv?.Dispose(); _sdrRtv?.Dispose(); _sdrTex?.Dispose();
        _sdrSrv = null; _sdrRtv = null; _sdrTex = null; _sdrW = _sdrH = 0;
    }

    ID3D11RenderTargetView EnsureIntermediate(int w, int h)
    {
        if (_sdrRtv != null && _sdrW == w && _sdrH == h) return _sdrRtv;
        FreeIntermediate();
        _sdrTex = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1,
            BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None));
        _sdrRtv = _dev.CreateRenderTargetView(_sdrTex);
        _sdrSrv = _dev.CreateShaderResourceView(_sdrTex);
        _sdrW = w; _sdrH = h;
        return _sdrRtv;
    }

    /// <summary>The HDR pass: src (8-bit sRGB, w x h) -> dst (scRGB), sRGB EOTF times scale.</summary>
    void ConvertPass(ID3D11ShaderResourceView src, ID3D11RenderTargetView dst, int w, int h, float scale)
    {
        _ctx.OMSetRenderTargets(dst, null);
        _ctx.OMSetBlendState(null);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        _ctx.IASetInputLayout(null);
        _ctx.RSSetState(_rs);
        _ctx.VSSetShader(_vs);
        Span<float> p = stackalloc float[ShaderSources.ParamCount];
        p[0] = scale;
        SetParams(p);
        _ctx.PSSetConstantBuffer(0, _cb);
        _ctx.RSSetViewport(new Viewport(0, 0, w, h, 0, 1));
        _ctx.PSSetShader(_hdrPs);
        _ctx.PSSetShaderResource(0, src);
        _ctx.Draw(4, 0);
        _ctx.PSSetShaderResource(0, null!); // the intermediate is a render target again next frame
    }

    /// <summary>
    /// --hdrtest: runs the HDR pass on one row of 8-bit grey levels (codes 0-255) into an FP16 texture off screen (no swap
    /// chain, no present) and reads the scRGB values back (red channel).
    /// </summary>
    public float[] ConvertTest(double whiteNits)
    {
        lock (Lock)
        {
            const int W = 256;
            var src = new uint[W];
            for (int i = 0; i < W; i++) src[i] = 0xFF000000u | (uint)(i << 16 | i << 8 | i);
            ID3D11Texture2D st;
            fixed (uint* sp = src)
                st = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, W, 1, 1, 1, BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None),
                    new SubresourceData((IntPtr)sp, W * 4));
            using var stDispose = st;
            using var srv = _dev.CreateShaderResourceView(st);
            using var rt = _dev.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, W, 1, 1, 1, BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None));
            using var rtv = _dev.CreateRenderTargetView(rt);
            ConvertPass(srv, rtv, W, 1, (float)(whiteNits / 80.0));
            using var stg = _dev.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, W, 1, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
            _ctx.CopyResource(stg, rt);
            var m = _ctx.Map(stg, 0, MapMode.Read, MapFlags.None);
            var res = new float[W];
            try { var h = (Half*)m.DataPointer; for (int i = 0; i < W; i++) res[i] = (float)h[i * 4]; }
            finally { _ctx.Unmap(stg, 0); }
            return res;
        }
    }

    /// <summary>Blocks until the swap chain can take another frame (the vblank after the last present). False on timeout.</summary>
    public bool WaitForVBlank(int timeoutMs)
    {
        Interlocked.Increment(ref _waiters);
        try { return !_disposed && WaitForSingleObjectEx(_waitable, (uint)timeoutMs, true) == 0; }
        finally { Interlocked.Decrement(ref _waiters); }
    }
    int _waiters;

    /// <summary>DXGI frame statistics of the swap chain (false while unavailable).</summary>
    public bool GetStats(out FrameStatistics fs)
    {
        fs = default;
        lock (Lock)
        {
            if (_disposed) return false;
            return _sc.GetFrameStatistics(out fs).Success;
        }
    }

    Tex EnsureTex(ref Tex? t, int w, int h)
    {
        if (t != null && t.W == w && t.H == h) return t;
        t?.Dispose();
        var d = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource, ResourceUsage.Dynamic, CpuAccessFlags.Write);
        var tex = _dev.CreateTexture2D(d);
        t = new Tex { T = tex, V = _dev.CreateShaderResourceView(tex), W = w, H = h };
        return t;
    }

    void Upload(Tex t, uint[] px, int w, int h, bool forceAlpha)
    {
        // the copy below is unchecked: never read past the source or write past the texture
        if (w <= 0 || h <= 0 || w > t.W || h > t.H || (long)w * h > px.Length)
            throw new ArgumentException($"frame {w}x{h} ({px.Length} px) does not fit texture {t.W}x{t.H}");
        var m = _ctx.Map(t.T, 0, MapMode.WriteDiscard, MapFlags.None);
        try
        {
            fixed (uint* s = px)
            {
                for (int y = 0; y < h; y++)
                {
                    uint* d = (uint*)((byte*)m.DataPointer + (long)y * m.RowPitch);
                    if (!forceAlpha) Buffer.MemoryCopy(s + (long)y * w, d, w * 4, w * 4);
                    else { uint* r = s + (long)y * w; for (int x = 0; x < w; x++) d[x] = r[x] | 0xFF000000u; }
                }
            }
        }
        finally { _ctx.Unmap(t.T, 0); }
    }

    void SetParams(ReadOnlySpan<float> p)
    {
        var m = _ctx.Map(_cb, 0, MapMode.WriteDiscard, MapFlags.None);
        if (p.Length < ShaderSources.ParamCount) throw new ArgumentException("parameter block too short");
        fixed (float* s = p) Buffer.MemoryCopy(s, (void*)m.DataPointer, ShaderSources.ParamCount * 4, ShaderSources.ParamCount * 4);
        _ctx.Unmap(_cb, 0);
    }

    void DrawPass(int program, Tex src, float x, float y, float w, float h, ReadOnlySpan<float> p, bool blend)
    {
        SetParams(p);
        _ctx.RSSetViewport(new Viewport(x, y, w, h, 0, 1));
        _ctx.PSSetShader(_ps[program]);
        _ctx.PSSetShaderResource(0, src.V);
        _ctx.OMSetBlendState(blend ? _premul : null);
        _ctx.Draw(4, 0);
    }

    /// <summary>The CRT filter is drawn curved (pointer aiming must follow).</summary>
    public static bool Curved(DisplayOptions o) => o.Filter == FilterMode.Crt && o.CrtCurvature;

    /// <summary>Draws one frame into rtv (size viewW x viewH): picture at the options' destination rectangle, then overlay / HUD.</summary>
    void DrawScene(ID3D11RenderTargetView rtv, int viewW, int viewH, GpuFrame f, bool withOverlays)
    {
        var o = f.Options;
        _ctx.OMSetRenderTargets(rtv, null);
        _ctx.ClearRenderTargetView(rtv, new Color4(0, 0, 0, 1));
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        _ctx.IASetInputLayout(null);
        _ctx.RSSetState(_rs);
        _ctx.VSSetShader(_vs);
        _ctx.PSSetSampler(0, _linear);
        _ctx.PSSetConstantBuffer(0, _cb);
        Span<float> p = stackalloc float[ShaderSources.ParamCount];
        var d = DisplayGeometry.ComputeDestRect(o, viewW, viewH);
        if (d.W > 0 && d.H > 0)
        {
            bool curved = Curved(o);
            if (f.Hd != null && f.HdScale > 0)
            {
                // HD pack: the composed picture; filters made for 240 lines (scanlines, CRT, NTSC) become sharp bilinear
                var t = EnsureTex(ref _hdTex, f.HdW, f.HdH);
                Upload(t, f.Hd, f.HdW, f.HdH, false);
                int k = f.HdScale;
                int prog = o.Filter is FilterMode.Nearest or FilterMode.Smooth or FilterMode.SharpBilinear ? (int)o.Filter : (int)FilterMode.SharpBilinear;
                // across: HdW / 256 texels per front pixel (the HD scale, or 1.25 for the Mega Drive's 320-pixel mode)
                ShaderSources.FilterParams(p, o, t.W, t.H, o.CropLeft * f.HdW / Ppu.Width, o.CropTop * k, o.CroppedWidth * f.HdW / Ppu.Width, o.CroppedHeight * k, d.W, d.H, false);
                DrawPass(prog, t, d.X, d.Y, d.W, d.H, p, false);
            }
            else if (f.Signal != null)
            {
                // the decoded TV signal through the screen stage (scanlines, CRT), one scanline per console line
                var t = EnsureTex(ref _ntscTex, f.SignalW, f.SignalH);
                Upload(t, f.Signal, f.SignalW, f.SignalH, false);
                ShaderSources.FilterParams(p, o, t.W, t.H, 0, 0, f.SignalW, f.SignalH, d.W, d.H, curved);
                ShaderSources.SignalTexels(p, f.SignalW / (float)Math.Max(1, o.CroppedWidth), f.SignalH / (float)Math.Max(1, o.CroppedHeight));
                DrawPass(ShaderSources.ScreenProgram(o), t, d.X, d.Y, d.W, d.H, p, false);
            }
            else
            {
                var t = EnsureTex(ref _frameTex, Ppu.Width, Ppu.Height);
                Upload(t, f.Frame, Ppu.Width, Ppu.Height, true);
                // the console's pixels (the old composite choice, before its settings are read again: sharp bilinear)
                int prog = o.Filter == FilterMode.Ntsc ? (int)FilterMode.SharpBilinear : (int)o.Filter;
                ShaderSources.FilterParams(p, o, t.W, t.H, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight, d.W, d.H, curved);
                DrawPass(prog, t, d.X, d.Y, d.W, d.H, p, false);
            }
            if (f.TvFrame != null && f.TvFrameW == viewW && f.TvFrameH == viewH)
            {
                // the TV set and its glass, over the picture; uploaded only when the frame image changed (style, size, layout)
                bool fresh = _tvTex == null || _tvTex.W != viewW || _tvTex.H != viewH;
                var t = EnsureTex(ref _tvTex, viewW, viewH);
                if (fresh || f.TvFrameVersion != _tvVersion) { Upload(t, f.TvFrame, viewW, viewH, false); _tvVersion = f.TvFrameVersion; }
                ScreenParams(p, viewW, viewH);
                DrawPass(ShaderSources.Overlay, t, 0, 0, viewW, viewH, p, true);
            }
            if (f.Alert.W > 0)
            {
                bool fresh = _alertTex == null;
                var t = EnsureTex(ref _alertTex, 1, 1);
                if (fresh) Upload(t, [0xFFFF2020u], 1, 1, false);
                ScreenParams(p, 1, 1);
                DrawPass(ShaderSources.Overlay, t, f.Alert.X, f.Alert.Y, f.Alert.W, f.Alert.H, p, true);
            }
            if (withOverlays && f.Overlay != null && f.OverlayW == viewW && f.OverlayH == viewH)
            {
                bool fresh = _ovTex == null || _ovTex.W != viewW || _ovTex.H != viewH;
                var t = EnsureTex(ref _ovTex, viewW, viewH);
                if (fresh || f.OverlayChanged) Upload(t, f.Overlay, viewW, viewH, false);
                f.OverlayChanged = false;
                p.Clear();
                p[0] = d.X; p[1] = d.Y; p[2] = d.W; p[3] = d.H;
                p[4] = viewW; p[5] = viewH; p[6] = 1f / viewW; p[7] = 1f / viewH;
                p[8] = viewW; p[9] = viewH; p[10] = 1f / viewW; p[11] = 1f / viewH;
                p[13] = curved ? 1 : 0;
                ShaderSources.OverlayOrient(p, o);
                DrawPass(ShaderSources.Overlay, t, 0, 0, viewW, viewH, p, true);
            }
        }
        if (withOverlays && f.Hud != null)
        {
            bool fresh = _hudTex == null || _hudTex.W != f.HudW || _hudTex.H != f.HudH;
            var t = EnsureTex(ref _hudTex, f.HudW, f.HudH);
            if (fresh || f.HudChanged) Upload(t, f.Hud, f.HudW, f.HudH, false);
            f.HudChanged = false;
            p.Clear();
            p[2] = f.HudW; p[3] = f.HudH; p[4] = f.HudW; p[5] = f.HudH; p[8] = f.HudW; p[9] = f.HudH;
            p[6] = 1f / f.HudW; p[7] = 1f / f.HudH; p[10] = p[6]; p[11] = p[7];
            DrawPass(ShaderSources.Overlay, t, f.HudX, f.HudY, f.HudW, f.HudH, p, true);
        }
    }

    /// <summary>Overlay-pass parameters for an image drawn 1:1 over a w x h viewport (no curvature).</summary>
    static void ScreenParams(Span<float> p, int w, int h)
    {
        p.Clear();
        p[2] = w; p[3] = h; p[4] = w; p[5] = h; p[6] = 1f / w; p[7] = 1f / h;
        p[8] = w; p[9] = h; p[10] = 1f / w; p[11] = 1f / h;
    }

    /// <summary>
    /// Draws the frame to the swap chain and presents it. syncInterval: vblanks to show it for (1 = vsync, 2 = every other
    /// vblank at 120 Hz); 0 = do not wait (flip model: the newest frame is shown at the next vblank); tearing: present
    /// immediately (VRR displays). Returns false if the device failed.
    /// </summary>
    public bool Render(GpuFrame f, int syncInterval, bool tearing)
    {
        lock (Lock)
        {
            if (_disposed || Failure != null) return false;
            try
            {
                ApplyResize();
                ApplyOutput();
                if (_hdr)
                {
                    // the picture exactly as in SDR (8-bit sRGB, filters, overlay, HUD), then converted to scRGB
                    DrawScene(EnsureIntermediate(_w, _h), _w, _h, f, true);
                    ConvertPass(_sdrSrv!, _rtv!, _w, _h, _hdrScale);
                }
                else DrawScene(_rtv!, _w, _h, f, true);
                var flags = syncInterval == 0 && tearing && _tearingSupported ? PresentFlags.AllowTearing : PresentFlags.None;
                var r = _sc.Present((uint)syncInterval, flags);
                if (r.Code == Vortice.DXGI.ResultCode.DeviceRemoved.Code || r.Code == Vortice.DXGI.ResultCode.DeviceReset.Code)
                {
                    Failure = "Direct3D device lost (" + _dev.DeviceRemovedReason + ")";
                    return false;
                }
                return true;
            }
            catch (Exception ex) { Failure = "Direct3D error: " + ex.Message; return false; }
        }
    }

    /// <summary>Renders the frame (no HUD) at w x h off screen and reads it back as 0xFFRRGGBB (screenshots, selftest).</summary>
    public uint[] RenderToArgb(GpuFrame f, int w, int h)
    {
        lock (Lock)
        {
            var desc = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None);
            using var rt = _dev.CreateTexture2D(desc);
            using var rtv = _dev.CreateRenderTargetView(rt);
            var hud = f.Hud; f.Hud = null;
            try { DrawScene(rtv, w, h, f, true); }
            finally { f.Hud = hud; }
            var sd = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
            using var st = _dev.CreateTexture2D(sd);
            _ctx.CopyResource(st, rt);
            var m = _ctx.Map(st, 0, MapMode.Read, MapFlags.None);
            var px = new uint[w * h];
            try
            {
                fixed (uint* d = px)
                    for (int y = 0; y < h; y++)
                    {
                        uint* s = (uint*)((byte*)m.DataPointer + (long)y * m.RowPitch);
                        for (int x = 0; x < w; x++) d[y * w + x] = s[x] | 0xFF000000u;
                    }
            }
            finally { _ctx.Unmap(st, 0); }
            return px;
        }
    }

    public void Dispose()
    {
        lock (Lock)
        {
            if (_disposed) return;
            _disposed = true;
            _ctx.ClearState();
            _frameTex?.Dispose(); _ntscTex?.Dispose(); _ovTex?.Dispose(); _hudTex?.Dispose(); _hdTex?.Dispose(); _tvTex?.Dispose(); _alertTex?.Dispose();
            foreach (var p in _ps.Values) p.Dispose();
            _hdrPs.Dispose(); FreeIntermediate();
            _vs.Dispose(); _cb.Dispose(); _linear.Dispose(); _premul.Dispose(); _rs.Dispose();
            _rtv?.Dispose();
            _sc3?.Dispose();
            _sc.Dispose();
            for (int i = 0; i < 100 && Volatile.Read(ref _waiters) > 0; i++) Thread.Sleep(2); // a wait has a short timeout
            // A thread still inside WaitForVBlank keeps the handle: closing it then could close a reused handle value.
            // Leaving it open (it belongs to the swap chain, freed with the process) is the safe side.
            if (_waitable != IntPtr.Zero && Volatile.Read(ref _waiters) == 0) CloseHandle(_waitable);
            _ctx.Dispose(); _dev.Dispose();
        }
    }
}
