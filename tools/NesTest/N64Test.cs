using System.Diagnostics;
using System.Globalization;
using N64Core;
using NesCore.Display;
using NesCore.Systems;

/// <summary>
/// n64test: the Nintendo 64 core (N64Core). Always, on small programs this test writes into memory itself (no Nintendo code):
/// the VR4300 (64-bit operations and their 32-bit sign extension, delay slots and branch-likely, exceptions, the TLB, the
/// FPU's rounding modes and FR mode), the RSP's vector unit against hand-worked cases, RDP pixels against hand-worked cases,
/// the DMA and interrupt timing, the joybus commands, the save-type detection, and a save-state round trip with determinism.
/// With cartridges (--rom file, any number, or --romdir folder with --list names): a bounded headless run of each that records
/// how far it gets (the picture, the RSP tasks, the RDP's frames) and the speed. Exit code 1 on any failure.
///   NesTest n64test [--part units|boot|all] [--rom file]... [--romdir dir --list a,b,c] [--frames N] [--shots dir]
///                   [--json file] [--press N] [--nocache] [--sync] [--skipipl3] [--notes file]
/// (--press N: Start and A pressed in turn from frame N on; --nocache: the decode caches off, for the speed comparison;
/// --sync: the RDP on the emulation thread; --notes: what a person saw in the --shots pictures, "title&lt;TAB&gt;stage&lt;TAB&gt;what
/// was seen" per line)
/// </summary>
static partial class N64Test
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(string[] a)
    {
        string part = "all";
        var roms = new List<string>();
        string? romDir = null, shots = null, json = null, notes = null;
        var list = new List<string>();
        int frames = 1800, press = 0;
        bool noCache = false, sync = false, skipIpl3 = false;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part" when i + 1 < a.Length: part = a[++i]; break;
                case "--rom" when i + 1 < a.Length: roms.Add(a[++i]); break;
                case "--romdir" when i + 1 < a.Length: romDir = a[++i]; break;
                case "--list" when i + 1 < a.Length: list.AddRange(a[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--frames" when i + 1 < a.Length: frames = int.Parse(a[++i], Inv); break;
                case "--shots" when i + 1 < a.Length: shots = a[++i]; break;
                case "--json" when i + 1 < a.Length: json = a[++i]; break;
                case "--notes" when i + 1 < a.Length: notes = a[++i]; break;
                case "--press" when i + 1 < a.Length: press = int.Parse(a[++i], Inv); break;
                case "--nocache": noCache = true; break;
                case "--sync": sync = true; break;
                case "--skipipl3": skipIpl3 = true; break;
            }
        }
        if (romDir != null)
            foreach (var name in list)
            {
                var hit = Directory.EnumerateFiles(romDir).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (hit != null) roms.Add(hit);
                else Console.WriteLine($"SKIP  {name}: not in {romDir}");
            }
        if (part is "units" or "all") Units();
        if (part is "boot" or "all")
        {
            if (roms.Count > 0) Boot(roms, frames, shots, json, press, noCache, sync, skipIpl3, notes);
            else Console.WriteLine("SKIP  boot checks: no cartridges (--rom file or --romdir dir --list names)");
        }
        Console.WriteLine(_fail == 0 ? "n64test: all passed" : $"n64test: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ boot checks on cartridges

    sealed record BootResult(string Title, string Code, string Cic, string Save, int Frames, int Pictures, long RspTasks, long RdpSyncs,
        long PadReads, double Fps, string Stage, string Reason, string Profile);

    static void Boot(List<string> roms, int frames, string? shots, string? json, int press, bool noCache, bool sync, bool skipIpl3, string? notesPath)
    {
        var notes = new Dictionary<string, (string Stage, string Seen)>(StringComparer.OrdinalIgnoreCase);
        if (notesPath != null && File.Exists(notesPath))
            foreach (var line in File.ReadAllLines(notesPath))
            {
                var p = line.Split('\t');
                if (p.Length >= 3) notes[p[0]] = (p[1], p[2]);
            }
        var results = new List<BootResult>();
        foreach (var path in roms)
        {
            var r = BootOne(path, frames, shots, press, noCache, sync, skipIpl3);
            if (notes.TryGetValue(r.Title, out var n)) r = r with { Stage = n.Stage, Reason = r.Reason + "; seen: " + n.Seen };
            results.Add(r);
            Console.WriteLine($"BOOT  {r.Title} [{r.Code}, CIC {r.Cic}, save {r.Save}]: {r.Stage} after {r.Frames} frames ({r.Reason}); "
                + $"{r.Fps:0.0} fps; {r.Profile}");
            Check(r.Pictures > 0, $"{r.Title}: the game makes a picture");
        }
        if (json != null)
        {
            var w = new System.Text.StringBuilder();
            w.Append("{\n  \"set\": \"n64-boot\",\n  \"system\": \"n64\",\n  \"date\": \"").Append(DateTime.UtcNow.ToString("yyyy-MM-dd", Inv))
                .Append("\",\n  \"frames\": ").Append(frames).Append(",\n  \"games\": [\n");
            for (int i = 0; i < results.Count; i++)
            {
                var r = results[i];
                w.Append("    { \"title\": ").Append(Q(r.Title)).Append(", \"code\": ").Append(Q(r.Code)).Append(", \"cic\": ").Append(Q(r.Cic))
                    .Append(", \"save\": ").Append(Q(r.Save)).Append(", \"stage\": ").Append(Q(r.Stage)).Append(", \"frames\": ").Append(r.Frames)
                    .Append(", \"fps\": ").Append(r.Fps.ToString("0.0", Inv)).Append(", \"reason\": ").Append(Q(r.Reason)).Append(" }")
                    .Append(i + 1 < results.Count ? ",\n" : "\n");
            }
            w.Append("  ]\n}\n");
            File.WriteAllText(json, w.ToString());
        }
    }

    static string Q(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    static string Sanitize(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string([.. s.Select(ch => bad.Contains(ch) ? '_' : ch)]);
    }

    static BootResult BootOne(string path, int frames, string? shots, int press, bool noCache, bool sync, bool skipIpl3)
    {
        string title = Path.GetFileNameWithoutExtension(path);
        var core = new Nintendo64 { SkipIpl3 = skipIpl3 };
        core.Machine.Rdp.Threaded = !sync;
        core.Machine.Cpu.DecodeCache = !noCache;
        core.Machine.Rsp.DecodeCache = !noCache;
        try { core.LoadRom(File.ReadAllBytes(path)); }
        catch (InvalidDataException e) { return new BootResult(title, "?", "?", "?", 0, 0, 0, 0, 0, 0, "load error", e.Message, ""); }
        var m = core.Machine;
        string? shotDir = shots == null ? null : Path.Combine(shots, Sanitize(title));
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        var hashes = new HashSet<uint>();
        int pictures = 0, lastChange = 0;
        long cpuTicks = 0, rspTicks = 0;
        var sw = Stopwatch.StartNew();
        long rspStarts = 0;
        int f;
        for (f = 0; f < frames; f++)
        {
            var input = new InputFrame();
            if (press > 0 && f >= press)
            {
                // Start, then A, held for 10 frames in turn every 60 frames
                int phase = (f - press) % 120;
                if (phase < 10) input[0] = 0x08;
                else if (phase is >= 60 and < 70) input[0] = 0x01;
            }
            core.ApplyInput(input);
            long i0 = m.Rsp.Instructions;
            core.RunFrame();
            rspStarts += m.Rsp.Instructions > i0 ? 1 : 0;
            uint h = 2166136261;
            var fb = m.Vi.FrameBuffer;
            int n = m.Vi.FrameWidth * m.Vi.FrameHeight;
            bool blank = true;
            for (int i = 0; i < n; i += 7) { h = (h ^ fb[i]) * 16777619; if ((fb[i] & 0xFFFFFF) != 0) blank = false; }
            if (!blank && hashes.Add(h)) { pictures++; lastChange = f; }
            if (shotDir != null && f % 300 == 299) PngWriter.Save(Path.Combine(shotDir, $"f{f + 1:D5}.png"), fb, m.Vi.FrameWidth, m.Vi.FrameHeight);
        }
        sw.Stop();
        _ = cpuTicks; _ = rspTicks;
        double fps = f / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        string stage = pictures == 0 ? "no picture" : pictures < 3 ? "logo" : "running";
        string reason = string.Create(Inv, $"{pictures} distinct pictures, last change at frame {lastChange}, RSP ran in {rspStarts} frames, "
            + $"{m.Rdp.FullSyncs} RDP frames, {m.Pif.PadReads} pad reads, PC {m.Cpu.Pc:X8}, VI {m.Vi.FrameWidth}x{m.Vi.FrameHeight} at {m.Vi.Origin:X6}");
        string profile = string.Create(Inv, $"CPU {m.Cycles / Math.Max(1, f)} cycles a frame, RSP {m.Rsp.Instructions / Math.Max(1, f)} instructions a frame, "
            + $"RDP {m.Rdp.PixelCount / Math.Max(1, f)} pixels a frame");
        return new BootResult(title, m.Cart.GameCode, m.Cart.Cic.ToString(), m.Cart.SaveType.ToString(), f, pictures, rspStarts, m.Rdp.FullSyncs,
            m.Pif.PadReads, fps, stage, reason, profile);
    }
}
