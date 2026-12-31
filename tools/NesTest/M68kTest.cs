using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using M68kCore;

// m68ktest [--root <dir containing testroms/>] [--only <file prefix>|extra] [--max N] [--jobs N] [--verbose] [--show N]; m68ktest --bench
//   The 68000 core alone: the SingleStepTests 680x0 JSON files (registers, SR, PC, prefetch queue, memory and clocks of one
//   instruction each), each test run twice: on a bus that fetches every word through Read16, and on one that hands its memory
//   over as code pages (M68k.Code.cs). Data: scripts/fetch-md-testroms.sh. --show N prints the bus transactions of the first N
//   failures (of the first run: the second does not see its fetches).
static class M68kTest
{
    public static int Run(string[] a)
    {
        string root = "testroms";
        string? only = null;
        bool verbose = false;
        int max = int.MaxValue, jobs = 1, show = 0;
        if (a.Contains("--bench")) return Bench();
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--max") max = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--jobs") jobs = Math.Clamp(int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture), 1, Limits.MaxThreads);
            else if (a[i] == "--show") show = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--verbose") verbose = true;
        }
        string d = Path.Combine(root, "md", "singlestep", "68000");
        var sw = Stopwatch.StartNew();
        int extra = RunExtra();
        if (only == "extra") return extra == 0 ? 0 : 1;
        if (!Directory.Exists(d))
        {
            Console.WriteLine($"missing {d}: run scripts/fetch-md-testroms.sh");
            return 1;
        }
        var files = Directory.GetFiles(d, "*.json.gz").Order(StringComparer.Ordinal).ToArray();
        if (only != null) files = [.. files.Where(f => Path.GetFileName(f).StartsWith(only, StringComparison.OrdinalIgnoreCase))];
        int pass = 0, total = 0, pagedPass = 0, pagedTotal = 0;
        var lines = new string?[files.Length];
        Limits.ForEach(Enumerable.Range(0, files.Length), jobs, i =>
        {
            var (p, t, text) = RunFile(files[i], max, verbose, show, paged: false);
            var (pp, pt, ptext) = RunFile(files[i], max, verbose, 0, paged: true);
            Interlocked.Add(ref pass, p);
            Interlocked.Add(ref total, t);
            Interlocked.Add(ref pagedPass, pp);
            Interlocked.Add(ref pagedTotal, pt);
            lines[i] = $"   {Path.GetFileName(files[i])[..^8],-14} {p}/{t}" + (p != t ? "  " + text : "")
                + (pp != p || pt != t ? $"\n   {"",-14} code pages: {pp}/{pt}  {ptext}" : "");
        });
        foreach (var l in lines) Console.WriteLine(l);
        Console.WriteLine($"68000 single-step: {pass}/{total}, with code pages {pagedPass}/{pagedTotal}, {sw.Elapsed.TotalSeconds:F0} s");
        // three tests in the published set disagree with every other test of their instruction (an ASL.b result with the
        // register's upper bytes changed, twice, and one DIVU by zero stacking the instruction's own address): allowed. The
        // code pages must give the same results, those three included.
        return total - pass <= KnownBad && pagedPass == pass && pagedTotal == total && extra == 0 ? 0 : 1;
    }

    const int KnownBad = 3;

    // ---------------------------------------------------------------- what the single-step set does not cover

    /// <summary>Interrupts, trace, STOP, reset, illegal and unimplemented opcodes, privilege violation, the double-fault halt
    /// and TAS without write-back, on small hand-assembled programs. Returns the number of failed checks.</summary>
    static int RunExtra()
    {
        int failed = 0;
        void Check(string what, bool ok)
        {
            if (!ok) { failed++; Console.WriteLine($"   extra: FAIL {what}"); }
        }
        var bus = new FlatBus();
        var cpu = new M68k(bus);
        bus.Cpu = cpu;
        void W16(uint a, int v) { bus.Mem[a] = (byte)(v >> 8); bus.Mem[a + 1] = (byte)v; }
        void W32(uint a, uint v) { W16(a, (int)(v >> 16)); W16(a + 2, (int)v); }
        uint R32(uint a) => (uint)(bus.Mem[a] << 24 | bus.Mem[a + 1] << 16 | bus.Mem[a + 2] << 8 | bus.Mem[a + 3]);
        int R16(uint a) => bus.Mem[a] << 8 | bus.Mem[a + 1];
        void Boot(params int[] code)
        {
            Array.Clear(bus.Mem);
            W32(0, 0x8000); W32(4, 0x1000);
            for (uint v = 2; v < 64; v++) W32(v * 4, 0x2000 + v * 16); // each vector's handler: NOP at 2000h + 16 * vector
            for (uint v = 2; v < 64; v++) W16(0x2000 + v * 16, 0x4E71);
            for (int i = 0; i < code.Length; i++) W16(0x1000 + (uint)i * 2, code[i]);
            cpu.Cycles = 0;
            cpu.IrqLevel = 0;
            cpu.SR = 0x2700;
            cpu.Reset();
        }
        uint Handler(int vector) => 0x2000 + (uint)vector * 16;

        Boot(0x4E71);
        Check("reset: 40 clocks, SSP and PC from the vectors, mask 7", cpu.Cycles == 40 && cpu.A[7] == 0x8000 && cpu.PC == 0x1000 && (cpu.SR & 0x2700) == 0x2700);

        Boot(0x4AFC);
        Check("ILLEGAL: vector 4, 34 clocks, PC of the instruction stacked", cpu.Step() == 34 && cpu.PC == Handler(4) && R32(0x7FFC) == 0x1000 && R16(0x7FFA) == 0x2700);
        Boot(0xA123);
        Check("line A: vector 10", cpu.Step() == 34 && cpu.PC == Handler(10) && R32(0x7FFC) == 0x1000);
        Boot(0xF123);
        Check("line F: vector 11", cpu.Step() == 34 && cpu.PC == Handler(11));

        Boot(0x46FC, 0x0000, 0x4E73); // MOVE #0,SR (to user mode), then RTE (privileged)
        cpu.Step();
        Check("MOVE to SR: user mode, A7 is the user stack", (cpu.SR & 0x2000) == 0 && cpu.SupervisorSp == 0x8000);
        Check("privilege violation: vector 8, PC of the instruction", cpu.Step() == 34 && cpu.PC == Handler(8) && R32(0x7FFC) == 0x1004 && (cpu.SR & 0x2000) != 0);

        Boot(0x4E71, 0x4E71);
        cpu.SetSR(0x2300);
        cpu.IrqLevel = 4;
        int clocks = cpu.Step();
        Check("interrupt level 4 over mask 3: autovector 28, 44 clocks, mask 4", clocks == 44 && cpu.PC == Handler(28) && (cpu.SR & 0x0700) == 0x0400 && R32(0x7FFC) == 0x1000 && R16(0x7FFA) == 0x2300);
        cpu.Step();
        Check("interrupt at its own level is masked", cpu.PC == Handler(28) + 2);

        Boot(0x4E71, 0x4E71, 0x4E71);
        cpu.IrqLevel = 7;
        cpu.Step();
        Check("level 7 is taken under mask 7 (edge)", cpu.PC == Handler(31));
        cpu.Step();
        Check("level 7 held is not taken again", cpu.PC == Handler(31) + 2);

        Boot(0x4E72, 0x2000, 0x4E71);
        cpu.Step();
        Check("STOP: stopped, PC after the instruction", cpu.Stopped && cpu.PC == 0x1004 && cpu.SR == 0x2000);
        Check("STOP: idles", cpu.Step() == 4 && cpu.Stopped);
        cpu.IrqLevel = 1;
        cpu.Step();
        Check("STOP: an interrupt wakes it, PC after STOP stacked", !cpu.Stopped && cpu.PC == Handler(25) && R32(0x7FFC) == 0x1004);

        Boot(0x4E71, 0x4E71);
        cpu.SetSR(0xA700);
        clocks = cpu.Step();
        Check("trace: NOP then vector 9 with the next PC, 4 + 34 clocks, T cleared", clocks == 38 && cpu.PC == Handler(9) && R32(0x7FFC) == 0x1002 && R16(0x7FFA) == 0xA700 && (cpu.SR & 0x8000) == 0);

        Boot(0x4ED0); // JMP (A0) to an odd address with an odd supervisor stack: double fault
        cpu.A[0] = 0x3001;
        cpu.A[7] = 0x7001;
        cpu.Step();
        Check("address error while stacking an address error halts", cpu.Halted);

        Boot(0x4AD0, 0x4AD0); // TAS (A0)
        cpu.A[0] = 0x4000;
        bus.Mem[0x4000] = 0x01;
        cpu.TasWriteBack = false;
        clocks = cpu.Step();
        Check("TAS without write-back: memory unchanged, same clocks", bus.Mem[0x4000] == 0x01 && clocks == 14);
        cpu.TasWriteBack = true;
        cpu.Step();
        Check("TAS: bit 7 set", bus.Mem[0x4000] == 0x81);

        Console.WriteLine($"   extra          {(failed == 0 ? "pass" : failed + " failed")}");
        return failed;
    }

    /// <summary>Instructions per second of a small loop (moves, ALU, shift, compare, branch, DBRA) on the flat test bus, with every
    /// fetch through the bus and then with the bus's memory as code pages.</summary>
    static int Bench()
    {
        Bench(new FlatBus(), "every fetch through the bus");
        Bench(new PagedBus(), "code pages");
        return 0;
    }

    static void Bench(FlatBus bus, string how)
    {
        var cpu = new M68k(bus);
        bus.Cpu = cpu;
        int[] code =
        [
            0x41F9, 0x0000, 0x4000, // LEA $4000,A0
            0x2E3C, 0x0000, 0x0FFF, // MOVE.L #$FFF,D7
            0x2018,                 // loop: MOVE.L (A0)+,D0
            0xD240,                 // ADD.W D0,D1
            0xE58A,                 // LSL.L #2,D2
            0x0C41, 0x1234,         // CMPI.W #$1234,D1
            0x6702,                 // BEQ.S +2
            0x3101,                 // MOVE.W D1,-(A0)
            0x51CF, 0xFFF0,         // DBRA D7,loop
            0x4EF9, 0x0000, 0x1000, // JMP $1000
        ];
        bus.Mem[2] = 0x80; bus.Mem[6] = 0x10;
        for (int i = 0; i < code.Length; i++) { bus.Mem[0x1000 + i * 2] = (byte)(code[i] >> 8); bus.Mem[0x1001 + i * 2] = (byte)code[i]; }
        cpu.Reset();
        const int n = 30_000_000;
        for (int i = 0; i < 1_000_000; i++) cpu.Step();
        long c0 = cpu.Cycles;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < n; i++) cpu.Step();
        double s = sw.Elapsed.TotalSeconds;
        double clocks = cpu.Cycles - c0;
        Console.WriteLine(System.FormattableString.Invariant($"68000 bench, {how}: {n / s / 1e6:F1} M instructions/s, {clocks / s / 1e6:F0} M clocks/s ({clocks / s / 7.67e6:F1}x a 7.67 MHz 68000), {clocks / n:F1} clocks/instruction"));
    }

    /// <summary>16 MB of flat memory; addresses touched by a test are cleared before the next one.</summary>
    class FlatBus : IM68kBus
    {
        public readonly byte[] Mem = new byte[1 << 24];
        public readonly List<uint> Touched = [];
        public readonly StringBuilder Log = new();
        public bool Logging;
        public M68k? Cpu;

        void Note(char kind, uint a, string size, int v)
        {
            if (Logging) Log.Append(System.Globalization.CultureInfo.InvariantCulture, $"[{kind} {a:X6}{size} {v:X} @{Cpu!.Cycles}] ");
        }

        public byte Read8(uint a) { Note('r', a, ".b", Mem[a]); return Mem[a]; }
        public ushort Read16(uint a) { int v = Mem[a] << 8 | Mem[a + 1]; Note('r', a, ".w", v); return (ushort)v; }
        public void Write8(uint a, byte v) { Note('w', a, ".b", v); Touched.Add(a); Mem[a] = v; }
        public void Write16(uint a, ushort v)
        {
            Note('w', a, ".w", v);
            Touched.Add(a); Touched.Add(a + 1);
            Mem[a] = (byte)(v >> 8); Mem[a + 1] = (byte)v;
        }
        public int InterruptAck(int level) => -1;
        public void ResetDevices() { }
    }

    /// <summary>The flat memory handed to the CPU as code pages: fetches read it without calling the bus.</summary>
    sealed class PagedBus : FlatBus, IM68kCodePages
    {
        public byte[]? CodePage(int page, out int offset)
        {
            offset = page << M68k.CodePageBits;
            return Mem;
        }
    }

    static JsonDocument Open(string path)
    {
        using var fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        return JsonDocument.Parse(ms.ToArray());
    }

    static uint U(JsonElement e, string n) => e.GetProperty(n).GetUInt32();

    static (int, int, string) RunFile(string path, int max, bool verbose, int show, bool paged)
    {
        using var doc = Open(path);
        var bus = paged ? new PagedBus() : new FlatBus();
        var cpu = new M68k(bus);
        bus.Cpu = cpu;
        int pass = 0, total = 0, shown = 0;
        string? first = null;
        var groups = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in doc.RootElement.EnumerateArray())
        {
            if (total >= max) break;
            total++;
            var ini = t.GetProperty("initial");
            var fin = t.GetProperty("final");
            foreach (uint x in bus.Touched) bus.Mem[x] = 0;
            bus.Touched.Clear();
            foreach (var r in ini.GetProperty("ram").EnumerateArray())
            {
                uint a = r[0].GetUInt32() & 0xFFFFFF;
                bus.Mem[a] = (byte)r[1].GetInt32();
                bus.Touched.Add(a);
            }
            Load(cpu, ini);
            cpu.Cycles = 0;
            bus.Log.Clear();
            bus.Logging = show > 0 && shown < show;
            cpu.Step();
            string? err = Compare(cpu, bus, fin, t);
            if (err == null) { pass++; continue; }
            string name = t.GetProperty("name").GetString()!;
            first ??= $"{name}: {err}";
            string key = name.Length > 5 ? name[5..].Split(']')[0].Split(' ')[0] + " " + err.Split(' ')[0].Split('=')[0] : err;
            groups[key] = groups.GetValueOrDefault(key) + 1;
            if (verbose) Console.WriteLine($"      {name}: {err}");
            if (bus.Logging)
            {
                shown++;
                Console.WriteLine($"      {name}: {err}\n        ours: {bus.Log}\n        want: {Transactions(t)}");
            }
        }
        var sb = new StringBuilder();
        sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"first: {first}");
        foreach (var g in groups.OrderByDescending(g => g.Value).Take(6))
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n        {g.Value,5} x {g.Key}");
        return (pass, total, sb.ToString());
    }

    static string Transactions(JsonElement t)
    {
        var sb = new StringBuilder();
        long at = 0;
        foreach (var x in t.GetProperty("transactions").EnumerateArray())
        {
            string k = x[0].GetString()!;
            int len = x[1].GetInt32();
            if (k == "n") sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"[n {len}] ");
            else sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"[{k} {x[3].GetUInt32():X6}{x[4].GetString()} {x[5].GetInt32():X} @{at + len}] ");
            at += len;
        }
        return sb.ToString();
    }

    static void Load(M68k c, JsonElement s)
    {
        for (int i = 0; i < 8; i++) c.D[i] = U(s, "d" + i);
        for (int i = 0; i < 7; i++) c.A[i] = U(s, "a" + i);
        c.SR = (ushort)U(s, "sr");
        c.SupervisorSp = U(s, "ssp");
        c.UserSp = U(s, "usp");
        c.PC = U(s, "pc");
        var p = s.GetProperty("prefetch");
        c.IR = (ushort)p[0].GetInt32();
        c.IRC = (ushort)p[1].GetInt32();
        c.Stopped = c.Halted = false;
        c.IrqLevel = 0;
    }

    static string? Compare(M68k c, FlatBus bus, JsonElement fin, JsonElement t)
    {
        var errs = new List<string>();
        void R(string n, uint have) { uint exp = U(fin, n); if (have != exp) errs.Add($"{n}={have:X} want {exp:X}"); }
        for (int i = 0; i < 8; i++) R("d" + i, c.D[i]);
        for (int i = 0; i < 7; i++) R("a" + i, c.A[i]);
        R("usp", c.UserSp); R("ssp", c.SupervisorSp); R("sr", c.SR); R("pc", c.PC);
        var p = fin.GetProperty("prefetch");
        if (c.IR != p[0].GetInt32() || c.IRC != p[1].GetInt32()) errs.Add($"prefetch={c.IR:X4},{c.IRC:X4} want {p[0].GetInt32():X4},{p[1].GetInt32():X4}");
        foreach (var r in fin.GetProperty("ram").EnumerateArray())
        {
            uint a = r[0].GetUInt32() & 0xFFFFFF;
            if (bus.Mem[a] != r[1].GetInt32()) { errs.Add($"ram[{a:X6}]={bus.Mem[a]:X2} want {r[1].GetInt32():X2}"); break; }
        }
        int want = t.GetProperty("length").GetInt32();
        if (c.Cycles != want) errs.Add($"clocks={c.Cycles} want {want}");
        return errs.Count == 0 ? null : string.Join(", ", errs);
    }
}
