using System.Runtime.InteropServices;
using NesCore.Display;

namespace BeamRacer.CrossPlatform;

// The shader path and the TV frame (headless). Every filter program of the shared ShaderSources expands (ShaderPreprocessor)
// and compiles as Skia SkSL. Headless Skia draws on the CPU, where SkiaSharp 2.88 cannot run a runtime effect: with the
// shaders chosen the view must find that out on its first frame and draw the CPU picture instead (running the shaders on a
// GPU is not checked here: unverified). The preprocessor is checked on a sample, and a TV frame is drawn around the CRT picture.
static partial class SelfTest
{
    static bool _gpuChecked;

    static void GpuChecks(AppSession session, AppCommands commands, string tag)
    {
        _gpuChecked = true;
        bool keepShaders = session.Settings.SkiaShaders;
        var keep = session.Settings.Display.Clone();
        var bad = ShaderSources.AllPrograms.Where(p => GpuPicture.Effect(p) == null).Select(p => $"{p}: {GpuPicture.CompileError(p).Split('\n')[0]}").ToList();
        Check(bad.Count == 0, $"gpu: {ShaderSources.AllPrograms.Length - bad.Count} of {ShaderSources.AllPrograms.Length} filter programs compile as SkSL{(bad.Count > 0 ? ": " + string.Join(" | ", bad) : "")}");
        string crt = ShaderSources.Sksl((int)FilterMode.Crt);
        Check(!crt.Split('\n').Any(l => l.TrimStart().StartsWith('#')) && crt.Contains("Gaus(CrtDist(pos).y + off, -2.0)", StringComparison.Ordinal) && crt.Contains("return float4(Crt(TubeUv(uv)), 1.0);", StringComparison.Ordinal)
              && !crt.Contains("OverlayPixel(uv);", StringComparison.Ordinal),
            "gpu: the CRT program's SkSL is expanded (no directive left, its constants in place, its own branch of FilterMain)");
        var sample = ShaderPreprocessor.Expand("#define A 2\n#define G(a, b) (a * b)\n#if F == 1\nx = G(A, f(1, 2));\n#elif F == 2\ny\n#else\nz\n#endif\n#ifdef A\nhas A\n#endif\n",
            new Dictionary<string, string> { ["F"] = "1" });
        Check(sample == "x = ((2) * (f(1, 2)));\nhas 2\n\n", $"gpu: the preprocessor expands macros, arguments and conditions ({sample.Replace("\n", "\\n", StringComparison.Ordinal)})");

        var main = new MainWindow(session, null) { Width = 800, Height = 700 };
        main.Show();
        Pump();
        commands.SetDisplay(d => { d.TvFrame = TvFrameStyle.None; d.Signal = SignalMode.Rgb; d.Filter = FilterMode.Crt; d.CrtCurvature = true; });
        commands.SetRenderer(true);
        int before = main.View.GpuFrames;
        for (int i = 0; i < 20 && !GpuPicture.NoGpu; i++) { main.View.InvalidateVisual(); Pump(); } // the first frame finds no GPU
        bool tried = main.View.GpuFrames > before;
        main.View.InvalidateVisual();
        Pump();
        int lit;
        using (var shot = Shot(main, "avalonia-gpu-fallback"))
        {
            lit = 0;
            if (shot != null)
            {
                using var fb = shot.Lock();
                var px = new int[fb.Size.Width * fb.Size.Height];
                for (int y = 0; y < fb.Size.Height; y++) Marshal.Copy(fb.Address + y * fb.RowBytes, px, y * fb.Size.Width, fb.Size.Width);
                lit = px.Count(v => (v & 0xFFFFFF) > 0x202020);
            }
        }
        Check(tried && GpuPicture.NoGpu && !main.View.GpuDrawn && !main.View.UsesGpu && lit > 2000,
            $"{tag}: with the shaders chosen and no GPU, the view draws the CPU picture ({lit} lit pixels; no GPU {GpuPicture.NoGpu})");
        main.View.WaitForTvFrame = true;
        main.View.TvFrameDrawn = false;
        commands.SetDisplay(d => { d.TvFrame = TvFrameStyle.WoodConsole; d.CrtCurvature = false; });
        using (Shot(main, "avalonia-tv-frame")) { }
        Check(main.View.TvFrameDrawn, $"{tag}: a TV frame is drawn around the CRT picture");
        main.View.WaitForTvFrame = false;
        main.Close();
        Pump();
        session.Settings.SkiaShaders = keepShaders;
        session.Settings.Display = keep;
        session.Settings.Save();
    }
}
