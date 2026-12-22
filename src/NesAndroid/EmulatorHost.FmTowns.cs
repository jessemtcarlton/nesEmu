using FmTownsCore;
using NesCore;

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
