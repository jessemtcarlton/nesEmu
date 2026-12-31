using NesCore.Systems;

namespace Ps1Core;

// What the controller ports hold besides the port's own pad (the frame's plugs, Ps1InputLayout): the Sony mouse (ID 5A12h),
// Namco's GunCon (5A63h, the position from the video timing), Konami's Justifier / Hyperblaster (5A31h, IRQ10 on the lines its
// sensor sees, the position read by the game from the timers) and the SCPH-1070 multitap (5A80h; method 1, the long response
// of all four sockets after a request in the third byte, and method 2, address 0nh for socket n). Sources: psx-spx "Controllers
// - Mouse", "Controllers - Lightguns - Namco (GunCon)", "Controllers - Lightguns - Konami Justifier/Hyperblaster (IRQ10)",
// "Controller and Memory Card Multitap Adaptor" (docs/cleanroom/PS1CORE.md); Namco's neGcon (5A23h: the pad's Start, d-pad, R, B,
// A, then the twist and the I, II and L depths) and the analog joystick (5A53h: the analog pad's sticks with its buttons
// rearranged), psx-spx "Controllers - Analog/Rumble/neGcon".
public sealed partial class Sio
{
    /// <summary>A port's choices.</summary>
    public const int PlugPad = 0, PlugMouse = 1, PlugGunCon = 2, PlugJustifier = 3, PlugMultitap = 4, PlugNeGcon = 5, PlugJoystick = 6;

    /// <summary>IRQ10, the controller ports' light gun input.</summary>
    public const int IrqLightgun = 10;

    /// <summary>What each port holds (<see cref="PlugPad"/> ...): from the frame.</summary>
    [NonState] public readonly int[] Plug = new int[2];
    /// <summary>The eight players' pads in the wire's bits (players 1 and 2 are also <see cref="Buttons"/> when the ports hold pads).</summary>
    public readonly ushort[] PlayerButtons = new ushort[8];
    // the mice: movement not yet reported, buttons
    readonly int[] _mouseDx = new int[2], _mouseDy = new int[2];
    [NonState] readonly byte[] _mouseButtons = new byte[2];
    // the guns of ports 1 and 2: aim (fractions of the picture, -1 off it) and buttons
    [NonState] readonly int[] _gunX = new int[2], _gunY = new int[2];
    [NonState] readonly byte[] _gunButtons = new byte[2];
    /// <summary>The neGcons' twist and I, II, L depths per port (four bytes each).</summary>
    [NonState] readonly byte[] _negcon = new byte[8];
    /// <summary>The Justifier's IRQ10 enable (the fourth byte's 10h bit) per port.</summary>
    readonly bool[] _irq10 = new bool[2];
    /// <summary>The multitap of each port: the last access asked for the long response, and the last access was long.</summary>
    readonly bool[] _tapRequest = new bool[2], _tapLong = new bool[2];
    /// <summary>The access in progress: 0 the port's device, 1 the multitap's long response, 2 its garbage reply, 3-6 a socket's
    /// short reply (method 2, socket A-D).</summary>
    int _tapMode;
    /// <summary>The CPU cycle the current video line started at, the lines left that a Justifier's sensor still sees.</summary>
    long _lineStart;
    int _gunLines = -1;

    /// <summary>Lines of a Justifier's spot (IRQ10 repeats over "the next some scanlines": psx-spx does not say how many; unverified).</summary>
    const int GunSpotLines = 8;

    /// <summary>Applies the frame's plugs and devices; <paramref name="players"/> are the eight players' pads in the wire's bits.</summary>
    public void ApplyDevices(in InputFrame frame, ReadOnlySpan<ushort> players)
    {
        var layout = Ps1InputLayout.Instance;
        for (int p = 0; p < 2; p++) Plug[p] = layout.Plugs[p].Read(frame);
        players.CopyTo(PlayerButtons);
        for (int p = 0; p < 2; p++)
        {
            if (Plug[p] == PlugMouse)
            {
                var (dx, dy) = Ps1InputLayout.MouseSlots[p].Motion(frame);
                _mouseDx[p] = Math.Clamp(_mouseDx[p] + dx, -1024, 1024);
                _mouseDy[p] = Math.Clamp(_mouseDy[p] + dy, -1024, 1024);
                _mouseButtons[p] = Ps1InputLayout.MouseSlots[p].Buttons(frame);
            }
            else _mouseButtons[p] = 0;
            var gun = Ps1InputLayout.GunSlots[p];
            var (x, y, on) = gun.Aim(frame);
            _gunX[p] = on ? x : -1; _gunY[p] = on ? y : -1;
            _gunButtons[p] = gun.Buttons(frame);
            if (Plug[p] == PlugNeGcon)
            {
                // the depths from the frame; a zero depth with the pad's Cross / Square / L1 held reads fully in
                ushort w = players[PlayerOf(p, 0)];
                int b = Ps1InputLayout.NeGconButtonsByte(p);
                _negcon[p * 4] = (byte)Ps1InputLayout.TwistSlots[p].Value(frame);
                _negcon[p * 4 + 1] = Depth(frame[b], w, 14);
                _negcon[p * 4 + 2] = Depth(frame[b + 1], w, 15);
                _negcon[p * 4 + 3] = Depth(frame[b + 2], w, 10);
            }
        }
    }

    static byte Depth(byte given, ushort wire, int bit) => given != 0 ? given : (wire >> bit & 1) != 0 ? (byte)0xFF : (byte)0;

    /// <summary>The player on port <paramref name="port"/>'s socket <paramref name="socket"/>: a multitap in port 1 takes players
    /// 1-4, port 2's device or multitap the next ones.</summary>
    public int PlayerOf(int port, int socket) => PlayerOf(Plug[0], Plug[1], port, socket);

    /// <summary>The player on a socket with port 1 holding <paramref name="plug1"/> and port 2 <paramref name="plug2"/>.</summary>
    public static int PlayerOf(int plug1, int plug2, int port, int socket)
    {
        if (port == 0) return plug1 == PlugMultitap ? socket : 0;
        int first = plug1 == PlugMultitap ? 4 : 1;
        return first + (plug2 == PlugMultitap ? socket : 0);
    }

    /// <summary>Player <paramref name="player"/> has a pad with these plugs: a port's own pad (a neGcon or the joystick takes the
    /// pad's buttons too), or a multitap's socket.</summary>
    public static bool PlayerHasPad(int plug1, int plug2, int player)
    {
        for (int port = 0; port < 2; port++)
        {
            int plug = port == 0 ? plug1 : plug2;
            if (plug == PlugMultitap) { for (int s = 0; s < 4; s++) if (PlayerOf(plug1, plug2, port, s) == player) return true; }
            else if (plug is PlugPad or PlugNeGcon or PlugJoystick && PlayerOf(plug1, plug2, port, 0) == player) return true;
        }
        return false;
    }

    /// <summary>The first byte of an access to a port whose device is not a plain pad: routes it (true) or leaves it to the pad and
    /// card code (false).</summary>
    bool RouteDevice(int port, byte tx)
    {
        int plug = Plug[port];
        if (plug == PlugPad) return false;
        if (plug == PlugMultitap)
        {
            if (tx is >= 0x81 and <= 0x84) { Device = tx == 0x81 && CardInserted[port] ? 2 : 3; return true; } // only socket A has a card
            if (tx is < 0x01 or > 0x04) return false;
            if (tx == 0x01)
            {
                bool longReply = _tapRequest[port] && !_tapLong[port], garbage = _tapRequest[port] && _tapLong[port];
                _tapMode = longReply ? 1 : garbage ? 2 : 3;
                _tapLong[port] = longReply;
            }
            else _tapMode = 3 + tx - 1;
            _tapRequest[port] = false;
            Device = 4;
            PadReads++;
            return true;
        }
        if (tx != 0x01) return false;
        Device = 4;
        PadReads++;
        return true;
    }

    /// <summary>A byte of an access to a mouse, gun or multitap.</summary>
    byte DeviceByte(int port, byte tx, out bool ack)
    {
        int step = Step++;
        switch (Plug[port])
        {
            case PlugMouse: return MouseByte(port, step, out ack);
            case PlugGunCon: return GunConByte(port, step, out ack);
            case PlugJustifier: return JustifierByte(port, step, tx, out ack);
            case PlugNeGcon: return NeGconByte(port, step, out ack);
            case PlugJoystick: return JoystickByte(port, step, out ack);
            default: return MultitapByte(port, step, tx, out ack);
        }
    }

    byte MouseByte(int p, int step, out bool ack)
    {
        ack = step < 6;
        byte b = _mouseButtons[p];
        switch (step)
        {
            case 1: return 0x12;
            case 2: return 0x5A;
            case 3: return 0xFF;
            case 4: return (byte)(0xF0 | ((b & InputDeviceSlot.MouseLeft) != 0 ? 0 : 8) | ((b & InputDeviceSlot.MouseRight) != 0 ? 0 : 4));
            case 5:
            {
                int dx = Math.Clamp(_mouseDx[p], -128, 127);
                _mouseDx[p] -= dx;
                return (byte)(sbyte)dx;
            }
            default:
            {
                int dy = Math.Clamp(_mouseDy[p], -128, 127);
                _mouseDy[p] -= dy;
                return (byte)(sbyte)dy;
            }
        }
    }

    /// <summary>The neGcon: ID 5A23h, the switches (only Start, the d-pad, R (R1's bit), B (Triangle's) and A (Circle's) wired; the
    /// rest read 1), the twist, I, II, L.</summary>
    byte NeGconByte(int p, int step, out bool ack)
    {
        ack = step < 8;
        const ushort Wired = 0x0008 | 0x00F0 | 0x0800 | 0x1000 | 0x2000;
        ushort keys = (ushort)(~(Buttons[p] & Wired));
        return step switch
        {
            1 => 0x23,
            2 => 0x5A,
            3 => (byte)keys,
            4 => (byte)(keys >> 8),
            _ => _negcon[p * 4 + Math.Min(step - 5, 3)],
        };
    }

    /// <summary>The wire bits of an analog joystick (5A53h) from a pad's: L1 on bit 9, Square on 10, Triangle on 11, R1 on 12, R2 on
    /// 15; Select, Start, the d-pad, L2, Circle and Cross where the pad has them; no stick buttons (bits 1 and 2 read 1).</summary>
    public static ushort JoystickBits(ushort pad)
    {
        int w = pad & (0x0001 | 0x0008 | 0x00F0 | 0x0100 | 0x2000 | 0x4000);
        if ((pad & 1 << 10) != 0) w |= 1 << 9;   // L1
        if ((pad & 1 << 15) != 0) w |= 1 << 10;  // Square
        if ((pad & 1 << 12) != 0) w |= 1 << 11;  // Triangle
        if ((pad & 1 << 11) != 0) w |= 1 << 12;  // R1
        if ((pad & 1 << 9) != 0) w |= 1 << 15;   // R2
        return (ushort)w;
    }

    /// <summary>The analog joystick: ID 5A53h, the rearranged switches, then the right stick X, Y and the left stick X, Y.</summary>
    byte JoystickByte(int p, int step, out bool ack)
    {
        ack = step < 8;
        ushort keys = (ushort)~JoystickBits(Buttons[p]);
        return step switch
        {
            1 => 0x53,
            2 => 0x5A,
            3 => (byte)keys,
            4 => (byte)(keys >> 8),
            _ => Sticks[p * 4 + Math.Min(step - 5, 3)],
        };
    }

    byte GunConByte(int p, int step, out bool ack)
    {
        ack = step < 8;
        byte b = _gunButtons[p];
        if (step == 1) return 0x63;
        if (step == 2) return 0x5A;
        if (step == 3) return (byte)((b & (InputDeviceSlot.GunA | InputDeviceSlot.GunStart)) != 0 ? 0xF7 : 0xFF);
        if (step == 4) return (byte)(0xFF & ~((b & InputDeviceSlot.GunTrigger) != 0 ? 0x20 : 0) & ~((b & InputDeviceSlot.GunB) != 0 ? 0x40 : 0));
        var (x, y) = GunConPosition(p);
        return step switch { 5 => (byte)x, 6 => (byte)(x >> 8), 7 => (byte)y, _ => (byte)(y >> 8) };
    }

    /// <summary>The GunCon's coordinates: 8 MHz clocks since HSYNC and lines since VSYNC of the aimed point of the display range
    /// (GP1(06h), GP1(07h)), or 0001h / 000Ah ("no light") off the picture or on a dark spot.</summary>
    public (int X, int Y) GunConPosition(int p)
    {
        if (_gunX[p] < 0 || !SeesLight(p)) return (1, 0x0A);
        var g = _m.Gpu;
        long video = g.HRange1 + (long)(g.HRange2 - g.HRange1) * _gunX[p] / 65536;
        int line = g.VRange1 + (int)((long)(g.VRange2 - g.VRange1) * _gunY[p] / 65536);
        long clock = g.ConsolePal ? 53203425 : 53693175;
        return ((int)(video * 8000000 / clock), line);
    }

    byte JustifierByte(int p, int step, byte tx, out bool ack)
    {
        ack = step < 4;
        byte b = _gunButtons[p];
        switch (step)
        {
            case 1: return 0x31;
            case 2: return 0x5A;
            case 3:
                _irq10[p] = (tx & 0x10) != 0;
                return (byte)((b & InputDeviceSlot.GunStart) != 0 ? 0xF7 : 0xFF);
            default:
                return (byte)(0xFF & ~((b & InputDeviceSlot.GunB) != 0 ? 0x40 : 0) & ~((b & InputDeviceSlot.GunTrigger) != 0 ? 0x80 : 0));
        }
    }

    byte MultitapByte(int p, int step, byte tx, out bool ack)
    {
        if (step == 2 && _tapMode != 2) _tapRequest[p] = tx == 0x01; // the third byte asks for the long reply next time
        if (_tapMode == 2)
        {
            // garbage: HiZ, 80h, 5Ah, the LSB of socket A's ID, and the transfer ends
            ack = step < 3;
            return step switch { 1 => 0x80, 2 => 0x5A, _ => 0x41 };
        }
        if (_tapMode >= 3)
        {
            // one socket's digital pad
            ack = step < 4;
            ushort keys = (ushort)~PlayerButtons[PlayerOf(p, _tapMode - 3)];
            keys |= 0x06;
            return step switch { 1 => 0x41, 2 => 0x5A, 3 => (byte)keys, _ => (byte)(keys >> 8) };
        }
        // the long response: 80h 5Ah, then 8 bytes for each socket (ID, 5Ah, buttons, FFh padding)
        ack = step < 2 + 32;
        if (step == 1) return 0x80;
        if (step == 2) return 0x5A;
        int i = step - 3, socket = i / 8, k = i % 8;
        ushort pad = (ushort)(~PlayerButtons[PlayerOf(p, socket)] | 0x06);
        return k switch { 0 => 0x41, 1 => 0x5A, 2 => (byte)pad, 3 => (byte)(pad >> 8), _ => 0xFF };
    }

    /// <summary>A video line started (the GPU's line event): a Justifier with IRQ10 on whose sensor sees this line raises IRQ10
    /// at the aimed dot, on its line and the next ones of its spot.</summary>
    internal void LineStarted()
    {
        _lineStart = _m.Cycles;
        var g = _m.Gpu;
        if (g.Line == 0) _gunLines = -1;
        for (int p = 0; p < 2; p++)
        {
            if (Plug[p] != PlugJustifier || !_irq10[p] || _gunX[p] < 0) continue;
            int line = g.VRange1 + (int)((long)(g.VRange2 - g.VRange1) * _gunY[p] / 65536);
            if (g.Line == line && SeesLight(p)) _gunLines = GunSpotLines;
            if (_gunLines <= 0) continue;
            _gunLines--;
            long video = g.HRange1 + (long)(g.HRange2 - g.HRange1) * _gunX[p] / 65536;
            long cpu = video * Psx.CpuClock / (g.ConsolePal ? 53203425 : 53693175);
            _m.Schedule(Psx.EvGun, _lineStart + cpu);
            return;
        }
    }

    /// <summary>The scheduled IRQ10 of a Justifier.</summary>
    internal void GunEvent() => _m.Irq(IrqLightgun);

    /// <summary>The gun's sensor sees light: the display's VRAM pixel at the aimed point (15-bit colour) is bright (psx-spx
    /// "Minimum Brightness": gray 666666h, blue 770000h, green 007700h; here any channel at 70h or more, unverified). The
    /// 24-bit display is taken as lit.</summary>
    bool SeesLight(int p)
    {
        var g = _m.Gpu;
        if ((g.DisplayMode & 0x10) != 0) return true;
        int w = (g.DisplayMode & 0x40) != 0 ? 368 : (g.DisplayMode & 3) switch { 0 => 256, 1 => 320, 2 => 512, _ => 640 };
        int lines = Math.Clamp(g.VRange2 - g.VRange1, 1, 288) * ((g.DisplayMode & 0x24) == 0x24 ? 2 : 1);
        int x = (int)((long)_gunX[p] * w / 65536), y = (int)((long)_gunY[p] * lines / 65536);
        ushort px = g.Vram[((g.DisplayY + y) & 511) * Gpu.VramWidth + ((g.DisplayX + x) & 1023)];
        int r = (px & 0x1F) << 3, gg = (px >> 5 & 0x1F) << 3, b = (px >> 10 & 0x1F) << 3;
        return r >= 0x70 || gg >= 0x70 || b >= 0x70;
    }
}
