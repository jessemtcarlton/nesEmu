using CommodoreCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The VIC-20 and the C64 (CommodoreCore): opening their programs, cartridges, disks and tapes, and their settings.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Firmware for the next Commodore game: Auto (the user's originals when set), BeamRacer's own, or the originals.</summary>
    public CbmFirmwareChoice CbmFirmwareSetting = CbmFirmwareChoice.Auto;
    /// <summary>Video standard for the next Commodore game: null = by the file's name ("(Europe)" = PAL), else PAL / NTSC.</summary>
    public bool? CbmPalSetting;
    /// <summary>The C64's SID: the original 6581 or the later 8580.</summary>
    public SidModel C64SidSetting = SidModel.Mos6581;
    /// <summary>The VIC-20's memory expansion (null = Auto: by the program or cartridge).</summary>
    public Vic20Memory? Vic20MemorySetting;
    /// <summary>How much border the Commodore machines show (0 normal, 1 full, 2 none).</summary>
    public int CbmBorderSetting;
    /// <summary>Joystick 1 plays in port 1 (else port 2, which most C64 games read).</summary>
    public bool C64SwapJoysticksSetting;
    /// <summary>The user's original ROMs for a machine (KERNAL, BASIC, character ROM; and the 1541 ROM), or null.</summary>
    public Func<CbmKind, CbmRoms?>? CbmRomsFor;

    /// <summary>The running VIC-20 / C64, or null.</summary>
    public CbmMachine? Cbm => _core as CbmMachine;
    /// <summary>A VIC-20 or C64 game is running.</summary>
    public bool CbmActive => _core is CbmMachine;

    void InstallCbm(ConsoleSystem system, string path, string? patchPath) =>
        InstallCbm(system, File.ReadAllBytes(path), path, path, patchPath, patchPath == null ? null : File.ReadAllBytes(patchPath), null);

    /// <summary>Starts a VIC-20 / C64 game from a file's bytes (<paramref name="name"/>: its name, for the PAL tag and the
    /// cartridge's address; <paramref name="path"/> null with <paramref name="ephemeralName"/>: a game received over netplay).</summary>
    void InstallCbm(ConsoleSystem system, byte[] file, string name, string? path, string? patchPath, byte[]? patch, string? ephemeralName)
    {
        lock (EmuLock) SaveBattery(); // the running game's disk changes are staged first: the overlay read below sees them
        var content = CbmContent.Open(file, path ?? name, patch, siblings: path != null); // no siblings for a game with no file here
        bool pal = CbmPalSetting ?? CbmContent.IsPalName(name);
        var kind = system == ConsoleSystem.Vic20 ? CbmKind.Vic20 : CbmKind.C64;
        CbmMachine m = kind == CbmKind.Vic20
            ? new Vic20(pal) { MemoryOverride = Vic20MemorySetting }
            : new C64(pal, C64SidSetting);
        ConfigureCbm(m);
        // one message for what this load reports: the status line shows one text, so the notices are joined, not overwritten
        var notices = new List<string>();
        if (content.Media != null && path != null) notices.AddRange(MediaOverlay.LoadAll(Path.Combine(Settings.SaveDir, RomNameFor(path, patchPath)), content.Media, read: _saves.Read));
        InstallCartCore(m, () => content.LoadInto(m), content.Image, path, patchPath, ephemeralName, null);
        notices.AddRange(content.Problems); // a zip cut by its limits: the user is told what was left out
        if (notices.Count > 0) Notice?.Invoke(string.Join(" ", notices));
    }

    /// <summary>The settings a new Commodore machine starts with.</summary>
    void ConfigureCbm(CbmMachine m)
    {
        m.FirmwareChoice = CbmFirmwareSetting;
        var roms = CbmRomsFor?.Invoke(m.Kind);
        m.SetOriginals(roms);
        switch (m)
        {
            case C64 c:
                c.SetDriveRom(roms?.Drive);
                c.SwapJoysticks = C64SwapJoysticksSetting;
                c.Border = CbmBorderSetting switch { 1 => VicIIBorder.Full, 2 => VicIIBorder.Cropped, _ => VicIIBorder.Normal };
                break;
            case Vic20 v:
                v.SetDriveRom(roms?.Drive);
                v.Border = CbmBorderSetting switch { 1 => VicBorder.Full, 2 => VicBorder.Cropped, _ => VicBorder.Normal };
                break;
        }
    }

    /// <summary>A copy of the running Commodore machine with its game, for rendering a movie (the same model and settings).</summary>
    IConsoleCore MakeCbmRenderCore(string? rom)
    {
        CbmMachine running;
        lock (EmuLock) running = Cbm ?? throw new InvalidOperationException("No game loaded");
        if (rom == null) throw new InvalidOperationException("A game received over netplay cannot be rendered");
        var content = CbmContent.Open(File.ReadAllBytes(rom), rom, PatchPath == null ? null : File.ReadAllBytes(PatchPath));
        CbmMachine m = running is Vic20 v ? new Vic20(v.Pal) { MemoryOverride = v.Expansion } : new C64(running.Pal, ((C64)running).SidModel);
        ConfigureCbm(m);
        m.FirmwareChoice = running.BiosId == NesCore.Systems.BiosIds.BuiltIn ? CbmFirmwareChoice.BuiltIn : CbmFirmwareChoice.Original;
        m.SampleRate = 48000;
        content.LoadInto(m);
        return m;
    }

    /// <summary>Writes the disks' changes of the running Commodore game to its overlay files (EmuLock or emulation thread).</summary>
    void SaveCbmMedia()
    {
        if (_core is not IMediaCore { Media: { } bay } || RomPath == null) return;
        (_core as CbmMachine)?.FlushMedia();
        foreach (var (path, data) in MediaOverlay.TakeModified(Path.Combine(Settings.SaveDir, RomName), bay.Set)) _saves.Stage(path, data);
    }
}
