using MsxCore;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>The MSX and MSX2 (MsxCore): the machines' settings.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>The machine for the next MSX game: null = by the file (an MSX2 folder or .mx2: MSX2).</summary>
    public MsxModel? MsxModelSetting;
    /// <summary>The region (keyboard layout): null = by the file's name.</summary>
    public MsxRegion? MsxRegionSetting;
    /// <summary>The video standard: null = the region's, true = 50 Hz, false = 60 Hz.</summary>
    public bool? MsxPalSetting;
    public MsxFirmwareChoice MsxFirmwareSetting = MsxFirmwareChoice.Auto;
    public bool MsxFmSetting = true;
    public bool MsxMouseSetting;
    /// <summary>The user's original ROMs, or null.</summary>
    public Func<MsxRoms?>? MsxRomsFor;

    /// <summary>The running MSX, or null.</summary>
    public Msx? Msx => _core as Msx;

    Msx MakeMsx(ConsoleSystem system, string name, bool bySystem)
    {
        var (region, pal) = MsxContent.RegionOf(System.IO.Path.GetFileName(name));
        region = MsxRegionSetting ?? region;
        if (MsxRegionSetting != null) pal = region == MsxRegion.Europe;
        pal = MsxPalSetting ?? pal;
        var model = (bySystem ? null : MsxModelSetting) ?? (system == ConsoleSystem.Msx2 ? MsxModel.Msx2 : MsxModel.Msx1);
        var m = new Msx(model, region, pal, MsxFmSetting) { FirmwareChoice = MsxFirmwareSetting };
        m.SetOriginals(MsxRomsFor?.Invoke());
        m.MousePort[0] = MsxMouseSetting && model == MsxModel.Msx2;
        return m;
    }
}
