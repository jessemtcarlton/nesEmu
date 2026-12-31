using NesCore.Systems;
using Ps1Core;

namespace NesEmu;

/// <summary>The PlayStation (Ps1Core): opening its discs (a set's other discs in the Media menu), the user's BIOS, the pads.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Skip the BIOS intro (Settings &gt; PlayStation): the disc's boot program starts where the BIOS would start its
    /// shell. Applies at the next game load.</summary>
    public volatile bool Ps1FastBootSetting;
    /// <summary>A memory card in slot 2 and the pads starting in analog mode (Settings &gt; PlayStation); both apply at once.</summary>
    public volatile bool Ps1Card2Setting, Ps1AnalogSetting;
    /// <summary>Every game uses the shared memory cards unless it chose its own (Settings &gt; PlayStation); a game's choice comes from
    /// <see cref="Ps1CardChoiceOf"/> (its name to "", "own" or "shared"). Both apply at the next start of a game.</summary>
    public volatile bool Ps1SharedCardsSetting;
    public Func<string, string>? Ps1CardChoiceOf;

    /// <summary>The picture enhancements (Settings &gt; PlayStation): precise geometry, perspective-correct textures, subpixel
    /// rasterising. They change only the picture, so they apply at once, in netplay, movies and hardcore mode too.</summary>
    public void SetPs1Enhancements(bool precise, bool perspective, bool subpixel)
    {
        _ps1Precise = precise;
        _ps1Perspective = perspective;
        _ps1Subpixel = subpixel;
        lock (EmuLock) if (_core is Playstation ps) ApplyPs1Enhancements(ps);
    }

    bool _ps1Precise, _ps1Perspective, _ps1Subpixel;

    void ApplyPs1Enhancements(Playstation ps)
    {
        ps.PreciseGeometry = _ps1Precise;
        ps.PerspectiveCorrect = _ps1Perspective;
        ps.SubpixelRaster = _ps1Subpixel;
    }

    /// <summary>The running PlayStation, or null.</summary>
    public Playstation? Ps1 => _core as Playstation;
    /// <summary>A PlayStation game is running.</summary>
    public bool Ps1Active => _core is Playstation;

    /// <summary>Starts a PlayStation game from its disc (the drive gets the one opened; the set's other discs are in the Media
    /// menu). Throws <see cref="InvalidDataException"/> (a disc of another console, no BIOS: Ps1BiosFile.MissingMessage) with
    /// the running game untouched.</summary>
    void InstallPs1(string path, string? ephemeralName = null)
    {
        var (discs, names, first) = OpenDiscSet(path);
        var ps = new Playstation();
        ConfigurePs1(ps, path);
        try
        {
            var identity = discs[0].Identity(); // the game's image: what netplay identifies it by
            InstallCartCore(ps, () => ps.LoadDiscs(discs, names, first), identity, ephemeralName == null ? path : null, null, ephemeralName, null);
        }
        catch
        {
            if (!ReferenceEquals(ps.Discs.Count > 0 ? ps.Discs[0] : null, discs[0])) foreach (var d in discs) d.Dispose();
            throw;
        }
    }

    /// <summary>Puts the slot 2 card and the analog start setting on the running PlayStation (the card is there at once; the
    /// pads' mode at the next reset).</summary>
    public void ApplyPs1Pads()
    {
        lock (EmuLock)
            if (Ps1 is { } ps) { ps.Card2Inserted = Ps1Card2Setting; ps.PadsStartAnalog = Ps1AnalogSetting; }
    }

    void ConfigurePs1(Playstation ps, string? discPath)
    {
        ps.FastBoot = Ps1FastBootSetting;
        ps.Card2Inserted = Ps1Card2Setting;
        ps.PadsStartAnalog = Ps1AnalogSetting;
        ps.BiosFor = region => Ps1BiosFile.Find(region, discPath);
        ApplyPs1Enhancements(ps);
    }

    /// <summary>A copy of the running PlayStation with its game, for rendering a movie.</summary>
    IConsoleCore MakePs1RenderCore(string? rom)
    {
        if (rom == null) throw new InvalidOperationException("A game received over netplay cannot be rendered");
        var ps = new Playstation();
        ConfigurePs1(ps, rom);
        ps.SampleRate = 48000;
        var (discs, names, first) = OpenDiscSet(rom);
        try { ps.LoadDiscs(discs, names, first); }
        catch { foreach (var d in discs) d.Dispose(); throw; }
        return ps;
    }
}
