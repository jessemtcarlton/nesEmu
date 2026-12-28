using FmTownsCore;

// NesTest fmtownsprobe --roms <folder> --disc <cue/ccd/iso/chd> [--frames N] [--png N] [--out <dir>] [--io]
// Runs a disc black-box on the original ROMs and logs what the program sends to the CD drive and reads back: every command
// with its parameters, every status byte read from 04C2h, where the CPU is each second, and frame pictures every N frames.
// The investigation tool for the drive protocol (docs/cleanroom/FMTOWNS.md, "CD-ROM").
static class FmTownsProbe
{
    public static int Run(string[] a)
    {
        string? Arg(string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        var roms = TownsRoms.Read(Arg("--roms"));
        string? disc = Arg("--disc");
        if (roms == null || disc == null) { Console.WriteLine("usage: fmtownsprobe --roms <folder> --disc <image> [--frames N] [--png N] [--out dir] [--io]"); return 2; }
        int frames = int.Parse(Arg("--frames") ?? "1200"), png = int.Parse(Arg("--png") ?? "0");
        string outDir = Arg("--out") ?? ".";
        bool io = a.Contains("--io");
        Directory.CreateDirectory(outDir);
        var t = new FmTowns { SampleRate = 48000 };
        t.SetOriginals(roms);
        t.Load(disc);
        if (a.Contains("--userdisk") && t.Media is { } bay && bay.Set.Count > 1) bay.Insert(FmTowns.SlotFloppy0, 1); // the disk beside the disc
        Console.WriteLine($"media: {t.Media?.Set.Count} images, drive A holds {t.Media?.Mounted(FmTowns.SlotFloppy0)}, disk in drive 0 {t.Machine.Fdc.Disks[0] != null}");
        var m = t.Machine;
        if (a.Contains("--discinfo") && m.Disc is { } dsc)
        {
            foreach (var tr in dsc.Tracks) Console.WriteLine($"track {tr.Number} {tr.Type} start {tr.Start} pregap {tr.Pregap} length {tr.Length}");
            var sec = new byte[2048];
            for (int l = 0; l < 20; l++)
                if (dsc.ReadUser(l, sec) && sec.AsSpan(0, 4).SequenceEqual("IPL4"u8)) Console.WriteLine($"IPL4 signature at LBA {l}");
            var raw = new byte[2352];
            for (int l = 0; l < 4; l++)
                if (dsc.ReadRaw(l, raw)) Console.WriteLine($"raw {l}: mode byte {raw[15]}, IPL4 at {raw.AsSpan().IndexOf("IPL4"u8)}, user-data first byte zero {raw[16] == 0}");
            Console.WriteLine($"PVD at 16: {(dsc.ReadUser(16, sec) && sec.AsSpan(1, 5).SequenceEqual("CD001"u8))}");
            int U32(int o) => sec[o] | sec[o + 1] << 8 | sec[o + 2] << 16 | sec[o + 3] << 24;
            Console.WriteLine($"PVD: volume space {U32(80)} sectors, block {sec[128] | sec[129] << 8}, path table {U32(132)} bytes at {U32(140)}, root at {U32(156 + 2)} size {U32(156 + 10)}; lead-out {dsc.LeadOut}");
        }
        long frame = 0;
        var status = new List<string>();
        void Flush() { if (status.Count > 0) { Console.WriteLine($"      status {string.Join(' ', status)}"); status.Clear(); } }
        // --inject "A0/08 00=11 00 00 00[;...]": after a command (code / parameter prefix) the drive also sends these statuses
        var rules = new List<(byte cmd, byte[] pre, byte[] st)>();
        foreach (var r in (Arg("--inject") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var lhs = r.Split('=')[0].Split('/');
            static byte[] Hex(string x) => [.. x.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => Convert.ToByte(h, 16))];
            rules.Add((Convert.ToByte(lhs[0], 16), lhs.Length > 1 ? Hex(lhs[1]) : [], Hex(r.Split('=')[1])));
        }
        var pending = new List<byte>();
        int polls = 0, late = int.Parse(Arg("--late") ?? "0"); // --late N: inject only after N 04C0h reads in a row
        // --or4c0 XX --after N: from the N-th command on, 04C0h reads have these bits set too
        int after = int.Parse(Arg("--after") ?? "0"), cmds = 0;
        byte or4c0 = Convert.ToByte(Arg("--or4c0") ?? "0", 16);
        byte and4c0 = Convert.ToByte(Arg("--and4c0") ?? "FF", 16);
        if (or4c0 != 0 || and4c0 != 0xFF) m.InFilter = (port, v) => port == 0x4C0 && cmds >= after ? (byte)((v & and4c0) | or4c0) : v;
        m.CdCommandLog = (cmd, p) =>
        {
            cmds++;
            if (Arg("--peek") is { } pk0) { uint pa = Convert.ToUInt32(pk0, 16); Console.WriteLine($"       peek {pa:X}: " + string.Join(' ', Enumerable.Range(0, 8).Select(i => m.Ram[pa + i].ToString("X2")))); }
            foreach (var (c, pre, st) in rules)
                if (c == cmd && p.AsSpan().StartsWith(pre)) pending.AddRange(st);
            Flush();
            Console.WriteLine($"{frame,6} CMD {cmd:X2} [{string.Join(' ', p.Select(b => b.ToString("X2")))}] at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8}");
        };
        var ports = new Dictionary<(ushort, bool), int>();
        m.IoTrace = (port, v, write) =>
        {
            ports[(port, write)] = ports.GetValueOrDefault((port, write)) + 1;
            if (port == 0x4C0 && !write) polls++; else if (port != 0x4C0) polls = 0;
            if (pending.Count >= 4 && port == 0x4C0 && !write && polls >= late)
            {
                for (int i = 0; i + 3 < pending.Count; i += 4) m.CdInjectStatus(pending[i], pending[i + 1], pending[i + 2], pending[i + 3], true);
                pending.Clear();
            }
            if (port == 0x4C2 && !write) status.Add(v.ToString("X2"));
            else if (port == 0x4C6 && write && a.Contains("--dma"))
            { Flush(); Console.WriteLine($"{frame,6} 04C6 {v:X2}: dma3 mode {m.Dma.ModeReg[3]:X2} addr {m.Dma.Address(3):X8} count {m.Dma.CurCount[3]:X4} mask {m.Dma.Mask:X1} devctl {m.Dma.DeviceCtrlLow:X2} ready {m.CdSectorReady} pos {m.CdSectorPos} lba {m.CdReadLba}..{m.CdReadEnd}"); }
            else if (io && port is >= 0x4C0 and <= 0x4CD && port != 0x4C4 && !(port == 0x4C0 && !write))
            { Flush(); Console.WriteLine($"{frame,6} {(write ? "OUT" : "IN ")} {port:X4} {v:X2}"); }
        };
        // --press "start:frames:pad hex or key name[,...]": hold pad 1 bits (NES order) or a keyboard key
        var presses = (Arg("--press") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(':')).ToList();
        // --irqs F0-F1: every interrupt taken and every CD port access between these frames, with where the CPU was
        var span = (Arg("--irqs") ?? "-1--1").Split('-').Where(x => x.Length > 0).Select(long.Parse).ToArray();
        bool InSpan() => span.Length == 2 && frame >= span[0] && frame <= span[1];
        m.IrqHook = irq => { if (InSpan()) { Flush(); Console.WriteLine($"{frame,6} IRQ{irq} at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8}"); } };
        // --wwatch PAGE: every write to this 4 KB RAM page, with where the CPU was (the page is mapped read-only to see them)
        if (Arg("--wwatch") is { } ww)
        {
            uint pg = Convert.ToUInt32(ww.Split('-')[0], 16) & ~0xFFFu, lo = Convert.ToUInt32(ww.Split('-')[0], 16), hi = ww.Contains('-') ? Convert.ToUInt32(ww.Split('-')[1], 16) : pg + 0x1000;
            bool reads = a.Contains("--reads"); // also reads (the page leaves the map entirely)
            if (reads) m.Cpu.UnmapMemory(pg, 0x1000); else m.Cpu.MapMemory(pg, 0x1000, m.Ram, (int)pg, false);
            int seen = 0;
            m.MemTrace = (addr, write) =>
            {
                if ((write || reads) && (addr & ~0xFFFu) == pg && InSpan() && (addr - lo < hi - lo) && seen++ < 3000) { Flush(); Console.WriteLine($"{frame,6} {(write ? "write" : "read ")} {addr:X5} at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8} ecx {m.Cpu.Regs[1]:X8} esi {m.Cpu.Regs[6]:X8} edi {m.Cpu.Regs[7]:X8} ds {m.Cpu.Sel[3]:X4}={m.Cpu.SegBase[3]:X8} es {m.Cpu.Sel[0]:X4}={m.Cpu.SegBase[0]:X8}"); }
            };
        }
        // --ring N: the last N instructions' CS:EIP are printed at the first fault
        int ringN = int.Parse(Arg("--ring") ?? "0"), ringAt = 0;
        var ring = new (ushort, uint)[Math.Max(ringN, 1)];
        if (ringN > 0) m.Cpu.StepHook = () => { ring[ringAt++ % ringN] = (m.Cpu.Sel[1], m.Cpu.Eip); };
        int faults = 0;
        m.Cpu.FaultHook = (v, err) => { if (faults++ < 40) { Flush(); 
            // the opcode the fault came from (an undefined-opcode report names the instruction, as the core's own message would)
            string op = v == 6 && m.Cpu.Cr0 % 2 == 0 ? " opcode " + string.Join(' ', Enumerable.Range(0, 3).Select(i => m.Ram[(m.Cpu.SegBase[1] + m.Cpu.Eip + (uint)i) % (uint)m.Ram.Length].ToString("X2"))) : "";
            Console.WriteLine($"{frame,6} FAULT {v} err {err:X} at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8} cr0 {m.Cpu.Cr0:X}{op}");
            if (ringN > 0 && faults == 1)
            {
                var last = new List<string>();
                for (int i = 0; i < ringN; i++) { var (rc, re) = ring[(ringAt + i) % ringN]; string x = $"{rc:X4}:{re:X4}"; if (last.Count == 0 || last[^1] != x) last.Add(x); }
                Console.WriteLine("       ring " + string.Join(' ', last));
            } } };
        var trace = m.IoTrace;
        m.IoTrace = (port, v, write) =>
        {
            trace(port, v, write);
            if (InSpan() && a.Contains("--dmaio") && port is >= 0xA0 and <= 0xAF) { Flush(); Console.WriteLine($"{frame,6}   {(write ? "out" : "in ")} {port:X4} {v:X2} at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8}"); }
            if (InSpan() && port is >= 0x4C0 and <= 0x4CD && !(port == 0x4C0 && !write && polls > 3)) { Flush(); Console.WriteLine($"{frame,6}   {(write ? "out" : "in ")} {port:X4} {v:X2} at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8}"); }
        };
        double peak = 0;
        var pictures = new HashSet<uint>();
        bool playedAudio = false;
        int every = int.Parse(Arg("--every") ?? "60");
        for (frame = 0; frame < frames; frame++)
        {
            var inp = new NesCore.Systems.InputFrame();
            foreach (var pr in presses)
            {
                if (frame < long.Parse(pr[0]) || frame >= long.Parse(pr[0]) + long.Parse(pr[1])) continue;
                var kb = FmTowns.Layout.Keyboard!;
                if (kb.Find(pr[2]) is { } k) inp[kb.Offset + k.Bit / 8] |= (byte)(1 << (k.Bit % 8));
                else inp[0] |= Convert.ToByte(pr[2], 16);
            }
            t.ApplyInput(inp);
            // --rtrace F: during frame F conventional memory is taken off the CPU's map, and the distinct addresses read by the
            // code segment the CPU is in at the frame's start are listed
            if (Arg("--rtrace") is { } rt && frame == long.Parse(rt))
            {
                ushort cs = m.Cpu.Sel[1];
                var seenR = new SortedSet<uint>();
                m.Cpu.UnmapMemory(0, 0xA0000);
                m.MemTrace = (addr, write) => { if (!write && m.Cpu.Sel[1] == cs && (addr >> 4) != (uint)(m.Cpu.SegBase[1] + m.Cpu.Eip) >> 4) seenR.Add(addr); };
                t.RunFrame();
                m.MemTrace = null;
                m.Cpu.MapMemory(0, 0xA0000, m.Ram, 0, true);
                m.Cpu.FlushTlb();
                Console.WriteLine($"reads by {cs:X4}: " + string.Join(' ', seenR.Take(80).Select(x => x.ToString("X5"))));
            }
            t.RunFrame();
            float[] buf = new float[8192];
            int n;
            while ((n = t.ReadSamples(buf)) > 0) for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(buf[i]));
            if (frame % every == every - 1)
            {
                Flush();
                uint fh = 2166136261;
                foreach (uint px in t.FrameBuffer.AsSpan(0, t.FrameWidth * t.FrameHeight)) fh = (fh ^ px) * 16777619;
                pictures.Add(fh);
                Console.WriteLine($"{frame,6} pic {fh:X8} at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8}{(m.Cpu.Halted ? " hlt" : "")} IF {(m.Cpu.Eflags >> 9) & 1} imr {m.PicMaster.Imr:X2}/{m.PicSlave.Imr:X2} isr {m.PicMaster.Isr:X2}/{m.PicSlave.Isr:X2} cd-da {(m.CdPlaying ? "playing" : "-")} lba {m.CdPlayLba} peak {peak:F3} irqs {string.Join(',', m.IrqTaken)}");
                if (io) Console.WriteLine("       ports " + string.Join(' ', ports.OrderByDescending(k => k.Value).Take(16).Select(k => $"{(k.Key.Item2 ? "w" : "r")}{k.Key.Item1:X}x{k.Value}")));
                ports.Clear();
                if (peak > 0.01) playedAudio |= m.CdPlaying;
                peak = 0;
            }
            if (Arg("--watch") is { } wa)
            {
                var w = wa.Split(':'); uint wb = Convert.ToUInt32(w[0], 16); int wl = Convert.ToInt32(w[1], 16);
                var sl = m.Ram.AsSpan((int)wb, wl);
                Console.WriteLine($"{frame,6} watch {wb:X}: {sl.Count((byte)0xFF)} FF, {sl.Count((byte)0)} zero, crc {NesCore.RomPatcher.Crc32(sl.ToArray()):X8}");
            }
            if (png > 0 && frame % png == png - 1)
                PaletteTest.WritePng(t.FrameBuffer, t.FrameWidth, t.FrameHeight, Path.Combine(outDir, $"f{frame + 1:D5}.png"));
        }
        Flush();
        Console.WriteLine($"summary: {cmds} CD commands, {pictures.Count} distinct pictures, {faults} faults, CD-DA {(playedAudio ? "played" : "silent")}");
        if (a.Contains("--text"))
        {
            // the FMR text screen (C8000h, sprite RAM 0-FFFh): character codes (--text 1: every byte, 2: even bytes), 80 columns
            int stride = int.Parse(Arg("--text") ?? "2");
            for (int row = 0; row < 25; row++)
            {
                var line = new System.Text.StringBuilder();
                for (int col = 0; col < 80; col++) { byte ch = m.SpriteRam[(row * 80 + col) * stride]; line.Append(ch is >= 0x20 and < 0x7F ? (char)ch : ch == 0 ? ' ' : '.'); }
                if (line.ToString().Trim().Length > 0) Console.WriteLine($"text {row,2}: {line}");
            }
        }
        if (Arg("--peek") is { } pk)
        {
            uint pa = Convert.ToUInt32(pk, 16);
            Console.WriteLine($"peek {pa:X}: " + string.Join(' ', Enumerable.Range(0, 8).Select(i => m.Ram[pa + i].ToString("X2"))));
        }
        if (a.Contains("--stack"))
        {
            var c = m.Cpu;
            ushort R16(uint x) => (ushort)(m.Ram[x] | m.Ram[x + 1] << 8);
            uint ss = c.SegBase[2], sp = c.Regs[4] & 0xFFFF;
            Console.WriteLine($"cr0 {c.Cr0:X8} ss {c.Sel[2]:X4} sp {sp:X4} ds {c.Sel[3]:X4} es {c.Sel[0]:X4} regs {string.Join(' ', c.Regs.Select(r => r.ToString("X8")))}");
            Console.WriteLine("stack " + string.Join(' ', Enumerable.Range(0, 16).Select(i => R16(ss + sp + (uint)i * 2).ToString("X4"))));
            Console.WriteLine("ivt 40-4F " + string.Join(' ', Enumerable.Range(0x40, 16).Select(v => $"{R16((uint)v * 4 + 2):X4}:{R16((uint)v * 4):X4}")));
        }
        return 0;
    }
}

// NesTest fmtownssweep <folder> --roms <folder> [--seconds N] [--jobs N] [--json <file>]
// Boots every FM Towns disc image in the folder (and its sub-folders) on the original ROMs for N emulated seconds and says
// whether the game started: no picture is written (the set holds adult titles: boot test only).
static class FmTownsSweep
{
    public sealed record Result(string Title, string Check, string Reason);

    public static int Run(string[] a, Action<string, List<Result>>? writeJson = null)
    {
        string? Arg(string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        var roms = TownsRoms.Read(Arg("--roms"));
        string? dir = a.Length > 1 && !a[1].StartsWith("--", StringComparison.Ordinal) ? a[1] : null;
        if (roms == null || dir == null || !Directory.Exists(dir)) { Console.WriteLine("usage: fmtownssweep <folder> --roms <folder> [--seconds N] [--jobs N] [--json file]"); return 2; }
        int seconds = int.Parse(Arg("--seconds") ?? "60"), jobs = Math.Clamp(int.Parse(Arg("--jobs") ?? "1"), 1, 2);
        // one image per disc: a folder's sheets and images grouped by name, the first that opens is used
        var discs = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => FmTowns.CdExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .GroupBy(f => Path.Combine(Path.GetDirectoryName(f)!, Path.GetFileNameWithoutExtension(f)), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        var results = new Result[discs.Count];
        Parallel.For(0, discs.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs }, i =>
        {
            var r = Boot(roms, [.. discs[i].OrderBy(Rank)], seconds);
            results[i] = r;
            Console.WriteLine($"{r.Check,-9} {r.Title}{(r.Reason.Length > 0 ? "  (" + r.Reason + ")" : "")}");
        });
        Console.WriteLine($"fmtownssweep: {results.Count(r => r.Check == "ok")} of {results.Length} discs started");
        if (Arg("--json") is { } json) writeJson?.Invoke(json, [.. results]);
        return 0;
    }

    static uint Hash(FmTowns t)
    {
        uint h = 2166136261;
        foreach (uint px in t.FrameBuffer.AsSpan(0, t.FrameWidth * t.FrameHeight)) h = (h ^ px) * 16777619;
        return h;
    }

    static int Rank(string f) => Path.GetExtension(f).ToLowerInvariant() switch { ".cue" => 0, ".ccd" => 1, ".chd" => 2, _ => 3 };

    static Result Boot(TownsRoms roms, List<string> images, int seconds)
    {
        string title = Path.GetFileNameWithoutExtension(images[0]);
        string why = "";
        foreach (var img in images)
        {
            var t = new FmTowns { SampleRate = 48000 };
            t.SetOriginals(roms);
            try { t.Load(img); }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException) { why = e.Message; continue; }
            var m = t.Machine;
            if (m.Disc == null) { why = $"{Path.GetFileName(img)} does not open"; continue; }
            var sec = new byte[2048];
            bool ipl = m.Disc.ReadUser(0, sec) && sec.AsSpan(0, 4).SequenceEqual("IPL4"u8);
            bool left = false, audio = false;
            var late = new HashSet<uint>();
            var buf = new float[8192];
            int frames = seconds * 60;
            for (int f = 0; f < frames; f++)
            {
                t.RunFrame();
                int n;
                while ((n = t.ReadSamples(buf)) > 0) for (int i = 0; i < n && !audio; i++) audio = m.CdPlaying && Math.Abs(buf[i]) > 0.01f;
                if (f % 30 != 29) continue;
                uint lin = m.Cpu.SegBase[1] + m.Cpu.Eip;
                if (lin < 0xF8000 || lin - 0x100000 < 0x7FF00000) left = true; // the program, not the boot ROM, is running
                if (f >= frames / 2)
                {
                    late.Add(Hash(t));
                }
            }
            string cd = audio ? ", CD-DA played" : "";
            if (!left) return new(title, "no-start", ipl ? "the boot ROM did not start the IPL" : "no IPL4 boot sector at the disc's start: the boot ROM goes on to the floppy drives");
            if (m.Cpu.Halted && (m.Cpu.Eflags & 0x200) == 0) return new(title, "fails", $"the CPU halted with interrupts off at {m.Cpu.Sel[1]:X4}:{m.Cpu.Eip:X8}");
            if (late.Count <= 1)
            {
                // a still picture: press pad A, then Return, then click the mouse, and see whether the game answers
                var before = Hash(t);
                var kb = FmTowns.Layout.Keyboard!;
                var ret = kb.Find("Return")!;
                for (int f = 0; f < 600; f++)
                {
                    var inp = new NesCore.Systems.InputFrame();
                    int phase = f / 200, at = f % 200;
                    if (at < 8 && phase == 0) inp[0] = 0x01;
                    if (at < 8 && phase == 1) inp[kb.Offset + ret.Bit / 8] |= (byte)(1 << (ret.Bit % 8));
                    if (phase == 2) inp[FmTowns.MouseButtonsByte] = (byte)(0x80 | (at < 8 ? 1 : 0));
                    t.ApplyInput(inp);
                    t.RunFrame();
                    if (Hash(t) != before) return new(title, "ok", $"started; a still picture that answered the {(phase == 0 ? "pad" : phase == 1 ? "Return key" : "mouse")}{cd}");
                }
                return new(title, "frozen", $"started; one picture over the last {seconds / 2} s, no answer to the pad, Return or the mouse{cd}");
            }
            return new(title, "ok", $"started; {late.Count} pictures in the last {seconds / 2} s{cd}");
        }
        return new(title, "fails", why);
    }
}
