using System.Collections.Concurrent;
using System.Diagnostics;
using NesCore.Systems;
using PmCore;

// pmtest [--part cpu|games|state] [--roms dir] [--shots dir] [--frames n] [--jobs n] [--json <compat data file>]
//   The Pokémon Mini core: CPU instruction checks (tiny programs assembled into a test cartridge and run on the built-in BIOS;
//   expectations from the pokemon-mini.net instruction set and the S1C88 core CPU manual), a sweep of the No-Intro set (read in
//   place from the zips; per game ok / blank / static / exception, a PNG of the last frame), determinism, save state and raw
//   state round trips and a rewind-style replay.
static class PmTest
{
    const string DefaultSet = @"X:\Emulators\Roms\Nintendo - Pokemon Mini";

    public static int Run(string[] a)
    {
        string? part = null, roms = null, shots = null, json = null;
        int frames = 3000, jobs = 2;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--roms": roms = a[++i]; break;
                case "--shots": shots = a[++i]; break;
                case "--json": json = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--jobs": jobs = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
            }
        }
        roms ??= Environment.GetEnvironmentVariable("NES_ROMSETS") is { } r ? Path.Combine(r, "Nintendo - Pokemon Mini") : DefaultSet;
        int fails = 0;
        if (part is null or "cpu") fails += CpuChecks();
        if (part is null or "state") fails += StateChecks(roms);
        if (part is null or "games") fails += Sweep(roms, shots, frames, jobs, json);
        Console.WriteLine(fails == 0 ? "pmtest: all passed" : $"pmtest: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>The scripted input of the sweep and the baseline: A for 5 frames every 120 from frame 200, C for 5 frames
    /// between, and Right now and then.</summary>
    public static ushort ScriptedInput(int f)
    {
        int t = f % 120;
        ushort b = 0;
        if (f >= 200 && t < 5) b |= PmInputLayout.A;
        if (f >= 200 && t is >= 60 and < 65) b |= PmInputLayout.C;
        if (f >= 400 && f % 300 is >= 150 and < 160) b |= PmInputLayout.Right;
        return b;
    }

    /// <summary>The .min image in a file or zip (read in memory).</summary>
    public static byte[] ReadRom(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (!RomFiles.IsZip(file)) return file;
        return RomFiles.ExtractRom(file, Path.GetFileName(path), RomFiles.PokemonMiniExtensions).Data;
    }

    // ---------------------------------------------------------------- assembler

    /// <summary>Bytes of a test cartridge (128 KiB, so the code and data banks can be tested), assembled from <see cref="Origin"/>.
    /// Relative branches: target = address of the displacement's last byte + displacement (the S1C88's PC - 1 + rr).</summary>
    sealed class Asm
    {
        public const int Origin = 0x2300;
        public readonly byte[] Rom = new byte[0x20000];
        public int Here = Origin;

        public Asm() => Array.Fill(Rom, (byte)0xFF);

        public void B(params int[] bytes) { foreach (int v in bytes) Rom[Here++] = (byte)v; }

        /// <summary>A 2-byte branch (or a CE-page one after its CEh) to <paramref name="target"/>.</summary>
        public void Short(int op, int target) { B(op); int d = target - Here; B(d); }

        /// <summary>A 3-byte branch to <paramref name="target"/>.</summary>
        public void Long(int op, int target) { B(op); int d = target - Here - 1; B(d, d >> 8); }

        /// <summary>A forward 2-byte branch; <see cref="Land"/> its result where it goes.</summary>
        public int Fwd(int op) { B(op, 0); return Here - 1; }

        public void Land(int at) => Rom[at] = (byte)(Here - at);
    }

    /// <summary>Puts <paramref name="body"/> after a cartridge header whose reset entry (2102h) jumps to it, ends it with HALT
    /// and runs it on the built-in BIOS by stepping the CPU alone until it halts.</summary>
    static Pm RunProgram(Action<Asm> body, Action<Asm>? data = null)
    {
        var pm = Build(body, data);
        for (int i = 0; i < 200_000 && !pm.Cpu.Halted; i++) pm.Cpu.Step();
        if (!pm.Cpu.Halted) Check("program halts", false, $"pc {pm.Cpu.PhysicalPC:X6}");
        return pm;
    }

    static Pm Build(Action<Asm> body, Action<Asm>? data)
    {
        var s = new Asm();
        body(s);
        s.B(0xCE, 0xAE); // HALT
        s.Short(0xF1, s.Here - 2);
        s.Rom[0x2100] = (byte)'M';
        s.Rom[0x2101] = (byte)'N';
        int here = s.Here;
        s.Here = 0x2102;
        s.Long(0xF3, Asm.Origin);
        s.Here = here;
        data?.Invoke(s);
        var pm = new Pm { DiscardOutput = true };
        pm.Load(s.Rom);
        return pm;
    }

    static int _checks, _failed;

    static void Check(string name, bool ok, string detail = "")
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"  FAIL {name} {detail}");
    }

    static void Expect(string name, int got, int want) => Check(name, got == want, $"got {got:X} want {want:X}");

    const int Z = Minx.FlagZ, C = Minx.FlagC, V = Minx.FlagV, N = Minx.FlagN;

    static void Flags(string name, Pm pm, int want, int mask = Z | C | V | N) =>
        Check(name + " flags", (pm.Cpu.SC & mask) == want, $"sc {pm.Cpu.SC:X2} want {want:X} in {mask:X}");

    /// <summary>A = <paramref name="a"/>, then the ALU row <paramref name="op"/> (00h-3Fh with #nn) with <paramref name="n"/>,
    /// after the SC flags <paramref name="sc"/> (the interrupt level stays 3).</summary>
    static Pm Alu(int op, int a, int n, int sc = 0) => RunProgram(s => { s.B(0x9F, 0xC0 | sc, 0xB0, a, op, n); });

    static Pm Ce(int op, int a, int sc = 0) => RunProgram(s => { s.B(0x9F, 0xC0 | sc, 0xB0, a, 0xCE, op); });

    /// <summary>The S1C88's JRS / CARS conditions of the CEh page (LT LE GT GE V NV P M, then F0-F3 and NF0-NF3, the customise
    /// flags reading 0) re-stated from the manual.</summary>
    static bool Condition(int c, int sc)
    {
        bool z = (sc & Z) != 0, v = (sc & V) != 0, n = (sc & N) != 0;
        return c switch
        {
            0 => n ^ v, 1 => (n ^ v) | z, 2 => !(n ^ v) && !z, 3 => !(n ^ v), 4 => v, 5 => !v, 6 => !n, 7 => n,
            < 12 => false, _ => true,
        };
    }

    static int CpuChecks()
    {
        _checks = _failed = 0;
        var sw = Stopwatch.StartNew();
        Pm p;

        // ---- reset and the BIOS hand-over
        p = RunProgram(_ => { });
        Expect("entry sp", p.Cpu.SP, 0x2000); Expect("entry sc", p.Cpu.SC, 0xC0); Expect("entry nb", p.Cpu.NB, 0); Expect("entry cb", p.Cpu.CB, 0);
        Expect("entry ep", p.Cpu.EP, 0); Expect("entry xp", p.Cpu.XP, 0); Expect("entry yp", p.Cpu.YP, 0);

        // ---- 8-bit arithmetic (binary)
        p = Alu(0x02, 0x7F, 0x01); Expect("add", p.Cpu.A, 0x80); Flags("add overflow", p, N | V);
        p = Alu(0x02, 0xFF, 0x01); Expect("add carry", p.Cpu.A, 0x00); Flags("add carry", p, Z | C);
        p = Alu(0x0A, 0x10, 0x05, C); Expect("adc", p.Cpu.A, 0x16); Flags("adc", p, 0);
        p = Alu(0x12, 0x00, 0x01); Expect("sub borrow", p.Cpu.A, 0xFF); Flags("sub borrow", p, N | C);
        p = Alu(0x12, 0x80, 0x01); Expect("sub overflow", p.Cpu.A, 0x7F); Flags("sub overflow", p, V);
        p = Alu(0x1A, 0x10, 0x05, C); Expect("sbc", p.Cpu.A, 0x0A); Flags("sbc", p, 0);
        p = Alu(0x32, 0x05, 0x05); Expect("cp keeps a", p.Cpu.A, 0x05); Flags("cp equal", p, Z);
        p = Alu(0x32, 0x03, 0x05); Flags("cp less", p, N | C);
        p = Alu(0x32, 0x40, 0x01, Minx.FlagD); Flags("cp is binary in decimal mode", p, 0);
        p = Alu(0x22, 0xF0, 0x0F); Expect("and", p.Cpu.A, 0); Flags("and", p, Z, Z | N);
        p = Alu(0x2A, 0x80, 0x01); Expect("or", p.Cpu.A, 0x81); Flags("or", p, N, Z | N);
        p = Alu(0x3A, 0xFF, 0xFF); Expect("xor", p.Cpu.A, 0); Flags("xor", p, Z, Z | N);
        p = Alu(0x22, 0xFF, 0x80, C | V); Flags("logic keeps c and v", p, N | C | V);
        p = RunProgram(s => s.B(0xB0, 0x30, 0xB1, 0x12, 0x01)); Expect("add a, b", p.Cpu.A, 0x42);
        p = RunProgram(s => s.B(0xC5, 0x00, 0x15, 0xB5, 0x21, 0xB0, 0x01, 0x03)); Expect("add a, [hl]", p.Cpu.A, 0x22);
        p = RunProgram(s => s.B(0xC5, 0x00, 0x15, 0xB5, 0x21, 0xB0, 0x01, 0xCE, 0x04)); Expect("add [hl], a", p.Peek(0x1500), 0x22);

        // ---- decimal and unpacked modes (the manual's examples)
        p = RunProgram(s => s.B(0x9D, 0x10, 0xB0, 0x55, 0xB1, 0x28, 0x01)); Expect("decimal add", p.Cpu.A, 0x83); Flags("decimal add", p, 0);
        p = RunProgram(s => s.B(0x9D, 0x10, 0xB0, 0x74, 0xB1, 0x98, 0x01)); Expect("decimal add carry", p.Cpu.A, 0x72); Flags("decimal add carry", p, C);
        p = RunProgram(s => s.B(0x9D, 0x10, 0xB0, 0x55, 0xB1, 0x55, 0x11)); Expect("decimal sub zero", p.Cpu.A, 0x00); Flags("decimal sub zero", p, Z);
        p = RunProgram(s => s.B(0x9D, 0x10, 0xB0, 0x55, 0xB1, 0x28, 0x11)); Expect("decimal sub", p.Cpu.A, 0x27); Flags("decimal sub", p, 0);
        p = RunProgram(s => s.B(0x9D, 0x10, 0xB0, 0x74, 0xB1, 0x98, 0x11)); Expect("decimal sub borrow", p.Cpu.A, 0x76); Flags("decimal sub borrow", p, C);
        p = Alu(0x02, 0x37, 0x05, Minx.FlagU); Expect("unpacked add", p.Cpu.A, 0x0C); Flags("unpacked add", p, N | V);
        p = Alu(0x02, 0xAF, 0x51, Minx.FlagU); Expect("unpacked add carry", p.Cpu.A, 0x00); Flags("unpacked add carry", p, Z | C);

        // ---- increment, decrement, 16-bit arithmetic
        p = RunProgram(s => s.B(0x9F, 0xC0 | C, 0xB0, 0xFF, 0x80)); Expect("inc", p.Cpu.A, 0); Flags("inc sets z only", p, Z | C);
        p = RunProgram(s => s.B(0xB1, 0x01, 0x89)); Expect("dec b", p.Cpu.B, 0); Flags("dec", p, Z);
        p = RunProgram(s => s.B(0xC4, 0xFF, 0xFF, 0x90)); Expect("inc ba", p.Cpu.BA, 0); Flags("inc ba", p, Z);
        p = RunProgram(s => s.B(0xC6, 0x00, 0x00, 0x9A)); Expect("dec ix", p.Cpu.IX, 0xFFFF); Flags("dec ix", p, 0);
        p = RunProgram(s => s.B(0xC4, 0xFF, 0x7F, 0xC0, 0x01, 0x00)); Expect("add ba, #", p.Cpu.BA, 0x8000); Flags("add ba overflow", p, N | V);
        p = RunProgram(s => s.B(0xC4, 0x00, 0x00, 0xD0, 0x01, 0x00)); Expect("sub ba, #", p.Cpu.BA, 0xFFFF); Flags("sub ba borrow", p, N | C);
        p = RunProgram(s => s.B(0xC5, 0x34, 0x12, 0xD5, 0x34, 0x12)); Expect("cp hl keeps", p.Cpu.HL, 0x1234); Flags("cp hl", p, Z);
        p = RunProgram(s => s.B(0xC4, 0x34, 0x12, 0xC5, 0x11, 0x11, 0xCF, 0x01)); Expect("add ba, hl", p.Cpu.BA, 0x2345);
        p = RunProgram(s => s.B(0x9F, 0xC0 | C, 0xC4, 0x00, 0x00, 0xCF, 0x60, 0x01, 0x00)); Expect("adc ba, #", p.Cpu.BA, 2);
        p = RunProgram(s => s.B(0xC5, 0x00, 0x10, 0xCF, 0x2B, 0xCF, 0xFA)); Check("sub hl, iy / ld ix, sp", p.Cpu.IX == 0x2000);
        p = RunProgram(s => s.B(0xC6, 0xFE, 0xFF, 0xC4, 0x03, 0x00, 0xCF, 0x40)); Expect("add ix, ba", p.Cpu.IX, 1); Flags("add ix, ba", p, C);

        // ---- logic and bit operations
        p = RunProgram(s => s.B(0xB0, 0xF0, 0x96, 0x0F)); Expect("bit keeps a", p.Cpu.A, 0xF0); Flags("bit", p, Z, Z);
        p = Ce(0xA0, 0x0F); Expect("cpl", p.Cpu.A, 0xF0); Flags("cpl", p, N, Z | N);
        p = Ce(0xA4, 0x01); Expect("neg", p.Cpu.A, 0xFF); Flags("neg", p, N | C);
        p = Ce(0xA4, 0x00); Expect("neg 0", p.Cpu.A, 0x00); Flags("neg 0", p, Z, Z | C);
        p = Ce(0xA8, 0x80); Expect("sep negative", p.Cpu.B, 0xFF);
        p = Ce(0xA8, 0x7F); Expect("sep positive", p.Cpu.B, 0x00);
        p = RunProgram(s => s.B(0xB0, 0x03, 0xB1, 0x05, 0xDE)); Expect("pack", p.Cpu.A, 0x53);
        p = RunProgram(s => s.B(0xB0, 0xA7, 0xDF)); Expect("upck a", p.Cpu.A, 0x07); Expect("upck b", p.Cpu.B, 0x0A);
        p = RunProgram(s => s.B(0xB0, 0x12, 0xF6)); Expect("swap a", p.Cpu.A, 0x21);
        p = RunProgram(s => s.B(0xC5, 0x00, 0x15, 0xB5, 0xC3, 0xF7)); Expect("swap [hl]", p.Peek(0x1500), 0x3C);
        p = RunProgram(s => s.B(0xB1, 0xF0, 0xCE, 0xB0, 0x3C, 0xB2, 0x01, 0xCE, 0xB5, 0x80, 0xB3, 0xFF, 0xCE, 0xBA, 0x0F));
        Expect("and b, #", p.Cpu.B, 0x30); Expect("or l, #", p.Cpu.L, 0x81); Expect("xor h, #", p.Cpu.H, 0xF0);
        p = RunProgram(s => s.B(0xB1, 0x10, 0xCE, 0xBC, 0x10)); Flags("cp b, #", p, Z);
        p = RunProgram(s => s.B(0xB4, 0x15, 0xDD, 0x20, 0xF0, 0xD8, 0x20, 0x3C, 0xD9, 0x20, 0x01, 0xDA, 0x20, 0xFF));
        Expect("and/or/xor [br:ll], #", p.Peek(0x1520), 0xCE);

        // ---- shifts and rotates
        p = Ce(0x80, 0x40); Expect("sla", p.Cpu.A, 0x80); Flags("sla", p, N | V);
        p = Ce(0x80, 0x80); Expect("sla out", p.Cpu.A, 0x00); Flags("sla out", p, Z | C | V);
        p = Ce(0x84, 0x81); Expect("sll", p.Cpu.A, 0x02); Flags("sll", p, C, Z | C | N);
        p = Ce(0x88, 0x81); Expect("sra", p.Cpu.A, 0xC0); Flags("sra", p, N | C);
        p = Ce(0x8C, 0x01); Expect("srl", p.Cpu.A, 0x00); Flags("srl", p, Z | C, Z | C | N);
        p = Ce(0x90, 0x80, C); Expect("rl", p.Cpu.A, 0x01); Flags("rl", p, C, Z | C | N);
        p = Ce(0x94, 0x81); Expect("rlc", p.Cpu.A, 0x03); Flags("rlc", p, C, Z | C | N);
        p = Ce(0x98, 0x01); Expect("rr", p.Cpu.A, 0x00); Flags("rr", p, Z | C, Z | C | N);
        p = Ce(0x9C, 0x01); Expect("rrc", p.Cpu.A, 0x80); Flags("rrc", p, N | C, Z | C | N);
        p = RunProgram(s => s.B(0xB1, 0x01, 0xCE, 0x81)); Expect("sla b", p.Cpu.B, 0x02);
        p = RunProgram(s => s.B(0xC5, 0x00, 0x15, 0xB5, 0x02, 0xCE, 0x8F)); Expect("srl [hl]", p.Peek(0x1500), 0x01);

        // ---- multiply and divide
        p = RunProgram(s => s.B(0xB2, 0x10, 0xB0, 0x20, 0xCE, 0xD8)); Expect("mlt", p.Cpu.HL, 0x0200); Flags("mlt", p, 0);
        p = RunProgram(s => s.B(0xB2, 0xFF, 0xB0, 0xFF, 0xCE, 0xD8)); Expect("mlt big", p.Cpu.HL, 0xFE01); Flags("mlt big", p, N);
        p = RunProgram(s => s.B(0xB2, 0x00, 0xB0, 0x20, 0xCE, 0xD8)); Expect("mlt zero", p.Cpu.HL, 0); Flags("mlt zero", p, Z);
        p = RunProgram(s => s.B(0xC5, 0xE8, 0x03, 0xB0, 0x07, 0xCE, 0xD9)); Expect("div quotient", p.Cpu.L, 142); Expect("div remainder", p.Cpu.H, 6);
        p = RunProgram(s => s.B(0xC5, 0x00, 0x10, 0xB0, 0x01, 0xCE, 0xD9)); Expect("div overflow keeps hl", p.Cpu.HL, 0x1000); Flags("div overflow", p, N | V, N | V);
        p = RunProgram(s => s.B(0xC5, 0x34, 0x12, 0xB0, 0x00, 0xCE, 0xD9, 0xB1, 0x99));
        Expect("div by zero keeps hl", p.Cpu.HL, 0x1234); Expect("div by zero returns through the bios", p.Cpu.B, 0x99); Expect("div by zero stack", p.Cpu.SP, 0x2000);

        // ---- loads and stores with each addressing mode
        p = RunProgram(s => s.B(0xC5, 0x00, 0x15, 0xB5, 0x5A, 0x45)); Expect("ld [hl], # / ld a, [hl]", p.Cpu.A, 0x5A); Expect("[hl] in ram", p.Peek(0x1500), 0x5A);
        p = RunProgram(s => s.B(0xB4, 0x15, 0xB0, 0x77, 0x78, 0x20, 0xB1, 0x00, 0x4C, 0x20)); Expect("ld [br:ll]", p.Cpu.B, 0x77); Expect("[br:ll] in ram", p.Peek(0x1520), 0x77);
        p = RunProgram(s => s.B(0xB0, 0x66, 0xCE, 0xD4, 0x30, 0x15, 0xCE, 0xD1, 0x30, 0x15)); Expect("ld [hhll]", p.Cpu.B, 0x66); Expect("[hhll] in ram", p.Peek(0x1530), 0x66);
        p = RunProgram(s => s.B(0xC6, 0x40, 0x15, 0xB0, 0x11, 0x60, 0xB0, 0x00, 0x46)); Expect("ld [ix]", p.Cpu.A, 0x11); Expect("[ix] in ram", p.Peek(0x1540), 0x11);
        p = RunProgram(s => s.B(0xC7, 0x50, 0x15, 0xB0, 0x22, 0x70, 0xB0, 0x00, 0x47)); Expect("ld [iy]", p.Cpu.A, 0x22);
        p = RunProgram(s => s.B(0xC6, 0x40, 0x15, 0xB0, 0x33, 0xCE, 0x44, 0x05, 0xCE, 0x48, 0x05)); Expect("ld [ix+dd]", p.Cpu.B, 0x33); Expect("[ix+dd] in ram", p.Peek(0x1545), 0x33);
        p = RunProgram(s => s.B(0xC6, 0x40, 0x15, 0xB0, 0x5C, 0xCE, 0x44, 0xFF)); Expect("[ix-1]", p.Peek(0x153F), 0x5C);
        p = RunProgram(s => s.B(0xC7, 0x50, 0x15, 0xB2, 0x03, 0xB0, 0x44, 0xCE, 0x47, 0xCE, 0x5B)); Expect("ld [iy+l]", p.Cpu.H, 0x44); Expect("[iy+l] in ram", p.Peek(0x1553), 0x44);
        p = RunProgram(s => s.B(0xC6, 0x40, 0x15, 0xB0, 0x9A, 0x60, 0xC5, 0x00, 0x16, 0xCE, 0x62)); Expect("ld [hl], [ix+l]", p.Peek(0x1600), 0x9A);
        p = RunProgram(s => s.B(0xC5, 0x00, 0x15, 0xB5, 0x12, 0xC6, 0x10, 0x15, 0x65)); Expect("ld [ix], [hl]", p.Peek(0x1510), 0x12);
        p = RunProgram(s => s.B(0xCE, 0xC5, 0x01, 0xC5, 0x45, 0x23, 0x45), s => s.Rom[0x12345] = 0xA7); Expect("ep pages [hl]", p.Cpu.A, 0xA7);
        p = RunProgram(s => s.B(0xCE, 0xC6, 0x01, 0xC6, 0x46, 0x23, 0x46), s => s.Rom[0x12346] = 0xB8); Expect("xp pages [ix]", p.Cpu.A, 0xB8);
        p = RunProgram(s => s.B(0xCE, 0xC7, 0x01, 0xC7, 0x47, 0x23, 0x47), s => s.Rom[0x12347] = 0xC9); Expect("yp pages [iy]", p.Cpu.A, 0xC9);
        p = RunProgram(s => s.B(0xCE, 0xC5, 0x01, 0xCE, 0xD0, 0x48, 0x23), s => s.Rom[0x12348] = 0xDA); Expect("ep pages [hhll]", p.Cpu.A, 0xDA);
        p = RunProgram(s => s.B(0xCE, 0xC5, 0x01, 0xB4, 0x23, 0x44, 0x49), s => s.Rom[0x12349] = 0xEB); Expect("ep pages [br:ll]", p.Cpu.A, 0xEB);
        p = RunProgram(s => s.B(0xC4, 0xCD, 0xAB, 0xBC, 0x60, 0x15, 0xB9, 0x60, 0x15)); Expect("16-bit store / load", p.Cpu.HL, 0xABCD); Expect("little-endian", p.Peek(0x1560), 0xCD);
        p = RunProgram(s => s.B(0xC5, 0x70, 0x15, 0xC4, 0x22, 0x11, 0xCF, 0xC4, 0xCF, 0xC2)); Expect("ld [hl], ba / ld ix, [hl]", p.Cpu.IX, 0x1122);
        p = RunProgram(s => s.B(0xC4, 0x34, 0x12, 0xCF, 0xE4)); Expect("ld hl, ba", p.Cpu.HL, 0x1234);
        p = RunProgram(s => s.B(0xC4, 0x11, 0x11, 0xC5, 0x22, 0x22, 0xC8)); Expect("ex ba, hl", p.Cpu.BA, 0x2222); Expect("ex hl, ba", p.Cpu.HL, 0x1111);
        p = RunProgram(s => s.B(0xB0, 0x01, 0xB1, 0x02, 0xCC)); Expect("ex a, b", p.Cpu.A, 0x02);
        int pcAt = 0;
        p = RunProgram(s => { pcAt = s.Here; s.B(0xCF, 0xF5); }); Expect("ld hl, pc", p.Cpu.HL, pcAt + 2);
        p = RunProgram(s => s.B(0xB0, 0x5A, 0xCE, 0xC2, 0xCE, 0xC0)); Expect("ld br, a / ld a, br", p.Cpu.BR, 0x5A);
        p = RunProgram(s => s.B(0xB0, 0x03, 0xCE, 0xCD, 0xCE, 0xC9)); Expect("ld ep, a / ld a, ep", p.Cpu.EP, 0x03);

        // ---- stack
        p = RunProgram(s => s.B(0xC4, 0x34, 0x12, 0xA0, 0xA9)); Expect("push ba / pop hl", p.Cpu.HL, 0x1234); Expect("stack balanced", p.Cpu.SP, 0x2000);
        p = RunProgram(s => s.B(0xC4, 0x34, 0x12, 0xA0, 0xCF, 0xF8)); Expect("push predecrements", p.Cpu.BA, 0x1FFE); Expect("push order", p.Peek(0x1FFE), 0x34);
        p = RunProgram(s => s.B(0xC4, 0x99, 0x88, 0xA0, 0xCF, 0x71, 0x00)); Expect("ld hl, [sp+dd]", p.Cpu.HL, 0x8899);
        p = RunProgram(s => s.B(0xC4, 0x11, 0x11, 0xC5, 0x22, 0x22, 0xC6, 0x33, 0x33, 0xC7, 0x44, 0x44, 0xB4, 0x55, 0xCF, 0xB8,
            0xC4, 0, 0, 0xC5, 0, 0, 0xC6, 0, 0, 0xC7, 0, 0, 0xB4, 0, 0xCF, 0xBC));
        Expect("pop all ba", p.Cpu.BA, 0x1111); Expect("pop all hl", p.Cpu.HL, 0x2222); Expect("pop all ix", p.Cpu.IX, 0x3333);
        Expect("pop all iy", p.Cpu.IY, 0x4444); Expect("pop all br", p.Cpu.BR, 0x55); Expect("push all / pop all balanced", p.Cpu.SP, 0x2000);
        p = RunProgram(s => s.B(0xB0, 0x42, 0xCF, 0xB0, 0xCF, 0xB7)); Expect("push a / pop h", p.Cpu.H, 0x42);
        p = RunProgram(s => s.B(0x9F, 0xC0 | Z, 0xA7, 0x9F, 0xC0, 0xAF)); Flags("push sc / pop sc", p, Z);

        // ---- short-condition branches (C NC Z NZ) under every flag pair
        for (int c = 0; c < 4; c++)
            for (int f = 0; f < 4; f++)
            {
                int flags = (f & 1) != 0 ? C : 0;
                flags |= (f & 2) != 0 ? Z : 0;
                int cc = c, fl = flags;
                p = RunProgram(s => { s.B(0xB1, 0x00, 0x9F, 0xC0 | fl); int j = s.Fwd(0xE4 + cc); s.B(0xB1, 0x01); s.Land(j); });
                bool taken = cc switch { 0 => (fl & C) != 0, 1 => (fl & C) == 0, 2 => (fl & Z) != 0, _ => (fl & Z) == 0 };
                Expect($"jrs {cc} sc {fl:X}", p.Cpu.B, taken ? 0 : 1);
            }
        p = RunProgram(s => { s.B(0xB1, 0x00, 0x9F, 0xC0 | Z); int at = s.Here; s.Long(0xEE, at + 0x203); s.B(0xB1, 0x01); s.Here = at + 0x203; });
        Expect("jrl z far", p.Cpu.B, 0);
        p = RunProgram(s => { s.B(0xB1, 0x00); int at = s.Here; s.Long(0xF3, at + 0x1003); s.B(0xB1, 0x01); s.Here = at + 0x1003; });
        Expect("jrl far", p.Cpu.B, 0);

        // ---- CE-page conditions (LT LE GT GE V NV P M F0-F3 NF0-NF3) under every N / V / Z
        for (int c = 0; c < 16; c++)
            for (int f = 0; f < 8; f++)
            {
                int flags = ((f & 1) != 0 ? Z : 0) | ((f & 2) != 0 ? V : 0) | ((f & 4) != 0 ? N : 0);
                int cc = c, fl = flags;
                p = RunProgram(s => { s.B(0xB1, 0x00, 0x9F, 0xC0 | fl, 0xCE); int j = s.Fwd(0xE0 + cc); s.B(0xB1, 0x01); s.Land(j); });
                Expect($"ce jrs {cc} sc {fl:X}", p.Cpu.B, Condition(cc, fl) ? 0 : 1);
            }

        // ---- loops, calls and returns
        p = RunProgram(s => { s.B(0xB1, 0x05, 0xB0, 0x00); int top = s.Here; s.B(0x80); s.Short(0xF5, top); });
        Expect("djr loop", p.Cpu.A, 5); Expect("djr counts b", p.Cpu.B, 0);
        p = RunProgram(s =>
        {
            int call = s.Fwd(0xF0);
            s.B(0xB3, 0x07);
            int skip = s.Fwd(0xF1);
            s.Land(call);
            s.B(0xB2, 0x42, 0xCF, 0x72, 0x00, 0xCF, 0x73, 0x01, 0xF8);
            s.Land(skip);
        });
        Expect("cars / ret", p.Cpu.L, 0x42); Expect("returned", p.Cpu.H, 7); Expect("call balanced", p.Cpu.SP, 0x2000);
        Expect("call pushes the return address", p.Cpu.IX, Asm.Origin + 2); Expect("call pushes cb above it", p.Cpu.IY, (Asm.Origin + 2) >> 8);
        p = RunProgram(s =>
        {
            s.B(0xB3, 0x00);
            int at = s.Here;
            s.Long(0xF2, at + 0x60);
            s.B(0xB3, 0x01);
            s.B(0xB1, 0x09);
            int end = s.Fwd(0xF1);
            s.Here = at + 0x60;
            s.B(0xFA);
            s.Land(end);
        });
        Expect("rets skips 2 bytes", p.Cpu.H, 0); Expect("rets continues", p.Cpu.B, 9);
        p = RunProgram(s => { s.B(0x9F, 0xC0, 0xB1, 0x00); int j = s.Fwd(0xE0); s.B(0xB1, 0x03); int e = s.Fwd(0xF1); s.Land(j); s.B(0xB1, 0x04, 0xF8); s.Land(e); });
        Expect("cars c not taken", p.Cpu.B, 3);
        p = RunProgram(s => { int t = s.Here + 9; s.B(0xC5, t, t >> 8, 0xB1, 0x00, 0xF4, 0xB1, 0x01, 0xFF, 0xB2, 0x31); });
        Expect("jp hl", p.Cpu.B, 0); Expect("jp hl target", p.Cpu.L, 0x31);
        p = RunProgram(s =>
        {
            int sub = s.Here + 14;
            s.B(0xC4, sub, sub >> 8, 0xBC, 0x00, 0x15, 0xFB, 0x00, 0x15, 0xB3, 0x01);
            int e = s.Fwd(0xF1);
            s.B(0xFF);
            s.B(0xB2, 0x5E, 0xF8);
            s.Land(e);
        });
        Expect("call [hhll]", p.Cpu.L, 0x5E); Expect("call [hhll] returns", p.Cpu.H, 1);

        // ---- code banks: NB takes effect at the next branch
        p = RunProgram(s =>
        {
            s.B(0xCE, 0xC4, 0x02, 0xCE, 0xC8, 0xB1, 0x00);
            s.Long(0xF3, 0x8000);
            int back = s.Here;
            s.B(0xB1, 0x01);
            int save = s.Here;
            foreach (int bank in new[] { 1, 2 })
            {
                s.Here = bank << 15;
                s.B(0xB0, 0x10 * bank, 0xCE, 0xC4, 0x00);
                s.Rom[s.Here] = 0xF3;
                int d = back - (0x8000 + (s.Here - (bank << 15)) + 1) - 1;
                s.Rom[s.Here + 1] = (byte)d;
                s.Rom[s.Here + 2] = (byte)(d >> 8);
            }
            s.Here = save;
        });
        Expect("banked code", p.Cpu.A, 0x20); Expect("banked return", p.Cpu.B, 1); Expect("back in bank 0", p.Cpu.CB, 0);

        // ---- software interrupts, system calls, RETE
        p = RunProgram(s => s.B(0x9F, 0xC0 | Z, 0xB0, 0x00, 0xFC, 0x52)); Expect("int 52h = bios call 29h (contrast)", p.Cpu.A, 0x1F);
        Flags("rete restores sc", p, Z); Expect("int balanced", p.Cpu.SP, 0x2000); Expect("int keeps level", p.Cpu.SC & 0xC0, 0xC0);
        p = RunProgram(s => s.B(0xB0, 0x2A, 0xFC, 0x4C, 0xFC, 0x52)); Expect("bios call 26h sets contrast", p.Cpu.A, 0x2A);

        // ---- hardware interrupts: the A key (1Ch) through the cartridge entry at 2186h
        static void KeyHandler(Asm s)
        {
            s.Here = 0x2102 + 22 * 6;
            s.B(0xB1, 0x77, 0xDD, 0x29, 0x01, 0xF9);
        }
        foreach ((int level, int sc, bool taken) in new[] { (3, 0x00, true), (1, 0x40, false), (2, 0x40, true), (3, 0xC0, false) })
        {
            p = Build(s => s.B(0xB4, 0x20, 0xDD, 0x21, level << 2, 0xDD, 0x25, 0x01, 0xB1, 0x00, 0x9F, sc, 0xCE, 0xAE, 0xB3, 0x99), KeyHandler);
            p.RunFrame();
            p.Buttons = PmInputLayout.A;
            p.RunFrame();
            p.Buttons = 0;
            p.RunFrame();
            string what = $"key irq priority {level} at level {sc >> 6}";
            Expect(what, p.Cpu.B, taken ? 0x77 : 0);
            if (taken)
            {
                Expect(what + " wakes halt", p.Cpu.H, 0x99); Expect(what + " acknowledged", p.Peek(0x2029) & 1, 0);
                Expect(what + " rete level", p.Cpu.SC & 0xC0, sc); Expect(what + " stack", p.Cpu.SP, 0x2000);
            }
            else Expect(what + " latched", p.Peek(0x2029) & 1, 1);
        }
        p = Build(s => s.B(0xB4, 0x20, 0xDD, 0x21, 0x0C, 0xB1, 0x00, 0x9F, 0x00, 0xCE, 0xAE), KeyHandler);
        p.RunFrame(); p.Buttons = PmInputLayout.A; p.RunFrame();
        Expect("disabled irq not taken", p.Cpu.B, 0);
        p = Build(s => s.B(0xB4, 0x20, 0xDD, 0x22, 0x03, 0xDD, 0x26, 0x40, 0xB1, 0x00, 0x9F, 0x00, 0xCE, 0xAE),
            s => { s.Here = 0x2102 + 14 * 6; s.B(0xB1, 0x5E, 0xDD, 0x2A, 0x40, 0xF9); });
        p.RunFrame(); p.Buttons = PmInputLayout.Shake; p.RunFrame();
        Expect("shake raises the shock irq (10h)", p.Cpu.B, 0x5E);

        // ---- clocks and timers
        p = Build(s => { }, null);
        for (int f = 0; f < 150; f++) p.RunFrame();
        Expect("second counter after 150 frames", p.Peek(0x2009), 2);
        Check("256 Hz timer runs", p.Peek(0x2041) != 0, $"count {p.Peek(0x2041):X2}");
        p = Build(s => s.B(0xB4, 0x20, 0xDD, 0x32, 0xFF, 0xDD, 0x18, 0x08 | 0x03, 0xDD, 0x30, 0x06), null);
        p.RunFrame();
        int t1 = p.Peek(0x2036);
        p.RunFrame();
        Check("timer 1 counts down", t1 != 0xFF && p.Peek(0x2036) != t1, $"count {t1:X2} then {p.Peek(0x2036):X2}");

        // ---- cycles (documented clock counts at 4 MHz)
        foreach ((string name, int[] code, int want) in new (string, int[], int)[]
        {
            ("nop", [0xFF], 8), ("ld a, #", [0xB0, 0x00], 8), ("ld ba, #", [0xC4, 0, 0], 12), ("add a, [hhll]", [0x05, 0x00, 0x15], 16),
            ("push ba", [0xA0], 16), ("jrl", [0xF3, 0x02, 0x00], 12), ("sla a", [0xCE, 0x80], 12), ("mlt", [0xCE, 0xD8], 48),
            ("div", [0xB0, 0x01, 0xCE, 0xD9], 52), ("push all", [0xCF, 0xB8], 48), ("cars", [0xF0, 0x01], 20),
        })
        {
            var pm = Build(s => s.B(code), null);
            for (int i = 0; i < 10_000 && pm.Cpu.PhysicalPC != Asm.Origin; i++) pm.Cpu.Step();
            if (name == "div") pm.Cpu.Step();
            long before = pm.Cpu.Cycles;
            pm.Cpu.Step();
            Expect("cycles " + name, (int)(pm.Cpu.Cycles - before), want);
        }

        Console.WriteLine($"cpu: {_checks - _failed}/{_checks} checks passed ({sw.ElapsedMilliseconds} ms)");
        return _failed;
    }

    // ---------------------------------------------------------------- state

    static int StateChecks(string dir)
    {
        string? path = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault() : null;
        if (path == null) { Console.WriteLine($"state: no games in {dir}, skipped"); return 0; }
        int fails = 0;
        void Fail(string m) { fails++; Console.WriteLine("  FAIL state: " + m); }
        byte[] rom = ReadRom(path);
        Pm Make()
        {
            var pm = new Pm { DiscardOutput = true };
            pm.Load(rom);
            return pm;
        }
        void Run(Pm pm, int from, int n)
        {
            for (int f = from; f < from + n; f++)
            {
                pm.Buttons = ScriptedInput(f);
                pm.RunFrame();
            }
        }
        // determinism
        var a = Make(); var b = Make();
        Run(a, 0, 700); Run(b, 0, 700);
        if (a.StateHash() != b.StateHash()) Fail("two runs differ");
        // portable state round trip
        byte[] st = a.SaveState();
        Run(a, 700, 200);
        uint want = a.StateHash();
        var c = Make();
        c.LoadState(st);
        Run(c, 700, 200);
        if (c.StateHash() != want) Fail("SaveState / LoadState then 200 frames differ");
        if (!c.FrameBuffer.AsSpan().SequenceEqual(a.FrameBuffer)) Fail("picture after state load differs");
        // refusals leave the game unchanged
        uint before = c.StateHash();
        var bad = (byte[])st.Clone(); bad[^5] ^= 0x55;
        try { c.LoadState(bad); Fail("damaged state accepted"); } catch (InvalidDataException) { }
        try { c.LoadState([1, 2, 3]); Fail("garbage accepted"); } catch (InvalidDataException) { }
        var other = (byte[])st.Clone(); other[8] ^= 1;
        try { c.LoadState(other); Fail("state of another game accepted"); } catch (InvalidDataException) { }
        if (c.StateHash() != before) Fail("refused state changed the game");
        // raw states: rewind-style, save every frame then replay from one in the past
        var d = Make();
        var snaps = new List<byte[]>();
        var hashes = new List<uint>();
        using var ms = new MemoryStream();
        for (int f = 0; f < 300; f++)
        {
            ms.SetLength(0);
            d.SaveStateRaw(ms);
            snaps.Add(ms.ToArray());
            d.Buttons = ScriptedInput(f + 200);
            d.RunFrame();
            hashes.Add(d.StateHash());
        }
        foreach (int back in new[] { 1, 37, 150, 299 })
        {
            int at = 300 - back;
            d.LoadStateRaw(snaps[at]);
            for (int f = at; f < 300; f++)
            {
                d.Buttons = ScriptedInput(f + 200);
                d.RunFrame();
                if (d.StateHash() != hashes[f]) { Fail($"replay from {back} frames back differs at frame {f}"); break; }
            }
        }
        // speculation drops audio but not determinism
        var e = Make();
        e.DiscardOutput = false;
        Run(e, 0, 100);
        e.BeginSpeculation(); Run(e, 100, 5); e.EndSpeculation();
        if (e.DiscardOutput) Fail("speculation left audio off");
        // the battery (EEPROM) and the BIOS identity
        if (a.GetBatteryRam() is not { Length: Pm.EepromSize }) Fail("battery is not 8 KiB");
        if (a.BiosId != BiosIds.BuiltIn) Fail("built-in BIOS id is not 0");
        if (a.UseBios(0x12345678)) Fail("unknown BIOS accepted");
        // bad files
        foreach (int size in new[] { 100, 0x200001 })
        {
            try { new Pm().Load(new byte[size]); Fail($"{size}-byte file accepted"); } catch (InvalidDataException) { }
        }
        Console.WriteLine(fails == 0 ? $"state: ok ({Path.GetFileName(path)})" : $"state: {fails} failure(s)");
        return fails;
    }

    // ---------------------------------------------------------------- games

    sealed record GameResult(string Name, string Title, string Verdict, int LitFrames, int Changes, bool Sound, long Ms, string Error);

    static int Sweep(string dir, string? shots, int frames, int jobs, string? json = null)
    {
        if (!Directory.Exists(dir)) { Console.WriteLine($"games: {dir} not found, skipped"); return 0; }
        var files = Directory.EnumerateFiles(dir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (shots != null) Directory.CreateDirectory(shots);
        var results = new ConcurrentBag<GameResult>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Limits.Jobs(jobs) }, path =>
        {
            using var slot = Limits.Slot();
            results.Add(RunGame(path, shots, frames));
        });
        int bad = 0;
        Console.WriteLine($"{"game",-58} {"verdict",-9} {"lit",4} {"chg",4} {"snd",4} {"ms",6}  title");
        foreach (var r in results.OrderBy(r => r.Name, StringComparer.Ordinal))
        {
            Console.WriteLine($"{r.Name,-58} {r.Verdict,-9} {r.LitFrames,4} {r.Changes,4} {(r.Sound ? "yes" : "no"),4} {r.Ms,6}  {r.Title}{(r.Error.Length > 0 ? "  " + r.Error : "")}");
            if (r.Verdict is "exception" or "blank") bad++;
        }
        int ok = results.Count(r => r.Verdict == "ok");
        Console.WriteLine($"games: {ok}/{results.Count} ok, {bad} blank or failed");
        // --json: the documentation site's compat data; ok, blank (never lit), static (fewer than 4 picture changes),
        // blank-end (lit, then blank at the end), exception
        if (json != null)
            CompatJson.Write(json, "pokemini", "Pok\u00e9mon Mini (No-Intro)", $"NesTest pmtest --part games, {frames} frames per game, scripted input",
                "NesTest pmtest --json", null,
                results.Select(r => new CompatJson.Entry(r.Name, r.Verdict,
                    r.Verdict == "exception" ? r.Error : $"lit {r.LitFrames}, picture changes {r.Changes}, sound {(r.Sound ? "yes" : "no")}")));
        return bad;
    }

    static GameResult RunGame(string path, string? shots, int frames)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var sw = Stopwatch.StartNew();
        var pm = new Pm();
        int lit = 0, changes = 0;
        bool sound = false;
        uint lastHash = 0;
        var audio = new float[16384];
        try
        {
            pm.Load(ReadRom(path));
            for (int f = 0; f < frames; f++)
            {
                pm.Buttons = ScriptedInput(f);
                pm.RunFrame();
                int n = pm.ReadSamples(audio);
                for (int i = 0; i < n && !sound; i++) if (Math.Abs(audio[i]) > 0.01f) sound = true;
                if (f % 30 == 29)
                {
                    uint h = 2166136261;
                    bool any = false;
                    foreach (uint px in pm.FrameBuffer) { h = (h ^ px) * 16777619; any |= px != Pm.ColorOff; }
                    if (any) lit++;
                    if (h != lastHash) changes++;
                    lastHash = h;
                }
            }
            if (shots != null) GbaTest.SavePng(Path.Combine(shots, Safe(name) + ".png"), Scale3(pm.FrameBuffer), Pm.Width * 3, Pm.Height * 3);
            bool lastLit = pm.FrameBuffer.AsSpan().IndexOfAnyExcept(Pm.ColorOff) >= 0;
            string verdict = lit == 0 ? "blank" : changes < 4 ? "static" : lastLit ? "ok" : "blank-end";
            return new(name, pm.Title, verdict, lit, changes, sound, sw.ElapsedMilliseconds, "");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or IndexOutOfRangeException or ArgumentException or InvalidOperationException)
        {
            return new(name, pm.Title, "exception", lit, changes, sound, sw.ElapsedMilliseconds, ex.GetType().Name + ": " + ex.Message);
        }
    }

    static uint[] Scale3(uint[] src)
    {
        var dst = new uint[src.Length * 9];
        for (int y = 0; y < Pm.Height * 3; y++)
            for (int x = 0; x < Pm.Width * 3; x++)
                dst[y * Pm.Width * 3 + x] = src[y / 3 * Pm.Width + x / 3];
        return dst;
    }

    static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
}
