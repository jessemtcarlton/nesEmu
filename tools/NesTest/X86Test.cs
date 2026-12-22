using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using X86Core;

// x86test [--dir <folder of .MOO.gz>] [--only <file prefix>] [--max N] [--jobs N] [--show N]; x86test extra
//   The 80386 core alone: the SingleStepTests 80386 real-mode suite (MOO format: registers and memory before and after one
//   instruction, recorded on a 386EX), with the published undefined-flag masks (80386.csv) and revocation list, plus the
//   hand-written protected-mode, paging, V86, task and FPU checks of X86Test.Extra.cs. Data: scripts/fetch-x86-testroms.sh
//   (default folder testroms/x86/80386/v1_ex_real_mode).
static partial class X86Test
{
    public static int Run(string[] a)
    {
        string dir = Path.Combine("testroms", "x86", "80386", "v1_ex_real_mode");
        string? only = null;
        int max = int.MaxValue, jobs = 1, show = 0;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--dir") dir = a[++i];
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--max") max = int.Parse(a[++i], CultureInfo.InvariantCulture);
            else if (a[i] == "--jobs") jobs = Math.Clamp(int.Parse(a[++i], CultureInfo.InvariantCulture), 1, Limits.MaxThreads);
            else if (a[i] == "--show") show = int.Parse(a[++i], CultureInfo.InvariantCulture);
        }
        var sw = Stopwatch.StartNew();
        int extraFailed = RunExtra();
        Console.WriteLine($"386 extra checks: {(extraFailed == 0 ? "all passed" : extraFailed + " failed")}");
        if (only == "extra") return extraFailed == 0 ? 0 : 1;
        if (!Directory.Exists(dir))
        {
            Console.WriteLine($"missing {dir}: run scripts/fetch-x86-testroms.sh");
            return 1;
        }
        var masks = LoadMasks(Path.Combine(dir, "..", "80386.csv"));
        var revoked = LoadRevoked(Path.Combine(dir, "..", "revocation_list.txt"));
        var files = Directory.GetFiles(dir, "*.MOO.gz").Order(StringComparer.Ordinal).ToArray();
        if (only != null) files = [.. files.Where(f => Path.GetFileName(f).StartsWith(only, StringComparison.OrdinalIgnoreCase))];
        long pass = 0, total = 0;
        var lines = new string?[files.Length];
        var clean = new bool[files.Length];
        int shown = 0;
        Limits.ForEach(Enumerable.Range(0, files.Length), jobs, i =>
        {
            string name = Path.GetFileName(files[i])[..^7];
            var (p, t, text) = RunFile(files[i], FlagMask(masks, name), revoked, max, show, ref shown);
            Interlocked.Add(ref pass, p);
            Interlocked.Add(ref total, t);
            clean[i] = p == t;
            lines[i] = $"   {name,-12} {p}/{t}" + (p != t ? "  " + text : "");
        });
        for (int i = 0; i < files.Length; i++) if (!clean[i] || files.Length <= 4) Console.WriteLine(lines[i]);
        int filesPassed = clean.Count(c => c);
        Console.WriteLine($"386 single-step (real mode): {pass}/{total} tests, {filesPassed}/{files.Length} files clean, {sw.Elapsed.TotalSeconds:F0} s");
        return pass == total && extraFailed == 0 ? 0 : 1;
    }

    static Dictionary<string, uint> LoadMasks(string path)
    {
        var d = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return d;
        var lines = File.ReadAllLines(path);
        var head = lines[0].Split(',');
        int iop = Array.IndexOf(head, "op"), iex = Array.IndexOf(head, "ex"), imask = Array.IndexOf(head, "f_umask");
        foreach (var l in lines.Skip(1))
        {
            var c = l.Split(',');
            if (c.Length <= imask || c[imask].Length == 0) continue;
            string key = c[iop] + (c[iex].Length > 0 ? "." + c[iex] : "");
            d[key] = uint.Parse(c[imask].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        return d;
    }

    static HashSet<string> LoadRevoked(string path) =>
        File.Exists(path) ? [.. File.ReadAllLines(path).Where(l => l.Length == 40 && !l.StartsWith('#'))] : [];

    /// <summary>The defined-flags mask for a file name like "6766F7.6" (size prefixes removed for the table lookup).</summary>
    static uint FlagMask(Dictionary<string, uint> masks, string name)
    {
        string key = name;
        while (key.StartsWith("66", StringComparison.Ordinal) || key.StartsWith("67", StringComparison.Ordinal)) key = key[2..];
        if (masks.TryGetValue(key, out uint m)) return m | 0xFFFF0000;
        string bare = key.Split('.')[0];
        return masks.TryGetValue(bare, out m) ? m | 0xFFFF0000 : 0xFFFFFFFF;
    }

    sealed class TestBus : IX86Bus
    {
        public bool Shut;
        public byte Read8(uint address) => 0xFF;
        public ushort Read16(uint address) => 0xFFFF;
        public uint Read32(uint address) => 0xFFFFFFFF;
        public void Write8(uint address, byte value) { }
        public void Write16(uint address, ushort value) { }
        public void Write32(uint address, uint value) { }
        public byte In8(ushort port) => 0xFF;
        public ushort In16(ushort port) => 0xFFFF;
        public uint In32(ushort port) => 0xFFFFFFFF;
        public void Out8(ushort port, byte value) { }
        public void Out16(ushort port, ushort value) { }
        public void Out32(ushort port, uint value) { }
        public byte InterruptAck() => 0;
        public void Shutdown() => Shut = true;
    }

    /// <summary>One test: the RG32 registers (index by the MOO bit order), RAM entries, mask, exception.</summary>
    sealed class MooTest
    {
        public string Name = "";
        public string Hash = "";
        public byte[] Bytes = [];
        public readonly uint[] Init = new uint[20];
        public readonly uint[] Final = new uint[20];
        public uint FinalMask;
        public readonly uint[] RegMask = new uint[20];
        public bool HasRegMask;
        public readonly List<(uint Addr, byte Value)> InitRam = [];
        public readonly List<(uint Addr, byte Value)> FinalRam = [];
        public int Exception = -1;
        public uint FlagAddr;
    }

    static readonly string[] RegNames = ["cr0", "cr3", "eax", "ebx", "ecx", "edx", "esi", "edi", "ebp", "esp", "cs", "ds", "es", "fs", "gs", "ss", "eip", "eflags", "dr6", "dr7"];

    static (int Pass, int Total, string Text) RunFile(string path, uint flagMask, HashSet<string> revoked, int max, int show, ref int shown)
    {
        byte[] data;
        using (var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress))
        using (var ms = new MemoryStream())
        {
            gz.CopyTo(ms);
            data = ms.ToArray();
        }
        var tests = ParseMoo(data, out uint[]? fileMask);
        var bus = new TestBus();
        var cpu = new Cpu386(bus);
        var ram = new byte[16 << 20];
        cpu.MapMemory(0, (uint)ram.Length, ram, 0, true);
        int pass = 0, total = 0;
        string firstFail = "";
        foreach (var t in tests)
        {
            if (total >= max) break;
            if (revoked.Contains(t.Hash)) continue;
            total++;
            string? why = RunOne(cpu, bus, ram, t, flagMask, fileMask);
            if (why == null) pass++;
            else
            {
                if (firstFail.Length == 0) firstFail = $"#{t.Name}: {why}";
                if (Interlocked.Increment(ref shown) <= show)
                    Console.WriteLine($"   FAIL {Path.GetFileName(path)} {t.Name}: {why}\n      init eax={t.Init[2]:X8} ebx={t.Init[3]:X8} ecx={t.Init[4]:X8} edx={t.Init[5]:X8} esp={t.Init[9]:X8} fl={t.Init[17]:X8}  bytes {string.Join(' ', t.Bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)))}  ram {string.Join(' ', t.InitRam.Take(12).Select(r => $"{r.Addr:X}={r.Value:X2}"))}");
            }
        }
        return (pass, total, firstFail);
    }

    static string? RunOne(Cpu386 cpu, TestBus bus, byte[] ram, MooTest t, uint flagMask, uint[]? fileMask)
    {
        foreach (var (addr, v) in t.InitRam) ram[addr & 0xFFFFFF] = v;
        cpu.Reset();
        bus.Shut = false;
        cpu.LoadRealModeTest(t.Init[0], t.Init.AsSpan(2, 8), [t.Init[12], t.Init[10], t.Init[15], t.Init[11], t.Init[13], t.Init[14]], t.Init[16], t.Init[17]);
        for (int n = 0; n < 8 && !cpu.Halted; n++) cpu.Step();
        string? why = null;
        if (!cpu.Halted) why = $"did not reach HLT (at {cpu.Sel[1]:X4}:{cpu.Eip:X8}, want {t.Final[10]:X4}:{t.Final[16]:X8} eax {((t.FinalMask & 4) != 0 ? t.Final[2] : t.Init[2]):X8})";
        uint[] got =
        [
            cpu.Cr0, cpu.Cr3, cpu.Regs[0], cpu.Regs[3], cpu.Regs[1], cpu.Regs[2], cpu.Regs[6], cpu.Regs[7], cpu.Regs[5], cpu.Regs[4],
            cpu.Sel[1], cpu.Sel[3], cpu.Sel[0], cpu.Sel[4], cpu.Sel[5], cpu.Sel[2], cpu.Eip, cpu.Eflags, 0, 0,
        ];
        for (int r = 2; r < 18 && why == null; r++)
        {
            uint want = (t.FinalMask & (1u << r)) != 0 ? t.Final[r] : t.Init[r];
            uint m = r == 17 ? Cpu386.FlagsMask & flagMask : r is >= 10 and <= 15 ? 0xFFFF : 0xFFFFFFFF;
            if (t.HasRegMask && (t.FinalMask & (1u << r)) != 0) m &= t.RegMask[r];
            if (fileMask != null) m &= fileMask[r];
            if (((got[r] ^ want) & m) != 0) why = $"{RegNames[r]} {got[r]:X8} want {want:X8}";
        }
        if (why == null)
        {
            foreach (var (addr, v) in t.FinalRam)
            {
                byte m = 0xFF;
                if (t.Exception >= 0 && (addr == t.FlagAddr || addr == t.FlagAddr + 1))
                    m = (byte)(flagMask >> (addr == t.FlagAddr ? 0 : 8));
                if (((ram[addr & 0xFFFFFF] ^ v) & m) != 0) { why = $"mem[{addr:X6}] {ram[addr & 0xFFFFFF]:X2} want {v:X2}"; break; }
            }
        }
        if (why != null && t.Exception >= 0) why += $" (exception {t.Exception})";
        foreach (var (addr, _) in t.InitRam) ram[addr & 0xFFFFFF] = 0;
        foreach (var (addr, _) in t.FinalRam) ram[addr & 0xFFFFFF] = 0;
        return why;
    }

    // ---------------------------------------------------------------- MOO reader (public format spec, moo_format_v1.md)

    static List<MooTest> ParseMoo(byte[] d, out uint[]? fileMask)
    {
        var list = new List<MooTest>();
        fileMask = null;
        int p = 0;
        while (p + 8 <= d.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(d, p, 4);
            int len = BitConverter.ToInt32(d, p + 4);
            int body = p + 8;
            if (len < 0 || body + len > d.Length) throw new InvalidDataException("MOO chunk runs past the end");
            if (id == "MOO ") { /* header: version, count, cpu */ }
            else if (id == "RM32")
            {
                fileMask = new uint[20];
                Array.Fill(fileMask, 0xFFFFFFFF);
                ReadRegs32(d, body, fileMask);
            }
            else if (id == "TEST") list.Add(ParseTest(d, body + 4, body + len));
            p = body + len;
        }
        return list;
    }

    static uint ReadRegs32(byte[] d, int p, uint[] into)
    {
        uint mask = BitConverter.ToUInt32(d, p);
        p += 4;
        for (int r = 0; r < 20; r++)
        {
            if ((mask & (1u << r)) == 0) continue;
            into[r] = BitConverter.ToUInt32(d, p);
            p += 4;
        }
        return mask;
    }

    static MooTest ParseTest(byte[] d, int p, int end)
    {
        var t = new MooTest();
        while (p + 8 <= end)
        {
            string id = System.Text.Encoding.ASCII.GetString(d, p, 4);
            int len = BitConverter.ToInt32(d, p + 4);
            int body = p + 8;
            switch (id)
            {
                case "NAME": t.Name = System.Text.Encoding.ASCII.GetString(d, body + 4, BitConverter.ToInt32(d, body)); break;
                case "HASH": t.Hash = Convert.ToHexStringLower(d, body, 20); break;
                case "BYTS": t.Bytes = d.AsSpan(body + 4, Math.Min(BitConverter.ToInt32(d, body), 16)).ToArray(); break;
                case "EXCP": t.Exception = d[body]; t.FlagAddr = BitConverter.ToUInt32(d, body + 1); break;
                case "INIT":
                case "FINA":
                {
                    bool init = id == "INIT";
                    int q = body;
                    while (q + 8 <= body + len)
                    {
                        string sid = System.Text.Encoding.ASCII.GetString(d, q, 4);
                        int slen = BitConverter.ToInt32(d, q + 4);
                        int sb = q + 8;
                        if (sid == "RG32")
                        {
                            uint m = ReadRegs32(d, sb, init ? t.Init : t.Final);
                            if (!init) t.FinalMask = m;
                        }
                        else if (sid == "RM32" && !init)
                        {
                            Array.Fill(t.RegMask, 0xFFFFFFFF);
                            ReadRegs32(d, sb, t.RegMask);
                            t.HasRegMask = true;
                        }
                        else if (sid == "RAM ")
                        {
                            int n = BitConverter.ToInt32(d, sb);
                            var ram = init ? t.InitRam : t.FinalRam;
                            for (int k = 0; k < n; k++) ram.Add((BitConverter.ToUInt32(d, sb + 4 + 5 * k), d[sb + 8 + 5 * k]));
                        }
                        q = sb + slen;
                    }
                    break;
                }
            }
            p = body + len;
        }
        return t;
    }
}
