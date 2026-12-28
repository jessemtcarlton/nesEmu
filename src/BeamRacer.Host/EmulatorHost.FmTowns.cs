using FmTownsCore;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The FM Towns (FmTownsCore): opening its CD and floppy images, the user's ROMs, and the mouse.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Firmware for the next FM Towns game (Auto: the user's original ROMs; BeamRacer has no boot ROM of its own yet).</summary>
    public TownsFirmwareChoice TownsFirmwareSetting = TownsFirmwareChoice.Auto;
    /// <summary>The user's original FM Towns ROMs, or null.</summary>
    public Func<TownsRoms?>? TownsRomsFor;
    /// <summary>The mouse is plugged into the FM Towns' second pad port (Emulation &gt; FM Towns; it moves with the host mouse
    /// while the keyboard is captured or the pointer is over the picture with a button held).</summary>
    public volatile bool TownsMouseSetting;

    /// <summary>The running FM Towns, or null.</summary>
    public FmTowns? Towns => _core as FmTowns;
    /// <summary>An FM Towns game is running.</summary>
    public bool TownsActive => _core is FmTowns;

    // the host mouse since the last frame (display control events, any thread): movement in picture pixels, buttons held
    int _townsDx, _townsDy, _townsButtons;

    /// <summary>The display control reports mouse movement (picture pixels) and buttons (bit 0 left, bit 1 right).</summary>
    public void TownsMouseInput(int dx, int dy, int buttons)
    {
        Interlocked.Add(ref _townsDx, dx);
        Interlocked.Add(ref _townsDy, dy);
        Volatile.Write(ref _townsButtons, buttons);
    }

    /// <summary>The FM Towns frame: pads 1-2, the mouse in bytes 4-6 (movement since the last frame, buttons, connected), the
    /// reset / power flags and the keyboard / media tail.</summary>
    PortInput TownsFrame(PortInput q)
    {
        q.BakeTurbo(Towns?.FrameCount ?? 0);
        var r = new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)), Tail = q.Tail };
        if (TownsMouseSetting)
        {
            int dx = Interlocked.Exchange(ref _townsDx, 0), dy = Interlocked.Exchange(ref _townsDy, 0);
            r.Turbo = (byte)(sbyte)Math.Clamp(dx, -127, 127);
            r.TurboPeriod = (byte)(sbyte)Math.Clamp(dy, -127, 127);
            r.ZapperX = (byte)(0x80 | (Volatile.Read(ref _townsButtons) & 3));
        }
        return r;
    }

    void InstallTowns(string path, string? ephemeralName)
    {
        lock (EmuLock) SaveBattery(); // the running game's disk changes are staged first: the overlay read below sees them
        var t = new FmTowns();
        ConfigureTowns(t);
        var media = FmTowns.OpenMedia(path);
        if (media.Count > 0 && ephemeralName == null) MediaOverlay.LoadAll(Path.Combine(Settings.SaveDir, RomNameFor(path, null)), media, read: _saves.Read);
        // a disc's "image" is its identity (netplay offers and matches discs by it, as the Sega CD's); a floppy's is the file
        byte[] image;
        if (RomFiles.IsCdName(path)) { using var disc = CdImage.Open(path); image = disc.Identity(); }
        else image = media.Count > 0 ? media[0].Data : [];
        InstallCartCore(t, () => t.Load(path, media), image, ephemeralName == null ? path : null, null, ephemeralName, null);
    }

    void ConfigureTowns(FmTowns t)
    {
        t.FirmwareChoice = TownsFirmwareSetting;
        t.SetOriginals(TownsRomsFor?.Invoke());
    }

    /// <summary>A copy of the running FM Towns with its game, for rendering a movie.</summary>
    IConsoleCore MakeTownsRenderCore(string? rom)
    {
        if (rom == null) throw new InvalidOperationException("A game received over netplay cannot be rendered");
        var t = new FmTowns();
        ConfigureTowns(t);
        t.SampleRate = 48000;
        t.Load(rom);
        return t;
    }
}
