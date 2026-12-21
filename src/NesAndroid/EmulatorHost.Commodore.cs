using CommodoreCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>The VIC-20 and the C64 (CommodoreCore): the machines' settings and their disks' overlay files.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Firmware for the next Commodore game (Auto: the user's originals when set, else BeamRacer's own).</summary>
    public CbmFirmwareChoice CbmFirmwareSetting = CbmFirmwareChoice.Auto;
    /// <summary>Video standard for the next Commodore game: null = by the file's name.</summary>
    public bool? CbmPalSetting;
    public SidModel C64SidSetting = SidModel.Mos6581;
    public Vic20Memory? Vic20MemorySetting;
    /// <summary>0 normal border, 1 full, 2 none.</summary>
    public int CbmBorderSetting;
    public bool C64SwapJoysticksSetting;
    /// <summary>The user's original ROMs for a machine, or null.</summary>
    public Func<CbmKind, CbmRoms?>? CbmRomsFor;

    /// <summary>The folder of the saves (and the imported ROM sets).</summary>
    public string SaveFolder => _saveDir;

    /// <summary>The running VIC-20 / C64, or null.</summary>
    public CbmMachine? Cbm => _core as CbmMachine;

    CbmMachine MakeCbm(ConsoleSystem system, string name)
    {
        bool pal = CbmPalSetting ?? CbmContent.IsPalName(name);
        CbmMachine m = system == ConsoleSystem.Vic20 ? new Vic20(pal) { MemoryOverride = Vic20MemorySetting } : new C64(pal, C64SidSetting);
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
        return m;
    }

    /// <summary>Writes the disks' changes of the running Commodore game to its overlay files.</summary>
    void SaveCbmMedia()
    {
        if (_core is not IMediaCore { Media: { } bay } || SaveBase == null) return;
        (_core as CbmMachine)?.FlushMedia();
        try { MediaOverlay.SaveModified(Path.Combine(_saveDir, SaveBase), bay.Set); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
