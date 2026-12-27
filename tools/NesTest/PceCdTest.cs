using System.Diagnostics;
using NesCore.Media;
using PceCore;

/// <summary>
/// pcecdtest [--part asm|zip|drive|adpcm|ipl|bios|psg|cdbios] [--verbose]: the PC Engine CD-ROM² unit's checks.
///   asm: the HuC6280 assembler's encodings, and the embedded System Card is what its source assembles to.
///   zip: a disc kept in a zip reads the same as the loose files (the seekable inflate, seeks back and forth).
///   drive: the drive's SCSI handshake (selection, command bytes, data, status, message), the interrupt flags, the READ and audio
///          commands, the table of contents.
///   adpcm: the ADPCM RAM ports, the address latch, the length, playback and its end flag, the MSM5205 decoding, the DMA.
///   ipl: a test disc built here (an IPL header and a program that writes a signature and plays a track) boots on the System Card.
///   bios: BIOS calls made by a test program: math, BCD, backup RAM files.
///   cdbios: EX_GETFNT's kanji font, CD_SUBRD, AD_CPLAY's streaming, by a test program.
///   psg: the PSG driver (PSG_BIOS): a test program's songs, read back from the PSG's channels and the sound output.
/// pcecdtest font &lt;dir&gt;: builds src/PceCore/Resources/kanji.bin (EX_GETFNT's font) from the Shinonome fonts' shnmk16.bdf and shnmk12.bdf.
/// pcecdtest build: assembles src/PceCore/SystemCard/syscard.s into src/PceCore/Resources/syscard.bin; pcecdtest syms: its labels.
/// pcecdtest boot &lt;disc&gt; [--frames N] [--every N] [--shots dir]: runs a disc on the card its source assembles to (a .cue, .chd or a zip of one) with the compat
///   script's input, saves a picture every N frames and prints the BIOS routines it called, the drive commands, the CD-DA.
/// </summary>
static partial class PceCdTest
{
    public static int Run(string[] a)
    {
        if (a.Length > 1 && a[1] == "build") return Build();
        if (a.Length > 1 && a[1] == "syms") // the card's labels by address (for a PC in a trace)
        {
            AssembleCard(out var asm, out var driver);
            foreach (var (name, at) in asm.Symbols.Where(s => s.Value >= 0xE000).OrderBy(s => s.Value)) Console.WriteLine($"{at:X4} {name}");
            foreach (var (name, at) in driver.Symbols.Where(s => s.Value is >= 0xC000 and < 0xE000).OrderBy(s => s.Value)) Console.WriteLine($"02:{at:X4} {name}");
            return 0;
        }
        if (a.Length > 2 && a[1] == "boot") return BootCmd(a);
        if (a.Length > 2 && a[1] == "font") return FontCmd(a);
        string? part = null;
        for (int i = 1; i < a.Length; i++)
            if (a[i] == "--part") part = a[++i];
            else if (a[i] == "--verbose") _verbose = true;
        UseSourceCard();
        int failed = 0;
        var sw = Stopwatch.StartNew();
        if (part is null or "asm") failed += Asm();
        if (part is null or "zip") failed += Zip();
        if (part is null or "drive") failed += Drive();
        if (part is null or "adpcm") failed += Adpcm();
        if (part is null or "ipl") failed += Ipl();
        if (part is null or "bios") failed += Bios();
        if (part is null or "psg") failed += PsgDriver();
        if (part is null or "cdbios") failed += CdBios();
        Console.WriteLine($"pcecdtest: {_checks} checks, {failed} failed, {sw.Elapsed.TotalSeconds:F1} s");
        return failed == 0 ? 0 : 1;
    }

    static bool _verbose;
    static int _checks;

    static int Check(string name, bool ok, string? detail = null)
    {
        _checks++;
        if (!ok || _verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}{(detail != null ? ": " + detail : "")}");
        return ok ? 0 : 1;
    }

    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(Environment.CurrentDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NesEmu.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("run from inside the repository");
    }

    static string CardSource => Path.Combine(RepoRoot(), "src", "PceCore", "SystemCard", "syscard.s");
    static string CardBinary => Path.Combine(RepoRoot(), "src", "PceCore", "Resources", "syscard.bin");

    static string DriverSource => Path.Combine(RepoRoot(), "src", "PceCore", "SystemCard", "psgdrv.s");

    /// <summary>The card's 32 KB: bank 0 (syscard.s at E000h), bank 2 (the PSG driver, psgdrv.s at C000h), banks 1 and 3 RTS.</summary>
    internal static byte[] AssembleCard(out Asm6502 asm) => AssembleCard(out asm, out _);

    internal static byte[] AssembleCard(out Asm6502 asm, out Asm6502 driver)
    {
        asm = new Asm6502(huc6280: true);
        var bank0 = asm.Assemble(CardSource, 0xE000, 0x2000);
        driver = new Asm6502(huc6280: true);
        var bank2 = driver.Assemble(DriverSource, 0xC000, 0x2000);
        var card = new byte[0x8000];
        Array.Fill(card, (byte)0x60);
        bank0.CopyTo(card, 0);
        bank2.CopyTo(card, 0x4000);
        return card;
    }

    /// <summary>The checks run on the card the source assembles to (so a change to the .s is tested before it is built in).</summary>
    static void UseSourceCard() => SystemCard.Override(AssembleCard(out _));

    static int Build()
    {
        var image = AssembleCard(out var asm, out var driver);
        File.WriteAllBytes(CardBinary, image);
        Console.WriteLine($"wrote {CardBinary}: bank 0 up to ${asm.Symbols["card_end"]:X4}, {0xFFF5 - asm.Symbols["card_end"]} bytes free; " +
            $"bank 2 (the PSG driver) up to ${driver.Symbols["psg_code_end"]:X4}, {0xE000 - driver.Symbols["psg_code_end"]} bytes free");
        return 0;
    }

    static int ParseBankPc(string s)
    {
        var p = s.Split(':');
        return Convert.ToInt32(p[0], 16) << 16 | Convert.ToInt32(p[1], 16);
    }

    /// <summary>The logical address a reading instruction at the PC uses (zero page, absolute, indexed, (zp), BBR / BBS, TST), or -1:
    /// only the address and the value there are shown (a probe of what a game waits on), not the code.</summary>
    static int OperandAddress(Pce pce, HuC6280 cpu)
    {
        byte B(int k) => pce.Peek(cpu.Physical((cpu.PC + k) & 0xFFFF));
        int op = B(0);
        int zp = 0x2000 | B(1), abs = B(1) | B(2) << 8;
        int lo = op & 0x0F, hi = op >> 4;
        if (lo == 0x0F) return zp;                                         // BBR / BBS zp
        if (op is 0x83 or 0xA3) return 0x2000 | B(2);                      // TST #, zp (, x)
        if (op is 0x93 or 0xB3) return B(2) | B(3) << 8;                   // TST #, abs (, x)
        if ((hi & 1) == 0 && lo is 0x4 or 0x5 or 0x6) return zp;           // zp
        if ((hi & 1) == 1 && lo is 0x5 or 0x6) return 0x2000 | (B(1) + cpu.X & 0xFF); // zp, x
        if ((hi & 1) == 1 && lo == 0x1) { int z = 0x2000 | B(1); return (pce.Peek(cpu.Physical(z)) | pce.Peek(cpu.Physical(z + 1 & 0x20FF)) << 8) + cpu.Y & 0xFFFF; } // (zp), y
        if ((hi & 1) == 1 && lo == 0x2) { int z = 0x2000 | B(1); return pce.Peek(cpu.Physical(z)) | pce.Peek(cpu.Physical(z + 1 & 0x20FF)) << 8; } // (zp)
        if ((hi & 1) == 0 && lo is 0xC or 0xD or 0xE) return abs;          // abs
        if ((hi & 1) == 1 && lo is 0xD or 0xE) return abs + cpu.X & 0xFFFF; // abs, x
        if ((hi & 1) == 1 && lo == 0x9) return abs + cpu.Y & 0xFFFF;       // abs, y
        return -1;
    }

    static int BootCmd(string[] a)
    {
        string path = a[2];
        int frames = 1800, every = 300;
        string? shots = null, trace = null;
        var peeks = new List<string>();
        bool video = false;
        int traceMax = 40, histFrom = -1, histTo = -1, ioFrom = -1, ioMax = 0;
        bool ioGame = false, psg = false, crash = false;
        int probeFrom = 0;
        var counts = new Dictionary<int, long>();
        var polls = new List<int>();
        var watches = new List<int>();
        var vdcWatch = new List<int>();
        for (int i = 3; i < a.Length; i++)
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--every": every = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--shots": shots = a[++i]; break;
                case "--trace": trace = a[++i]; break; // a BIOS routine: its arguments at its first calls
                case "--peek": peeks.Add(a[++i]); break; // XXXX:N: N bytes at a logical address at the end
                case "--video": video = true; break; // the VDC's registers, VRAM and palette at the end
                case "--max": traceMax = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break; // calls --trace shows
                case "--io": // F:N: the first N accesses to 1800h-1BFFh from frame F (--iogame: by the game's code only)
                    var fn = a[++i].Split(':');
                    ioFrom = int.Parse(fn[0], System.Globalization.CultureInfo.InvariantCulture);
                    ioMax = int.Parse(fn[1], System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--iogame": ioGame = true; break;
                case "--count": counts[ParseBankPc(a[++i])] = 0; break; // BB:XXXX: how often the code there runs
                case "--poll": polls.Add(ParseBankPc(a[++i])); break; // BB:XXXX: the memory the instruction there reads, and its values
                case "--watch": watches.Add(Convert.ToInt32(a[++i], 16)); break; // XXXX: the instructions that change a logical address (above FFFFh: a physical one)
                case "--vdc": vdcWatch.Add(Convert.ToInt32(a[++i], 16)); break; // R: the instructions that change VDC register R
                case "--from": probeFrom = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break; // --poll / --watch / --vdc from this frame on
                case "--crash": crash = true; break; // the last instructions before the PC first enters 0000h-1FFFh (the I/O page)
                case "--psg": psg = true; break; // the PSG's channels: the frequencies set and the frames each sounds
                case "--hist": // F-T: the game's busiest instructions (outside the card) in frames F to T
                    var ft = a[++i].Split('-');
                    histFrom = int.Parse(ft[0], System.Globalization.CultureInfo.InvariantCulture);
                    histTo = int.Parse(ft[1], System.Globalization.CultureInfo.InvariantCulture);
                    break;
            }
        UseSourceCard(); // the card as its source is now (no rebuild to try a change)
        var sw = Stopwatch.StartNew();
        var pce = new Pce { DiscardOutput = false, SampleRate = 48000 };
        pce.LoadCd(CdImage.Open(path), Path.GetFileName(path));
        var cd = pce.Cd!;
        cd.Log = m => Console.WriteLine("  log: " + m);
        Console.WriteLine($"loaded in {sw.ElapsedMilliseconds} ms; {cd.Disc.Tracks.Count} tracks");
        if (shots != null) Directory.CreateDirectory(shots);
        if (ioFrom >= 0)
        {
            int ioShown = 0;
            cd.IoTrace = (off, v, write) =>
            {
                if (pce.FrameCount < ioFrom || ioShown >= ioMax || (off & 0xFF) == 0xF0) return;
                if (ioGame && pce.Cpu.PC >= 0xE000) return;
                ioShown++;
                Console.WriteLine($"  io frame {pce.FrameCount} PC={pce.Cpu.PC:X4}: {(write ? "write" : "read ")} {0x1800 + (off & 0x3FF):X4} {v:X2} phase={cd.BusPhase}");
            };
        }
        var hist = new Dictionary<int, int>();
        var pollSeen = new Dictionary<int, List<string>>();
        var pollLast = new Dictionary<int, int>();
        Action<HuC6280>? probe = null;
        var watchOld = new int[watches.Count];
        var watchSeen = watches.Select(_ => new List<string>()).ToArray();
        int prevKey = 0, prevA = 0;
        var ring = new (int Key, long Frame, int S, int P)[64];
        int ringAt = 0;
        string? crashed = null;
        var vdcOld = new int[16 + 0x20];
        var vdcSeen = new List<string>();
        if (counts.Count > 0 || polls.Count > 0 || watches.Count > 0 || crash || vdcWatch.Count > 0)
            probe = cpu =>
            {
                if (pce.FrameCount < probeFrom) return;
                foreach (int r in vdcWatch)
                {
                    int rv = pce.Vdc1.Regs[r];
                    if (rv != vdcOld[r] && vdcSeen.Count < 40)
                        vdcSeen.Add($"frame {pce.FrameCount}: R{r:X2} {vdcOld[r]:X4}->{rv:X4} by {prevKey >> 16:X2}:{prevKey & 0xFFFF:X4}");
                    vdcOld[r] = rv;
                }
                if (crash && crashed == null)
                {
                    int k = cpu.Mpr[cpu.PC >> 13] << 16 | cpu.PC;
                    ring[ringAt++ & 63] = (k, pce.FrameCount, cpu.S, cpu.P);
                    if (cpu.PC < 0x2000)
                        crashed = $"frame {pce.FrameCount}, MPR={string.Join(" ", cpu.Mpr.Select(m => m.ToString("X2")))}: " + string.Join(" ", Enumerable.Range(0, 64)
                            .Select(j => ring[(ringAt + j) & 63]).Where(r => r.Key != 0).Select(r => $"{r.Key >> 16:X2}:{r.Key & 0xFFFF:X4}/S{r.S:X2}/P{r.P:X2}"));
                }
                for (int w = 0; w < watches.Count; w++)
                {
                    int wv = pce.Peek(watches[w] > 0xFFFF ? watches[w] : cpu.Physical(watches[w]));
                    if (wv != watchOld[w] && watchSeen[w].Count < 24)
                        watchSeen[w].Add($"frame {pce.FrameCount}: {watchOld[w]:X2}->{wv:X2} by {prevKey >> 16:X2}:{prevKey & 0xFFFF:X4} A={prevA:X2}");
                    watchOld[w] = wv;
                }
                prevKey = cpu.Mpr[cpu.PC >> 13] << 16 | cpu.PC;
                prevA = cpu.A;
                int key = cpu.Mpr[cpu.PC >> 13] << 16 | cpu.PC;
                if (counts.TryGetValue(key, out long hits)) counts[key] = hits + 1;
                if (!polls.Contains(key)) return;
                int at = OperandAddress(pce, cpu);
                if (at < 0) return;
                byte v = pce.Peek(cpu.Physical(at));
                var seen = pollSeen.TryGetValue(key, out var l) ? l : pollSeen[key] = [];
                if ((!pollLast.TryGetValue(key, out int last) || last != (at << 8 | v)) && seen.Count < 24)
                    seen.Add($"frame {pce.FrameCount}: {at:X4}={v:X2} A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2}");
                pollLast[key] = at << 8 | v;
            };
        // --trace all: every routine (the first --max calls, the frequent EX_VSYNC / EX_JOYSNS left out)
        bool traceAll = trace == "all";
        int traceEntry = trace != null && !traceAll ? SystemCard.EntryOf(trace) : -1, shown = 0;
        if (trace != null || histFrom >= 0 || probe != null)
        {
            pce.Cpu.Tracer = cpu =>
            {
                probe?.Invoke(cpu);
                if (trace == null && histFrom < 0) return;
                if (histFrom >= 0 && cpu.PC < 0xE000 && pce.FrameCount >= histFrom && pce.FrameCount <= histTo)
                {
                    int key = cpu.Mpr[cpu.PC >> 13] << 16 | cpu.PC;
                    hist[key] = hist.GetValueOrDefault(key) + 1;
                }
                string name = trace ?? "";
                if (traceAll)
                {
                    int n = (cpu.PC - 0xE000) / 3;
                    if (cpu.PC < 0xE000 || (cpu.PC - 0xE000) % 3 != 0 || n >= SystemCard.Routines.Length || cpu.Mpr[7] != 0 || shown >= traceMax) return;
                    name = SystemCard.Routines[n];
                    if (name is "ex_vsync" or "ex_joysns") return;
                }
                else if (cpu.PC != traceEntry || shown >= traceMax) return;
                shown++;
                byte Z(int z) => pce.Peek(0x1F0000 + z - 0x2000);
                int ret = Z(0x2100 + cpu.S + 1) | Z(0x2100 + cpu.S + 2) << 8;
                Console.WriteLine($"  {name} from {ret - 2:X4} frame {pce.FrameCount}: A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} ax={Z(0x20F9):X2}{Z(0x20F8):X2} bx={Z(0x20FB):X2}{Z(0x20FA):X2} cx={Z(0x20FD):X2}{Z(0x20FC):X2} dx={Z(0x20FF):X2}{Z(0x20FE):X2} si={Z(0x20EF):X2}{Z(0x20EE):X2} di={Z(0x20F1):X2}{Z(0x20F0):X2} bp={Z(0x20ED):X2}{Z(0x20EC):X2} MPR={string.Join(" ", cpu.Mpr.Select(m => m.ToString("X2")))}");
            };
        }
        var buf = new float[8192];
        double peak = 0;
        var psgFreqs = Enumerable.Range(0, 6).Select(_ => new HashSet<int>()).ToArray();
        var psgOn = new int[6];
        int cddaFrames = 0;
        sw.Restart();
        for (int f = 1; f <= frames; f++)
        {
            pce.SetButtons(0, PceTest.ScriptedInput(f - 1));
            pce.RunFrame();
            int n;
            while ((n = pce.ReadSamples(buf)) > 0) for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(buf[i]));
            if (cd.Cdda == PceCd.CddaState.Playing) cddaFrames++;
            if (psg)
                for (int c = 0; c < 6; c++)
                {
                    var ch = pce.Psg.Channels[c];
                    if ((ch.Control & 0x80) == 0 || (ch.Control & 0x1F) == 0) continue;
                    psgOn[c]++;
                    psgFreqs[c].Add(ch.Frequency);
                }
            if (shots != null && f % every == 0) CompatTest.Png.Save(pce.FrameBuffer, Path.Combine(shots, $"{Path.GetFileNameWithoutExtension(path)}-{f:D5}.png"), pce.FrameWidth, Pce.FrameHeight);
            if (f % every == 0)
                Console.WriteLine($"  frame {f}: PC={pce.Cpu.PC:X4} S={pce.Cpu.S:X2} stack={string.Join(" ", Enumerable.Range(1, 12).Select(k => pce.Peek(0x1F0000 + 0x100 + ((pce.Cpu.S + k) & 0xFF)).ToString("X2")))} MPR={string.Join(" ", pce.Cpu.Mpr.Select(m => m.ToString("X2")))} P={pce.Cpu.P:X2} dis={pce.Cpu.IrqDisable} lines={pce.Cpu.IrqLines} CR={pce.Vdc1.Regs[5]:X4} phase={cd.BusPhase} cdda={cd.Cdda}@{cd.CddaLba} adpcm={(cd.AdpcmPlaying ? "on" : "off")} peak={peak:F2}");
        }
        Console.WriteLine($"{frames} frames in {sw.Elapsed.TotalSeconds:F1} s; CD-DA played {cddaFrames} frames");
        if (video)
        {
            var v = pce.Vdc1;
            Console.WriteLine("  VDC regs: " + string.Join(" ", Enumerable.Range(0, 20).Select(i => $"{i:X2}={v.Regs[i]:X4}")));
            Console.WriteLine($"  VRAM: {v.Vram.Count(w => w != 0)} words not zero; BAT 0-15: " + string.Join(" ", v.Vram.Take(16).Select(w => w.ToString("X4"))));
            Console.WriteLine($"  palette: {pce.Vce.Palette.Count(c => c != 0)} colours not black; 0-15: " + string.Join(" ", pce.Vce.Palette.Take(16).Select(c => c.ToString("X3"))));
            for (int k = 0; k < 0x8000; k += 0x800) Console.Write($" {k:X4}:{v.Vram.Skip(k).Take(0x800).Count(w => w != 0)}");
            Console.WriteLine();
        }
        if (psg)
            Console.WriteLine("  PSG channels (frames sounding / frequencies set): " + string.Join("  ", Enumerable.Range(0, 6).Select(c => $"{c + 1}: {psgOn[c]} / {psgFreqs[c].Count}")));
        if (crashed != null) Console.WriteLine("  crash: " + crashed);
        if (vdcSeen.Count > 0) Console.WriteLine("  VDC writes: " + string.Join("; ", vdcSeen));
        for (int w = 0; w < watches.Count; w++) Console.WriteLine($"  writes to {watches[w]:X4}: " + string.Join("; ", watchSeen[w]));
        foreach (var (key, n) in counts) Console.WriteLine($"  ran {key >> 16:X2}:{key & 0xFFFF:X4} {n} times");
        foreach (var (key, seen) in pollSeen) Console.WriteLine($"  reads at {key >> 16:X2}:{key & 0xFFFF:X4}: " + string.Join("; ", seen));
        if (hist.Count > 0)
        {
            Console.WriteLine("  busiest (bank:PC count): " + string.Join(" ", hist.OrderByDescending(h => h.Value).Take(24).Select(h => $"{h.Key >> 16:X2}:{h.Key & 0xFFFF:X4}x{h.Value}")));
            // the code that ran, as ranges of addresses (gaps of up to 3 bytes joined) with the most runs of an instruction in each
            var keys = hist.Keys.Order().ToList();
            var ranges = new List<string>();
            for (int k = 0; k < keys.Count;)
            {
                int j = k, most = hist[keys[k]];
                while (j + 1 < keys.Count && keys[j + 1] - keys[j] <= 3) most = Math.Max(most, hist[keys[++j]]);
                ranges.Add($"{keys[k] >> 16:X2}:{keys[k] & 0xFFFF:X4}-{keys[j] & 0xFFFF:X4}x{most}");
                k = j + 1;
            }
            Console.WriteLine("  ran: " + string.Join(" ", ranges));
        }
        foreach (var pk in peeks)
        {
            var parts = pk.Split(':');
            int at = Convert.ToInt32(parts[0], 16), n = parts.Length > 1 ? int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 16;
            for (int row = 0; row < n; row += 16)
                Console.WriteLine($"  {at + row:X4}: " + string.Join(" ", Enumerable.Range(row, Math.Min(16, n - row)).Select(k => pce.Peek(pce.Cpu.Physical((at + k) & 0xFFFF)).ToString("X2"))));
        }
        Console.WriteLine("BIOS: " + cd.BiosUse());
        Console.WriteLine("drive: " + string.Join(" ", Enumerable.Range(0, 256).Where(i => cd.DriveCommands[i] > 0).Select(i => $"{i:X2}x{cd.DriveCommands[i]}")));
        pce.CloseCd();
        return 0;
    }
}
