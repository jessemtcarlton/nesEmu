using MdCore;
using NesCore.Media;

/// <summary>
/// scdprobe &lt;disc&gt; [--bios builtin|dir] [--frames n] [--trace from-frame] [--dump addr] [--mdump addr] [--skip addr] [--cdd] [--watch addr]
/// [--pcs addr [n]] [--ring n] [--romdiff addr [--romfrom frame] [--romcalls n]] [--press frame:buttons] [--shot png] [--bram out] [--bramin file]: runs a Sega CD disc and prints, once a second, both CPUs'
/// PCs, the drive's state and position, and the shared registers each side touched (counts); with --trace the register
/// accesses from that frame on (the last 1500, less the --skip addresses), --dump 64 bytes of the sub CPU's program RAM at an
/// address, --cdd every change of the CDD command with the status the BIOS saw, --pcs the sub CPU's last PCs (--ring of them)
/// before it reaches an address the n-th time, --press pad 1 buttons (hex) for 6 frames, --shot the last picture, --bram the
/// internal backup RAM at the end (8 KB), --bramin backup RAM to start with, --romdiff what a main-CPU boot ROM routine changed
/// (work RAM, VDP registers, the shared registers it read and wrote) on each of its first --romcalls calls. A tool for
/// finding where a disc stops. Under an original BIOS (--bios dir) the dumps are limited to the data area: program RAM from 5400h
/// (--dump), main work RAM from FF0000h (--mdump), and --pcs lists no PC inside the BIOS image.
/// </summary>
static class ScdProbe
{
    public static int Run(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: scdprobe <disc> [--bios builtin|dir] [--frames n] [--trace frame] [--dump hex] [--mdump hex] [--skip hex]");
            Console.WriteLine("       [--cdd] [--pcs hex [n]] [--ring n] [--press frame:hex] [--shot png]");
            Console.WriteLine("       [--watch hex] [--calls] [--bram out] [--bramin file] [--mpcs hex]");
            return 2;
        }
        string bios = "builtin";
        int frames = 600, traceFrom = int.MaxValue;
        var dumps = new List<uint>();
        var watches = new List<uint>(); // --watch addr: 20 bytes of program RAM, printed each frame they change
        var watched = new Dictionary<uint, string>();
        var mdumps = new List<uint>();
        var skip = new HashSet<uint>();
        uint pcStop = uint.MaxValue;
        string? shot = null;
        var presses = new List<(int Frame, ushort Buttons)>();
        int pcHit = 1, pcRing = 400;
        bool cddLog = false, calls = false;
        uint mainStop = uint.MaxValue;
        uint romDiff = uint.MaxValue; // --romdiff addr: what a boot ROM routine changed, each of its first calls from frame --romfrom
        int romFrom = 0, romLeft = 3;
        string? bramOut = null, bramIn = null;
        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--bios": bios = args[++i]; break;
                case "--frames": frames = int.Parse(args[++i]); break;
                case "--trace": traceFrom = int.Parse(args[++i]); break;
                case "--dump": dumps.Add(Convert.ToUInt32(args[++i], 16)); break;
                case "--watch": watches.Add(Convert.ToUInt32(args[++i], 16)); break;
                case "--mdump": mdumps.Add(Convert.ToUInt32(args[++i], 16)); break;
                case "--skip": skip.Add(Convert.ToUInt32(args[++i], 16)); break;
                case "--shot": shot = args[++i]; break;
                case "--bram": bramOut = args[++i]; break;
                case "--bramin": bramIn = args[++i]; break;
                case "--press": { var p = args[++i].Split(':'); presses.Add((int.Parse(p[0]), Convert.ToUInt16(p[1], 16))); break; }
                case "--cdd": cddLog = true; break;
                case "--calls": calls = true; break;
                case "--romdiff": romDiff = Convert.ToUInt32(args[++i], 16); break;
                case "--romfrom": romFrom = int.Parse(args[++i]); break;
                case "--romcalls": romLeft = int.Parse(args[++i]); break;
                case "--mpcs": mainStop = Convert.ToUInt32(args[++i], 16); break;
                case "--ring": pcRing = int.Parse(args[++i]); break;
                case "--pcs": pcStop = Convert.ToUInt32(args[++i], 16); if (i + 1 < args.Length && int.TryParse(args[i + 1], out int h)) { pcHit = h; i++; } break;
            }
        }
        McdBiosFile.SearchDirs.Clear();
        bool builtIn = bios == "builtin";
        if (builtIn) McdBiosFile.Mode = McdBiosMode.BuiltIn;
        else { McdBiosFile.SearchDirs.Add(bios); McdBiosFile.Mode = McdBiosMode.Original; }
        // under an original BIOS the output is limited to the data area, as docs/cleanroom/SEGACD.md's method states: program RAM
        // from 5400h (Sega's BIOS keeps its data there), no PCs inside the BIOS image, and main-CPU memory from FF0000h (work RAM)
        const int BiosDataFrom = 0x5400, MainDataFrom = 0xFF0000;
        var md = new Md();
        md.LoadDisc(CdImage.Open(args[1]), args[1]);
        var mcd = md.Mcd!;
        if (bramIn != null) File.ReadAllBytes(bramIn).AsSpan(0, mcd.BackupRam.Length).CopyTo(mcd.BackupRam);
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
                if (trace.Count > 200000) trace.Dequeue();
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
                if (builtIn || pc >= McdBios.Size)
                {
                    pcs.Enqueue($"f{frame} {pc:X6} SR {mcd.Sub.SR:X4} irq {mcd.Sub.IrqLevel}");
                    while (pcs.Count > pcRing) pcs.Dequeue();
                }
                if (pc == pcStop && --pcHit == 0) pcDump = [.. pcs];
            };
        }
        // --calls: every sub-CPU call of the BIOS manual's entry points _BURAM (5F16h), _CDBOOT (5F1Ch), _CDBIOS (5F22h) with
        // d0-d1 / a0-a1, and _BURAM's results when it returns (d0, d1, carry) with the backup RAM it read
        uint buramReturn = uint.MaxValue;
        var bramReads = new SortedSet<uint>();
        if (calls && pcStop == uint.MaxValue)
        {
            mcd.BramReadTrace = a => { if (buramReturn != uint.MaxValue) bramReads.Add(a); };
            mcd.SubStepTrace = pc =>
            {
                var s = mcd.Sub;
                if (pc == buramReturn)
                {
                    Console.WriteLine($"f{frame}   returns d0 {s.D[0]:X8} d1 {s.D[1]:X8} carry {s.SR & 1}; read {string.Join(' ', bramReads.Select(x => x.ToString("X6")).Take(40))}");
                    buramReturn = uint.MaxValue;
                    bramReads.Clear();
                }
                if (pc is not (0x5F16 or 0x5F1C or 0x5F22)) return;
                if (pc == 0x5F16) buramReturn = (uint)(mcd.Read16(s.A[7]) << 16 | mcd.Read16(s.A[7] + 2));
                Console.WriteLine($"f{frame} {(pc == 0x5F16 ? "_BURAM" : pc == 0x5F22 ? "_CDBIOS" : "_CDBOOT")} d0 {s.D[0]:X4} d1 {s.D[1]:X8} a0 {s.A[0]:X6} a1 {s.A[1]:X6}");
            };
        }
        // --mpcs addr: the main CPU's last PCs before it reaches addr (FFFFFFFF... none; 1 = when it first leaves supervisor mode)
        var mpcs = new Queue<string>();
        string[]? mDump = null;
        if (mainStop != uint.MaxValue)
            md.StepHook = () =>
            {
                if (mDump != null) return;
                var c = md.Cpu;
                mpcs.Enqueue($"f{frame} main {c.PC:X6} SR {c.SR:X4} A7 {c.A[7]:X8}");
                while (mpcs.Count > pcRing) mpcs.Dequeue();
                if (mainStop == 1 ? (c.SR & 0x2000) == 0 : c.PC == mainStop) mDump = [.. mpcs];
            };
        if (romDiff != uint.MaxValue)
        {
            // the routine's effects only (work RAM, VDP registers, the shared registers it touched), never its code
            var ramView = md.Memory.First(m => m.Name == "ram");
            byte[]? before = null; byte[] vdpBefore = [];
            uint ret = uint.MaxValue;
            var io = new List<string>();
            var prevIo = mcd.IoTrace;
            mcd.IoTrace = (a, v, w) => { prevIo?.Invoke(a, v, w); if (ret != uint.MaxValue && a >= 0xA12000 && a < 0xA12040) io.Add($"{(w ? "W" : "R")} {a:X6}={v:X4}"); };
            var prevStep = md.StepHook;
            md.StepHook = () =>
            {
                prevStep?.Invoke();
                var c = md.Cpu;
                if (ret == uint.MaxValue)
                {
                    if (c.PC != romDiff || frame < romFrom || romLeft <= 0) return;
                    uint sp = c.A[7];
                    ret = (uint)(ramView.Peek((int)(sp & 0xFFFF)) << 24 | ramView.Peek((int)((sp + 1) & 0xFFFF)) << 16 | ramView.Peek((int)((sp + 2) & 0xFFFF)) << 8 | ramView.Peek((int)((sp + 3) & 0xFFFF)));
                    before = new byte[0x10000];
                    for (int i = 0; i < before.Length; i++) before[i] = ramView.Peek(i);
                    vdpBefore = (byte[])md.Vdp.Regs.Clone();
                    io.Clear();
                    Console.WriteLine($"f{frame} call {romDiff:X6} from {ret:X6} SR {c.SR:X4} D {string.Join(' ', c.D.Select(x => x.ToString("X8")))} A {string.Join(' ', c.A.Select(x => x.ToString("X8")))}");
                    return;
                }
                if (c.PC != ret) return;
                Console.WriteLine($"f{frame} returned: D {string.Join(' ', c.D.Select(x => x.ToString("X8")))} A {string.Join(' ', c.A.Select(x => x.ToString("X8")))} SR {c.SR:X4}");
                for (int i = 0; i < 24; i++) if (md.Vdp.Regs[i] != vdpBefore[i]) Console.WriteLine($"  VDP reg {i:X2}: {vdpBefore[i]:X2} -> {md.Vdp.Regs[i]:X2}");
                for (int i = 0; i < 0x10000;)
                {
                    if (ramView.Peek(i) == before![i]) { i++; continue; }
                    int j = i;
                    while (j < 0x10000 && (ramView.Peek(j) != before[j] || j + 1 < 0x10000 && ramView.Peek(j + 1) != before[j + 1])) j++;
                    Console.WriteLine($"  RAM FF{i:X4}-FF{j - 1:X4}: {string.Join(' ', Enumerable.Range(i, Math.Min(j - i, 32)).Select(k => before[k].ToString("X2") + ">" + ramView.Peek(k).ToString("X2")))}");
                    i = j;
                }
                foreach (var l in io) Console.WriteLine("  io " + l);
                ret = uint.MaxValue;
                romLeft--;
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
        int bramWrites = 0;
        mcd.BramWriteTrace = (a, v) => { if (bramWrites++ < 40) Console.WriteLine($"f{frame} backup RAM {a:X6}={v:X2} sub {mcd.Sub.PC:X6}"); };
        var romCalls = new SortedDictionary<uint, int>();
        mcd.UnknownRomCall = a => romCalls[a] = romCalls.GetValueOrDefault(a) + 1;
        Console.WriteLine($"bios {(mcd.Bios.Hle ? "built-in" : mcd.Bios.Id.ToString("X8"))}");
        // the CRC32s of the IP's first 156h / 56Eh / 584h bytes (the security block sizes of Japan, Europe, the USA): fingerprints
        // of the block the disc carries, never its bytes
        Console.WriteLine($"ip crc 156h {MegaCd.IpCrc(mcd.Disc!, 0x156):X8} 56Eh {MegaCd.IpCrc(mcd.Disc!, 0x56E):X8} 584h {MegaCd.IpCrc(mcd.Disc!, 0x584):X8}, region {md.RegionName}");
        for (frame = 0; frame < frames; frame++)
        {
            ushort buttons = 0;
            foreach (var (pf, pb) in presses) if (frame >= pf && frame < pf + 6) buttons |= pb;
            md.SetButtons(0, buttons);
            md.RunFrame();
            foreach (uint w in watches)
            {
                string v = Convert.ToHexString(mcd.ProgramRam, (int)w, 20);
                if (watched.GetValueOrDefault(w) != v) Console.WriteLine($"f{frame} watch {w:X5} {v}");
                watched[w] = v;
            }
            if (frame % 60 == 59 || frame == frames - 1)
            {
                Console.WriteLine($"f{frame + 1}: main PC {md.Cpu.PC:X6} SR {md.Cpu.SR:X4}{(md.Cpu.Stopped ? " stopped" : "")}  sub PC {mcd.Sub.PC:X6} SR {mcd.Sub.SR:X4}{(mcd.Sub.Stopped ? " stopped" : "")}  drive {mcd.DriveState} lba {mcd.DriveLba}  display {(md.Vdp.DisplayOn ? "on" : "off")}  z80 PC {md.Z80.PC:X4} c {md.Z80.Cycles}");
                Console.WriteLine("   " + string.Join("  ", counts.Select(kv => $"{kv.Key}:{kv.Value}")));
                counts.Clear();
            }
        }
        foreach (var (a, n) in romCalls) Console.WriteLine($"unknown boot ROM routine {a:X6} called {n} times");
        if (bramWrites > 0) Console.WriteLine($"{bramWrites} backup RAM writes");
        if (shot != null) CompatTest.Png.Save(md.FrameBuffer, shot, md.FrameWidth, md.FrameHeight);
        if (bramOut != null) File.WriteAllBytes(bramOut, mcd.BackupRam);
        foreach (var t in trace) Console.WriteLine(t);
        if (pcDump != null) foreach (var t in pcDump) Console.WriteLine(t);
        if (mDump != null) foreach (var t in mDump) Console.WriteLine(t);
        foreach (uint d in dumps)
        {
            if (!builtIn && d < BiosDataFrom) { Console.WriteLine($"{d:X6}: not shown under an original BIOS (below {BiosDataFrom:X4}h)"); continue; }
            Console.Write($"{d:X6}:");
            for (int i = 0; i < 64; i++) Console.Write($"{(i % 16 == 0 && i > 0 ? "\n       " : " ")}{mcd.ProgramRam[(d + i) & 0x7FFFF]:X2}");
            Console.WriteLine();
        }
        var bus = md.Memory.First(m => m.Name == "bus");
        foreach (uint d in mdumps)
        {
            if (!builtIn && d < MainDataFrom) { Console.WriteLine($"main {d:X6}: not shown under an original BIOS (below {MainDataFrom:X6}h)"); continue; }
            Console.Write($"main {d:X6}:");
            for (int i = 0; i < 64; i++) Console.Write($"{(i % 16 == 0 && i > 0 ? "\n             " : " ")}{bus.Peek((int)(d + i)):X2}");
            Console.WriteLine();
        }
        Console.WriteLine($"main D {string.Join(' ', md.Cpu.D.Select(x => x.ToString("X8")))}\nmain A {string.Join(' ', md.Cpu.A.Select(x => x.ToString("X8")))}");
        Console.WriteLine($"sub  D {string.Join(' ', mcd.Sub.D.Select(x => x.ToString("X8")))}\nsub  A {string.Join(' ', mcd.Sub.A.Select(x => x.ToString("X8")))}");
        md.CloseDiscs();
        return 0;
    }

    /// <summary>scdromcall &lt;disc&gt; &lt;bios dir&gt; &lt;addr&gt; [--frames n] [--a0..a6 / d0..d7 hex]: a black-box look at one of Sega's main-CPU
    /// boot ROM routines that game IPs call: boots the original BIOS for n frames, then calls the routine (SR 2700h, a return
    /// to a parking loop in work RAM) and prints what changed: VDP registers, VRAM / CRAM / VSRAM ranges, work RAM ranges, the
    /// registers. No BIOS code is read.</summary>
    public static int RomCall(string[] args)
    {
        if (args.Length < 4) { Console.WriteLine("usage: scdromcall <disc> <bios dir> <hex addr> [--frames n] [--a1 hex ...]"); return 2; }
        McdBiosFile.SearchDirs.Clear();
        McdBiosFile.SearchDirs.Add(args[2]); McdBiosFile.Mode = McdBiosMode.Original;
        uint addr = Convert.ToUInt32(args[3], 16);
        int frames = 300;
        var md = new Md();
        md.LoadDisc(CdImage.Open(args[1]), args[1]);
        var regs = new List<(string, uint)>();
        var pokes = new List<(int, byte[])>();
        for (int i = 4; i < args.Length - 1; i++)
        {
            if (args[i] == "--frames") frames = int.Parse(args[++i]);
            else if (args[i] == "--poke") { var p = args[++i].Split('='); pokes.Add((Convert.ToInt32(p[0], 16) & 0xFFFF, Convert.FromHexString(p[1]))); }
            else if (args[i].Length == 4 && args[i][2] is 'a' or 'd') regs.Add((args[i][2..], Convert.ToUInt32(args[++i], 16)));
        }
        for (int f = 0; f < frames; f++) md.RunFrame();
        var ram = md.Memory.First(m => m.Name == "ram");
        byte[] Ram() { var r = new byte[0x10000]; for (int i = 0; i < r.Length; i++) r[i] = ram.Peek(i); return r; }
        const uint park = 0xFFFC00;
        ram.Poke((int)(park & 0xFFFF), 0x60); ram.Poke((int)(park & 0xFFFF) + 1, 0xFE); // bra *
        foreach (var (at, bytes) in pokes) for (int i = 0; i < bytes.Length; i++) ram.Poke(at + i, bytes[i]);
        var cpu = md.Cpu;
        foreach (var (n, v) in regs) { int k = n[1] - '0'; if (n[0] == 'a') cpu.A[k] = v; else cpu.D[k] = v; }
        cpu.A[7] = 0xFFFB00;
        ram.Poke(0xFB00, 0); ram.Poke(0xFB01, 0xFF); ram.Poke(0xFB02, 0xFC); ram.Poke(0xFB03, 0x00);
        var r0 = Ram(); var vram0 = (byte[])md.Vdp.Vram.Clone(); var cram0 = (ushort[])md.Vdp.Cram.Clone(); var vs0 = (ushort[])md.Vdp.Vsram.Clone();
        var vr0 = (byte[])md.Vdp.Regs.Clone();
        var d0 = (uint[])cpu.D.Clone(); var a0 = (uint[])cpu.A.Clone();
        var io = new Queue<string>();
        md.Mcd!.IoTrace = (a, v, w) => { if (a >= 0xA12000) { io.Enqueue($"{(w ? "W" : "R")} {a:X6}={v:X4} pc {cpu.PC:X6}"); if (io.Count > 30) io.Dequeue(); } };
        cpu.SetSR(0x2700); cpu.PC = addr; cpu.Refill();
        int ran = 0;
        for (; ran < 600 && cpu.PC != park; ran++) md.RunFrame();
        Console.WriteLine($"routine {addr:X6}: {(cpu.PC == park ? $"returned within {ran + 1} frames" : $"did not return, PC {cpu.PC:X6}")}, SR {cpu.SR:X4}");
        Console.WriteLine($"  D {string.Join(' ', cpu.D.Select((x, i) => x == d0[i] ? "--------" : x.ToString("X8")))}");
        Console.WriteLine($"  A {string.Join(' ', cpu.A.Select((x, i) => x == a0[i] ? "--------" : x.ToString("X8")))}");
        for (int i = 0; i < 24; i++) if (md.Vdp.Regs[i] != vr0[i]) Console.WriteLine($"  VDP reg {i:X2}: {vr0[i]:X2} -> {md.Vdp.Regs[i]:X2}");
        static void Ranges(string what, int n, Func<int, bool> diff, Func<int, string> val)
        {
            for (int i = 0; i < n;)
            {
                if (!diff(i)) { i++; continue; }
                int j = i;
                while (j < n && (diff(j) || j + 1 < n && diff(j + 1))) j++;
                Console.WriteLine($"  {what} {i:X4}-{j - 1:X4} changed: {string.Join(' ', Enumerable.Range(i, Math.Min(j - i, 24)).Select(val))}{(j - i > 24 ? " ..." : "")}");
                i = j;
            }
        }
        foreach (var l in io) Console.WriteLine("  io " + l);
        var r1 = Ram();
        Ranges("RAM FF", 0x10000, i => r1[i] != r0[i] && (i < 0xFB00 || i > 0xFC01), i => r1[i].ToString("X2"));
        Ranges("VRAM", 0x10000, i => md.Vdp.Vram[i] != vram0[i], i => md.Vdp.Vram[i].ToString("X2"));
        Ranges("CRAM", 64, i => md.Vdp.Cram[i] != cram0[i], i => md.Vdp.Cram[i].ToString("X3"));
        Ranges("VSRAM", 40, i => md.Vdp.Vsram[i] != vs0[i], i => md.Vdp.Vsram[i].ToString("X3"));
        md.CloseDiscs();
        return 0;
    }
}
