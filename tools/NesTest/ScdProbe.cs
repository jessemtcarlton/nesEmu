using MdCore;
using NesCore.Media;

/// <summary>
/// scdprobe &lt;disc&gt; [--bios builtin|dir] [--frames n] [--trace from-frame] [--dump addr] [--mdump addr] [--skip addr] [--cdd]
/// [--pcs addr [n]] [--ring n] [--press frame:buttons] [--shot png]: runs a Sega CD disc and prints, once a second, both CPUs'
/// PCs, the drive's state and position, and the shared registers each side touched (counts); with --trace the register
/// accesses from that frame on (the last 1500, less the --skip addresses), --dump 64 bytes of the sub CPU's program RAM at an
/// address, --cdd every change of the CDD command with the status the BIOS saw, --pcs the sub CPU's last PCs (--ring of them)
/// before it reaches an address the n-th time, --press pad 1 buttons (hex) for 6 frames, --shot the last picture. A tool for
/// finding where a disc stops.
/// </summary>
static class ScdProbe
{
    public static int Run(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: scdprobe <disc> [--bios builtin|dir] [--frames n] [--trace frame] [--dump hex] [--mdump hex] [--skip hex]");
            Console.WriteLine("       [--cdd] [--pcs hex [n]] [--ring n] [--press frame:hex] [--shot png]");
            return 2;
        }
        string bios = "builtin";
        int frames = 600, traceFrom = int.MaxValue;
        var dumps = new List<uint>();
        var mdumps = new List<uint>();
        var skip = new HashSet<uint>();
        uint pcStop = uint.MaxValue;
        string? shot = null;
        var presses = new List<(int Frame, ushort Buttons)>();
        int pcHit = 1, pcRing = 400;
        bool cddLog = false;
        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--bios": bios = args[++i]; break;
                case "--frames": frames = int.Parse(args[++i]); break;
                case "--trace": traceFrom = int.Parse(args[++i]); break;
                case "--dump": dumps.Add(Convert.ToUInt32(args[++i], 16)); break;
                case "--mdump": mdumps.Add(Convert.ToUInt32(args[++i], 16)); break;
                case "--skip": skip.Add(Convert.ToUInt32(args[++i], 16)); break;
                case "--shot": shot = args[++i]; break;
                case "--press": { var p = args[++i].Split(':'); presses.Add((int.Parse(p[0]), Convert.ToUInt16(p[1], 16))); break; }
                case "--cdd": cddLog = true; break;
                case "--ring": pcRing = int.Parse(args[++i]); break;
                case "--pcs": pcStop = Convert.ToUInt32(args[++i], 16); if (i + 1 < args.Length && int.TryParse(args[i + 1], out int h)) { pcHit = h; i++; } break;
            }
        }
        McdBiosFile.SearchDirs.Clear();
        if (bios == "builtin") McdBiosFile.Mode = McdBiosMode.BuiltIn;
        else { McdBiosFile.SearchDirs.Add(bios); McdBiosFile.Mode = McdBiosMode.Original; }
        var md = new Md();
        md.LoadDisc(CdImage.Open(args[1]), args[1]);
        var mcd = md.Mcd!;
        var counts = new SortedDictionary<string, int>();
        var trace = new Queue<string>();
        int frame = 0;
        mcd.IoTrace = (a, v, w) =>
        {
            string k = $"{(w ? "W" : "R")} {a:X6}";
            counts[k] = counts.GetValueOrDefault(k) + 1;
            if (frame >= traceFrom && !skip.Contains(a))
            {
                trace.Enqueue($"f{frame} {k}={v:X4} main {md.Cpu.PC:X6} sub {mcd.Sub.PC:X6} c {mcd.Sub.Cycles}");
                if (trace.Count > 1500) trace.Dequeue();
            }
        };
        // --pcs addr [n]: the sub CPU's last 400 PCs (with SR) before it reaches addr for the n-th time, the I/O mixed in
        var pcs = new Queue<string>();
        string[]? pcDump = null;
        if (pcStop != uint.MaxValue)
        {
            var io = mcd.IoTrace;
            mcd.IoTrace = (a, v, w) => { io(a, v, w); if (pcDump == null) pcs.Enqueue($"   {(w ? "W" : "R")} {a:X6}={v:X4}"); };
            mcd.SubStepTrace = pc =>
            {
                if (pcDump != null) return;
                pcs.Enqueue($"f{frame} {pc:X6} SR {mcd.Sub.SR:X4} irq {mcd.Sub.IrqLevel}");
                while (pcs.Count > pcRing) pcs.Dequeue();
                if (pc == pcStop && --pcHit == 0) pcDump = [.. pcs];
            };
        }
        if (cddLog)
        {
            string last = "";
            static string Nibbles(byte[] n) => string.Concat(n.Select(x => (x & 15).ToString("X")));
            mcd.CddCommandTrace = (cmd, status) =>
            {
                string c = Nibbles(cmd);
                if (c == last) return;
                last = c;
                Console.WriteLine($"f{frame} CDD command {c} after status {Nibbles(status)} ({mcd.DriveState})");
            };
        }
        Console.WriteLine($"bios {(mcd.Bios.Hle ? "built-in" : mcd.Bios.Id.ToString("X8"))}");
        for (frame = 0; frame < frames; frame++)
        {
            ushort buttons = 0;
            foreach (var (pf, pb) in presses) if (frame >= pf && frame < pf + 6) buttons |= pb;
            md.SetButtons(0, buttons);
            md.RunFrame();
            if (frame % 60 == 59 || frame == frames - 1)
            {
                Console.WriteLine($"f{frame + 1}: main PC {md.Cpu.PC:X6} SR {md.Cpu.SR:X4}{(md.Cpu.Stopped ? " stopped" : "")}  sub PC {mcd.Sub.PC:X6} SR {mcd.Sub.SR:X4}{(mcd.Sub.Stopped ? " stopped" : "")}  drive {mcd.DriveState} lba {mcd.DriveLba}  display {(md.Vdp.DisplayOn ? "on" : "off")}");
                Console.WriteLine("   " + string.Join("  ", counts.Select(kv => $"{kv.Key}:{kv.Value}")));
                counts.Clear();
            }
        }
        if (shot != null) CompatTest.Png.Save(md.FrameBuffer, shot, md.FrameWidth, md.FrameHeight);
        foreach (var t in trace) Console.WriteLine(t);
        if (pcDump != null) foreach (var t in pcDump) Console.WriteLine(t);
        foreach (uint d in dumps)
        {
            Console.Write($"{d:X6}:");
            for (int i = 0; i < 64; i++) Console.Write($"{(i % 16 == 0 && i > 0 ? "\n       " : " ")}{mcd.ProgramRam[(d + i) & 0x7FFFF]:X2}");
            Console.WriteLine();
        }
        var bus = md.Memory.First(m => m.Name == "bus");
        foreach (uint d in mdumps)
        {
            Console.Write($"main {d:X6}:");
            for (int i = 0; i < 64; i++) Console.Write($"{(i % 16 == 0 && i > 0 ? "\n             " : " ")}{bus.Peek((int)(d + i)):X2}");
            Console.WriteLine();
        }
        Console.WriteLine($"main D {string.Join(' ', md.Cpu.D.Select(x => x.ToString("X8")))}\nmain A {string.Join(' ', md.Cpu.A.Select(x => x.ToString("X8")))}");
        Console.WriteLine($"sub  D {string.Join(' ', mcd.Sub.D.Select(x => x.ToString("X8")))}\nsub  A {string.Join(' ', mcd.Sub.A.Select(x => x.ToString("X8")))}");
        md.CloseDiscs();
        return 0;
    }
}
