using AtariCore;
using NesCore.Systems;

/// <summary>
/// a52probe &lt;rom&gt;... [--frames N] [--shots dir] [--bios file] [--layout l]: runs 5200 cartridges with Start pressed now and
/// then and the bottom button tapped, and prints the colours of the last frame, how many frames changed and where the CPU
/// is. With --bios, the given firmware is used (black-box comparison with the built-in one).
/// </summary>
static class A52Probe
{
    public static int Run(string[] a)
    {
        int frames = 900; string? shots = null, bios = null, layout = "auto";
        var roms = new List<string>();
        bool trace = false;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--shots": shots = a[++i]; break;
                case "--bios": bios = a[++i]; break;
                case "--layout": layout = a[++i]; break;
                case "--trace": trace = true; break;
                default: roms.Add(a[i]); break;
            }
        }
        CoreTest.AtariEntry(Atari5200Platform.Id);
        var entry = Platforms.Find(Atari5200Platform.Id)!;
        byte[]? biosData = null;
        if (bios != null)
        {
            biosData = File.ReadAllBytes(bios);
            if (RomFiles.IsZip(biosData)) (biosData, _, _, _) = RomFiles.ExtractRom(biosData, bios, [".a52", ".rom", ".bin"]);
        }
        var settings = new Override(PluginSettings.Defaults(entry), Atari5200Platform.KeyLayout, layout);
        foreach (var rom in roms)
        {
            byte[] data = File.ReadAllBytes(rom);
            string name = Path.GetFileName(rom);
            if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
            string res;
            var calls = new Dictionary<string, int>();
            var targets = new SortedDictionary<int, int>();
            try
            {
                var m = new Atari5200();
                m.Load(new BeamRacer.Sdk.LoadRequest { Image = data, FileName = name, Bios = biosData, Settings = settings, HostSampleRate = 48000 });
                if (trace)
                {
                    // black box: where the game enters the firmware, with what, and what the firmware writes before it leaves
                    bool inFw = false; string key = ""; var writes = new System.Text.StringBuilder();
                    int lastPc = 0; bool dumped = false, crashed = false;
                    var ring = new int[64]; int ringAt = 0;
                    m.Probe = pc =>
                    {
                        if (!dumped && pc is >= 0x4000 and < 0xC000)
                        {
                            dumped = true;
                            Console.WriteLine($"   start {pc:X4} S={m.Cpu.S:X2} P={m.Cpu.P:X2} line={m.Line} frame={m.FrameCount} nmien={m.Antic.Nmien:X2} irqen={m.Pokey.Irqen:X2} skctl={m.Pokey.Skctl:X2} consol={m.Gtia.ConsolOut:X2}");
                            Console.WriteLine("   zp  " + string.Join(" ", m.Ram[..0x20].Select(b => b.ToString("X2"))));
                            Console.WriteLine("   p2  " + string.Join(" ", m.Ram[0x200..0x220].Select(b => b.ToString("X2"))));
                        }
                        ring[ringAt++ & 63] = pc;
                        if (!crashed && m.FrameCount > 0 && pc is >= 0xC000 and < 0xF800)
                        {
                            crashed = true;
                            Console.WriteLine($"   ran into {pc:X4} at frame {m.FrameCount} line {m.Line}; before: " + string.Join(" ", Enumerable.Range(0, 64).Select(k => ring[(ringAt + k) & 63].ToString("X4"))));
                        }
                        bool fw = pc >= 0xC000;
                        if (fw && !inFw) targets[pc] = targets.GetValueOrDefault(pc) + 1;
                        if (fw && !inFw && lastPc is >= 0x4000 and < 0xC000 or < 0x4000) { key = $"{lastPc:X4}->{pc:X4} S={m.Cpu.S:X2}"; writes.Clear(); }
                        if (!fw && inFw && key.Length > 0) { string k = key + $" => {pc:X4} S={m.Cpu.S:X2} | " + writes; calls[k] = calls.GetValueOrDefault(k) + 1; key = ""; }
                        inFw = fw; lastPc = pc;
                    };
                    m.WriteProbe = (a, v) => { if (inFw && key.Length > 0 && writes.Length < 300 && (a < 0x100 || a >= 0x200 && a < 0x300 || a >= 0xC000)) writes.Append($"{a:X4}={v:X2} "); };
                }
                int changed = 0; uint last = 0;
                var input = new byte[Atari5200.FrameBytes];
                for (int f = 0; f < frames; f++)
                {
                    int b = f % 240 is >= 120 and < 126 ? 0x40 : f % 50 < 3 ? 0x10 : 0;
                    input[0] = (byte)b;
                    m.SetInput(input);
                    m.RunFrame();
                    uint h = 2166136261;
                    foreach (uint p in m.VideoBuffer) h = (h ^ p) * 16777619;
                    if (h != last) changed++;
                    last = h;
                }
                if (shots != null) CompatTest.Png.Save(m.VideoBuffer, Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + ".png"), m.VideoWidth, m.VideoHeight);
                res = $"{m.VideoBuffer.Distinct().Count(),3}c {changed,4}ch pc={m.Cpu.PC:X4} {m.Cart.Layout} dl={m.Antic.Dlist:X4} dma={m.Antic.Dmactl:X2} nmien={m.Antic.Nmien:X2}";
            }
            catch (Exception e) { res = e.GetType().Name + ": " + e.Message; }
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(rom),-44} {res}");
            foreach (var kv in calls.OrderByDescending(k => k.Value).Take(12)) Console.WriteLine($"   {kv.Value,6}x {kv.Key}");
            if (targets.Count > 0) Console.WriteLine("   entries: " + string.Join(" ", targets.Select(t => $"{t.Key:X4}x{t.Value}")));
        }
        return 0;
    }

    sealed class Override(BeamRacer.Sdk.ISettingsView inner, string key, string value) : BeamRacer.Sdk.ISettingsView
    {
        public string Get(string k) => k == key ? value : inner.Get(k);
        public int GetInt(string k) => inner.GetInt(k);
        public bool GetBool(string k) => inner.GetBool(k);
        public uint GetColour(string k) => inner.GetColour(k);
    }
}
