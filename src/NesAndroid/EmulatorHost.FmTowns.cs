using FmTownsCore;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>The FM Towns (FmTownsCore): the user's ROMs, the firmware choice and the touch mouse.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Firmware for the next FM Towns game (Auto: the user's original ROMs; BeamRacer has no boot ROM of its own yet).</summary>
    public TownsFirmwareChoice TownsFirmwareSetting = TownsFirmwareChoice.Auto;
    /// <summary>The user's original FM Towns ROMs, or null.</summary>
    public Func<TownsRoms?>? TownsRomsFor;
    /// <summary>The mouse is plugged into the second pad port: a finger dragged on the picture moves it, a tap clicks.</summary>
    public volatile bool TownsMouseSetting = true;

    /// <summary>The running FM Towns, or null.</summary>
    public FmTowns? Towns => _core as FmTowns;

    // the touch mouse since the last frame (UI thread): movement in picture pixels, buttons held
    int _townsDx, _townsDy, _townsButtons;

    /// <summary>The touch controls report mouse movement (FM Towns picture pixels) and buttons (bit 0 left, bit 1 right).</summary>
    public void TownsMouseInput(int dx, int dy, int buttons)
    {
        Interlocked.Add(ref _townsDx, dx);
        Interlocked.Add(ref _townsDy, dy);
        Volatile.Write(ref _townsButtons, buttons);
    }

    /// <summary>The console of the disc in <see cref="DiscSource"/> (by its first data sector, <see cref="RomFiles.DetectCd"/>); the
    /// Sega CD when it cannot be told (its loader then says what is wrong).</summary>
    ConsoleSystem DiscSystem()
    {
        var src = DiscSource!.Value;
        var (name, open) = src.Discs[Math.Clamp(src.First, 0, src.Discs.Count - 1)];
        try
        {
            using var d = CdImage.Open(name, open);
            return RomFiles.DetectCd(d) ?? ConsoleSystem.SegaCd;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return ConsoleSystem.SegaCd; }
    }

    /// <summary>An FM Towns disc from <see cref="DiscSource"/>, read in place through the document provider: its identity (netplay
    /// and the library match discs by it) and the load. Only the disc opened goes into the drive (no disc swaps on Android).</summary>
    (byte[] Identity, Action Load) PrepareTownsDisc(out FmTowns core)
    {
        var src = DiscSource ?? throw new InvalidDataException("An FM Towns disc must be opened from its folder (the cue sheet and its track files): open it from the library.");
        var (name, open) = src.Discs[Math.Clamp(src.First, 0, src.Discs.Count - 1)];
        byte[] id;
        using (var d = CdImage.Open(name, open)) id = d.Identity();
        var t = MakeTowns(name);
        t.OpenDisc = n => CdImage.Open(n, open);
        core = t;
        return (id, () => t.Load(name, new MediaSet()));
    }

    FmTowns MakeTowns(string name)
    {
        _ = name;
        var t = new FmTowns { FirmwareChoice = TownsFirmwareSetting };
        t.SetOriginals(TownsRomsFor?.Invoke());
        return t;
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
}
