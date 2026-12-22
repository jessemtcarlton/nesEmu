using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace Feasibility;

/// <summary>
/// The GPU render stubs on a D3D11 hardware device with no window and no swap chain (nothing is presented). Every test is a
/// few short frames: each frame's work is a handful of dispatches measured with timestamp queries; a test stops early if a
/// frame takes over 100 ms or the whole test over 3 s, and the device is released at the end. Results are compared with the
/// CPU picture of the same work where the order allows (opaque, in order).
/// </summary>
sealed class GpuBench : IDisposable
{
    readonly ID3D11Device _dev;
    readonly ID3D11DeviceContext _ctx;
    public readonly string Adapter;

    public sealed class Result
    {
        public required string Name { get; init; }
        public double Ms, MsMin, MsMax, Mpix;
        public int Frames;
        public string Line() => string.Create(CultureInfo.InvariantCulture,
            $"{Name,-62} {Ms,8:F3} ms/frame ({MsMin:F3}-{MsMax:F3}) {Mpix,9:F0} Mpixel/s, {Frames} frames");
    }

    public GpuBench()
    {
        var levels = new[] { FeatureLevel.Level_11_0 };
        D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.None, levels, out var dev, out var ctx).CheckError();
        _dev = dev!;
        _ctx = ctx!;
        using var dxgi = _dev.QueryInterface<Vortice.DXGI.IDXGIDevice>();
        using var adapter = dxgi.GetAdapter();
        Adapter = adapter.Description.Description;
    }

    public void Dispose()
    {
        _ctx.ClearState();
        _ctx.Flush();
        _ctx.Dispose();
        _dev.Dispose();
    }

    ID3D11ComputeShader Shader(string src, string entry, params (string Name, string Value)[] defines)
    {
        var macros = defines.Select(d => new ShaderMacro(d.Name, d.Value)).ToArray();
        var r = Compiler.Compile(src, macros, null!, entry, "feasibility", "cs_5_0", ShaderFlags.OptimizationLevel3, out Blob? code, out Blob? err);
        try
        {
            if (r.Failure || code == null)
                throw new InvalidOperationException("shader " + entry + ": " + (err != null ? Marshal.PtrToStringAnsi(err.BufferPointer) : r.ToString()));
            return _dev.CreateComputeShader(code.AsBytes());
        }
        finally { code?.Dispose(); err?.Dispose(); }
    }

    sealed class Buf(ID3D11Buffer b, ID3D11UnorderedAccessView v) : IDisposable
    {
        public readonly ID3D11Buffer B = b;
        public readonly ID3D11UnorderedAccessView V = v;
        public void Dispose() { V.Dispose(); B.Dispose(); }
    }

    Buf Buffer<T>(T[] data) where T : unmanaged
    {
        var desc = new BufferDescription((uint)(data.Length * Marshal.SizeOf<T>()), BindFlags.UnorderedAccess, ResourceUsage.Default,
            CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, (uint)Marshal.SizeOf<T>());
        var b = _dev.CreateBuffer(data, desc);
        var v = _dev.CreateUnorderedAccessView(b, new UnorderedAccessViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView { FirstElement = 0, NumElements = (uint)data.Length },
        });
        return new Buf(b, v);
    }

    T[] Read<T>(Buf buf, int length) where T : unmanaged
    {
        var desc = new BufferDescription((uint)(length * Marshal.SizeOf<T>()), BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
        using var staging = _dev.CreateBuffer(desc);
        _ctx.CopyResource(staging, buf.B);
        var m = _ctx.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var result = new T[length];
            unsafe { new ReadOnlySpan<T>((void*)m.DataPointer, length).CopyTo(result); }
            return result;
        }
        finally { _ctx.Unmap(staging, 0); }
    }

    /// <summary>Times frames of <paramref name="frame"/> with timestamp queries.</summary>
    Result Time(string name, double pixelsPerFrame, Action frame)
    {
        using var disjoint = _dev.CreateQuery(new QueryDescription(QueryType.TimestampDisjoint));
        using var t0 = _dev.CreateQuery(new QueryDescription(QueryType.Timestamp));
        using var t1 = _dev.CreateQuery(new QueryDescription(QueryType.Timestamp));
        var list = new List<double>();
        var total = Stopwatch.StartNew();
        for (int f = 0; f < 18; f++)
        {
            _ctx.Begin(disjoint);
            _ctx.End(t0);
            frame();
            _ctx.End(t1);
            _ctx.End(disjoint);
            _ctx.Flush();
            var wait = Stopwatch.StartNew();
            QueryDataTimestampDisjoint dj;
            while (!_ctx.GetData(disjoint, AsyncGetDataFlags.None, out dj))
            {
                if (wait.Elapsed.TotalSeconds > 2) throw new TimeoutException(name + ": the GPU did not finish a frame in 2 s; stopped");
                Thread.Sleep(1);
            }
            ulong a, b;
            while (!_ctx.GetData(t0, AsyncGetDataFlags.None, out a) || !_ctx.GetData(t1, AsyncGetDataFlags.None, out b))
            {
                if (wait.Elapsed.TotalSeconds > 2) throw new TimeoutException(name + ": no timestamps in 2 s; stopped");
                Thread.Sleep(1);
            }
            if (dj.Disjoint || b < a) continue;
            double ms = (b - a) * 1000.0 / dj.Frequency;
            if (f >= 3) list.Add(ms);
            if (ms > 100 || total.Elapsed.TotalSeconds > 3) break;
        }
        if (list.Count == 0) list.Add(double.NaN);
        list.Sort();
        double med = list[list.Count / 2];
        return new Result { Name = name, Ms = med, MsMin = list[0], MsMax = list[^1], Mpix = pixelsPerFrame / med / 1000, Frames = list.Count };
    }

    // ---------------------------------------------------------------- triangles

    Result Triangles(string name, bool rdp, int w, int h, int count, double area, int seed, out int mismatches)
    {
        int tex = rdp ? 32 : 64, tilesX = (w + 7) / 8, tilesY = (h + 7) / 8, words = (count + 31) / 32;
        var tris = TriData.Make(count, area, w, h, seed, tex);
        var texData = new uint[64 * 64];
        var rng = new Random(5);
        for (int i = 0; i < texData.Length; i++) texData[i] = rdp ? (uint)(rng.Next(1, 0x10000) | 1) : (uint)rng.Next() | 0xFF000000;
        var defines = new[] { ("W", w.ToString(CultureInfo.InvariantCulture)), ("H", h.ToString(CultureInfo.InvariantCulture)),
            ("TILESX", tilesX.ToString(CultureInfo.InvariantCulture)), ("COUNT", count.ToString(CultureInfo.InvariantCulture)),
            ("WORDS", words.ToString(CultureInfo.InvariantCulture)), ("RDP", rdp ? "1" : "0") };
        using var bin = Shader(GpuShaders.Triangles, "Bin", defines);
        using var raster = Shader(GpuShaders.Triangles, "Raster", defines);
        using var bTris = Buffer(tris);
        using var bTex = Buffer(texData);
        using var bFb = Buffer(new uint[w * h]);
        using var bZ = Buffer(new uint[w * h]);
        using var bBins = Buffer(new uint[tilesX * tilesY * words]);
        double pixels = TriData.Coverage(tris);
        void Frame()
        {
            _ctx.ClearUnorderedAccessView(bBins.V, new Int4(0, 0, 0, 0));
            _ctx.ClearUnorderedAccessView(bFb.V, new Int4(0, 0, 0, 0));
            _ctx.ClearUnorderedAccessView(bZ.V, new Int4(-1, -1, -1, -1));
            _ctx.CSSetUnorderedAccessView(0, bTris.V);
            _ctx.CSSetUnorderedAccessView(1, bTex.V);
            _ctx.CSSetUnorderedAccessView(2, bFb.V);
            _ctx.CSSetUnorderedAccessView(3, bZ.V);
            _ctx.CSSetUnorderedAccessView(4, bBins.V);
            _ctx.CSSetShader(bin);
            _ctx.Dispatch((uint)((count + 63) / 64), 1, 1);
            _ctx.CSSetShader(raster);
            _ctx.Dispatch((uint)tilesX, (uint)tilesY, 1);
        }
        var result = Time(name, pixels, Frame);
        // the same frame on the CPU kernel: the pictures agree where the same pixel centres are covered (edge rules and
        // float rounding may differ on a few pixels)
        var gpu = Read<uint>(bFb, w * h);
        mismatches = 0;
        if (rdp)
        {
            var fb = new ushort[w * h];
            var z = new ushort[w * h];
            Array.Fill(z, (ushort)0xFFFF);
            RasterCpu.Rdp(tris, fb, z, w, h, Array.ConvertAll(texData, x => (ushort)x));
            for (int i = 0; i < fb.Length; i++) if (fb[i] != (ushort)gpu[i]) mismatches++;
        }
        else
        {
            var fb = new uint[w * h];
            var z = new uint[w * h];
            Array.Fill(z, 0xFFFFFFFFu);
            RasterCpu.Gs(tris, fb, z, w, h, texData);
            for (int i = 0; i < fb.Length; i++) if (fb[i] != gpu[i]) mismatches++;
        }
        return result;
    }

    // ---------------------------------------------------------------- forward-mapped quads

    Result Quads(string name, bool cel, int w, int h, int count, int size, int seed)
    {
        var prims = new float[count * 8];
        var rng = new Random(seed);
        double pixels = 0;
        for (int n = 0; n < count; n++)
        {
            if (cel)
            {
                double ang = rng.NextDouble() * Math.PI * 2;
                prims[n * 8] = rng.Next(60, w - 60);
                prims[n * 8 + 1] = rng.Next(60, h - 60);
                prims[n * 8 + 2] = (float)(Math.Cos(ang) * 1.2);
                prims[n * 8 + 3] = (float)(Math.Sin(ang) * 1.2);
                pixels += size * size;
            }
            else
            {
                float cx = rng.Next(size, w - size), cy = rng.Next(size, h - size);
                for (int k = 0; k < 4; k++)
                {
                    double ang = k * Math.PI / 2 + rng.NextDouble() * 0.4 + n;
                    prims[n * 8 + k * 2] = cx + (float)(Math.Cos(ang) * size * 0.7);
                    prims[n * 8 + k * 2 + 1] = cy + (float)(Math.Sin(ang) * size * 0.7);
                }
                pixels += size * size;
            }
        }
        var tex = new uint[32 * 32];
        for (int i = 0; i < tex.Length; i++) tex[i] = (uint)rng.Next(1, 0x10000);
        int lines = cel ? size : size * 2;
        using var cs = Shader(GpuShaders.Quads, "Lines", ("W", w.ToString(CultureInfo.InvariantCulture)), ("H", h.ToString(CultureInfo.InvariantCulture)),
            ("COUNT", count.ToString(CultureInfo.InvariantCulture)), ("LINES", lines.ToString(CultureInfo.InvariantCulture)),
            ("CEL", cel ? "1" : "0"), ("SRC", size.ToString(CultureInfo.InvariantCulture)));
        using var bPrims = Buffer(prims);
        using var bTex = Buffer(tex);
        using var bFb = Buffer(new uint[w * h]);
        void Frame()
        {
            _ctx.ClearUnorderedAccessView(bFb.V, new Int4(0, 0, 0, 0));
            _ctx.CSSetUnorderedAccessView(0, bPrims.V);
            _ctx.CSSetUnorderedAccessView(1, bTex.V);
            _ctx.CSSetUnorderedAccessView(2, bFb.V);
            _ctx.CSSetShader(cs);
            _ctx.Dispatch((uint)((count * lines + 63) / 64), 1, 1);
        }
        return Time(name, pixels, Frame);
    }

    /// <summary>All GPU tests: each system's typical frame and its hardware's peak fill.</summary>
    public List<Result> Run(Action<string> log)
    {
        var results = new List<Result>();
        void Add(Result r, int mismatches = -1)
        {
            results.Add(r);
            log(r.Line() + (mismatches >= 0 ? $", {mismatches} pixels differ from the CPU kernel" : ""));
        }
        Add(Triangles("N64 RDP-style 320x240, 4000 tris x ~60 px (typical)", true, 320, 240, 4000, 60, 1, out int m1), m1);
        Add(Triangles("N64 RDP-style 320x240, 4000 tris x ~260 px (1-cycle peak fill)", true, 320, 240, 4000, 260, 2, out int m2), m2);
        Add(Triangles("PS2 GS-style 640x448, 60000 tris x ~50 px (heavy game)", false, 640, 448, 60000, 50, 3, out int m3), m3);
        Add(Triangles("PS2 GS-style 640x448, 20000 tris x ~1000 px (textured peak fill)", false, 640, 448, 20000, 1000, 4, out int m4), m4);
        Add(Triangles("GameCube-style 640x480, 60000 tris x ~30 px (3.6 M tris/s)", false, 640, 480, 60000, 30, 6, out int m5), m5);
        Add(Quads("Saturn VDP1-style 352x240, 1500 quads ~24x24", false, 352, 240, 1500, 24, 7));
        Add(Quads("3DO CEL-style 320x240, 1500 cels 32x32 src", true, 320, 240, 1500, 32, 8));
        return results;
    }
}
