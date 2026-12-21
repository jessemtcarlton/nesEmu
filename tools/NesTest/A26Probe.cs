using AtariCore;
using NesCore.Systems;

/// <summary>
/// a26probe &lt;rom&gt; [--frames N] [--trace FRAME] [--max N]: runs a 2600 game headless and prints each frame's line count, the
/// scheme, the PC and the bank; with --trace, the bus accesses of one frame (up to --max of them).
/// </summary>
static class A26Probe
{
    public static int Run(string[] a)
    {
        int frames = 30, trace = -1, max = 3000;
        string? rom = null;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--trace": trace = int.Parse(a[++i]); break;
                case "--max": max = int.Parse(a[++i]); break;
                default: rom = a[i]; break;
            }
        }
        if (rom == null) { Console.WriteLine("a26probe <rom> [--frames N] [--trace FRAME] [--max N]"); return 2; }
        CoreTest.AtariEntry(Atari2600Platform.Id);
        var entry = Platforms.Find(Atari2600Platform.Id)!;
        byte[] data = File.ReadAllBytes(rom);
        string name = Path.GetFileName(rom);
        if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
        var m = new Atari2600();
        m.Load(new BeamRacer.Sdk.LoadRequest { Image = data, FileName = name, Settings = PluginSettings.Defaults(entry), HostSampleRate = 48000 });
        Console.WriteLine($"{name}: {data.Length} bytes, scheme {m.Cart.Scheme}");
        for (int f = 0; f < frames; f++)
        {
            int n = 0;
            if (f == trace)
                m.Trace = (ad, v, w) => { if (n++ < max) Console.WriteLine($"  {(w ? "W" : "R")} {ad:X4} {v:X2}  PC={m.Cpu.PC:X4} line {m.Tia.Line} hc {m.Tia.Hc}"); };
            m.SetInput(new byte[32]);
            m.RunFrame();
            m.Trace = null;
            Console.WriteLine($"frame {f}: {m.Tia.LastFrameLines} lines, PC={m.Cpu.PC:X4} bank {m.Cart.Bank} jammed {m.Cpu.Jammed}");
        }
        return 0;
    }
}
