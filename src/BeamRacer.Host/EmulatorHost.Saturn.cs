using NesCore.Systems;
using SaturnCore;

namespace NesEmu;

/// <summary>The Saturn (SaturnCore): opening its discs (a set's other discs in the Media menu), the user's BIOS for the disc's
/// region, the region and the clock (Settings &gt; Saturn), the two pads.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Settings &gt; Saturn: the region ("auto" the disc's, "jp", "us", "eu": <see cref="SaturnRegion.Choices"/>) and the
    /// clock set to the computer's time at power on (off: the clock is unset, and the BIOS asks for the language and the time).
    /// Both apply at the next start of a game. Any thread.</summary>
    public volatile string SaturnRegionSetting = "auto";
    public volatile bool SaturnClockSetting = true;

    /// <summary>The running Saturn, or null.</summary>
    public Saturn? SaturnConsole => _core as Saturn;
    /// <summary>A Saturn game is running.</summary>
    public bool SaturnActive => _core is Saturn;

    /// <summary>Starts a Saturn game from its disc (the drive gets the one opened; the set's other discs are in the Media menu).
    /// Throws <see cref="InvalidDataException"/> (a disc of another console, no BIOS: SaturnBiosFile.MissingMessage) with the
    /// running game untouched.</summary>
    void InstallSaturn(string path, string? ephemeralName = null)
    {
        var (discs, names, first) = OpenDiscSet(path);
        var sat = new Saturn();
        ConfigureSaturn(sat, discs[first], path);
        try
        {
            var identity = discs[0].Identity(); // the game's image: what a state and the battery file are kept by
            InstallCartCore(sat, () => sat.LoadDiscs(discs, names, first), identity, ephemeralName == null ? path : null, null, ephemeralName, null);
        }
        catch
        {
            if (!ReferenceEquals(sat.Discs.Count > 0 ? sat.Discs[0] : null, discs[0])) foreach (var d in discs) d.Dispose();
            throw;
        }
    }

    /// <summary>The region, its BIOS and the clock for a disc (<paramref name="disc"/> null: the BIOS alone).</summary>
    void ConfigureSaturn(Saturn sat, NesCore.Media.CdImage? disc, string? discPath)
    {
        char region = SaturnRegion.For(SaturnRegionSetting, disc);
        sat.AreaCode = SaturnRegion.AreaCode(region);
        sat.BiosProvider = () => SaturnBiosFile.Find(region, discPath);
        sat.ClockAtPowerOn = SaturnClockSetting ? DateTime.Now : null;
    }

    /// <summary>A copy of the running Saturn with its game, for rendering a movie.</summary>
    IConsoleCore MakeSaturnRenderCore(string? rom)
    {
        if (rom == null) throw new InvalidOperationException("A game received over netplay cannot be rendered");
        var (discs, names, first) = OpenDiscSet(rom);
        var sat = new Saturn { SampleRate = 48000 };
        ConfigureSaturn(sat, discs[first], rom);
        try { sat.LoadDiscs(discs, names, first); }
        catch { foreach (var d in discs) d.Dispose(); throw; }
        return sat;
    }
}
