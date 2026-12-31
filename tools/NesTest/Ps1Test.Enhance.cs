using System.Diagnostics;
using NesCore.Systems;
using Ps1Core;

// ps1test: the picture enhancements (precise geometry, perspective-correct textures, subpixel rasterising; Ps1Core
// Psx.Enhance.cs). Every result here is worked by hand.
static partial class Ps1Test
{
    static uint Ctc2(int rt, int rd) => (uint)(0x12 << 26 | 6 << 21 | rt << 16 | rd << 11);
    static uint Mtc2(int rt, int rd) => (uint)(0x12 << 26 | 4 << 21 | rt << 16 | rd << 11);
    static uint Swc2(int rt, int off, int rs) => I(0x3A, rs, rt, off);
    const uint Rtpt = 0x4A080030; // RTPT, sf = 1

    /// <summary>Loads a 32-bit constant into <paramref name="r"/> (LUI + ORI).</summary>
    static void Li(List<uint> c, int r, uint v)
    {
        c.Add(Lui(r, (int)(v >> 16)));
        c.Add(Ori(r, r, (int)(v & 0xFFFF)));
    }

    /// <summary>A program for the CPU: the GTE projects three vertices at depth 2000 with H = 1000 (so X / 2, Y / 2), SWC2
    /// stores SXY0-2 to RAM, LW, register moves (ADDU / ADDIU / ORI into other registers) and SW copy them into a polygon
    /// packet elsewhere in RAM (<paramref name="change"/>: ADDIU 1 to each on the way instead, an arithmetic change), and LW / SW send the packet to GP0: a flat triangle at (10.5, 10.5),
    /// (30.5, 10.5), (10.5, 30.5) whose integer vertices are (10, 10), (30, 10), (10, 30).</summary>
    static uint[] PreciseProgram(bool change)
    {
        var c = new List<uint>();
        Li(c, 1, 0x40000000); c.Add(Mtc0(1, 12)); // COP2 on
        c.Add(Ori(1, 0, 0x1000));
        c.Add(Ctc2(1, 0)); c.Add(Ctc2(0, 1)); c.Add(Ctc2(1, 2)); c.Add(Ctc2(0, 3)); c.Add(Ctc2(1, 4)); // the identity rotation
        c.Add(Ctc2(0, 5)); c.Add(Ctc2(0, 6)); c.Add(Ctc2(0, 7)); c.Add(Ctc2(0, 24)); c.Add(Ctc2(0, 25)); // no translation or offset
        c.Add(Ori(1, 0, 1000)); c.Add(Ctc2(1, 26)); // H = 1000
        Li(c, 2, 21u << 16 | 21); Li(c, 3, 21u << 16 | 61); Li(c, 4, 61u << 16 | 21); c.Add(Ori(5, 0, 2000));
        c.Add(Mtc2(2, 0)); c.Add(Mtc2(5, 1)); c.Add(Mtc2(3, 2)); c.Add(Mtc2(5, 3)); c.Add(Mtc2(4, 4)); c.Add(Mtc2(5, 5));
        c.Add(Nop); c.Add(Nop);
        c.Add(Rtpt);
        c.Add(Nop); c.Add(Nop);
        Li(c, 10, 0x80001000); Li(c, 11, 0x80002000); Li(c, 14, 0x1F801810);
        c.Add(Swc2(12, 0, 10)); c.Add(Swc2(13, 4, 10)); c.Add(Swc2(14, 8, 10));
        c.Add(Lw(8, 0, 10)); c.Add(Lw(9, 4, 10)); c.Add(Lw(12, 8, 10)); c.Add(Nop);
        if (change) { c.Add(Addiu(15, 8, 1)); c.Add(Addiu(16, 9, 1)); c.Add(Addiu(17, 12, 1)); }
        else { c.Add(Addu(15, 0, 8)); c.Add(Addiu(16, 9, 0)); c.Add(Ori(17, 12, 0)); } // moves to other registers keep the tags
        c.Add(Sw(15, 4, 11)); c.Add(Sw(16, 8, 11)); c.Add(Sw(17, 12, 11));
        Li(c, 13, 0x200000FF); c.Add(Sw(13, 0, 11)); // a flat red triangle
        for (int i = 0; i < 4; i++) { c.Add(Lw(8, i * 4, 11)); c.Add(Nop); c.Add(Sw(8, 0, 14)); }
        c.Add(Loop);
        return [.. c];
    }

    static ushort Ev(Psx m, int x, int y) => m.Gpu.EnhancedWord(x, y);

    static int CountE(Psx m, int x0, int y0, int w, int h)
    {
        int n = 0;
        for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) if (Ev(m, x, y) != 0) n++;
        return n;
    }

    static void EnhanceChecks()
    {
        // precise geometry through SWC2, a RAM copy, register moves and SW to GP0, with subpixel rasterising: the edges move
        // half a pixel. The console's triangle (10,10) (30,10) (10,30) covers x >= 10, y >= 10, x + y < 40; the precise one
        // (10.5, 10.5) (30.5, 10.5) (10.5, 30.5) covers x >= 11, y >= 11, x + y < 41
        var code = PreciseProgram(false);
        var m = Machine(code);
        m.Gpu.WriteGp1(0);
        m.Gpu.WriteGp0(0xE3000000); m.Gpu.WriteGp0(0xE4000000 | 511u << 10 | 1023); m.Gpu.WriteGp0(0xE5000000);
        m.SetEnhancements(true, false, true);
        uint end = 0xBFC00000 + (uint)(code.Length - 1) * 4;
        bool ran = RunTo(m, end, 5000);
        bool real = Px(m, 10, 10) != 0 && Px(m, 29, 10) != 0 && Px(m, 20, 20) == 0 && Px(m, 19, 20) != 0;
        bool precise = Ev(m, 10, 10) == 0 && Ev(m, 11, 10) == 0 && Ev(m, 11, 11) != 0 && Ev(m, 20, 20) != 0 && Ev(m, 21, 20) == 0 && Ev(m, 30, 11) == 0 && Ev(m, 29, 11) != 0;
        Check(ran && real && precise,
            $"Enhance: a GTE vertex reaches the GPU through SWC2, a RAM copy and SW; its edges land half a pixel on (console (10,10) {Px(m, 10, 10):X4} (20,20) {Px(m, 20, 20):X4}; precise (10,10) {Ev(m, 10, 10):X4} (11,11) {Ev(m, 11, 11):X4} (20,20) {Ev(m, 20, 20):X4} (21,20) {Ev(m, 21, 20):X4})");
        // by hand: rows 10-29 of the console's have 20 .. 1 pixels (210); rows 11-29 of the precise one 19 .. 1 (190; the points
        // on its long edge, x + y = 41, are on a bottom-right edge and left out)
        Check(Count(m, 0, 0, 64, 64) == 210 && CountE(m, 0, 0, 64, 64) == 190, $"Enhance: pixel counts {Count(m, 0, 0, 64, 64)} (console, 210) and {CountE(m, 0, 0, 64, 64)} (precise, 190)");

        // without subpixel rasterising the precise vertices are snapped to the nearest pixel: (11, 11) (31, 11) (11, 31)
        m = Machine(code);
        m.Gpu.WriteGp1(0);
        m.Gpu.WriteGp0(0xE3000000); m.Gpu.WriteGp0(0xE4000000 | 511u << 10 | 1023); m.Gpu.WriteGp0(0xE5000000);
        m.SetEnhancements(true, false, false);
        RunTo(m, end, 5000);
        Check(Ev(m, 10, 11) == 0 && Ev(m, 11, 11) != 0 && Ev(m, 21, 20) != 0 && Ev(m, 22, 20) == 0 && Px(m, 10, 10) != 0,
            $"Enhance: without subpixel rasterising the precise vertices snap to the nearest pixel ((11,11) {Ev(m, 11, 11):X4}, (21,20) {Ev(m, 21, 20):X4}, (22,20) {Ev(m, 22, 20):X4})");

        // a value changed by arithmetic on the way (ADDIU 1: X + 1) loses its precise copy: the enhanced VRAM is the console's
        var changed = PreciseProgram(true);
        m = Machine(changed);
        m.Gpu.WriteGp1(0);
        m.Gpu.WriteGp0(0xE3000000); m.Gpu.WriteGp0(0xE4000000 | 511u << 10 | 1023); m.Gpu.WriteGp0(0xE5000000);
        m.SetEnhancements(true, true, true);
        RunTo(m, 0xBFC00000 + (uint)(changed.Length - 1) * 4, 5000);
        Check(Px(m, 11, 10) != 0 && Px(m, 10, 10) == 0 && EnhancedIsReal(m),
            "Enhance: a vertex changed by arithmetic falls back to the integer vertex (enhanced VRAM = console VRAM)");

        // with the enhancements off nothing is kept: no enhanced VRAM, no tables
        m = Machine(code);
        m.SetEnhancements(false, true, true);
        Check(m.Gpu.EnhancedVram == null && m.Pgxp == null, "Enhance: off means no enhanced VRAM and no tracking tables");

        PerspectiveChecks();
        TinyChecks();
        MixedChecks();
        LmChecks();
        EnhancedStates();
    }

    /// <summary>A sprite from one projected point: vertex 1 from RTPS at (10.5, 10.5), vertices 2 and 3 the game's integer
    /// corners (16, 10) and (10, 16) (the point's word plus 6). The corners move by the precise vertex's offset, (0.5, 0.5), so
    /// the triangle is (10.5, 10.5) (16.5, 10.5) (10.5, 16.5): rows 11-15, x from 11 to 26 - y, 15 pixels by hand, (15, 11)
    /// among them; unmoved corners would leave (15, 11) on the right edge, not drawn.</summary>
    static void MixedChecks()
    {
        var m = Machine(Loop, Nop);
        var g = m.Gpu;
        g.WriteGp1(0);
        g.WriteGp0(0xE3000000); g.WriteGp0(0xE4000000 | 511u << 10 | 1023); g.WriteGp0(0xE5000000);
        m.SetEnhancements(true, true, true);
        var gte = m.Cpu.Gte;
        gte.WriteControl(0, 0x1000); gte.WriteControl(1, 0); gte.WriteControl(2, 0x1000); gte.WriteControl(3, 0); gte.WriteControl(4, 0x1000);
        for (int r = 5; r <= 7; r++) gte.WriteControl(r, 0);
        gte.WriteControl(24, 0); gte.WriteControl(25, 0); gte.WriteControl(26, 1000);
        gte.WriteData(0, 21u | 21u << 16); gte.WriteData(1, 2000); // 1000 * 21 / 2000 = 10.5
        gte.Command(0x4A080001);
        g.WriteGp0(0x200000FF);
        m.Pgxp!.Incoming = m.Pgxp.SxyTag[2];
        g.WriteGp0(gte.ReadData(14));
        m.Pgxp.Incoming = 0;
        g.WriteGp0(16u | 10u << 16);
        g.WriteGp0(10u | 16u << 16);
        Check(Count(m, 0, 0, 32, 32) == 21 && CountE(m, 0, 0, 32, 32) == 15 && Ev(m, 15, 11) != 0 && Ev(m, 11, 15) != 0 && Ev(m, 10, 10) == 0,
            $"Enhance: a sprite's integer corners move with its precise point ({CountE(m, 0, 0, 32, 32)} pixels, 15 by hand; console {Count(m, 0, 0, 32, 32)}, 21 by hand; (15, 11) {Ev(m, 15, 11):X4})");
    }

    /// <summary>RTPS with lm set clamps a negative IR1 to 0, so SX is the screen centre and not the vertex's place: the precise
    /// copy must not be made (it would put the vertex 5 pixels left of the centre, inside the 8-pixel guard). Without lm the
    /// same vertex gets one.</summary>
    static void LmChecks()
    {
        var m = Machine(Loop, Nop);
        m.SetEnhancements(true, true, true);
        var gte = m.Cpu.Gte;
        gte.WriteControl(0, 0x1000); gte.WriteControl(1, 0); gte.WriteControl(2, 0x1000); gte.WriteControl(3, 0); gte.WriteControl(4, 0x1000);
        for (int r = 5; r <= 7; r++) gte.WriteControl(r, 0);
        gte.WriteControl(24, 160 << 16); gte.WriteControl(25, 120 << 16); gte.WriteControl(26, 1000);
        gte.WriteData(0, unchecked((uint)(ushort)-10) | 20u << 16); gte.WriteData(1, 2000);
        gte.Command(0x4A080401); // RTPS, sf = 1, lm = 1
        int withLm = m.Pgxp!.SxyTag[2];
        uint sxyLm = gte.ReadData(14);
        gte.Command(0x4A080001); // RTPS, sf = 1, lm = 0
        int without = m.Pgxp.SxyTag[2];
        Check(withLm == 0 && (short)sxyLm == 160 && without != 0 && Math.Abs(m.Pgxp.X[without] - 155) < 1e-9,
            $"Enhance: RTPS with lm (IR1 clamped to 0) makes no precise vertex (tag {withLm}, SX {(short)sxyLm}, 160 by hand); without lm X = {(without != 0 ? m.Pgxp.X[without] : double.NaN)}, 155 by hand");
    }

    /// <summary>A particle-sized triangle that would cover fewer pixels precise keeps its integer vertices: precise (10.5, 10.5)
    /// (12.5, 10.5) (10.5, 12.5) would cover only the point (11, 11); the console's (10, 10) (12, 10) (10, 12) covers (10, 10),
    /// (11, 10), (10, 11).</summary>
    static void TinyChecks()
    {
        var m = Machine(Loop, Nop);
        var g = m.Gpu;
        g.WriteGp1(0);
        g.WriteGp0(0xE3000000); g.WriteGp0(0xE4000000 | 511u << 10 | 1023); g.WriteGp0(0xE5000000);
        m.SetEnhancements(true, true, true);
        var gte = m.Cpu.Gte;
        gte.WriteControl(0, 0x1000); gte.WriteControl(1, 0); gte.WriteControl(2, 0x1000); gte.WriteControl(3, 0); gte.WriteControl(4, 0x1000);
        for (int r = 5; r <= 7; r++) gte.WriteControl(r, 0);
        gte.WriteControl(24, 0); gte.WriteControl(25, 0); gte.WriteControl(26, 1000);
        g.WriteGp0(0x200000FF);
        foreach (var (x, y) in new[] { (21, 21), (25, 21), (21, 25) })
        {
            gte.WriteData(0, (uint)x | (uint)y << 16); gte.WriteData(1, 2000);
            gte.Command(0x4A080001);
            m.Pgxp!.Incoming = m.Pgxp.SxyTag[2];
            g.WriteGp0(gte.ReadData(14));
        }
        m.Pgxp!.Incoming = 0;
        Check(Count(m, 0, 0, 32, 32) == 3 && CountE(m, 0, 0, 32, 32) == 3 && Ev(m, 10, 10) != 0,
            $"Enhance: a particle-sized triangle keeps its integer vertices ({CountE(m, 0, 0, 32, 32)} pixels, 3 by hand)");
    }

    /// <summary>States with the enhancements: the same state either way (states made with them on load with them off and the
    /// reverse); the enhanced VRAM comes back from beside a state just saved (run-ahead, rewind), else from the real VRAM.</summary>
    static void EnhancedStates()
    {
        var bios = Ps1Bios.FromImage(CountingRom());
        var on = new Playstation { BiosFor = _ => bios, PreciseGeometry = true, PerspectiveCorrect = true, SubpixelRaster = true };
        on.LoadBiosOnly();
        var off = new Playstation { BiosFor = _ => bios };
        off.LoadBiosOnly();
        for (int i = 0; i < 30; i++) { on.RunFrame(); off.RunFrame(); }
        Check(on.StateHash() == off.StateHash(), "Enhance: the state is the same with the enhancements on as off (30 frames)");
        var fromOn = on.SaveState();
        var fromOff = off.SaveState();
        bool crossLoads = true;
        try { off.LoadState(fromOn); on.LoadState(fromOff); }
        catch (InvalidDataException) { crossLoads = false; }
        Check(crossLoads && on.StateHash() == off.StateHash(), "Enhance: a state saved with the enhancements on loads with them off, and the reverse");

        // a mark in the enhanced VRAM only: kept beside a state saved here, so a load of it brings the mark back
        var ev = on.Machine.Gpu.EnhancedVram!;
        ev[1000] = 0x123456;
        var raw = new MemoryStream();
        on.SaveStateRaw(raw);
        ev[1000] = 0;
        on.RunFrame();
        on.LoadStateRaw(raw.ToArray());
        bool back = ev[1000] == 0x123456;
        // a state from elsewhere (another machine, 45 frames in): the enhanced VRAM starts as the real one
        var other = new Playstation { BiosFor = _ => bios };
        other.LoadBiosOnly();
        for (int i = 0; i < 45; i++) other.RunFrame();
        var fromOther = other.SaveState();
        ev[1000] = 0x654321;
        on.LoadState(fromOther);
        Check(back && on.Machine.Gpu.EnhancedWord(1000, 0) == on.Machine.Gpu.Vram[1000] && on.StateHash() == other.StateHash(),
            $"Enhance: a state just saved brings its enhanced VRAM back ({back}); a state from elsewhere starts it from the real VRAM ({ev[1000]:X6})");

        // at 4x the kept copy is the 4x VRAM (a quarter of the copies: 128 MB in all), and a state from elsewhere makes the real VRAM
        // larger: each pixel a 4 x 4 block
        on.RenderScale = 4;
        var big = on.Machine.Gpu.EnhancedVram!;
        big[5000] = 0xABCDEF;
        raw = new MemoryStream();
        on.SaveStateRaw(raw);
        big[5000] = 0;
        on.RunFrame();
        on.LoadStateRaw(raw.ToArray());
        bool bigBack = big[5000] == 0xABCDEF && big.Length == 4096 * 2048;
        on.LoadState(fromOther);
        var gpu = on.Machine.Gpu;
        bool blocks = true;
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) blocks &= gpu.EnhancedWord(x, y) == gpu.Vram[(y / 4) * Gpu.VramWidth + x / 4];
        Check(gpu.Scale == 4 && bigBack && blocks, $"Enhance: 4x: a state just saved brings its 4x VRAM back ({bigBack}); one from elsewhere is the real VRAM in 4 x 4 blocks ({blocks})");
    }

    /// <summary>A raw-textured triangle A (0,0) depth 1000 u 0, B (100,0) depth 4000 u 200, C (0,100) depth 1000 u 0, from
    /// the GTE (H = 1000), on a 15-bit texture whose texel u is u + 1. Worked by hand: at (50, 0) the screen fraction along AB
    /// is s = 0.5, so perspective-correct u = 200 * (s / 4000) / ((1 - s) / 1000 + s / 4000) = 200 * 0.2 = 40 (texel 41), affine
    /// u = 100 (texel 101). At (25, 25) the screen weights are A 0.5, B 0.25, C 0.25: u = 200 * (0.25 / 4000) /
    /// (0.5 / 1000 + 0.25 / 4000 + 0.25 / 1000) = 15.38, so 15 (texel 16); affine 50 (texel 51).</summary>
    static void PerspectiveChecks()
    {
        foreach (bool persp in new[] { true, false })
        {
            var m = Machine(Loop, Nop);
            var g = m.Gpu;
            g.WriteGp1(0);
            g.WriteGp0(0xE3000000); g.WriteGp0(0xE4000000 | 511u << 10 | 1023); g.WriteGp0(0xE5000000);
            m.SetEnhancements(true, persp, true);
            // the texture: one row at (512, 0), texel u = u + 1
            g.WriteGp0(0xA0000000); g.WriteGp0(512); g.WriteGp0(1u << 16 | 256);
            for (uint i = 0; i < 128; i++) g.WriteGp0((2 * i + 1) | (2 * i + 2) << 16);
            // the GTE: identity rotation, H = 1000, the three vertices projected one by one (RTPS)
            var gte = m.Cpu.Gte;
            gte.WriteControl(0, 0x1000); gte.WriteControl(1, 0); gte.WriteControl(2, 0x1000); gte.WriteControl(3, 0); gte.WriteControl(4, 0x1000);
            for (int r = 5; r <= 7; r++) gte.WriteControl(r, 0);
            gte.WriteControl(24, 0); gte.WriteControl(25, 0); gte.WriteControl(26, 1000);
            var words = new uint[3];
            var tags = new int[3];
            (int X, int Y, int Z)[] verts = [(0, 0, 1000), (400, 0, 4000), (0, 100, 1000)];
            for (int i = 0; i < 3; i++)
            {
                gte.WriteData(0, (uint)(ushort)verts[i].X | (uint)verts[i].Y << 16); gte.WriteData(1, (uint)verts[i].Z);
                gte.Command(0x4A080001);
                words[i] = gte.ReadData(14);
                tags[i] = m.Pgxp!.SxyTag[2];
            }
            uint page = 8 | 2u << 7; // x 512, 15-bit
            uint[] uv = [0, 200 | page << 16, 0];
            g.WriteGp0(0x25000000);
            for (int i = 0; i < 3; i++)
            {
                m.Pgxp!.Incoming = tags[i];
                g.WriteGp0(words[i]);
                m.Pgxp.Incoming = 0;
                g.WriteGp0(uv[i]);
            }
            int e50 = Ev(m, 50, 0) & 0x7FFF, e25 = Ev(m, 25, 25) & 0x7FFF, r50 = Px(m, 50, 0) & 0x7FFF, r25 = Px(m, 25, 25) & 0x7FFF;
            bool projected = words[1] == 100 && words[2] == 100u << 16;
            if (persp)
                Check(projected && e50 == 41 && e25 == 16 && r50 == 101 && r25 == 51,
                    $"Enhance: perspective-correct texture coordinates (texel at (50,0) {e50}, 41 by hand; (25,25) {e25}, 16 by hand; the console's affine {r50} and {r25}, 101 and 51)");
            else
                Check(e50 == 101 && e25 == 51, $"Enhance: without perspective correction the texture stays affine ({e50} {e25}, 101 and 51 by hand)");
        }
    }

    static bool _enhance, _determinism;
    static int _scale = 4;

    /// <summary>Every enhancement on (--enhance, --determinism), at the internal resolution of --scale (4 unless given).</summary>
    static PictureOptions Everything => new()
    {
        PreciseGeometry = true, PerspectiveCorrect = true, SubpixelRaster = true, Scale = _scale, TrueColour = true, Widescreen = true,
        TextureFilter = true, Sharp2D = false,
    };

    /// <summary>The CPU-visible state hash (RAM, the real VRAM, the CPU's registers, the clock) every 60 frames of a disc and the
    /// speed, with the enhancements off or on; the same inputs as the boot run.</summary>
    static (List<uint> Hashes, double Fps, long Precise) RunHashes(string path, int frames, bool fast, int press, bool enhance)
    {
        var (discs, names, first) = NesEmu.EmulatorHost.OpenDiscSet(path);
        var ps = new Playstation { BiosFor = r => Ps1BiosFile.Find(r, path), FastBoot = fast };
        if (enhance) ps.Picture = Everything;
        ps.LoadDiscs(discs, names, first);
        var hashes = new List<uint>();
        var sw = Stopwatch.StartNew();
        for (int f = 1; f <= frames; f++)
        {
            var input = new InputFrame();
            if (press > 0 && f >= press && (f - press) % 90 < 6)
            {
                if ((f - press) / 90 % 2 == 0) input[1] = 1;
                else input[0] = 1 << 4;
            }
            ps.ApplyInput(input);
            ps.RunFrame();
            if (f % 60 == 0) hashes.Add(ps.StateHash());
        }
        double fps = frames / sw.Elapsed.TotalSeconds;
        long precise = ps.Machine.Gpu.PrecisePolygons;
        ps.CloseDiscs();
        return (hashes, fps, precise);
    }

    /// <summary>A disc run with the enhancements off and on: the CPU-visible state must not change (only the picture may).</summary>
    static void Determinism(string path, int frames, bool fast, int press)
    {
        string title = Path.GetFileNameWithoutExtension(path);
        var off = RunHashes(path, frames, fast, press, false);
        var on = RunHashes(path, frames, fast, press, true);
        int differ = off.Hashes.Zip(on.Hashes).Count(p => p.First != p.Second);
        Check(off.Hashes.Count > 0 && differ == 0 && on.Hashes.Count == off.Hashes.Count,
            $"Enhance: {title}: the CPU-visible state is the same with the enhancements on ({off.Hashes.Count} hashes, {differ} differ); {off.Fps:F0} fps off, {on.Fps:F0} fps on, {on.Precise} polygons drawn from precise vertices");
    }
}
