using AtariCore;
using NesCore.Systems;

/// <summary>
/// jagprobe &lt;rom|zip&gt;... [--frames N] [--shots dir] [--bios file] [--trace] [--builtin] [--every N]: runs Jaguar programs and prints
/// where the 68000 is, how many frames changed, the picture's size and its colours. With --trace, black-box observation: the
/// I/O registers written before the 68000 first runs from the cartridge (the boot ROM's set-up, with --bios), the interrupt
/// vectors the game installs, and the interrupt enables it writes. With --every N, a status line every N frames.
/// </summary>
static class JaguarProbe
{
    public static int Run(string[] a)
    {
        int frames = 600, every = 0; string? shots = null, bios = null;
        bool trace = false, builtin = false;
        var roms = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--shots": shots = a[++i]; break;
                case "--bios": bios = a[++i]; break;
                case "--trace": trace = true; break;
                case "--builtin": builtin = true; break;
                case "--every": every = int.Parse(a[++i]); break;
                default: roms.Add(a[i]); break;
            }
        }
        var entry = CoreTest.AtariEntry(JaguarPlatform.Id);
        byte[]? biosData = null;
        if (bios != null)
        {
            biosData = File.ReadAllBytes(bios);
            if (RomFiles.IsZip(biosData)) (biosData, _, _, _) = RomFiles.ExtractRom(biosData, bios, [".j64", ".rom", ".bin"]);
        }
        var settings = new Override(PluginSettings.Defaults(entry), JaguarPlatform.KeyBoot, builtin ? "builtin" : "auto");
        if (shots != null) Directory.CreateDirectory(shots);
        foreach (var rom in roms)
        {
            byte[] data = File.ReadAllBytes(rom);
            string name = Path.GetFileName(rom);
            if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, [.. entry.Extensions, ".rom"]);
            var m = new Jaguar();
            var log = new List<string>();
            bool inCart = false;
            var seen = new HashSet<uint>();
            try
            {
                m.Load(new BeamRacer.Sdk.LoadRequest { Image = data, FileName = name, Bios = biosData, Settings = settings, HostSampleRate = 48000 });
                if (trace)
                {
                    m.WriteProbe = (addr, v, size) =>
                    {
                        bool cart = m.Cpu.PC is >= 0x800000 and < 0xE00000;
                        if (cart && !inCart) { inCart = true; log.Add($"   -- cartridge entered at {m.Cpu.PC:X6} frame {m.Frame} line {m.Line} SR={m.Cpu.SR:X4} A7={m.Cpu.A[7]:X6}"); }
                        if (!inCart && addr >= 0xF00000 && log.Count < 400) log.Add($"   boot {addr:X6} <- {v:X} ({size})");
                        if (inCart && addr < 0x400 && seen.Add(addr & ~3u) && seen.Count < 40) log.Add($"   game vector {addr:X3} written");
                        if (inCart && addr is 0xF000E0 or 0xF10020 && seen.Add(addr | (v & 0x1F) << 24)) log.Add($"   game enables {addr:X6} <- {v:X4}");
                    };
                }
                int changed = 0;
                uint prev = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int f = 0; f < frames; f++)
                {
                    int t = f % 120;
                    var input = new byte[6];
                    if (t is >= 60 and < 66) input[0] = 1 << JaguarPlatform.BitB;
                    if (t is >= 90 and < 96) input[1] = 1 << (JaguarPlatform.BitOption - 8);
                    if (t is >= 30 and < 36) input[0] |= 1 << JaguarPlatform.BitA;
                    if (t is >= 100 and < 106) input[0] |= 1 << JaguarPlatform.BitPause;
                    m.SetInput(input);
                    m.RunFrame();
                    uint h = Hash(m.VideoBuffer, m.VideoWidth * m.VideoHeight);
                    if (h != prev) changed++;
                    prev = h;
                    if (every > 0 && (f + 1) % every == 0) Console.WriteLine($"   frame {f + 1}: {Status(m)}");
                }
                double fps = frames / watch.Elapsed.TotalSeconds;
                int colours = m.VideoBuffer.AsSpan(0, m.VideoWidth * m.VideoHeight).ToArray().Distinct().Count();
                Console.WriteLine($"{name}: pc={m.Cpu.PC:X6}{(m.Cpu.Stopped ? " stopped" : "")}{(m.Cpu.Halted ? " HALTED" : "")} gpu={(m.Gpu.Running ? "run" : "off")}:{m.Gpu.Pc:X6} dsp={(m.Dsp.Running ? "run" : "off")}:{m.Dsp.Pc:X6} {m.VideoWidth}x{m.VideoHeight} colours={colours} changed={changed} vmode={m.Tom.Vmode:X4} olp={m.Tom.Olp:X6} int={m.Tom.IntEnable:X2} {fps:F0} fps");
                foreach (var l in log) Console.WriteLine(l);
                if (shots != null) CompatTest.Png.Save(m.VideoBuffer, Path.Combine(shots, Path.GetFileNameWithoutExtension(name) + ".png"), m.VideoWidth, m.VideoHeight);
            }
            catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or InvalidOperationException)
            {
                Console.WriteLine($"{name}: {e.GetType().Name} {e.Message}");
                foreach (var l in log.Take(60)) Console.WriteLine(l);
            }
        }
        return 0;
    }

    /// <summary>One line on the machine now: the processors, the video mode, the interrupts and the picture's colours.</summary>
    static string Status(Jaguar m)
    {
        int colours = m.VideoBuffer.AsSpan(0, m.VideoWidth * m.VideoHeight).ToArray().Distinct().Count();
        return $"68k={m.Cpu.PC:X6} sr={m.Cpu.SR:X4}{(m.Cpu.Stopped ? " stopped" : "")} gpu={(m.Gpu.Running ? "run" : "off")}:{m.Gpu.Pc:X6} dsp={(m.Dsp.Running ? "run" : "off")}:{m.Dsp.Pc:X6} "
            + $"vmode={m.Tom.Vmode:X4} olp={m.Tom.Olp:X6} int1={m.Tom.IntEnable:X2}/{m.Tom.IntPending:X2} jint={m.Jerry.IntEnable:X2}/{m.Jerry.IntPending:X2} "
            + $"genb={m.Gpu.IrqEnable:X2}/{m.Gpu.IrqLatch:X2} denb={m.Dsp.IrqEnable:X2}/{m.Dsp.IrqLatch:X2} {m.VideoWidth}x{m.VideoHeight} colours={colours}";
    }

    static uint Hash(uint[] px, int n)
    {
        uint h = 2166136261;
        for (int i = 0; i < n; i += 7) h = (h ^ px[i]) * 16777619;
        return h;
    }

    sealed class Override(BeamRacer.Sdk.ISettingsView inner, string key, string value) : BeamRacer.Sdk.ISettingsView
    {
        public string Get(string k) => k == key ? value : inner.Get(k);
        public int GetInt(string k) => inner.GetInt(k);
        public bool GetBool(string k) => inner.GetBool(k);
        public uint GetColour(string k) => inner.GetColour(k);
    }
}
