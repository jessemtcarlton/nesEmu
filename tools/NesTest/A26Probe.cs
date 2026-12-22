using AtariCore;
using NesCore.Systems;

/// <summary>
/// a26probe &lt;rom&gt; [--frames N] [--trace FRAME] [--max N] [--scheme s] [--shot png]: runs a 2600 game headless and prints each frame's line count, the
/// scheme, the PC and the bank; with --trace, the bus accesses of one frame (up to --max of them).
/// </summary>
static class A26Probe
{
    public static int Run(string[] a)
    {
        int frames = 30, trace = -1, max = 3000;
        string? rom = null, scheme = null, shot = null;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--trace": trace = int.Parse(a[++i]); break;
                case "--max": max = int.Parse(a[++i]); break;
                case "--scheme": scheme = a[++i]; break;
                case "--shot": shot = a[++i]; break;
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
        m.Load(new BeamRacer.Sdk.LoadRequest { Image = data, FileName = name, Settings = scheme == null ? PluginSettings.Defaults(entry) : new Override(PluginSettings.Defaults(entry), Atari2600Platform.KeyScheme, scheme), HostSampleRate = 48000 });
        Console.WriteLine($"{name}: {data.Length} bytes, scheme {m.Cart.Scheme}");
        for (int f = 0; f < frames; f++)
        {
            int n = 0;
            if (f == trace)
                m.Trace = (ad, v, w) => { if (n++ < max) Console.WriteLine($"  {(w ? "W" : "R")} {ad:X4} {v:X2}  PC={m.Cpu.PC:X4} line {m.Tia.Line} hc {m.Tia.Hc}"); };
            var input = new byte[32];
            if (f % 120 is >= 60 and < 64) input[0] = 0x80; else if (f % 50 < 3) input[0] = 0x10;
            m.SetInput(input);
            m.RunFrame();
            m.Trace = null;
            if (f == frames - 1 && shot != null) CompatTest.Png.Save(m.VideoBuffer, shot, m.VideoWidth, m.VideoHeight);
            if (frames > 40 && f % 60 != 59) continue;
            Console.WriteLine($"frame {f}: {m.Tia.LastFrameLines} lines, PC={m.Cpu.PC:X4} bank {m.Cart.Bank} jammed {m.Cpu.Jammed}");
        }
        return 0;
    }

    sealed class Override(BeamRacer.Sdk.ISettingsView inner, string key, string value) : BeamRacer.Sdk.ISettingsView
    {
        public string Get(string k) => k == key ? value : inner.Get(k);
        public bool GetBool(string k) => inner.GetBool(k);
        public int GetInt(string k) => inner.GetInt(k);
        public uint GetColour(string k) => inner.GetColour(k);
    }
}
