using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Z80Core;

// z80test [--root <dir containing testroms/>] [--only <file prefix>] [--part ss|zex|zexdoc|zexall] [--max N] [--verbose]
//   The Z80 core alone: the SingleStepTests JSON files (registers, memory, T-states and I/O of one instruction each) and
//   ZEXDOC / ZEXALL run under a minimal CP/M BDOS (functions 2 and 9). Data: scripts/fetch-sms-testroms.sh.
static class Z80Test
{
    public static int Run(string[] a)
    {
        string root = "testroms";
        string? only = null, part = null;
        bool verbose = false;
        int max = int.MaxValue;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--part") part = a[++i];
            else if (a[i] == "--max") max = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--verbose") verbose = true;
        }
        string sms = Path.Combine(root, "sms");
        int failed = 0;
        var sw = Stopwatch.StartNew();
        if (part is null or "ss")
        {
            string d = Path.Combine(sms, "singlestep", "z80");
            if (Directory.Exists(d))
            {
                var (p, t) = RunSingleStep(d, max, only, verbose, Limits.MaxThreads);
                Console.WriteLine($"Z80 single-step: {p}/{t}");
                failed += t - p;
            }
            else { Console.WriteLine($"missing {d}: run scripts/fetch-sms-testroms.sh"); failed++; }
        }
        var zex = new List<string>();
        if (part is null or "zex" or "zexdoc") zex.Add("zexdoc.com");
        if (part is null or "zex" or "zexall") zex.Add("zexall.com");
        if (zex.Count > 0)
        {
            var results = new (bool Ok, string Text)[zex.Count];
            Limits.ForEach(Enumerable.Range(0, zex.Count), Math.Min(2, Limits.MaxThreads), i => results[i] = RunCpm(Path.Combine(sms, "zex", zex[i])));
            for (int i = 0; i < zex.Count; i++)
            {
                Console.WriteLine($"{zex[i]}: {(results[i].Ok ? "pass" : "FAIL")}");
                if (!results[i].Ok || verbose) Console.WriteLine(results[i].Text);
                if (!results[i].Ok) failed++;
            }
        }
        Console.WriteLine($"z80test: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- single-step

    sealed class FlatBus : IZ80Bus
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly List<(ushort Port, byte Val, char Dir)> Ports = [];
        public Queue<byte> PortReads = new();
        public byte Read(ushort a) => Mem[a];
        public void Write(ushort a, byte v) => Mem[a] = v;
        public byte In(ushort p) { byte v = PortReads.Count > 0 ? PortReads.Dequeue() : (byte)0xFF; Ports.Add((p, v, 'r')); return v; }
        public void Out(ushort p, byte v) => Ports.Add((p, v, 'w'));
        public byte InterruptData() => 0xFF;
    }

    static JsonDocument Open(string path)
    {
        using var fs = File.OpenRead(path);
        using Stream s = path.EndsWith(".gz", StringComparison.Ordinal) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return JsonDocument.Parse(ms.ToArray());
    }

    static (int Pass, int Total) RunSingleStep(string dir, int max, string? only, bool verbose, int jobs)
    {
        var files = Directory.GetFiles(dir, "*.json*").Order(StringComparer.Ordinal).ToArray();
        if (only != null) files = [.. files.Where(f => Path.GetFileName(f).StartsWith(only, StringComparison.OrdinalIgnoreCase))];
        int pass = 0, total = 0;
        var lines = new string?[files.Length];
        Limits.ForEach(Enumerable.Range(0, files.Length), jobs, i =>
        {
            var (p, t, first) = RunFile(files[i], max, verbose);
            Interlocked.Add(ref pass, p); Interlocked.Add(ref total, t);
            if (p != t) lines[i] = $"   {Path.GetFileName(files[i]),-18} {p}/{t}  first failure: {first}";
        });
        int shown = 0;
        foreach (var l in lines) if (l != null && shown++ < 200) Console.WriteLine(l);
        return (pass, total);
    }

    static int Get(JsonElement e, string n) => e.GetProperty(n).GetInt32();

    static (int, int, string?) RunFile(string path, int max, bool verbose)
    {
        using var doc = Open(path);
        var bus = new FlatBus();
        var cpu = new Z80(bus);
        int pass = 0, total = 0;
        string? first = null;
        foreach (var t in doc.RootElement.EnumerateArray())
        {
            if (total >= max) break;
            total++;
            var ini = t.GetProperty("initial"); var fin = t.GetProperty("final");
            Array.Clear(bus.Mem); bus.Ports.Clear(); bus.PortReads.Clear();
            foreach (var r in ini.GetProperty("ram").EnumerateArray()) bus.Mem[r[0].GetInt32()] = (byte)r[1].GetInt32();
            if (t.TryGetProperty("ports", out var ports))
                foreach (var p in ports.EnumerateArray()) if (p[2].GetString() == "r") bus.PortReads.Enqueue((byte)p[1].GetInt32());
            Load(cpu, ini);
            cpu.Cycles = 0;
            cpu.Step();
            string? err = Compare(cpu, bus, fin, t);
            if (err == null) pass++;
            else
            {
                first ??= $"{t.GetProperty("name").GetString()}: {err}";
                if (verbose) Console.WriteLine($"      {t.GetProperty("name").GetString()}: {err}");
            }
        }
        return (pass, total, first);
    }

    static void Load(Z80 c, JsonElement s)
    {
        c.PC = (ushort)Get(s, "pc"); c.SP = (ushort)Get(s, "sp");
        c.A = (byte)Get(s, "a"); c.B = (byte)Get(s, "b"); c.C = (byte)Get(s, "c"); c.D = (byte)Get(s, "d"); c.E = (byte)Get(s, "e");
        c.H = (byte)Get(s, "h"); c.L = (byte)Get(s, "l"); c.I = (byte)Get(s, "i"); c.R = (byte)Get(s, "r");
        c.AF = (ushort)(c.A << 8 | Get(s, "f"));
        c.WZ = (ushort)Get(s, "wz"); c.IX = (ushort)Get(s, "ix"); c.IY = (ushort)Get(s, "iy");
        c.AF2 = (ushort)Get(s, "af_"); c.BC2 = (ushort)Get(s, "bc_"); c.DE2 = (ushort)Get(s, "de_"); c.HL2 = (ushort)Get(s, "hl_");
        c.IM = (byte)Get(s, "im"); c.Iff1 = Get(s, "iff1") != 0; c.Iff2 = Get(s, "iff2") != 0;
        c.Q = (byte)Get(s, "q"); c.LastLdAir = Get(s, "p") != 0;
        // "ei" says the previous instruction was EI; the test runs one instruction with no interrupt line, so it only matters
        // as the starting value of the flag
        c.EiDelay = Get(s, "ei") != 0;
        c.Halted = false; c.IrqLine = false; c.NmiPending = false;
    }

    static string? Compare(Z80 c, FlatBus bus, JsonElement fin, JsonElement t)
    {
        var errs = new List<string>();
        void R(string n, int have) { int exp = Get(fin, n); if (have != exp) errs.Add($"{n}={have:X} want {exp:X}"); }
        R("pc", c.PC); R("sp", c.SP); R("a", c.A); R("f", c.F); R("b", c.B); R("c", c.C); R("d", c.D); R("e", c.E);
        R("h", c.H); R("l", c.L); R("i", c.I); R("r", c.R); R("wz", c.WZ); R("ix", c.IX); R("iy", c.IY);
        R("af_", c.AF2); R("bc_", c.BC2); R("de_", c.DE2); R("hl_", c.HL2); R("im", c.IM);
        R("iff1", c.Iff1 ? 1 : 0); R("iff2", c.Iff2 ? 1 : 0); R("q", c.Q); R("p", c.LastLdAir ? 1 : 0); R("ei", c.EiDelay ? 1 : 0);
        foreach (var r in fin.GetProperty("ram").EnumerateArray())
        {
            int a = r[0].GetInt32();
            if (bus.Mem[a] != r[1].GetInt32()) { errs.Add($"[{a:X4}]={bus.Mem[a]:X2} want {r[1].GetInt32():X2}"); break; }
        }
        int want = t.GetProperty("cycles").GetArrayLength();
        if (c.Cycles != want) errs.Add($"T {c.Cycles} want {want}");
        if (t.TryGetProperty("ports", out var ports))
        {
            int k = 0;
            foreach (var p in ports.EnumerateArray())
            {
                if (k >= bus.Ports.Count) { errs.Add("missing port access"); break; }
                var (port, val, dir) = bus.Ports[k++];
                if (port != p[0].GetInt32() || val != p[1].GetInt32() || dir != p[2].GetString()![0])
                { errs.Add($"port {dir}{port:X4}={val:X2} want {p[2].GetString()}{p[0].GetInt32():X4}={p[1].GetInt32():X2}"); break; }
            }
            if (k < bus.Ports.Count && errs.Count == 0) errs.Add("extra port access");
        }
        else if (bus.Ports.Count > 0) errs.Add("unexpected port access");
        return errs.Count == 0 ? null : string.Join(", ", errs);
    }

    // ---------------------------------------------------------------- CP/M

    sealed class CpmBus : IZ80Bus
    {
        public readonly byte[] Mem = new byte[0x10000];
        public byte Read(ushort a) => Mem[a];
        public void Write(ushort a, byte v) => Mem[a] = v;
        public byte In(ushort p) => 0xFF;
        public void Out(ushort p, byte v) { }
        public byte InterruptData() => 0xFF;
    }

    /// <summary>Runs a CP/M .com program: loaded at 0100h, BDOS calls at 0005h handled here (2 = print E, 9 = print the
    /// $-terminated string at DE), a jump to 0000h ends it. Passes when the output has no "ERROR".</summary>
    static (bool, string) RunCpm(string path)
    {
        if (!File.Exists(path)) return (false, $"missing {path}: run scripts/fetch-sms-testroms.sh");
        var bus = new CpmBus();
        byte[] prog = File.ReadAllBytes(path);
        Array.Copy(prog, 0, bus.Mem, 0x100, Math.Min(prog.Length, 0xFE00 - 0x100));
        // 0005h: JP FE00h (the BDOS entry; 0006h-0007h tell the program the top of memory, which zex uses for its stack)
        bus.Mem[5] = 0xC3; bus.Mem[6] = 0x00; bus.Mem[7] = 0xFE; bus.Mem[0xFE00] = 0xC9;
        var cpu = new Z80(bus) { PC = 0x100, SP = 0xFE00 };
        var output = new StringBuilder();
        long limit = 60_000_000_000;
        while (cpu.Cycles < limit)
        {
            if (cpu.PC == 0x0005)
            {
                if (cpu.C == 2) output.Append((char)cpu.E);
                else if (cpu.C == 9) for (int a = cpu.DE; bus.Mem[a] != '$' && output.Length < 1 << 20; a = (a + 1) & 0xFFFF) output.Append((char)bus.Mem[a]);
            }
            else if (cpu.PC == 0x0000) break;
            cpu.Step();
        }
        string text = output.ToString();
        bool ok = cpu.PC == 0 && !text.Contains("ERROR", StringComparison.Ordinal) && text.Contains("Tests complete", StringComparison.Ordinal);
        return (ok, text.Replace("\r", "", StringComparison.Ordinal));
    }
}
