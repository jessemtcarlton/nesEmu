using System.Diagnostics;
using NesCore.Systems;

/// <summary>
/// "consolebench &lt;rom|zip&gt;... [--frames N]": how fast the Super NES and GBA cores run a game the way the apps run it (sound
/// made and read every frame at 48 kHz, the picture left in the core), one game after another on one thread. Prints the frames
/// per second and the share of a 60 Hz frame's time budget each game needs.
/// </summary>
static class ConsoleBench
{
    public static int Run(string[] a)
    {
        int frames = 1200;
        var roms = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else roms.Add(a[i]);
        }
        if (roms.Count == 0) { Console.WriteLine("usage: consolebench <rom|zip>... [--frames N]"); return 2; }
        var samples = new float[16384];
        int bad = 0;
        foreach (var path in roms)
        {
            var system = RomFiles.Detect(path);
            IConsoleCore core = system switch
            {
                ConsoleSystem.SuperNes => new SnesCore.Snes(),
                ConsoleSystem.GameBoyAdvance => new GbaCore.Gba(),
                _ => new GbCore.GameBoy(),
            };
            core.SampleRate = 48000;
            try
            {
                var img = RomImage.Read(File.ReadAllBytes(path), path, RomFiles.Extensions(system), stripCopierHeader: system == ConsoleSystem.SuperNes);
                switch (core)
                {
                    case SnesCore.Snes s: s.Load(img.Image); break;
                    case GbaCore.Gba g: g.Load(img.Image); break;
                    case GbCore.GameBoy gb: gb.Load(img.Image, null); break;
                }
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or GbaCore.GbaUnsupportedCartException)
            {
                Console.WriteLine($"{Path.GetFileName(path)}: not loaded: {e.Message}");
                bad++;
                continue;
            }
            for (int f = 0; f < 120; f++) { core.RunFrame(); core.ReadSamples(samples); } // past the boot
            var sw = Stopwatch.StartNew();
            for (int f = 0; f < frames; f++) { core.RunFrame(); core.ReadSamples(samples); }
            double fps = frames / sw.Elapsed.TotalSeconds;
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{ConsoleSystems.Name(system)}: {Path.GetFileNameWithoutExtension(path)}: {fps:F0} fps ({1000 / fps:F2} ms a frame, {100 * core.FrameRate / fps:F0}% of real time)"));
        }
        return bad == 0 ? 0 : 1;
    }
}
