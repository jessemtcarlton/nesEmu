using NesCore.Systems;
using SnesCore;

// snestest --part hires: high-resolution Mode 7 (SnesPpu.HiRes.cs) on a cartridge built here (no game bytes). BG1's plane is a
// texture whose texel (px, py) has colour index (px & 15) | (py & 15) << 4 and colour k is the 15-bit value k, so every output
// pixel says which texel it shows. Hand-worked samples: at 2x with A = D = 2.0 the output pixel (X, Y) shows texel (X, Y + 2);
// at 3x with A = 1.5 texel X / 2 across (pixel 1's three sub-pixels show texels 1, 2, 2); flipped across, texel 510 - X. Each
// sub-pixel (0, 0) is the console's own pixel; colour math reaches every sub-pixel; a mosaic BG1, a pseudo hi-res frame and the
// switch off give no new texels or no picture. Smooth perspective: D changes every line by HDMA, and the sub-line between lines
// v and v + 1 shows texel row (Y0(v) + Y0(v + 1)) / 512 instead of (2 Y0(v) + D(v)) / 512. With the switches on, the console's
// picture and its state hash are those of the switches off, frame by frame, and across a state saved with them on.
static partial class SnesTest
{
    static int RunHiResChecks()
    {
        int failed = 0;
        void Check(string name, bool ok, string detail)
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {name}{(ok ? "" : "  " + detail)}");
            if (!ok) failed++;
        }
        byte[] rom = Mode7Cart();

        // A = D = 2.0 at 2x: two texels per console pixel, both shown
        var s = Mode7Snes(rom, 0x200, 0, 0, 0x200, scale: 2);
        var hi = ((IHiResPictureCore)s).HiResFrame;
        Check("2x: the picture is 512 x 448", hi != null && s.HiResWidth == 512 && s.HiResHeight == 448 && s.HiResScale == 2, $"{s.HiResWidth} x {s.HiResHeight}");
        if (hi != null)
        {
            int bad = CountBad(512, 448, (x, y) => TexelIndex(hi[y * 512 + x]) != ((x & 15) | ((y + 2) & 15) << 4), out string first);
            Check("2x, A = D = 2.0: output pixel (X, Y) shows texel (X, Y + 2)", bad == 0, $"{bad} pixels differ, first {first}");
            Check("2x: sub-pixel (0, 0) of every pixel is the console's pixel", SubZeroIsConsole(s, hi, 2, out string d0), d0);
        }

        // A = 1.5 at 3x: texel floor(1.5 (x + i/3)) = X / 2
        s = Mode7Snes(rom, 0x180, 0, 0, 0x100, scale: 3);
        hi = s.HiResFrame;
        if (hi == null) Check("3x: a picture", false, "none");
        else
        {
            int w = s.HiResWidth;
            Check("3x, A = 1.5: pixel 1's sub-pixels show texels 1, 2, 2",
                (TexelIndex(hi[3 * w + 3]) & 15) == 1 && (TexelIndex(hi[3 * w + 4]) & 15) == 2 && (TexelIndex(hi[3 * w + 5]) & 15) == 2,
                $"{TexelIndex(hi[3 * w + 3]) & 15}, {TexelIndex(hi[3 * w + 4]) & 15}, {TexelIndex(hi[3 * w + 5]) & 15}");
            int bad = CountBad(w, s.HiResHeight, (x, y) => (TexelIndex(hi[y * w + x]) & 15) != ((x >> 1) & 15), out string first);
            Check("3x, A = 1.5: output column X shows texel column X / 2", bad == 0, $"{bad} pixels differ, first {first}");
            Check("3x: sub-pixel (0, 0) of every pixel is the console's pixel", SubZeroIsConsole(s, hi, 3, out string d0), d0);
        }

        // flipped across (M7SEL bit 0) at 2x: texel 510 - X
        s = Mode7Snes(rom, 0x200, 0, 0, 0x200, scale: 2, sel: 0x01);
        hi = s.HiResFrame;
        if (hi == null) Check("2x flipped: a picture", false, "none");
        else
        {
            int bad = CountBad(512, 448, (x, y) => (TexelIndex(hi[y * 512 + x]) & 15) != ((510 - x) & 15), out string first);
            Check("2x, flipped across: output column X shows texel 510 - X", bad == 0, $"{bad} pixels differ, first {first}");
        }

        // colour math: BG1 plus a fixed blue of 10 reaches every sub-pixel (the texel colours have no blue)
        s = Mode7Snes(rom, 0x200, 0, 0, 0x200, scale: 4, cgadsub: 0x01, coldata: 0x80 | 10);
        hi = s.HiResFrame;
        if (hi == null) Check("4x with colour math: a picture", false, "none");
        else
        {
            int w = s.HiResWidth;
            // texel index 0 is transparent: the backdrop, which takes no part in the math (CGADSUB has BG1 only)
            int bad = CountBad(w, s.HiResHeight, (x, y) =>
            {
                int want = ((x >> 1) & 15) | (((y >> 1) + 2) & 15) << 4;
                uint px = hi[y * w + x];
                return want == 0 ? px != 0xFF000000u : (px & 0xFF) >> 3 != 10 || TexelIndex(px) != want;
            }, out string first);
            Check("4x, colour math: every sub-pixel is its texel plus the fixed colour (the backdrop without)", bad == 0, $"{bad} pixels differ, first {first}");
        }

        // a mosaic BG1 shows each block's first pixel: the console's pixels repeated
        s = Mode7Snes(rom, 0x200, 0, 0, 0x200, scale: 2, mosaic: 0x31);
        hi = s.HiResFrame;
        Check("2x with a mosaic BG1: the console's pixels repeated", hi != null && IsRepeat(s, hi, 2, out _), hi == null ? "no picture" : "a sub-pixel differs");

        // pseudo hi-res (SETINI bit 3): no picture (the hosts show the console's 512-dot one)
        s = Mode7Snes(rom, 0x200, 0, 0, 0x200, scale: 2, setini: 0x08);
        Check("a pseudo hi-res frame has no high-resolution picture", s.HiResFrame == null && s.FrameWidth == 512, $"width {s.FrameWidth}");
        s = Mode7Snes(rom, 0x200, 0, 0, 0x200, scale: 0);
        Check("the switch off: no picture", s.HiResFrame == null, "a picture");

        SmoothChecks(rom, Check);
        DeterminismChecks(rom, Check);
        Console.WriteLine($"  high-resolution Mode 7: {failed} failed");
        return failed;
    }

    /// <summary>D changes every line by HDMA (D(k) = 100h + 3k for the table's line k): plain sub-lines use the line's own D,
    /// smooth ones the next line's start.</summary>
    static void SmoothChecks(byte[] rom, Action<string, bool, string> check)
    {
        var plain = Mode7Snes(rom, 0x100, 0, 0, 0x100, scale: 2, hdma: true);
        var smooth = Mode7Snes(rom, 0x100, 0, 0, 0x100, scale: 2, hdma: true, smooth: true);
        if (plain.HiResFrame is not { } hp || smooth.HiResFrame is not { } hs) { check("smooth perspective: pictures", false, "none"); return; }
        static int D(int k) => 0x100 + 3 * k;
        // which table line a screen line shows: the offset that makes every console row's texel row right
        int offset = int.MinValue;
        for (int off = -3; off <= 3 && offset == int.MinValue; off++)
        {
            bool all = true;
            for (int v = 10; v <= 200 && all; v++) all = (TexelIndex(plain.FrameBuffer[(v - 1) * 256]) >> 4) == ((D(v + off) * v & ~63) >> 8 & 15);
            if (all) offset = off;
        }
        check("smooth perspective: the HDMA table's D shows in the console's rows", offset != int.MinValue, "no line offset fits");
        if (offset == int.MinValue) return;
        int badPlain = 0, badSmooth = 0, differ = 0;
        for (int v = 10; v <= 200; v++)
        {
            int y0 = D(v + offset) * v & ~63, y1 = D(v + 1 + offset) * (v + 1) & ~63;
            int wantPlain = ((2 * y0 + D(v + offset)) >> 9) & 15, wantSmooth = ((y0 + y1) >> 9) & 15;
            int row = (v - 1) * 2 + 1;
            if ((TexelIndex(hp[row * 512]) >> 4) != wantPlain) badPlain++;
            if ((TexelIndex(hs[row * 512]) >> 4) != wantSmooth) badSmooth++;
            if (wantPlain != wantSmooth) differ++;
        }
        check($"plain: the sub-line under line v shows texel row (2 Y0(v) + D(v)) / 512 ({differ} of 191 lines differ from smooth)", badPlain == 0 && differ > 20,
            $"{badPlain} lines differ");
        check("smooth: the sub-line between lines v and v + 1 shows texel row (Y0(v) + Y0(v + 1)) / 512", badSmooth == 0, $"{badSmooth} lines differ");
        check("smooth: sub-pixel (0, 0) of every pixel is the console's pixel", SubZeroIsConsole(smooth, hs, 2, out string d0), d0);
    }

    /// <summary>The switches change the picture only: the console's picture and the state hash match a console with them off,
    /// every frame, and a state saved with them on runs on the same in a console with them off.</summary>
    static void DeterminismChecks(byte[] rom, Action<string, bool, string> check)
    {
        var off = Mode7Snes(rom, 0x180, 0x40, -0x40, 0x180, scale: 0, hdma: true);
        var on = Mode7Snes(rom, 0x180, 0x40, -0x40, 0x180, scale: 4, hdma: true, smooth: true);
        int bad = 0;
        for (int f = 0; f < 60; f++)
        {
            // move the view every frame
            off.PokeBus(0x1D, (byte)f); on.PokeBus(0x1D, (byte)f);
            off.RunFrame(); on.RunFrame();
            if (off.StateHash() != on.StateHash() || !off.FrameBuffer.AsSpan().SequenceEqual(on.FrameBuffer)) bad++;
        }
        check("4x smooth, 60 frames: the console's picture and state hash are those of the switches off", bad == 0 && on.HiResFrame != null, $"{bad} frames differ");
        var back = new Snes();
        back.Apu.DiscardOutput = true;
        back.Load(rom);
        back.LoadState(on.SaveState());
        bad = 0;
        for (int f = 0; f < 30; f++)
        {
            on.RunFrame(); back.RunFrame();
            if (back.StateHash() != on.StateHash() || !back.FrameBuffer.AsSpan().SequenceEqual(on.FrameBuffer)) bad++;
        }
        check("a state saved with 4x on runs on the same with the switches off", bad == 0, $"{bad} frames differ");
    }

    /// <summary>A console running the cartridge with the Mode 7 registers the NMI handler copies from work RAM 0010h-0025h.</summary>
    static Snes Mode7Snes(byte[] rom, int a, int b, int c, int d, int scale, int sel = 0, bool hdma = false, bool smooth = false, int mosaic = 0,
        int setini = 0, int cgadsub = 0, int coldata = 0)
    {
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(rom);
        s.RunFrame();
        void Word(int at, int v) { s.PokeBus(at, (byte)(v & 0xFF)); s.PokeBus(at + 1, (byte)(v >> 8 & 0xFF)); }
        s.PokeBus(0x10, (byte)sel);
        Word(0x11, a); Word(0x13, b); Word(0x15, c); Word(0x17, d);
        Word(0x19, 0); Word(0x1B, 0); Word(0x1D, 0); Word(0x1F, 0);
        s.PokeBus(0x21, (byte)(hdma ? 0x02 : 0));
        s.PokeBus(0x22, (byte)mosaic);
        s.PokeBus(0x23, (byte)setini);
        s.PokeBus(0x24, (byte)cgadsub);
        s.PokeBus(0x25, (byte)coldata);
        ((IEnhancedCore)s).Enhancements = new Enhancements(false, 0, false, scale, smooth);
        for (int f = 0; f < 3; f++) s.RunFrame();
        return s;
    }

    /// <summary>The colour index of a pixel drawn from colour k = k at full brightness.</summary>
    static int TexelIndex(uint argb) => (int)((argb >> 16 & 0xFF) >> 3 | ((argb >> 8 & 0xFF) >> 3) << 5);

    static int CountBad(int w, int h, Func<int, int, bool> wrong, out string first)
    {
        int bad = 0;
        first = "";
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (wrong(x, y)) { if (bad++ == 0) first = $"({x}, {y})"; }
        return bad;
    }

    static bool SubZeroIsConsole(Snes s, uint[] hi, int scale, out string detail)
    {
        int w = 256 * scale, bad = 0;
        detail = "";
        for (int y = 0; y < s.FrameHeight; y++)
            for (int x = 0; x < 256; x++)
                if (hi[y * scale * w + x * scale] != s.FrameBuffer[y * 256 + x]) { if (bad++ == 0) detail = $"first at ({x}, {y})"; }
        detail = $"{bad} pixels differ, {detail}";
        return bad == 0;
    }

    static bool IsRepeat(Snes s, uint[] hi, int scale, out int bad)
    {
        int w = 256 * scale;
        bad = 0;
        for (int y = 0; y < s.FrameHeight * scale; y++)
            for (int x = 0; x < w; x++)
                if (hi[y * w + x] != s.FrameBuffer[y / scale * 256 + x / scale]) bad++;
        return bad == 0;
    }

    /// <summary>A 64 KB LoROM cartridge: bank 1 holds the whole Mode 7 VRAM (DMA'd in at start: the 128 x 128 map's tiles 0-3
    /// by texel parity, tile t's pixel (r, c) = ((t &amp; 1) 8 + c) | ((t &gt;&gt; 1 &amp; 1) 8 + r) &lt;&lt; 4), CGRAM colour k
    /// = k from $F000, an HDMA table for M7D at $E000 (D = 100h + 3k on line k); mode 7, TM = BG1, NMI on. The NMI handler
    /// copies work RAM 0010h-0025h into M7SEL, M7A-D, M7X, M7Y, M7HOFS, M7VOFS, HDMAEN, MOSAIC, SETINI, CGADSUB and COLDATA.</summary>
    static byte[] Mode7Cart()
    {
        var rom = new byte[0x10000];
        byte[] reset =
        [
            0x78, 0x18, 0xFB, 0xE2, 0x30,       // SEI; CLC; XCE; SEP #$30
            0xA9, 0x80, 0x8D, 0x00, 0x21,       // INIDISP: forced blank
            0xA9, 0x80, 0x8D, 0x15, 0x21,       // VMAIN: step after the high byte
            0x9C, 0x16, 0x21, 0x9C, 0x17, 0x21, // VMADD 0
            0xA9, 0x01, 0x8D, 0x00, 0x43,       // DMAP0: two registers
            0xA9, 0x18, 0x8D, 0x01, 0x43,       // BBAD0: $2118
            0x9C, 0x02, 0x43,                   // A1T0: $01:8000
            0xA9, 0x80, 0x8D, 0x03, 0x43,
            0xA9, 0x01, 0x8D, 0x04, 0x43,
            0x9C, 0x05, 0x43,                   // DAS0: 8000h bytes
            0xA9, 0x80, 0x8D, 0x06, 0x43,
            0xA9, 0x01, 0x8D, 0x0B, 0x42,       // MDMAEN: channel 0
            0x9C, 0x21, 0x21,                   // CGADD 0
            0x9C, 0x00, 0x43,                   // DMAP0: one register
            0xA9, 0x22, 0x8D, 0x01, 0x43,       // BBAD0: $2122
            0x9C, 0x02, 0x43,                   // A1T0: $00:F000
            0xA9, 0xF0, 0x8D, 0x03, 0x43,
            0x9C, 0x04, 0x43,
            0x9C, 0x05, 0x43,                   // DAS0: 200h bytes
            0xA9, 0x02, 0x8D, 0x06, 0x43,
            0xA9, 0x01, 0x8D, 0x0B, 0x42,       // MDMAEN
            0xA9, 0x07, 0x8D, 0x05, 0x21,       // BGMODE 7
            0xA9, 0x01, 0x8D, 0x2C, 0x21,       // TM: BG1
            0xA9, 0x02, 0x8D, 0x10, 0x43,       // DMAP1: HDMA, one register written twice
            0xA9, 0x1E, 0x8D, 0x11, 0x43,       // BBAD1: M7D
            0x9C, 0x12, 0x43,                   // A1T1: $00:E000
            0xA9, 0xE0, 0x8D, 0x13, 0x43,
            0x9C, 0x14, 0x43,
            0xA9, 0x0F, 0x8D, 0x00, 0x21,       // INIDISP: full brightness
            0xA9, 0x80, 0x8D, 0x00, 0x42,       // NMITIMEN: NMI
            0xCB, 0x80, 0xFD,                   // WAI; BRA back
        ];
        reset.CopyTo(rom, 0);
        var nmi = new List<byte>();
        void Copy(int from, int reg) => nmi.AddRange([0xAD, (byte)from, 0x00, 0x8D, (byte)reg, (byte)(reg >> 8)]); // LDA $00xx; STA reg
        Copy(0x10, 0x211A);
        for (int i = 0; i < 6; i++) { Copy(0x11 + i * 2, 0x211B + i); Copy(0x12 + i * 2, 0x211B + i); } // M7A-D, M7X, M7Y: low, high
        Copy(0x1D, 0x210D); Copy(0x1E, 0x210D);
        Copy(0x1F, 0x210E); Copy(0x20, 0x210E);
        Copy(0x21, 0x420C);
        Copy(0x22, 0x2106);
        Copy(0x23, 0x2133);
        Copy(0x24, 0x2131);
        Copy(0x25, 0x2132);
        nmi.AddRange([0xAD, 0x10, 0x42, 0x40]); // LDA $4210; RTI
        nmi.CopyTo(rom, 0x1000);
        // HDMA table: two entries of 112 lines, each line's D
        int t = 0x6000, k = 0;
        for (int e = 0; e < 2; e++)
        {
            rom[t++] = 0x80 | 112;
            for (int i = 0; i < 112; i++, k++) { int dv = 0x100 + 3 * k; rom[t++] = (byte)dv; rom[t++] = (byte)(dv >> 8); }
        }
        rom[t] = 0;
        for (int c = 0; c < 256; c++) { rom[0x7000 + c * 2] = (byte)c; rom[0x7000 + c * 2 + 1] = 0; }
        // VRAM: word w's low byte is the map, high byte the tile data
        for (int w = 0; w < 0x4000; w++)
        {
            int tx = w & 127, ty = w >> 7;
            rom[0x8000 + w * 2] = (byte)((ty & 1) << 1 | (tx & 1));
            int tile = w >> 6, r = w >> 3 & 7, col = w & 7;
            rom[0x8000 + w * 2 + 1] = (byte)((((tile & 1) * 8 + col) & 15) | ((((tile >> 1) & 1) * 8 + r) & 15) << 4);
        }
        System.Text.Encoding.ASCII.GetBytes("MODE 7 HIRES TEST    ").CopyTo(rom, 0x7FC0);
        rom[0x7FD5] = 0x20;  // LoROM, slow
        rom[0x7FD7] = 0x06;  // 64 KB
        rom[0x7FD9] = 0x01;
        rom[0x7FDE] = 0xFF; rom[0x7FDF] = 0xFF;
        rom[0x7FEA] = 0x00; rom[0x7FEB] = 0x90; // native NMI 9000
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80; // reset 8000
        return rom;
    }
}
