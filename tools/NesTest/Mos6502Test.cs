using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Mos6502Core;

// mos6502test [--root <dir containing testroms/>] [--set 6502|synertek65c02|wdc65c02|rockwell65c02] [--only <file prefix>]
//             [--part ss|dormann] [--max N] [--verbose]
//   The 6502 family core alone: the SingleStepTests 65x02 JSON files (registers, memory and every bus cycle of one instruction)
//   for the NMOS 6502, the 65SC02 (Synertek), the WDC and Rockwell 65C02; Klaus Dormann's functional tests (6502 and 65C02
//   extended opcodes) and his decimal-mode test, assembled here from its source for the NMOS and CMOS flag rules.
//   Data: scripts/fetch-atari-testroms.sh.
static class Mos6502Test
{
    static readonly (string Folder, Mos6502Variant Variant)[] Sets =
    [
        ("6502", Mos6502Variant.Nmos),
        ("synertek65c02", Mos6502Variant.Cmos65SC02),
        ("wdc65c02", Mos6502Variant.Wdc65C02),
        ("rockwell65c02", Mos6502Variant.Rockwell65C02),
    ];

    public static int Run(string[] a)
    {
        string root = "testroms";
        string? only = null, part = null, set = null;
        bool verbose = false;
        int max = int.MaxValue;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--part") part = a[++i];
            else if (a[i] == "--set") set = a[++i];
            else if (a[i] == "--max") max = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else if (a[i] == "--verbose") verbose = true;
        }
        string dir = Path.Combine(root, "atari");
        int failed = 0;
        var sw = Stopwatch.StartNew();
        if (part is null or "ss")
        {
            foreach (var (folder, variant) in Sets)
            {
                if (set != null && set != folder) continue;
                string d = Path.Combine(dir, "singlestep", folder);
                if (!Directory.Exists(d)) { Console.WriteLine($"missing {d}: run scripts/fetch-atari-testroms.sh"); failed++; continue; }
                var (p, t) = RunSingleStep(d, variant, max, only, verbose);
                Console.WriteLine($"{folder} single-step: {p}/{t}");
                failed += t - p;
            }
        }
        if (part is null or "dormann")
        {
            string d = Path.Combine(dir, "dormann");
            failed += Report("6502 functional", RunFunctional(Path.Combine(d, "6502_functional_test.bin"), Mos6502Variant.Nmos, 0x3469));
            failed += Report("65C02 functional", RunFunctional(Path.Combine(d, "6502_functional_test.bin"), Mos6502Variant.Wdc65C02, 0x3469));
            failed += Report("65C02 extended opcodes", RunFunctional(Path.Combine(d, "65C02_extended_opcodes_test.bin"), Mos6502Variant.Wdc65C02, 0x24F1));
            failed += Report("6502 decimal", RunDecimal(Path.Combine(d, "6502_decimal_test.a65"), Mos6502Variant.Nmos));
            failed += Report("65C02 decimal", RunDecimal(Path.Combine(d, "6502_decimal_test.a65"), Mos6502Variant.Wdc65C02));
        }
        Console.WriteLine($"mos6502test: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }

    static int Report(string name, string? error)
    {
        Console.WriteLine($"{name}: {error ?? "pass"}");
        return error == null ? 0 : 1;
    }

    // ---------------------------------------------------------------- single-step

    sealed class TraceBus : IMos6502Bus
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly List<(ushort Address, byte Value, bool Write)> Cycles = [];
        public byte Read(ushort a) { byte v = Mem[a]; Cycles.Add((a, v, false)); return v; }
        public void Write(ushort a, byte v) { Mem[a] = v; Cycles.Add((a, v, true)); }
    }

    static JsonDocument Open(string path)
    {
        using var fs = File.OpenRead(path);
        using Stream s = path.EndsWith(".gz", StringComparison.Ordinal) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return JsonDocument.Parse(ms.ToArray());
    }

    static (int Pass, int Total) RunSingleStep(string dir, Mos6502Variant variant, int max, string? only, bool verbose)
    {
        // WDC's WAI and STP have no tests (the files are empty)
        var files = Directory.GetFiles(dir, "*.json*").Where(f => new FileInfo(f).Length > 64).Order(StringComparer.Ordinal).ToArray();
        if (only != null) files = [.. files.Where(f => Path.GetFileName(f).StartsWith(only, StringComparison.OrdinalIgnoreCase))];
        int pass = 0, total = 0;
        var lines = new string?[files.Length];
        Limits.ForEach(Enumerable.Range(0, files.Length), Limits.MaxThreads, i =>
        {
            var (p, t, first) = RunFile(files[i], variant, max, verbose);
            Interlocked.Add(ref pass, p); Interlocked.Add(ref total, t);
            if (p != t) lines[i] = $"   {Path.GetFileName(files[i]),-12} {p}/{t}  first failure: {first}";
        });
        int shown = 0;
        foreach (var l in lines) if (l != null && shown++ < 300) Console.WriteLine(l);
        return (pass, total);
    }

    static int Get(JsonElement e, string n) => e.GetProperty(n).GetInt32();

    static (int, int, string?) RunFile(string path, Mos6502Variant variant, int max, bool verbose)
    {
        using var doc = Open(path);
        var bus = new TraceBus();
        var cpu = new Mos6502(bus, variant);
        int pass = 0, total = 0;
        string? first = null;
        foreach (var t in doc.RootElement.EnumerateArray())
        {
            if (total >= max) break;
            total++;
            var ini = t.GetProperty("initial"); var fin = t.GetProperty("final");
            foreach (var r in ini.GetProperty("ram").EnumerateArray()) bus.Mem[r[0].GetInt32()] = (byte)r[1].GetInt32();
            cpu.PowerOn();
            cpu.Jump((ushort)Get(ini, "pc"));
            cpu.S = (byte)Get(ini, "s"); cpu.A = (byte)Get(ini, "a"); cpu.X = (byte)Get(ini, "x"); cpu.Y = (byte)Get(ini, "y");
            cpu.P = (byte)Get(ini, "p");
            bus.Cycles.Clear();
            cpu.Step();
            string? err = Compare(cpu, bus, fin, t);
            if (err == null) pass++;
            else
            {
                first ??= $"{t.GetProperty("name").GetString()}: {err}";
                if (verbose) Console.WriteLine($"      {t.GetProperty("name").GetString()}: {err}");
            }
            foreach (var r in fin.GetProperty("ram").EnumerateArray()) bus.Mem[r[0].GetInt32()] = 0;
            foreach (var r in ini.GetProperty("ram").EnumerateArray()) bus.Mem[r[0].GetInt32()] = 0;
            foreach (var c in bus.Cycles) bus.Mem[c.Address] = 0;
        }
        return (pass, total, first);
    }

    static string? Compare(Mos6502 c, TraceBus bus, JsonElement fin, JsonElement t)
    {
        var errs = new List<string>();
        void R(string n, int have) { int exp = Get(fin, n); if (have != exp) errs.Add($"{n}={have:X} want {exp:X}"); }
        R("pc", c.PC); R("s", c.S); R("a", c.A); R("x", c.X); R("y", c.Y); R("p", c.P);
        foreach (var r in fin.GetProperty("ram").EnumerateArray())
        {
            int a = r[0].GetInt32();
            if (bus.Mem[a] != r[1].GetInt32()) { errs.Add($"[{a:X4}]={bus.Mem[a]:X2} want {r[1].GetInt32():X2}"); break; }
        }
        var cycles = t.GetProperty("cycles");
        int k = 0;
        foreach (var cy in cycles.EnumerateArray())
        {
            if (k >= bus.Cycles.Count) { errs.Add($"{cycles.GetArrayLength()} cycles, made {bus.Cycles.Count}"); break; }
            var (addr, val, write) = bus.Cycles[k++];
            bool wantWrite = cy[2].GetString() == "write";
            // the CMOS sets' decimal ADC / SBC immediate read one fixed address per file in the extra cycle (an artefact of the
            // generator: 0056h, 007Fh, 0059h, 0000h); any address is accepted there
            bool anyAddress = k == 3 && cycles.GetArrayLength() == 3 && c.Variant != Mos6502Variant.Nmos
                && t.GetProperty("name").GetString() is { } name && (name.StartsWith("69 ", StringComparison.Ordinal) || name.StartsWith("e9 ", StringComparison.Ordinal));
            if ((addr != cy[0].GetInt32() && !anyAddress) || (val != cy[1].GetInt32() && !anyAddress) || write != wantWrite)
            {
                errs.Add($"cycle {k}: {(write ? "w" : "r")} {addr:X4}={val:X2} want {(wantWrite ? "w" : "r")} {cy[0].GetInt32():X4}={cy[1].GetInt32():X2}");
                break;
            }
        }
        if (errs.Count == 0 && k < bus.Cycles.Count) errs.Add($"{cycles.GetArrayLength()} cycles, made {bus.Cycles.Count}");
        return errs.Count == 0 ? null : string.Join(", ", errs);
    }

    // ---------------------------------------------------------------- Klaus Dormann's programs

    sealed class FlatBus : IMos6502Bus
    {
        public readonly byte[] Mem = new byte[0x10000];
        public byte Read(ushort a) => Mem[a];
        public void Write(ushort a, byte v) => Mem[a] = v;
    }

    /// <summary>Runs a functional test image (loaded at 0, started at 0400h) until it loops on itself: the loop at
    /// <paramref name="success"/> is a pass, any other is the failing test's trap.</summary>
    static string? RunFunctional(string path, Mos6502Variant variant, ushort success)
    {
        if (!File.Exists(path)) return $"missing {path}: run scripts/fetch-atari-testroms.sh";
        var bus = new FlatBus();
        File.ReadAllBytes(path).AsSpan(0, 0x10000).CopyTo(bus.Mem);
        var cpu = new Mos6502(bus, variant);
        cpu.Jump(0x400);
        for (long n = 0; n < 200_000_000; n++)
        {
            ushort pc = cpu.PC;
            cpu.Step();
            if (cpu.PC == pc) return pc == success ? null : $"trapped at {pc:X4} (A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} P={cpu.P:X2})";
        }
        return $"no end after 200M instructions (PC {cpu.PC:X4})";
    }

    /// <summary>Assembles the decimal-mode test from its as65 source (all flag checks on, for the NMOS or the 65C02 rules), runs
    /// it, and reads its ERROR byte.</summary>
    static string? RunDecimal(string path, Mos6502Variant variant)
    {
        if (!File.Exists(path)) return $"missing {path}: run scripts/fetch-atari-testroms.sh";
        bool cmos = variant != Mos6502Variant.Nmos;
        string src = ConvertAs65(File.ReadAllLines(path), new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["cputype"] = cmos ? 1 : 0, ["vld_bcd"] = 0, ["chk_a"] = 1, ["chk_n"] = 1, ["chk_v"] = 1, ["chk_z"] = 1, ["chk_c"] = 1,
        });
        string tmp = Path.Combine(Path.GetTempPath(), $"br-decimal-{Environment.ProcessId}-{(cmos ? "c" : "n")}.s");
        File.WriteAllText(tmp, src);
        byte[] image;
        try { image = new Asm6502().Assemble(tmp, 0, 0x10000, 0); }
        finally { File.Delete(tmp); }
        var bus = new FlatBus();
        image.CopyTo(bus.Mem);
        var cpu = new Mos6502(bus, variant);
        cpu.Jump(0x200);
        for (long n = 0; n < 100_000_000; n++)
        {
            ushort pc = cpu.PC;
            cpu.Step();
            if (cpu.PC == pc)
            {
                // ERROR is the 12th zero-page variable
                byte error = bus.Mem[11];
                return error == 0 ? null : $"failed at N1={bus.Mem[0]:X2} N2={bus.Mem[1]:X2} (decimal A={bus.Mem[4]:X2} P={bus.Mem[5]:X2}, predicted A={bus.Mem[6]:X2})";
            }
        }
        return "no end";
    }

    /// <summary>Turns the as65 source of the decimal test into the subset <see cref="Asm6502"/> reads: conditional blocks
    /// evaluated with <paramref name="defines"/>, labels given colons, ds / db / org as directives, the end-of-test macro as a
    /// jump to itself.</summary>
    static string ConvertAs65(string[] lines, Dictionary<string, int> defines)
    {
        var sb = new StringBuilder();
        var keep = new Stack<bool>();
        bool inMacro = false;
        foreach (string raw in lines)
        {
            string line = raw;
            int semi = line.IndexOf(';', StringComparison.Ordinal);
            if (semi >= 0) line = line[..semi];
            line = line.TrimEnd();
            string t = line.Trim();
            if (t.Length == 0) continue;
            string[] words = t.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (inMacro) { if (words[0] == "endm") inMacro = false; continue; }
            if (words.Length > 1 && words[1] == "macro") { inMacro = true; continue; }
            if (words[0] == "if")
            {
                string cond = t[2..].Trim();
                bool ne = cond.Contains("!=", StringComparison.Ordinal);
                string[] parts = cond.Split(ne ? "!=" : "=");
                int lhs = defines[parts[0].Trim()], rhs = int.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
                keep.Push((keep.Count == 0 || keep.Peek()) && (ne ? lhs != rhs : lhs == rhs));
                continue;
            }
            if (words[0] == "endif") { keep.Pop(); continue; }
            if (keep.Count > 0 && !keep.Peek()) continue;
            if (words.Length > 1 && words[1] == "=" && defines.TryGetValue(words[0], out int value))
            {
                sb.Append(words[0]).Append(" = ").Append(value).Append('\n');
                continue;
            }
            if (words[0] is "bss" or "code" or "end") continue;
            if (words[0] == "end_of_test") { sb.Append("    jmp *\n"); continue; }
            string label = "";
            string rest = t;
            if (!char.IsWhiteSpace(line[0]) && !(words.Length > 1 && words[1] == "="))
            {
                label = words[0] + ":";
                rest = t[words[0].Length..].Trim();
            }
            if (rest.StartsWith("org ", StringComparison.Ordinal)) rest = ".org " + rest[4..];
            else if (rest.StartsWith("ds ", StringComparison.Ordinal)) rest = ".res " + rest[3..];
            else if (rest.StartsWith("db ", StringComparison.Ordinal)) rest = ".byte " + rest[3..];
            else if (rest == "end_of_test") rest = "jmp *";
            sb.Append(label).Append("    ").Append(rest).Append('\n');
        }
        return sb.ToString();
    }
}
