using N64Core;
using NesCore;

namespace NesAndroid;

// The Nintendo 64 (N64Core): its cartridges, Settings > Nintendo 64 (the save type, the Expansion Pak, the controllers and the pak
// in each, used at the next start of a game), its pads and sticks in the frame and player 1's Rumble Pak on the phone's vibrator.
public sealed partial class EmulatorHost
{
    public volatile N64SaveType N64SaveTypeSetting = N64SaveType.Auto;
    public volatile bool N64ExpansionPakSetting = true;
    public volatile int N64ControllersSetting = 4;
    public readonly N64Pak[] N64PaksSetting = [N64Pak.ControllerPak, N64Pak.None, N64Pak.None, N64Pak.None];
    /// <summary>The last Nintendo 64 that ran: its RDP threads end once another game replaces it (emulation thread).</summary>
    Nintendo64? _n64Last;
    bool _n64Rumbling;

    /// <summary>A Nintendo 64 game is running.</summary>
    public bool N64Active => _core is Nintendo64;

    /// <summary>A console for a Nintendo 64 game with the settings (a console per game: a file that fails to load leaves the
    /// running one untouched).</summary>
    Nintendo64 NewN64()
    {
        var n = new Nintendo64
        {
            SaveOverride = N64SaveTypeSetting, ExpansionPak = N64ExpansionPakSetting, Controllers = Math.Clamp(N64ControllersSetting, 1, 4),
        };
        for (int p = 0; p < 4; p++) n.Paks[p] = N64PaksSetting[p];
        return n;
    }

    /// <summary>A pad's stick from the router's packed sticks (left X, Y: signed, Y down) or, when its stick bits are held (the touch
    /// d-pad: <see cref="StickBits"/>), pushed all the way; as the N64 frame has it (X, then Y up-positive).</summary>
    static int N64Stick(int bits, int sticks)
    {
        int x = (sbyte)(sticks & 0xFF), y = -(sbyte)((sticks >> 8) & 0xFF);
        if ((bits & StickBits) != 0)
        {
            x = (bits & StickRight) != 0 ? 127 : (bits & StickLeft) != 0 ? -127 : 0;
            y = (bits & StickUp) != 0 ? 127 : (bits & StickDown) != 0 ? -127 : 0;
        }
        return (Math.Clamp(x, -128, 127) & 0xFF) | (Math.Clamp(y, -128, 127) & 0xFF) << 8;
    }

    /// <summary>The touch d-pad's stick directions above the pad's 14 bits (TouchControlsView.ConsoleBits).</summary>
    public const int StickUp = 1 << 14, StickDown = 1 << 15, StickLeft = 1 << 16, StickRight = 1 << 17, StickBits = 0xF << 14;

    /// <summary>The sampler for the Nintendo 64 (InputSampler.WidePads: pads 1-2 in bytes 0-3, their sticks in 4-7).</summary>
    void FillN64(InputSampler s)
    {
        s.WidePads = true;
        int p1 = _input.Combined, p2 = _input.Pad2;
        s.Pad1 = p1 & 0x3FFF; s.Pad2 = p2 & 0x3FFF;
        s.Pad3 = N64Stick(p1, _input.Sticks1); s.Pad4 = N64Stick(p2, _input.Sticks2);
    }

    /// <summary>The Nintendo 64's frame: pads 1-2 and their sticks, the reset / power flags, pads 3-4 (buttons, their stick from
    /// the stick bits) in bytes 12-19.</summary>
    PortInput N64Frame(in PortInput q)
    {
        var f = new PortInput { Pad1 = q.Pad1, Pad2 = q.Pad2, Pad3 = q.Pad3, Pad4 = q.Pad4, Turbo = q.Turbo, TurboPeriod = q.TurboPeriod, ZapperX = q.ZapperX, ZapperY = q.ZapperY,
            Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)) };
        for (int i = 0; i < 2; i++)
        {
            int v = i == 0 ? _input.Pad3 : _input.Pad4, stick = N64Stick(v, 0);
            int at = 12 + 2 * i - PortInput.Size, st = N64InputLayout.StickByte34 + 2 * i - PortInput.Size;
            f.Tail[at] = (byte)v; f.Tail[at + 1] = (byte)((v >> 8) & 0x3F);
            f.Tail[st] = (byte)stick; f.Tail[st + 1] = (byte)(stick >> 8);
        }
        return f;
    }

    /// <summary>Each loop turn: player 1's Rumble Pak motor on the phone's vibrator (off when paused or in the menu), and the RDP
    /// threads of a Nintendo 64 another game replaced end.</summary>
    void UpdateN64(bool running)
    {
        if (_n64Last != null && !ReferenceEquals(_core, _n64Last)) { _n64Last.Dispose(); _n64Last = null; }
        if (_core is Nintendo64 n) _n64Last = n;
        bool want = running && _core is Nintendo64 r && r.RumbleOn(0);
        if (want == _n64Rumbling) return;
        _n64Rumbling = want;
        Motion?.Vibrate(want);
    }
}
