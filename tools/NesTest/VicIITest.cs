using CommodoreCore;
using Mos6502Core;
using NesCore;

/// <summary>
///   NesTest viciitest
/// The Commodore 64's VIC-II (CommodoreCore.VicII) against the behaviour Christian Bauer's VIC-II article documents: frame
/// lengths of the three chips, Bad Line timing (BA, AEC, the CPU cycles a real 6510 loses), raster and light pen interrupts,
/// register read-back, the text / bitmap / multicolour / ECM / invalid modes drawn from a known screen, XSCROLL, sprites
/// (position, expansion, multicolour, priority, collisions, their DMA cycles), the border flip-flops with the RSEL and CSEL
/// tricks, DiscardOutput leaving the emulation unchanged, save states, and the speed of Tick.
/// </summary>
static class VicIITest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        if (!ok) _fail++;
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
    }

    /// <summary>16 KB of RAM and 1 KB of colour RAM, as the VIC sees them.</summary>
    sealed class Ram : IVicIIBus
    {
        public readonly byte[] Mem = new byte[0x4000];
        public readonly byte[] Color = new byte[0x400];
        public byte VicRead(int address) => Mem[address & 0x3FFF];
        public byte ColorRead(int address) => Color[address & 0x3FF];
    }

    public static int Run(string[] args)
    {
        _ = args;
        FrameLengths();
        BadLines();
        CpuStall();
        RasterIrq();
        Registers();
        TextMode();
        OtherModes();
        XScroll();
        Sprites();
        Collisions();
        SpriteDma();
        Borders();
        LightPen();
        Discard();
        States();
        Speed();
        Console.WriteLine(_fail == 0 ? "viciitest: all ok" : $"viciitest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    static (VicII vic, Ram ram) Make(VicIIModel model = VicIIModel.Pal6569, VicIIBorder border = VicIIBorder.Cropped)
    {
        var ram = new Ram();
        var vic = new VicII(model) { Bus = ram, Border = border };
        return (vic, ram);
    }

    /// <summary>Ticks until the cycle last ticked is (<paramref name="line"/>, <paramref name="cycle"/>).</summary>
    static void RunTo(VicII vic, int line, int cycle)
    {
        for (int guard = 0; guard < 400000; guard++)
        {
            vic.Tick();
            if (vic.Line == line && vic.Cycle == cycle) return;
        }
        throw new InvalidOperationException($"never reached line {line} cycle {cycle}");
    }

    /// <summary>Runs until a whole picture has been drawn with the current registers.</summary>
    static void RunFrame(VicII vic)
    {
        vic.FrameReady = false;
        while (!vic.FrameReady) vic.Tick();
        vic.FrameReady = false;
        while (!vic.FrameReady) vic.Tick();
    }

    static uint Px(VicII vic, int x, int y) => vic.FrameBuffer[y * vic.FrameWidth + x];
    static uint Pal(int c) => VicII.Palette[c & 15];

    // the usual set-up: screen at 0400h, characters / bitmap at 2000h, 25 rows, 40 columns, YSCROLL 3
    static void Standard(VicII vic)
    {
        vic.Write(0x11, 0x1B);
        vic.Write(0x16, 0x08);
        vic.Write(0x18, 0x18);
        vic.Write(0x20, 14);
        vic.Write(0x21, 6);
    }

    static void FrameLengths()
    {
        Console.WriteLine("frame lengths:");
        foreach (var (model, expect) in new[] { (VicIIModel.Pal6569, 63 * 312), (VicIIModel.Ntsc6567R8, 65 * 263), (VicIIModel.Ntsc6567R56A, 64 * 262) })
        {
            var (vic, _) = Make(model);
            while (!vic.FrameReady) vic.Tick();
            vic.FrameReady = false;
            int n = 0;
            while (!vic.FrameReady) { vic.Tick(); n++; }
            int maxCycle = 0;
            for (int i = 0; i < expect; i++) { vic.Tick(); maxCycle = Math.Max(maxCycle, vic.Cycle); }
            Check(n == expect && maxCycle == vic.CyclesPerLine, $"{model}: {n} cycles per frame (expected {expect}), {maxCycle} cycles per line");
        }
        var (v, _) = Make(VicIIModel.Pal6569, VicIIBorder.Full);
        Check(v.FrameWidth == 404 && v.FrameHeight == 284, $"PAL full picture {v.FrameWidth}x{v.FrameHeight}");
        v.Border = VicIIBorder.Normal;
        Check(v.FrameWidth == 384 && v.FrameHeight == 272 && v.FrameBuffer.Length == 384 * 272, $"PAL normal picture {v.FrameWidth}x{v.FrameHeight}");
        v.Border = VicIIBorder.Cropped;
        Check(v.FrameWidth == 320 && v.FrameHeight == 200, $"cropped picture {v.FrameWidth}x{v.FrameHeight}");
    }

    static void BadLines()
    {
        Console.WriteLine("bad lines:");
        var (vic, _) = Make();
        Standard(vic);
        RunFrame(vic);
        RunTo(vic, 0x32, vic.CyclesPerLine);
        int baLow = 0, aecLow = 0, firstBa = 0, lastBa = 0, firstAec = 0;
        for (int c = 1; c <= 63; c++)
        {
            vic.Tick();
            if (!vic.Ba) { baLow++; if (firstBa == 0) firstBa = c; lastBa = c; }
            if (!vic.Aec) { aecLow++; if (firstAec == 0) firstAec = c; }
        }
        Check(vic.Line == 0x33 && baLow == 43 && firstBa == 12 && lastBa == 54, $"line $33 (YSCROLL 3): BA low {baLow} cycles, {firstBa}-{lastBa} (expected 43, 12-54)");
        Check(aecLow == 40 && firstAec == 15, $"AEC low for the 40 c-accesses from cycle {firstAec} ({aecLow})");
        int quiet = 0;
        for (int c = 1; c <= 63; c++) { vic.Tick(); if (!vic.Ba) quiet++; }
        Check(quiet == 0, "line $34: no BA");

        // a whole frame: 25 Bad Lines with DEN set, none without
        int bad = CountBadLines(vic);
        Check(bad == 25, $"25 Bad Lines per frame ({bad})");
        vic.Write(0x11, 0x0B);
        RunFrame(vic);
        bad = CountBadLines(vic);
        Check(bad == 0, $"DEN clear: no Bad Lines ({bad})");
        // DEN only during line $30 is enough (Bauer 3.5)
        RunTo(vic, 0x30, 30);
        vic.Write(0x11, 0x1B);
        RunTo(vic, 0x30, 31);
        vic.Write(0x11, 0x0B);
        RunTo(vic, 0x31, 1);
        int after = 0;
        while (vic.Line != 0x100) { vic.Tick(); if (!vic.Ba && vic.Cycle == 30) after++; }
        Check(after == 25, $"DEN set for one cycle of line $30 enables the frame's Bad Lines ({after})");
    }

    static int CountBadLines(VicII vic)
    {
        RunTo(vic, 0, 1);
        int bad = 0;
        do { vic.Tick(); if (vic.Cycle == 30 && !vic.Ba) bad++; } while (!(vic.Line == vic.LinesPerFrame - 1 && vic.Cycle == vic.CyclesPerLine));
        return bad;
    }

    /// <summary>A real 6510 on the VIC: the machine ticks the VIC for the next cycle at the end of each bus cycle and sets
    /// RDY from BA, as the VicII remarks say.</summary>
    sealed class Machine : IMos6502Bus
    {
        public readonly VicII Vic;
        public readonly Mos6502 Cpu;
        public readonly byte[] Mem = new byte[0x10000];
        public readonly int[] StallsByLine = new int[312];
        public Machine(VicII vic)
        {
            Vic = vic;
            Cpu = new Mos6502(this);
            vic.Tick();
            Cpu.Rdy = vic.Ba;
        }
        public byte Read(ushort address)
        {
            if (!Cpu.Rdy) StallsByLine[Vic.Line]++;
            byte v = Mem[address];
            Vic.Tick();
            Cpu.Rdy = Vic.Ba;
            return v;
        }
        public void Write(ushort address, byte value)
        {
            Mem[address] = value;
            Vic.Tick();
            Cpu.Rdy = Vic.Ba;
        }
    }

    static void CpuStall()
    {
        Console.WriteLine("CPU on Bad Lines:");
        foreach (var (name, code, lo, hi) in new[]
        {
            ("NOPs", new byte[] { 0xEA, 0xEA, 0xEA, 0xEA, 0x4C, 0x00, 0x10 }, 43, 43),
            ("INC abs (two writes in a row)", new byte[] { 0xEE, 0x00, 0x20, 0xEE, 0x01, 0x20, 0xEA, 0x4C, 0x00, 0x10 }, 41, 43),
            ("JSR / RTS (two pushes)", new byte[] { 0x20, 0x10, 0x10, 0x4C, 0x00, 0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x60 }, 41, 43),
        })
        {
            var (vic, _) = Make();
            Standard(vic);
            var m = new Machine(vic);
            Array.Copy(code, 0, m.Mem, 0x1000, code.Length);
            m.Cpu.Jump(0x1000);
            m.Cpu.S = 0xFF;
            int min = 99, max = 0, lines = 0;
            for (int frame = 0; frame < 6; frame++)
            {
                vic.FrameReady = false;
                while (!vic.FrameReady) m.Cpu.Step();
                if (frame > 0)
                    for (int line = 0x33; line <= 0xF3; line += 8)
                    {
                        min = Math.Min(min, m.StallsByLine[line]); max = Math.Max(max, m.StallsByLine[line]); lines++;
                    }
                Array.Clear(m.StallsByLine);
            }
            Check(min >= lo && max <= hi && min >= 40, $"{name}: {min}-{max} cycles lost per Bad Line over {lines} lines (expected {lo}-{hi})");
        }
    }

    static void RasterIrq()
    {
        Console.WriteLine("raster interrupt:");
        var (vic, _) = Make();
        vic.Write(0x12, 0x80);
        vic.Write(0x1A, 0x01);
        RunTo(vic, 0x7F, 63);
        Check(!vic.Irq, "no IRQ before line $80");
        vic.Tick();
        Check(vic.Irq && vic.Line == 0x80 && vic.Cycle == 1, $"IRQ in cycle 1 of line $80 (line {vic.Line:X}, cycle {vic.Cycle})");
        Check(vic.Read(0x19) == 0xF1, $"$D019 = F1 ({vic.Peek(0x19):X2})");
        vic.Write(0x19, 0x01);
        Check(!vic.Irq && vic.Read(0x19) == 0x70, "writing 1 to bit 0 acknowledges ($D019 = 70)");
        for (int i = 0; i < 62; i++) vic.Tick();
        Check(vic.Read(0x19) == 0x70, "once per line: no second flag later in line $80");

        // line 0 compares one cycle late (Bauer 3.6.3)
        vic.Write(0x12, 0x00);
        vic.Write(0x11, 0x00);
        RunTo(vic, 0, 1);
        Check(!vic.Irq && vic.Raster == 311 && vic.Read(0x12) == 0x37 && (vic.Read(0x11) & 0x80) != 0,
              $"cycle 1 of line 0: RASTER still 311, no IRQ (raster {vic.Raster})");
        vic.Tick();
        Check(vic.Irq && vic.Raster == 0, "cycle 2 of line 0: RASTER 0 and the IRQ");
        vic.Write(0x19, 0xFF);

        // bit 8 of the compare line and the read-back of RASTER bit 8
        vic.Write(0x11, 0x80);
        vic.Write(0x12, 0x20);
        RunTo(vic, 0x120, 1);
        Check(vic.Irq && (vic.Read(0x11) & 0x80) != 0 && vic.Read(0x12) == 0x20, "line $120 via $D011 bit 7; RASTER bit 8 reads back");
        vic.Write(0x19, 0xFF);
        // writing the current line flags it at once
        RunTo(vic, 0x130, 10);
        vic.Write(0x11, 0x80);
        vic.Write(0x12, 0x30);
        Check(vic.Irq, "writing the current line to $D012 raises the IRQ at once");
        vic.Write(0x19, 0xFF);
        vic.Write(0x1A, 0x00);
        RunTo(vic, 0x131, 1);
        RunTo(vic, 0x130, 1);
        Check(!vic.Irq && (vic.Read(0x19) & 0x81) == 0x01, "disabled: flagged in $D019 bit 0, /IRQ stays high, bit 7 clear");
    }

    static void Registers()
    {
        Console.WriteLine("registers:");
        var (vic, _) = Make();
        for (int r = 0; r < 0x2F; r++) vic.Write(r, 0x00);
        bool ok = vic.Read(0x16) == 0xC0 && vic.Read(0x18) == 0x01 && vic.Read(0x19) == 0x70 && vic.Read(0x1A) == 0xF0;
        for (int r = 0x20; r < 0x2F; r++) ok &= vic.Read(r) == 0xF0;
        for (int r = 0x2F; r < 0x40; r++) ok &= vic.Read(r) == 0xFF;
        Check(ok, "unused bits read 1: $D016 C0, $D018 01, $D019 70, $D01A F0, colours F0, $D02F-$D03F FF");
        vic.Write(0x2F, 0x12);
        Check(vic.Read(0x2F) == 0xFF, "$D02F-$D03F ignore writes");
        for (int r = 0; r < 0x10; r++) vic.Write(r, (byte)(0x11 * r + 3));
        vic.Write(0x10, 0xA5);
        ok = true;
        for (int r = 0; r < 0x10; r++) ok &= vic.Read(r) == (byte)(0x11 * r + 3);
        Check(ok && vic.Read(0x10) == 0xA5, "sprite positions and $D010 read back");
        vic.Write(0x27, 0xF7);
        vic.Write(0x15, 0x5A); vic.Write(0x1B, 0x3C); vic.Write(0x1C, 0x81); vic.Write(0x1D, 0x42); vic.Write(0x17, 0x24);
        Check(vic.Read(0x27) == 0xF7 && vic.Read(0x15) == 0x5A && vic.Read(0x1B) == 0x3C && vic.Read(0x1C) == 0x81 && vic.Read(0x1D) == 0x42 && vic.Read(0x17) == 0x24,
              "colour and sprite registers read back");
        vic.Write(0x16, 0xFF); vic.Write(0x18, 0xFE);
        Check(vic.Read(0x16) == 0xFF && vic.Read(0x18) == 0xFF, "$D016 / $D018 keep their bits");
        vic.Write(0x1E, 0xFF); vic.Write(0x1F, 0xFF); vic.Write(0x13, 0x55);
        Check(vic.Read(0x1E) == 0 && vic.Read(0x1F) == 0 && vic.Read(0x13) == 0, "collision and light pen registers are read-only");
    }

    static void FillText(Ram ram)
    {
        for (int i = 0; i < 1000; i++)
        {
            ram.Mem[0x0400 + i] = (byte)(i * 7 % 256);
            ram.Color[i] = (byte)((i * 5 + 1) & 15);
        }
        for (int i = 0; i < 0x800; i++) ram.Mem[0x2000 + i] = (byte)(i * 37 + (i >> 3) * 11);
    }

    static void TextMode()
    {
        Console.WriteLine("text mode:");
        var (vic, ram) = Make();
        FillText(ram);
        Standard(vic);
        RunFrame(vic);
        int bad = CompareFrame(vic, (x, y) =>
        {
            int i = y / 8 * 40 + x / 8;
            int g = ram.Mem[0x2000 + ram.Mem[0x0400 + i] * 8 + (y & 7)];
            return ((g >> (7 - (x & 7))) & 1) != 0 ? ram.Color[i] : 6;
        });
        Check(bad == 0, $"320x200 standard text matches screen, characters and colour RAM ({bad} wrong pixels)");
        foreach (var model in new[] { VicIIModel.Ntsc6567R8, VicIIModel.Ntsc6567R56A })
        {
            var (nv, _) = Make(model);
            nv.Bus = ram;
            Standard(nv);
            RunFrame(nv);
            int nbad = 0;
            for (int i = 0; i < vic.FrameBuffer.Length; i++) if (nv.FrameBuffer[i] != vic.FrameBuffer[i]) nbad++;
            Check(nbad == 0, $"{model}: the same 320x200 picture ({nbad} different pixels)");
        }
        // full picture: the border colour around the window
        vic.Border = VicIIBorder.Full;
        RunFrame(vic);
        Check(Px(vic, 0, 0) == Pal(14) && Px(vic, 403, 283) == Pal(14) && Px(vic, 0x18 - 0x1E0 + 0x1F8, 0x33 - 16) != Pal(14)
              && Px(vic, 0x17 - 0x1E0 + 0x1F8, 0x33 - 16) == Pal(14) && Px(vic, 0x158 - 0x1E0 + 0x1F8, 0x40) == Pal(14)
              && Px(vic, 0x157 - 0x1E0 + 0x1F8, 0x40) != Pal(14) && Px(vic, 100, 0x32 - 16) == Pal(14) && Px(vic, 100, 0xFB - 16) == Pal(14)
              && Px(vic, 100, 0xFA - 16) != Pal(14), "full picture: the border is exactly outside X $18-$157, lines $33-$FA");
        // 38 columns / 24 rows
        vic.Write(0x16, 0x00);
        vic.Write(0x11, 0x13);
        RunFrame(vic);
        Check(Px(vic, 0x1E - 0x1E0 + 0x1F8, 0x40) == Pal(14) && Px(vic, 0x1F - 0x1E0 + 0x1F8, 0x40) != Pal(14)
              && Px(vic, 0x14E - 0x1E0 + 0x1F8, 0x40) != Pal(14) && Px(vic, 0x14F - 0x1E0 + 0x1F8, 0x40) == Pal(14)
              && Px(vic, 100, 0x36 - 16) == Pal(14) && Px(vic, 100, 0x37 - 16) != Pal(14) && Px(vic, 100, 0xF6 - 16) != Pal(14)
              && Px(vic, 100, 0xF7 - 16) == Pal(14), "38 columns / 24 rows: border to X $1F-$14E, lines $37-$F6");
    }

    static int CompareFrame(VicII vic, Func<int, int, int> expect)
    {
        int bad = 0;
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 320; x++)
                if (Px(vic, x, y) != Pal(expect(x, y)))
                {
                    if (bad < 3) Console.WriteLine($"         ({x},{y}) {Px(vic, x, y):X8} expected {Pal(expect(x, y)):X8}");
                    bad++;
                }
        return bad;
    }

    static void OtherModes()
    {
        Console.WriteLine("graphics modes:");
        var (vic, ram) = Make();
        FillText(ram);
        for (int i = 0; i < 0x2000; i++) ram.Mem[0x2000 + i] = (byte)(i * 13 + (i >> 5));
        Standard(vic);
        vic.Write(0x22, 2); vic.Write(0x23, 3); vic.Write(0x24, 4);

        vic.Write(0x16, 0x18); // multicolour text
        RunFrame(vic);
        int bad = CompareFrame(vic, (x, y) =>
        {
            int i = y / 8 * 40 + x / 8, col = ram.Color[i];
            int g = ram.Mem[0x2000 + ram.Mem[0x0400 + i] * 8 + (y & 7)];
            if ((col & 8) == 0) return ((g >> (7 - (x & 7))) & 1) != 0 ? col & 7 : 6;
            int pair = (g >> (6 - (x & 6))) & 3;
            return pair switch { 0 => 6, 1 => 2, 2 => 3, _ => col & 7 };
        });
        Check(bad == 0, $"multicolour text ({bad} wrong pixels)");

        vic.Write(0x16, 0x08); vic.Write(0x11, 0x5B); // ECM
        RunFrame(vic);
        bad = CompareFrame(vic, (x, y) =>
        {
            int i = y / 8 * 40 + x / 8, ch = ram.Mem[0x0400 + i];
            int g = ram.Mem[0x2000 + (ch & 0x3F) * 8 + (y & 7)];
            return ((g >> (7 - (x & 7))) & 1) != 0 ? ram.Color[i] : new[] { 6, 2, 3, 4 }[ch >> 6];
        });
        Check(bad == 0, $"extended background colour text ({bad} wrong pixels)");

        vic.Write(0x11, 0x3B); // bitmap
        RunFrame(vic);
        bad = CompareFrame(vic, (x, y) =>
        {
            int i = y / 8 * 40 + x / 8, c = ram.Mem[0x0400 + i];
            int g = ram.Mem[0x2000 + i * 8 + (y & 7)];
            return ((g >> (7 - (x & 7))) & 1) != 0 ? c >> 4 : c & 15;
        });
        Check(bad == 0, $"standard bitmap ({bad} wrong pixels)");

        vic.Write(0x16, 0x18); // multicolour bitmap
        RunFrame(vic);
        bad = CompareFrame(vic, (x, y) =>
        {
            int i = y / 8 * 40 + x / 8, c = ram.Mem[0x0400 + i];
            int pair = (ram.Mem[0x2000 + i * 8 + (y & 7)] >> (6 - (x & 6))) & 3;
            return pair switch { 0 => 6, 1 => c >> 4, 2 => c & 15, _ => ram.Color[i] };
        });
        Check(bad == 0, $"multicolour bitmap ({bad} wrong pixels)");

        foreach (var (d011, d016, name) in new[] { (0x5B, 0x18, "ECM+MCM"), (0x7B, 0x08, "ECM+BMM"), (0x7B, 0x18, "ECM+BMM+MCM") })
        {
            vic.Write(0x11, (byte)d011); vic.Write(0x16, (byte)d016);
            RunFrame(vic);
            bad = CompareFrame(vic, (_, _) => 0);
            Check(bad == 0, $"invalid mode {name}: black ({bad} wrong pixels)");
        }

        // idle state: the byte at 3FFFh, with the video matrix read as 0
        vic.Write(0x16, 0x08);
        vic.Write(0x11, 0x1B);
        ram.Mem[0x3FFF] = 0xA0;
        vic.Border = VicIIBorder.Full;
        vic.Write(0x11, 0x1F); // YSCROLL 7: lines $33-$36 are idle
        RunFrame(vic);
        uint a = Px(vic, 0x18 - 0x1E0 + 0x1F8, 0x34 - 16), b = Px(vic, 0x19 - 0x1E0 + 0x1F8, 0x34 - 16), c2 = Px(vic, 0x1A - 0x1E0 + 0x1F8, 0x34 - 16);
        Check(a == Pal(0) && b == Pal(6) && c2 == Pal(0), "idle state above the first Bad Line shows the byte at 3FFFh (1 = black)");
        ram.Mem[0x3FFF] = 0;
    }

    static void XScroll()
    {
        Console.WriteLine("scrolling:");
        var (vic, ram) = Make();
        FillText(ram);
        Standard(vic);
        for (int xs = 0; xs < 8; xs++)
        {
            vic.Write(0x16, (byte)(0x08 | xs));
            RunFrame(vic);
            int bad = CompareFrame(vic, (x, y) =>
            {
                int sx = x - xs;
                if (sx < 0) return 6;
                int i = y / 8 * 40 + sx / 8;
                int g = ram.Mem[0x2000 + ram.Mem[0x0400 + i] * 8 + (y & 7)];
                return ((g >> (7 - (sx & 7))) & 1) != 0 ? ram.Color[i] : 6;
            });
            Check(bad == 0, $"XSCROLL {xs}: graphics move right by {xs} ({bad} wrong pixels)");
        }
        vic.Write(0x16, 0x08);
        vic.Write(0x11, 0x1C); // YSCROLL 4: one line further down
        RunFrame(vic);
        int badY = CompareFrame(vic, (x, y) =>
        {
            int sy = y - 1;
            if (sy < 0) return 6; // idle state with 3FFFh = 0
            int i = sy / 8 * 40 + x / 8;
            int g = ram.Mem[0x2000 + ram.Mem[0x0400 + i] * 8 + (sy & 7)];
            return ((g >> (7 - (x & 7))) & 1) != 0 ? ram.Color[i] : 6;
        });
        Check(badY == 0, $"YSCROLL 4: graphics one line down ({badY} wrong pixels)");
    }

    static (VicII vic, Ram ram) SpriteSetup()
    {
        var (vic, ram) = Make(VicIIModel.Pal6569, VicIIBorder.Full);
        Standard(vic);
        Array.Fill(ram.Mem, (byte)0x20, 0x0400, 1000); // character 32
        // sprite pointers at 07F8h: sprite n uses block 0x80 + n (2000h + 64 n)
        for (int n = 0; n < 8; n++) ram.Mem[0x07F8 + n] = (byte)(0x80 + n);
        return (vic, ram);
    }

    static int Fx(int x) => x - 0x1E0 + 0x1F8; // sprite X to a column of the full PAL picture
    static int Fy(int line) => line - 16;

    static void Sprites()
    {
        Console.WriteLine("sprites:");
        var (vic, ram) = SpriteSetup();
        // sprite 0: a solid 24x21 block
        for (int i = 0; i < 63; i++) ram.Mem[0x2000 + i] = 0xFF;
        vic.Write(0x00, 100); vic.Write(0x01, 100); vic.Write(0x27, 1); vic.Write(0x15, 0x01);
        RunFrame(vic);
        bool ok = Px(vic, Fx(100), Fy(101)) == Pal(1) && Px(vic, Fx(123), Fy(121)) == Pal(1)
                  && Px(vic, Fx(99), Fy(110)) == Pal(6) && Px(vic, Fx(124), Fy(110)) == Pal(6)
                  && Px(vic, Fx(110), Fy(100)) == Pal(6) && Px(vic, Fx(110), Fy(122)) == Pal(6);
        Check(ok, "24x21 sprite at X 100, Y register 100: pixels X 100-123, lines 101-121");
        vic.Write(0x1D, 0x01); vic.Write(0x17, 0x01);
        RunFrame(vic);
        ok = Px(vic, Fx(147), Fy(142)) == Pal(1) && Px(vic, Fx(148), Fy(110)) == Pal(6) && Px(vic, Fx(110), Fy(143)) == Pal(6)
             && Px(vic, Fx(100), Fy(101)) == Pal(1);
        Check(ok, "X and Y expanded: 48x42");
        vic.Write(0x1D, 0); vic.Write(0x17, 0);
        // X beyond 255 via $D010, and sprite pattern bits
        for (int i = 0; i < 63; i++) ram.Mem[0x2000 + i] = (i % 3) == 0 ? (byte)0x81 : (byte)0;
        vic.Write(0x00, 0x10); vic.Write(0x10, 0x01);
        RunFrame(vic);
        ok = Px(vic, Fx(0x110), Fy(105)) == Pal(1) && Px(vic, Fx(0x111), Fy(105)) == Pal(6) && Px(vic, Fx(0x117), Fy(105)) == Pal(1);
        Check(ok, "X $110 via $D010: bits 7 and 0 of the first byte at X $110 and $117");
        vic.Write(0x10, 0);
        // multicolour
        for (int i = 0; i < 63; i++) ram.Mem[0x2000 + i] = 0x1B; // pairs 00 01 10 11
        vic.Write(0x00, 100); vic.Write(0x1C, 0x01); vic.Write(0x25, 9); vic.Write(0x26, 10);
        RunFrame(vic);
        ok = Px(vic, Fx(100), Fy(105)) == Pal(6) && Px(vic, Fx(101), Fy(105)) == Pal(6) && Px(vic, Fx(102), Fy(105)) == Pal(9)
             && Px(vic, Fx(104), Fy(105)) == Pal(1) && Px(vic, Fx(106), Fy(105)) == Pal(10) && Px(vic, Fx(107), Fy(105)) == Pal(10);
        Check(ok, "multicolour sprite: 00 clear, 01 $D025, 10 own colour, 11 $D026, two pixels wide");
        vic.Write(0x1C, 0);

        // priority between sprites and against the graphics
        for (int i = 0; i < 63; i++) { ram.Mem[0x2000 + i] = 0xFF; ram.Mem[0x2040 + i] = 0xFF; }
        vic.Write(0x18, 0x1A); // characters at 2800h
        for (int i = 0; i < 8; i++) ram.Mem[0x2800 + 0x20 * 8 + i] = 0xF0; // character 32: left half set
        for (int i = 0; i < 1000; i++) ram.Color[i] = 5;
        vic.Write(0x02, 110); vic.Write(0x03, 100); vic.Write(0x28, 2); vic.Write(0x15, 0x03);
        RunFrame(vic);
        Check(Px(vic, Fx(115), Fy(105)) == Pal(1), "sprite 0 in front of sprite 1");
        Check(Px(vic, Fx(125), Fy(105)) == Pal(2), "sprite 1 where sprite 0 ends");
        // character columns: X 96-103 is a character cell (X $18 + 8k), its left half foreground
        vic.Write(0x1B, 0x01);
        RunFrame(vic);
        Check(Px(vic, Fx(104), Fy(105)) == Pal(5) && Px(vic, Fx(108), Fy(105)) == Pal(1), "behind the foreground (MxDP=1): text in front, sprite over background");
        vic.Write(0x1B, 0);
        RunFrame(vic);
        Check(Px(vic, Fx(104), Fy(105)) == Pal(1), "in front of the foreground (MxDP=0)");
        // the border covers sprites
        vic.Write(0x00, 0x08);
        RunFrame(vic);
        Check(Px(vic, Fx(0x10), Fy(105)) == Pal(14) && Px(vic, Fx(0x18), Fy(105)) == Pal(1), "the border covers sprites");
    }

    static void Collisions()
    {
        Console.WriteLine("collisions:");
        var (vic, ram) = SpriteSetup();
        for (int i = 0; i < 63; i++) { ram.Mem[0x2000 + i] = 0x80; ram.Mem[0x2040 + i] = 0x80; ram.Mem[0x2080 + i] = 0x80; }
        vic.Write(0x18, 0x1A);
        Array.Clear(ram.Mem, 0x2800, 0x800);
        vic.Write(0x00, 100); vic.Write(0x01, 100);
        vic.Write(0x02, 101); vic.Write(0x03, 100); // one pixel apart: no collision
        vic.Write(0x04, 200); vic.Write(0x05, 100);
        vic.Write(0x15, 0x07); vic.Write(0x1A, 0x06);
        RunFrame(vic);
        Check(vic.Read(0x1E) == 0 && !vic.Irq, "neighbouring pixels do not collide");
        vic.Write(0x02, 100);
        RunFrame(vic);
        Check(vic.Peek(0x1E) == 0x03 && (vic.Peek(0x19) & 0x04) != 0 && vic.Irq, "sprites 0 and 1 overlap: $D01E = 03, IRQ bit 2");
        Check(vic.Read(0x1E) == 0x03 && vic.Read(0x1E) == 0x00, "reading $D01E clears it");
        vic.Write(0x19, 0x04);
        RunFrame(vic);
        Check(vic.Peek(0x1E) == 0x03 && (vic.Peek(0x19) & 0x04) != 0, "flagged again after the read");
        vic.Write(0x19, 0x04);
        RunFrame(vic);
        Check((vic.Peek(0x19) & 0x04) == 0, "not read: no second interrupt");
        vic.Read(0x1E);
        vic.Write(0x19, 0xFF);
        // sprite 2 over foreground text
        Check(vic.Read(0x1F) == 0, "no sprite-background collision over background");
        for (int i = 0; i < 8; i++) ram.Mem[0x2800 + 0x20 * 8 + i] = 0x01; // the last pixel of each cell
        vic.Write(0x04, 0x18 + 8 * 20 + 7); // X of the last pixel of column 20
        RunFrame(vic);
        Check((vic.Peek(0x1F) & 0x04) != 0 && (vic.Peek(0x19) & 0x02) != 0, $"sprite 2 on a foreground pixel: $D01F bit 2, IRQ bit 1 ({vic.Peek(0x1F):X2})");
        vic.Read(0x1F);
        vic.Write(0x04, 0x18 + 8 * 20 + 6);
        RunFrame(vic);
        Check((vic.Read(0x1F) & 0x04) == 0, "one pixel left (background): none");
        // multicolour graphics: 01 is background, 10 foreground
        vic.Write(0x16, 0x18);
        for (int i = 0; i < 1000; i++) ram.Color[i] = 8;
        for (int i = 0; i < 8; i++) ram.Mem[0x2800 + 0x20 * 8 + i] = 0x01; // pair 3 = 01
        vic.Write(0x04, 0x18 + 8 * 20 + 6);
        RunFrame(vic);
        Check((vic.Read(0x1F) & 0x04) == 0, "multicolour 01 is background for collisions");
        for (int i = 0; i < 8; i++) ram.Mem[0x2800 + 0x20 * 8 + i] = 0x02; // pair 3 = 10
        RunFrame(vic);
        Check((vic.Read(0x1F) & 0x04) != 0, "multicolour 10 is foreground for collisions");
    }

    static void SpriteDma()
    {
        Console.WriteLine("sprite DMA:");
        var (vic, ram) = SpriteSetup();
        vic.Write(0x11, 0x0B); // no Bad Lines
        vic.Write(0x01, 100); vic.Write(0x15, 0x01);
        RunFrame(vic);
        RunTo(vic, 99, 63);
        var low = new List<int>();
        for (int c = 1; c <= 63; c++) { vic.Tick(); if (!vic.Ba) low.Add(c); }
        Check(low.Count == 5 && low[0] == 55 && low[^1] == 59, $"sprite 0 on line 100: BA low in cycles {string.Join(",", low)} (55-59)");
        int aecLow = 0;
        for (int c = 1; c <= 63; c++) { vic.Tick(); if (!vic.Aec) aecLow++; }
        Check(aecLow == 2, $"two cycles with AEC low per sprite line ({aecLow})");
        // sprite 7: p-access in cycle 9, BA from cycle 6 of the line
        vic.Write(0x15, 0x80); vic.Write(0x0F, 100);
        RunFrame(vic);
        RunTo(vic, 100, 63);
        low.Clear();
        for (int c = 1; c <= 63; c++) { vic.Tick(); if (!vic.Ba) low.Add(c); }
        Check(low.Count == 5 && low[0] == 6 && low[^1] == 10, $"sprite 7: BA low in cycles {string.Join(",", low)} (6-10)");
        // 21 lines of DMA, then off
        vic.Write(0x15, 0x01);
        RunFrame(vic);
        RunTo(vic, 90, 1);
        int lines = 0;
        for (int l = 90; l < 140; l++) { bool any = false; for (int c = 0; c < 63; c++) { vic.Tick(); any |= !vic.Ba; } if (any) lines++; }
        Check(lines == 21, $"sprite DMA for 21 lines ({lines})");
        vic.Write(0x17, 0x01);
        RunFrame(vic);
        RunTo(vic, 90, 1);
        lines = 0;
        for (int l = 90; l < 160; l++) { bool any = false; for (int c = 0; c < 63; c++) { vic.Tick(); any |= !vic.Ba; } if (any) lines++; }
        Check(lines == 42, $"Y expanded: 42 lines ({lines})");
        _ = ram;
    }

    static void Borders()
    {
        Console.WriteLine("border tricks:");
        var (vic, ram) = Make(VicIIModel.Pal6569, VicIIBorder.Full);
        Standard(vic);
        ram.Mem[0x3FFF] = 0;
        RunFrame(vic);
        Check(Px(vic, 200, Fy(270)) == Pal(14), "lower border shut normally");
        // open the upper / lower border: RSEL off in line 249, on again after 251
        for (int f = 0; f < 2; f++)
        {
            RunTo(vic, 249, 10);
            vic.Write(0x11, 0x13);
            RunTo(vic, 260, 10);
            vic.Write(0x11, 0x1B);
        }
        RunTo(vic, 299, 63);
        Check(Px(vic, 200, Fy(270)) == Pal(6) && Px(vic, 200, Fy(20)) == Pal(6) && Px(vic, Fx(0x10), Fy(270)) == Pal(14),
              "RSEL cleared in line 249: upper / lower border open (idle graphics), side border still shut");
        RunTo(vic, 245, 10);
        vic.Write(0x11, 0x13);
        RunTo(vic, 299, 63);
        Check(Px(vic, 200, Fy(270)) == Pal(14), "RSEL cleared in line 245: border shuts at line $F7");
        vic.Write(0x11, 0x1B);
        RunFrame(vic);

        // the side border: CSEL cleared exactly in cycle 56
        foreach (int cyc in new[] { 55, 56, 57 })
        {
            RunTo(vic, 100, cyc);
            vic.Write(0x16, 0x00);
            RunTo(vic, 100, 63);
            vic.Write(0x16, 0x08);
            RunTo(vic, 101, 2);
            bool open = Px(vic, Fx(0x160), Fy(100)) != Pal(14);
            // the line after: border opened on the right stays open over the left edge until the left compare
            Check(open == (cyc == 56), $"CSEL cleared in cycle {cyc}: side border {(open ? "open" : "shut")}");
            RunFrame(vic);
        }
        // and kept shut by setting CSEL in cycle 17
        foreach (int cyc in new[] { 16, 17, 18 })
        {
            vic.Write(0x16, 0x00);
            RunTo(vic, 100, cyc);
            vic.Write(0x16, 0x08);
            RunTo(vic, 100, 63);
            bool shut = Px(vic, Fx(0x100), Fy(100)) == Pal(14);
            Check(shut == (cyc == 17), $"CSEL set in cycle {cyc}: left border {(shut ? "never opens" : "opens")}");
            RunFrame(vic);
        }
    }

    static void LightPen()
    {
        Console.WriteLine("light pen:");
        var (vic, _) = Make();
        vic.Write(0x1A, 0x08);
        RunTo(vic, 0x80, 20);
        vic.SetLightPen(false);
        Check(vic.Read(0x13) == 0x1E && vic.Read(0x14) == 0x80 && vic.Irq, $"edge in cycle 20 of line $80: LPX {vic.Peek(0x13):X2} (1E), LPY {vic.Peek(0x14):X2}, IRQ");
        vic.SetLightPen(true);
        RunTo(vic, 0x90, 30);
        vic.SetLightPen(false);
        Check(vic.Read(0x14) == 0x80, "a second edge in the same frame is ignored");
        vic.SetLightPen(true);
        RunTo(vic, 0x20, 30);
        vic.SetLightPen(false);
        Check(vic.Read(0x14) == 0x20, "the next frame latches again");
    }

    static void Discard()
    {
        Console.WriteLine("DiscardOutput:");
        uint Hash(bool discard)
        {
            var (vic, ram) = SpriteSetup();
            for (int i = 0; i < 63 * 8 + 64; i++) ram.Mem[0x2000 + i] = (byte)(i * 29);
            vic.Write(0x18, 0x1A);
            for (int i = 0; i < 0x800; i++) ram.Mem[0x2800 + i] = (byte)(i * 7);
            for (int n = 0; n < 8; n++) { vic.Write(2 * n, (byte)(60 + 23 * n)); vic.Write(2 * n + 1, (byte)(80 + 9 * n)); }
            vic.Write(0x15, 0xFF); vic.Write(0x1C, 0x0F); vic.Write(0x1D, 0x33);
            vic.DiscardOutput = discard;
            uint h = 17;
            for (int f = 0; f < 3; f++)
            {
                RunFrame(vic);
                h = h * 31 + vic.Read(0x1E); h = h * 31 + vic.Read(0x1F); h = h * 31 + vic.Peek(0x19);
                vic.Write(0x19, 0xFF);
                vic.Write(0x16, (byte)(0x08 | f));
            }
            return h;
        }
        Check(Hash(false) == Hash(true), "collisions and interrupts identical with and without pixel output");
    }

    static void States()
    {
        Console.WriteLine("save state:");
        var (vic, ram) = SpriteSetup();
        for (int i = 0; i < 63; i++) ram.Mem[0x2000 + i] = 0xFF;
        vic.Write(0x01, 100); vic.Write(0x15, 0x01);
        RunTo(vic, 105, 30);
        using var ms = new MemoryStream();
        StateSnapshot.Save(vic, ms, []);
        var snap = ms.ToArray();
        RunFrame(vic);
        var a = (uint[])vic.FrameBuffer.Clone();
        StateSnapshot.Load(vic, snap, []);
        Check(vic.Line == 105 && vic.Cycle == 30, "loads back to line 105, cycle 30");
        vic.FrameReady = false;
        while (!vic.FrameReady) vic.Tick();
        vic.FrameReady = false;
        while (!vic.FrameReady) vic.Tick();
        Check(a.AsSpan().SequenceEqual(vic.FrameBuffer), $"the same picture after loading ({snap.Length} bytes of state)");
    }

    static void Speed()
    {
        Console.WriteLine("speed:");
        var (vic, ram) = SpriteSetup();
        FillText(ram);
        vic.Write(0x15, 0xFF);
        for (int n = 0; n < 8; n++) { vic.Write(2 * n, (byte)(40 + 30 * n)); vic.Write(2 * n + 1, 120); }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        const int cycles = 19656 * 100;
        for (int i = 0; i < cycles; i++) vic.Tick();
        double out1 = cycles / sw.Elapsed.TotalSeconds / 1e6;
        vic.DiscardOutput = true;
        sw.Restart();
        for (int i = 0; i < cycles; i++) vic.Tick();
        double out2 = cycles / sw.Elapsed.TotalSeconds / 1e6;
        Console.WriteLine($"  info {out1:F1} M cycles/s drawing, {out2:F1} M cycles/s with DiscardOutput (a PAL C64 needs 0.985)");
        Check(out1 > 1.0, "faster than real time");
    }
}
