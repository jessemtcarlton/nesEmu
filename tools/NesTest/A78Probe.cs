using AtariCore;
using NesCore.Systems;

/// <summary>
/// a78probe &lt;rom&gt;... [--types hex,hex,...] [--frames N] [--shots dir]: runs headerless 7800 images under each cartridge type (an .a78 header
/// is put in front in memory) with Reset and the buttons pressed now and then, and prints how many colours the last frame has
/// and how many frames changed, to find the bank switching a headerless dump needs.
/// </summary>
static class A78Probe
{
    public static int Run(string[] a)
    {
        int frames = 900; string? shots = null;
        int[] types = [0x0000, 0x0002, 0x0006, 0x0012, 0x0016, 0x0042, 0x0046, 0x0100, 0x0200, 0x0001, 0x0003];
        var roms = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--shots": shots = a[++i]; break;
                case "--types": types = a[++i].Split(',').Select(t => Convert.ToInt32(t, 16)).ToArray(); break;
                default: roms.Add(a[i]); break;
            }
        }
        CoreTest.AtariEntry(Atari7800Platform.Id);
        var entry = Platforms.Find(Atari7800Platform.Id)!;
        foreach (var rom in roms)
        {
            byte[] data = File.ReadAllBytes(rom);
            string name = Path.GetFileName(rom);
            if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
            if (Cart7800.HasHeader(data)) data = data[Cart7800.HeaderSize..];
            var line = new System.Text.StringBuilder($"{Path.GetFileNameWithoutExtension(rom),-34}");
            foreach (int t in types)
            {
                var img = new byte[Cart7800.HeaderSize + data.Length];
                img[0] = 3; "ATARI7800"u8.CopyTo(img.AsSpan(1));
                img[49] = (byte)(data.Length >> 24); img[50] = (byte)(data.Length >> 16); img[51] = (byte)(data.Length >> 8); img[52] = (byte)data.Length;
                img[53] = (byte)(t >> 8); img[54] = (byte)t; img[55] = 1; img[56] = 1;
                data.CopyTo(img, Cart7800.HeaderSize);
                string res;
                try
                {
                    var m = new Atari7800();
                    m.Load(new BeamRacer.Sdk.LoadRequest { Image = img, FileName = "probe.a78", Settings = PluginSettings.Defaults(entry), HostSampleRate = 48000 });
                    int changed = 0; uint last = 0;
                    var input = new byte[32];
                    for (int f = 0; f < frames; f++)
                    {
                        input[0] = (byte)(f % 200 is >= 100 and < 104 ? 0x80 : f % 60 < 3 ? 0x10 : 0);
                        m.SetInput(input);
                        m.RunFrame();
                        uint h = 2166136261;
                        foreach (uint p in m.VideoBuffer) h = (h ^ p) * 16777619;
                        if (h != last) changed++;
                        last = h;
                    }
                    if (shots != null) CompatTest.Png.Save(m.VideoBuffer, Path.Combine(shots, $"{Path.GetFileNameWithoutExtension(rom)}_{t:X4}.png"), m.VideoWidth, m.VideoHeight);
                    res = $"{m.VideoBuffer.Distinct().Count()}c/{changed}ch";
                }
                catch (Exception e) { res = e.GetType().Name[..6]; }
                line.Append($" {t:X4}:{res,-10}");
            }
            Console.WriteLine(line);
        }
        return 0;
    }
}
