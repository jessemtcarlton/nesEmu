using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using NesCore.Systems;
using PceCore;

/// <summary>
/// pcetest [--part cpu|ops|units|roms] [--root dir] [--sets dir] [--shots dir] [--max N] [--verbose]: the PC Engine core's checks.
///   cpu: the HuC6280 against the SingleStepTests Rockwell 65C02 suite (testroms/atari/singlestep/rockwell65c02) for the opcodes the
///        two share: registers and memory after one instruction (not the bus cycles: the HuC6280 makes no dummy accesses and its
///        timing differs). Zero page and stack live at 2000h-21FFh on the HuC6280: the test bus swaps those with 0000h-01FFh.
///   ops: the HuC6280's own instructions (block transfers, MPR, T flag, ST0-2, BSR, TST, swaps, speed) by hand-made cases from
///        the instruction set documentation.
///   units: cartridge decoding (header, bit-reversal, mappers), the timer, the joypad protocols (multitap, six buttons), states.
///   roms: a handful of HuCards from the sets boot to a moving picture with sound.
/// pcetest --film &lt;game&gt; [--every N] [--frames N] [--shots dir] [--until-pc XXXX]: pictures of a game every N frames, the ROM
///   banks it mapped and where its CPU is at the end (or the instructions before PC first reaches XXXX), for a game that stops.
///   --trace-frame N [--trace-max M]: instead, the first M instructions (400) of frame N with registers and interrupt lines
///   (M is also the length of --until-pc's log). --press hex@from-to (repeatable): pad 1's buttons instead of the compat script.
///   --census lo-hi [--watch XXXX]: instead, how often each PC in the range ran in each frame (counts, never the code), and the
///   PCs after which the byte at CPU address XXXX changed.
/// pcetest --timer-census &lt;folder&gt;: how every game of a folder uses the timer (reload, interrupts and PSG D/A writes a second).
/// pcetest --sheet &lt;dir&gt; &lt;out prefix&gt;: contact sheets of a folder of compat --shots PNGs.
/// pcetest --write-testcard &lt;file.pce&gt;: writes BeamRacer's own test card (free to share) for checks in the apps.
/// </summary>
static class PceTest
{
    public static int Run(string[] a)
    {
        string root = "testroms", sets = @"X:\Emulators\Roms";
        string? part = null, shots = null, film = null;
        int max = 2000, every = 60, frames = 1800, untilPc = -1, traceFrame = -1, traceMax = 400, censusLo = -1, censusHi = -1, watch = -1;
        bool verbose = false;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--root": root = Path.Combine(a[++i], "testroms"); break;
                case "--part": part = a[++i]; break;
                case "--sets": sets = a[++i]; break;
                case "--shots": shots = a[++i]; break;
                case "--max": max = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--verbose": verbose = true; break;
                case "--sheet": return Sheet(a[i + 1], a[i + 2]); // contact sheets of a folder of shots: <dir> <out prefix>
                case "--timer-census": return TimerCensus(a[i + 1]); // the timer's use by every game of a folder (reload, interrupts, D/A writes)
                case "--write-testcard": File.WriteAllBytes(a[i + 1], PceCore.PceTestCard.Build()); return 0; // BeamRacer's own card, for app checks
                case "--film": film = a[++i]; break; // a game: a picture every --every frames up to --frames into --shots
                case "--until-pc": untilPc = Convert.ToInt32(a[++i], 16); break; // film: the instructions before PC first gets there
                case "--trace-frame": traceFrame = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break; // film: trace from this frame
                case "--trace-max": traceMax = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break; // film: instructions traced
                case "--census": { var r = a[++i].Split('-'); censusLo = Convert.ToInt32(r[0], 16); censusHi = r.Length > 1 ? Convert.ToInt32(r[1], 16) : censusLo; break; } // film: PCs run in a range, per frame (counts only)
                case "--watch": watch = Convert.ToInt32(a[++i], 16); break; // film with --census: the PCs that changed this CPU address's byte
                case "--press": { var q = a[++i].Split('@', '-'); _press.Add((Convert.ToUInt16(q[0], 16), int.Parse(q[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(q[2], System.Globalization.CultureInfo.InvariantCulture))); break; } // film: buttons hex@from-to instead of the script
                case "--every": every = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
            }
        }
        if (film != null && traceFrame >= 0) return Trace(film, traceFrame, traceMax);
        if (film != null && censusLo >= 0) return Census(film, frames, censusLo, censusHi, watch);
        if (film != null) return Film(film, shots ?? Path.Combine(Path.GetTempPath(), "pcetest-film"), every, frames, untilPc, traceMax);
        int failed = 0;
        _shots = shots;
        var sw = Stopwatch.StartNew();
        if (part is null or "cpu") failed += Cpu(Path.Combine(root, "atari", "singlestep", "rockwell65c02"), max, verbose);
        if (part is null or "ops") failed += Ops();
        if (part is null or "units") failed += Units();
        if (part is null or "roms") failed += Roms(sets, shots);
        Console.WriteLine($"pcetest: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- the 65C02 subset

    /// <summary>A flat 64 KB bus for MPRs {0, F8h, 2, 3, 4, 5, 6, 7}: logical 0000h-1FFFh and 4000h-FFFFh are themselves; page F8h
    /// (the HuC6280's zero page and stack at logical 2000h-21FFh) is put at 0000h-01FFh, where the 65C02 has them, and the rest of
    /// it at 2200h-3FFFh. Logical 2000h-21FFh used as plain memory aliases the zero page: tests touching it are skipped.</summary>
    sealed class TestBus : IHuC6280Bus
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly List<(int Port, byte Value)> Vdc = [];
        static int Map(int physical)
        {
            int page = physical >> 13, off = physical & 0x1FFF;
            if (page == 0xF8) return off < 0x200 ? off : 0x2000 + off;
            return physical & 0xFFFF;
        }
        public byte Read(int address) => Mem[Map(address)];
        public void Write(int address, byte value) => Mem[Map(address)] = value;
        public void StoreVdc(int port, byte value) => Vdc.Add((port, value));
    }

    /// <summary>Opcodes the HuC6280 defines differently from the Rockwell 65C02 (its own instructions in the 65C02's NOP slots,
    /// BRK's vector) or leaves undefined.</summary>
    static bool Differs(int op) =>
        (op & 0x0F) is 0x03 or 0x0B || op is 0x00 or 0x02 or 0x22 or 0x42 or 0x62 or 0x82 or 0xC2 or 0xE2
            or 0x44 or 0x54 or 0xD4 or 0xF4 or 0x5C or 0xDC or 0xFC;

    static int Cpu(string dir, int max, bool verbose)
    {
        if (!Directory.Exists(dir)) { Console.WriteLine($"cpu: {dir} missing (skipped)"); return 0; }
        var files = Directory.GetFiles(dir, "*.json.gz").Order(StringComparer.Ordinal).ToArray();
        int pass = 0, total = 0, failedFiles = 0;
        foreach (var f in files)
        {
            int op = Convert.ToInt32(Path.GetFileName(f)[..2], 16);
            if (Differs(op)) continue;
            var (p, t, first) = CpuFile(f, op, max, verbose);
            pass += p; total += t;
            if (p != t) { failedFiles++; Console.WriteLine($"   {op:X2}: {p}/{t}  first failure: {first}"); }
        }
        Console.WriteLine($"cpu: {pass}/{total} 65C02 cases ({files.Length} opcode files, HuC6280-only slots skipped)");
        return failedFiles;
    }

    static (int, int, string?) CpuFile(string path, int op, int max, bool verbose)
    {
        using var fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        using var doc = JsonDocument.Parse(ms.ToArray());
        var bus = new TestBus();
        var cpu = new HuC6280();
        cpu.Attach(bus);
        for (int i = 0; i < 8; i++) cpu.Mpr[i] = (byte)(i == 1 ? 0xF8 : i);
        int pass = 0, total = 0;
        string? first = null;
        // flags the HuC6280 sets its own way: T (bit 5, the 65C02's always-one bit) and B; BIT # sets N and V from the operand;
        // TSB / TRB set N and V from the operand and Z from the result; decimal ADC / SBC leave V alone
        bool tsb = op is 0x04 or 0x0C or 0x14 or 0x1C;
        foreach (var t in doc.RootElement.EnumerateArray())
        {
            if (total >= max) break;
            bool alias = false;
            foreach (var c in t.GetProperty("cycles").EnumerateArray()) if (c[0].GetInt32() is >= 0x2000 and < 0x2200) alias = true;
            if (alias) continue;
            total++;
            var ini = t.GetProperty("initial");
            var fin = t.GetProperty("final");
            Array.Clear(bus.Mem);
            foreach (var r in ini.GetProperty("ram").EnumerateArray()) bus.Mem[r[0].GetInt32()] = (byte)r[1].GetInt32();
            cpu.PC = (ushort)ini.GetProperty("pc").GetInt32();
            cpu.S = (byte)ini.GetProperty("s").GetInt32();
            cpu.A = (byte)ini.GetProperty("a").GetInt32();
            cpu.X = (byte)ini.GetProperty("x").GetInt32();
            cpu.Y = (byte)ini.GetProperty("y").GetInt32();
            byte p0 = (byte)ini.GetProperty("p").GetInt32();
            cpu.P = (byte)((p0 & ~HuC6280.FlagT) | HuC6280.FlagB);
            cpu.IrqLines = 0;
            cpu.Step();
            byte pe = (byte)fin.GetProperty("p").GetInt32();
            int mask = 0xCF;
            if (op == 0x89 || tsb) mask &= ~0xC0;
            if (tsb) mask &= ~0x02;
            if ((p0 & HuC6280.FlagD) != 0 && (op & 0x1F) is 0x01 or 0x05 or 0x09 or 0x0D or 0x11 or 0x12 or 0x15 or 0x19 or 0x1D
                && (op >> 5) is 3 or 7) mask &= ~0x40;
            string? err = null;
            if (cpu.PC != fin.GetProperty("pc").GetInt32()) err = $"PC {cpu.PC:X4} want {fin.GetProperty("pc").GetInt32():X4}";
            else if (cpu.A != fin.GetProperty("a").GetInt32()) err = $"A {cpu.A:X2} want {fin.GetProperty("a").GetInt32():X2}";
            else if (cpu.X != fin.GetProperty("x").GetInt32()) err = $"X {cpu.X:X2} want {fin.GetProperty("x").GetInt32():X2}";
            else if (cpu.Y != fin.GetProperty("y").GetInt32()) err = $"Y {cpu.Y:X2} want {fin.GetProperty("y").GetInt32():X2}";
            else if (cpu.S != fin.GetProperty("s").GetInt32()) err = $"S {cpu.S:X2} want {fin.GetProperty("s").GetInt32():X2}";
            else if (((cpu.P ^ pe) & mask) != 0) err = $"P {cpu.P:X2} want {pe:X2}";
            else
                foreach (var r in fin.GetProperty("ram").EnumerateArray())
                {
                    int at = r[0].GetInt32();
                    byte want = (byte)r[1].GetInt32(), got = bus.Mem[at];
                    // PHP / BRK push bit 5 as the T flag (clear here), the 65C02 as one
                    int m = op == 0x08 && at == 0x100 + ((cpu.S + 1) & 0xFF) ? 0xDF : 0xFF;
                    if (((got ^ want) & m) != 0) { err = $"[{at:X4}] {got:X2} want {want:X2}"; break; }
                }
            if (err == null) pass++;
            else
            {
                first ??= $"{t.GetProperty("name").GetString()}: {err}";
                if (verbose) Console.WriteLine($"      {t.GetProperty("name").GetString()}: {err}");
            }
        }
        return (pass, total, first);
    }

    // ---------------------------------------------------------------- the HuC6280's own instructions

    static int _fails;
    /// <summary>pcetest --film --press: pad 1's buttons over frame ranges, used instead of the compat script when given.</summary>
    static readonly List<(ushort Buttons, int From, int To)> _press = [];

    static ushort FilmInput(int f)
    {
        if (_press.Count == 0) return ScriptedInput(f);
        ushort b = 0;
        foreach (var (buttons, from, to) in _press) if (f >= from && f <= to) b |= buttons;
        return b;
    }
    static string? _shots;

    static void Check(bool ok, string what)
    {
        if (ok) return;
        _fails++;
        Console.WriteLine("   FAIL " + what);
    }

    /// <summary>A CPU on the test bus with <paramref name="code"/> at 8000h, MPR i = i.</summary>
    static (HuC6280 Cpu, TestBus Bus) Machine(params byte[] code)
    {
        var bus = new TestBus();
        code.CopyTo(bus.Mem, 0x8000);
        var cpu = new HuC6280();
        cpu.Attach(bus);
        for (int i = 0; i < 8; i++) cpu.Mpr[i] = (byte)(i == 1 ? 0xF8 : i);
        cpu.PC = 0x8000;
        cpu.S = 0xFF;
        cpu.P = HuC6280.FlagI | HuC6280.FlagB;
        return (cpu, bus);
    }

    static int Ops()
    {
        _fails = 0;
        {
            // CLA CLX CLY, SAX SAY SXY
            var (c, _) = Machine(0x22, 0x42, 0x02, 0x62, 0x82, 0xC2);
            c.A = 1; c.X = 2; c.Y = 3;
            Check(c.Step() == 3 && c.A == 2 && c.X == 1, "SAX");
            Check(c.Step() == 3 && c.A == 3 && c.Y == 2, "SAY");
            Check(c.Step() == 3 && c.X == 2 && c.Y == 1, "SXY");
            c.P |= HuC6280.FlagZ;
            Check(c.Step() == 2 && c.A == 0, "CLA");
            Check(c.Step() == 2 && c.X == 0, "CLX");
            Check(c.Step() == 2 && c.Y == 0, "CLY");
        }
        {
            // TAM #$06 then TMA #$02: MPR1 and MPR2 = A; TMA reads MPR1 back (the lowest bit set)
            var (c, _) = Machine(0xA9, 0x55, 0x53, 0x06, 0xA9, 0x00, 0x43, 0x02);
            c.Step(); Check(c.Step() == 5 && c.Mpr[1] == 0x55 && c.Mpr[2] == 0x55 && c.Mpr[0] == 0, "TAM");
            c.Step(); Check(c.Step() == 4 && c.A == 0x55, "TMA");
        }
        {
            // T flag: SET then ORA # works on (X) in zero page, not A
            var (c, b) = Machine(0xF4, 0x09, 0x0F);
            c.X = 0x10; c.A = 0x77; b.Mem[0x10] = 0xA0;
            Check(c.Step() == 2 && (c.P & HuC6280.FlagT) != 0, "SET sets T");
            int cy = c.Step();
            Check(b.Mem[0x10] == 0xAF && c.A == 0x77 && cy == 5 && (c.P & HuC6280.FlagN) != 0, $"ORA with T (zp={b.Mem[0x10]:X2} A={c.A:X2} cycles={cy})");
            Check((c.P & HuC6280.FlagT) == 0, "T cleared after the next instruction");
        }
        {
            // ADC with T, carry set: (X) = (X) + operand + C
            var (c, b) = Machine(0xF4, 0x69, 0x01);
            c.X = 0x20; b.Mem[0x20] = 0x10; c.P |= HuC6280.FlagC;
            c.Step();
            Check(c.Step() == 5 && b.Mem[0x20] == 0x12, "ADC with T");
        }
        {
            // TII $9000, $3000, 4 (copies to 3000h, which is RAM on the test bus); the cycle count is 17 + 6 per byte
            var (c, b) = Machine(0x73, 0x00, 0x90, 0x00, 0x30, 0x04, 0x00);
            for (int i = 0; i < 4; i++) b.Mem[0x9000 + i] = (byte)(0x41 + i);
            c.A = 1; c.X = 2; c.Y = 3;
            int cycles = 0;
            do cycles += c.Step(); while (c.InBlockTransfer);
            Check(b.Mem[0x3000] == 0x41 && b.Mem[0x3003] == 0x44 && b.Mem[0x3004] == 0, "TII copies");
            Check(cycles == 17 + 6 * 4, $"TII cycles {cycles}");
            Check(c.PC == 0x8007 && c.A == 1 && c.X == 2 && c.Y == 3 && c.S == 0xFF, "TII restores A, X, Y and the stack");
        }
        {
            // TDD copies downwards; TIA alternates the destination (a VDC data port pair); TAI alternates the source
            var (c, b) = Machine(0xC3, 0x03, 0x90, 0x03, 0x30, 0x04, 0x00, 0xE3, 0x00, 0x90, 0x00, 0x31, 0x04, 0x00, 0xF3, 0x00, 0x90, 0x00, 0x32, 0x04, 0x00);
            for (int i = 0; i < 4; i++) b.Mem[0x9000 + i] = (byte)(0x41 + i);
            do c.Step(); while (c.InBlockTransfer);
            Check(b.Mem[0x3000] == 0x41 && b.Mem[0x3003] == 0x44, "TDD copies");
            do c.Step(); while (c.InBlockTransfer);
            Check(b.Mem[0x3100] == 0x43 && b.Mem[0x3101] == 0x44 && b.Mem[0x3102] == 0, "TIA alternates the destination");
            do c.Step(); while (c.InBlockTransfer);
            Check(b.Mem[0x3200] == 0x41 && b.Mem[0x3201] == 0x42 && b.Mem[0x3202] == 0x41 && b.Mem[0x3203] == 0x42, "TAI alternates the source");
        }
        {
            // TIN: the destination stays; length 0 means 65536
            var (c, b) = Machine(0xD3, 0x00, 0x90, 0x00, 0x30, 0x03, 0x00);
            for (int i = 0; i < 3; i++) b.Mem[0x9000 + i] = (byte)(0x41 + i);
            do c.Step(); while (c.InBlockTransfer);
            Check(b.Mem[0x3000] == 0x43 && b.Mem[0x3001] == 0, "TIN keeps the destination");
        }
        {
            // ST0 / ST1 / ST2
            var (c, b) = Machine(0x03, 0x05, 0x13, 0x34, 0x23, 0x12);
            Check(c.Step() == 5 && c.Step() == 5 && c.Step() == 5, "ST0-2 take 5 cycles");
            Check(b.Vdc.Count == 3 && b.Vdc[0] == (0, 5) && b.Vdc[1] == (2, 0x34) && b.Vdc[2] == (3, 0x12), "ST0-2 store to VDC ports 0, 2, 3");
        }
        {
            // BSR pushes the address of its last byte, like JSR; RTS returns after it
            var (c, b) = Machine(0x44, 0x10);
            Check(c.Step() == 8 && c.PC == 0x8012 && c.S == 0xFD && b.Mem[0x1FF] == 0x80 && b.Mem[0x1FE] == 0x01, "BSR");
        }
        {
            // TST #$80, $10: N and V from memory, Z from imm & memory
            var (c, b) = Machine(0x83, 0x80, 0x10, 0x83, 0x01, 0x10);
            b.Mem[0x10] = 0xC0;
            Check(c.Step() == 7 && (c.P & 0xC2) == 0xC0, "TST nonzero");
            c.Step();
            Check((c.P & 0xC2) == 0xC2, "TST zero");
        }
        {
            // CSH / CSL
            var (c, _) = Machine(0xD4, 0x54);
            Check(c.Step() == 3 && c.HighSpeed, "CSH");
            Check(c.Step() == 3 && !c.HighSpeed, "CSL");
        }
        {
            // the interrupts: timer before IRQ1 before IRQ2, vectors FFFAh / FFF8h / FFF6h, masked by I and by the disable bits
            var (c, b) = Machine(0xEA);
            b.Mem[0xFFFA] = 0x00; b.Mem[0xFFFB] = 0xA0; b.Mem[0xFFF8] = 0x00; b.Mem[0xFFF9] = 0xB0; b.Mem[0xFFF6] = 0x00; b.Mem[0xFFF7] = 0xC0;
            c.P &= unchecked((byte)~HuC6280.FlagI);
            c.IrqLines = HuC6280.Irq1 | HuC6280.IrqTimer | HuC6280.Irq2;
            c.IrqDisable = HuC6280.IrqTimer;
            c.Step();
            Check(c.PC == 0xB000 && (c.P & HuC6280.FlagI) != 0 && (b.Mem[0x1FD] & HuC6280.FlagB) == 0, "IRQ1 taken (timer disabled), B clear on the stack");
        }
        {
            // CLI: the instruction after it runs before a pending interrupt is taken (the handler's "CLI, LDA VDC status")
            var (c, b) = Machine(0x58, 0xEA, 0xEA);
            b.Mem[0xFFF8] = 0x00; b.Mem[0xFFF9] = 0xB0;
            c.IrqLines = HuC6280.Irq1;
            c.Step(); c.Step();
            Check(c.PC == 0x8002, $"CLI: the next instruction runs first (PC={c.PC:X4})");
            c.Step();
            Check(c.PC == 0xB000, "then the interrupt is taken");
        }
        {
            // decimal mode: ADC takes a cycle more
            var (c, _) = Machine(0xF8, 0x69, 0x19);
            c.A = 0x28;
            c.Step();
            Check(c.Step() == 3 && c.A == 0x47, "decimal ADC (+1 cycle)");
        }
        Console.WriteLine($"ops: {_fails} failed");
        return _fails;
    }

    // ---------------------------------------------------------------- units

    /// <summary>A small HuCard (8 KB mirrored) whose program enables the display and idles; the reset vector at the last page.</summary>
    internal static byte[] TinyCard(params byte[] program)
    {
        var r = new byte[0x2000];
        // MPR7 = 0 at reset: the card's first 8 KB answers at E000h-FFFFh
        byte[] boot =
        [
            0x78, 0xD4, // SEI, CSH
            0xA9, 0xFF, 0x53, 0x01, // TAM #$01: I/O at 0000h
            0xA9, 0xF8, 0x53, 0x02, // TAM #$02: RAM at 2000h
            0xA2, 0xFF, 0x9A, // LDX #$FF, TXS
        ];
        boot.CopyTo(r, 0);
        program.CopyTo(r, boot.Length);
        int end = boot.Length + program.Length;
        r[end] = 0x4C; r[end + 1] = (byte)(0xE000 + end); r[end + 2] = (byte)((0xE000 + end) >> 8); // JMP *
        r[0x1FFE] = 0x00; r[0x1FFF] = 0xE0;
        for (int v = 0x1FF6; v < 0x1FFE; v += 2) { r[v] = 0x40; r[v + 1] = 0xE0; } // the other vectors to an RTI at E040h
        r[0x40] = 0x40;
        return r;
    }

    static int Units()
    {
        _fails = 0;
        {
            // a display that runs past the VCE's sync (VDS 23, 240 lines: lines 28-267 of a 262-line frame) with RCR on the count
            // the line after the frame's last would have: the sync ends the display with the vertical blank and the raster
            // compare stays quiet (Snatcher parks RCR at 12Ah after its opening wipe and waits for a vertical blank of its own);
            // one count earlier still matches on the frame's last line
            (int rr, int vd, bool together) Frame(int rcr)
            {
                var v = new Vdc();
                v.Regs[12] = 0x1702;
                v.Regs[13] = 0x00EF;
                v.Regs[14] = 0x000C;
                v.Regs[5] = 0x000C;
                v.Regs[6] = (ushort)rcr;
                int rr = -1, vd = -1;
                bool together = false;
                for (int f = 0; f < 2; f++)
                    for (int line = 0; line < 262; line++)
                    {
                        if (line == 0) v.Vsync();
                        v.BeginLine();
                        v.LineEvents(line + 1 == 262);
                        byte st = v.Status;
                        if (f == 1 && (st & Vdc.StatusRr) != 0) rr = line;
                        if (f == 1 && (st & Vdc.StatusVd) != 0 && vd < 0) vd = line;
                        if ((st & (Vdc.StatusRr | Vdc.StatusVd)) == (Vdc.StatusRr | Vdc.StatusVd)) together = true;
                        v.Status = 0;
                    }
                return (rr, vd, together);
            }
            var parked = Frame(0x12A);
            Check(parked.rr < 0 && !parked.together, $"RCR past a display cut by the sync: no raster match (line {parked.rr})");
            var last = Frame(0x129);
            Check(last.rr == 260 && !last.together, $"RCR on the frame's last line: a match there (line {last.rr})");
        }
        {
            // a VDC status read in the instruction that runs across the vertical blank sees VD (and acknowledges it before the
            // interrupt can be taken): "LDA #20h / loop: BIT 0000h / BEQ loop" with the vertical blank interrupt on leaves the
            // loop on some frames (Dungeon Explorer, Busou Keiji - Cyber Cross, Lode Runner - Lost Labyrinth wait like this);
            // the interrupt handler (read the status, count in 2001h) takes the other frames. Without it the loop never ends.
            var card = TinyCard(
                0x03, 0x05, 0x13, 0x08, 0x23, 0x00, // ST0 #5, ST1 #08h, ST2 #0: CR = the vertical blank interrupt on
                0x9C, 0x02, 0x14, // STZ 1402h: all interrupts on
                0x58, 0xA9, 0x20, // CLI, LDA #20h
                0x2C, 0x00, 0x00, 0xF0, 0xFB, // loop: BIT 0000h, BEQ loop
                0xE6, 0x00, 0x80, 0xF7); // INC 00h (the loop saw VD), BRA loop
            new byte[] { 0x48, 0xAD, 0x00, 0x00, 0xE6, 0x01, 0x68, 0x40 }.CopyTo(card, 0x80); // PHA, LDA 0000h, INC 01h, PLA, RTI
            card[0x1FF8] = 0x80; card[0x1FF9] = 0xE0; // IRQ1 (VDC) at E080h
            var pce = new Pce { DiscardOutput = true };
            pce.Load(card, false, "Poll (Japan).pce");
            pce.Write(0x1F0000, 0); pce.Write(0x1F0001, 0);
            for (int f = 0; f < 120; f++) pce.RunFrame();
            int polled = pce.Read(0x1F0000), handled = pce.Read(0x1F0001);
            Check(polled > 0 && handled > 0 && polled + handled >= 118,
                $"VD polled with its interrupt on: the poll sees it on some frames, the handler on the rest ({polled} + {handled} of 120)");
        }
        {
            // a write to 1402h that unmasks a pending request: the next instruction runs first (the interrupt was polled before the
            // write), so "STZ 1402h / STZ 1403h" acknowledges the timer before it can be taken (After Burner II's timer handler)
            var card = TinyCard(
                0xA9, 0x00, 0x8D, 0x00, 0x0C, 0xA9, 0x01, 0x8D, 0x01, 0x0C, // the timer: reload 0 (a count every 1024 cycles), on
                0xA9, 0x04, 0x8D, 0x02, 0x14, 0x58, // its interrupt masked, CLI
                0xA2, 0x00, 0xCA, 0xD0, 0xFD, // LDX #0, DEX, BNE: the timer's request now pending
                0x9C, 0x02, 0x14, 0x9C, 0x03, 0x14, 0x78); // STZ 1402h (unmask), STZ 1403h (acknowledge), SEI
            new byte[] { 0xE6, 0x01, 0x9C, 0x03, 0x14, 0x40 }.CopyTo(card, 0x90); // timer: INC 01h, STZ 1403h, RTI
            card[0x1FFA] = 0x90; card[0x1FFB] = 0xE0;
            var pce = new Pce { DiscardOutput = true };
            pce.Load(card, false, "Unmask (Japan).pce");
            pce.Write(0x1F0001, 0);
            pce.RunFrame();
            Check(pce.Read(0x1F0001) == 0, $"unmasking write to 1402h: the next instruction acknowledges first (timer taken {pce.Read(0x1F0001)} times)");
        }
        {
            // the timer: an interrupt every reload + 1 counts (1024 cycles each); passing zero it shows 7Fh before the reload, so a
            // loop polling the count with reload 0 ("LDA 0C00h / BEQ") ends (Battle Royale), with 7Fh in A (stored in 00h)
            var pce = new Pce { DiscardOutput = true };
            pce.Load(TinyCard(0xA9, 0x04, 0x8D, 0x00, 0x0C, 0xA9, 0x01, 0x8D, 0x01, 0x0C), false, "Timer (Japan).pce");
            for (int f = 0; f < 10; f++) pce.RunFrame();
            Check(pce.TimerInterrupts is >= 228 and <= 238, $"timer, reload 4: an interrupt every 5 counts ({pce.TimerInterrupts} in 10 frames)");
            pce = new Pce { DiscardOutput = true };
            pce.Load(TinyCard(0xA9, 0x00, 0x8D, 0x00, 0x0C, 0xA9, 0x01, 0x8D, 0x01, 0x0C, // reload 0, on
                0xAD, 0x00, 0x0C, 0xF0, 0xFB, 0x85, 0x00), false, "Timer (Japan).pce"); // loop: LDA 0C00h, BEQ loop; STA 00h
            pce.Write(0x1F0000, 0);
            pce.RunFrame();
            int ticks = (int)pce.TimerInterrupts;
            Check(pce.Read(0x1F0000) == 0x7F && ticks > 1000 / 10, $"timer, reload 0: a poll for a count that is not 0 ends with 7Fh ({pce.Read(0x1F0000):X2}; {ticks} interrupts a frame)");
        }
        {
            var card = TinyCard();
            var head = new byte[512 + card.Length];
            card.CopyTo(head, 512);
            var c1 = PceCartridge.Load(head, false);
            Check(c1.Rom.Length == card.Length && c1.Rom.AsSpan().SequenceEqual(card), "copier header stripped");
            var rev = card.Select(PceCartridge.Reverse).ToArray();
            var c2 = PceCartridge.Load(rev, false);
            Check(c2.WasBitReversed && c2.Rom.AsSpan().SequenceEqual(card), "bit-reversed (TurboGrafx) image detected and restored");
            Check(!PceCartridge.Load(card, false).WasBitReversed, "plain image not reversed");
            // 384 KB: the 256 KB chip at banks 00h-3Fh (twice), the 128 KB chip at 40h-7Fh (four times)
            var c3 = PceCartridge.Load(new byte[0x60000], false);
            Check(c3.PlainPageOffset(0x00) == 0 && c3.PlainPageOffset(0x1F) == 0x3E000 && c3.PlainPageOffset(0x20) == 0x40000
                && c3.PlainPageOffset(0x3F) == 0x5E000 && c3.PlainPageOffset(0x40) == 0x40000 && c3.PlainPageOffset(0x4F) == 0x5E000
                && c3.PlainPageOffset(0x50) == 0x20000 && c3.PlainPageOffset(0x6C) == 0x58000 && c3.PlainPageOffset(0x7F) == 0x3E000,
                "384 KB card: the first 256 KB at 00h-1Fh, the last 128 KB at 20h-3Fh and 40h-4Fh, the middle 128 KB at 50h-5Fh");
            var c4 = PceCartridge.Load(new byte[0xC0000], false);
            Check(c4.PlainPageOffset(0x3F) == 0x7E000 && c4.PlainPageOffset(0x40) == 0x80000 && c4.PlainPageOffset(0x60) == 0x80000,
                "768 KB card: 512 KB at 00h-3Fh, 256 KB at 40h-7Fh");
        }
        {
            var pce = new Pce { DiscardOutput = true };
            pce.Load(TinyCard(), false, "Tiny (Japan).pce");
            pce.RunFrame();
            Check(pce.Cpu.PC >= 0xE000 && pce.Cpu.Mpr[0] == 0xFF && pce.Cpu.Mpr[1] == 0xF8, $"tiny card boots (PC={pce.Cpu.PC:X4})");
            Check(!pce.TurboGrafx, "a (Japan) card runs on a PC Engine");
            pce.Load(TinyCard(), false, "Tiny (USA).pce");
            Check(pce.TurboGrafx, "a (USA) card runs on a TurboGrafx-16");
        }
        {
            // the joypad protocol: SEL / CLR through 1000h; multitap of five
            var pce = new Pce { DiscardOutput = true };
            pce.Load(TinyCard(), false);
            pce.Multitap = true;
            for (int i = 0; i < 5; i++) pce.SetButtons(i, (ushort)(1 << (i % 4)));
            pce.SetButtons(2, (ushort)(Pce.ButtonI | Pce.ButtonRun));
            void W(byte v) => pce.Write(0x1FF000, v);
            byte R() => (byte)(pce.Read(0x1FF000) & 0x0F);
            W(1); W(3); W(1); // reset the tap: CLR high with SEL high, then low
            var nibbles = new List<byte>();
            for (int p = 0; p < 6; p++) { nibbles.Add(R()); W(0); nibbles.Add(R()); W(1); }
            Check(nibbles[0] == 0x0E && nibbles[1] == 0x0F, $"pad 1 Up ({nibbles[0]:X} {nibbles[1]:X})");
            Check(nibbles[4] == 0x0F && nibbles[5] == 0x06, $"pad 3 I + Run ({nibbles[4]:X} {nibbles[5]:X})");
            Check(nibbles[10] == 0 && nibbles[11] == 0, $"after five pads the tap reads 0 ({nibbles[10]:X} {nibbles[11]:X})");
            Check((pce.Read(0x1FF000) & 0x80) != 0, "no CD unit: bit 7 set");
        }
        {
            // states: round trip and damaged-state refusal
            var pce = new Pce { DiscardOutput = true };
            pce.Load(TinyCard(0xA9, 0x01, 0x8D, 0x00, 0x20, 0xEE, 0x00, 0x20, 0x80, 0xFB), false); // LDA #1, STA $2000, loop: INC $2000, BRA
            for (int i = 0; i < 5; i++) pce.RunFrame();
            var st = pce.SaveState();
            uint h = pce.StateHash();
            for (int i = 0; i < 5; i++) pce.RunFrame();
            uint h2 = pce.StateHash();
            pce.LoadState(st);
            Check(pce.StateHash() == h, "state round trip");
            for (int i = 0; i < 5; i++) pce.RunFrame();
            Check(pce.StateHash() == h2, "deterministic after a load");
            var bad = (byte[])st.Clone();
            bad[^5] ^= 0x5A;
            bool refused = false;
            try { pce.LoadState(bad); } catch (InvalidDataException) { refused = true; }
            Check(refused && pce.StateHash() == h2, "damaged state refused, console unchanged");
        }
        {
            // BeamRacer's own test card: colour bars that scroll, a tone, the border white while I is held
            var pce = new Pce { SampleRate = 48000 };
            pce.Load(PceTestCard.Build(), false, "test card (Japan).pce");
            var p = new CompatTest.Probe();
            for (int f = 0; f < 120; f++) { pce.RunFrame(); p.After(pce.FrameBuffer, pce.FrameWidth * Pce.FrameHeight, pce.ReadSamples, true); }
            var colours = new HashSet<uint>(pce.FrameBuffer.AsSpan(0, pce.FrameWidth * Pce.FrameHeight).ToArray());
            Check(colours.Count >= 15, $"test card shows its bars ({colours.Count} colours)");
            Check(p.LastChange >= 100, $"test card scrolls (last change at frame {p.LastChange})");
            Check(p.Samples > 0 && p.Peak > 0.01, $"test card plays a tone (peak {p.Peak:F3})");
            uint border = pce.FrameBuffer[0];
            pce.SetButtons(0, Pce.ButtonI);
            pce.RunFrame(); pce.RunFrame();
            Check(pce.FrameBuffer[0] != border && pce.FrameBuffer[0] == 0xFFFFFFFF, $"button I turns the border white ({border:X8} -> {pce.FrameBuffer[0]:X8})");
            if (_shots != null) CompatTest.Png.Save(pce.FrameBuffer, Path.Combine(_shots, "testcard.png"), pce.FrameWidth, Pce.FrameHeight);
        }
        Console.WriteLine($"units: {_fails} failed");
        return _fails;
    }

    // ---------------------------------------------------------------- games

    internal static (byte[] Data, string Name) ReadRom(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (!RomFiles.IsZip(file)) return (file, Path.GetFileName(path));
        var (data, name, _, _) = RomFiles.ExtractRom(file, Path.GetFileName(path), [.. RomFiles.PcEngineExtensions, .. RomFiles.SuperGrafxExtensions]);
        return (data, Path.GetFileNameWithoutExtension(path) + Path.GetExtension(name));
    }

    internal static Pce Boot(string path, bool discard = true)
    {
        var (data, name) = ReadRom(path);
        var pce = new Pce { DiscardOutput = discard, SampleRate = 48000 };
        pce.Load(data, name.EndsWith(".sgx", StringComparison.OrdinalIgnoreCase), name);
        return pce;
    }

    /// <summary>The compat script for the PC Engine: Run taps, I taps, then walk right.</summary>
    internal static ushort ScriptedInput(int f)
    {
        ushort b = 0;
        int t = f % 600;
        if (f >= 240 && t is >= 0 and < 8) b |= Pce.ButtonRun;
        if (f >= 240 && t is >= 300 and < 308) b |= Pce.ButtonI;
        if (f >= 900 && t is >= 100 and < 260) b |= Pce.ButtonRight;
        return b;
    }

    static readonly string[] Sample =
    [
        @"NEC - PC Engine - TurboGrafx-16\Bomberman (USA).zip",
        @"NEC - PC Engine - TurboGrafx-16\Populous (Japan).zip",
        @"NEC - PC Engine - TurboGrafx-16\Street Fighter II' - Champion Edition (Japan).zip",
        @"NEC - PC Engine SuperGrafx\Battle Ace (Japan).zip",
    ];

    /// <summary>How the games of a folder use the timer: for each second (of 30, the compat script's input) with the timer running
    /// and its interrupt unmasked, the reload value, the timer interrupts and the PSG data writes (0806h, the direct D/A's samples)
    /// that second; one line per game and reload value.</summary>
    static int TimerCensus(string dir)
    {
        foreach (var f in Directory.GetFiles(dir, "*.zip").Order(StringComparer.OrdinalIgnoreCase))
        {
            Pce pce;
            try { pce = Boot(f); } catch (InvalidDataException) { continue; }
            var seen = new SortedDictionary<int, (int Seconds, long Irqs, long Dda)>();
            long irq0 = 0, dda0 = 0;
            for (int fr = 0; fr < 1800; fr++)
            {
                pce.SetButtons(0, ScriptedInput(fr));
                pce.RunFrame();
                if (fr % 60 != 59) continue;
                long irqs = pce.TimerInterrupts - irq0, dda = pce.PsgDataWrites - dda0;
                irq0 = pce.TimerInterrupts; dda0 = pce.PsgDataWrites;
                if (!pce.TimerOn || (pce.Cpu.IrqDisable & HuC6280.IrqTimer) != 0) continue;
                seen.TryGetValue(pce.TimerReload, out var e);
                seen[pce.TimerReload] = (e.Seconds + 1, e.Irqs + irqs, e.Dda + dda);
            }
            foreach (var (r, e) in seen)
                Console.WriteLine($"{Path.GetFileNameWithoutExtension(f)}\treload {r}\t{e.Seconds} s\t{e.Irqs / e.Seconds} irq/s\t{e.Dda / e.Seconds} dda/s");
        }
        return 0;
    }

    /// <summary>The first <paramref name="max"/> instructions from the start of frame <paramref name="frame"/> (with the script's
    /// input before it), with the registers, the interrupt lines and the CPU's cycle count, for following a game's loop and its
    /// interrupts.</summary>
    static int Trace(string path, int frame, int max)
    {
        var pce = Boot(path);
        for (int f = 0; f < frame; f++) { pce.SetButtons(0, ScriptedInput(f)); pce.RunFrame(); }
        int n = 0;
        pce.Cpu.Tracer = cpu =>
        {
            if (n++ >= max) return;
            Console.WriteLine($"  {cpu.PC:X4} {pce.Peek(cpu.Physical(cpu.PC)):X2} {pce.Peek(cpu.Physical((cpu.PC + 1) & 0xFFFF)):X2} {pce.Peek(cpu.Physical((cpu.PC + 2) & 0xFFFF)):X2} A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} P={cpu.P:X2} S={cpu.S:X2} lines={cpu.IrqLines} cyc={cpu.Cycles}{(cpu.InBlockTransfer ? " block" : "")}");
        };
        pce.SetButtons(0, ScriptedInput(frame));
        pce.RunFrame();
        pce.Cpu.Tracer = null;
        return 0;
    }

    /// <summary>For each frame, how often each PC in <paramref name="lo"/>-<paramref name="hi"/> ran (counts only, never the code), and
    /// with <paramref name="watch"/> &gt;= 0 the PC, frame and new value each time the byte at that CPU address changed.</summary>
    static int Census(string path, int frames, int lo, int hi, int watch)
    {
        var pce = Boot(path);
        var counts = new SortedDictionary<int, int>();
        int frame = 0, last = -1, prevPc = -1;
        pce.Cpu.Tracer = cpu =>
        {
            if (watch >= 0)
            {
                int v = pce.Peek(cpu.Physical(watch));
                if (v != last) { if (last >= 0) Console.WriteLine($"  {watch:X4} -> {v:X2} f{frame} after PC {prevPc:X4}"); last = v; }
            }
            prevPc = cpu.PC;
            if (cpu.PC >= lo && cpu.PC <= hi) counts[cpu.PC] = counts.GetValueOrDefault(cpu.PC) + 1;
        };
        for (frame = 0; frame < frames; frame++)
        {
            pce.SetButtons(0, FilmInput(frame));
            pce.RunFrame();
            if (counts.Count > 0) Console.WriteLine($"f{frame + 1}" + string.Concat(counts.Select(kv => $" {kv.Key:X4}:{kv.Value}")));
            counts.Clear();
        }
        pce.Cpu.Tracer = null;
        return 0;
    }

    /// <summary>Pictures of a game every <paramref name="every"/> frames with the compat script's input (for looking at a
    /// problem), named "film-&lt;frame&gt;.png".</summary>
    static int Film(string path, string shots, int every, int frames, int untilPc = -1, int logSize = 64)
    {
        Directory.CreateDirectory(shots);
        var pce = Boot(path);
        var used = new bool[256]; // the ROM banks the game maps (MPR2-6) while it runs
        pce.Cpu.Tracer = cpu => { for (int m = 2; m < 7; m++) used[cpu.Mpr[m]] = true; };
        if (untilPc >= 0)
        {
            var log = new string[Math.Max(16, logSize)];
            int logged = 0, hitFrame = -1;
            pce.Cpu.Tracer = cpu =>
            {
                if (hitFrame >= 0) return;
                log[logged++ % log.Length] = $"  {cpu.PC:X4} {pce.Peek(cpu.Physical(cpu.PC)):X2} {pce.Peek(cpu.Physical((cpu.PC + 1) & 0xFFFF)):X2} {pce.Peek(cpu.Physical((cpu.PC + 2) & 0xFFFF)):X2} A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} P={cpu.P:X2} S={cpu.S:X2} lines={cpu.IrqLines} MPR={string.Join(" ", cpu.Mpr.Select(m => m.ToString("X2")))}{(cpu.InBlockTransfer ? " block" : "")}";
                if (cpu.PC == untilPc) hitFrame = (int)pce.FrameCount;
            };
            for (int f = 0; f < frames && hitFrame < 0; f++) { pce.SetButtons(0, ScriptedInput(f)); pce.RunFrame(); }
            pce.Cpu.Tracer = null;
            Console.WriteLine($"PC {untilPc:X4} reached in frame {hitFrame}");
            for (int k = Math.Max(0, logged - log.Length); k < logged; k++) Console.WriteLine(log[k % log.Length]);
            return 0;
        }
        for (int f = 1; f <= frames; f++)
        {
            pce.SetButtons(0, FilmInput(f - 1));
            pce.RunFrame();
            if (f % every == 0) CompatTest.Png.Save(pce.FrameBuffer, Path.Combine(shots, $"film-{f:D5}.png"), pce.FrameWidth, Pce.FrameHeight);
        }
        pce.Cpu.Tracer = null;
        Console.WriteLine("banks mapped: " + string.Join(" ", Enumerable.Range(0, 0x80).Where(b => used[b]).Select(b => b.ToString("X2"))));
        // where the CPU is (for a game that stops): registers, banks, the code around PC, the video and interrupt registers
        var c = pce.Cpu;
        for (int k = 0; k < 4; k++)
        {
            Console.WriteLine($"PC={c.PC:X4} A={c.A:X2} X={c.X:X2} Y={c.Y:X2} S={c.S:X2} P={c.P:X2} MPR={string.Join(" ", c.Mpr.Select(m => m.ToString("X2")))} irq lines={c.IrqLines} disable={c.IrqDisable} speed={(c.HighSpeed ? "high" : "low")}");
            pce.RunFrame();
        }
        // the last instructions before the end of one more frame
        var ring = new (ushort Pc, byte Op, byte A, byte X, byte Y, byte P, byte S, bool Block)[48];
        int n = 0;
        c.Tracer = cpu => ring[n++ % ring.Length] = (cpu.PC, pce.Peek(cpu.Physical(cpu.PC)), cpu.A, cpu.X, cpu.Y, cpu.P, cpu.S, cpu.InBlockTransfer);
        pce.RunFrame();
        c.Tracer = null;
        for (int k = Math.Max(0, n - ring.Length); k < n; k++)
        {
            var r = ring[k % ring.Length];
            Console.WriteLine($"  {r.Pc:X4} {r.Op:X2} A={r.A:X2} X={r.X:X2} Y={r.Y:X2} P={r.P:X2} S={r.S:X2}{(r.Block ? " block" : "")}");
        }
        var code = new System.Text.StringBuilder();
        for (int a = c.PC - 24; a < c.PC + 24; a++) code.Append(a == c.PC ? "[" : " ").Append(pce.Peek(c.Physical(a & 0xFFFF)).ToString("X2"));
        Console.WriteLine("code " + ((c.PC - 24) & 0xFFFF).ToString("X4") + ":" + code);
        var v = pce.Vdc1;
        Console.WriteLine($"VDC status={v.Status:X2} regs={string.Join(" ", v.Regs.Take(0x14).Select(r => r.ToString("X4")))}");
        Console.WriteLine($"VCE clocks/dot={pce.Vce.ClocksPerDot}");
        return 0;
    }

    /// <summary>Contact sheets of the PNGs in <paramref name="dir"/> (compat --shots), 48 to a sheet at half size, in name order:
    /// "&lt;prefix&gt;-1.png", ... The file list goes to "&lt;prefix&gt;.txt" (sheet, cell, name).</summary>
    internal static int Sheet(string dir, string prefix)
    {
        var files = Directory.GetFiles(dir, "*.png").Order(StringComparer.OrdinalIgnoreCase).ToList();
        const int cols = 8, rows = 6, cw = 171, ch = 120;
        var list = new System.Text.StringBuilder();
        for (int s = 0; s * cols * rows < files.Count; s++)
        {
            var sheet = new uint[cols * cw * rows * ch];
            for (int k = 0; k < cols * rows && s * cols * rows + k < files.Count; k++)
            {
                string f = files[s * cols * rows + k];
                list.Append(s + 1).Append('\t').Append(k + 1).Append('\t').AppendLine(Path.GetFileNameWithoutExtension(f));
                uint[] px;
                int w, h;
                try { px = NesCore.Display.PngReader.Decode(File.ReadAllBytes(f), out w, out h); } catch (InvalidDataException) { continue; }
                int x0 = k % cols * cw, y0 = k / cols * ch;
                for (int y = 0; y < ch - 2; y++)
                    for (int x = 0; x < cw - 2; x++)
                        sheet[(y0 + y) * cols * cw + x0 + x] = px[Math.Min(h - 1, y * h / (ch - 2)) * w + Math.Min(w - 1, x * w / (cw - 2))];
            }
            CompatTest.Png.Save(sheet, $"{prefix}-{s + 1}.png", cols * cw, rows * ch);
        }
        File.WriteAllText(prefix + ".txt", list.ToString());
        return 0;
    }

    static int Roms(string sets, string? shots)
    {
        int failed = 0;
        if (shots != null) Directory.CreateDirectory(shots);
        foreach (var rel in Sample)
        {
            string path = Path.Combine(sets, rel);
            if (!File.Exists(path)) { Console.WriteLine($"roms: {rel} missing (skipped)"); continue; }
            var pce = Boot(path, discard: false);
            var sw = Stopwatch.StartNew();
            var p = new CompatTest.Probe();
            int frames = 1200;
            for (int f = 0; f < frames; f++)
            {
                pce.SetButtons(0, ScriptedInput(f));
                pce.RunFrame();
                p.After(pce.FrameBuffer, pce.FrameWidth * Pce.FrameHeight, pce.ReadSamples, true);
            }
            double ms = sw.Elapsed.TotalMilliseconds / frames;
            bool ok = p.MaxColors > 1 && p.Samples > 0;
            if (!ok) failed++;
            Console.WriteLine($"   {(ok ? "ok  " : "FAIL")} {Path.GetFileNameWithoutExtension(rel),-50} {pce.FrameWidth}x{Pce.FrameHeight} last change {p.LastChange} peak {p.Peak:F2} {ms:F2} ms/frame PC={pce.Cpu.PC:X4}");
            if (shots != null) CompatTest.Png.Save(pce.FrameBuffer, Path.Combine(shots, Path.GetFileNameWithoutExtension(rel) + ".png"), pce.FrameWidth, Pce.FrameHeight);
        }
        return failed;
    }
}
