using NesCore.Media;
using Ps1Core;

/// <summary>
/// ps1bios trace: which BIOS functions a game calls, counted by running it as a black box: every jump to A0h, B0h or C0h with
/// its function number in R9, and every SYSCALL with its number in R4. Only the numbers are counted (no BIOS byte is read).
///   NesTest ps1bios trace --bios file|builtin --disc path [--frames N] [--press N]
/// </summary>
static partial class Ps1BiosTest
{
    static int Trace(string[] a)
    {
        string? bios = null, disc = null;
        int frames = 3000, press = 0;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--bios" && i + 1 < a.Length) bios = a[++i];
            else if (a[i] == "--disc" && i + 1 < a.Length) disc = a[++i];
            else if (a[i] == "--frames" && i + 1 < a.Length) frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--press" && i + 1 < a.Length) press = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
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
        m.Cpu.BeforeInstruction = pc =>
        {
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
