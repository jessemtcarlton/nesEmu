using System.Diagnostics;
using CommodoreCore;

// vic6560test [--verbose]
//   The VIC-20's video and sound chip alone (MOS 6560 / 6561) on a fake 16K bus: frame lengths, a text screen, 8 x 16 and
//   multicolour characters, the origin and size registers, the raster read-back, the light pen, voice pitches against the
//   documented formula, the noise, the volume, determinism and speed.
static class Vic6560Test
{
    sealed class FakeBus : IVicBus
    {
        public readonly byte[] Mem = new byte[0x4000];
        public readonly byte[] Color = new byte[0x400];
        public byte VicRead(int address) => Mem[address & 0x3FFF];
        public byte ColorRead(int address) => Color[address & 0x3FF];
    }

    static int _failed;
    static bool _verbose;

    static void Check(bool ok, string what)
    {
        if (!ok) _failed++;
        if (!ok || _verbose) Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    // A glyph for screen code 1, 8 x 8: an "A"-like shape with every row different.
    static readonly byte[] Glyph = [0x18, 0x24, 0x42, 0x7E, 0x42, 0x81, 0xC3, 0x0F];

    public static int Run(string[] a)
    {
        _verbose = a.Contains("--verbose");
        _failed = 0;
        foreach (var model in new[] { VicModel.Ntsc6560, VicModel.Pal6561 })
        {
            FrameLength(model);
            TextScreen(model);
            RasterReadBack(model);
        }
        Tall();
        Multicolour();
        OriginAndSize();
        LightPen();
        Voices();
        Noise();
        Silence();
        Determinism();
        Speed();
        Console.WriteLine(_failed == 0 ? "vic6560test: all passed" : $"vic6560test: {_failed} FAILED");
        return _failed == 0 ? 0 : 1;
    }

    // The KERNAL's default screen for the model: 22 x 23 at VIC 3E00h (CPU 1E00h), characters at VIC 0000h (CPU 8000h).
    static (Vic6560 Vic, FakeBus Bus) Setup(VicModel model)
    {
        var bus = new FakeBus();
        var vic = new Vic6560(model) { Bus = bus, Border = VicBorder.Full };
        bool pal = model == VicModel.Pal6561;
        vic.Write(0, (byte)(pal ? 12 : 5));
        vic.Write(1, (byte)(pal ? 38 : 25));
        vic.Write(2, 0x80 | 22);
        vic.Write(3, 23 << 1);
        vic.Write(5, 0xF0);
        vic.Write(15, 0x1B); // background white, normal (not reversed), border cyan
        for (int i = 0; i < 8; i++) bus.Mem[8 + i] = Glyph[i];
        for (int i = 0; i < 16; i++) bus.Mem[0x10 + i] = (byte)(i * 17); // code 2: row i = i x 11h (for 8 x 16)
        return (vic, bus);
    }

    static void RunFrame(Vic6560 vic)
    {
        vic.FrameReady = false;
        while (!vic.FrameReady) vic.Tick();
    }

    static uint Px(Vic6560 vic, int x, int y) => vic.FrameBuffer[y * vic.FrameWidth + x];

    static void FrameLength(VicModel model)
    {
        var (vic, _) = Setup(model);
        RunFrame(vic);
        int n = 0;
        vic.FrameReady = false;
        while (!vic.FrameReady) { vic.Tick(); n++; }
        int expect = model == VicModel.Pal6561 ? 71 * 312 : 65 * 261;
        Check(n == expect, $"{model}: frame is {n} cycles (expected {expect})");
        Check(vic.Line == 0 && vic.Cycle == 0, $"{model}: frame ends at line 0 cycle 0");
    }

    static void TextScreen(VicModel model)
    {
        var (vic, bus) = Setup(model);
        // code 1 in red at row 2, column 3
        bus.Mem[0x3E00 + 2 * 22 + 3] = 1;
        bus.Color[0x200 + 2 * 22 + 3] = 2;
        RunFrame(vic);
        var (ox, oy) = vic.DefaultScreenOrigin;
        bool ok = true;
        for (int r = 0; r < 8; r++)
            for (int i = 0; i < 8; i++)
            {
                uint want = (Glyph[r] << i & 0x80) != 0 ? Vic6560.Palette[2] : Vic6560.Palette[1];
                if (Px(vic, ox + 24 + i, oy + 16 + r) != want) ok = false;
            }
        Check(ok, $"{model}: glyph drawn in red on white at row 2 column 3");
        Check(Px(vic, ox + 23, oy + 16) == Vic6560.Palette[1] && Px(vic, ox + 32, oy + 16) == Vic6560.Palette[1], $"{model}: blank cells around it are background");
        Check(Px(vic, ox - 1, oy) == Vic6560.Palette[3] && Px(vic, ox + 176, oy + 100) == Vic6560.Palette[3]
            && Px(vic, ox, oy - 1) == Vic6560.Palette[3] && Px(vic, ox, oy + 184) == Vic6560.Palette[3], $"{model}: border cyan around the 176 x 184 screen");
        Check(Px(vic, 0, 0) == 0xFF000000, $"{model}: blanking is black in the full frame");

        // reverse: register 15 bit 3 clear swaps character and background colour
        vic.Write(15, 0x13);
        RunFrame(vic);
        Check(Px(vic, ox + 24 + 3, oy + 16) == Vic6560.Palette[1] && Px(vic, ox + 24, oy + 16) == Vic6560.Palette[2], $"{model}: reverse mode swaps the colours");

        // the cropped window is the default screen itself
        vic.Write(15, 0x1B);
        vic.Border = VicBorder.Cropped;
        RunFrame(vic);
        Check(vic.FrameWidth == 176 && vic.FrameHeight == 184 && Px(vic, 24 + 3, 16) == Vic6560.Palette[2], $"{model}: cropped 176 x 184 window starts at the screen");
        vic.Border = VicBorder.Normal;
        bool pal = model == VicModel.Pal6561;
        Check(vic.FrameWidth == (pal ? 233 : 210) && vic.FrameHeight == (pal ? 284 : 233), $"{model}: normal window {vic.FrameWidth} x {vic.FrameHeight}");
    }

    static void Tall()
    {
        var (vic, bus) = Setup(VicModel.Pal6561);
        vic.Write(3, (12 << 1) | 1); // 12 rows of 8 x 16
        bus.Mem[0x3E00 + 1 * 22 + 0] = 2; // code 2 at row 1, column 0: pattern bytes at 2 x 16 = 20h
        for (int i = 0; i < 16; i++) bus.Mem[0x20 + i] = (byte)(0x80 >> (i & 7));
        bus.Color[0x200 + 22] = 0; // black
        RunFrame(vic);
        var (ox, oy) = vic.DefaultScreenOrigin;
        bool ok = true;
        for (int r = 0; r < 16; r++)
            for (int i = 0; i < 8; i++)
                if (Px(vic, ox + i, oy + 16 + r) != (i == (r & 7) ? Vic6560.Palette[0] : Vic6560.Palette[1])) ok = false;
        Check(ok, "8 x 16: the character's 16 lines come from code x 16");
        Check(Px(vic, ox, oy + 12 * 16) == Vic6560.Palette[3] && Px(vic, ox, oy + 12 * 16 - 1) != Vic6560.Palette[3], "8 x 16: 12 rows are 192 lines");
    }

    static void Multicolour()
    {
        var (vic, bus) = Setup(VicModel.Ntsc6560);
        vic.Write(14, 0x6F); // auxiliary blue
        vic.Write(15, 0x1D); // background white, border green (5)
        bus.Mem[0x3E00] = 3;
        for (int i = 0; i < 8; i++) bus.Mem[0x18 + i] = 0x1B; // 00 01 10 11
        bus.Color[0x200] = 8 | 2; // multicolour, character colour red
        RunFrame(vic);
        var (ox, oy) = vic.DefaultScreenOrigin;
        uint[] want = [Vic6560.Palette[1], Vic6560.Palette[5], Vic6560.Palette[2], Vic6560.Palette[6]];
        bool ok = true;
        for (int i = 0; i < 8; i++) if (Px(vic, ox + i, oy + 3) != want[i / 2]) ok = false;
        Check(ok, "multicolour: 00 background, 01 border, 10 character, 11 auxiliary, double-wide");
    }

    static void OriginAndSize()
    {
        var (vic, bus) = Setup(VicModel.Pal6561);
        vic.Write(0, 20);
        vic.Write(1, 50);
        vic.Write(2, 0x80 | 10);
        vic.Write(3, 5 << 1);
        vic.Write(15, 0x0B); // black background
        for (int i = 0; i < 50; i++) { bus.Mem[0x3E00 + i] = 4; bus.Color[0x200 + i] = 1; }
        for (int i = 0; i < 8; i++) bus.Mem[0x20 + i] = 0xFF; // code 4: solid
        RunFrame(vic);
        int x0 = 80, y0 = 100;
        Check(Px(vic, x0, y0) == Vic6560.Palette[1] && Px(vic, x0 - 1, y0) == Vic6560.Palette[3] && Px(vic, x0, y0 - 1) == Vic6560.Palette[3], "origin 20, 50 puts the screen at pixel 80, line 100");
        Check(Px(vic, x0 + 79, y0 + 39) == Vic6560.Palette[1] && Px(vic, x0 + 80, y0) == Vic6560.Palette[3] && Px(vic, x0, y0 + 40) == Vic6560.Palette[3], "10 columns x 5 rows end at 80 pixels x 40 lines");
        // the matrix is row-major in columns of the current width: cell 10 is row 1 column 0
        bus.Mem[0x3E00 + 10] = 0;
        RunFrame(vic);
        Check(Px(vic, x0, y0 + 8) == Vic6560.Palette[0] && Px(vic, x0 + 8, y0 + 8) == Vic6560.Palette[1], "row 1 starts at matrix offset = columns");
        // a mid-frame change takes effect from the next line drawn: border colour changed at line 150
        while (vic.Line != 150) vic.Tick();
        vic.Write(15, 0x0A);
        RunFrame(vic);
        Check(Px(vic, 30, 149) == Vic6560.Palette[3] && Px(vic, 30, 150) == Vic6560.Palette[2], "border colour written at line 150 shows from line 150");
    }

    static void RasterReadBack(VicModel model)
    {
        var (vic, _) = Setup(model);
        RunFrame(vic);
        int lines = 0, last = -1, run = 0;
        bool ok = true;
        vic.FrameReady = false;
        do
        {
            int raster = vic.Read(4) << 1 | vic.Read(3) >> 7;
            if (raster != vic.Line) ok = false;
            if (raster != last)
            {
                if (last >= 0 && (raster != last + 1 || run != vic.CyclesPerLine)) ok = false;
                last = raster;
                run = 0;
                lines++;
            }
            run++;
            vic.Tick();
        } while (!vic.FrameReady);
        Check(ok && lines == vic.LinesPerFrame && (vic.Read(3) & 0x7E) == 23 << 1, $"{model}: raster 9004h / 9003h bit 7 counts 0..{lines - 1}, {vic.CyclesPerLine} cycles each");
    }

    static void LightPen()
    {
        var (vic, _) = Setup(VicModel.Pal6561);
        while (vic.Line != 101 || vic.Cycle != 30) vic.Tick();
        vic.SetLightPen(true);
        for (int i = 0; i < 500; i++) vic.Tick();
        vic.SetLightPen(true); // no new edge: no new latch
        Check(vic.Read(6) == 60 && vic.Read(7) == 50, $"light pen latches cycle x 2, line / 2 ({vic.Read(6)}, {vic.Read(7)})");
    }

    // Runs the chip for the given seconds with only the given registers set and returns the samples.
    static float[] Sound(VicModel model, int seconds, params (int Reg, byte V)[] regs)
    {
        var vic = new Vic6560(model) { Bus = new FakeBus(), SampleRate = 44100, DiscardOutput = true };
        foreach (var (r, v) in regs) vic.Write(r, v);
        var all = new List<float>();
        var buf = new float[4096];
        for (int s = 0; s < seconds * 50; s++)
        {
            for (int i = 0; i < vic.ClockHz / 50; i++) vic.Tick();
            int n = vic.ReadSamples(buf);
            for (int i = 0; i < n; i++) all.Add(buf[i]);
        }
        return [.. all];
    }

    // Frequency from the rising zero crossings: whole periods between the first and the last one.
    static double Frequency(float[] s, int skip)
    {
        int n = 0, first = -1, last = -1;
        for (int i = skip + 1; i < s.Length; i++)
            if (s[i - 1] < 0 && s[i] >= 0) { n++; if (first < 0) first = i; last = i; }
        return n < 2 ? 0 : (n - 1) / ((last - first) / 44100.0);
    }

    static void Voices()
    {
        foreach (var model in new[] { VicModel.Ntsc6560, VicModel.Pal6561 })
        {
            int clock = model == VicModel.Pal6561 ? 1108405 : 1022727;
            foreach (var (reg, x, div) in new[] { (10, 100, 256), (10, 64, 256), (11, 64, 128), (11, 120, 128), (12, 100, 64), (12, 115, 64) })
            {
                var s = Sound(model, 2, (reg, (byte)(0x80 | x)), (14, 15));
                double f = Frequency(s, 4410);
                double want = clock / (double)(div * (127 - x));
                Check(Math.Abs(f - want) / want < 0.01, $"{model}: register {0x9000 + reg:X4} = {0x80 | x:X2}h: {f:F1} Hz (formula {want:F1} Hz)");
            }
        }
        var off = Sound(VicModel.Pal6561, 1, (10, 100), (14, 15));
        Check(off.All(v => Math.Abs(v) < 1e-6), "bit 7 clear: voice off");
    }

    static void Noise()
    {
        var s = Sound(VicModel.Pal6561, 1, (13, 0x80 | 100), (14, 15));
        int distinct = s.Skip(4410).Select(v => MathF.Round(v, 3)).Distinct().Count();
        double mean = s.Skip(4410).Average(), var = s.Skip(4410).Average(v => (v - mean) * (v - mean));
        // a run of differently long highs and lows: the intervals between crossings are not all the same
        var gaps = new List<int>();
        int lastI = -1;
        for (int i = 4411; i < s.Length; i++)
            if (s[i - 1] < 0 && s[i] >= 0) { if (lastI >= 0) gaps.Add(i - lastI); lastI = i; }
        Check(distinct > 50 && var > 0.01 && gaps.Count > 20 && gaps.Max() > 2 * gaps.Min(), $"noise varies ({distinct} levels, variance {var:F3}, gaps {gaps.Min()}..{gaps.Max()})");
    }

    static void Silence()
    {
        var s = Sound(VicModel.Ntsc6560, 1, (10, 0x80 | 100), (11, 0x80 | 90), (12, 0x80 | 80), (13, 0x80 | 70), (14, 0));
        Check(s.All(v => v == 0), "volume 0: silence with every voice on");
    }

    static void Determinism()
    {
        (ulong Video, ulong Audio) RunOnce()
        {
            var (vic, bus) = Setup(VicModel.Pal6561);
            for (int i = 0; i < 0x4000; i++) bus.Mem[i] = (byte)(i * 7 + (i >> 5));
            for (int i = 0; i < 0x400; i++) bus.Color[i] = (byte)(i * 3);
            vic.Write(10, 0x90); vic.Write(11, 0xC8); vic.Write(12, 0xF0); vic.Write(13, 0xE0); vic.Write(14, 0x5A);
            ulong hv = 14695981039346656037, ha = hv;
            var buf = new float[4096];
            for (int f = 0; f < 20; f++)
            {
                vic.Write(15, (byte)(f * 37));
                vic.Write(0, (byte)(8 + f % 5));
                RunFrame(vic);
                foreach (uint p in vic.FrameBuffer) hv = (hv ^ p) * 1099511628211;
                int n = vic.ReadSamples(buf);
                for (int i = 0; i < n; i++) ha = (ha ^ (ulong)BitConverter.SingleToInt32Bits(buf[i])) * 1099511628211;
            }
            return (hv, ha);
        }
        var a = RunOnce();
        var b = RunOnce();
        Check(a == b, $"determinism: two runs give the same frames and samples ({a.Video:X16})");
    }

    static void Speed()
    {
        var (vic, bus) = Setup(VicModel.Pal6561);
        for (int i = 0; i < 0x4000; i++) bus.Mem[i] = (byte)(i * 13);
        vic.Write(10, 0x90); vic.Write(14, 0x0F);
        var buf = new float[4096];
        RunFrame(vic);
        var sw = Stopwatch.StartNew();
        const int frames = 300;
        for (int f = 0; f < frames; f++) { RunFrame(vic); vic.ReadSamples(buf); }
        double fps = frames / sw.Elapsed.TotalSeconds;
        Console.WriteLine($"speed: {fps:F0} PAL frames/s alone ({fps / 50:F0}x real time, {fps * 71 * 312 / 1e6:F1} M cycles/s)");
    }
}
