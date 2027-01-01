using MdCore;
using NesCore.Media;

/// <summary>
/// scdprobe &lt;disc&gt; [--bios builtin|dir] [--frames n] [--trace from-frame] [--dump addr] [--mdump addr] [--skip addr] [--cdd] [--watch addr]
/// [--pcs addr [n]] [--ring n] [--romdiff addr [--romfrom frame] [--romcalls n]] [--press frame:buttons] [--shot png [--shotat f,f..]] [--bram out] [--bramin file]
/// [--cartram KB] [--sums] [--wmap] [--mapat pc[-pc2] [--mapfrom frame]] [--areas] [--calls [--snap file fn [from]]] [--dmastat f1-f2] [--every n] [--script]: runs a Sega CD disc and prints, once a second, both CPUs'
/// PCs, the drive's state and position, and the shared registers each side touched (counts); with --trace the register
/// accesses from that frame on (the last 1500, less the --skip addresses), --dump 64 bytes of the sub CPU's program RAM at an
/// address, --cdd every change of the CDD command with the status the BIOS saw, --pcs the sub CPU's last PCs (--ring of them)
/// before it reaches an address the n-th time, --press pad 1 buttons (hex) for 6 frames, --shot the last picture, --bram the
/// internal backup RAM at the end (8 KB), --bramin backup RAM to start with, --romdiff what a main-CPU boot ROM routine changed
/// (work RAM ranges, said as the registers' values or the place they were copied from when they are, VDP registers, the VRAM,
/// CRAM and VSRAM ranges and where in work RAM or Word RAM each VRAM range is found, the control words and the count of data
/// words, the shared registers it read and wrote; no contents) on each of its first --romcalls calls, --cartram a RAM cartridge
/// of that size, --sums CRCs and non-zero counts of Word RAM, work RAM and program RAM once a second, --wmap at the end a map of
/// the disc sectors found in Word RAM, work RAM and program RAM, --mapat that map, the Word RAM state and the VDP register copy
/// at FFFDB4h (compared with the built-in BIOS's table) when the main CPU first reaches a PC, --areas counts of the main CPU's
/// reads and writes of the program RAM window, Word RAM and the cartridge area, --dmastat each frame's DMA words from the 68000's bus
/// by target and the lines they ran on, --every the status line every n frames, --script the compat sweep's input, --snap (with --calls) the sub CPU's program RAM
/// 5E00h-5FFFh written to a file, not printed, at the first _CDBIOS call of a function, to compare two runs offset by offset. A tool for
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
        var shotAt = new HashSet<int>(); // --shotat f1,f2,...: a picture at each of those frames, next to --shot (name-f<frame>.png)
        var presses = new List<(int Frame, ushort Buttons)>();
        int pcHit = 1, pcRing = 400;
        bool cddLog = false, calls = false;
        int every = 60; // --every n: the status line every n frames (60: once a second)
        bool script = false; // --script: compat's scripted input (Start / A / C taps, walking right)
        string? snapFile = null; // --snap file fn [from]: with --calls, program RAM 5E00h-5FFFh to a file at a _CDBIOS call (not printed)
        int snapFn = 0, snapFrom = 0;
        int dmaFrom = int.MaxValue, dmaTo = 0; // --dmastat f1-f2: each frame's 68000-to-VDP DMA words (VRAM in the blank and in the picture, CRAM, VSRAM) and the lines it ran on
        int mapFrom = 0; // --mapfrom frame: --mapat only from that frame on
        uint mapAt = uint.MaxValue, mapTo = 0; // --mapat pc[-pc2]: the --wmap report also when the main CPU first reaches pc (or a PC in pc-pc2)
        bool wmap = false; // --wmap: at the end, which 2 KB blocks of Word RAM and work RAM hold which of the first 400 data sectors (no bytes)
        bool sums = false; // --sums: once a second, the CRC32 and the count of non-zero bytes of Word RAM (each 64 KB), work RAM and program RAM from 6000h
        uint mainStop = uint.MaxValue;
        uint romDiff = uint.MaxValue; // --romdiff addr: what a boot ROM routine changed, each of its first calls from frame --romfrom
        int romFrom = 0, romLeft = 3;
        string? bramOut = null, bramIn = null;
        int cartKb = 0; // --cartram KB: a RAM cartridge in the slot; its accesses are counted in the once-a-second line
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
                case "--shotat": foreach (var f in args[++i].Split(',')) shotAt.Add(int.Parse(f)); break;
                case "--bram": bramOut = args[++i]; break;
                case "--bramin": bramIn = args[++i]; break;
                case "--press": { var p = args[++i].Split(':'); presses.Add((int.Parse(p[0]), Convert.ToUInt16(p[1], 16))); break; }
                case "--cdd": cddLog = true; break;
                case "--sums": sums = true; break;
                case "--wmap": wmap = true; break;
                case "--mapfrom": mapFrom = int.Parse(args[++i]); break;
                case "--mapat": { var r = args[++i].Split('-'); mapAt = Convert.ToUInt32(r[0], 16); mapTo = r.Length > 1 ? Convert.ToUInt32(r[1], 16) : mapAt; break; }
                case "--calls": calls = true; break;
                case "--snap": snapFile = args[++i]; snapFn = Convert.ToInt32(args[++i], 16); if (i + 1 < args.Length && int.TryParse(args[i + 1], out int sf)) { snapFrom = sf; i++; } break;
                case "--script": script = true; break;
                case "--every": every = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--dmastat": { var r = args[++i].Split('-'); dmaFrom = int.Parse(r[0], System.Globalization.CultureInfo.InvariantCulture); dmaTo = int.Parse(r[1], System.Globalization.CultureInfo.InvariantCulture); break; }
                case "--romdiff": romDiff = Convert.ToUInt32(args[++i], 16); break;
                case "--romfrom": romFrom = int.Parse(args[++i]); break;
                case "--romcalls": romLeft = int.Parse(args[++i]); break;
                case "--cartram": cartKb = int.Parse(args[++i]); break;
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
        var md = new Md { McdCartRamSize = cartKb * 1024 };
        md.LoadDisc(CdImage.Open(args[1]), args[1]);
        var mcd = md.Mcd!;
        if (bramIn != null) File.ReadAllBytes(bramIn).AsSpan(0, mcd.BackupRam.Length).CopyTo(mcd.BackupRam);
        var counts = new SortedDictionary<string, int>();
        if (args.Contains("--areas"))
            mcd.MainAreaTrace = (a, w) =>
            {
                if (a < 0x20000 && !w) return; // the boot ROM's reads are the BIOS running
                string k = $"main {(w ? "W" : "R")} {(a < 0x40000 ? $"prg bank {mcd.MainProgramBank}" : a < 0x240000 ? "word RAM" : "cart")}";
                counts[k] = counts.GetValueOrDefault(k) + 1;
            };
        mcd.CartRamTrace = (a, w) => { string k = $"cart {(w ? "W" : "R")} {(a < 0x500000 ? "size" : a >= 0x7FFFFE ? "wp" : "data")}"; counts[k] = counts.GetValueOrDefault(k) + 1; };
        var trace = new Queue<string>();
        int frame = 0;
        // --writes from [to]: every write to the shared registers from that frame on, printed as it happens (polled reads left out),
        // with a read when its value differs from the last read of that register
        int writesFrom = int.MaxValue, writesTo = int.MaxValue;
        int wi = Array.IndexOf(args, "--writes");
        if (wi > 0 && wi + 1 < args.Length)
        {
            writesFrom = int.Parse(args[wi + 1], System.Globalization.CultureInfo.InvariantCulture);
            if (wi + 2 < args.Length && int.TryParse(args[wi + 2], out int wt)) writesTo = wt;
        }
        var lastRead = new Dictionary<uint, ushort>();
        mcd.IoTrace = (a, v, w) =>
        {
            if (frame >= writesFrom && frame <= writesTo && a is not (0xFF8004 or 0xFF8006 or 0xFF800A) && a < 0xFF8034 || frame >= writesFrom && frame <= writesTo && a >= 0xA12000 && a < 0xA12030)
            {
                if (w) Console.WriteLine($"f{frame} W {a:X6}={v:X4} main {md.Cpu.PC:X6} sub {mcd.Sub.PC:X6} line {md.Vdp.Line} {mcd.WordRamState}");
                else if (!lastRead.TryGetValue(a, out ushort lv) || lv != v) { lastRead[a] = v; Console.WriteLine($"f{frame} R {a:X6}={v:X4} main {md.Cpu.PC:X6} sub {mcd.Sub.PC:X6} line {md.Vdp.Line}"); }
            }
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
        // d0-d1 / a0-a1, and _BURAM's results when it returns (d0, d1, carry) with the backup RAM it read (and CDBCHK's,
        // CDBTOCREAD's and CDCSTAT's results)
        uint buramReturn = uint.MaxValue, buramA1 = 0;
        int buramFn = -1;
        var bramReads = new SortedSet<uint>();
        if (calls && pcStop == uint.MaxValue)
        {
            mcd.BramReadTrace = a => { if (buramReturn != uint.MaxValue) bramReads.Add(a); };
            mcd.SubStepTrace = pc =>
            {
                var s = mcd.Sub;
                if (pc == buramReturn)
                {
                    // BRMINIT's 12-byte display string at a1, named when it is one of the two layouts' IDs (no bytes printed)
                    string id = "";
                    if (buramFn is 0 or 1)
                    {
                        var b = new byte[12];
                        for (int k = 0; k < 12; k++) b[k] = (byte)mcd.Read8(buramA1 + (uint)k);
                        id = b.AsSpan().SequenceEqual("SEGA_CD_ROM\0"u8) ? ", a1 holds SEGA_CD_ROM" : b.AsSpan().SequenceEqual("BEAMRACERRAM"u8) ? ", a1 holds BEAMRACERRAM" : ", a1 holds neither ID";
                    }
                    Console.WriteLine($"f{frame}   returns d0 {s.D[0]:X8} d1 {s.D[1]:X8} carry {s.SR & 1}{id}; read {string.Join(' ', bramReads.Select(x => x.ToString("X6")).Take(40))}");
                    buramReturn = uint.MaxValue;
                    bramReads.Clear();
                }
                if (pc is not (0x5F16 or 0x5F1C or 0x5F22)) return;
                if (pc == 0x5F16) { buramReturn = (uint)(mcd.Read16(s.A[7]) << 16 | mcd.Read16(s.A[7] + 2)); buramFn = (int)(s.D[0] & 0xFFFF); buramA1 = s.A[1]; }
                // --snap file fn [from]: the sub CPU's program RAM 5E00h-5FFFh written to that file (not printed) at the first _CDBIOS
                // call of function fn from frame `from` on, for comparing two runs offset by offset
                if (snapFile != null && pc == 0x5F22 && (s.D[0] & 0xFFFF) == snapFn && frame >= snapFrom && !File.Exists(snapFile))
                    File.WriteAllBytes(snapFile, mcd.ProgramRam.AsSpan(0x5E00, 0x200).ToArray());
                // _CDBIOS's results too, for the calls that answer in registers (CDBCHK, CDBTOCREAD, CDCSTAT)
                if (pc == 0x5F22 && (s.D[0] & 0xFFFF) is 0x80 or 0x83 or 0x8A or 0x8B) { buramReturn = (uint)(mcd.Read16(s.A[7]) << 16 | mcd.Read16(s.A[7] + 2)); buramFn = -1; }
                // ROMREAD / ROMREADN / ROMREADE: the first sector and the count (or the last sector) at a0, numbers only
                string range = pc == 0x5F22 && (s.D[0] & 0xFFFF) is 0x17 or 0x20 or 0x21
                    ? $" from {mcd.Read16(s.A[0]) << 16 | mcd.Read16(s.A[0] + 2):X} n {mcd.Read16(s.A[0] + 4) << 16 | mcd.Read16(s.A[0] + 6):X}" : "";
                Console.WriteLine($"f{frame} {(pc == 0x5F16 ? "_BURAM" : pc == 0x5F22 ? "_CDBIOS" : "_CDBOOT")} d0 {s.D[0]:X4} d1 {s.D[1]:X8} a0 {s.A[0]:X6} a1 {s.A[1]:X6}{range}");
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
            byte[]? before = null; byte[] vdpBefore = [], vramBefore = [];
            ushort[] cramBefore = [], vsBefore = [];
            uint ret = uint.MaxValue;
            var io = new List<string>();
            var ctrl = new List<ushort>();
            uint[] callRegs = [];
            int dataRun = 0; bool dataNonZero = false;
            var dataMarks = new Dictionary<int, bool>(); // index in ctrl of a data-run count -> whether any word was non-zero
            md.Vdp.ControlTrace = w => { if (ret != uint.MaxValue && ctrl.Count < 4000) ctrl.Add(w); };
            // data port writes as a marker in the control list: 0x10000 + how many, whether all zero (bit 20)
            md.Vdp.DataTrace = w =>
            {
                if (ret == uint.MaxValue || ctrl.Count >= 4000) return;
                if (dataRun == 0) ctrl.Add(0); // placeholder, replaced as the run grows
                dataRun++; dataNonZero |= w != 0;
                ctrl[^1] = (ushort)Math.Min(dataRun, 0x7FFF);
                dataMarks[ctrl.Count - 1] = dataNonZero;
            };
            md.Vdp.ControlTrace += _ => { dataRun = 0; dataNonZero = false; };
            var prevIo = mcd.IoTrace;
            mcd.IoTrace = (a, v, w) => { prevIo?.Invoke(a, v, w); if (ret != uint.MaxValue && a >= 0xA12000 && a < 0xA12040) io.Add($"{(w ? "W" : "R")} {a:X6}={v:X4}"); };
            var prevStep = md.StepHook;
            md.StepHook = () =>
            {
                prevStep?.Invoke();
                var c = md.Cpu;
                if (ret == uint.MaxValue)
                {
                    if ((c.PC & 0xFFFFFF) != (romDiff & 0xFFFFFF) || frame < romFrom || romLeft <= 0) return;
                    uint sp = c.A[7];
                    ret = (uint)(ramView.Peek((int)(sp & 0xFFFF)) << 24 | ramView.Peek((int)((sp + 1) & 0xFFFF)) << 16 | ramView.Peek((int)((sp + 2) & 0xFFFF)) << 8 | ramView.Peek((int)((sp + 3) & 0xFFFF)));
                    before = new byte[0x10000];
                    for (int i = 0; i < before.Length; i++) before[i] = ramView.Peek(i);
                    vdpBefore = (byte[])md.Vdp.Regs.Clone();
                    vramBefore = (byte[])md.Vdp.Vram.Clone(); cramBefore = (ushort[])md.Vdp.Cram.Clone(); vsBefore = (ushort[])md.Vdp.Vsram.Clone();
                    io.Clear(); ctrl.Clear(); dataMarks.Clear(); dataRun = 0;
                    callRegs = [.. c.A.Take(7), .. c.D];
                    Console.WriteLine($"f{frame} call {romDiff:X6} from {ret:X6} SR {c.SR:X4} D {string.Join(' ', c.D.Select(x => x.ToString("X8")))} A {string.Join(' ', c.A.Select(x => x.ToString("X8")))}");
                    return;
                }
                if ((c.PC & 0xFFFFFF) != (ret & 0xFFFFFF)) return;
                // where a changed range's new bytes are found in work RAM near what an address register pointed to at the call
                string RamFrom(int from, int to)
                {
                    if (to - from < 2) return "";
                    for (int r = 0; r < 7; r++)
                    {
                        uint p = callRegs[r] & 0xFFFFFF;
                        if (p < 0xFF0000) continue;
                        int b0 = (int)(p & 0xFFFF);
                        for (int off = -0x40; off < 0x400; off++)
                        {
                            int at = b0 + off;
                            if (at < 0 || at + (to - from) > 0x10000 || at == from) continue;
                            bool same = true;
                            for (int k = 0; k < to - from && same; k++) same = before![at + k] == ramView.Peek(from + k);
                            if (same) return $", from A{r}{(off < 0 ? "-" : "+")}{Math.Abs(off):X}h";
                        }
                    }
                    return "";
                }
                // what a short changed range holds, said as a register's value at the call or the return (no bytes shown)
                string RamRelation(int from, int to)
                {
                    int n = to - from;
                    if (n > 4) return "";
                    uint v = 0;
                    for (int k = from; k < to; k++) v = v << 8 | ramView.Peek(k);
                    var found = new List<string>();
                    string[] names = ["A0", "A1", "A2", "A3", "A4", "A5", "A6", "D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7"];
                    uint[] after = [.. c.A.Take(7), .. c.D];
                    foreach (var (regs, when) in new[] { (callRegs, "at the call"), (after, "at the return") })
                        for (int r = 0; r < regs.Length && r < names.Length; r++)
                        {
                            uint rv = regs[r];
                            for (int sh = 0; sh + n * 8 <= 32; sh += 8)
                                if ((rv >> sh & (n == 4 ? 0xFFFFFFFF : (1u << n * 8) - 1)) == v) found.Add($"{names[r]} bits {sh}-{sh + n * 8 - 1} {when}");
                        }
                    if (v == 0) found.Insert(0, "zero");
                    return found.Count == 0 ? ", not a register's value" : ": " + string.Join(", ", found.Distinct().Take(4));
                }
                Console.WriteLine($"f{frame} returned: D {string.Join(' ', c.D.Select(x => x.ToString("X8")))} A {string.Join(' ', c.A.Select(x => x.ToString("X8")))} SR {c.SR:X4}");
                // the backup RAM call's display string at the call's A1, named when it is a layout's ID (no bytes printed)
                if ((romDiff & 0xFFFFFF) == 0xFFFDAE && callRegs.Length > 1 && (callRegs[1] & 0xFFFFFF) >= 0xFF0000)
                {
                    int at = (int)(callRegs[1] & 0xFFFF);
                    var b = new byte[12];
                    for (int k = 0; k < 12; k++) b[k] = ramView.Peek((at + k) & 0xFFFF);
                    Console.WriteLine(b.AsSpan().SequenceEqual("SEGA_CD_ROM\0"u8) ? "  A1 holds SEGA_CD_ROM" : b.AsSpan().SequenceEqual("RAM_CARTRIDG"u8) ? "  A1 holds RAM_CARTRIDG.." : "  A1 holds neither ID");
                }
                for (int i = 0; i < 24; i++) if (md.Vdp.Regs[i] != vdpBefore[i]) Console.WriteLine($"  VDP reg {i:X2}: {vdpBefore[i]:X2} -> {md.Vdp.Regs[i]:X2}");
                for (int i = 0; i < 0x10000;)
                {
                    if (ramView.Peek(i) == before![i]) { i++; continue; }
                    int j = i;
                    while (j < 0x10000 && (ramView.Peek(j) != before[j] || j + 1 < 0x10000 && ramView.Peek(j + 1) != before[j + 1])) j++;
                    Console.WriteLine($"  RAM FF{i:X4}-FF{j - 1:X4} changed ({j - i} bytes){RamRelation(i, j)}{RamFrom(i, j)}");
                    i = j;
                }
                foreach (var l in io) Console.WriteLine("  io " + l);
                // the VDP's memories: which ranges changed (addresses and lengths only, never the bytes), and for VRAM whether a
                // changed range holds the same bytes as a run of work RAM or Word RAM (where it came from)
                RomDiffVdp(md, mcd, vramBefore, cramBefore, vsBefore, ctrl, ramView, callRegs, dataMarks);
                ret = uint.MaxValue;
                romLeft--;
            };
        }
        if (mapAt != uint.MaxValue)
        {
            var prevStep = md.StepHook;
            bool mapped = false;
            md.StepHook = () =>
            {
                prevStep?.Invoke();
                if (mapped || frame < mapFrom || (md.Cpu.PC & 0xFFFFFF) < mapAt || (md.Cpu.PC & 0xFFFFFF) > mapTo) return;
                mapped = true;
                Console.WriteLine($"f{frame}: main CPU at {md.Cpu.PC:X6}, {mcd.WordRamState}, program RAM bank {mcd.MainProgramBank}");
                // the VDP register copy at FFFDB4h against the built-in BIOS's table (counts and bits only)
                var rv = md.Memory.First(m => m.Name == "ram");
                var wr = new byte[0x10000];
                for (int k = 0xFD00; k < 0xFE00; k++) wr[k] = rv.Peek(k);
                var table = MegaCd.HleVdpTable;
                int same = 0;
                for (int k = 0; k < table.Length; k++) if ((wr[0xFDB4 + k * 2] << 8 | wr[0xFDB5 + k * 2]) == table[k]) same++;
                Console.WriteLine($"  VDP copy at FFFDB4h: {same} of {table.Length} words as the built-in table; register 1's copy: display {(wr[0xFDB7] >> 6) & 1}, VINT {(wr[0xFDB7] >> 5) & 1}, DMA {(wr[0xFDB7] >> 4) & 1}; VDP register 1 display {(md.Vdp.Regs[1] >> 6) & 1}");
                for (int k = 0; k < table.Length; k++)
                    if ((wr[0xFDB4 + k * 2] << 8 | wr[0xFDB5 + k * 2]) != table[k]) Console.WriteLine($"    word {k} (register {table[k] >> 8 & 0x1F}) differs");
                WordRamMap(md, mcd);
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
        {
            // the header's IP and SP fields (offset and size, numbers only)
            var h = new byte[CdImage.UserDataSize];
            var t0 = mcd.Disc!.FirstDataTrack;
            if (t0 != null && mcd.Disc.ReadUser(t0.Start, h))
            {
                static uint Be(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
                Console.WriteLine($"header: IP at {Be(h, 0x30):X} size {Be(h, 0x34):X}, SP at {Be(h, 0x40):X} size {Be(h, 0x44):X}");
                // the SP's user header (BIOS manual): after the 11-byte module name, the flag byte, version, type, link and size
                var sp = new byte[0x20];
                uint spAt = Be(h, 0x40);
                if (spAt % CdImage.UserDataSize == 0 && mcd.Disc.ReadUser(t0.Start + (int)(spAt / CdImage.UserDataSize), h))
                    Console.WriteLine($"SP header: flag {h[11]:X2} version {h[12] << 8 | h[13]:X4} type {h[14] << 8 | h[15]:X4} link {Be(h, 16):X} size {Be(h, 20):X} start {Be(h, 24):X} work {Be(h, 28):X}");
            }
        }
        int vramBlank = 0, vramPic = 0, cramW = 0, vsramW = 0, dmaFirst = -1, dmaLast = -1;
        if (dmaFrom != int.MaxValue)
            md.Vdp.DmaTrace = (code, blank) =>
            {
                if (frame < dmaFrom || frame > dmaTo) return;
                if ((code & 0xF) == 1) { if (blank) vramBlank++; else vramPic++; }
                else if ((code & 0xF) == 3) cramW++;
                else vsramW++;
                if (dmaFirst < 0) dmaFirst = md.Vdp.Line;
                dmaLast = md.Vdp.Line;
            };
        for (frame = 0; frame < frames; frame++)
        {
            ushort buttons = script ? MdTest.ScriptedInput(frame) : (ushort)0;
            foreach (var (pf, pb) in presses) if (frame >= pf && frame < pf + 6) buttons |= pb;
            md.SetButtons(0, buttons);
            md.RunFrame();
            if (frame >= dmaFrom && frame <= dmaTo)
            {
                Console.WriteLine($"f{frame} dma: VRAM {vramBlank} blank + {vramPic} picture words, CRAM {cramW}, VSRAM {vsramW}, lines {dmaFirst}-{dmaLast}, main PC {md.Cpu.PC:X6}");
                vramBlank = vramPic = cramW = vsramW = 0; dmaFirst = dmaLast = -1;
            }
            if (shot != null && shotAt.Contains(frame + 1))
                CompatTest.Png.Save(md.FrameBuffer, Path.ChangeExtension(shot, null) + $"-f{frame + 1}.png", md.FrameWidth, md.FrameHeight);
            foreach (uint w in watches)
            {
                string v = Convert.ToHexString(mcd.ProgramRam, (int)w, 20);
                if (watched.GetValueOrDefault(w) != v) Console.WriteLine($"f{frame} watch {w:X5} {v}");
                watched[w] = v;
            }
            if (frame % every == every - 1 || frame == frames - 1)
            {
                Console.WriteLine($"f{frame + 1}: main PC {md.Cpu.PC:X6} SR {md.Cpu.SR:X4}{(md.Cpu.Stopped ? " stopped" : "")}  sub PC {mcd.Sub.PC:X6} SR {mcd.Sub.SR:X4}{(mcd.Sub.Stopped ? " stopped" : "")}  drive {mcd.DriveState} lba {mcd.DriveLba}  irq {mcd.Sub.IrqLevel} mask {mcd.Read16(0xFF8032):X2}  display {(md.Vdp.DisplayOn ? "on" : "off")}  z80 PC {md.Z80.PC:X4} c {md.Z80.Cycles}");
                Console.WriteLine("   " + string.Join("  ", counts.Select(kv => $"{kv.Key}:{kv.Value}")));
                if (sums)
                {
                    static string Sum(ReadOnlySpan<byte> m) { int nz = 0; foreach (byte b in m) if (b != 0) nz++; return $"{NesCore.RomPatcher.Crc32(m.ToArray()):X8}/{nz}"; }
                    var work = new byte[0x10000];
                    var rv = md.Memory.First(m => m.Name == "ram");
                    for (int k = 0; k < work.Length; k++) work[k] = rv.Peek(k);
                    var wr = mcd.WordRam;
                    Console.WriteLine($"   sums: word RAM {string.Join(' ', Enumerable.Range(0, wr.Length / 0x10000).Select(k => Sum(wr.AsSpan(k * 0x10000, 0x10000))))}  work RAM {Sum(work)}  program RAM {Sum(mcd.ProgramRam.AsSpan(0x6000))}");
                }
                counts.Clear();
            }
        }
        foreach (var (a, n) in romCalls) Console.WriteLine($"unknown boot ROM routine {a:X6} called {n} times");
        if (wmap) WordRamMap(md, mcd);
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

    /// <summary>--wmap: for each 2 KB-aligned block of Word RAM, work RAM and program RAM from 6000h, the disc sector (of the first 400 of the
    /// data track) whose 2048 bytes it holds, at any 2-byte offset of the block, printed as runs ("Word RAM 00000-13FFF: sectors 0-39").</summary>
    static void WordRamMap(Md md, MegaCd mcd)
    {
        var disc = mcd.Disc!;
        var t = disc.FirstDataTrack;
        if (t == null) return;
        var sectors = new Dictionary<ulong, int>();
        var datas = new Dictionary<int, byte[]>();
        // a block is matched on four of its words, then compared whole; blocks whose four words are 0 are not matched
        static ulong Key(byte[] m, int at) => BitConverter.ToUInt64(m, at + 8) * 3 ^ BitConverter.ToUInt64(m, at + 700) * 5 ^ BitConverter.ToUInt64(m, at + 1300) * 7 ^ BitConverter.ToUInt64(m, at + 2032) * 11;
        var buf = new byte[CdImage.UserDataSize];
        for (int n = 0; n < 400 && t.Start + n < t.End; n++)
        {
            if (!disc.ReadUser(t.Start + n, buf)) break;
            ulong k = Key(buf, 0);
            if (k != 0) sectors.TryAdd(k, n);
            datas.Add(n, (byte[])buf.Clone());
        }
        void Map(string name, byte[] mem, int from, uint shownBase)
        {
            var runs = new List<string>();
            int runStart = -1, runSector = -1, last = -2;
            for (int at = from; at + CdImage.UserDataSize <= mem.Length; at += 2)
            {
                ulong k = Key(mem, at);
                if (k == 0 || !sectors.TryGetValue(k, out int n) || !mem.AsSpan(at, CdImage.UserDataSize).SequenceEqual(datas[n])) continue;
                if (runStart >= 0 && n == last + 1 && at == runStart + (n - runSector) * CdImage.UserDataSize) { last = n; at += CdImage.UserDataSize - 2; continue; }
                if (runStart >= 0) runs.Add($"{shownBase + runStart:X6}-{shownBase + runStart + (last - runSector + 1) * CdImage.UserDataSize - 1:X6}: sectors {runSector}-{last}");
                runStart = at; runSector = last = n;
                at += CdImage.UserDataSize - 2;
            }
            if (runStart >= 0) runs.Add($"{shownBase + runStart:X6}-{shownBase + runStart + (last - runSector + 1) * CdImage.UserDataSize - 1:X6}: sectors {runSector}-{last}");
            Console.WriteLine($"{name}: {(runs.Count == 0 ? "no disc sector" : string.Join("; ", runs))}");
        }
        Map("word RAM (offsets)", mcd.WordRam, 0, 0);
        var work = new byte[0x10000];
        var rv = md.Memory.First(m => m.Name == "ram");
        for (int i = 0; i < work.Length; i++) work[i] = rv.Peek(i);
        Map("work RAM", work, 0, 0xFF0000);
        Map("program RAM", mcd.ProgramRam, 0x6000, 0);
        // work RAM against the disc read from byte 200h on (where the IP is loaded): per 2 KB block, the share of equal bytes and
        // whether the disc's bytes there are all zero
        var disc0 = new byte[0x10000 + 0x200];
        for (int n = 0; n * CdImage.UserDataSize < disc0.Length; n++)
            if (datas.TryGetValue(n, out var d)) d.AsSpan(0, Math.Min(d.Length, disc0.Length - n * CdImage.UserDataSize)).CopyTo(disc0.AsSpan(n * CdImage.UserDataSize));
        var line = new List<string>();
        for (int b = 0; b < 0x10000; b += 0x800)
        {
            int same = 0; bool zero = true;
            for (int i = 0; i < 0x800; i++) { if (work[b + i] == disc0[0x200 + b + i]) same++; if (disc0[0x200 + b + i] != 0) zero = false; }
            line.Add($"{b >> 8:X2}:{same * 100 / 0x800}{(zero ? "z" : "")}");
        }
        Console.WriteLine("work RAM = disc from 200h (block FFxx00: % equal, z = disc zero): " + string.Join(' ', line));
    }

    /// <summary>--romdiff's report on the VDP: the ranges of VRAM, CRAM and VSRAM a call changed (no contents), where each VRAM
    /// range's bytes are found in work RAM or Word RAM (byte for byte, or byte-swapped), and the control words written, condensed
    /// (register writes as their values, address commands as the code and address they set).</summary>
    static void RomDiffVdp(Md md, MegaCd mcd, byte[] vram0, ushort[] cram0, ushort[] vs0, List<ushort> ctrl, NesCore.Systems.MemorySpace ramView, uint[] regs, Dictionary<int, bool> dataMarks)
    {
        // a changed VRAM run found near what a register pointed to at the call (A0-A6, then D0-D7), as "A1+1Ah"
        string Near(ReadOnlySpan<byte> run)
        {
            if (run.Length < 4) return "";
            for (int r = 0; r < regs.Length; r++)
            {
                uint p = regs[r] & 0xFFFFFF;
                byte[]? mem = p >= 0xFF0000 ? null : p is >= 0x200000 and < 0x240000 ? mcd.WordRam : null;
                int baseAt = p >= 0xFF0000 ? (int)(p & 0xFFFF) : (int)(p - 0x200000);
                if (p < 0xFF0000 && mem == null) continue;
                int len = p >= 0xFF0000 ? 0x10000 : mem!.Length;
                for (int off = 0; off < 0x4000 && baseAt + off + run.Length <= len; off++)
                {
                    bool same = true;
                    for (int k = 0; k < run.Length && same; k++)
                        same = (mem != null ? mem[baseAt + off + k] : ramView.Peek(baseAt + off + k)) == run[k];
                    if (same) return $", from {(r < 7 ? $"A{r}" : $"D{r - 7}")}+{off:X}h";
                }
            }
            return "";
        }
        var vram = md.Vdp.Vram;
        var work = new byte[0x10000];
        for (int i = 0; i < work.Length; i++) work[i] = ramView.Peek(i);
        var wram = mcd.WordRam;
        static string Where(byte[] hay, ReadOnlySpan<byte> needle)
        {
            if (needle.Length < 8) return "";
            int at = hay.AsSpan().IndexOf(needle);
            return at >= 0 ? at.ToString("X5") : "";
        }
        for (int i = 0; i < vram.Length;)
        {
            if (vram[i] == vram0[i]) { i++; continue; }
            int j = i;
            while (j < vram.Length && (vram[j] != vram0[j] || j + 1 < vram.Length && vram[j + 1] != vram0[j + 1] || j + 2 < vram.Length && vram[j + 2] != vram0[j + 2])) j++;
            var run = vram.AsSpan(i, Math.Min(j - i, 64));
            string w = Where(work, run), x = Where(wram, run);
            Console.WriteLine($"  VRAM {i:X4}-{j - 1:X4} changed ({j - i} bytes){Near(run)}{(w.Length > 0 ? $", its first {run.Length} bytes as at work RAM FF{w}" : "")}{(x.Length > 0 ? $", as in Word RAM at {x}" : "")}");
            i = j;
        }
        for (int i = 0; i < 64; i++) if (md.Vdp.Cram[i] != cram0[i]) { int j = i; while (j < 64 && md.Vdp.Cram[j] != cram0[j]) j++; Console.WriteLine($"  CRAM entries {i}-{j - 1} changed"); i = j; }
        for (int i = 0; i < 40; i++) if (md.Vdp.Vsram[i] != vs0[i]) { int j = i; while (j < 40 && md.Vdp.Vsram[j] != vs0[j]) j++; Console.WriteLine($"  VSRAM entries {i}-{j - 1} changed"); i = j; }
        var words = new List<string>();
        for (int k = 0; k < ctrl.Count; k++)
        {
            ushort c = ctrl[k];
            if (dataMarks.TryGetValue(k, out bool nz)) { words.Add($"data x{c}{(nz ? "" : " (zero)")}"); continue; }
            if ((c & 0xC000) == 0x8000) { words.Add($"r{c >> 8 & 0x1F}={c & 0xFF:X2}"); continue; }
            if (k + 1 < ctrl.Count && (ctrl[k + 1] & 0xC000) != 0x8000 && !dataMarks.ContainsKey(k + 1))
            {
                int code = c >> 14 | (ctrl[k + 1] >> 2 & 0x3C), addr = c & 0x3FFF | (ctrl[k + 1] & 3) << 14;
                words.Add($"cmd code {code:X2} addr {addr:X4}");
                k++;
            }
            else words.Add($"half {c:X4}");
        }
        if (words.Count > 0) Console.WriteLine($"  VDP control ({ctrl.Count} words): {string.Join(", ", words.Take(60))}{(words.Count > 60 ? " ..." : "")}");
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
        // the return address on a stack of its own at FFF800h (below the BIOS's buffers at FFFB00h-FFFFFFh)
        cpu.A[7] = 0xFFF800;
        ram.Poke(0xF800, 0); ram.Poke(0xF801, 0xFF); ram.Poke(0xF802, 0xFC); ram.Poke(0xF803, 0x00);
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
        Ranges("RAM FF", 0x10000, i => r1[i] != r0[i] && (i < 0xF7F0 || i > 0xF803), i => r1[i].ToString("X2"));
        Ranges("VRAM", 0x10000, i => md.Vdp.Vram[i] != vram0[i], i => md.Vdp.Vram[i].ToString("X2"));
        Ranges("CRAM", 64, i => md.Vdp.Cram[i] != cram0[i], i => md.Vdp.Cram[i].ToString("X3"));
        Ranges("VSRAM", 40, i => md.Vdp.Vsram[i] != vs0[i], i => md.Vdp.Vsram[i].ToString("X3"));
        md.CloseDiscs();
        return 0;
    }
}
