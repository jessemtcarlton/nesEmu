using System.Buffers.Binary;
using System.IO.Compression;
using GbaCore;

/// <summary>
/// The SingleStepTests ARM7TDMI suites (testroms/gba/singlestep/arm7tdmi, scripts/fetch-gba-testroms.sh; binary .json.bin
/// form): each test sets every register of every mode and the two prefetched opcodes, runs one instruction, and compares the
/// registers and every bus transaction (instruction read / read / write, width, address, written value, N/S/code kind, and the
/// cycle it happens in, which counts the internal cycles). Results per file.
/// </summary>
static class GbaCpuTest
{
    /// <summary>Tests that differ only in the C flag after a multiply with S set. The ARM documents that value as meaningless;
    /// the core leaves C unchanged (docs/cleanroom/GBACORE.md).</summary>
    public static int KnownDivergent;

    readonly record struct Txn(int Kind, int Size, uint Addr, uint Data, int Cycle, int Access);

    sealed class StepBus : IArmBus
    {
        public uint OpAddr, Op;
        public Txn[] Want = [];
        public readonly List<Txn> Got = [];
        int _cycle;

        public void Begin() { Got.Clear(); _cycle = 0; }

        public uint Read(uint address, int size, bool sequential, bool code)
        {
            _cycle++;
            uint d;
            int i = Got.Count;
            if (i < Want.Length && Want[i].Kind != 2 && Want[i].Addr == address && Want[i].Size == size) d = Want[i].Data;
            else if (code && address == OpAddr) d = Op;
            else d = size == 4 ? address : size == 2 ? address & 0xFFFF : address & 0xFF;
            Got.Add(new Txn(code ? 0 : 1, size, address, d, _cycle, (sequential ? 1 : 0) | (code ? 2 : 0)));
            return d;
        }

        public void Write(uint address, int size, uint value, bool sequential)
        {
            // the tests stamp a write with the cycle count before it, a read with the count after it
            Got.Add(new Txn(2, size, address, value, _cycle, sequential ? 1 : 0));
            _cycle++;
        }

        public void Idle() => _cycle++;
    }

    sealed record State(uint[] R, uint[] Fiq, uint[] Svc, uint[] Abt, uint[] Irq, uint[] Und, uint Cpsr, uint[] Spsr, uint[] Pipe, uint Access);

    static State ReadState(ReadOnlySpan<byte> s, ref int p)
    {
        int size = BinaryPrimitives.ReadInt32LittleEndian(s[p..]);
        var v = new uint[40];
        for (int i = 0; i < 40; i++) v[i] = BinaryPrimitives.ReadUInt32LittleEndian(s[(p + 8 + i * 4)..]);
        p += size;
        return new State(v[0..16], v[16..23], v[23..25], v[25..27], v[27..29], v[29..31], v[31], v[32..37], v[37..39], v[39]);
    }

    static readonly int[] SpsrModes = [Arm7.ModeFiq, Arm7.ModeSvc, Arm7.ModeAbt, Arm7.ModeIrq, Arm7.ModeUnd];

    static void SetUp(Arm7 c, State s)
    {
        c.Halted = false;
        c.IrqLine = false;
        c.Cpsr = Arm7.ModeUser;
        for (int i = 0; i < 16; i++) c.R[i] = s.R[i];
        for (int i = 0; i < 7; i++) c.SetBanked(Arm7.ModeFiq, 8 + i, s.Fiq[i]);
        c.SetBanked(Arm7.ModeSvc, 13, s.Svc[0]); c.SetBanked(Arm7.ModeSvc, 14, s.Svc[1]);
        c.SetBanked(Arm7.ModeAbt, 13, s.Abt[0]); c.SetBanked(Arm7.ModeAbt, 14, s.Abt[1]);
        c.SetBanked(Arm7.ModeIrq, 13, s.Irq[0]); c.SetBanked(Arm7.ModeIrq, 14, s.Irq[1]);
        c.SetBanked(Arm7.ModeUnd, 13, s.Und[0]); c.SetBanked(Arm7.ModeUnd, 14, s.Und[1]);
        for (int i = 0; i < 5; i++) c.SetBankedSpsr(SpsrModes[i], s.Spsr[i]);
        c.Cpsr = s.Cpsr;
        c.SetPipeline(s.Pipe[0], s.Pipe[1], (s.Access & 1) != 0);
    }

    /// <summary>Register differences against the expected final state ("" when none). Leaves the CPU in user mode.</summary>
    static string Compare(Arm7 c, State f)
    {
        var sb = new System.Text.StringBuilder();
        uint cpsr = c.Cpsr;
        if (cpsr != f.Cpsr) sb.Append($" CPSR {cpsr:X8}/{f.Cpsr:X8}");
        for (int i = 0; i < 5; i++)
        {
            uint got = c.BankedSpsr(SpsrModes[i]);
            if (got != f.Spsr[i]) sb.Append($" SPSR{i} {got:X8}/{f.Spsr[i]:X8}");
        }
        c.SwitchMode(Arm7.ModeUser);
        for (int i = 0; i < 16; i++) if (c.R[i] != f.R[i]) sb.Append($" R{i} {c.R[i]:X8}/{f.R[i]:X8}");
        for (int i = 0; i < 7; i++)
        {
            uint got = c.GetBanked(Arm7.ModeFiq, 8 + i);
            if (got != f.Fiq[i]) sb.Append($" R{8 + i}_fiq {got:X8}/{f.Fiq[i]:X8}");
        }
        void Pair(int mode, uint[] want, string n)
        {
            for (int k = 0; k < 2; k++)
            {
                uint got = c.GetBanked(mode, 13 + k);
                if (got != want[k]) sb.Append($" R{13 + k}_{n} {got:X8}/{want[k]:X8}");
            }
        }
        Pair(Arm7.ModeSvc, f.Svc, "svc"); Pair(Arm7.ModeAbt, f.Abt, "abt"); Pair(Arm7.ModeIrq, f.Irq, "irq"); Pair(Arm7.ModeUnd, f.Und, "und");
        if (c.PrevFetched != f.Pipe[0] || c.LastFetched != f.Pipe[1]) sb.Append($" pipe {c.PrevFetched:X8},{c.LastFetched:X8}/{f.Pipe[0]:X8},{f.Pipe[1]:X8}");
        return sb.ToString();
    }

    static string CompareBus(List<Txn> got, Txn[] want)
    {
        if (got.Count != want.Length) return $" {got.Count} transactions/{want.Length}: " + string.Join(" ", got.Select(T)) + " | " + string.Join(" ", want.Select(T));
        for (int i = 0; i < want.Length; i++)
        {
            var g = got[i]; var w = want[i];
            bool dataMatters = w.Kind == 2;
            if (g.Kind != w.Kind || g.Size != w.Size || g.Addr != w.Addr || (dataMatters && g.Data != w.Data) || g.Cycle != w.Cycle
                || (g.Access & 3) != (w.Access & 3))
                return $" txn {i}: {T(g)} / {T(w)}";
        }
        return "";
    }

    static string T(Txn t) => $"{"IRW"[t.Kind]}{t.Size}@{t.Addr:X8}={t.Data:X}c{t.Cycle}a{t.Access}";

    /// <summary>Runs every file; prints a line per file and returns (passed, total).</summary>
    public static (int Pass, int Total) Run(string dir, int maxPerFile, string? only, bool verbose)
    {
        var files = Directory.GetFiles(dir, "*.json.bin*").Order(StringComparer.Ordinal).ToArray();
        if (only != null) files = [.. files.Where(f => Path.GetFileName(f).StartsWith(only, StringComparison.OrdinalIgnoreCase))];
        int pass = 0, total = 0;
        foreach (var f in files)
        {
            var (p, t, first) = RunFile(f, maxPerFile, verbose);
            pass += p; total += t;
            string name = Path.GetFileName(f).Replace(".json.bin.gz", "", StringComparison.Ordinal).Replace(".json.bin", "", StringComparison.Ordinal);
            Console.WriteLine($"   {name,-34} {p,6}/{t,-6} {(p == t ? "" : "first failure:" + first)}");
        }
        return (pass, total);
    }

    static bool IsMultiplyCarryOnly(string err, Arm7 c, State fin, uint op, string path)
    {
        string name = Path.GetFileName(path);
        bool mul = name.StartsWith("arm_mul", StringComparison.Ordinal) || (name.StartsWith("thumb_data_proc", StringComparison.Ordinal) && (op & 0xFFC0) == 0x4340);
        if (!mul) return false;
        // the only difference is CPSR, in bit 29
        string want = $" CPSR {(fin.Cpsr ^ 0x20000000):X8}/{fin.Cpsr:X8}";
        _ = c;
        return err == want;
    }

    static byte[] Load(string path)
    {
        using var fs = File.OpenRead(path);
        using Stream s = path.EndsWith(".gz", StringComparison.Ordinal) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    static (int, int, string?) RunFile(string path, int max, bool verbose)
    {
        var data = Load(path);
        var s = data.AsSpan();
        if (BinaryPrimitives.ReadUInt32LittleEndian(s) != 0xD33DBAE0) return (0, 1, " not a SingleStepTests binary file");
        int count = BinaryPrimitives.ReadInt32LittleEndian(s[4..]);
        int p = 8;
        var gba = new Gba();
        var bus = new StepBus();
        var cpu = gba.Cpu;
        cpu.TestBus = bus;
        int pass = 0, total = 0;
        string? first = null;
        for (int n = 0; n < count && total < max; n++)
        {
            int start = p;
            int size = BinaryPrimitives.ReadInt32LittleEndian(s[p..]);
            p += 4;
            var ini = ReadState(s, ref p);
            var fin = ReadState(s, ref p);
            int tsize = BinaryPrimitives.ReadInt32LittleEndian(s[p..]);
            int tcount = BinaryPrimitives.ReadInt32LittleEndian(s[(p + 8)..]);
            var want = new Txn[tcount];
            for (int i = 0; i < tcount; i++)
            {
                int q = p + 12 + i * 24;
                want[i] = new Txn(BinaryPrimitives.ReadInt32LittleEndian(s[q..]), BinaryPrimitives.ReadInt32LittleEndian(s[(q + 4)..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(s[(q + 8)..]), BinaryPrimitives.ReadUInt32LittleEndian(s[(q + 12)..]),
                    BinaryPrimitives.ReadInt32LittleEndian(s[(q + 16)..]), BinaryPrimitives.ReadInt32LittleEndian(s[(q + 20)..]));
            }
            p += tsize;
            int osize = BinaryPrimitives.ReadInt32LittleEndian(s[p..]);
            bus.Op = BinaryPrimitives.ReadUInt32LittleEndian(s[(p + 8)..]);
            bus.OpAddr = BinaryPrimitives.ReadUInt32LittleEndian(s[(p + 12)..]);
            p = start + size;
            _ = osize;
            total++;
            bus.Want = want;
            bus.Begin();
            SetUp(cpu, ini);
            string err;
            try
            {
                cpu.Step();
                err = CompareBus(bus.Got, want) + Compare(cpu, fin);
            }
            catch (Exception e) when (e is IndexOutOfRangeException or InvalidOperationException or ArgumentException)
            {
                err = " threw " + e.GetType().Name;
            }
            if (err.Length == 0) pass++;
            else if (IsMultiplyCarryOnly(err, cpu, fin, ini.Pipe[0], path)) { pass++; KnownDivergent++; }
            else
            {
                first ??= $" #{n} op {ini.Pipe[0]:X8}{err}";
                if (verbose) Console.WriteLine($"      #{n} op {ini.Pipe[0]:X8} cpsr {ini.Cpsr:X8}{err}\n         got  {string.Join(" ", bus.Got.Select(T))}\n         want {string.Join(" ", want.Select(T))}");
            }
        }
        cpu.TestBus = null;
        return (pass, total, first);
    }
}
