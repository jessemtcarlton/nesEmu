using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using NesCore;
using NesCore.Display;
using NesEmu;
using SkiaSharp;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The shader picture path (View &gt; Renderer &gt; GPU shaders, a preview): the same filter programs as the Windows app's Direct3D 11
/// renderer and the Android OpenGL renderer (<see cref="ShaderSources"/>: one body, here as Skia SkSL runtime effects), run by
/// Skia on the GPU where Avalonia draws with one; without a GPU (software rendering, the headless selftest) the effects are
/// compiled but never run (<see cref="NoGpu"/>) and the view uses the CPU path. The frame is taken as
/// <see cref="PictureComposer"/> takes it: the HD picture when one is shown, else the CPU signal stage (composite, S-Video, RF)
/// when one is on, else the console's pixels; the screen stage (nearest, smooth, sharp bilinear, scanlines, CRT with its
/// curvature, mask and bloom, rotation and the tube on its side) is the shader's.
/// </summary>
sealed class GpuPicture
{
    readonly FrameFilter _filter = new();
    readonly uint[] _frame = new uint[Ppu.Width * Ppu.Height];
    readonly ushort[] _idx = new ushort[Ppu.Width * Ppu.Height];
    uint[] _hd = [];
    static readonly Dictionary<int, SKRuntimeEffect?> Effects = [];
    static readonly Dictionary<int, string> Errors = [];
    static readonly object EffectsLock = new();

    /// <summary>The program's compiled effect, or null (its compile error in <see cref="CompileError"/>).</summary>
    public static SKRuntimeEffect? Effect(int program)
    {
        lock (EffectsLock)
        {
            if (Effects.TryGetValue(program, out var e)) return e;
            e = SKRuntimeEffect.Create(ShaderSources.Sksl(program), out string errors);
            Effects[program] = e;
            if (e == null) Errors[program] = errors ?? "unknown error";
            return e;
        }
    }

    /// <summary>Why a program did not compile ("" when it did or was never tried).</summary>
    public static string CompileError(int program) { lock (EffectsLock) return Errors.TryGetValue(program, out var s) ? s : ""; }

    static volatile bool _noGpu;

    /// <summary>Skia draws on the CPU here (no GPU context: software rendering, the headless selftest): the shaders are not run,
    /// as SkiaSharp 2.88's CPU backend stops the process on any runtime effect; the CPU filters draw the picture instead.</summary>
    public static bool NoGpu => _noGpu;

    /// <summary>Raised (render thread) when <see cref="NoGpu"/> becomes true, so the view draws again with the CPU path.</summary>
    public static event Action? GpuUnavailable;

    /// <summary>The last frame's program (selftest).</summary>
    public int Program { get; private set; } = -1;

    /// <summary>A draw operation for the running game's picture in a view of <paramref name="viewW"/> x <paramref name="viewH"/>
    /// device pixels drawn at <paramref name="scale"/> device pixels per unit, or null (no game, an empty view, or the program
    /// did not compile: the caller draws the CPU picture instead).</summary>
    public ICustomDrawOperation? Prepare(EmulatorHost host, DisplayOptions o, int viewW, int viewH, double scale)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(o);
        if (!host.IsLoaded || viewW <= 0 || viewH <= 0) return null;
        var d = DisplayGeometry.ComputeDestRect(o, viewW, viewH);
        if (d.W <= 0 || d.H <= 0) return null;
        bool ntsc = o.WantsNesIndices;
        if (host.NesActive) host.Nes.Ppu.CaptureIndices = ntsc || host.VideoWantsIndices;
        int hdScale, hdW = 0, hdH = 0, phase = 0;
        bool idxValid;
        lock (host.FrontLock)
        {
            Buffer.BlockCopy(host.Front, 0, _frame, 0, _frame.Length * 4);
            hdScale = host.HdShownWith(o) ? host.HdScale : 0;
            if (hdScale > 0)
            {
                hdW = host.HdW; hdH = host.HdH;
                if (_hd.Length != hdW * hdH) _hd = new uint[hdW * hdH];
                Buffer.BlockCopy(host.HdFront, 0, _hd, 0, _hd.Length * 4);
            }
            idxValid = ntsc && hdScale == 0 && host.FrontIdxValid;
            if (idxValid) { Buffer.BlockCopy(host.FrontIdx, 0, _idx, 0, _idx.Length * 2); phase = host.FrontPhase; }
            _filter.Frame = host.FrontFrameNumber;
        }
        _filter.Timing = host.SignalTiming;
        var p = new float[ShaderSources.ParamCount];
        bool curved = o.Filter == FilterMode.Crt && o.CrtCurvature;
        uint[] px;
        int w, h, program;
        if (hdScale > 0)
        {
            // the HD picture; the filters made for 240 lines become sharp bilinear (as the Direct3D renderer)
            px = _hd; w = hdW; h = hdH;
            program = o.Filter is FilterMode.Nearest or FilterMode.Smooth or FilterMode.SharpBilinear ? (int)o.Filter : (int)FilterMode.SharpBilinear;
            ShaderSources.FilterParams(p, o, w, h, o.CropLeft * hdW / Ppu.Width, o.CropTop * hdScale, o.CroppedWidth * hdW / Ppu.Width, o.CroppedHeight * hdScale, d.W, d.H, false);
        }
        else if (_filter.RenderSignal(o, _frame, idxValid ? _idx : null, phase))
        {
            // the decoded TV signal through the screen stage, one scanline per console line
            px = _filter.Signal; w = _filter.SignalWidth; h = _filter.SignalHeight;
            program = ShaderSources.ScreenProgram(o);
            ShaderSources.FilterParams(p, o, w, h, 0, 0, w, h, d.W, d.H, curved);
            ShaderSources.SignalTexels(p, w / (float)Math.Max(1, o.CroppedWidth), h / (float)Math.Max(1, o.CroppedHeight));
        }
        else
        {
            px = _frame; w = Ppu.Width; h = Ppu.Height;
            program = o.Filter == FilterMode.Ntsc ? (int)FilterMode.SharpBilinear : (int)o.Filter;
            ShaderSources.FilterParams(p, o, w, h, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight, d.W, d.H, curved);
        }
        var effect = Effect(program);
        if (effect == null) return null;
        Program = program;
        var image = Snapshot(px, w, h);
        return new Draw(effect, image, p, d, viewW, viewH, scale);
    }

    /// <summary>The picture as an opaque Skia image (0xFFRRGGBB words are BGRA bytes).</summary>
    static unsafe SKImage Snapshot(uint[] px, int w, int h)
    {
        var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var copy = new uint[w * h];
        for (int i = 0; i < copy.Length; i++) copy[i] = 0xFF000000u | px[i];
        fixed (uint* a = copy) return SKImage.FromPixelCopy(info, (nint)a, w * 4);
    }

    /// <summary>One frame's draw: the effect over the destination rectangle, in device pixels.</summary>
    sealed class Draw(SKRuntimeEffect effect, SKImage image, float[] p, IntRect d, int viewW, int viewH, double scale) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = new(0, 0, viewW / scale, viewH / scale);
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() => image.Dispose();

        public void Render(ImmediateDrawingContext context)
        {
            var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (lease == null) return;
            using var l = lease.Lease();
            if (l.GrContext == null)
            {
                // never run a runtime effect on Skia's CPU backend (it aborts the process): the CPU filters take over
                if (!_noGpu) { _noGpu = true; GpuUnavailable?.Invoke(); }
                return;
            }
            var canvas = l.SkCanvas;
            canvas.Save();
            try
            {
                // device pixels: the scanlines and the phosphor mask line up with the screen's pixels
                var m = canvas.TotalMatrix;
                canvas.SetMatrix(SKMatrix.CreateTranslation(m.TransX, m.TransY));
                var u = new SKRuntimeEffectUniforms(effect)
                {
                    ["uSrcRect"] = p.AsSpan(0, 4).ToArray(), ["uTexSize"] = p.AsSpan(4, 4).ToArray(), ["uOutSize"] = p.AsSpan(8, 4).ToArray(),
                    ["uParams"] = p.AsSpan(12, 4).ToArray(), ["uOrient"] = p.AsSpan(16, 4).ToArray(), ["uDest"] = new float[] { d.X, d.Y, d.W, d.H },
                };
                using var src = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
                var ch = new SKRuntimeEffectChildren(effect) { ["uSrc"] = src };
                using var shader = effect.ToShader(true, u, ch);
                using var paint = new SKPaint { Shader = shader, FilterQuality = SKFilterQuality.None, IsAntialias = false };
                canvas.DrawRect(new SKRect(d.X, d.Y, d.X + d.W, d.Y + d.H), paint);
            }
            finally { canvas.Restore(); }
        }
    }
}
