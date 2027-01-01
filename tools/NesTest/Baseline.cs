using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using GbCore;
using NesCore;
using NesCore.Library;
using NesCore.Systems;

/// <summary>
/// Regression baseline: per-ROM hashes of work RAM + picture at fixed frames under the diff harness's scripted input.
///   NesTest baseline record &lt;baseline.json&gt; [--list roms.txt | --set &lt;folder under the ROM-set root&gt;] [--frames 600,1800,3000]
///                           [--lib dir] [--testroms dir] [--roms dir] [--jobs N]
///   NesTest baseline check  &lt;baseline.json&gt; [--lib dir] [--testroms dir] [--roms dir] [--jobs N] [--only lib|test|set] [--update-flags] [--no-layers]
///   NesTest baseline pick   &lt;roms.txt&gt; [--count 300] [--lib dir]        (choose a mapper-diverse game list from the library)
///   NesTest baseline testlist &lt;roms.txt&gt; [--testroms dir]                  (every .nes under the test ROM root)
/// ROMs are named "lib:&lt;path relative to the library root&gt;", "test:&lt;path relative to the test ROM root&gt;" or
/// "set:&lt;path relative to the ROM-set root&gt;" (the per-system No-Intro folders, e.g. "set:Nintendo - Game Boy/Tetris (World).zip").
/// Roots default to $NES_LIB or the local library, $NES_TESTROMS or ./testroms, and $NES_ROMSETS or X:\Emulators\Roms. ROMs whose
/// file is missing are reported and skipped (CI has no library). NES entries keep the mapper; Game Boy entries the system ("GB" or
/// "GBC", by the model Auto picks) and hash work RAM (+ HRAM, + the Color's other banks) and the ARGB picture. Every entry made
/// since the set baselines also has "crc" (CRC32 of the ROM image without an iNES header), so a ROM file replaced by another dump
/// under the same name is reported as such instead of as a behaviour change. check exits 1 when any present ROM's hashes changed
/// (or it now fails to load / loaded before). Entries also keep "layers", the hidden-layer check's flags over the run (LayerCheck.cs, sampled
/// every fourth frame; "" for none): check reports a flag that appears or goes away as a change, and --update-flags writes the
/// flags into a baseline whose hashes all held. --no-layers runs without the check (no flags compared): a hash change seen both
/// ways is not the check's doing.
/// </summary>
static class Baseline
{
    const string DefaultLib = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)";
    const string DefaultSets = @"X:\Emulators\Roms";

    sealed class Roots
    {
        public string Lib = Environment.GetEnvironmentVariable("NES_LIB") ?? DefaultLib;
        public string Test = Environment.GetEnvironmentVariable("NES_TESTROMS") ?? "testroms";
        public string Sets = Environment.GetEnvironmentVariable("NES_ROMSETS") ?? DefaultSets;
        public string? Resolve(string id)
        {
            int c = id.IndexOf(':');
            if (c < 0) return null;
            string root = id[..c] switch { "lib" => Lib, "test" => Test, "set" => Sets, _ => "" };
            return root.Length == 0 ? null : Path.Combine(root, id[(c + 1)..].Replace('/', Path.DirectorySeparatorChar));
        }
    }

    public static int Run(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("usage: baseline record|check|pick|testlist <file> [options]"); return 2; }
        string cmd = a[1], file = a[2];
        var roots = new Roots();
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id); // the platforms built in from source, registered as the apps do
        string? list = null, only = null, set = null; int[] frames = { 600, 1800, 3000 }; int jobs = Environment.ProcessorCount, count = 300;
        bool updateFlags = false;
        for (int i = 3; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--list": list = a[++i]; break;
                case "--frames": frames = a[++i].Split(',').Select(int.Parse).OrderBy(x => x).ToArray(); break;
                case "--lib": roots.Lib = a[++i]; break;
                case "--testroms": roots.Test = a[++i]; break;
                case "--roms": roots.Sets = a[++i]; break;
                case "--set": set = a[++i]; break;
                case "--jobs": jobs = int.Parse(a[++i]); break;
                case "--count": count = int.Parse(a[++i]); break;
                case "--only": only = a[++i]; break;
                case "--update-flags": updateFlags = true; break;
                case "--no-layers": LayerCheck.Disabled = true; break;
            }
        }
        return cmd switch
        {
            "record" => Record(file, list, set, frames, roots, jobs),
            "check" => Check(file, roots, jobs, only, updateFlags),
            "pick" => Pick(file, roots, count, jobs),
            "testlist" => TestList(file, roots),
            _ => 2,
        };
    }

    /// <summary>One ROM's run: the system ("NES" with its mapper, "GB" / "GBC"), the ROM's CRC32, the hashes at the requested frames
    /// ("ramhash:screenhash" per frame), or "error: ..." when the ROM does not load/run.</summary>
    sealed record RomRun(string System, int Mapper, uint Crc, Dictionary<int, string> H, string? Err)
    {
        /// <summary>The hidden-layer check's flags over the run ("" for none; null for a core without a layer report).</summary>
        public string? Flags { get; init; }
    }

    static RomRun Hash(string path, int[] frames)
    {
        try
        {
            var sys = RomFiles.Detect(path);
            if (RomFiles.IsGameBoy(sys)) return HashGb(path, frames);
            if (RomFiles.IsSega8(sys)) return HashSms(path, sys, frames);
            if (sys == ConsoleSystem.VirtualBoy) return HashVb(path, frames);
            if (sys == ConsoleSystem.PokemonMini) return HashPm(path, frames);
            if (sys == ConsoleSystem.SuperNes) return HashSnes(path, frames);
            if (sys == ConsoleSystem.SegaCd) return HashSegaCd(path, frames);
            if (RomFiles.IsMegaDriveFamily(sys)) return HashMd(path, frames);
            if (RomFiles.IsPcEngineFamily(sys)) return HashPce(path, frames);
            if (RomFiles.IsCommodore(sys)) return HashCbm(path, frames);
            if (RomFiles.IsMsx(sys)) return HashMsx(path, frames);
            if (sys == ConsoleSystem.Atari8Bit) return HashA8(path, frames);
            if (Platforms.Find(sys) is { Platform: not null } plugin) return HashPlugin(path, plugin, frames);
            int n = frames.Max();
            var input = new byte[n + 2];
            for (int f = 0; f < input.Length; f++) input[f] = DiffTest.DefaultInput(f);
            var r = DiffTest.RunOurs(path, null, input, n, only: frames.ToHashSet(), layers: true);
            return new("NES", r.Mapper, r.Crc, frames.ToDictionary(f => f, f => $"{r.Ram[f]:x8}:{r.Scr[f]:x8}"), null) { Flags = r.Flags };
        }
        catch (Exception ex) { return new("", -1, 0, new(), ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>Game Boy run: model by the header (Auto), no boot ROM, <see cref="DiffTest.DefaultInput"/> on the joypad (same bit
    /// order as the NES pad); hashes after frame k's <see cref="GameBoy.RunFrame"/> (frames counted from 1 like the NES runs).</summary>
    static RomRun HashGb(string path, int[] frames)
    {
        var file = GbRomFile.Read(File.ReadAllBytes(path), path);
        var gb = new GameBoy { RequestedModel = GbModel.Auto };
        gb.Apu.DiscardOutput = true;
        gb.Load(file.Image, null);
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(gb);
        int n = frames.Max();
        for (int f = 1; f <= n; f++)
        {
            gb.SetButtons(DiffTest.DefaultInput(f - 1));
            lc?.Before();
            gb.RunFrame();
            lc?.After();
            if (!frames.Contains(f)) continue;
            uint ram = DiffTest.FnvBasis;
            foreach (var m in gb.Memory)
                if (m.Name is "wram" or "wram-banks" or "hram")
                    for (int i = 0; i < m.Size; i++) ram = (ram ^ m.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            foreach (var px in gb.FrameBuffer) scr = (scr ^ px) * DiffTest.FnvPrime;
            h[f] = $"{ram:x8}:{scr:x8}";
        }
        return new(gb.RunningSystem == ConsoleSystem.GameBoyColor ? "GBC" : "GB", -1, gb.RomCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>SG-1000 / Master System / Game Gear run: the console by the file (as the apps pick it), no BIOS,
    /// <see cref="DiffTest.DefaultInput"/> through the apps' NES-pad mapping (B = 1, A = 2, Start = Pause / Start); hashes of
    /// the 8 KB system RAM and the ARGB picture after frame k.</summary>
    static RomRun HashSms(string path, ConsoleSystem sys, int[] frames)
    {
        var (data, name) = SmsTest.ReadRom(path, sys);
        var sms = new SmsCore.Sms { DiscardOutput = true };
        sms.Load(data, SmsCore.SegaInput.ModelOf(sys), name);
        var ram = sms.Memory.First(m => m.Name == "ram");
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(sms);
        int n = frames.Max();
        for (int f = 1; f <= n; f++)
        {
            sms.SetButtons(0, SmsCore.SegaInput.FromNesPad(DiffTest.DefaultInput(f - 1), true));
            lc?.Before();
            sms.RunFrame();
            lc?.After();
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            for (int i = 0; i < ram.Size; i++) r = (r ^ ram.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            foreach (var px in sms.FrameBuffer) scr = (scr ^ px) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        string tag = sms.Model switch { SmsCore.SmsModel.Sg1000 => "SG", SmsCore.SmsModel.GameGear => "GG", _ => "SMS" };
        return new(tag, -1, sms.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>Super NES run (the Sufami Turbo and Satellaview sets): the built-in add-on BIOS, <see cref="SnesAddOnTest.Script"/>
    /// on pad 1; hashes of work RAM + cartridge RAM (the achievements map) and the visible ARGB picture after frame k.</summary>
    static RomRun HashSnes(string path, int[] frames)
    {
        var image = RomImage.Read(File.ReadAllBytes(path), path, RomFiles.SuperNesExtensions, stripCopierHeader: true);
        var snes = new SnesCore.Snes();
        snes.Apu.DiscardOutput = true;
        snes.Load(image.Image);
        var ram = snes.Memory.First(m => m.Name == "achievements");
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(snes);
        int n = frames.Max();
        for (int f = 1; f <= n; f++)
        {
            snes.SetButtons(0, SnesAddOnTest.Script(f - 1));
            lc?.Before();
            snes.RunFrame();
            lc?.After();
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            for (int i = 0; i < ram.Size; i++) r = (r ^ ram.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            // the visible picture only: the buffer past it is not the console's (as for the Mega Drive and PC Engine)
            for (int i = 0; i < snes.FrameWidth * snes.FrameHeight; i++) scr = (scr ^ snes.FrameBuffer[i]) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new(snes.AddOn == SnesCore.SnesAddOn.None ? "SNES" : snes.AddOn.ToString(), -1, snes.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>Virtual Boy run: <see cref="VbTest.ScriptedInput"/> on the game pad; hashes of WRAM + game pak RAM and the
    /// anaglyph ARGB picture after frame k.</summary>
    static RomRun HashVb(string path, int[] frames)
    {
        var vb = new VbCore.Vb();
        vb.Vsu.DiscardOutput = true;
        vb.Load(VbTest.ReadRom(path));
        var ram = vb.Memory.First(m => m.Name == "achievements");
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(vb);
        int n = frames.Max();
        for (int f = 1; f <= n; f++)
        {
            vb.Buttons = VbTest.ScriptedInput(f - 1);
            lc?.Before();
            vb.RunFrame();
            lc?.After();
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            for (int i = 0; i < ram.Size; i++) r = (r ^ ram.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            foreach (var px in vb.FrameBuffer.AsSpan(0, 384 * 224)) scr = (scr ^ px) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new("VB", -1, vb.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>Pokémon Mini run: <see cref="PmTest.ScriptedInput"/> on the keys; hashes of RAM + registers (the 4 KiB RAM
    /// then 2000h-20FFh) and the ARGB picture after frame k.</summary>
    static RomRun HashPm(string path, int[] frames)
    {
        var pm = new PmCore.Pm { DiscardOutput = true };
        pm.Load(PmTest.ReadRom(path));
        var ram = pm.Memory.First(m => m.Name == "ram");
        var bus = pm.Memory.First(m => m.Name == "bus");
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(pm);
        int n = frames.Max();
        for (int f = 1; f <= n; f++)
        {
            pm.Buttons = PmTest.ScriptedInput(f - 1);
            lc?.Before();
            pm.RunFrame();
            lc?.After();
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            for (int i = 0; i < ram.Size; i++) r = (r ^ ram.Peek(i)) * DiffTest.FnvPrime;
            for (int i = 0x2000; i < 0x2100; i++) r = (r ^ bus.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            foreach (var px in pm.FrameBuffer) scr = (scr ^ px) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new("PM", -1, pm.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>Mega Drive run: the console by the header and the file name (Auto), six-button pads, <see cref="DiffTest.DefaultInput"/>
    /// through the apps' mapping (NES A = C, B = B, Start = Start, Select = Mode); hashes of the 64 KB 68000 RAM and the ARGB
    /// picture after frame k.</summary>
    static RomRun HashMd(string path, int[] frames)
    {
        var md = MdTest.Boot(path);
        return HashMdRun(md, frames);
    }

    /// <summary>Sega CD disc (.cue, .iso, .chd) with the built-in BIOS (so the baseline needs no user file), hashed as a Mega
    /// Drive game (the main 68000's RAM and the picture); system "SCD".</summary>
    static RomRun HashSegaCd(string path, int[] frames)
    {
        var md = new MdCore.Md { DiscardOutput = true, SampleRate = 48000, McdBiosOverride = MdCore.McdBios.BuiltIn };
        var disc = NesCore.Media.CdImage.Open(path);
        try { md.LoadDisc(disc, path); }
        catch { disc.Dispose(); throw; }
        try
        {
            var r = HashMdRun(md, frames);
            return r with { System = "SCD" };
        }
        finally { md.CloseDiscs(); }
    }

    static RomRun HashMdRun(MdCore.Md md, int[] frames)
    {
        var ram = md.Memory.First(m => m.Name == "ram");
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(md);
        int n = frames.Max();
        for (int f = 1; f <= n; f++)
        {
            int b = DiffTest.DefaultInput(f - 1);
            ushort pad = (ushort)((b & NesCore.Controller.Up) != 0 ? MdCore.Md.ButtonUp : 0);
            if ((b & NesCore.Controller.Down) != 0) pad |= MdCore.Md.ButtonDown;
            if ((b & NesCore.Controller.Left) != 0) pad |= MdCore.Md.ButtonLeft;
            if ((b & NesCore.Controller.Right) != 0) pad |= MdCore.Md.ButtonRight;
            if ((b & NesCore.Controller.A) != 0) pad |= MdCore.Md.ButtonC;
            if ((b & NesCore.Controller.B) != 0) pad |= MdCore.Md.ButtonB;
            if ((b & NesCore.Controller.Start) != 0) pad |= MdCore.Md.ButtonStart;
            if ((b & NesCore.Controller.Select) != 0) pad |= MdCore.Md.ButtonMode;
            md.SetButtons(0, pad);
            lc?.Before();
            md.RunFrame();
            lc?.After();
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            for (int i = 0; i < ram.Size; i++) r = (r ^ ram.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            for (int i = 0; i < md.FrameWidth * md.FrameHeight; i++) scr = (scr ^ md.FrameBuffer[i]) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new(md.Mars != null ? "32X" : "MD", -1, md.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>PC Engine / SuperGrafx run: <see cref="DiffTest.DefaultInput"/> on pad 1 through the apps' mapping (NES A = I,
    /// B = II, Start = Run, Select = Select); hashes of the work RAM and the ARGB picture after frame k.</summary>
    static RomRun HashPce(string path, int[] frames)
    {
        var pce = PceTest.Boot(path);
        var ram = pce.Memory.First(m => m.Name == "ram");
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(pce);
        int n = frames.Max();
        for (int f = 1; f <= n; f++)
        {
            int b = DiffTest.DefaultInput(f - 1);
            int pad = 0;
            if ((b & NesCore.Controller.Up) != 0) pad |= PceCore.Pce.ButtonUp;
            if ((b & NesCore.Controller.Down) != 0) pad |= PceCore.Pce.ButtonDown;
            if ((b & NesCore.Controller.Left) != 0) pad |= PceCore.Pce.ButtonLeft;
            if ((b & NesCore.Controller.Right) != 0) pad |= PceCore.Pce.ButtonRight;
            if ((b & NesCore.Controller.A) != 0) pad |= PceCore.Pce.ButtonI;
            if ((b & NesCore.Controller.B) != 0) pad |= PceCore.Pce.ButtonII;
            if ((b & NesCore.Controller.Start) != 0) pad |= PceCore.Pce.ButtonRun;
            if ((b & NesCore.Controller.Select) != 0) pad |= PceCore.Pce.ButtonSelect;
            pce.SetButtons(0, (ushort)pad);
            lc?.Before();
            pce.RunFrame();
            lc?.After();
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            for (int i = 0; i < ram.Size; i++) r = (r ^ ram.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            for (int i = 0; i < pce.FrameWidth * PceCore.Pce.FrameHeight; i++) scr = (scr ^ pce.FrameBuffer[i]) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new(pce.SuperGrafx ? "SGX" : "PCE", -1, pce.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>A platform of the registry (the Atari consoles) through PluginConsoleCore as the apps run it: the default
    /// settings, <see cref="DiffTest.DefaultInput"/> put on port 1's buttons by role (NES A / B / Select / Start = the roles A / B /
    /// Select / Start); hashes of the platform's work RAM spaces and the ARGB picture after frame k.</summary>
    static RomRun HashPlugin(string path, PlatformEntry entry, int[] frames)
    {
        using var core = new PluginConsoleCore(entry);
        byte[] data = File.ReadAllBytes(path);
        string name = Path.GetFileName(path);
        if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
        core.Load(data, name, PluginSettings.Defaults(entry), null, 48000);
        var rams = core.Memory.Where(m => m.Kind == MemoryKind.WorkRam).ToList();
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(core);
        int n = frames.Max();
        var port = entry.Layout!.Ports[0];
        var audio = new float[16384];
        for (int f = 1; f <= n; f++)
        {
            int b = DiffTest.DefaultInput(f - 1), std = 0;
            (byte Nes, BeamRacer.Sdk.StandardButton Role)[] map =
            [
                (NesCore.Controller.Up, BeamRacer.Sdk.StandardButton.Up), (NesCore.Controller.Down, BeamRacer.Sdk.StandardButton.Down),
                (NesCore.Controller.Left, BeamRacer.Sdk.StandardButton.Left), (NesCore.Controller.Right, BeamRacer.Sdk.StandardButton.Right),
                (NesCore.Controller.A, BeamRacer.Sdk.StandardButton.A), (NesCore.Controller.B, BeamRacer.Sdk.StandardButton.B),
                (NesCore.Controller.Select, BeamRacer.Sdk.StandardButton.Select), (NesCore.Controller.Start, BeamRacer.Sdk.StandardButton.Start),
            ];
            foreach (var (nes, role) in map) if ((b & nes) != 0) std |= Platforms.StandardBit(role);
            uint bits = entry.PortBitsFromStandard(0, std);
            var frame = new InputFrame();
            for (int i = 0; i < port.Width; i++) frame[port.Offset + i] = (byte)(bits >> (8 * i));
            core.ApplyInput(frame);
            lc?.Before();
            core.RunFrame();
            lc?.After();
            while (core.ReadSamples(audio) > 0) { }
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            foreach (var m in rams) for (int i = 0; i < m.Size; i++) r = (r ^ m.Peek(i)) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            for (int i = 0; i < core.FrameWidth * core.FrameHeight; i++) scr = (scr ^ core.FrameBuffer[i]) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new(entry.ShortName, -1, core.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>VIC-20 / C64 run with BeamRacer's firmware (CbmTest.Boot: PAL by the name), <see cref="DiffTest.DefaultInput"/> on
    /// both joystick ports (fire = A / B, SPACE = Select, RETURN = Start); hashes of the 64 KB RAM and the ARGB picture after frame k.</summary>
    static RomRun HashCbm(string path, int[] frames)
    {
        var m = CbmTest.Boot(path);
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(m);
        int n = frames.Max();
        var buf = new float[16384];
        for (int f = 1; f <= n; f++)
        {
            var input = new InputFrame();
            byte b = DiffTest.DefaultInput(f - 1);
            input[0] = b; input[1] = b;
            m.ApplyInput(input);
            lc?.Before();
            m.RunFrame();
            lc?.After();
            while (m.ReadSamples(buf) > 0) { }
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            foreach (byte x in m.Ram) r = (r ^ x) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            for (int i = 0; i < m.FrameWidth * m.FrameHeight; i++) scr = (scr ^ m.FrameBuffer[i]) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new(m.System == ConsoleSystem.Vic20 ? "VIC20" : "C64", -1, m.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>MSX / MSX2 run with BeamRacer's BIOS (MsxTest.Boot), <see cref="DiffTest.DefaultInput"/> on both joystick ports;
    /// hashes of the main RAM and the ARGB picture after frame k.</summary>
    static RomRun HashMsx(string path, int[] frames)
    {
        var m = MsxTest.Boot(path);
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(m);
        int n = frames.Max();
        var buf = new float[16384];
        for (int f = 1; f <= n; f++)
        {
            var input = new InputFrame();
            byte b = DiffTest.DefaultInput(f - 1);
            input[0] = b; input[1] = b;
            m.ApplyInput(input);
            lc?.Before();
            m.RunFrame();
            lc?.After();
            while (m.ReadSamples(buf) > 0) { }
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            foreach (byte x in m.WorkRam) r = (r ^ x) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            for (int i = 0; i < m.FrameWidth * m.FrameHeight; i++) scr = (scr ^ m.FrameBuffer[i]) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new(m.Model == MsxCore.MsxModel.Msx2 ? "MSX2" : "MSX", -1, m.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    /// <summary>Atari 400/800/XL/XE on the 800XL with BeamRacer's OS (CompatTest.BootA8), <see cref="DiffTest.DefaultInput"/> on
    /// both joysticks; hashes of the 64 KB RAM and the ARGB picture after frame k.</summary>
    static RomRun HashA8(string path, int[] frames)
    {
        var m = CompatTest.BootA8(path);
        var h = new Dictionary<int, string>();
        var lc = LayerCheck.For(m);
        int n = frames.Max();
        var buf = new float[16384];
        for (int f = 1; f <= n; f++)
        {
            var input = new InputFrame();
            byte b = DiffTest.DefaultInput(f - 1);
            input[0] = b; input[1] = b;
            m.ApplyInput(input);
            lc?.Before();
            ((IConsoleCore)m).RunFrame();
            lc?.After();
            while (m.ReadSamples(buf) > 0) { }
            if (!frames.Contains(f)) continue;
            uint r = DiffTest.FnvBasis;
            foreach (byte x in m.Ram) r = (r ^ x) * DiffTest.FnvPrime;
            uint scr = DiffTest.FnvBasis;
            for (int i = 0; i < m.FrameWidth * m.FrameHeight; i++) scr = (scr ^ m.FrameBuffer[i]) * DiffTest.FnvPrime;
            h[f] = $"{r:x8}:{scr:x8}";
        }
        return new("A8", -1, m.ContentCrc, h, null) { Flags = lc?.FlagText() };
    }

    static int Record(string file, string? list, string? set, int[] frames, Roots roots, int jobs)
    {
        List<string> ids;
        if (list != null) ids = File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).Distinct().ToList();
        else if (set != null)
        {
            string dir = Path.Combine(roots.Sets, set);
            if (!Directory.Exists(dir)) { Console.WriteLine($"record: {dir} not found"); return 2; }
            ids = Directory.EnumerateFiles(dir).Where(RomIndex.IsRom).Select(p => "set:" + Path.GetRelativePath(roots.Sets, p).Replace('\\', '/')).ToList();
        }
        else if (File.Exists(file)) ids = JsonNode.Parse(File.ReadAllText(file))!["roms"]!.AsObject().Select(kv => kv.Key).ToList();
        else { Console.WriteLine("record: --list required for a new baseline"); return 2; }
        var res = new ConcurrentDictionary<string, JsonObject>();
        var sw = Stopwatch.StartNew();
        int missing = 0;
        Limits.ForEach(ids, jobs, id =>
        {
            var p = roots.Resolve(id);
            if (p == null || !File.Exists(p)) { Interlocked.Increment(ref missing); Console.WriteLine($"missing {id}"); return; }
            var r = Hash(p, frames);
            var o = new JsonObject();
            if (r.Err != null) o["error"] = r.Err;
            else
            {
                if (r.System == "NES") o["mapper"] = r.Mapper; else o["system"] = r.System;
                if (id.StartsWith("set:", StringComparison.Ordinal)) o["crc"] = r.Crc.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
                foreach (var (f, v) in r.H) o[f.ToString()] = v;
                if (r.Flags != null) o["layers"] = r.Flags;
            }
            res[id] = o;
        });
        var roms = new JsonObject();
        foreach (var id in ids.Where(res.ContainsKey).OrderBy(x => x, StringComparer.Ordinal)) roms[id] = res[id];
        var root = new JsonObject
        {
            ["comment"] = "NesTest baseline: per frame, FNV-1a of work RAM and of the picture (NES: CPU RAM and the 9-bit color indices at scanline 240 dot 0; Game Boy: WRAM+HRAM and the ARGB frame; Sega 8-bit: system RAM and the ARGB frame; Mega Drive and 32X: 68000 RAM and the ARGB picture, the 32X's layer included; PC Engine and SuperGrafx: the work RAM (8 KB, 32 KB on the SuperGrafx) and the ARGB picture), DiffTest.DefaultInput on pad 1. Regenerate with `NesTest baseline record <this file>` after an intended behaviour change.",
            ["frames"] = new JsonArray(frames.Select(f => (JsonNode)f).ToArray()),
            ["roms"] = roms,
        };
        File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
        Console.WriteLine($"recorded {roms.Count} ROMs ({missing} missing) in {sw.Elapsed.TotalSeconds:F0}s -> {file}");
        return 0;
    }

    static int Check(string file, Roots roots, int jobs, string? only, bool updateFlags = false)
    {
        var j = JsonNode.Parse(File.ReadAllText(file))!;
        int[] frames = j["frames"]!.AsArray().Select(x => (int)x!).ToArray();
        var entries = j["roms"]!.AsObject().Where(kv => only == null || kv.Key.StartsWith(only + ":")).Select(kv => (kv.Key, kv.Value!.AsObject())).ToList();
        int same = 0, changed = 0, flagOnly = 0, missing = 0;
        var report = new ConcurrentBag<string>();
        var flagsNow = new ConcurrentDictionary<string, string>();
        var sw = Stopwatch.StartNew();
        Limits.ForEach(entries, jobs, e =>
        {
            var (id, exp) = e;
            var p = roots.Resolve(id);
            if (p == null || !File.Exists(p)) { Interlocked.Increment(ref missing); return; }
            var r = Hash(p, frames);
            var (h, err) = (r.H, r.Err);
            string? diff = null, flagDiff = null;
            string? expErr = (string?)exp["error"];
            string? expCrc = (string?)exp["crc"];
            if (expCrc != null && err == null && expCrc != r.Crc.ToString("x8", System.Globalization.CultureInfo.InvariantCulture))
                diff = $"ROM file differs from the recorded one (crc {expCrc}, now {r.Crc:x8}): re-record this entry";
            else if (err != null || expErr != null) { if (err != expErr) diff = $"error was '{expErr}' now '{err}'"; }
            else
            {
                var bad = frames.Where(f => (string?)exp[f.ToString()] != h[f]).ToList();
                if (bad.Count > 0) diff = "frames " + string.Join(", ", bad.Select(f => $"{f} ({What((string?)exp[f.ToString()] ?? ":", h[f])})"));
                // the hidden-layer check: a flag that appears or goes away is a change of its own, reported with the hashes
                string? expLayers = (string?)exp["layers"];
                if (r.Flags != null && expLayers != null && r.Flags != expLayers)
                    flagDiff = $"layer flags were '{expLayers}' now '{r.Flags}'";
            }
            if (r.Flags != null) flagsNow[id] = r.Flags;
            if (diff != null) { Interlocked.Increment(ref changed); report.Add($"CHANGED {id}: {diff}" + (flagDiff == null ? "" : "; " + flagDiff)); }
            else if (flagDiff != null) { Interlocked.Increment(ref flagOnly); report.Add($"FLAGS {id}: {flagDiff}"); }
            else Interlocked.Increment(ref same);
        });
        foreach (var l in report.OrderBy(x => x)) Console.WriteLine(l);
        var (write, exit) = Decide(updateFlags, changed, flagOnly);
        if (write)
        {
            // --update-flags: the hashes held, so the entries take the layer check's flags (a baseline made before the check had none,
            // or one whose flags changed: a flag-only change is what the option is for)
            foreach (var (id, exp) in entries) if (flagsNow.TryGetValue(id, out var fl)) exp["layers"] = fl;
            File.WriteAllText(file, j.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
            Console.WriteLine($"layer flags written for {flagsNow.Count} entries ({flagOnly} flag-only changes) -> {file}");
        }
        else if (updateFlags) Console.WriteLine($"layer flags not written: {changed} hash change(s) (--update-flags needs none)");
        Console.WriteLine($"baseline {Path.GetFileName(file)}: {same} same, {changed} changed, {flagOnly} flags changed, {missing} missing (skipped) in {sw.Elapsed.TotalSeconds:F0}s");
        return exit;
    }

    /// <summary>What a check does with its tally. --update-flags writes the flags when no hash changed, flag-only differences
    /// included; check exits 1 when a hash or a flag changed, unless the flags were written.</summary>
    internal static (bool WriteFlags, int Exit) Decide(bool updateFlags, int changed, int flagOnly)
    {
        bool write = updateFlags && changed == 0;
        return (write, !write && changed + flagOnly > 0 ? 1 : 0);
    }

    static string What(string was, string now)
    {
        var o = was.Split(':'); var n = now.Split(':');
        bool ram = o[0] != n[0], scr = o.Length < 2 || o[1] != n[1];
        return ram && scr ? "ram+screen" : ram ? "ram" : "screen";
    }

    /// <summary>Picks ~count games: every mapper we support gets at least one ROM (top-level library zips first, then GoodNES "[!]" dumps),
    /// the rest filled round-robin across mappers from the top-level zips.</summary>
    static int Pick(string outFile, Roots roots, int count, int jobs)
    {
        var top = Directory.EnumerateFiles(roots.Lib, "*.zip", SearchOption.TopDirectoryOnly).ToList();
        string good = Path.Combine(roots.Lib, "[NES] - GoodNES V3.23b", "AlphaSorted");
        var goodFiles = Directory.Exists(good)
            ? Directory.EnumerateFiles(good, "*.nes", SearchOption.AllDirectories).Where(f => Path.GetFileName(f).Contains("[!]") && !Path.GetFileName(f).Contains("(Hack")).ToList()
            : new List<string>();
        Console.WriteLine($"pick: scanning {top.Count} top-level zips + {goodFiles.Count} GoodNES [!] dumps");
        var probe = new ConcurrentBag<(string path, bool isTop, int mapper)>();
        Limits.ForEach(top.Select(p => (p, true)).Concat(goodFiles.Select(p => (p, false))), jobs, t =>
        {
            try
            {
                var nes = new Nes(); var c = Cartridge.Load(nes, t.p);
                if (c.IsFds) return;
                nes.LoadCartridge(c); // throws for unsupported mappers
                probe.Add((t.p, t.Item2, c.MapperNumber));
            }
            catch { }
        });
        var byMapper = probe.GroupBy(x => x.mapper).ToDictionary(g => g.Key, g => g.OrderBy(x => x.isTop ? 0 : 1).ThenBy(x => x.path, StringComparer.OrdinalIgnoreCase).ToList());
        var picked = new List<string>();
        foreach (var (m, l) in byMapper.OrderBy(kv => kv.Key)) picked.Add(l[0].path);
        var queues = byMapper.ToDictionary(kv => kv.Key, kv => new Queue<string>(kv.Value.Where(x => x.isTop).Select(x => x.path).Where(p => !picked.Contains(p))));
        while (picked.Count < count && queues.Values.Any(q => q.Count > 0))
            foreach (var q in queues.Values.Where(q => q.Count > 0))
                if (picked.Count < count) picked.Add(q.Dequeue());
        var lines = picked.Select(p => "lib:" + Path.GetRelativePath(roots.Lib, p).Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal).ToList();
        File.WriteAllLines(outFile, new[] { $"# {lines.Count} ROMs covering {byMapper.Count} mappers (NesTest baseline pick)" }.Concat(lines));
        Console.WriteLine($"pick: {lines.Count} ROMs, {byMapper.Count} mappers -> {outFile}");
        return 0;
    }

    static int TestList(string outFile, Roots roots)
    {
        var lines = Directory.EnumerateFiles(roots.Test, "*.nes", SearchOption.AllDirectories)
            .Select(p => "test:" + Path.GetRelativePath(roots.Test, p).Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal).ToList();
        File.WriteAllLines(outFile, lines);
        Console.WriteLine($"testlist: {lines.Count} ROMs -> {outFile}");
        return 0;
    }
}
