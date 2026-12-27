using System.Diagnostics;
using NesCore.Media;
using PceCore;

/// <summary>
/// pcecdtest [--part asm|zip|drive|adpcm|ipl|bios] [--verbose]: the PC Engine CD-ROM² unit's checks.
///   asm: the HuC6280 assembler's encodings, and the embedded System Card is what its source assembles to.
///   zip: a disc kept in a zip reads the same as the loose files (the seekable inflate, seeks back and forth).
///   drive: the drive's SCSI handshake (selection, command bytes, data, status, message), the interrupt flags, the READ and audio
///          commands, the table of contents.
///   adpcm: the ADPCM RAM ports, the address latch, the length, playback and its end flag, the MSM5205 decoding, the DMA.
///   ipl: a test disc built here (an IPL header and a program that writes a signature and plays a track) boots on the System Card.
///   bios: BIOS calls made by a test program: math, BCD, backup RAM files.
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
            AssembleCard(out var asm);
            foreach (var (name, at) in asm.Symbols.Where(s => s.Value >= 0xE000).OrderBy(s => s.Value)) Console.WriteLine($"{at:X4} {name}");
            return 0;
        }
        if (a.Length > 2 && a[1] == "boot") return BootCmd(a);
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

    internal static byte[] AssembleCard(out Asm6502 asm)
    {
        asm = new Asm6502(huc6280: true);
        return asm.Assemble(CardSource, 0xE000, 0x2000);
    }

    /// <summary>The checks run on the card the source assembles to (so a change to the .s is tested before it is built in).</summary>
    static void UseSourceCard() => SystemCard.Override(AssembleCard(out _));

    static int Build()
    {
        var image = AssembleCard(out var asm);
        File.WriteAllBytes(CardBinary, image);
        Console.WriteLine($"wrote {CardBinary}: code and data up to ${asm.Symbols["card_end"]:X4}, {0xFFF5 - asm.Symbols["card_end"]} bytes free");
        return 0;
    }

    static int BootCmd(string[] a)
    {
        string path = a[2];
        int frames = 1800, every = 300;
        string? shots = null, trace = null;
        var peeks = new List<string>();
        bool video = false;
        int traceMax = 40, histFrom = -1, histTo = -1, ioFrom = -1, ioMax = 0;
        bool ioGame = false;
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
        // --trace all: every routine (the first --max calls, the frequent EX_VSYNC / EX_JOYSNS left out)
        bool traceAll = trace == "all";
        int traceEntry = trace != null && !traceAll ? SystemCard.EntryOf(trace) : -1, shown = 0;
        if (trace != null || histFrom >= 0)
        {
            pce.Cpu.Tracer = cpu =>
            {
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
        int cddaFrames = 0;
        sw.Restart();
        for (int f = 1; f <= frames; f++)
        {
            pce.SetButtons(0, PceTest.ScriptedInput(f - 1));
            pce.RunFrame();
            int n;
            while ((n = pce.ReadSamples(buf)) > 0) for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(buf[i]));
            if (cd.Cdda == PceCd.CddaState.Playing) cddaFrames++;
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
        if (hist.Count > 0)
            Console.WriteLine("  busiest (bank:PC count): " + string.Join(" ", hist.OrderByDescending(h => h.Value).Take(24).Select(h => $"{h.Key >> 16:X2}:{h.Key & 0xFFFF:X4}x{h.Value}")));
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
