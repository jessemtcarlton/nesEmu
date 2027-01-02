using System.Buffers.Binary;
using System.Diagnostics;
using Sh2Core;

// sh2test [--root <dir containing testroms/>] [--only <file prefix>|extra] [--max N] [--show N] [--bench]
//   The SH-2 core alone. (1) The public SH-4 single-step data (testroms/sh2/sh4, scripts/fetch-sh2-tests.sh) on every encoding
//   the SH-2 shares with the SH-4: each test runs NOP, the instruction, ADD R1,R1, NOP (or the branch target) and compares the
//   registers the SH-2 has, the one memory read or write and its size. The README of the set names four encodings whose SH-4
//   behaviour differs from the SH-2's (RTE, LDC Rm,SR, LDC.L @Rm+,SR and TRAPA: the SH-4 status register and exception model);
//   they are checked by the hand-written tests instead, as are SH-4-only encodings, which the SH-2 must refuse as illegal.
//   (2) Hand-written programs for what the set does not cover: exceptions and their stack frames, interrupt acceptance and
//   masking, delay-slot rules, SLEEP, the division unit, the DMA controller, the free-running and watchdog timers, the cache's
//   data array and the serial link (docs/cleanroom/32X.md).
static class Sh2Test
{
    public static int Run(string[] a)
    {
        string root = "testroms";
        string? only = null;
        int max = int.MaxValue, show = 0;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--max") max = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--show") show = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--bench") return Bench();
        }
        var sw = Stopwatch.StartNew();
        int extraFails = Sh2ExtraTests.Run();
        Console.WriteLine($"SH-2 hand-written tests: {(extraFails == 0 ? "all pass" : extraFails + " FAILED")}");
        if (only == "extra") return extraFails == 0 ? 0 : 1;
        string d = Path.Combine(root, "sh2", "sh4");
        if (!Directory.Exists(d) || Directory.GetFiles(d, "*.json.bin").Length == 0) // the folder is kept (its README) when the data is not fetched
        {
            Console.WriteLine($"missing the test data in {d}: run scripts/fetch-sh2-tests.sh");
            return 1;
        }
        var files = Directory.GetFiles(d, "*.json.bin").Order(StringComparer.Ordinal).ToArray();
        if (only != null) files = [.. files.Where(f => Path.GetFileName(f).StartsWith(only, StringComparison.Ordinal))];
        int pass = 0, total = 0, skipped = 0, sh4Only = 0, badFiles = 0;
        var refused = new List<string>();
        foreach (var f in files)
        {
            string name = Path.GetFileName(f)[..^"_sz0_pr0.json.bin".Length];
            if (Incompatible.Contains(name)) { skipped++; continue; }
            var (p, t, notSh2, text) = RunFile(f, max, ref show);
            if (notSh2) { sh4Only++; refused.Add(name); continue; }
            pass += p; total += t;
            if (p != t) { badFiles++; Console.WriteLine($"   {name,-18} {p}/{t}  {text}"); }
        }
        Console.WriteLine($"SH-4 single-step on the SH-2's instructions: {pass}/{total} in {files.Length - skipped - sh4Only} encodings "
            + $"({sh4Only} SH-4-only encodings refused as illegal, {skipped} with SH-4 semantics skipped), {sw.Elapsed.TotalSeconds:F1} s");
        if (show > 0 || refused.Count != ExpectedRefused) Console.WriteLine("   refused as illegal: " + string.Join(" ", refused));
        return pass == total && extraFails == 0 && badFiles == 0 && refused.Count == ExpectedRefused ? 0 : 1;
    }

    /// <summary>SH-4 encodings in the set that the SH-2 does not have (cache, FPU-control, banked-register and SH-3 forms).</summary>
    const int ExpectedRefused = 35;

    /// <summary>The encodings the set's README lists as behaving differently on the SH-2.</summary>
    static readonly HashSet<string> Incompatible = ["0000000000101011", "0100mmmm00000111", "0100mmmm00001110", "11000011iiiiiiii"];

    sealed class State
    {
        public uint[] R = new uint[16];
        public uint PC, GBR, SR, VBR, MACL, MACH, PR;
    }

    sealed class Case
    {
        public State Initial = new(), Final = new();
        public uint[] Opcodes = new uint[5];
        public bool HasRead, HasWrite;
        public uint ReadAddr, WriteAddr, ReadSize, WriteSize;
        public ulong ReadVal, WriteVal;
    }

    static State ReadState(byte[] b, ref int p)
    {
        int size = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p));
        int q = p + 8;
        uint V(int i) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(q + i * 4));
        var s = new State();
        for (int i = 0; i < 16; i++) s.R[i] = V(i);
        s.PC = V(56); s.GBR = V(57); s.SR = V(58); s.VBR = V(61); s.MACL = V(64); s.MACH = V(65); s.PR = V(66);
        p += size;
        return s;
    }

    static List<Case> Parse(byte[] b)
    {
        var list = new List<Case>();
        int p = 0;
        while (p + 4 <= b.Length && list.Count < 500)
        {
            int full = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p));
            int q = p + 4;
            var c = new Case { Initial = ReadState(b, ref q), Final = ReadState(b, ref q) };
            int csize = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(q));
            int e = q + 12;
            for (int i = 0; i < 4; i++, e += 44)
            {
                var s = b.AsSpan(e);
                uint actions = BinaryPrimitives.ReadUInt32LittleEndian(s);
                if ((actions & 2) != 0)
                {
                    c.HasWrite = true;
                    c.WriteAddr = BinaryPrimitives.ReadUInt32LittleEndian(s[12..]);
                    c.WriteVal = BinaryPrimitives.ReadUInt64LittleEndian(s[16..]);
                    c.WriteSize = BinaryPrimitives.ReadUInt32LittleEndian(s[24..]);
                }
                if ((actions & 1) != 0)
                {
                    c.HasRead = true;
                    c.ReadAddr = BinaryPrimitives.ReadUInt32LittleEndian(s[28..]);
                    c.ReadVal = BinaryPrimitives.ReadUInt64LittleEndian(s[32..]);
                    c.ReadSize = BinaryPrimitives.ReadUInt32LittleEndian(s[40..]);
                }
            }
            q += csize;
            for (int i = 0; i < 5; i++) c.Opcodes[i] = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(q + 8 + i * 4));
            list.Add(c);
            p += full;
        }
        return list;
    }

    /// <summary>The test's memory: the four instruction words from the start PC, the fifth anywhere else, and the one data access.</summary>
    sealed class TestBus : ISh2Bus
    {
        public Case C = null!;
        public uint Base;
        public bool Read, Wrote;
        public string? Error;
        /// <summary>STC SR stores: only the SH-2's status bits of the SH-4's value are compared.</summary>
        public uint WriteMask = 0xFFFFFFFF;

        public ushort Fetch16(uint address)
        {
            long k = ((long)address - Base) / 2;
            return (ushort)(k is >= 0 and <= 3 && ((long)address - Base) % 2 == 0 ? C.Opcodes[k] : C.Opcodes[4]);
        }

        ulong DoRead(uint address, uint size)
        {
            if (!C.HasRead) { Error ??= $"unexpected read {address:X8}"; return 0; }
            if (address != C.ReadAddr || size != C.ReadSize) Error ??= $"read {address:X8}/{size}, expected {C.ReadAddr:X8}/{C.ReadSize}";
            Read = true;
            return C.ReadVal;
        }

        void DoWrite(uint address, uint value, uint size)
        {
            if (!C.HasWrite) { Error ??= $"unexpected write {address:X8}={value:X}"; return; }
            if (address != C.WriteAddr || size != C.WriteSize || value != ((uint)C.WriteVal & WriteMask))
                Error ??= $"write {address:X8}={value:X}/{size}, expected {C.WriteAddr:X8}={C.WriteVal:X}/{C.WriteSize}";
            Wrote = true;
        }

        public byte Read8(uint address) => (byte)DoRead(address, 1);
        public ushort Read16(uint address) => (ushort)DoRead(address, 2);
        public uint Read32(uint address) => (uint)DoRead(address, 4);
        public void Write8(uint address, byte value) => DoWrite(address, value, 1);
        public void Write16(uint address, ushort value) => DoWrite(address, value, 2);
        public void Write32(uint address, uint value) => DoWrite(address, value, 4);
    }

    static (int Pass, int Total, bool NotSh2, string Text) RunFile(string file, int max, ref int show)
    {
        var cases = Parse(File.ReadAllBytes(file));
        var bus = new TestBus();
        var cpu = new Sh2(bus) { StrictAlignment = false, FlatAddressSpace = true };
        int pass = 0, total = 0;
        string first = "";
        int illegal = -1;
        cpu.ExceptionTaken = v => { if (v is 4 or 6) illegal = v; };
        foreach (var c in cases)
        {
            if (total >= max) break;
            total++;
            bus.C = c; bus.Base = c.Initial.PC; bus.Read = bus.Wrote = false; bus.Error = null;
            illegal = -1;
            // STC SR,Rn and STC.L SR,@-Rn: the SH-4's status register has bits the SH-2's does not
            uint rmask = (c.Opcodes[1] & 0xF0FF) is 0x0002 or 0x4003 ? 0x7F7u : 0xFFFFFFFF; // (the test doubles R1 after it)
            bus.WriteMask = rmask;
            var s = c.Initial;
            Array.Copy(s.R, cpu.R, 16);
            cpu.PC = s.PC; cpu.GBR = s.GBR; cpu.SR = s.SR & 0x3F3; cpu.VBR = s.VBR; cpu.MACL = s.MACL; cpu.MACH = s.MACH; cpu.PR = s.PR;
            cpu.Irl = 0; cpu.Sleeping = false;
            // the test's stack for an illegal-instruction exception would be a read of the vector: answer from the set's read
            cpu.Instructions = 0;
            int guard = 0;
            while (cpu.Instructions < 4 && guard++ < 8 && illegal < 0 && !cpu.Sleeping) cpu.Step();
            if (illegal >= 0 && total == 1) return (0, 0, true, "");
            var f = c.Final;
            string? err = bus.Error;
            if (err == null && c.HasRead && !bus.Read) err = "missing read";
            if (err == null && c.HasWrite && !bus.Wrote) err = "missing write";
            if (err == null)
            {
                for (int i = 0; i < 16 && err == null; i++) if (cpu.R[i] != f.R[i] && (rmask == 0xFFFFFFFF || cpu.R[i] != (f.R[i] & rmask))) err = $"R{i}={cpu.R[i]:X8} expected {f.R[i]:X8}";
                if (err == null && cpu.PC != f.PC) err = $"PC={cpu.PC:X8} expected {f.PC:X8}";
                if (err == null && (cpu.SR & 0x3F3) != (f.SR & 0x3F3)) err = $"SR={cpu.SR & 0x3F3:X3} expected {f.SR & 0x3F3:X3}";
                if (err == null && cpu.GBR != f.GBR) err = $"GBR={cpu.GBR:X8} expected {f.GBR:X8}";
                if (err == null && cpu.VBR != f.VBR) err = $"VBR={cpu.VBR:X8} expected {f.VBR:X8}";
                if (err == null && cpu.PR != f.PR) err = $"PR={cpu.PR:X8} expected {f.PR:X8}";
                if (err == null && (cpu.MACH != f.MACH || cpu.MACL != f.MACL)) err = $"MAC={cpu.MACH:X8}:{cpu.MACL:X8} expected {f.MACH:X8}:{f.MACL:X8}";
            }
            if (err == null) pass++;
            else
            {
                if (first.Length == 0) first = $"op {c.Opcodes[1]:X4}: {err}";
                if (show > 0)
                {
                    show--;
                    Console.WriteLine($"      {Path.GetFileName(file)} op {c.Opcodes[1]:X4} PC {s.PC:X8} SR {s.SR & 0x3F3:X3} R0 {s.R[0]:X8}: {err}");
                }
            }
        }
        return (pass, total, false, first);
    }

    /// <summary>Instructions per second of a tight ALU and branch loop, a load / store loop and a multiply-accumulate loop.</summary>
    static int Bench()
    {
        var bus = new BenchBus();
        // loop: ADD #1,R1; MOV.L R1,@R2; MOV.L @R2,R3; DT R0; BF loop (delay none), then BRA back
        ushort[] code = [0xE000, 0x7101, 0x2212, 0x6322, 0x4010, 0x8BFB, 0xAFF9, 0x0009];
        for (int i = 0; i < code.Length; i++) { bus.Mem[0x1000 + i * 2] = (byte)(code[i] >> 8); bus.Mem[0x1001 + i * 2] = (byte)code[i]; }
        var cpu = new Sh2(bus);
        cpu.PC = 0x1000; cpu.R[2] = 0x4000; cpu.SR = 0xF0;
        var sw = Stopwatch.StartNew();
        cpu.Run(200_000_000);
        double s = sw.Elapsed.TotalSeconds;
        Console.WriteLine($"sh2 bench: {cpu.Instructions / s / 1e6:F1} M instructions/s ({cpu.Cycles / s / 1e6:F1} M states/s)");
        return 0;
    }

    sealed class BenchBus : ISh2Bus
    {
        public readonly byte[] Mem = new byte[0x10000];
        public ushort Fetch16(uint a) => (ushort)(Mem[a & 0xFFFF] << 8 | Mem[(a + 1) & 0xFFFF]);
        public byte Read8(uint a) => Mem[a & 0xFFFF];
        public ushort Read16(uint a) => (ushort)(Mem[a & 0xFFFF] << 8 | Mem[(a + 1) & 0xFFFF]);
        public uint Read32(uint a) => BinaryPrimitives.ReadUInt32BigEndian(Mem.AsSpan((int)(a & 0xFFFC)));
        public void Write8(uint a, byte v) => Mem[a & 0xFFFF] = v;
        public void Write16(uint a, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(Mem.AsSpan((int)(a & 0xFFFE)), v);
        public void Write32(uint a, uint v) => BinaryPrimitives.WriteUInt32BigEndian(Mem.AsSpan((int)(a & 0xFFFC)), v);
    }
}
