using NesCore.Media;
using Ps1Core;

/// <summary>
/// ps1bios trace: which BIOS functions a game calls, counted by running it as a black box: every jump to A0h, B0h or C0h with
/// its function number in R9, and every SYSCALL with its number in R4. Only the numbers are counted (no BIOS byte is read).
///   NesTest ps1bios trace --bios file|builtin --disc path [--frames N] [--press N] [--crash] [--cd F]
/// (--crash: when the CPU first runs below address 500h in user space, the A0h / B0h / C0h call vectors apart (a jump to a null or damaged pointer), the last 32
/// jumps before it (from and to, with the frame), the CPU's RA, SP and the COP0 EPC and CAUSE: addresses and register values only;
/// --cd F: the CD drive's commands, their parameters and its interrupts from frame F on, until the crash.)
/// </summary>
static partial class Ps1BiosTest
{
    static int Trace(string[] a)
    {
        string? bios = null, disc = null;
        int frames = 3000, press = 0;
        bool crash = false;
        int cdFrom = -1;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--bios" && i + 1 < a.Length) bios = a[++i];
            else if (a[i] == "--disc" && i + 1 < a.Length) disc = a[++i];
            else if (a[i] == "--frames" && i + 1 < a.Length) frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--press" && i + 1 < a.Length) press = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--crash") crash = true;
            else if (a[i] == "--cd" && i + 1 < a.Length) cdFrom = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
        }
        if (disc == null) { Console.Error.WriteLine("--disc is needed"); return 2; }
        var b = bios == null || bios == "builtin" ? Ps1BuiltInBios.For('U') : Ps1Bios.FromFile(bios);
        var ps = new Playstation { BiosFor = _ => b };
        var img = CdImage.Open(disc);
        ps.LoadDiscs([img], [("trace", Path.GetFileName(disc))], 0);
        var m = ps.Machine;
        var counts = new Dictionary<string, long>();
        var first = new Dictionary<string, long>();
        bool inGame = false;
        long frame = 0;
        var jumps = new (uint From, uint To, long Frame)[32];
        int jn = 0;
        uint lastPc = 0;
        bool reported = false;
        string lastCd = "";
        int repeats = 0;
        if (cdFrom >= 0)
        {
            // the drive's commands and interrupts from frame cdFrom on (numbers only), a run of the same line counted
            m.Cd.Trace = line =>
            {
                if (frame < cdFrom || reported) return;
                string text = $"frame {frame}: {line}";
                if (line == lastCd) { repeats++; return; }
                if (repeats > 0) Console.WriteLine($"  (the same {repeats} more times)");
                repeats = 0;
                lastCd = line;
                Console.WriteLine("cd " + text);
            };
        }
        string atException = "";
        var vector = new uint[4];
        bool vectorKnown = false;
        int vectorChanges = 0;
        m.Cpu.BeforeInstruction = pc =>
        {
            if (crash && !reported)
            {
                if (pc != lastPc + 4 && pc != lastPc) jumps[jn++ % jumps.Length] = (lastPc, pc, frame);
                // the exception vector's four words: each change after the game started, by whom (the PC, and the DMA channels'
                // registers in case a transfer wrote it); only whether a word became zero is told, never its value
                if (inGame && vectorChanges < 12)
                {
                    for (int w = 0; w < 4; w++)
                    {
                        uint now = m.Peek32(0x80 + (uint)w * 4);
                        if (vectorKnown && now != vector[w])
                        {
                            vectorChanges++;
                            var dma = string.Join(" ", Enumerable.Range(0, 7).Select(c => $"{c}:{m.Dma.Madr[c]:X6}/{m.Dma.Bcr[c]:X8}/{m.Dma.Chcr[c]:X8}"));
                            Console.WriteLine($"vector word {w} changed{(now == 0 ? " to zero" : "")} in frame {frame} before PC {pc:X8}; DMA {dma}");
                            if (vectorChanges == 1)
                                Console.WriteLine("  registers: " + string.Join(" ", Enumerable.Range(1, 31).Select(r => $"r{r}={m.Cpu.R[r]:X8}")));
                        }
                        vector[w] = now;
                    }
                    vectorKnown = true;
                }
                if (pc == 0x80000080)
                    atException = $"I_STAT {m.IStat:X3} I_MASK {m.IMask:X3} DICR {m.Dma.Dicr:X8} CD flags {m.Cd.IntFlags:X2} enable {m.Cd.IntEnable:X2} CAUSE {m.Cpu.Cause:X8}";
                if (inGame && pc < 0x500 && pc is not (>= 0xA0 and < 0xD0)) // below 500h but for the A0h / B0h / C0h call vectors
                {
                    reported = true;
                    Console.WriteLine($"crash: PC {pc:X8} in frame {frame}; RA {m.Cpu.R[31]:X8} SP {m.Cpu.R[29]:X8} EPC {m.Cpu.Epc:X8} CAUSE {m.Cpu.Cause:X8} SR {m.Cpu.Sr:X8}; the jumps before it:");
                    Console.WriteLine($"  at the last exception: {atException}; now I_STAT {m.IStat:X3} I_MASK {m.IMask:X3} DICR {m.Dma.Dicr:X8}");
                    for (int k = Math.Max(0, jn - jumps.Length); k < jn; k++)
                    {
                        var (from, to, fr) = jumps[k % jumps.Length];
                        Console.WriteLine($"  frame {fr}: {from:X8} -> {to:X8}");
                    }
                }
                lastPc = pc;
            }
            uint p = pc & 0x1FFFFFFF;
            if (!inGame && p >= 0x10000 && p < 0x200000) inGame = true;
            if (!inGame) return true;
            string? key = p switch
            {
                0xA0 => $"A({m.Cpu.R[9]:X2})",
                0xB0 => $"B({m.Cpu.R[9]:X2})",
                0xC0 => $"C({m.Cpu.R[9]:X2})",
                _ => null,
            };
            if (key == null && p >= 0x10000 && (m.Peek32(p) & 0xFC00003F) == 0x0C) key = $"SYS({m.Cpu.R[4]:X2})";
            if (key != null)
            {
                counts[key] = counts.GetValueOrDefault(key) + 1;
                first.TryAdd(key, frame);
            }
            return true;
        };
        for (int f = 1; f <= frames; f++)
        {
            frame = f;
            var input = new NesCore.Systems.InputFrame();
            if (press > 0 && f >= press && (f - press) % 90 < 6)
            {
                if ((f - press) / 90 % 2 == 0) input[1] = 1;
                else input[0] = 1 << 4;
            }
            ps.ApplyInput(input);
            ps.RunFrame();
        }
        Console.WriteLine($"{Path.GetFileName(disc)} on {b.Model}, {frames} frames: {counts.Count} functions");
        foreach (var (k, n) in counts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {k,-8} {n,9} calls, first in frame {first[k]}");
        ps.CloseDiscs();
        return 0;
    }
}
