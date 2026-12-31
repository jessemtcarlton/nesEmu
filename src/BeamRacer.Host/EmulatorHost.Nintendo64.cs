using N64Core;
using NesCore;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The Nintendo 64 (N64Core): its cartridges, Settings &gt; Nintendo 64 (the save type, the pak in each controller, the
/// Expansion Pak, the controllers plugged in) and the Rumble Pak's motor on the players' controllers.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Settings &gt; Nintendo 64: the save type (Auto: the game list, else the game's first access), the Expansion Pak,
    /// the controllers plugged in (1-4) and the pak in each. They apply at the next start of a game (the game sees them at power
    /// on). Any thread.</summary>
    public volatile N64SaveType N64SaveTypeSetting = N64SaveType.Auto;
    public volatile bool N64ExpansionPakSetting = true;
    public volatile int N64ControllersSetting = 4;
    public readonly N64Pak[] N64PaksSetting = [N64Pak.ControllerPak, N64Pak.None, N64Pak.None, N64Pak.None];

    /// <summary>The last Nintendo 64 that ran: its RDP threads are ended once another game replaces it (emulation thread).</summary>
    Nintendo64? _n64Last;

    /// <summary>The running Nintendo 64, or null.</summary>
    public Nintendo64? N64 => _core as Nintendo64;
    /// <summary>A Nintendo 64 game is running.</summary>
    public bool N64Active => _core is Nintendo64;

    /// <summary>The Rumble Pak's motors on the players' controllers (bit per player; emulation thread).</summary>
    int _n64Rumbling;

    void ConfigureN64(Nintendo64 n)
    {
        n.SaveOverride = N64SaveTypeSetting;
        n.ExpansionPak = N64ExpansionPakSetting;
        n.Controllers = Math.Clamp(N64ControllersSetting, 1, 4);
        for (int p = 0; p < 4; p++) n.Paks[p] = N64PaksSetting[p];
    }

    /// <summary>Starts a Nintendo 64 game (a .z64, .v64 or .n64 image in any byte order). Throws <see cref="InvalidDataException"/>
    /// for a file that is not one, with the running game untouched.</summary>
    void InstallN64(byte[] image, string? path, string? patchPath, string? ephemeralName, string? patchStatus)
    {
        var n = new Nintendo64(); // a console per game: a file that fails to load leaves the running one untouched
        ConfigureN64(n);
        InstallCartCore(n, () => n.LoadRom(image), image, path, patchPath, ephemeralName, patchStatus);
    }

    /// <summary>A copy of the running Nintendo 64 with its game, for rendering a movie (the render disposes it: its RDP threads end).</summary>
    IConsoleCore MakeN64RenderCore(byte[] image)
    {
        var n = new Nintendo64 { SampleRate = 48000 };
        ConfigureN64(n);
        n.LoadRom(image);
        return n;
    }

    /// <summary>The Nintendo 64's frame from the sampled input (<see cref="Input.Apply"/>): pads 1-2 and their sticks in bytes 0-7,
    /// the reset / power flags, pads 3-4 and their sticks in bytes 12-19 (N64InputLayout).</summary>
    PortInput N64Frame(in PortInput q)
    {
        var f = new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Pad3 = q.Pad3, Pad4 = q.Pad4, Turbo = q.Turbo, TurboPeriod = q.TurboPeriod, ZapperX = q.ZapperX, ZapperY = q.ZapperY,
            Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)) };
        for (int i = 0; i < 2; i++)
        {
            int v = Volatile.Read(ref _input.N64Pads34[i]);
            int at = 12 + 2 * i - PortInput.Size, stick = N64InputLayout.StickByte34 + 2 * i - PortInput.Size;
            f.Tail[at] = (byte)v; f.Tail[at + 1] = (byte)(v >> 8);
            f.Tail[stick] = (byte)(v >> 16); f.Tail[stick + 1] = (byte)(v >> 24);
        }
        return f;
    }

    /// <summary>Emulation thread, once per loop pass: each player's controller rumbles while that player's Rumble Pak motor runs
    /// (off while paused, after another game and in test runs).</summary>
    void UpdateN64Rumble()
    {
        if (_n64Last != null && !ReferenceEquals(_core, _n64Last)) { _n64Last.Dispose(); _n64Last = null; } // another game replaced it
        if (_core is Nintendo64 running) _n64Last = running;
        int want = 0;
        if (!Paused && _core is Nintendo64 n)
            for (int p = 0; p < 4; p++) if (n.RumbleOn(p)) want |= 1 << p;
        if (want == _n64Rumbling) return;
        for (int p = 0; p < 4; p++)
            if (((want ^ _n64Rumbling) >> p & 1) != 0) _input.RumblePlayer(p, (want >> p & 1) != 0);
        _n64Rumbling = want;
    }
}
