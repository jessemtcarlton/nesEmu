using MsxCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The MSX and MSX2 (MsxCore): opening their cartridges, tapes and disks, and their settings.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>The machine for the next MSX game: null = by the file (an MSX2 folder or .mx2: MSX2), else MSX1 or MSX2.</summary>
    public MsxModel? MsxModelSetting;
    /// <summary>The region (keyboard layout): null = by the file's name (Japan unless it names Europe or the USA).</summary>
    public MsxRegion? MsxRegionSetting;
    /// <summary>The video standard: null = the region's (Europe 50 Hz), else 50 Hz (true) / 60 Hz.</summary>
    public bool? MsxPalSetting;
    /// <summary>BIOS for the next MSX game: Auto (the user's originals when set), BeamRacer's own, or the originals.</summary>
    public MsxFirmwareChoice MsxFirmwareSetting = MsxFirmwareChoice.Auto;
    /// <summary>The FM unit (MSX-MUSIC) is plugged in.</summary>
    public bool MsxFmSetting = true;
    /// <summary>A mouse in joystick port 1 (MSX2) instead of a joystick.</summary>
    public bool MsxMouseSetting;
    /// <summary>The user's original ROMs, or null.</summary>
    public Func<MsxRoms?>? MsxRomsFor;

    /// <summary>The running MSX, or null.</summary>
    public Msx? Msx => _core as Msx;
    /// <summary>An MSX game is running.</summary>
    public bool MsxActive => _core is Msx;

    void InstallMsx(ConsoleSystem system, string path, string? patchPath) =>
        InstallMsx(system, File.ReadAllBytes(path), path, path, patchPath, patchPath == null ? null : File.ReadAllBytes(patchPath), null);

    /// <summary>Starts an MSX game from a file's bytes (<paramref name="name"/>: its name, for the region; <paramref name="path"/>
    /// null with <paramref name="ephemeralName"/>: a game received over netplay).</summary>
    void InstallMsx(ConsoleSystem system, byte[] file, string name, string? path, string? patchPath, byte[]? patch, string? ephemeralName, bool bySystem = false)
    {
        lock (EmuLock) SaveBattery(); // the running game's disk changes are staged first: the overlay reads below see them
        var content = MsxContent.Open(file, path ?? name, patch, siblings: path != null); // no siblings for a game with no file here
        var m = NewMsx(system, name, bySystem);
        // one message for what this load reports: the status line shows one text, so the notices are joined, not overwritten
        var notices = new List<string>();
        if (content.Media != null && path != null) notices.AddRange(MediaOverlay.LoadAll(Path.Combine(Settings.SaveDir, RomNameFor(path, patchPath)), content.Media, read: _saves.Read));
        else if (content.Media == null && path != null && Msx.DiskExtensions.Contains(Path.GetExtension(content.FileName).ToLowerInvariant()))
        {
            // a single disk: its overlay through a one-image set
            content.Media = new MediaSet([new MediaImage(Path.GetFileNameWithoutExtension(content.FileName), content.FileName, content.Data)]);
            notices.AddRange(MediaOverlay.LoadAll(Path.Combine(Settings.SaveDir, RomNameFor(path, patchPath)), content.Media, read: _saves.Read));
        }
        InstallCartCore(m, () => content.LoadInto(m), content.Image, path, patchPath, ephemeralName, null);
        notices.AddRange(content.Problems); // a zip cut by its limits: the user is told what was left out
        if (notices.Count > 0) Notice?.Invoke(string.Join(" ", notices));
    }

    Msx NewMsx(ConsoleSystem system, string name, bool bySystem)
    {
        var (region, pal) = MsxContent.RegionOf(Path.GetFileName(name));
        region = MsxRegionSetting ?? region;
        if (MsxRegionSetting != null) pal = region == MsxRegion.Europe;
        pal = MsxPalSetting ?? pal;
        var model = (bySystem ? null : MsxModelSetting) ?? (system == ConsoleSystem.Msx2 ? MsxModel.Msx2 : MsxModel.Msx1);
        var m = new Msx(model, region, pal, MsxFmSetting) { FirmwareChoice = MsxFirmwareSetting };
        m.SetOriginals(MsxRomsFor?.Invoke());
        m.MousePort[0] = MsxMouseSetting && model == MsxModel.Msx2;
        return m;
    }

    /// <summary>A copy of the running MSX with its game, for rendering a movie (the same machine and settings).</summary>
    IConsoleCore MakeMsxRenderCore(string? rom)
    {
        Msx running;
        lock (EmuLock) running = Msx ?? throw new InvalidOperationException("No game loaded");
        if (rom == null) throw new InvalidOperationException("A game received over netplay cannot be rendered");
        var content = MsxContent.Open(File.ReadAllBytes(rom), rom, PatchPath == null ? null : File.ReadAllBytes(PatchPath));
        var m = new Msx(running.Model, running.Region, running.Pal, running.FmUnit)
        {
            FirmwareChoice = running.BiosId == BiosIds.BuiltIn ? MsxFirmwareChoice.BuiltIn : MsxFirmwareChoice.Original,
            SampleRate = 48000,
        };
        m.SetOriginals(MsxRomsFor?.Invoke());
        m.MousePort[0] = running.MousePort[0];
        content.LoadInto(m);
        return m;
    }
}
