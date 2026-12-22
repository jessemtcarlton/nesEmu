using NesCore;
using NesCore.Systems;

/// <summary>Loads any game the layer check covers into its core as the apps run it (no BIOS where the core has a built-in one),
/// for <see cref="LayerTest"/>: NES, Game Boy / Color, Sega 8-bit, Mega Drive / 32X, PC Engine / SuperGrafx, Super NES, GBA,
/// Virtual Boy, VIC-20 / C64, MSX, the Atari 400/800/XL/XE and the registry's platforms (the Atari consoles).</summary>
static class LayerRig
{
    /// <summary>The loaded core, or null when the file is not a game for a covered system.</summary>
    public static IConsoleCore? Boot(string path)
    {
        var sys = RomFiles.Detect(path);
        switch (sys)
        {
            case ConsoleSystem.Nes:
                var nes = new Nes();
                nes.LoadCartridge(Cartridge.Load(nes, path));
                return nes;
            case ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor:
                var gb = new GbCore.GameBoy { RequestedModel = GbCore.GbModel.Auto };
                gb.Apu.DiscardOutput = true;
                gb.Load(GbCore.GbRomFile.Read(File.ReadAllBytes(path), path).Image, null);
                return gb;
            case ConsoleSystem.SuperNes:
                var snes = new SnesCore.Snes();
                snes.Apu.DiscardOutput = true;
                snes.Load(RomImage.Read(File.ReadAllBytes(path), path, RomFiles.SuperNesExtensions, stripCopierHeader: true).Image);
                return snes;
            case ConsoleSystem.GameBoyAdvance:
                var gba = new GbaCore.Gba { RtcStartTime = 1700000000 };
                gba.Apu.DiscardOutput = true;
                gba.Load(RomImage.Read(File.ReadAllBytes(path), path, RomFiles.Extensions(sys)).Image);
                return gba;
            case ConsoleSystem.VirtualBoy:
                var vb = new VbCore.Vb();
                vb.Vsu.DiscardOutput = true;
                vb.Load(VbTest.ReadRom(path));
                return vb;
        }
        if (RomFiles.IsSega8(sys))
        {
            var (data, name) = SmsTest.ReadRom(path, sys);
            var sms = new SmsCore.Sms { DiscardOutput = true };
            sms.Load(data, SmsCore.SegaInput.ModelOf(sys), name);
            return sms;
        }
        if (RomFiles.IsMegaDriveFamily(sys)) return MdTest.Boot(path);
        if (RomFiles.IsPcEngineFamily(sys)) return PceTest.Boot(path);
        if (RomFiles.IsCommodore(sys)) return CbmTest.Boot(path);
        if (RomFiles.IsMsx(sys)) return MsxTest.Boot(path);
        if (sys == ConsoleSystem.Atari8Bit) return CompatTest.BootA8(path);
        if (Platforms.Find(sys) is { Platform: not null } entry)
        {
            var core = new PluginConsoleCore(entry) { SampleRate = 48000 };
            byte[] data = File.ReadAllBytes(path);
            string name = Path.GetFileName(path);
            if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
            core.Load(data, name, PluginSettings.Defaults(entry), null, 48000);
            return core;
        }
        return null;
    }

    /// <summary>The same pad byte on the core's first input byte (what it means differs per core; both runs get the same), or
    /// with null none (the caller applied its own); the sound made so far is read and dropped.</summary>
    public static void Input(IConsoleCore core, byte? b)
    {
        if (b is { } v)
        {
            var f = new InputFrame();
            f[0] = v;
            core.ApplyInput(f);
        }
        var audio = Audio;
        while (core.ReadSamples(audio) > 0) { }
    }

    [ThreadStatic] static float[]? _audio;
    static float[] Audio => _audio ??= new float[16384];
}
