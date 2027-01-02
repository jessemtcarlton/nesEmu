using NesCore.Display;
using System.Diagnostics;
using NesCore.Media;
using NesCore.Systems;
using Ps1Core;

/// <summary>
/// ps1test: the PlayStation core (Ps1Core). Always, on small programs this test writes into a test ROM of its own (no
/// Sony code): the CPU's load and branch delay slots, the exceptions (overflow, in a delay slot, SYSCALL, the interrupt),
/// DIV's edge results and LWL / LWR; GTE results worked by hand (RTPS, NCLIP, AVSZ3, SQR, the divide overflow); GPU pixels
/// worked by hand (the triangle fill rule, the drawing offset and area, semi-transparency, the mask bit, a 4-bit CLUT
/// texture, dithering, a line, a fill); DMA 6 (the ordering table) with its interrupt, the root counters, the vertical
/// blank's period; CD-ROM command sequences on a disc image built here (Nop, Setloc / SeekL, ReadN with the data port,
/// GetTN, GetTD, GetID, Pause, the response times); the pad and memory card protocol; the SPU's output-only sample
/// interpolation (SoundInterpTest.Checks.cs: Gaussian as before, the CPU-visible state the same under every choice); save-state round trip and
/// determinism. With the user's BIOS (--bios file or PS1_BIOS) and discs (--disc path, any number): a bounded boot of each
/// disc that records how far it gets and the speed (--fastboot: started where the BIOS would show its intro). Exit code 1 on any failure.
///   NesTest ps1test [--bios file] [--disc path]... [--discs listfile] [--frames N] [--shots dir] [--json file] [--fastboot] [--notes file]
///                   [--hashes file] [--against file] [--enhance] [--determinism] [--scale N]
/// (--hashes: the picture and CPU-visible state hashes of every disc every 30 frames, one "title frame picture state" line each;
/// --against: those of an earlier build, which this run must match: a change that leaves the picture alone proves it so;
/// --enhance: the discs run with every picture enhancement on (precise geometry, perspective, subpixel, --scale N times the
/// resolution (4 unless given), true colour, widescreen, texture filtering with 2D kept sharp), --shots then also saving the larger picture;
/// --determinism: each disc also runs twice more, enhancements off and on, whose CPU-visible state hashes must match frame for
/// frame, with the speed of each)
/// (--press N: Start and Cross pressed in turn from frame N on, to get past title screens; --notes: what a person saw in the --shots pictures, "title&lt;TAB&gt;what was seen" per line, added to each title's reason)
/// </summary>
static partial class Ps1Test
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    public static int Run(string[] a)
    {
        string? bios = Environment.GetEnvironmentVariable("PS1_BIOS"), shots = null, json = null, notes = null;
        _hashOut = null; _hashAgainst = null; _enhance = false; _determinism = false; _scale = 4;
        var discs = new List<string>();
        int frames = 3600;
        bool fast = false;
        int press = 0;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--bios" when i + 1 < a.Length: bios = a[++i]; break;
                case "--disc" when i + 1 < a.Length: discs.Add(a[++i]); break;
                case "--discs" when i + 1 < a.Length: discs.AddRange(File.ReadAllLines(a[++i]).Where(l => l.Trim().Length > 0)); break;
                case "--frames" when i + 1 < a.Length: frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--shots" when i + 1 < a.Length: shots = a[++i]; break;
                case "--json" when i + 1 < a.Length: json = a[++i]; break;
                case "--fastboot": fast = true; break;
                case "--notes" when i + 1 < a.Length: notes = a[++i]; break;
                case "--press" when i + 1 < a.Length: press = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--hashes" when i + 1 < a.Length: _hashOut = a[++i]; break;
                case "--against" when i + 1 < a.Length: _hashAgainst = a[++i]; break;
                case "--enhance": _enhance = true; break;
                case "--scale" when i + 1 < a.Length: _scale = Math.Clamp(int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture), 1, PictureOptions.MaxScale); break;
                case "--determinism": _determinism = true; break;
            }
        }
        Cpu();
        GteChecks();
        GpuChecks();
        EnhanceChecks();
        PictureChecks();
        DmaTimers();
        CdChecks();
        SioChecks();
        States();
        AchievementsHash();
        DiscSwap();
        PbpChecks();
        SoundInterpTest.Ps1Checks(Check, bios != null && File.Exists(bios) ? bios : null); // the SPU's output-only interpolation
        if (bios != null && (bios == "builtin" || File.Exists(bios))) Boot(bios, discs, frames, shots, json, fast, notes, press);
        else Console.WriteLine("SKIP  boot checks: no BIOS (--bios file or PS1_BIOS)");
        Console.WriteLine(_fail == 0 ? "ps1test: all passed" : $"ps1test: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ a tiny MIPS assembler for the test ROM

    static uint R(int rs, int rt, int rd, int sh, int fn) => (uint)(rs << 21 | rt << 16 | rd << 11 | sh << 6 | fn);
    static uint I(int op, int rs, int rt, int imm) => (uint)(op << 26 | rs << 21 | rt << 16 | (imm & 0xFFFF));
    static uint Addu(int rd, int rs, int rt) => R(rs, rt, rd, 0, 0x21);
    static uint Addiu(int rt, int rs, int imm) => I(9, rs, rt, imm);
    static uint Addi(int rt, int rs, int imm) => I(8, rs, rt, imm);
    static uint Ori(int rt, int rs, int imm) => I(0xD, rs, rt, imm);
    static uint Lui(int rt, int imm) => I(0xF, 0, rt, imm);
    static uint Lw(int rt, int off, int rs) => I(0x23, rs, rt, off);
    static uint Sw(int rt, int off, int rs) => I(0x2B, rs, rt, off);
    static uint Lwl(int rt, int off, int rs) => I(0x22, rs, rt, off);
    static uint Lwr(int rt, int off, int rs) => I(0x26, rs, rt, off);
    static uint Beq(int rs, int rt, int off) => I(4, rs, rt, off);
    static uint Mtc0(int rt, int rd) => (uint)(0x10 << 26 | 4 << 21 | rt << 16 | rd << 11);
    static uint Div(int rs, int rt) => R(rs, rt, 0, 0, 0x1A);
    static uint Mflo(int rd) => R(0, 0, rd, 0, 0x12);
    static uint Mfhi(int rd) => R(0, 0, rd, 0, 0x10);
    const uint Nop = 0, Syscall = 0x0C;
    const uint Loop = 0x1000FFFF; // beq r0, r0, -1: a branch to itself

    /// <summary>A machine whose ROM holds <paramref name="code"/> at the reset vector and a loop at the exception vector.</summary>
    internal static Psx Machine(params uint[] code)
    {
        var m = new Psx();
        Boot(m, code);
        return m;
    }

    /// <summary>Gives <paramref name="m"/> (a core's own machine) a ROM with <paramref name="code"/> at the reset vector and powers it on.</summary>
    internal static void Boot(Psx m, params uint[] code)
    {
        var rom = new byte[Ps1Bios.Size];
        for (int i = 0; i < code.Length; i++) BitConverter.TryWriteBytes(rom.AsSpan(i * 4), code[i]);
        BitConverter.TryWriteBytes(rom.AsSpan(0x180), Loop);
        m.SetBios(rom);
        m.PowerOn();
    }

    /// <summary>Runs until the CPU reaches <paramref name="pc"/> (true) or <paramref name="max"/> instructions pass.</summary>
    static bool RunTo(Psx m, uint pc, int max = 1000)
    {
        for (int i = 0; i < max; i++)
        {
            if (m.Cpu.Pc == pc) return true;
            m.Cpu.Run(m.Cycles + 1);
            if (m.Cycles >= m.NextEvent) m.RunEvents();
        }
        return m.Cpu.Pc == pc;
    }

    static void Cpu()
    {
        // load delay: the instruction after LW still sees the old value
        var m = Machine(Lui(2, 0xA000), Ori(1, 0, 5), Lw(1, 0x10, 2), Addu(3, 1, 0), Addu(4, 1, 0), Loop, Nop);
        BitConverter.TryWriteBytes(m.Ram.AsSpan(0x10), 0x1234u);
        RunTo(m, 0xBFC00014);
        Check(m.Cpu.R[3] == 5 && m.Cpu.R[4] == 0x1234, $"CPU: load delay slot sees the old value (r3={m.Cpu.R[3]:X}, r4={m.Cpu.R[4]:X})");

        // branch delay: the slot runs, the next is skipped
        m = Machine(Beq(0, 0, 2), Addiu(5, 0, 1), Addiu(6, 0, 1), Addiu(7, 0, 1), Loop, Nop);
        RunTo(m, 0xBFC00010);
        Check(m.Cpu.R[5] == 1 && m.Cpu.R[6] == 0 && m.Cpu.R[7] == 1, "CPU: branch delay slot runs, the instruction after it is skipped");

        // overflow: no write, CAUSE 12, EPC at the ADDI, the boot vector
        m = Machine(Lui(1, 0x7FFF), Ori(1, 1, 0xFFFF), Addi(2, 1, 1), Nop, Loop, Nop);
        RunTo(m, 0xBFC00180);
        Check(m.Cpu.R[2] == 0 && ((m.Cpu.Cause >> 2) & 0x1F) == 12 && m.Cpu.Epc == 0xBFC00008 && (m.Cpu.Cause & 0x80000000) == 0,
            $"CPU: ADDI overflow traps (code {(m.Cpu.Cause >> 2) & 0x1F}, EPC {m.Cpu.Epc:X8}), its register unchanged");

        // an exception in a delay slot: BD set, EPC at the branch
        m = Machine(Lui(1, 0x7FFF), Ori(1, 1, 0xFFFF), Beq(0, 0, 4), Addi(2, 1, 1), Loop, Nop);
        RunTo(m, 0xBFC00180);
        Check(m.Cpu.Epc == 0xBFC00008 && (m.Cpu.Cause & 0x80000000) != 0, $"CPU: exception in a delay slot: BD set, EPC at the branch ({m.Cpu.Epc:X8})");

        // SYSCALL: code 8; the status stack pushes (KUc/IEc to KUp/IEp)
        m = Machine(Lui(1, 0x0040), Ori(1, 1, 0x0001), Mtc0(1, 12), Nop, Syscall, Nop, Loop, Nop);
        RunTo(m, 0xBFC00180);
        Check(((m.Cpu.Cause >> 2) & 0x1F) == 8 && m.Cpu.Epc == 0xBFC00010 && (m.Cpu.Sr & 0x3F) == 0x04,
            $"CPU: SYSCALL: code 8, EPC {m.Cpu.Epc:X8}, SR mode stack {m.Cpu.Sr & 0x3F:X2}");

        // the interrupt: vertical blank (I_MASK bit 0) with SR IEc and IM2 set
        m = Machine(Lui(2, 0x1F80), Ori(1, 0, 1), Sw(1, 0x1074, 2), Lui(1, 0x0040), Ori(1, 1, 0x0401), Mtc0(1, 12), Nop, Loop, Nop);
        RunTo(m, 0xBFC0001C);
        m.RunFrame();
        Advance(m, 20);
        Check(m.Cpu.Pc == 0xBFC00180 && ((m.Cpu.Cause >> 2) & 0x1F) == 0 && (m.Cpu.Cause & 0x400) != 0 && (m.IStat & 1) != 0,
            $"CPU: the vertical blank interrupt is taken (PC {m.Cpu.Pc:X8}, CAUSE {m.Cpu.Cause:X8})");

        // DIV edge results: x / 0 and 80000000h / -1
        m = Machine(Ori(1, 0, 7), Div(1, 0), Mflo(3), Mfhi(4), Lui(1, 0x8000), Addiu(2, 0, -1), Div(1, 2), Mflo(5), Mfhi(6),
            Addiu(1, 0, -7), Div(1, 0), Mflo(7), Loop, Nop);
        RunTo(m, 0xBFC00030);
        Check(m.Cpu.R[3] == 0xFFFFFFFF && m.Cpu.R[4] == 7 && m.Cpu.R[5] == 0x80000000 && m.Cpu.R[6] == 0 && m.Cpu.R[7] == 1,
            $"CPU: DIV by zero and 80000000h / -1 ({m.Cpu.R[3]:X8} {m.Cpu.R[4]:X} {m.Cpu.R[5]:X8} {m.Cpu.R[6]:X} {m.Cpu.R[7]:X})");

        // LWR then LWL: an unaligned word, the second merging with the first's value in flight
        m = Machine(Lui(2, 0xA000), Lwr(1, 0x21, 2), Lwl(1, 0x24, 2), Nop, Loop, Nop);
        for (int i = 0; i < 8; i++) m.Ram[0x20 + i] = (byte)(i * 0x11);
        RunTo(m, 0xBFC00010);
        Check(m.Cpu.R[1] == 0x44332211, $"CPU: LWR + LWL read an unaligned word ({m.Cpu.R[1]:X8})");
    }

    // ------------------------------------------------------------------ GTE

    static void GteChecks()
    {
        var g = new Gte();
        g.Reset();
        // the rotation the identity (1.0 = 1000h), no translation, H = 1000, the screen offset 0
        g.WriteControl(0, 0x00001000); g.WriteControl(1, 0); g.WriteControl(2, 0x00001000); g.WriteControl(3, 0); g.WriteControl(4, 0x1000);
        g.WriteControl(26, 1000);
        g.WriteData(0, 50u << 16 | 100); g.WriteData(1, 1000);
        g.Command(0x4A080001); // RTPS, sf=1
        uint sxy = g.ReadData(14), sz = g.ReadData(19), flag = g.ReadControl(31);
        // by hand: IR = (100, 50, 1000); H / SZ3 = 1000 / 1000 = 1.0 (10000h); SX = 100, SY = 50
        Check(sxy == (50u << 16 | 100) && sz == 1000 && flag == 0, $"GTE: RTPS projects (100, 50, 1000) with H = 1000 to (100, 50) (SXY2 {sxy:X8}, SZ3 {sz}, FLAG {flag:X8})");

        // the divide overflows when H >= SZ3 * 2: 1FFFFh and FLAG bit 17 (and 31)
        g.WriteData(1, 1);
        g.Command(0x4A080001);
        flag = g.ReadControl(31);
        Check((flag & (1u << 17)) != 0 && (flag & 0x80000000) != 0, $"GTE: RTPS divide overflow sets FLAG bits 17 and 31 ({flag:X8})");

        // NCLIP: (0,0), (10,0), (0,10) is 100 (counter-clockwise on screen: positive)
        g.WriteData(12, 0); g.WriteData(13, 10); g.WriteData(14, 10u << 16);
        g.Command(0x4A000006);
        Check((int)g.ReadData(24) == 100, $"GTE: NCLIP of (0,0) (10,0) (0,10) is 100 ({(int)g.ReadData(24)})");

        // AVSZ3: ZSF3 = 555h, SZ = 100, 200, 300: MAC0 = 1365 * 600 = 819000, OTZ = 819000 >> 12 = 199
        g.WriteControl(29, 0x555);
        g.WriteData(17, 100); g.WriteData(18, 200); g.WriteData(19, 300);
        g.Command(0x4A00002D);
        Check(g.ReadData(24) == 819000 && g.ReadData(7) == 199, $"GTE: AVSZ3 gives MAC0 819000, OTZ 199 ({g.ReadData(24)}, {g.ReadData(7)})");

        // SQR (sf=0): IR (3, 4, 5) squared
        g.WriteData(9, 3); g.WriteData(10, 4); g.WriteData(11, 5);
        g.Command(0x4A000028);
        Check(g.ReadData(25) == 9 && g.ReadData(26) == 16 && g.ReadData(27) == 25 && g.ReadData(11) == 25, "GTE: SQR (sf=0) of (3, 4, 5) is (9, 16, 25)");

        // saturation: SQR of 7FFFh (sf=0) is 3FFF0001h; IR1 saturates to 7FFFh with FLAG bit 24
        g.WriteData(9, 0x7FFF);
        g.Command(0x4A000028);
        flag = g.ReadControl(31);
        Check(g.ReadData(25) == 0x3FFF0001 && g.ReadData(9) == 0x7FFF && (flag & (1u << 24)) != 0 && (flag & 0x80000000) != 0,
            $"GTE: IR1 saturates to 7FFFh and sets FLAG bit 24 ({g.ReadData(9):X}, {flag:X8})");

        // LZCR counts the leading bits equal to the sign
        g.WriteData(30, 0x00F00000);
        uint lz1 = g.ReadData(31);
        g.WriteData(30, 0xFFF00000);
        Check(lz1 == 8 && g.ReadData(31) == 12, $"GTE: LZCR counts leading zeros / ones (8, 12: {lz1}, {g.ReadData(31)})");
    }

    // ------------------------------------------------------------------ GPU

    static Psx GpuMachine()
    {
        var m = Machine(Loop, Nop);
        var g = m.Gpu;
        g.WriteGp1(0);
        g.WriteGp0(0xE3000000);                          // drawing area top-left (0, 0)
        g.WriteGp0(0xE4000000 | 511u << 10 | 1023);      // bottom-right (1023, 511)
        g.WriteGp0(0xE5000000);                          // offset (0, 0)
        return m;
    }

    static int Count(Psx m, int x0, int y0, int w, int h)
    {
        int n = 0;
        for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) if (m.Gpu.Vram[y * Gpu.VramWidth + x] != 0) n++;
        return n;
    }

    static ushort Px(Psx m, int x, int y) => m.Gpu.Vram[y * Gpu.VramWidth + x];

    static void GpuChecks()
    {
        // a flat triangle (0,0) (4,0) (0,4): the top and left edges are drawn, the right / bottom (x + y = 4) are not: 4+3+2+1 = 10
        var m = GpuMachine();
        m.Gpu.WriteGp0(0x200000FF); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(4); m.Gpu.WriteGp0(4u << 16);
        Check(Count(m, 0, 0, 8, 8) == 10 && Px(m, 3, 0) != 0 && Px(m, 4, 0) == 0 && Px(m, 0, 3) != 0 && Px(m, 0, 4) == 0 && Px(m, 1, 2) != 0 && Px(m, 2, 2) == 0,
            $"GPU: the triangle fill rule ({Count(m, 0, 0, 8, 8)} pixels, 10 by hand)");
        Check(Px(m, 0, 0) == 0x001F, $"GPU: red FFh is 15-bit 001Fh ({Px(m, 0, 0):X4})");

        // a 4 x 2 rectangle at (10, 10) with the drawing offset (5, 5): (15..18, 15..16)
        m = GpuMachine();
        m.Gpu.WriteGp0(0xE5000000 | 5u << 11 | 5);
        m.Gpu.WriteGp0(0x6000FF00); m.Gpu.WriteGp0(10u << 16 | 10); m.Gpu.WriteGp0(2u << 16 | 4);
        Check(Count(m, 0, 0, 32, 32) == 8 && Px(m, 15, 15) == 0x03E0 && Px(m, 18, 16) != 0 && Px(m, 19, 16) == 0 && Px(m, 14, 15) == 0,
            "GPU: a rectangle lands at the drawing offset");

        // the drawing area clips: area (0,0)-(2,2), a 16 x 16 rectangle at 0: 3 x 3 pixels
        m = GpuMachine();
        m.Gpu.WriteGp0(0xE4000000 | 2u << 10 | 2);
        m.Gpu.WriteGp0(0x6000FFFF); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(16u << 16 | 16);
        Check(Count(m, 0, 0, 16, 16) == 9, $"GPU: the drawing area clips ({Count(m, 0, 0, 16, 16)} of 9)");

        // semi-transparency mode 0 (B/2 + F/2): red 31 under blue 31 gives (15, 0, 15)
        m = GpuMachine();
        m.Gpu.WriteGp0(0x020000FF); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(16u << 16 | 16); // fill red
        m.Gpu.WriteGp0(0xE1000000);                                                    // mode 0
        m.Gpu.WriteGp0(0x62FF0000); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(1u << 16 | 1);   // semi-transparent blue 1 x 1
        Check(Px(m, 0, 0) == (15 | 15 << 10), $"GPU: semi-transparency B/2+F/2 ({Px(m, 0, 0):X4})");
        // mode 2 (B - F): red 31 minus red 8 gives 23
        m.Gpu.WriteGp0(0xE1000040);
        m.Gpu.WriteGp0(0x62000040); m.Gpu.WriteGp0(1); m.Gpu.WriteGp0(1u << 16 | 1);
        Check(Px(m, 1, 0) == 23, $"GPU: semi-transparency B-F ({Px(m, 1, 0):X4})");

        // the mask bit: set by E6 bit 0, then a checked draw leaves it alone
        m = GpuMachine();
        m.Gpu.WriteGp0(0xE6000001);
        m.Gpu.WriteGp0(0x600000FF); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(1u << 16 | 1);
        bool set = Px(m, 0, 0) == 0x801F;
        m.Gpu.WriteGp0(0xE6000002);
        m.Gpu.WriteGp0(0x60FF0000); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(1u << 16 | 2);
        Check(set && Px(m, 0, 0) == 0x801F && Px(m, 1, 0) == 0x7C00, $"GPU: mask bit set and checked ({Px(m, 0, 0):X4} {Px(m, 1, 0):X4})");

        // a 4-bit texture through a CLUT: texels 0, 1, 2, 3 in the page at (64, 0), CLUT at (0, 256): 0 is transparent
        m = GpuMachine();
        m.Gpu.WriteGp0(0xA0000000); m.Gpu.WriteGp0(256u << 16 | 0); m.Gpu.WriteGp0(1u << 16 | 4); // CLUT: 4 entries
        m.Gpu.WriteGp0(0x7FFF0000); m.Gpu.WriteGp0(0x03E0001F); // entry 0 = 0 (transparent), 1 = 7FFFh, 2 = 001Fh, 3 = 03E0h
        m.Gpu.WriteGp0(0xA0000000); m.Gpu.WriteGp0(64); m.Gpu.WriteGp0(1u << 16 | 1); m.Gpu.WriteGp0(0x3210); // texels 0,1,2,3
        m.Gpu.WriteGp0(0xE1000001); // page x = 64, 4-bit
        m.Gpu.WriteGp0(0x65000000); m.Gpu.WriteGp0(100u << 16 | 100); m.Gpu.WriteGp0((256u << 6) << 16); m.Gpu.WriteGp0(1u << 16 | 4); // raw textured 4 x 1
        Check(Px(m, 100, 100) == 0 && Px(m, 101, 100) == 0x7FFF && Px(m, 102, 100) == 0x001F && Px(m, 103, 100) == 0x03E0,
            $"GPU: 4-bit CLUT texture, colour 0 transparent ({Px(m, 100, 100):X4} {Px(m, 101, 100):X4} {Px(m, 102, 100):X4} {Px(m, 103, 100):X4})");

        // dithering: a Gouraud triangle of 40h everywhere: at (0, 0) the offset is -4: 3Ch >> 3 = 7; without dither 40h >> 3 = 8
        m = GpuMachine();
        m.Gpu.WriteGp0(0xE1000200);
        m.Gpu.WriteGp0(0x30404040); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(0x404040); m.Gpu.WriteGp0(8); m.Gpu.WriteGp0(0x404040); m.Gpu.WriteGp0(8u << 16);
        ushort dithered = Px(m, 0, 0), plus = Px(m, 1, 1); // (1,1): offset -2: 3Eh >> 3 = 7; (0,1) +2: 42h >> 3 = 8
        m.Gpu.WriteGp0(0xE1000000);
        m.Gpu.WriteGp0(0x30404040); m.Gpu.WriteGp0(16); m.Gpu.WriteGp0(0x404040); m.Gpu.WriteGp0(24); m.Gpu.WriteGp0(0x404040); m.Gpu.WriteGp0(8u << 16 | 16);
        Check((dithered & 0x1F) == 7 && (Px(m, 0, 1) & 0x1F) == 8 && (Px(m, 16, 0) & 0x1F) == 8, $"GPU: dithering offsets the 8-bit colour ({dithered & 0x1F}, {Px(m, 0, 1) & 0x1F}, {Px(m, 16, 0) & 0x1F})");
        _ = plus;

        // a line (0,0)-(3,3): both ends drawn, 4 pixels on the diagonal
        m = GpuMachine();
        m.Gpu.WriteGp0(0x40FFFFFF); m.Gpu.WriteGp0(0); m.Gpu.WriteGp0(3u << 16 | 3);
        Check(Count(m, 0, 0, 8, 8) == 4 && Px(m, 3, 3) != 0 && Px(m, 1, 1) != 0, $"GPU: a line draws both ends ({Count(m, 0, 0, 8, 8)} pixels)");

        // the fill ignores the drawing area and is in 16-pixel steps horizontally
        m = GpuMachine();
        m.Gpu.WriteGp0(0xE4000000 | 1u << 10 | 1);
        m.Gpu.WriteGp0(0x02FFFFFF); m.Gpu.WriteGp0(4u << 16 | 3); m.Gpu.WriteGp0(2u << 16 | 5); // x 3 -> 0, w 5 -> 16
        Check(Count(m, 0, 0, 32, 16) == 32 && Px(m, 0, 4) == 0x7FFF && Px(m, 15, 5) == 0x7FFF && Px(m, 16, 4) == 0,
            $"GPU: the fill rounds x and width to 16 and ignores the drawing area ({Count(m, 0, 0, 32, 16)} of 32)");

        // VRAM to CPU: GP0 C0h reads back what A0h wrote
        m = GpuMachine();
        m.Gpu.WriteGp0(0xA0000000); m.Gpu.WriteGp0(200u << 16 | 300); m.Gpu.WriteGp0(1u << 16 | 2); m.Gpu.WriteGp0(0x12345678);
        m.Gpu.WriteGp0(0xC0000000); m.Gpu.WriteGp0(200u << 16 | 300); m.Gpu.WriteGp0(1u << 16 | 2);
        Check(m.Gpu.ReadData() == 0x12345678, "GPU: VRAM to CPU reads back a CPU to VRAM transfer");
    }

    // ------------------------------------------------------------------ DMA, timers, the vertical blank

    static void DmaTimers()
    {
        var m = Machine(Loop, Nop);
        // DMA 6 clears an ordering table of 4 entries ending at 1000h + 12: each points at the one before, the first is FFFFFFh
        m.Write32(0x1F8010F0, 0x08000000 | 0x07654321);
        m.Write32(0x1F8010F4, 0x00800000 | 1u << 22);     // master enable, channel 6's interrupt
        m.Write32(0x1F801074, 1u << 3);                   // I_MASK: DMA
        m.Write32(0x1F8010E0, 0x100C);
        m.Write32(0x1F8010E4, 4);
        m.Write32(0x1F8010E8, 0x11000002);
        uint e3 = BitConverter.ToUInt32(m.Ram, 0x100C), e0 = BitConverter.ToUInt32(m.Ram, 0x1000);
        Check(e3 == 0x1008 && e0 == 0xFFFFFF && (m.Read32(0x1F8010E8) & 0x01000000) == 0, $"DMA: OTC links the table ({e3:X}, {e0:X})");
        Check((m.Read32(0x1F8010F4) & 0xC0000000) == 0xC0000000 && (m.IStat & 8) != 0, $"DMA: channel 6's flag and the master flag raise IRQ 3 (DICR {m.Read32(0x1F8010F4):X8})");
        // without the master enable the channel's flag is still set, but bit 31 and IRQ 3 stay off until the master is enabled
        var m2 = Machine(Loop, Nop);
        m2.Write32(0x1F8010F0, 0x08000000 | 0x07654321);
        m2.Write32(0x1F8010F4, 1u << 22);                 // channel 6's interrupt, no master enable
        m2.Write32(0x1F801074, 1u << 3);
        m2.Write32(0x1F8010E0, 0x100C);
        m2.Write32(0x1F8010E4, 4);
        m2.Write32(0x1F8010E8, 0x11000002);
        uint flagOnly = m2.Read32(0x1F8010F4);
        bool quiet = (m2.IStat & 8) == 0;
        m2.Write32(0x1F8010F4, 0x00800000 | 1u << 22);    // the master enabled afterwards (the flag written as 0: kept)
        Check(flagOnly == 0x40400000 && quiet && (m2.Read32(0x1F8010F4) & 0xC0000000) == 0xC0000000 && (m2.IStat & 8) != 0,
            $"DMA: without the master enable the flag is set alone (DICR {flagOnly:X8}, IRQ 3 {(quiet ? "off" : "on")}); enabling the master then raises bit 31 and IRQ 3 (DICR {m2.Read32(0x1F8010F4):X8})");

        // timer 0 on the system clock counts cycles
        m.Write32(0x1F801104, 0);
        long t0 = m.Cycles;
        m.Cpu.Run(m.Cycles + 5000);
        uint c0 = m.Read32(0x1F801100);
        long elapsed = m.Cycles - t0;
        Check(Math.Abs(c0 - elapsed) <= 4, $"Timers: timer 0 counts the system clock ({c0} after {elapsed} cycles)");

        // timer 2 at clock / 8
        m.Write32(0x1F801124, 0x200);
        t0 = m.Cycles;
        m.Cpu.Run(m.Cycles + 8000);
        uint c2 = m.Read32(0x1F801120);
        elapsed = m.Cycles - t0;
        Check(Math.Abs(c2 - elapsed / 8) <= 1, $"Timers: timer 2 counts clock / 8 ({c2} after {elapsed} cycles)");

        // timer 1's target interrupt: target 3000, IRQ at target, repeat
        m.IStat = 0;
        m.Write32(0x1F801074, 1u << 5);
        m.Write32(0x1F801118, 3000);
        m.Write32(0x1F801114, 0x0058);
        Advance(m, 2800);
        bool early = (m.IStat & (1u << 5)) != 0;
        Advance(m, 400);
        Check(!early && (m.IStat & (1u << 5)) != 0, $"Timers: the target interrupt comes at the target (early {early}, then {(m.IStat & 0x20) != 0})");

        // the vertical blank comes once per 263 lines of 3413 video clocks: 566204 CPU cycles (NTSC)
        m = Machine(Loop, Nop);
        m.RunFrame();
        long v1 = m.Cycles;
        m.RunFrame();
        long period = m.Cycles - v1;
        Check(Math.Abs(period - 566204) <= 32, $"GPU: the NTSC frame is 566204 CPU cycles, give or take the instruction that passes it ({period})");

        // GPUSTAT bit 31 in 480-line interlace is the field shown, through vertical blanking too (Chrono Cross's vblank callback
        // waits for it to change from the value of the previous vblank); in 240-line mode it reads zero in blanking
        m = Machine(Loop, Nop);
        m.Gpu.WriteGp1(0x08000024);
        bool seenOdd = false, seenEven = false, follows = true;
        for (int i = 0; i < 6; i++)
        {
            m.RunFrame(); // ends at the start of vertical blanking
            bool bit = (m.Gpu.Status & 0x80000000) != 0;
            follows &= m.Gpu.InVblank && bit == m.Gpu.Field;
            if (bit) seenOdd = true; else seenEven = true;
        }
        Check(follows && seenOdd && seenEven, $"GPU: in 480-line mode GPUSTAT bit 31 is the field in vertical blanking (both fields seen: {seenOdd && seenEven}, follows the field: {follows})");
        m.Gpu.WriteGp1(0x08000001);
        m.RunFrame();
        Check(m.Gpu.InVblank && (m.Gpu.Status & 0x80000000) == 0, "GPU: in 240-line mode GPUSTAT bit 31 reads zero in vertical blanking");

        // a byte store to DICR's enable byte (1F8010F6h) leaves the pending flags alone (Tail Concerto's movie player sets and
        // clears enable bits this way between the MDEC-out transfer and its interrupt)
        m = Machine(Loop, Nop);
        m.Write32(0x1F8010F0, 0x08000000 | 0x07654321);
        m.Write32(0x1F8010F4, 0x00800000 | 1u << 22);
        m.Write32(0x1F8010E0, 0x100C);
        m.Write32(0x1F8010E4, 4);
        m.Write32(0x1F8010E8, 0x11000002);
        uint before = m.Read32(0x1F8010F4);
        m.Write8(0x1F8010F6, 0xC8); // channel 3 enabled as well
        uint after = m.Read32(0x1F8010F4);
        Check((before & 0x40000000) != 0 && (after & 0xC0000000) == 0xC0000000 && ((after >> 16) & 0xFF) == 0xC8,
            $"DMA: a byte store to DICR's enable byte keeps the pending flag (DICR {before:X8} then {after:X8})");
        m.Write8(0x1F8010F7, 0x40);
        Check((m.Read32(0x1F8010F4) & 0x40000000) == 0, $"DMA: a byte store of 1 to a flag bit acknowledges it (DICR {m.Read32(0x1F8010F4):X8})");
    }

    internal static void Advance(Psx m, long cycles)
    {
        long until = m.Cycles + cycles;
        while (m.Cycles < until)
        {
            m.Cpu.Run(Math.Min(until, m.NextEvent));
            if (m.Cycles >= m.NextEvent) m.RunEvents();
        }
    }

    // ------------------------------------------------------------------ the RetroAchievements hash on a synthetic disc

    /// <summary>A tiny ISO 9660 image: the primary volume descriptor ("PLAYSTATION"), a root directory with SYSTEM.CNF and the
    /// boot program (2 sectors and a bit) when <paramref name="cnf"/> is given, or only the program when not.</summary>
    static CdImage HashDisc(string? cnf, byte[] exe) => CdImage.FromIso("hash.iso", new MemoryStream(HashIso(cnf, exe)));

    internal static byte[] HashIso(string? cnf, byte[] exe)
    {
        var data = new byte[32 * 2048];
        var pvd = data.AsSpan(16 * 2048, 2048);
        pvd[0] = 1; "CD001"u8.CopyTo(pvd[1..]); "PLAYSTATION"u8.CopyTo(pvd[8..]);
        void Record(Span<byte> at, int lba, int size, string name, bool dir)
        {
            at[0] = (byte)(33 + name.Length + (name.Length % 2 == 0 ? 1 : 0));
            BitConverter.TryWriteBytes(at[2..], lba);
            BitConverter.TryWriteBytes(at[10..], size);
            at[25] = (byte)(dir ? 2 : 0);
            at[32] = (byte)name.Length;
            System.Text.Encoding.ASCII.GetBytes(name).CopyTo(at[33..]);
        }
        Record(pvd[156..], 20, 2048, "\0", true);
        const int root = 20 * 2048; // the root directory's sector
        int pos = 0;
        void Add(string name, int lba, int size) { Record(data.AsSpan(root + pos, 2048 - pos), lba, size, name, false); pos += data[root + pos]; }
        if (cnf != null)
        {
            var text = System.Text.Encoding.ASCII.GetBytes(cnf);
            text.CopyTo(data, 21 * 2048);
            Add("SYSTEM.CNF;1", 21, text.Length);
        }
        Add("SLUS_123.45;1", 22, exe.Length);
        exe.CopyTo(data, 22 * 2048);
        return data;
    }

    /// <summary>docs.retroachievements.org "Game Identification": the MD5 of the boot program's name (from SYSTEM.CNF) followed
    /// by its contents.</summary>
    static void AchievementsHash()
    {
        var exe = new byte[2048 * 2 + 300];
        for (int i = 0; i < exe.Length; i++) exe[i] = (byte)(i * 7 + 1);
        "PS-X EXE"u8.CopyTo(exe);
        using var disc = HashDisc("BOOT = cdrom:\\SLUS_123.45;1\r\nTCB = 4\r\n", exe);
        var expect = new List<byte>(System.Text.Encoding.ASCII.GetBytes("SLUS_123.45;1"));
        expect.AddRange(exe);
        string want = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(expect.ToArray()));
        string? got = Ps1Disc.AchievementsHash(disc);
        Check(got == want, $"RetroAchievements hash: MD5 of the boot program's name and its contents ({got})");
        var other = (byte[])exe.Clone();
        other[^1] ^= 1;
        using var disc2 = HashDisc("BOOT = cdrom:\\SLUS_123.45;1\r\n", other);
        using var bare = HashDisc(null, exe);
        Check(Ps1Disc.AchievementsHash(disc2) is { } h2 && h2 != got && Ps1Disc.AchievementsHash(bare) == null,
            "RetroAchievements hash: the program's last byte changes it; no SYSTEM.CNF, no hash");
    }

    // ------------------------------------------------------------------ a disc set from an .m3u (the apps' Media menu)

    /// <summary>Two synthetic discs named by an .m3u, opened as the desktop apps open them (EmulatorHost.OpenDiscSet), on the
    /// counting ROM: the first in the drive, the set in the Media menu; eject opens the lid, inserting the second puts it in the
    /// drive, a save state keeps which disc is in, and a media command in an input frame (netplay, movies) swaps too.</summary>
    static void DiscSwap()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"ps1test-m3u-{Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        try
        {
            var exe = new byte[2048];
            "PS-X EXE"u8.CopyTo(exe);
            File.WriteAllBytes(Path.Combine(dir, "Game (Disc 1).iso"), HashIso("BOOT = cdrom:\\SLUS_123.45;1\r\n", exe));
            exe[100] = 1;
            File.WriteAllBytes(Path.Combine(dir, "Game (Disc 2).iso"), HashIso("BOOT = cdrom:\\SLUS_123.45;1\r\n", exe));
            string m3u = Path.Combine(dir, "Game.m3u");
            File.WriteAllText(m3u, "# the set\r\nGame (Disc 1).iso\r\nGame (Disc 2).iso\r\n");
            var (discs, names, first) = NesEmu.EmulatorHost.OpenDiscSet(m3u);
            var bios = Ps1Bios.FromImage(CountingRom());
            var ps = new Playstation { BiosFor = _ => bios };
            ps.LoadDiscs(discs, names, first);
            var media = ps.Media!;
            var cd = ps.Machine.Cd;
            Check(discs.Count == 2 && first == 0 && media.Set.Count == 2 && media.Mounted(0) == 0 && ReferenceEquals(cd.Disc, discs[0])
                && media.Set[1].Name.Contains("Disc 2", StringComparison.Ordinal),
                $"Disc set: an .m3u opens both discs, the first in the drive and both in the Media menu ({media.Set.Count}, \"{(media.Set.Count > 1 ? media.Set[1].Name : "")}\")");
            for (int i = 0; i < 10; i++) ps.RunFrame();
            media.Apply(new MediaCommand(MediaAction.Eject, 0, 0));
            bool ejected = cd.Disc == null && media.Mounted(0) < 0;
            media.Insert(0, 1);
            Check(ejected && ReferenceEquals(cd.Disc, discs[1]) && media.Mounted(0) == 1, "Disc set: eject empties the drive, inserting disc 2 puts it in");
            for (int i = 0; i < 10; i++) ps.RunFrame();
            var state = ps.SaveState();
            media.Insert(0, 0);
            ps.LoadState(state);
            Check(ReferenceEquals(cd.Disc, discs[1]) && media.Mounted(0) == 1, "Disc set: a save state keeps which disc is in the drive");
            var frame = new InputFrame();
            new MediaCommand(MediaAction.Insert, 0, 0).WriteTo(ref frame);
            ps.ApplyInput(frame);
            Check(ReferenceEquals(cd.Disc, discs[0]) && media.Mounted(0) == 0, "Disc set: a media command in the input frame swaps the disc (netplay, movies)");
            ps.CloseDiscs();
        }
        finally { Directory.Delete(dir, true); }
    }

    // ------------------------------------------------------------------ CD-ROM on a synthetic disc

    /// <summary>A 64-sector mode 1 image: sector 4 holds the licence text, sector n's bytes are (n + i) mod 256.</summary>
    static CdImage SyntheticDisc()
    {
        var data = new byte[64 * 2048];
        for (int s = 0; s < 64; s++) for (int i = 0; i < 2048; i++) data[s * 2048 + i] = (byte)(s + i);
        var lic = "          Licensed  by          Sony Computer Entertainment Amer  ica "u8;
        data.AsSpan(4 * 2048, 2048).Clear();
        lic.CopyTo(data.AsSpan(4 * 2048));
        return CdImage.FromIso("test.iso", new MemoryStream(data));
    }

    static void CdCommand(Psx m, byte cmd, params byte[] p)
    {
        m.Write8(0x1F801800, 0);
        foreach (var b in p) m.Write8(0x1F801802, b);
        m.Write8(0x1F801801, cmd);
    }

    static void CdAck(Psx m) { m.Write8(0x1F801800, 1); m.Write8(0x1F801803, 0x1F); m.Write8(0x1F801800, 0); }

    static int CdInt(Psx m) { m.Write8(0x1F801800, 1); int v = (int)m.Read8(0x1F801803) & 7; m.Write8(0x1F801800, 0); return v; }

    static byte[] CdResult(Psx m)
    {
        var r = new List<byte>();
        while ((m.Read8(0x1F801800) & 0x20) != 0 && r.Count < 16) r.Add((byte)m.Read8(0x1F801801));
        return [.. r];
    }

    /// <summary>Runs until a CD interrupt is pending; returns the cycles it took (-1 when none came within the limit).</summary>
    static long WaitCd(Psx m, long limit)
    {
        long t0 = m.Cycles;
        while (m.Cycles - t0 < limit)
        {
            Advance(m, 500);
            if (CdInt(m) != 0) return m.Cycles - t0;
        }
        return -1;
    }

    static void CdChecks()
    {
        var m = Machine(Loop, Nop);
        using var disc = SyntheticDisc();
        m.Cd.Insert(disc);
        m.Cd.Reset();
        m.Write8(0x1F801800, 1); m.Write8(0x1F801802, 0x1F); m.Write8(0x1F801800, 0);
        CdCommand(m, 0x01);
        long t = WaitCd(m, 200000);
        var r = CdResult(m);
        Check(t is > 20000 and < 40000 && CdInt(m) == 3 && r.Length == 1 && r[0] == 0x02, $"CD: Nop answers INT3 with the status 02h after {t} cycles");
        Check((m.IStat & 4) != 0, "CD: the response raises IRQ 2");
        CdAck(m);

        CdCommand(m, 0x13);
        WaitCd(m, 200000);
        r = CdResult(m);
        Check(r.Length == 3 && r[1] == 1 && r[2] == 1, $"CD: GetTN gives tracks 1 to 1 ({string.Join(' ', r.Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)))})");
        CdAck(m);
        CdCommand(m, 0x14, 0x01);
        WaitCd(m, 200000);
        r = CdResult(m);
        Check(r.Length == 3 && r[1] == 0x00 && r[2] == 0x02, "CD: GetTD 1 gives 00:02");
        CdAck(m);

        CdCommand(m, 0x1A);
        WaitCd(m, 200000);
        CdAck(m);
        long t2 = WaitCd(m, 400000);
        int i2 = CdInt(m);
        r = CdResult(m);
        Check(i2 == 2 && r.Length == 8 && r[4] == 'S' && r[7] == 'A', $"CD: GetID's second response INT2 with SCEA ({i2}) after {t2} cycles");
        CdAck(m);

        // Setloc 00:02:20 (sector 20), double speed, ReadN: INT3, then INT1 per sector with its 2048 bytes on the data port
        CdCommand(m, 0x0E, 0x80);
        WaitCd(m, 200000); CdAck(m);
        CdCommand(m, 0x02, 0x00, 0x02, 0x20);
        WaitCd(m, 200000); CdAck(m);
        CdCommand(m, 0x06);
        WaitCd(m, 200000);
        Check(CdInt(m) == 3, "CD: ReadN acknowledges with INT3");
        CdAck(m);
        long t1 = WaitCd(m, 4000000);
        long at1 = m.Cycles;
        Check(CdInt(m) == 1, $"CD: the first sector comes as INT1 ({t1} cycles after)");
        m.Write8(0x1F801803, 0x80); // BFRD: the sector to the data port
        bool same = true;
        for (int i = 0; i < 2048; i++) if (m.Read8(0x1F801802) != (byte)(20 + i)) { same = false; break; }
        Check(same, "CD: the data port gives sector 20's 2048 bytes");
        m.Write8(0x1F801803, 0x00);
        CdAck(m);
        WaitCd(m, 4000000);
        long period = m.Cycles - at1;
        Check(CdInt(m) == 1 && Math.Abs(period - CdRom.SectorCycles / 2) < 1100, $"CD: the next sector follows at double speed ({period} cycles, {CdRom.SectorCycles / 2} expected)");
        // DMA 3 takes that sector (21)
        m.Write8(0x1F801803, 0x80);
        m.Write32(0x1F8010F0, 0x07654321 | 0x8000);
        m.Write32(0x1F8010B0, 0x4000);
        m.Write32(0x1F8010B4, 0x00010200);
        m.Write32(0x1F8010B8, 0x11000000);
        Check(m.Ram[0x4000] == 21 && m.Ram[0x4000 + 2047] == unchecked((byte)(21 + 2047)), $"CD: DMA 3 copies sector 21 to RAM ({m.Ram[0x4000]})");
        m.Write8(0x1F801803, 0x00);
        CdAck(m);
        CdCommand(m, 0x10);
        // GetlocL waits for an INT1 that may come first
        long tl = WaitCd(m, 600000);
        if (CdInt(m) == 1) { CdAck(m); tl = WaitCd(m, 600000); }
        r = CdResult(m);
        Check(r.Length == 8 && r[0] == 0x00 && r[1] == 0x02, $"CD: GetlocL gives the sector header ({string.Join(' ', r.Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)))})");
        CdAck(m);
        CdCommand(m, 0x09);
        long tp = WaitCd(m, 600000);
        if (CdInt(m) == 1) { CdAck(m); tp = WaitCd(m, 600000); }
        bool ack3 = CdInt(m) == 3;
        byte st = CdResult(m) is { Length: > 0 } pr ? pr[0] : (byte)0;
        CdAck(m);
        long tp2 = WaitCd(m, 4000000);
        byte st2 = CdResult(m) is { Length: > 0 } pr2 ? pr2[0] : (byte)0;
        Check(ack3 && (st & 0x20) != 0 && CdInt(m) == 2 && (st2 & 0x20) == 0, $"CD: Pause: INT3 while reading (stat {st:X2}), then INT2 stopped (stat {st2:X2}) after {tp2} cycles");
        CdAck(m);
        _ = tl; _ = tp;
        CdCommand(m, 0x55);
        WaitCd(m, 200000);
        r = CdResult(m);
        Check(CdInt(m) == 5 && r.Length == 2 && r[1] == 0x40, "CD: an unknown command is INT5 with error 40h");
    }

    // ------------------------------------------------------------------ pad and memory card

    internal static byte SioByte(Psx m, byte b)
    {
        m.Write8(0x1F801040, b);
        Advance(m, 2000);
        return (byte)m.Read8(0x1F801040);
    }

    static void SioChecks()
    {
        var m = Machine(Loop, Nop);
        m.Write16(0x1F80104E, 0x88);
        m.Write16(0x1F801048, 0x0D);
        m.Write16(0x1F80104A, 0x1003); // TX enable, /CS (port 1), DSR interrupt
        m.Sio.Buttons[0] = 1 << 14; // Cross
        m.Write32(0x1F801074, 1u << 7);
        byte hiz = SioByte(m, 0x01);
        bool irq = (m.IStat & 0x80) != 0;
        byte id = SioByte(m, 0x42), id2 = SioByte(m, 0x00), lo = SioByte(m, 0x00), hi = SioByte(m, 0x00);
        Check(hiz == 0xFF && irq && id == 0x41 && id2 == 0x5A && lo == 0xFF && hi == 0xBF, $"SIO: digital pad answers 41h 5Ah and the buttons ({id:X2} {id2:X2} {lo:X2} {hi:X2}), /ACK raises IRQ 7");
        m.Write16(0x1F80104A, 0);

        // memory card: write sector 5, read it back
        m.Write16(0x1F80104A, 0x1003);
        var data = new byte[128];
        for (int i = 0; i < 128; i++) data[i] = (byte)(i * 3);
        byte chk = (byte)(0 ^ 5);
        foreach (var b in data) chk ^= b;
        SioByte(m, 0x81); byte flag = SioByte(m, (byte)'W'); SioByte(m, 0); SioByte(m, 0); SioByte(m, 0); SioByte(m, 5);
        foreach (var b in data) SioByte(m, b);
        SioByte(m, chk); SioByte(m, 0); SioByte(m, 0); byte end = SioByte(m, 0);
        m.Write16(0x1F80104A, 0);
        Check(flag == 0x08 && end == 0x47 && m.Sio.Cards[5 * 128 + 10] == 30 && m.Sio.CardDirty, $"SIO: memory card write ends with 47h ({flag:X2} {end:X2})");
        m.Write16(0x1F80104A, 0x1003);
        SioByte(m, 0x81); flag = SioByte(m, (byte)'R'); SioByte(m, 0); SioByte(m, 0); SioByte(m, 0); SioByte(m, 5);
        SioByte(m, 0); SioByte(m, 0); SioByte(m, 0); SioByte(m, 0);
        var back = new byte[128];
        for (int i = 0; i < 128; i++) back[i] = SioByte(m, 0);
        byte rchk = SioByte(m, 0), rend = SioByte(m, 0);
        Check(flag == 0x00 && back.AsSpan().SequenceEqual(data) && rchk == chk && rend == 0x47, $"SIO: memory card read gives the sector back (flag {flag:X2}, end {rend:X2})");
        m.Write16(0x1F80104A, 0);
    }

    // ------------------------------------------------------------------ save states on the test ROM

    /// <summary>A ROM that counts in RAM and draws a moving rectangle every vertical blank (polled through I_STAT).</summary>
    internal static byte[] CountingRom()
    {
        uint[] code =
        [
            Lui(8, 0x1F80),            // r8 = I/O base
            Lui(9, 0xA000),            // r9 = RAM (uncached)
            Lui(10, 0x1F80), Ori(10, 10, 0x1810), // GP0
            Addiu(11, 0, 0),           // r11 = frame counter
            // loop: wait for vblank in I_STAT
            Lw(1, 0x1070, 8),          // 0x14
            Nop,
            I(0xC, 1, 1, 1),           // andi r1, r1, 1
            Beq(1, 0, -4),             // back to the lw
            Nop,
            Sw(0, 0x1070, 8),          // ack all
            Addiu(11, 11, 1),
            Sw(11, 0x100, 9),          // RAM[100h] = frames
            Lui(1, 0x6000), Ori(1, 1, 0x00FF), Sw(1, 0, 10),  // GP0 60h: red rectangle
            Sw(11, 0, 10),            // at (frames, 0)
            Lui(1, 0x0010), Ori(1, 1, 0x0010), Sw(1, 0, 10),  // 16 x 16
            Beq(0, 0, -16),           // to the lw at 0x14
            Nop,
        ];
        var rom = new byte[Ps1Bios.Size];
        for (int i = 0; i < code.Length; i++) BitConverter.TryWriteBytes(rom.AsSpan(i * 4), code[i]);
        BitConverter.TryWriteBytes(rom.AsSpan(0x180), Loop);
        return rom;
    }

    static void States()
    {
        var bios = Ps1Bios.FromImage(CountingRom());
        var ps = new Playstation { BiosFor = _ => bios };
        ps.LoadBiosOnly();
        for (int i = 0; i < 30; i++) ps.RunFrame();
        uint frames30 = BitConverter.ToUInt32(ps.Machine.Ram, 0x100);
        var state = ps.SaveState();
        for (int i = 0; i < 60; i++) ps.RunFrame();
        uint h1 = ps.StateHash();
        ps.LoadState(state);
        Check(BitConverter.ToUInt32(ps.Machine.Ram, 0x100) == frames30 && frames30 >= 28, $"State: a load restores RAM (frame counter {frames30})");
        for (int i = 0; i < 60; i++) ps.RunFrame();
        Check(ps.StateHash() == h1, "State: 60 frames after a load end in the same state as the first time (determinism)");
        var ps2 = new Playstation { BiosFor = _ => bios };
        ps2.LoadBiosOnly();
        for (int i = 0; i < 90; i++) ps2.RunFrame();
        Check(ps2.StateHash() == h1, "State: a second machine from power on agrees after 90 frames");
        var raw = new MemoryStream();
        ps.SaveStateRaw(raw);
        var bytes = raw.ToArray();
        ps.RunFrame();
        ps.LoadStateRaw(bytes);
        var raw2 = new MemoryStream();
        ps.SaveStateRaw(raw2);
        Check(raw2.ToArray().AsSpan().SequenceEqual(bytes), $"State: a raw state saved again after loading is the same ({bytes.Length} bytes)");
        bool refused = false;
        try { ps.LoadState([1, 2, 3]); }
        catch (InvalidDataException) { refused = true; }
        Check(refused && ps.StateHash() == ps.StateHash(), "State: a damaged state is refused");
        CardsAndAnalog(bios);
    }

    /// <summary>The memory card in slot 2 (Settings &gt; PlayStation) and the pads starting in analog mode.</summary>
    static void CardsAndAnalog(Ps1Bios bios)
    {
        var ps = new Playstation { BiosFor = _ => bios };
        ps.LoadBiosOnly();
        var m = ps.Machine;
        m.Write16(0x1F80104E, 0x88);
        m.Write16(0x1F801048, 0x0D);
        byte CardFlag(int port)
        {
            m.Write16(0x1F80104A, (ushort)(0x1003 | port << 13)); // TX enable, /CS, the slot
            SioByte(m, 0x81);
            byte f = SioByte(m, (byte)'R');
            m.Write16(0x1F80104A, 0);
            return f;
        }
        byte absent = CardFlag(1);
        ps.Card2Inserted = true;
        byte present = CardFlag(1);
        Check(absent == 0xFF && present == 0x08 && CardFlag(0) == 0x08, $"SIO: slot 2 answers only with its card inserted ({absent:X2} then {present:X2})");
        Check(ps.GetBatteryRam()!.Length == Sio.CardSize, "Battery: slot 1's card alone while slot 2's is blank (a plain .mcr)");
        m.Sio.Cards[Sio.CardSize + 77] = 0x5A;
        var both = ps.GetBatteryRam()!;
        Check(both.Length == 2 * Sio.CardSize && both[Sio.CardSize + 77] == 0x5A, "Battery: both cards once slot 2's has been written");
        var ps2 = new Playstation { BiosFor = _ => bios, Card2Inserted = true };
        ps2.LoadBiosOnly();
        ps2.LoadBatteryRam(both);
        var one = new byte[Sio.CardSize];
        one[3] = 0x11;
        var ps3 = new Playstation { BiosFor = _ => bios };
        ps3.LoadBiosOnly();
        ps3.LoadBatteryRam(one);
        Check(ps2.Machine.Sio.Cards[Sio.CardSize + 77] == 0x5A && ps3.Machine.Sio.Cards[3] == 0x11 && ps3.Machine.Sio.Cards[Sio.CardSize + 77] == 0,
            "Battery: a 256 KB save fills both slots, a 128 KB one slot 1");
        var pa = new Playstation { BiosFor = _ => bios, PadsStartAnalog = true };
        pa.LoadBiosOnly();
        bool atStart = pa.Machine.Sio.Analog[0] && pa.Machine.Sio.Analog[1];
        var frame = new InputFrame();
        frame[Playstation.AnalogByte] = 1;
        pa.ApplyInput(frame);
        bool toggled = !pa.Machine.Sio.Analog[0] && pa.Machine.Sio.Analog[1];
        pa.Reset();
        Check(atStart && toggled && pa.Machine.Sio.Analog[0] && !ps.Machine.Sio.Analog[0],
            "SIO: pads start in analog mode with the setting (Analog still switches them; a reset starts them analog again)");
    }

    // ------------------------------------------------------------------ boot checks on the user's discs

    /// <summary>How far a disc got.</summary>
    /// <summary>The built-in BIOS when the boot checks run on it (--bios builtin), else null.</summary>
    static Ps1Bios? _bootBios;

    public sealed record BootResult(string Title, string Stage, string Detail, double Fps);

    static void Boot(string biosPath, List<string> discs, int frames, string? shots, string? json, bool fast, string? notesPath, int press)
    {
        // "builtin": BeamRacer's own BIOS (Ps1BuiltInBios)
        var bios = biosPath == "builtin" ? Ps1BuiltInBios.For('U') : Ps1Bios.FromFile(biosPath);
        _bootBios = bios.IsBuiltIn ? bios : null;
        if (!bios.IsBuiltIn) Ps1BiosFile.Chosen = biosPath; // the discs boot on this one (the library's are not looked at)
        Console.WriteLine($"BIOS: {bios.Model}, region {bios.Region}");
        // the BIOS alone: its shell must come up (the display on, drawing)
        var ps = new Playstation { BiosFor = _ => bios };
        ps.LoadBiosOnly();
        for (int i = 0; i < 600; i++) ps.RunFrame();
        Check(!ps.Machine.Gpu.DisplayOff && (bios.IsBuiltIn || ps.Machine.Gpu.PixelsDrawn > 0), $"Boot: the BIOS shell is on screen after 600 frames (pixels this frame {ps.Machine.Gpu.PixelsDrawn})");
        // what the pictures were seen to show (a person looked at the --shots pictures): "title<TAB>what was seen" per line
        var notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (notesPath != null)
            foreach (var line in File.ReadLines(notesPath))
                if (line.Split('\t') is [var t, var seen]) notes[t.Trim()] = seen.Trim();
        var results = new List<BootResult>();
        _hashLines.Clear();
        _expected.Clear();
        if (_hashAgainst != null)
            foreach (var line in File.ReadLines(_hashAgainst))
                if (line.Split('\t') is [var t, var f, var pic, var st]) _expected[t + "\t" + f] = pic + "\t" + st;
        foreach (var path in discs)
        {
            var r = BootDisc(path, frames, shots, fast, press);
            if (results.Any(x => x.Title == r.Title)) { Console.WriteLine($"BOOT  {r.Title}: a second copy, left out of the list"); continue; }
            results.Add(notes.TryGetValue(r.Title, out var seen) ? r with { Detail = r.Detail + "; seen in the pictures: " + seen } : r);
            if (_determinism && r.Stage != "fail") Determinism(path, frames, fast, press);
        }
        if (_hashOut != null) File.WriteAllLines(_hashOut, _hashLines);
        if (json != null)
        {
            CompatJson.Write(json, bios.IsBuiltIn ? "ps1-builtin" : "ps1", bios.IsBuiltIn ? "PlayStation (BeamRacer's built-in BIOS)" : "PlayStation", $"NesTest ps1test, {frames} frames per disc, BIOS {bios.Model}{(fast ? ", fast boot" : "")}{(press > 0 ? $", Start and Cross pressed in turn from frame {press}" : "")}", "NesTest ps1test --json", null,
                results.Select(r => new CompatJson.Entry(r.Title, r.Stage, r.Detail)));
        }
    }

    static BootResult BootDisc(string path, int frames, string? shots, bool fast, int press)
    {
        string title = Path.GetFileNameWithoutExtension(path);
        // a game kept both loose and in an archive is listed once per form
        if (RomFiles.IsArchiveName(path)) title += " (" + Path.GetExtension(path).ToLowerInvariant() + ")";
        if (CdImage.IsPbpName(path))
            title = (CdImage.PbpTitle(path) ?? Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path)))) + " (" + Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path))) + ", eboot)";
        List<CdImage> discs;
        List<(string, string)> names;
        int first;
#if PS1PROBE
        try { discs = [CdImage.Open(path)]; names = [(title, Path.GetFileName(path))]; first = 0; }
#else
        try { (discs, names, first) = NesEmu.EmulatorHost.OpenDiscSet(path); }
#endif
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine($"BOOT  {title}: cannot open ({e.Message})");
            return new BootResult(title, "fail", "the image does not open: " + e.Message, 0);
        }
        var ps = new Playstation { BiosFor = r => _bootBios != null ? Ps1BuiltInBios.For(r == '?' ? 'U' : r) : Ps1BiosFile.Find(r, path), FastBoot = fast };
        if (_enhance) ps.Picture = Everything;
        try { ps.LoadDiscs(discs, names, first); }
        catch (InvalidDataException e)
        {
            foreach (var d in discs) d.Dispose();
            Console.WriteLine($"BOOT  {title}: {e.Message}");
            return new BootResult(title, "fail", e.Message, 0);
        }
        var sw = Stopwatch.StartNew();
        long gameFrames = 0, drawnFrames = 0;
        string? shotDir = shots == null ? null : Path.Combine(shots, Sanitize(title));
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        uint lastPc = 0;
        var late = new HashSet<uint>(); // the pictures of the last 600 frames, one a second: a frozen picture is one
        int compared = 0, differ = 0, firstDiffer = 0;
        for (int f = 1; f <= frames; f++)
        {
            // --press: from that frame on, Start and Cross in turn, each held 6 frames of every 90, to get past title screens
            var input = new InputFrame();
            if (press > 0 && f >= press && (f - press) % 90 < 6)
            {
                if ((f - press) / 90 % 2 == 0) input[1] = 1; // Start (Playstation.PadButtons bit 8)
                else input[0] = 1 << 4; // Cross
            }
            ps.ApplyInput(input);
            ps.RunFrame();
            var m = ps.Machine;
            lastPc = m.Cpu.Pc;
            bool inGame = (lastPc & 0x1FFFFFFF) is >= 0x10000 and < 0x200000 && lastPc is < 0xA0000000;
            if (inGame) gameFrames++;
            if (!m.Gpu.DisplayOff && m.Gpu.PixelsDrawn > 0) drawnFrames++;
            if (f > frames - 600 && f % 60 == 0) late.Add(PictureHash(m.Gpu.FrameBuffer, m.Gpu.FrameWidth * m.Gpu.FrameHeight));
            if (shotDir != null && f % 300 == 0)
            {
                PngWriter.Save(Path.Combine(shotDir, $"f{f:D5}.png"), m.Gpu.FrameBuffer, m.Gpu.FrameWidth, m.Gpu.FrameHeight);
                if (m.Gpu.HdFrame is { } hd) SaveHd(Path.Combine(shotDir, $"f{f:D5}-{m.Gpu.Scale}x.png"), hd, m.Gpu.FrameWidth * m.Gpu.Scale, m.Gpu.FrameHeight * m.Gpu.Scale, m.Gpu.WidescreenOn);
            }
            if ((_hashOut != null || _hashAgainst != null) && f % 30 == 0)
            {
                string key = title + "\t" + f.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string val = $"{PictureHash(m.Gpu.FrameBuffer, m.Gpu.FrameWidth * m.Gpu.FrameHeight):X8}\t{ps.StateHash():X8}";
                _hashLines.Add(key + "\t" + val);
                if (_expected.TryGetValue(key, out var want))
                {
                    compared++;
                    if (want != val && differ++ == 0) firstDiffer = f;
                }
            }
        }
        if (_hashAgainst != null)
            Check(compared > 0 && differ == 0, $"Boot: {title}: picture and state hashes match the earlier build ({compared} compared, {differ} differ{(differ > 0 ? $", first at frame {firstDiffer}" : "")})");
        double fps = frames / sw.Elapsed.TotalSeconds;
        ps.CloseDiscs();
        // boots: the game's own code ran and its picture still changes at the end; partial: it ran but the picture froze
        string stage = gameFrames > frames / 4 && late.Count > 2 ? "boots" : drawnFrames > 0 ? "partial" : "fail";
        string detail = $"{frames} frames: the game's code ran in {gameFrames}, pictures drawn in {drawnFrames}, {late.Count} different pictures in the last 10 s; {fps:F0} fps headless";
        Console.WriteLine($"BOOT  {title}: {stage}: {detail} (PC {lastPc:X8})");
        return new BootResult(title, stage, detail, fps);
    }

    /// <summary>The picture at the internal resolution (--enhance): as drawn, or widened to 16:9 (nearest columns) in widescreen,
    /// as the apps show it.</summary>
    static void SaveHd(string path, uint[] hd, int w, int h, bool wide)
    {
        if (!wide) { PngWriter.Save(path, hd, w, h); return; }
        int ww = w * 4 / 3;
        var px = new uint[ww * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < ww; x++) px[y * ww + x] = hd[y * w + x * 3 / 4];
        PngWriter.Save(path, px, ww, h);
    }

    static string? _hashOut, _hashAgainst;
    static readonly List<string> _hashLines = [];
    static readonly Dictionary<string, string> _expected = [];

    static uint PictureHash(uint[] pixels, int count)
    {
        uint h = 2166136261;
        for (int i = 0; i < count && i < pixels.Length; i++) h = (h ^ pixels[i]) * 16777619;
        return h;
    }

    static string Sanitize(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(s.Select(c => bad.Contains(c) || c == ' ' ? '_' : c).ToArray());
    }
}
