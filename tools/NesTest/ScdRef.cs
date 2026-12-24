using BeamRacer.Libretro.Abi;
using MdCore;
using NesCore.Media;

/// <summary>
/// scdref &lt;cue&gt; &lt;bios dir&gt; &lt;out dir&gt; [--frames n] [--at f,f,...] [--press frame] [--side ref|ours|both] [--core dll]
/// [--prg from-to] [--cdd]: runs a Sega CD disc under an original BIOS on the black-box reference core
/// (docs/cleanroom/LIBRETRO-REFERENCE.md) and on BeamRacer, both from power-on with Start held for 6 frames at each --press frame,
/// and at each --at frame writes the main CPU's work RAM, the sub CPU's program RAM (where the reference core's memory map
/// shows it) and a picture of each side; prints the reference core's memory map and, per --at frame, where the two work RAMs
/// differ and where the program RAMs differ between --prg from-to (hex; default 5400h-6000h, the BIOS's data). The program
/// RAM dumps keep only the data area (5400h to the end), not the BIOS's code, and the BIOS files are read in place, never copied. Only what the
/// libretro API hands back is used; no BIOS code is read (code bytes are the same on both sides and never printed).
/// --cdd writes cdd-ref.txt / cdd-ours.txt: the drive command and status nibbles the BIOS keeps at 5864h / 586Eh, each frame
/// they change.
/// </summary>
static class ScdRef
{
    /// <summary>The program RAM the dumps keep: the data area (5400h to the end); the BIOS's code below it is not dumped.</summary>
    const int DataFrom = 0x5400;

    public static int Run(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("usage: scdref <cue> <bios dir> <out dir> [--frames n] [--at f,f] [--press f] [--side ref|ours|both] [--prg from-to] [--cdd]"); return 2; }
        string cue = a[1], bios = a[2], outDir = a[3];
        string dll = @"F:\beamracer_tmp\lrcores\genesis_plus_gx_libretro.dll", side = "both";
        int frames = 900, prgFrom = DataFrom, prgTo = 0x6000;
        bool cdd = false;
        var at = new SortedSet<int>();
        var presses = new List<int>();
        for (int i = 4; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--at": foreach (var s in a[++i].Split(',')) at.Add(int.Parse(s)); break;
                case "--press": presses.Add(int.Parse(a[++i])); break;
                case "--side": side = a[++i]; break;
                case "--core": dll = a[++i]; break;
                case "--cdd": cdd = true; break;
                case "--prg": { var r = a[++i].Split('-'); prgFrom = Convert.ToInt32(r[0], 16); prgTo = Convert.ToInt32(r[1], 16); break; }
            }
        }
        at.Add(frames - 1);
        bool Held(int f) => presses.Any(p => f >= p && f < p + 6);
        Directory.CreateDirectory(outDir);
        if (side is "ref" or "both") RunRef(dll, cue, bios, outDir, frames, at, Held, cdd);
        if (side is "ours" or "both")
        {
            McdBiosFile.SearchDirs.Clear();
            McdBiosFile.SearchDirs.Add(bios); McdBiosFile.Mode = McdBiosMode.Original;
            var md = new Md();
            md.LoadDisc(CdImage.Open(cue), cue);
            var ram = md.Memory.First(m => m.Name == "ram");
            using var cddLog = new CddLog(Path.Combine(outDir, "cdd-ours.txt"));
            for (int f = 0; f < frames; f++)
            {
                md.SetButtons(0, Held(f) ? (ushort)0x80 : (ushort)0);
                md.RunFrame();
                if (cdd) { var prg = md.Mcd!.ProgramRam; cddLog.Add(f, k => prg[k]); }
                if (!at.Contains(f)) continue;
                var r = new byte[0x10000];
                for (int i = 0; i < r.Length; i++) r[i] = ram.Peek(i);
                File.WriteAllBytes(Path.Combine(outDir, $"ours-ram-{f}.bin"), r);
                File.WriteAllBytes(Path.Combine(outDir, $"ours-prg-{f}.bin"), md.Mcd!.ProgramRam[DataFrom..]);
                CompatTest.Png.Save(md.FrameBuffer, Path.Combine(outDir, $"ours-{f}.png"), md.FrameWidth, md.FrameHeight);
            }
            md.CloseDiscs();
        }
        foreach (int f in at)
        {
            Diff(outDir, f, "ram", 0xFF0000, 0, 0x10000);
            Diff(outDir, f, "prg", DataFrom, Math.Max(0, prgFrom - DataFrom), prgTo - DataFrom);
        }
        return 0;
    }

    static unsafe void RunRef(string dll, string cue, string bios, string outDir, int frames, SortedSet<int> at, Func<int, bool> held, bool cdd)
    {
        // the BIOS files are read where they are (the reference core's system directory is the BIOS folder: nothing is copied)
        using var host = new LrHost(dll, bios, Path.Combine(outDir, "saves"));
        using var cddLog = new CddLog(Path.Combine(outDir, "cdd-ref.txt"));
        if (!host.LoadGame(cue, [])) { Console.WriteLine("reference: load failed"); return; }
        Console.WriteLine($"reference {host.Name} {host.Version}");
        foreach (var d in host.MemoryMap)
            Console.WriteLine($"  map flags {d.Flags:X} start {d.Start:X} len {d.Len:X} select {d.Select:X} offset {d.Offset:X} {(d.Ptr != 0 ? "" : "(no pointer)")}");
        for (int f = 0; f < frames; f++)
        {
            host.Pads[0] = held(f) ? 1u << 3 : 0; // RetroPad Start
            host.Audio.Clear();
            host.RunFrame();
            if (cdd)
                foreach (var d in host.MemoryMap)
                    if (d.Len == 0x80000 && d.Ptr != 0)
                        cddLog.Add(f, k => ((byte*)d.Ptr + d.Offset)[k ^ 1]); // the reference core's words are byte-swapped
            if (!at.Contains(f)) continue;
            File.WriteAllBytes(Path.Combine(outDir, $"ref-ram-{f}.bin"), host.Memory(RetroMemory.SystemRam));
            // the sub CPU's program RAM: the reference core's map descriptor of 80000h bytes
            foreach (var d in host.MemoryMap)
                if (d.Len == 0x80000 && d.Ptr != 0)
                    File.WriteAllBytes(Path.Combine(outDir, $"ref-prg-{f}.bin"), new ReadOnlySpan<byte>((byte*)d.Ptr + d.Offset + DataFrom, 0x80000 - DataFrom).ToArray());
            CompatTest.Png.Save(host.Frame, Path.Combine(outDir, $"ref-{f}.png"), host.Width, host.Height);
        }
    }

    /// <summary>--cdd: the drive command and status Sega's BIOS keeps in program RAM (the ten nibbles at 5864h and at 586Eh,
    /// docs/cleanroom/SEGACD.md), a line each frame they change.</summary>
    sealed class CddLog(string path) : IDisposable
    {
        readonly StreamWriter _w = new(path);
        string _last = "";

        public void Add(int frame, Func<int, byte> prg)
        {
            string s = $"cmd {string.Concat(Enumerable.Range(0x5864, 10).Select(k => (prg(k) & 15).ToString("X")))} st {string.Concat(Enumerable.Range(0x586E, 10).Select(k => (prg(k) & 15).ToString("X")))}";
            if (s == _last) return;
            _last = s;
            _w.WriteLine($"f{frame} {s}");
        }

        public void Dispose() => _w.Dispose();
    }

    /// <summary>Where ours and the reference's copy of a memory differ (between from and to), the reference's word order found.</summary>
    static void Diff(string dir, int f, string what, int baseAddr, int from, int to)
    {
        string rp = Path.Combine(dir, $"ref-{what}-{f}.bin"), op = Path.Combine(dir, $"ours-{what}-{f}.bin");
        if (!File.Exists(rp) || !File.Exists(op)) return;
        byte[] rr = File.ReadAllBytes(rp), or = File.ReadAllBytes(op);
        int len = Math.Min(rr.Length, or.Length);
        to = Math.Min(to, len);
        int same = 0, swapped = 0;
        for (int i = 0; i < len; i++) { if (rr[i] == or[i]) same++; if (rr[i ^ 1] == or[i]) swapped++; }
        int x = swapped > same ? 1 : 0;
        Console.WriteLine($"frame {f} {what}: {Math.Max(same, swapped)} of {len} bytes equal{(x == 1 ? " (reference words byte-swapped)" : "")}");
        int shown = 0;
        for (int i = from; i < to && shown < 300;)
        {
            if (rr[i ^ x] == or[i]) { i++; continue; }
            int j = i;
            while (j < to && (rr[j ^ x] != or[j] || j + 1 < to && rr[(j + 1) ^ x] != or[j + 1])) j++;
            int n = Math.Min(j - i, 16);
            Console.WriteLine($"  {baseAddr + i:X6}-{baseAddr + j - 1:X6} ours {Convert.ToHexString(or, i, n)} ref {string.Concat(Enumerable.Range(i, n).Select(k => rr[k ^ x].ToString("X2")))}{(j - i > 16 ? " ..." : "")}");
            shown++;
            i = j;
        }
    }
}
