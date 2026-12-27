namespace NesCore.Display;

/// <summary>
/// The GPU filter shaders, shared by the desktop Direct3D 11 renderer (HLSL) and the Android OpenGL ES 3 renderer (GLSL ES):
/// one body (Shaders/filters.fxh) written in the common subset of both languages plus a small prelude per language.
/// </summary>
public static class ShaderSources
{
    /// <summary>Program ids: the <see cref="FilterMode"/> values (the screen stage), the signal stage's encoder and the overlay pass.</summary>
    public const int Overlay = 9;
    /// <summary>The signal stage's RGB encoder (<see cref="RgbSignal"/> on the GPU): drawn into a texture the screen stage then draws.</summary>
    public const int Signal = 6;

    /// <summary>Every program a renderer needs (all filters, the signal encoder, the overlay).</summary>
    public static readonly int[] AllPrograms = { (int)FilterMode.Nearest, (int)FilterMode.Smooth, (int)FilterMode.Scanlines, (int)FilterMode.Crt, (int)FilterMode.Ntsc, (int)FilterMode.SharpBilinear, Signal, Overlay };

    /// <summary>
    /// The program that draws the screen stage of <paramref name="o"/>: its filter, but a decoded signal picture (about 683
    /// columns for 256 pixels) on the plain screen is scaled sharp bilinear, as the composite filter always was (nearest would
    /// give its columns uneven widths).
    /// </summary>
    public static int ScreenProgram(DisplayOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (o.Filter == FilterMode.Ntsc) return (int)FilterMode.SharpBilinear;
        return o.SignalActive && o.Filter == FilterMode.Nearest ? (int)FilterMode.SharpBilinear : (int)o.Filter;
    }

    static string Load(string name)
    {
        using var s = typeof(ShaderSources).Assembly.GetManifestResourceStream("NesCore.Shaders." + name)
            ?? throw new InvalidOperationException("missing shader resource " + name);
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    static readonly Lazy<string> Body = new(() => Load("filters.fxh"));
    static readonly Lazy<string> HlslPrelude = new(() => Load("prelude.hlsl"));
    static readonly Lazy<string> GlslPrelude = new(() => Load("prelude.glsl"));

    /// <summary>HLSL source with entry points VSMain (vs_4_0) and PSMain (ps_4_0) for the given program.</summary>
    public static string Hlsl(int program) =>
        $"#define FILTER {program}\n{HlslPrelude.Value}\n#line 1 \"filters.fxh\"\n{Body.Value}\n" +
        "float4 PSMain(VsOut i) : SV_Target { return FilterMain(i.uv); }\n";

    /// <summary>GLSL ES 3.00 fragment shader for the given program. <paramref name="srgbTexture"/>: the source is an sRGB
    /// texture the GPU decodes to linear light on fetch, so the CRT filter skips its own conversion (CRT only).</summary>
    public static string GlslFragment(int program, bool srgbTexture = false) =>
        $"#version 300 es\n#define FILTER {program}\n{(srgbTexture ? "#define SRGB_TEXTURE 1\n" : "")}{GlslPrelude.Value}\n{Body.Value}\nvoid main() {{ fragColor = FilterMain(vUv); }}\n";

    /// <summary>GLSL ES 3.00 vertex shader: a full-viewport quad from gl_VertexID (4-vertex triangle strip, no buffers).</summary>
    public const string GlslVertex =
        "#version 300 es\nout vec2 vUv;\nvoid main() {\n" +
        "  vec2 t = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1));\n" +
        "  vUv = t;\n  gl_Position = vec4(t.x * 2.0 - 1.0, 1.0 - t.y * 2.0, 0.0, 1.0);\n}\n";


    /// <summary>Floats in a pass's uniform block (five float4: uSrcRect, uTexSize, uOutSize, uParams, uOrient).</summary>
    public const int ParamCount = 20;

    /// <summary>
    /// Uniform block (<see cref="ParamCount"/> floats, same layout as the HLSL cbuffer) for a filter pass. The picture is turned
    /// as <see cref="DisplayOptions.Rotation"/> says; the scanline filters work in the tube's frame (<see cref="DisplayOptions.Tube"/>).
    /// </summary>
    public static void FilterParams(Span<float> p, DisplayOptions o, int texW, int texH, float srcX, float srcY, float srcW, float srcH, int outW, int outH, bool curvature)
    {
        ArgumentNullException.ThrowIfNull(o);
        p[0] = srcX; p[1] = srcY; p[2] = srcW; p[3] = srcH;
        p[4] = texW; p[5] = texH; p[6] = 1f / texW; p[7] = 1f / texH;
        p[8] = outW; p[9] = outH; p[10] = 1f / Math.Max(1, outW); p[11] = 1f / Math.Max(1, outH);
        p[12] = o.ScanlineStrength / 100f; p[13] = curvature ? DisplayGeometry.CrtWarpAmount : 0f;
        // CRT: z = mask type + strength (whole part the CrtMask, fraction the strength 0..1 scaled by 0.999), w = bloom 0..1
        p[14] = (float)DisplayGeometry.CrtMaskOf(o) + Math.Clamp(DisplayGeometry.CrtMaskAmount(o), 0, 1) * 0.999f;
        p[15] = o.CrtBloom / 100f;
        // orientation: the tube on its side takes one quarter of the user's turn, the picture in the tube the rest
        int tube = o.VerticalScan ? 1 : 0;
        p[16] = (o.QuarterTurns - tube) & 3; p[17] = tube; p[18] = 1; p[19] = 1;
    }

    /// <summary>A screen pass over a decoded signal picture: <paramref name="across"/> texels per console pixel across the source
    /// (its columns), <paramref name="down"/> down it (call after <see cref="FilterParams"/>).</summary>
    public static void SignalTexels(Span<float> p, float across, float down = 1)
    {
        p[18] = across; p[19] = down;
    }

    /// <summary>
    /// Uniform block of the signal encoder (<see cref="Signal"/>) drawing <paramref name="outW"/> x <paramref name="lines"/> texels
    /// from the picture at (<paramref name="srcX"/>, <paramref name="srcY"/>, <paramref name="srcW"/>, <paramref name="srcH"/>) of
    /// a texture <paramref name="texW"/> x <paramref name="texH"/> (srcH: one or more rows per line), for the settings
    /// <paramref name="s"/> at <paramref name="cyclesPerPixel"/> subcarrier cycles per source pixel. <paramref name="firstLine"/>:
    /// the console line the picture starts at. The same encode and decode as <see cref="RgbSignal.Render"/>.
    /// </summary>
    public static void SignalParams(Span<float> p, in RgbSignal.Settings s, int texW, int texH, int srcX, int srcY, int srcW, int srcH,
        int outW, int lines, double cyclesPerPixel, int firstLine = 0)
    {
        p.Clear();
        p[0] = srcX; p[1] = srcY; p[2] = srcW; p[3] = srcH;
        p[4] = texW; p[5] = texH; p[6] = 1f / texW; p[7] = 1f / texH;
        p[8] = outW; p[9] = lines; p[10] = 1f / Math.Max(1, outW); p[11] = 1f / Math.Max(1, lines);
        var t = s.Timing;
        double z = s.Timing.PhaseAt(s.Frame, firstLine), z1 = s.Timing.PhaseAt(s.Frame + 1, firstLine);
        p[12] = (float)cyclesPerPixel; p[13] = (float)(t.LinePhase - Math.Floor(t.LinePhase));
        p[14] = (float)z; p[15] = s.MergeFields && Math.Abs(z - z1) > 1e-9 ? (float)z1 : -1f;
        int mode = s.Mode switch { SignalMode.SVideo => 1, SignalMode.Rf => 3, _ => 2 };
        p[16] = mode + (t.Pal ? 4 : 0) + ((firstLine & 1) != 0 ? 8 : 0) + 16 * (int)(s.Frame & 0xFFFF);
        p[17] = Math.Clamp(s.Sharpness, 0, 1) * (s.Mode == SignalMode.Rf ? RgbSignal.RfSharpness : 1);
        p[18] = s.HueDegrees * MathF.PI / 180f; p[19] = s.Saturation;
    }

    /// <summary>The overlay pass's orientation (Lua drawings over a curved picture are bent as the tube is mounted).</summary>
    public static void OverlayOrient(Span<float> p, DisplayOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        p[16] = 0; p[17] = o.VerticalScan ? 1 : 0;
    }
}
