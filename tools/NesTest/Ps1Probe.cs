using NesCore.Display;
using System.Diagnostics;
using System.Text;
using NesCore.Media;
using Ps1Core;

/// <summary>
/// ps1probe: runs a PlayStation disc (or the BIOS alone) headless on the user's BIOS and reports how the boot goes: every
/// <c>--every</c> frames the CPU's PC, the POST value, the display mode, the TTY output of the BIOS, and a screenshot when
/// <c>--shots</c> names a folder. For investigating; the checks are in ps1test.
///   NesTest ps1probe &lt;disc.cue|none&gt; --bios &lt;file&gt; [--frames N] [--every K] [--shots dir] [--fast] [--tty]
/// </summary>
static class Ps1Probe
{
    public static int Run(string[] a)
    {
        if (a.Length < 2) { Console.Error.WriteLine("usage: ps1probe <disc|none> --bios <file> [--frames N] [--every K] [--shots dir] [--fast] [--tty]"); return 2; }
        string disc = a[1];
        string? bios = null, shots = null;
        int frames = 600, every = 60;
        bool fast = false, tty = false;
        var press = new List<(int From, int To, ushort Buttons)>();
        for (int i = 2; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--bios": bios = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--every": every = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--shots": shots = a[++i]; break;
                case "--fast": fast = true; break;
                case "--tty": tty = true; break;
                case "--press":
                    {
                        // buttons(hex, layout order)@from-to
                        var s = a[++i].Split('@', '-');
                        press.Add((int.Parse(s[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(s[2], System.Globalization.CultureInfo.InvariantCulture),
                            Convert.ToUInt16(s[0], 16)));
                        break;
                    }
            }
        }
        if (bios == null) { Console.Error.WriteLine("--bios is needed"); return 2; }
        var b = Ps1Bios.FromFile(bios);
        var ps = new Playstation { BiosFor = _ => b, FastBoot = fast };
        if (tty) { ps.Machine.Tty = new StringBuilder(); ps.Machine.UpdateWatch(); }
        if (shots != null) Directory.CreateDirectory(shots);
        if (disc == "none") LoadBiosOnly(ps, b);
        else if (disc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) ps.LoadExe(File.ReadAllBytes(disc));
        else
        {
            var img = CdImage.Open(disc);
            ps.LoadDiscs([img], [(Path.GetFileNameWithoutExtension(disc), Path.GetFileName(disc))], 0);
        }
        if (tty) { ps.Machine.Tty = new StringBuilder(); ps.Machine.UpdateWatch(); }
        Console.WriteLine($"BIOS {b.Model} region {b.Region}; disc region {(ps.Machine.Cd.Region == 0 ? "-" : ((char)ps.Machine.Cd.Region).ToString())}");
        var sw = Stopwatch.StartNew();
        int ttyShown = 0;
        for (int f = 1; f <= frames; f++)
        {
            ushort buttons = 0;
            foreach (var p in press) if (f >= p.From && f <= p.To) buttons |= p.Buttons;
            var frame = new NesCore.Systems.InputFrame();
            frame[0] = (byte)buttons; frame[1] = (byte)(buttons >> 8);
            ps.ApplyInput(frame);
            ps.RunFrame();
            if (f % every == 0 || f == frames)
            {
                var m = ps.Machine;
                var g = m.Gpu;
                Console.WriteLine($"f{f,5} pc={m.Cpu.Pc:X8} post={m.Post:X2} disp={(g.DisplayOff ? "off" : "on ")} mode={g.DisplayMode:X2} {g.FrameWidth}x{g.FrameHeight} istat={m.IStat:X3} imask={m.IMask:X3} cdstat={m.Cd.Stat:X2} lba={m.Cd.Lba} px={g.PixelsDrawn} {sw.Elapsed.TotalSeconds:F1}s");
                if (shots != null) PngWriter.Save(Path.Combine(shots, $"f{f:D5}.png"), g.FrameBuffer, g.FrameWidth, g.FrameHeight);
            }
            if (m2(ps) is { } t && t.Length > ttyShown) { Console.Write(t.ToString(ttyShown, t.Length - ttyShown)); ttyShown = t.Length; }
        }
        double secs = sw.Elapsed.TotalSeconds;
        Console.WriteLine($"{frames} frames in {secs:F1} s: {frames / secs:F1} fps");
        return 0;
        static StringBuilder? m2(Playstation p) => p.Machine.Tty;
    }

    /// <summary>The BIOS alone (no disc): its shell.</summary>
    static void LoadBiosOnly(Playstation ps, Ps1Bios b)
    {
        // an empty PS-X EXE is not wanted here: run the BIOS with the drive empty
        ps.LoadBiosOnly();
        _ = b;
    }
}
