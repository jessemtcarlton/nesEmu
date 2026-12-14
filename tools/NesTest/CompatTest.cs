using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using NesCore;

/// <summary>
/// Compatibility sweep over a ROM library:
///   NesTest compat &lt;dir-or-rom&gt;... [--frames N] [--shots dir] [--csv out.csv] [--recursive]
/// Each ROM runs headless for N frames (default 2400) with a scripted "press Start / A now and then" input, in parallel.
/// Reports load errors (unsupported mapper, bad file), exceptions, CPU jams, and screens that are blank or frozen at the end.
/// With --shots, writes a PNG of the final frame per ROM (for eyeballing in a montage).
/// </summary>
static class CompatTest
{
    sealed record Result(string Rom, int Mapper, string Status, string Detail, int Colors, double Coverage, bool Frozen, double Secs);

    public static int Run(string[] a)
    {
        int frames = 2400; string? shots = null, csv = null; bool recursive = false;
        var inputs = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--shots": shots = a[++i]; break;
                case "--csv": csv = a[++i]; break;
                case "--recursive": recursive = true; break;
                default:
                    if (a[i].StartsWith('@')) inputs.AddRange(File.ReadAllLines(a[i][1..]).Where(l => l.Length > 0)); // @list.txt = one ROM path per line
                    else inputs.Add(a[i]);
                    break;
            }
        }
        var roms = new List<string>();
        foreach (var p in inputs)
        {
            if (File.Exists(p)) { roms.Add(p); continue; }
            foreach (var f in Directory.EnumerateFiles(p, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".nes" or ".zip" or ".fds" or ".unf") roms.Add(f);
            }
        }
        roms.Sort(StringComparer.OrdinalIgnoreCase);
        if (shots != null) Directory.CreateDirectory(shots);
        Console.WriteLine($"compat: {roms.Count} ROMs, {frames} frames each");

        var results = new ConcurrentBag<Result>();
        int done = 0;
        Parallel.ForEach(roms, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, rom =>
        {
            var r = RunOne(rom, frames, shots);
            results.Add(r);
            int n = Interlocked.Increment(ref done);
            if (r.Status != "ok" || n % 50 == 0)
                lock (results) Console.WriteLine($"[{n}/{roms.Count}] {r.Status,-11} m{r.Mapper,-3} {Path.GetFileName(rom)} {r.Detail}");
        });

        var list = results.OrderBy(r => r.Rom, StringComparer.OrdinalIgnoreCase).ToList();
        if (csv != null)
        {
            var sb = new StringBuilder("rom,mapper,status,detail,colors,coverage,frozen,secs\n");
            foreach (var r in list)
                sb.Append($"\"{Path.GetFileName(r.Rom)}\",{r.Mapper},{r.Status},\"{r.Detail.Replace('"', '\'')}\",{r.Colors},{r.Coverage:F3},{r.Frozen},{r.Secs:F1}\n");
            File.WriteAllText(csv, sb.ToString());
        }
        Console.WriteLine();
        foreach (var g in list.GroupBy(r => r.Status).OrderBy(g => g.Key))
            Console.WriteLine($"{g.Key,-11} {g.Count()}");
        Console.WriteLine("unsupported mappers: " + string.Join(", ", list.Where(r => r.Status == "unsupported")
            .GroupBy(r => r.Mapper).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} (x{g.Count()})")));
        return 0;
    }

    /// <summary>The compat sweep's scripted pad input for frame <paramref name="f"/>: Start taps, A taps, then walk right.</summary>
    static byte ScriptedInput(int f)
    {
        byte b = 0;
        int t = f % 600;
        if (f >= 240 && t is >= 0 and < 8) b |= Controller.Start;
        if (f >= 240 && t is >= 300 and < 308) b |= Controller.A;
        if (f >= 900 && t is >= 100 and < 260) b |= Controller.Right;
        return b;
    }

    /// <summary>jamtrace &lt;rom&gt; &lt;jamFrame&gt; [n]: replays the compat input and prints the last n (default 80) instructions before the CPU jams in that frame.</summary>
    public static int JamTrace(string[] a)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, a[1]));
        int jf = int.Parse(a[2]), n = a.Length > 3 ? int.Parse(a[3]) : 80;
        for (int f = 0; f < jf; f++) { nes.Pads[0].Buttons = ScriptedInput(f); nes.RunFrame(); }
        nes.Pads[0].Buttons = ScriptedInput(jf);
        var ring = new Queue<string>();
        long fc = nes.Ppu.FrameCount;
        var c = nes.Cpu;
        bool brk = a.Length > 4 && a[4] == "brk"; // stop at the first BRK opcode, scanning up to 400 frames from jf
        long fc0 = fc, endFc = brk ? fc + 400 : fc + 1;
        while (!c.Jammed && fc < endFc &&!(brk && nes.Peek(c.PC) == 0 && ring.Count > 0))
        {
            ring.Enqueue($"{c.PC:X4}  {Disassembler.Disassemble(nes.Peek, c.PC, out _),-14} A:{c.A:X2} X:{c.X:X2} Y:{c.Y:X2} P:{c.P:X2} SP:{c.SP:X2} PPU:{nes.Ppu.Scanline,3},{nes.Ppu.Dot,3} CYC:{nes.CycleCount}");
            if (ring.Count > n) ring.Dequeue();
            c.Step();
            if (nes.Ppu.FrameCount != fc) { fc = nes.Ppu.FrameCount; nes.Pads[0].Buttons = ScriptedInput(jf + (int)(fc - fc0)); }
        }
        foreach (var l in ring) Console.WriteLine(l);
        Console.WriteLine(c.Jammed ? "JAMMED" : "no jam");
        for (var t = nes.Cart!.Mapper.GetType(); t != null; t = t.BaseType)
        {
            if (t.GetField("PrgMap", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(nes.Cart.Mapper) is int[] pm)
            { Console.WriteLine("PrgMap(8K banks)=" + string.Join(' ', pm.Select(x => (x / 0x2000).ToString()))); break; }
        }
        Console.WriteLine($"PC={c.PC:X4} SP={c.SP:X2} stack[SP+1..+8]={string.Join(' ', Enumerable.Range(1, 8).Select(i => nes.Peek((ushort)(0x100 + ((c.SP + i) & 0xFF))).ToString("X2")))}");
        return 0;
    }

    static Result RunOne(string rom, int frames, string? shots)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var nes = new Nes();
        Cartridge cart;
        try { cart = Cartridge.Load(nes, rom); nes.LoadCartridge(cart); }
        catch (NotSupportedException ex)
        {
            int m = -1;
            var msg = ex.Message;
            var parts = msg.Split(' ');
            if (parts.Length > 1) int.TryParse(parts[1], out m);
            return new Result(rom, m, "unsupported", msg, 0, 0, false, sw.Elapsed.TotalSeconds);
        }
        catch (Exception ex) { return new Result(rom, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, false, sw.Elapsed.TotalSeconds); }

        int mapper = cart.MapperNumber;
        uint lastHash = 0; int sameSince = 0;
        try
        {
            for (int f = 0; f < frames; f++)
            {
                nes.Pads[0].Buttons = ScriptedInput(f);
                nes.RunFrame();
                if (nes.Cpu.Jammed)
                    return Finish(rom, mapper, "jam", $"CPU jammed at frame {f} PC=${nes.Cpu.PC:X4}", nes, shots, false, sw);
                if (f >= frames - 600)
                {
                    uint h = Hash(nes.Ppu.FrameBuffer);
                    if (h == lastHash) sameSince++; else { sameSince = 0; lastHash = h; }
                }
            }
        }
        catch (Exception ex)
        {
            return Finish(rom, mapper, "exception", ex.GetType().Name + ": " + ex.Message, nes, shots, false, sw);
        }
        bool frozen = sameSince >= 599;
        return Finish(rom, mapper, "ok", "", nes, shots, frozen, sw);
    }

    static Result Finish(string rom, int mapper, string status, string detail, Nes nes, string? shots, bool frozen, System.Diagnostics.Stopwatch sw)
    {
        var fb = nes.Ppu.FrameBuffer;
        var counts = new Dictionary<uint, int>();
        foreach (var c in fb) { counts.TryGetValue(c, out int n); counts[c] = n + 1; }
        int bg = counts.Values.Max();
        double coverage = 1.0 - bg / (double)fb.Length;
        if (status == "ok" && counts.Count <= 1) { status = "blank"; detail = "single-colour screen at end"; }
        if (shots != null)
        {
            try { Png.Save(fb, Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + ".png")); } catch { }
        }
        return new Result(rom, mapper, status, detail, counts.Count, coverage, frozen, sw.Elapsed.TotalSeconds);
    }

    static uint Hash(uint[] fb)
    {
        uint h = 2166136261;
        for (int i = 0; i < fb.Length; i += 3) h = (h ^ fb[i]) * 16777619;
        return h;
    }

    internal static class Png
    {
        public static void Save(uint[] argb, string path, int w = 256, int h = 240)
        {
            var raw = new byte[h * (w * 3 + 1)];
            int o = 0;
            for (int y = 0; y < h; y++)
            {
                raw[o++] = 0;
                for (int x = 0; x < w; x++)
                {
                    uint c = argb[y * w + x];
                    raw[o++] = (byte)(c >> 16); raw[o++] = (byte)(c >> 8); raw[o++] = (byte)c;
                }
            }
            using var ms = new MemoryStream();
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
            using var fs = File.Create(path);
            fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            var ihdr = new byte[13];
            BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
            Chunk(fs, "IHDR", ihdr); Chunk(fs, "IDAT", ms.ToArray()); Chunk(fs, "IEND", Array.Empty<byte>());
        }
        static void BE(byte[] b, int i, uint v) { b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v; }
        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
            var td = new byte[4 + data.Length]; Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
            s.Write(td);
            var crc = new byte[4]; BE(crc, 0, Crc(td)); s.Write(crc);
        }
        static uint Crc(byte[] d)
        {
            uint c = 0xFFFFFFFF;
            foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
            return ~c;
        }
    }
}
