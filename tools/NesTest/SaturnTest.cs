using System.Buffers.Binary;
using NesCore.Media;
using SaturnCore;
using Sh2Core;

/// <summary>
/// saturntest: the Saturn core (SaturnCore), on programs and data this test writes itself (no Sega code). The SH-2's mapped
/// instruction fetch against the bus fetch on a random program that rewrites itself; SCU DSP programs worked by hand (ALU,
/// multiply-accumulate, LPS and BTM loops, a conditional jump, D0 DMA both ways, ENDI's interrupt); SCU DMA (direct to the
/// B-bus in 16-bit halves, indirect, the end interrupt) and an interrupt taken by the master SH-2 through the SCU's vector;
/// SMPC commands (INTBACK status with the clock after SETTIME, INTBACK pads with continue, SETSMEM, SSHON, NMIREQ);
/// VDP2 pictures worked by hand (cell and bitmap screens, scroll, priority, colour calculation, the window, colour offset,
/// RBG0 with rotation parameters, the sprite screen); VDP1 dots worked by hand (polygon, sprite with transparent dots, line,
/// half-transparency, Gouraud, user clipping, local coordinates, frame change, the end of drawing in time); CD block command
/// sequences on a disc image built here (status, TOC, connection, play into a partition, get / get-then-delete sectors,
/// sector information and length, authentication, a reject); the SCSP and its 68EC000 (a program, the timer A interrupt, a
/// PCM slot); save-state round trip and determinism. With the user's BIOS (--bios file or SATURN_BIOS) and a disc (--disc):
/// a bounded boot that records how far it gets. Exit code 1 on any failure.
///   NesTest saturntest [--part boot] [--bios file|folder] [--disc path]... [--discs folder] [--frames N] [--png dir] [--json file] [--press N]
/// </summary>
static partial class SaturnTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    public static int Run(string[] a)
    {
        string? bios = Environment.GetEnvironmentVariable("SATURN_BIOS"), png = null, json = null, part = null;
        var discs = new List<string>();
        int frames = 1800, press = 0;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--bios" when i + 1 < a.Length: bios = a[++i]; break;
                case "--disc" when i + 1 < a.Length: discs.Add(a[++i]); break;
                case "--discs" when i + 1 < a.Length: discs.AddRange(DiscsIn(a[++i])); break;
                case "--frames" when i + 1 < a.Length: frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--png" when i + 1 < a.Length: png = a[++i]; break;
                case "--json" when i + 1 < a.Length: json = a[++i]; break;
                case "--press" when i + 1 < a.Length: press = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--part" when i + 1 < a.Length: part = a[++i]; break;
            }
        }
        _fail = 0;
        if (part == "boot")
        {
            if (bios == null || !(File.Exists(bios) || Directory.Exists(bios))) { Console.WriteLine("saturntest --part boot: give --bios <file or folder>"); return 2; }
            BootAll(bios, discs, frames, png, json, press);
            Console.WriteLine(_fail == 0 ? "saturntest: all passed" : $"saturntest: {_fail} FAILED");
            return _fail == 0 ? 0 : 1;
        }
        FetchEquivalence();
        DspChecks();
        ScuChecks();
        SmpcChecks();
        Vdp2Checks();
        Vdp1Checks();
        CdChecks();
        BiosShownChecks();
        SoundChecks();
        StateChecks();
        AppChecks(); // SaturnTest.Apps.cs
        if (bios != null && (File.Exists(bios) || Directory.Exists(bios))) BootAll(bios, discs, frames, png, json, press);
        else Console.WriteLine("SKIP  boot check: no BIOS (--bios file or folder, or SATURN_BIOS)");
        Console.WriteLine(_fail == 0 ? "saturntest: all passed" : $"saturntest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>A tiny SH-2 program builder: words, and MOV.L @(disp,PC) literals placed in a pool after the code.</summary>
    sealed class Sh2Asm(uint origin)
    {
        readonly List<ushort> _code = [];
        readonly List<(int At, uint Value, int Reg)> _lits = [];
        public uint Here => origin + (uint)_code.Count * 2;
        public Sh2Asm W(params ushort[] ops) { _code.AddRange(ops); return this; }
        public Sh2Asm Lit(int reg, uint value) { _lits.Add((_code.Count, value, reg)); _code.Add(0); return this; }
        public byte[] Build()
        {
            if ((_code.Count & 1) != 0) _code.Add(0x0009);
            int poolAt = _code.Count;
            var words = new List<ushort>(_code);
            for (int i = 0; i < _lits.Count; i++) { words.Add((ushort)(_lits[i].Value >> 16)); words.Add((ushort)_lits[i].Value); }
            for (int i = 0; i < _lits.Count; i++)
            {
                var (at, _, reg) = _lits[i];
                uint pc = origin + (uint)at * 2;
                uint lit = origin + (uint)(poolAt + i * 2) * 2;
                int disp = (int)((lit - ((pc & ~3u) + 4)) / 4);
                if (disp is < 0 or > 255) throw new InvalidOperationException("literal out of reach");
                words[at] = (ushort)(0xD000 | reg << 8 | disp);
            }
            var b = new byte[words.Count * 2];
            for (int i = 0; i < words.Count; i++) BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(i * 2), words[i]);
            return b;
        }
    }

    const uint Code = 0x06004000;
    const ushort Nop = 0x0009, Rte = 0x002B, Self = 0xAFFE; // BRA to itself

    static ushort MovI(int n, int imm) => (ushort)(0xE000 | n << 8 | (imm & 0xFF));
    static ushort MovLStore(int m, int n) => (ushort)(0x2002 | n << 8 | m << 4); // MOV.L Rm,@Rn
    static ushort MovWStore(int m, int n) => (ushort)(0x2001 | n << 8 | m << 4); // MOV.W Rm,@Rn
    static ushort MovLLoad(int m, int n) => (ushort)(0x6002 | n << 8 | m << 4);  // MOV.L @Rm,Rn
    static ushort AddI(int n, int imm) => (ushort)(0x7000 | n << 8 | (imm & 0xFF));
    static ushort LdcVbr(int m) => (ushort)(0x402E | m << 8);
    static ushort LdcSr(int m) => (ushort)(0x400E | m << 8);

    /// <summary>An idle machine: the master loops in high work RAM (no BIOS), everything else as at power on.</summary>
    static Saturn Idle(Action<Sh2Asm>? body = null)
    {
        var asm = new Sh2Asm(Code);
        body?.Invoke(asm);
        asm.W(Self, Nop);
        var core = new Saturn();
        core.LoadProgram(asm.Build(), Code, Code);
        return core;
    }

    static void Poke32(SaturnBus m, uint a, uint v)
    {
        for (int i = 0; i < 4; i++) m.Poke8(a + (uint)i, (byte)(v >> (24 - i * 8)));
    }

    static uint Peek32(SaturnBus m, uint a) => (uint)(m.Peek8(a) << 24 | m.Peek8(a + 1) << 16 | m.Peek8(a + 2) << 8 | m.Peek8(a + 3));

    static void Run(SaturnBus m, long states) => m.RunTo(m.Now + states);

    // ------------------------------------------------------------------ SH-2: the mapped fetch is the bus fetch

    sealed class FlatBus(byte[] ram) : ISh2Bus
    {
        public Sh2? Cpu;
        static int O(uint a) => (int)(a & 0xFFFF);
        bool In(uint a) => (a & 0x1FFF0000) == 0x06000000;
        // a fetch costs 2 states, as the mapped fetch is told
        public ushort Fetch16(uint a) { Cpu!.Cycles += 2; return In(a) ? (ushort)(ram[O(a)] << 8 | ram[O(a) + 1 & 0xFFFF]) : (ushort)0x0009; }
        public byte Read8(uint a) => In(a) ? ram[O(a)] : (byte)0;
        public ushort Read16(uint a) => In(a) ? (ushort)(ram[O(a)] << 8 | ram[O(a) + 1 & 0xFFFF]) : (ushort)0;
        public uint Read32(uint a) => (uint)(Read16(a) << 16 | Read16(a + 2));
        public void Write8(uint a, byte v) { if (In(a)) ram[O(a)] = v; }
        public void Write16(uint a, ushort v) { if (In(a)) { ram[O(a)] = (byte)(v >> 8); ram[O(a) + 1 & 0xFFFF] = (byte)v; } }
        public void Write32(uint a, uint v) { Write16(a, (ushort)(v >> 16)); Write16(a + 2, (ushort)v); }
    }

    static bool Straight(ushort op)
    {
        int hi = op >> 12;
        if (hi is 0xA or 0xB) return false;                                    // BRA, BSR
        if ((op & 0xFF00) is 0x8B00 or 0x8900 or 0x8D00 or 0x8F00 or 0xC300) return false; // BF, BT, BT/S, BF/S, TRAPA
        if ((op & 0xF0FF) is 0x0023 or 0x0003 or 0x402B or 0x400B or 0x400E or 0x4007 or 0x402E or 0x4027) return false; // BRAF, BSRF, JMP, JSR, LDC SR / VBR
        if (op is 0x000B or 0x002B or 0x001B) return false;                     // RTS, RTE, SLEEP
        return Sh2.OperationOf(op) != 0;                                        // no illegal instructions
    }

    static void FetchEquivalence()
    {
        var rng = new Random(1234);
        int mismatches = 0;
        long instructions = 0;
        for (int round = 0; round < 20; round++)
        {
            var ram = new byte[0x10000];
            rng.NextBytes(ram);
            // 2000 straight-line instructions at 6000000h, then a loop; registers point into the program so stores rewrite it
            for (int i = 0; i < 2000; i++)
            {
                ushort op;
                do op = (ushort)rng.Next(0x10000); while (!Straight(op));
                BinaryPrimitives.WriteUInt16BigEndian(ram.AsSpan(i * 2), op);
            }
            BinaryPrimitives.WriteUInt16BigEndian(ram.AsSpan(4000), Self);
            BinaryPrimitives.WriteUInt16BigEndian(ram.AsSpan(4002), Nop);
            var ramB = (byte[])ram.Clone();
            var busA = new FlatBus(ram);
            var busB = new FlatBus(ramB);
            var a = new Sh2(busA) { StrictAlignment = false };
            var b = new Sh2(busB) { StrictAlignment = false };
            busA.Cpu = a;
            busB.Cpu = b;
            a.MapFetch(0x06000000, 0x10000, ram, 2, 2);
            foreach (var c in (Sh2[])[a, b])
            {
                c.PowerOn();
                c.PC = 0x06000000;
                c.SR = 0xF0;
                for (int r = 0; r < 16; r++) c.R[r] = 0x06000000 + (uint)rng.Next(0x1000) * 2;
            }
            for (int r = 0; r < 16; r++) b.R[r] = a.R[r];
            for (int s = 0; s < 2100; s++)
            {
                a.Step();
                b.Step();
            }
            instructions += a.Instructions;
            bool same = a.PC == b.PC && a.SR == b.SR && a.MACH == b.MACH && a.MACL == b.MACL && a.GBR == b.GBR && a.PR == b.PR
                && a.R.AsSpan().SequenceEqual(b.R) && ram.AsSpan().SequenceEqual(ramB) && a.Cycles == b.Cycles;
            if (!same) mismatches++;
        }
        Check(mismatches == 0, $"SH-2: the mapped instruction fetch runs 20 random self-rewriting programs exactly as the bus fetch ({instructions} instructions, registers, memory and states; {mismatches} differ)");
    }

    // ------------------------------------------------------------------ SCU DSP

    static uint[] RunDsp(SaturnBus m, params uint[] program)
    {
        var scu = m.Scu;
        scu.Write32(0x80, 0x8000); // LE, PC 0: the program port writes from 0
        foreach (uint w in program) scu.Write32(0x84, w);
        scu.Write32(0x80, 0x18000); // LE with PC 0 and EX
        scu.Dsp.Run(20000);
        var data = new uint[256];
        for (int ram = 0; ram < 4; ram++)
        {
            scu.Write32(0x88, (uint)(ram << 6));
            for (int i = 0; i < 64; i++) data[ram * 64 + i] = scu.Read32(0x8C);
        }
        return data;
    }

    // DSP encodings (SCU manual chapter 4)
    static uint Mvi(int dest, int imm) => 0x80000000u | (uint)dest << 26 | ((uint)imm & 0x1FFFFFF);
    static uint D1Imm(int dest, int imm) => 0x1000u | (uint)dest << 8 | ((uint)imm & 0xFF);
    const uint DspEnd = 0xF0000000, DspEndI = 0xF8000000, Lps = 0xE8000000, Btm = 0xE0000000;
    const int MC0 = 0, MC1 = 1, MC2 = 2, MC3 = 3, RA0 = 6, WA0 = 7, LOP = 0xA, TOP = 0xB, CT0 = 0xC, CT1 = 0xD;

    static void DspChecks()
    {
        {
            var core = Idle();
            var d = RunDsp(core.Machine,
                Mvi(MC0, 10), Mvi(MC1, 32), D1Imm(CT0, 0), D1Imm(CT1, 0),
                0x01960000,             // X: MOV M1,P   Y: MOV M0,A
                0x10000000,             // ALU ADD
                0x00040000,             // Y: MOV ALU,A
                0x3209,                 // D1: MOV ALL,MC2
                DspEndI);
            Check(d[128] == 42, $"SCU DSP: 10 + 32 by ADD and MOV ALL,MC2 gives 42 in RAM2 (got {d[128]})");
            Check((core.Machine.Scu.Ist & 1u << Scu.IrqDspEnd) != 0 && (core.Machine.Scu.Read32(0x80) & 1u << 18) != 0 && !core.Machine.Scu.Dsp.Ex,
                "SCU DSP: ENDI stops the program, sets E in PPAF and requests the DSP end interrupt");
        }
        {
            var core = Idle();
            var d = RunDsp(core.Machine,
                Mvi(MC0, 7), Mvi(MC1, -6), D1Imm(CT0, 0), D1Imm(CT1, 0),
                0x02084000,             // X: MOV M0,X   Y: MOV M1,Y
                0x01020000,             // X: MOV MUL,P  Y: CLR A
                0x18000000,             // ALU AD2 (48 bits: sets S from bit 47)
                0x00040000,             // Y: MOV ALU,A
                0x3209,                 // D1: MOV ALL,MC2
                0xD0000000u | 0x22u << 19 | 12, 0, // JMP S,12 (and the instruction after it)
                D1Imm(MC3, 1),
                D1Imm(MC3, 2), DspEnd);
            Check(d[128] == unchecked((uint)-42) && d[192] == 2,
                $"SCU DSP: 7 x -6 by the signed multiplier, MOV MUL,P and AD2 gives -42, negative in 48 bits (got {(int)d[128]}, JMP S {(d[192] == 2 ? "taken" : "not taken")})");
        }
        {
            var core = Idle();
            var d = RunDsp(core.Machine, Mvi(LOP, 3), Lps, D1Imm(MC1, 7), DspEnd);
            Check(d[64] == 7 && d[65] == 7 && d[66] == 7 && d[67] == 7 && d[68] == 0,
                $"SCU DSP: LPS with LOP 3 runs the next instruction 4 times (RAM1: {d[64]} {d[65]} {d[66]} {d[67]} {d[68]})");
        }
        {
            var core = Idle();
            var d = RunDsp(core.Machine, Mvi(LOP, 2), D1Imm(TOP, 2), D1Imm(MC2, 5), Btm, 0, DspEnd);
            Check(d[128] == 5 && d[129] == 5 && d[130] == 5 && d[131] == 0,
                $"SCU DSP: BTM with LOP 2 goes back to TOP twice, the body runs 3 times (RAM2: {d[128]} {d[129]} {d[130]} {d[131]})");
        }
        {
            var core = Idle();
            // 5 - 5 is zero: JMP Z skips the store of 1, the store of 2 runs
            var d = RunDsp(core.Machine,
                Mvi(MC0, 5), Mvi(MC1, 5), D1Imm(CT0, 0), D1Imm(CT1, 0),
                0x01960000, 0x14000000,  // X: MOV M1,P Y: MOV M0,A; ALU SUB
                0xD0000000u | 0x21u << 19 | 9, 0, // JMP Z,9 (and the instruction after it)
                D1Imm(MC2, 1),
                D1Imm(MC2, 2), DspEnd);
            Check(d[128] == 2 && d[129] == 0, $"SCU DSP: SUB to zero sets Z and JMP Z jumps (RAM2: {d[128]} {d[129]})");
        }
        {
            var core = Idle();
            var m = core.Machine;
            for (int i = 0; i < 4; i++) Poke32(m, 0x06002000 + (uint)i * 4, 11u * (uint)(i + 1));
            var d = RunDsp(m,
                Mvi(RA0, 0x06002000 >> 2), 0xC0008004, // DMA D0,MC0,#4 (D0 add 1)
                D1Imm(CT0, 0), Mvi(WA0, 0x06002100 >> 2), 0xC0009004, // DMA MC0,D0,#4
                DspEnd);
            bool inRam = d[0] == 11 && d[1] == 22 && d[2] == 33 && d[3] == 44;
            bool back = Peek32(m, 0x06002100) == 11 && Peek32(m, 0x06002104) == 22 && Peek32(m, 0x0600210C) == 44;
            Check(inRam && back, $"SCU DSP: DMA from the D0 bus into RAM0 and back out to work RAM ({d[0]} {d[1]} {d[2]} {d[3]}; {Peek32(m, 0x06002100)} {Peek32(m, 0x0600210C)})");
        }
    }

    // ------------------------------------------------------------------ SCU DMA and interrupts

    static void ScuChecks()
    {
        {
            var core = Idle();
            var m = core.Machine;
            uint[] src = [0x11223344, 0x55667788, 0x99AABBCC, 0xDDEEFF00];
            for (int i = 0; i < 4; i++) Poke32(m, 0x06002000 + (uint)i * 4, src[i]);
            var scu = m.Scu;
            scu.Write32(0x00, 0x06002000);
            scu.Write32(0x04, 0x05E00000);
            scu.Write32(0x08, 16);
            scu.Write32(0x0C, 0x101);   // read +4, write +2
            scu.Write32(0x14, 0x7);     // direct, started by GO
            scu.Write32(0x10, 0x101);   // enable, GO
            var v = m.Vdp2.Vram;
            bool ok = v[0] == 0x11 && v[1] == 0x22 && v[2] == 0x33 && v[3] == 0x44 && v[12] == 0xDD && v[15] == 0x00;
            Check(ok && (scu.Ist & 1u << Scu.IrqDma0) != 0,
                $"SCU DMA level 0: 16 bytes from work RAM to VDP2 VRAM in 16-bit halves (VRAM {v[0]:X2}{v[1]:X2}{v[2]:X2}{v[3]:X2} .. {v[12]:X2}), end interrupt requested");
            // indirect: two table entries, the second marked last
            Poke32(m, 0x06003000, 8); Poke32(m, 0x06003004, 0x05E00100); Poke32(m, 0x06003008, 0x06002000);
            Poke32(m, 0x0600300C, 4); Poke32(m, 0x06003010, 0x05E00200); Poke32(m, 0x06003014, 0x80000000 | 0x06002008);
            Poke32(m, 0x06003018, 4); Poke32(m, 0x0600301C, 0x05E00300); Poke32(m, 0x06003020, 0x06002000); // after the end: not copied
            scu.Write32(0x24, 0x06003000);
            scu.Write32(0x2C, 0x101);
            scu.Write32(0x34, 0x01000007);
            scu.Write32(0x30, 0x101);
            bool ind = v[0x100] == 0x11 && v[0x107] == 0x88 && v[0x108] == 0 && v[0x200] == 0x99 && v[0x203] == 0xCC && v[0x204] == 0 && v[0x300] == 0;
            Check(ind && (scu.Ist & 1u << Scu.IrqDma1) != 0, "SCU DMA level 1 indirect: two table entries copied, the last one's flag ends it");
        }
        {
            // the master SH-2 takes the DMA end interrupt through the SCU's vector (ICR's external vector mode)
            const uint table = 0x06000000, counter = 0x06003800;
            uint handler = 0;
            var core = Idle(asm =>
            {
                asm.Lit(1, table).W(LdcVbr(1))
                   .Lit(2, 0xFFFFFEE0).W(MovI(3, 1), MovWStore(3, 2)) // ICR: VECMD
                   .W(MovI(0, 0), LdcSr(0))
                   .W(Self, Nop);
                handler = asm.Here;
                asm.Lit(4, counter).W(MovLLoad(4, 5), AddI(5, 1), MovLStore(5, 4), Rte, Nop);
            });
            var m = core.Machine;
            Poke32(m, table + 0x4B * 4, handler);
            Poke32(m, table + (64 + 2) * 4, 0x06006000); // the auto-vector of level 5 (not to be used)
            Run(m, 2000);
            var scu = m.Scu;
            scu.Write32(0xA0, ~(1u << Scu.IrqDma0) & 0xBFFF);
            scu.Write32(0x00, 0x06002000); scu.Write32(0x04, 0x06002400); scu.Write32(0x08, 4);
            scu.Write32(0x0C, 0x102); scu.Write32(0x14, 7); scu.Write32(0x10, 0x101);
            Run(m, 4000);
            uint n = Peek32(m, counter);
            Check(n == 1 && (scu.Ist & 1u << Scu.IrqDma0) == 0,
                $"SCU interrupt: the DMA end reaches the master at level 5 with vector 4Bh from the SCU, once (handler ran {n} times), and taking it clears IST");
        }
        {
            // timer 0: H-blanks counted from V-blank-out against T0C
            var core = Idle();
            var m = core.Machine;
            m.Scu.Write32(0x90, 100);
            m.Scu.Write32(0x98, 1);
            int hits = 0;
            m.RunFrame();
            m.Scu.Write32(0xA4, 0);
            for (int f = 0; f < 3; f++)
            {
                m.RunFrame();
                if ((m.Scu.Ist & 1u << Scu.IrqTimer0) != 0) hits++;
                m.Scu.Write32(0xA4, 0);
            }
            Check(hits == 3, $"SCU timer 0: compare 100 matches once a frame ({hits} of 3 frames)");
        }
    }

    // ------------------------------------------------------------------ SMPC

    static void Smpc(SaturnBus m, byte command, params byte[] ireg)
    {
        for (int i = 0; i < ireg.Length; i++) m.Smpc.Write(0x20100001u + (uint)i * 2, ireg[i]);
        m.Smpc.Write(0x2010001F, command);
    }

    static byte Oreg(SaturnBus m, int n) => m.Smpc.Read(0x20100021u + (uint)n * 2);

    static void SmpcChecks()
    {
        {
            var core = Idle();
            var m = core.Machine;
            m.Smpc.AreaCode = 4;
            Smpc(m, SaturnCore.Smpc.Settime, 0x20, 0x24, 0x2C, 0x31, 0x23, 0x59, 0x58); // 2024-12-31 23:59:58
            Run(m, 20000);
            m.Smpc.Tick(3 * m.ClockHz, m.ClockHz);
            Smpc(m, SaturnCore.Smpc.Intback, 0x01, 0x00, 0xF0);
            Run(m, 20000);
            string clock = $"{Oreg(m, 1):X2}{Oreg(m, 2):X2} {Oreg(m, 3):X2} {Oreg(m, 4):X2} {Oreg(m, 5):X2}:{Oreg(m, 6):X2}:{Oreg(m, 7):X2}";
            Check(clock == "2025 31 01 00:00:01", $"SMPC: SETTIME then 3 s: INTBACK's clock reads 2025, Wednesday January, the 1st, 00:00:01 ({clock})");
            Check(Oreg(m, 9) == 4 && Oreg(m, 31) == 0x10 && (Oreg(m, 0) & 0x80) != 0 && m.Smpc.Read(0x20100063) == 0,
                $"SMPC: INTBACK's status: area code 4, OREG31 the command, STE set after SETTIME, SF clear (area {Oreg(m, 9)}, OREG31 {Oreg(m, 31):X2})");
            Check((m.Scu.Ist & 1u << Scu.IrqSystemManager) != 0, "SMPC: INTBACK requests the system manager interrupt");
        }
        {
            var core = Idle();
            var m = core.Machine;
            m.Smpc.Pads[0] = 1 << 3 | 1 << 4;   // Right and A
            m.Smpc.Pads[1] = 1 << 10;           // L
            Smpc(m, SaturnCore.Smpc.Intback, 0x01, 0x08, 0xF0);
            Run(m, 20000);
            bool remain = (m.Smpc.Read(0x20100061) & 0x20) != 0;
            m.Smpc.Write(0x20100001, 0x80); // continue
            Run(m, 2000);
            string pads = string.Join(" ", Enumerable.Range(0, 8).Select(i => Oreg(m, i).ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
            Check(remain && pads == "F1 02 7B FF F1 02 FF F7",
                $"SMPC: INTBACK with pads: status first (PDE set), then on continue each port F1h, ID 02h and the buttons active low ({pads})");
        }
        {
            var core = Idle();
            var m = core.Machine;
            Smpc(m, SaturnCore.Smpc.Intback, 0x01, 0x08, 0xF0);
            Run(m, 20000);
            bool waiting = m.Smpc.Read(0x20100063) == 1;
            m.RunFrame();
            Check(waiting && m.Smpc.Read(0x20100063) == 0,
                "SMPC: an INTBACK whose pads are never asked for (no continue) ends at V-blank-in, time over, and SF reads 0 again");
        }
        {
            var core = Idle();
            var m = core.Machine;
            Smpc(m, SaturnCore.Smpc.Intback, 0x00, 0x08, 0xF0);
            Run(m, 20000);
            int sr = m.Smpc.Read(0x20100061);
            Check(sr == 0xC0 && Oreg(m, 0) == 0xF1 && Oreg(m, 1) == 0x02,
                $"SMPC: INTBACK of the pads only: SR has bit 7 and PDL (the first peripheral data) set, nothing left, 15-byte modes ({sr:X2})");
        }
        {
            var core = Idle();
            var m = core.Machine;
            m.Smpc.Pads[0] = 1 << 3 | 1 << 4;      // Right and A
            m.Smpc.Write(0x2010007D, 1);            // IOSEL: port 1 in SH-2 direct mode
            m.Smpc.Write(0x20100079, 0x60);         // DDR1: TH and TR are outputs
            m.Smpc.Write(0x20100075, 0x20);         // TH 0, TR 1: up, down, left, right
            int dirs = m.Smpc.Read(0x20100075) & 0x7F;
            m.Smpc.Write(0x20100075, 0x40);         // TH 1, TR 0: B, C, A, Start
            int face = m.Smpc.Read(0x20100075) & 0x7F;
            Check(dirs == 0x37 && face == 0x5B,
                $"SMPC: SH-2 direct mode: PDR1 reads the TH / TR outputs and the selected pad lines active low (Right {dirs:X2}, A {face:X2})");
        }
        {
            var core = Idle();
            var m = core.Machine;
            Smpc(m, SaturnCore.Smpc.Setsmem, 0xDE, 0xAD, 0xBE, 0xEF);
            Run(m, 20000);
            Smpc(m, SaturnCore.Smpc.Intback, 0x01, 0x00, 0xF0);
            Run(m, 20000);
            Check(Oreg(m, 12) == 0xDE && Oreg(m, 15) == 0xEF, "SMPC: SETSMEM's four bytes come back in INTBACK's OREG12-15");
            Smpc(m, SaturnCore.Smpc.Sshon);
            Run(m, 20000);
            Check(m.SlaveRunning && m.Slave.Cycles > 0, "SMPC: SSHON starts the slave SH-2");
            Smpc(m, SaturnCore.Smpc.Sshoff);
            Run(m, 20000);
            Check(!m.SlaveRunning, "SMPC: SSHOFF holds it again");
        }
        {
            const uint table = 0x06000000, marker = 0x06003900;
            uint handler = 0;
            var core = Idle(asm =>
            {
                asm.Lit(1, table).W(LdcVbr(1)).W(Self, Nop);
                handler = asm.Here;
                asm.Lit(4, marker).W(MovI(5, 0x5A), MovLStore(5, 4), Self, Nop);
            });
            var m = core.Machine;
            Poke32(m, table + 11 * 4, handler);
            Run(m, 2000);
            Smpc(m, SaturnCore.Smpc.Nmireq);
            Run(m, 20000);
            Check(Peek32(m, marker) == 0x5A, "SMPC: NMIREQ takes the master SH-2 to its NMI vector (11) whatever its mask");
        }
    }

    // ------------------------------------------------------------------ VDP2

    static void Reg2(SaturnBus m, int off, ushort v) => m.Vdp2.WriteReg16(0x25F80000u + (uint)off, v);
    static int Pixel(SaturnBus m, int x, int y) => m.Vdp2.Frame[y * Vdp2.MaxWidth + x];
    static void Draw(SaturnBus m, int lines = 4)
    {
        for (int l = 0; l < lines; l++) m.Vdp2.DrawLine(l);
        m.Vdp2.FrameDone();
    }

    /// <summary>NBG0 in 16 colours, 1-word names, its map at 8000h (map register 4), character 10h (200h) in cell (0, 0):
    /// dots 1-8 on its first row; colour RAM 1 red, 2 green, 3 blue, 4 white.</summary>
    static void Nbg0Setup(SaturnBus m)
    {
        var v = m.Vdp2;
        for (int i = 0; i < 64 * 64; i++) v.WriteVram16(0x8000u + (uint)i * 2, 0x0011); // character 11h: blank
        v.WriteVram16(0x8000, 0x0010);
        v.WriteVram16(0x200, 0x1234);
        v.WriteVram16(0x202, 0x5678);
        v.WriteCram16(2, 0x001F); v.WriteCram16(4, 0x03E0); v.WriteCram16(6, 0x7C00); v.WriteCram16(8, 0x7FFF);
        Reg2(m, 0x00, 0x8000);  // display on, 320 x 224
        Reg2(m, 0x20, 0x0001);  // NBG0 on
        Reg2(m, 0x28, 0x0000);  // NBG0: 16 colours, cells of 1x1
        Reg2(m, 0x30, 0x8000);  // 1-word pattern names
        Reg2(m, 0x40, 0x0404); Reg2(m, 0x42, 0x0404);
        Reg2(m, 0xF8, 0x0003);  // NBG0 priority 3
    }

    static void Vdp2Checks()
    {
        {
            var m = Idle().Machine;
            Nbg0Setup(m);
            Draw(m);
            Check(Pixel(m, 0, 0) == 0xFF0000 && Pixel(m, 1, 0) == 0x00FF00 && Pixel(m, 2, 0) == 0x0000FF && Pixel(m, 3, 0) == 0xFFFFFF && Pixel(m, 8, 0) == 0,
                $"VDP2 NBG0 cell: character 10h's dots 1-4 in red, green, blue, white, then the black back screen ({Pixel(m, 0, 0):X6} {Pixel(m, 1, 0):X6} {Pixel(m, 2, 0):X6} {Pixel(m, 3, 0):X6} {Pixel(m, 8, 0):X6})");
            Reg2(m, 0x70, 1);       // scroll 1 to the right
            Draw(m);
            Check(Pixel(m, 0, 0) == 0x00FF00, "VDP2 NBG0: a horizontal scroll of 1 shows dot 2 at the left edge");
            Reg2(m, 0x70, 0);
            Reg2(m, 0x78, 0); Reg2(m, 0x7A, 0x8000); // horizontal increment 0.5: each dot twice
            Draw(m);
            Check(Pixel(m, 0, 0) == 0xFF0000 && Pixel(m, 1, 0) == 0xFF0000 && Pixel(m, 2, 0) == 0x00FF00, "VDP2 NBG0: a coordinate increment of 0.5 doubles every dot");
            Reg2(m, 0x7A, 0);
            // colour offset A: red +16 on NBG0 (the back screen keeps its colour)
            Reg2(m, 0x110, 0x0001); Reg2(m, 0x114, 0x0010);
            Draw(m);
            Check(Pixel(m, 1, 0) == 0x10FF00 && Pixel(m, 8, 0) == 0, $"VDP2 colour offset: red +16 on NBG0's green dot ({Pixel(m, 1, 0):X6})");
            Reg2(m, 0x110, 0);
            // the window: W0 over dots 1-2 hides NBG0 there
            Reg2(m, 0xC0, 2); Reg2(m, 0xC2, 0); Reg2(m, 0xC4, 4); Reg2(m, 0xC6, 223);
            Reg2(m, 0xD0, 0x0002);
            Draw(m);
            Check(Pixel(m, 0, 0) == 0xFF0000 && Pixel(m, 1, 0) == 0 && Pixel(m, 2, 0) == 0 && Pixel(m, 3, 0) == 0xFFFFFF,
                "VDP2 window W0 (dots 1-2, inside): NBG0 is transparent there and only there");
            Reg2(m, 0xD0, 0x0003); // outside
            Draw(m);
            Check(Pixel(m, 0, 0) == 0 && Pixel(m, 1, 0) == 0x00FF00, "VDP2 window W0 outside: NBG0 shows only inside the window");
            Reg2(m, 0xD0, 0);
        }
        {
            // NBG1 as a 256-colour bitmap at 20000h, priority and colour calculation against NBG0
            var m = Idle().Machine;
            Nbg0Setup(m);
            var v = m.Vdp2;
            v.WriteVram8(0x20000 + 1 * 512 + 2, 5);
            v.WriteVram8(0x20000 + 0, 9);
            v.WriteCram16(10, 0x7C00);   // 5: blue
            v.WriteCram16(18, 0x001F);   // 9: red
            Reg2(m, 0x20, 0x0003);
            Reg2(m, 0x28, 0x1200);       // NBG1: 256 colours, bitmap 512 x 256
            Reg2(m, 0x3C, 0x0010);       // NBG1's bitmap at 1 x 20000h
            Reg2(m, 0xF8, 0x0503);       // NBG1 5 over NBG0 3
            Draw(m);
            Check(Pixel(m, 2, 1) == 0x0000FF && Pixel(m, 0, 0) == 0xFF0000, "VDP2 NBG1 bitmap: dot (2, 1) of a 256-colour bitmap at 20000h");
            v.WriteCram16(18, 0x7FFF); // NBG1's dot at (0, 0) white over NBG0's red
            Draw(m);
            bool nbg1Top = Pixel(m, 0, 0) == 0xFFFFFF;
            Reg2(m, 0xF8, 0x0306);
            Draw(m);
            Check(nbg1Top && Pixel(m, 0, 0) == 0xFF0000, "VDP2 priority: the higher priority number is on top (NBG1 5 over NBG0 3, then NBG0 6 over NBG1 3)");
            // the VRAM cycle patterns: NBG1 (priority 6, white at (0, 0)) given no access is not drawn; given its character
            // reads (code 5) it is
            v.WriteCram16(18, 0x7FFF);
            Reg2(m, 0xF8, 0x0603);
            for (int r = 0x10; r <= 0x1E; r += 2) Reg2(m, r, 0x04FF); // NBG0's pattern name and character reads only
            Draw(m);
            bool hidden = Pixel(m, 0, 0) == 0xFF0000;
            Reg2(m, 0x18, 0x045F);
            Draw(m);
            Check(hidden && Pixel(m, 0, 0) == 0xFFFFFF, $"VDP2 cycle patterns: a screen with no VRAM access is not drawn, one with its character reads is ({Pixel(m, 0, 0):X6})");
            for (int r = 0x10; r <= 0x1E; r += 2) Reg2(m, r, 0);
            Reg2(m, 0xF8, 0x0306);
            v.WriteCram16(18, 0x001F);
            // colour calculation: NBG0 (red, top, ratio 15) over NBG1 (blue)
            v.WriteCram16(18, 0x7C00);
            Reg2(m, 0xEC, 0x0001); Reg2(m, 0x108, 15);
            Draw(m);
            Check(Pixel(m, 0, 0) == 0x7F007F, $"VDP2 colour calculation: red at ratio 15 over blue is 16/32 of each, 7F007Fh ({Pixel(m, 0, 0):X6})");
            Reg2(m, 0xEC, 0x0101); // by addition
            Draw(m);
            Check(Pixel(m, 0, 0) == 0xFF00FF, $"VDP2 colour calculation by addition: red + blue ({Pixel(m, 0, 0):X6})");
        }
        {
            // RBG0 with rotation parameter A: the identity, then x scaled by 0.5
            var m = Idle().Machine;
            Nbg0Setup(m);
            Reg2(m, 0x20, 0x0010);       // RBG0 only
            Reg2(m, 0x2A, 0x0000);       // RBG0: 16 colours, cells
            Reg2(m, 0x38, 0x8000);       // 1-word names
            for (int p = 0; p < 8; p++) Reg2(m, 0x50 + p * 2, 0x0404);
            Reg2(m, 0xFC, 0x0004);
            const uint rpt = 0x40000;
            Reg2(m, 0xBC, (ushort)(rpt >> 17)); Reg2(m, 0xBE, (ushort)(rpt >> 1 & 0xFFFF));
            void P(int off, uint val) { m.Vdp2.WriteVram16(rpt + (uint)off, (ushort)(val >> 16)); m.Vdp2.WriteVram16(rpt + (uint)off + 2, (ushort)val); }
            for (int o = 0; o < 0x60; o += 4) P(o, 0);
            P(0x10, 0x10000); P(0x14, 0x10000); // dYst, dX
            P(0x1C, 0x10000); P(0x2C, 0x10000); // A, E
            P(0x4C, 0x10000); P(0x50, 0x10000); // kx, ky
            Draw(m);
            bool identity = Pixel(m, 0, 0) == 0xFF0000 && Pixel(m, 1, 0) == 0x00FF00 && Pixel(m, 3, 0) == 0xFFFFFF;
            P(0x1C, 0x8000);                    // A = 0.5
            Draw(m);
            Check(identity && Pixel(m, 2, 0) == 0x00FF00 && Pixel(m, 3, 0) == 0x00FF00 && Pixel(m, 4, 0) == 0x0000FF,
                $"VDP2 RBG0: rotation parameters A = E = 1 show the plane as it is; A = 0.5 doubles it horizontally ({Pixel(m, 2, 0):X6} {Pixel(m, 4, 0):X6})");
        }
        {
            // the sprite screen: a palette dot (type 0) and an RGB dot (mixed mode)
            var m = Idle().Machine;
            Nbg0Setup(m);
            Reg2(m, 0x20, 0);
            var fb = m.Vdp1.DisplayBuffer;
            fb[0] = 0x0003;                 // palette 3: blue
            fb[1] = 0x8000 | 0x03E0;        // RGB green
            Reg2(m, 0xE0, 0x0020);          // type 0, mixed palette / RGB
            Reg2(m, 0xF0, 0x0006);          // sprite priority register 0: 6
            Draw(m);
            Check(Pixel(m, 0, 0) == 0x0000FF && Pixel(m, 1, 0) == 0x00FF00 && Pixel(m, 2, 0) == 0,
                "VDP2 sprite screen: a type 0 palette dot through colour RAM, an RGB dot as it is, an empty dot transparent");
        }
    }

    // ------------------------------------------------------------------ VDP1

    static void Cmd(SaturnBus m, int n, ushort ctrl, ushort pmod, ushort colr, ushort srca, ushort size, params short[] xy)
    {
        uint a = 0x05C00000u + (uint)n * 32;
        var v = m.Vdp1;
        v.WriteVram16(a, ctrl);
        v.WriteVram16(a + 4, pmod);
        v.WriteVram16(a + 6, colr);
        v.WriteVram16(a + 8, srca);
        v.WriteVram16(a + 10, size);
        for (int i = 0; i < xy.Length; i++) v.WriteVram16(a + 12 + (uint)i * 2, (ushort)xy[i]);
    }

    static void End(SaturnBus m, int n) => m.Vdp1.WriteVram16(0x05C00000u + (uint)n * 32, 0x8000);
    static void Plot(SaturnBus m) => m.Vdp1.WriteReg16(0x25D00004, 1);
    static ushort Dot(SaturnBus m, int x, int y) => m.Vdp1.DrawBuffer[y * 512 + x];

    static void Vdp1Checks()
    {
        {
            var m = Idle().Machine;
            Cmd(m, 0, 0x0004, 0, 0x801F, 0, 0, 2, 2, 5, 2, 5, 5, 2, 5);
            End(m, 1);
            Plot(m);
            int inside = 0, outside = 0;
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    bool set = Dot(m, x, y) == 0x801F;
                    if (x is >= 2 and <= 5 && y is >= 2 and <= 5) { if (set) inside++; }
                    else if (Dot(m, x, y) != 0) outside++;
                }
            Check(inside == 16 && outside == 0, $"VDP1 polygon (2,2)-(5,5): exactly its 16 dots ({inside} inside, {outside} outside)");
        }
        {
            var m = Idle().Machine;
            // an 8 x 1 sprite of 4-bit dots in colour bank 100h: 1 2 3 0 0 0 4 5 (0 transparent)
            m.Vdp1.WriteVram16(0x05C02000, 0x1230);
            m.Vdp1.WriteVram16(0x05C02002, 0x0045);
            Cmd(m, 0, 0x0000, 0x0000, 0x0100, 0x2000 >> 3, 0x0101, 10, 20);
            End(m, 1);
            Plot(m);
            Check(Dot(m, 10, 20) == 0x101 && Dot(m, 12, 20) == 0x103 && Dot(m, 13, 20) == 0 && Dot(m, 16, 20) == 0x104 && Dot(m, 17, 20) == 0x105 && Dot(m, 18, 20) == 0,
                "VDP1 normal sprite: 4-bit colour-bank dots at (10, 20), transparent dot 0 left alone");
        }
        {
            var m = Idle().Machine;
            Cmd(m, 0, 0x0006, 0, 0x83E0, 0, 0, 0, 0, 3, 1);
            End(m, 1);
            Plot(m);
            bool ok = Dot(m, 0, 0) != 0 && Dot(m, 1, 0) != 0 && Dot(m, 2, 1) != 0 && Dot(m, 3, 1) != 0 && Dot(m, 2, 0) == 0 && Dot(m, 1, 1) == 0;
            Check(ok, "VDP1 line (0,0)-(3,1): one dot per step of the longer axis, (0,0) (1,0) (2,1) (3,1)");
        }
        {
            var m = Idle().Machine;
            m.Vdp1.DrawBuffer[30 * 512 + 30] = 0x801F;
            Cmd(m, 0, 0x0004, 0x0003, 0xFC00, 0, 0, 30, 30, 30, 30, 30, 30, 30, 30);
            // Gouraud: a red 16 dot shaded by (31, 16, 16) becomes red 31
            m.Vdp1.WriteVram16(0x05C03000, 0x421F); m.Vdp1.WriteVram16(0x05C03002, 0x421F);
            m.Vdp1.WriteVram16(0x05C03004, 0x421F); m.Vdp1.WriteVram16(0x05C03006, 0x421F);
            Cmd(m, 1, 0x0004, 0x0004, 0x8010, 0, 0, 40, 40, 40, 40, 40, 40, 40, 40);
            m.Vdp1.WriteVram16(0x05C00020 + 0x1C, 0x3000 >> 3);
            End(m, 2);
            Plot(m);
            Check(Dot(m, 30, 30) == 0xBC0F, $"VDP1 half-transparency: blue over red is half of each, BC0Fh ({Dot(m, 30, 30):X4})");
            Check(Dot(m, 40, 40) == 0x801F, $"VDP1 Gouraud: red 16 shaded by red 31 (others 16) is red 31, 801Fh ({Dot(m, 40, 40):X4})");
        }
        {
            var m = Idle().Machine;
            Cmd(m, 0, 0x0008, 0, 0, 0, 0, 0, 0, 0, 0, 3, 3);                   // user clipping (0,0)-(3,3)
            Cmd(m, 1, 0x000A, 0, 0, 0, 0, 100, 50);                            // local coordinates (100, 50)
            Cmd(m, 2, 0x0004, 0, 0x8001, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1);        // a dot at (1, 1) + local
            Cmd(m, 3, 0x000A, 0, 0, 0, 0, 0, 0);
            Cmd(m, 4, 0x0004, 0x0400, 0x8002, 0, 0, 0, 0, 7, 0, 7, 0, 0, 0);   // a row 0-7 drawn inside the user clip
            End(m, 5);
            Plot(m);
            Check(Dot(m, 101, 51) == 0x8001 && Dot(m, 1, 1) == 0, "VDP1 local coordinates: (1, 1) is drawn at (101, 51)");
            Check(Dot(m, 3, 0) == 0x8002 && Dot(m, 4, 0) == 0, "VDP1 user clipping: a row from 0 to 7 is drawn at 0-3 only");
        }
        {
            var core = Idle();
            var m = core.Machine;
            Cmd(m, 0, 0x0004, 0, 0x801F, 0, 0, 0, 0, 100, 0, 100, 100, 0, 100);
            End(m, 1);
            Run(m, 1000);
            Plot(m);
            Run(m, 100);
            bool busy = (m.Vdp1.ReadReg16(0x25D00010) & 2) == 0;
            m.Scu.Write32(0xA4, 0);
            Run(m, m.Vdp1.LastDots * 2 + 2000);
            bool done = (m.Vdp1.ReadReg16(0x25D00010) & 2) != 0 && (m.Scu.Ist & 1u << Scu.IrqSpriteEnd) != 0;
            Check(busy && done, $"VDP1 timing: drawing {m.Vdp1.LastDots} dots takes time (CEF clear just after the start, then set with the sprite draw end interrupt)");
            var drawn = m.Vdp1.DrawBuffer;
            m.Vdp1.DisplayBuffer[50 * 512 + 50] = 0x1234;
            m.Vdp1.WriteReg16(0x25D0000A, 0x80FF); // erase up to x 512, y 255
            m.Vdp1.VBlankIn(); // 1-cycle mode: the buffers change and the new drawing buffer is erased
            Check(ReferenceEquals(m.Vdp1.DisplayBuffer, drawn) && m.Vdp1.DisplayBuffer[50 * 512 + 50] == 0x801F && m.Vdp1.DrawBuffer[50 * 512 + 50] == 0,
                "VDP1 frame change: in the 1-cycle mode the drawn buffer is shown at V-blank and the other one erased for drawing");
        }
        foreach (bool vbe in new[] { true, false })
        {
            const uint table = 0x06000000;
            uint handler = 0;
            var core = Idle(asm =>
            {
                asm.Lit(1, table).W(LdcVbr(1))
                   .Lit(2, 0xFFFFFEE0).W(MovI(3, 1), MovWStore(3, 2)) // ICR: VECMD
                   .W(MovI(0, 0), LdcSr(0))
                   .W(Self, Nop);
                handler = asm.Here;
                asm.W(Rte, Nop);
            });
            var m = core.Machine;
            Poke32(m, table + 0x41 * 4, handler);
            m.Scu.Write32(0xA0, ~(1u << Scu.IrqVBlankOut) & 0xBFFF);
            m.RunFrame();
            int before = m.Vdp1.DrawIndex, atVBlankOut = -1;
            m.Vdp1.WriteReg16(0x25D00000, (ushort)(vbe ? 8 : 0)); // VBE: erase and change, else change
            m.Vdp1.WriteReg16(0x25D00002, 3); // written in V-blank after V-blank-in
            m.Master.InterruptTaken = v => { if (v == 0x41 && atVBlankOut < 0) atVBlankOut = m.Vdp1.DrawIndex; };
            m.RunFrame();
            m.Master.InterruptTaken = null;
            Check(atVBlankOut >= 0 && atVBlankOut != before,
                $"VDP1 manual {(vbe ? "erase and change" : "change")}: set during V-blank, the buffers change as it ends, by the V-blank-out interrupt ({before} then {atVBlankOut})");
        }
    }

    // ------------------------------------------------------------------ CD block

    static CdImage TestDisc()
    {
        var img = new byte[32 * 2048];
        "SEGA SEGASATURN "u8.CopyTo(img);
        for (int s = 1; s < 32; s++) img.AsSpan(s * 2048, 2048).Fill((byte)s);
        return CdImage.FromIso("saturntest.iso", new MemoryStream(img));
    }

    static ushort[] Cd(SaturnBus m, ushort cr1, ushort cr2 = 0, ushort cr3 = 0, ushort cr4 = 0)
    {
        var cd = m.Cd;
        cd.Write16(0x25890008, unchecked((ushort)~CdBlock.Cmok));
        cd.Write16(0x25890018, cr1); cd.Write16(0x2589001C, cr2); cd.Write16(0x25890020, cr3); cd.Write16(0x25890024, cr4);
        for (int i = 0; i < 100 && (cd.Read16(0x25890008) & CdBlock.Cmok) == 0; i++) Run(m, 500);
        return [cd.Read16(0x25890018), cd.Read16(0x2589001C), cd.Read16(0x25890020), cd.Read16(0x25890024)];
    }

    static void CdChecks()
    {
        var core = Idle();
        var m = core.Machine;
        using var disc = TestDisc();
        core.InsertTestDisc(disc);
        var cd = m.Cd;
        var r = Cd(m, 0x0000);
        Check((r[0] >> 8 & 0x0F) == CdBlock.StatusPause && (cd.Hirq & CdBlock.Cmok) != 0, $"CD block: Get status answers paused with CMOK (CR1 {r[0]:X4})");
        r = Cd(m, 0x0200);
        var toc = new ushort[204];
        for (int i = 0; i < 204; i++) toc[i] = cd.Read16(0x25818000);
        r = Cd(m, 0x0600);
        Check(toc[0] == 0x4100 && toc[1] == 150 && toc[2] == 0xFFFF && toc[198] == 0x4101 && toc[202] == 0x4100 && toc[203] == 182 && r[1] == 204,
            $"CD block: Get TOC through the data port: track 1 data at FAD 150, first track 1, lead-out at FAD 182; End data transfer counts 204 words ({toc[0]:X4} {toc[1]} {toc[198]:X4} {toc[203]})");
        Cd(m, 0x48FC);                          // reset every selector
        Cd(m, 0x3000, 0, 0x0000);               // the drive to filter 0 (its true output: partition 0)
        Cd(m, 0x1080, 160, 0x0080, 4);          // play FAD 160, 4 sectors
        Run(m, m.ClockHz / 10);
        r = Cd(m, 0x5100, 0, 0x0000);
        Check(r[3] == 4 && (cd.Hirq & CdBlock.Pend) != 0 && cd.Status == CdBlock.StatusPause,
            $"CD block: Play FAD 160 for 4 sectors puts 4 sectors in partition 0, then PEND and paused (count {r[3]}, status {cd.Status})");
        r = Cd(m, 0x6100, 0, 0x0000, 2);
        var data = new ushort[2048];
        for (int i = 0; i < 2048; i++) data[i] = cd.Read16(0x25818000);
        r = Cd(m, 0x0600);
        Check(data[0] == 0x0A0A && data[1023] == 0x0A0A && data[1024] == 0x0B0B && r[1] == 2048,
            $"CD block: Get sector data of 2 sectors gives the 2048-byte user data of LBA 10 and 11 ({data[0]:X4} {data[1024]:X4}, {r[1]} words)");
        Cd(m, 0x6300, 0, 0x0000, 2);
        for (int i = 0; i < 2048; i++) cd.Read16(0x25818000);
        Cd(m, 0x0600);
        r = Cd(m, 0x5100, 0, 0x0000);
        var info = Cd(m, 0x5400, 0, 0x0000);
        Check(r[3] == 2 && info[1] == 162, $"CD block: Get then delete leaves 2 sectors, the first now FAD 162 (Get sector info: {info[1]})");
        Cd(m, 0x6003, 0xFF00);                  // get size 2352
        Cd(m, 0x6100, 0, 0x0000, 1);
        ushort sync = cd.Read16(0x25818000);
        Cd(m, 0x0600);
        Check(sync == 0x00FF, $"CD block: with the sector length 2352 a sector starts with its sync pattern ({sync:X4})");
        Cd(m, 0xE000, 0);
        r = Cd(m, 0xE100, 0);
        Check(r[1] == 4, $"CD block: authentication reports a Saturn disc (4) for a disc with the Saturn header (CR2 {r[1]})");
        r = Cd(m, 0x7000);
        Check(r[0] >> 8 == CdBlock.Reject, $"CD block: a command it does not have is rejected (CR1 {r[0]:X4})");
        core.InsertTestDisc(null);
    }

    // ------------------------------------------------------------------ SCSP and the 68EC000

    static void Ram68(SaturnBus m, uint a, params ushort[] words)
    {
        for (int i = 0; i < words.Length; i++) m.Scsp.WriteRam16(0x25A00000u + a + (uint)i * 2, words[i]);
    }

    static void SoundChecks()
    {
        {
            var core = Idle();
            var m = core.Machine;
            // vectors: stack 7FFF0h, reset 1000h; level 2's autovector (26) to 1100h
            Ram68(m, 0, 0x0007, 0xFFF0, 0x0000, 0x1000);
            Ram68(m, 26 * 4, 0x0000, 0x1100);
            Ram68(m, 0x1000, 0x46FC, 0x2000,                     // move #$2000,sr
                0x33FC, 0x1234, 0x0000, 0x2000,                  // move.w #$1234,$2000
                0x60FE);                                         // bra *
            Ram68(m, 0x1100, 0x5278, 0x2002,                     // addq.w #1,$2002.w
                0x33FC, 0x0040, 0x0010, 0x0422,                  // move.w #$40,$100422 (SCIRE: timer A)
                0x4E73);                                         // rte
            var s = m.Scsp;
            s.WriteReg16(0x25B0041E, 0x0040);  // SCIEB: timer A
            s.WriteReg16(0x25B00426, 0x0040);  // SCILV1: timer A at level 2
            s.WriteReg16(0x25B00418, 0x00F0);  // timer A from F0h, every sample
            Smpc(m, SaturnCore.Smpc.Sndon);
            Run(m, 20000);
            Run(m, m.ClockHz / 20);
            ushort w = s.ReadRam16(0x25A02000), n = s.ReadRam16(0x25A02002);
            Check(s.CpuRunning && w == 0x1234, $"SCSP: SNDON starts the 68EC000 from sound RAM's vectors and its program writes 1234h ({w:X4})");
            // timer A: first after 16 samples, then every 256: about 9 in 1/20 s (2205 samples)
            Check(n is >= 8 and <= 10, $"SCSP: timer A interrupts the 68EC000 at level 2 through SCILV ({n} times in 1/20 s, 8-10 expected)");
            // SNDOFF then SNDON resets the 68EC000: it starts again from the reset vector
            Ram68(m, 4, 0x0000, 0x1200);
            Ram68(m, 0x1200, 0x33FC, 0x5678, 0x0000, 0x2004, 0x60FE); // move.w #$5678,$2004; bra *
            Smpc(m, SaturnCore.Smpc.Sndoff);
            Run(m, 20000);
            Smpc(m, SaturnCore.Smpc.Sndon);
            Run(m, 20000);
            Run(m, m.ClockHz / 100);
            Check(s.ReadRam16(0x25A02004) == 0x5678, "SCSP: SNDOFF then SNDON resets the 68EC000, which starts again at its reset vector");
        }
        {
            var core = Idle();
            var m = core.Machine;
            var s = m.Scsp;
            // a square wave of 16 samples (8 high, 8 low) at 10000h, looped
            for (int i = 0; i < 16; i++) s.WriteRam16(0x25A10000u + (uint)i * 2, (ushort)(i < 8 ? 16000 : -16000));
            s.WriteReg16(0x25B00400, 0x000F);     // master volume
            s.WriteReg16(0x25B00002, 0x0000);     // SA 10000h (bits 15-0)
            s.WriteReg16(0x25B00004, 0);          // LSA
            s.WriteReg16(0x25B00006, 16);         // LEA
            s.WriteReg16(0x25B00008, 0x001F);     // AR 31
            s.WriteReg16(0x25B0000A, 0x3C1F);     // KRS off, RR 31
            s.WriteReg16(0x25B0000C, 0);          // TL 0
            s.WriteReg16(0x25B00010, 0);          // OCT 0, FNS 0: one sample a sample
            s.WriteReg16(0x25B00016, 0xE000);     // DISDL 7, centre
            s.WriteReg16(0x25B00000, 0x1821);     // KYONEX, KYONB, loop forward, SA 1xxxxh
            s.OutRead = s.OutWrite;
            Run(m, m.ClockHz / 100);
            s.CatchUp(); // the machine catches the SCSP up once a line in RunFrame; RunTo does not
            var left = new List<int>();
            for (int i = s.OutRead; i != s.OutWrite; i = (i + 2) % s.Out.Length) left.Add(s.Out[i]);
            int max = left.Count > 0 ? left.Max() : 0, min = left.Count > 0 ? left.Min() : 0;
            // runs of one sign are 8 samples long (the first and last may be cut)
            var runs = new List<int>();
            int run = 0;
            for (int i = 1; i < left.Count; i++)
            {
                run++;
                if (Math.Sign(left[i]) != Math.Sign(left[i - 1])) { runs.Add(run); run = 0; }
            }
            bool eight = runs.Count > 4 && runs.Skip(1).All(x => x == 8);
            Check(max == 16000 && min == -16000 && eight,
                $"SCSP slot: a looped 16-bit square of 16 samples at pitch 1.0, full level, plays at 16000 / -16000 changing sign every 8 samples (max {max}, min {min}, {runs.Count} runs)");
        }
    }

    // ------------------------------------------------------------------ states

    static Saturn Busy()
    {
        // count in work RAM and write the count to VDP2 VRAM, forever; the sound CPU counts in sound RAM; NBG0 on
        var asm = new Sh2Asm(Code);
        asm.Lit(1, 0x06003000).Lit(2, 0x25E00000);
        asm.W(MovLLoad(1, 3), AddI(3, 1), MovLStore(3, 1), MovLStore(3, 2), 0xAFFA, Nop); // back to the load
        var core = new Saturn();
        core.LoadProgram(asm.Build(), Code, Code, m =>
        {
            Ram68(m, 0, 0x0007, 0xFFF0, 0x0000, 0x1000);
            Ram68(m, 0x1000, 0x5279, 0x0000, 0x2000, 0x60F8); // addq.w #1,$2000.l; bra back
            Smpc(m, SaturnCore.Smpc.Sndon);
            Nbg0Setup(m);
        });
        return core;
    }

    static void StateChecks()
    {
        var a = Busy();
        for (int f = 0; f < 10; f++) a.RunFrame();
        var state = a.SaveState();
        for (int f = 0; f < 20; f++) a.RunFrame();
        uint h1 = a.StateHash();
        ushort snd1 = a.Machine.Scsp.ReadRam16(0x25A02000);
        a.LoadState(state);
        bool consistent = a.Machine.IsConsistent();
        for (int f = 0; f < 20; f++) a.RunFrame();
        uint h2 = a.StateHash();
        ushort snd2 = a.Machine.Scsp.ReadRam16(0x25A02000);
        Check(consistent && h1 == h2 && snd1 == snd2 && snd1 != 0,
            $"Saturn state: save, 20 frames, load, 20 frames again ends the same (hash {h1:X8} / {h2:X8}, sound CPU count {snd1} / {snd2})");
        var b = Busy();
        for (int f = 0; f < 30; f++) b.RunFrame();
        Check(b.StateHash() == h1, $"Saturn determinism: a second machine from power on reaches the same state after 30 frames ({b.StateHash():X8})");
        b.PowerOn();
        bool reset = b.Frames == 0;
        for (int f = 0; f < 30; f++) b.RunFrame();
        Check(reset && b.StateHash() == h1, "Saturn power cycle: power on goes back to the boot state and replays the same 30 frames");
    }
}
