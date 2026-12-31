using NesCore;
using NesCore.Systems;

namespace SnesCore;

// The controller ports' devices (fullsnes "SNES Controllers": I/O Ports, Hardware ID Codes, Joypad, Mouse, Multiplayer 5,
// SuperScope, Konami Justifier): what each port holds comes with the frame (SnesInputLayout's plugs). Every device is a serial
// stream on data line 1 (pin 4) and, for the Multiplayer 5, data line 2 (pin 5), loaded when the strobe ($4016 bit 0) is high and
// shifted by each read of $4016 / $4017 (or by the automatic read); a stream reads 1 ("low", pressed / one) for each set bit.
// The light guns latch the PPU's H/V counters through port 2's pin 6 (IOBit, $4201 bit 7) when they see the beam.
public sealed partial class Snes : IDevicePlugCore
{
    /// <summary>Port 1's choices.</summary>
    public const int Port1Pad = 0, Port1Mouse = 1;
    /// <summary>Port 2's choices.</summary>
    public const int Port2Pad = 0, Port2Mouse = 1, Port2Multitap = 2, Port2SuperScope = 3, Port2Justifier = 4, Port2TwoJustifiers = 5;

    /// <summary>The H counter a light gun latches is the picture's x plus this, the V counter its y plus <see cref="GunLatchV"/>
    /// (fullsnes "SNES PPU Timers and Status": Super Scope X = OPHCT-40, Y = OPVCT-1; the Justifier's are "??" there, so the same
    /// is used, unverified).</summary>
    public const int GunLatchH = 40, GunLatchV = 1;

    [NonState] int _plug1, _plug2;
    /// <summary>Players 3-5's pads on the Multiplayer 5 (player 2's is the port's own pad, <see cref="_pad"/>[1]).</summary>
    readonly ushort[] _tapPad = new ushort[3];
    /// <summary>The data lines' streams of ports 1 and 2 (bit 0 is read next).</summary>
    readonly ulong[] _line = new ulong[2];
    /// <summary>The Multiplayer 5's four pads' streams (pads 2-5: line 1 / line 2 with IOBit high, line 1 / line 2 with it low).</summary>
    readonly ulong[] _tapLine = new ulong[4];

    // the mouse of each port: movement not yet reported (counts), the last directions, the sensitivity (0-2)
    readonly int[] _mouseX = new int[2], _mouseY = new int[2];
    readonly bool[] _mouseLeft = new bool[2], _mouseUp = new bool[2];
    readonly byte[] _mouseSpeed = new byte[2];
    [NonState] readonly byte[] _mouseButtons = new byte[2];

    // the light guns (gun 0: the Super Scope or the blue Justifier, gun 1: the pink Justifier): the frame's aim in low-resolution
    // dots and picture lines, and buttons
    [NonState] readonly int[] _gunX = new int[2], _gunY = new int[2];
    [NonState] readonly bool[] _gunOn = new bool[2];
    [NonState] readonly byte[] _gunButtons = new byte[2];
    // the Super Scope: the last report's buttons, the buttons at the last strobe (one-shot Fire and Pause), the turbo switch, and
    // whether the gun latched since the last strobe
    byte _scopeReport;
    bool _scopeFireHeld, _scopePauseHeld, _scopeTurbo, _scopeTurboHeld, _scopeLatched, _scopeOffscreen;
    // the Justifier: which gun is wired to IOBit this frame (it changes each strobe), and the one that was last frame
    int _justifierGun;
    bool _justifierPreviousGun1 = true;

    /// <summary>Applies the frame's plugs, the multitap's pads and the devices (<see cref="SnesInputLayout"/>).</summary>
    void ApplyDevices(in InputFrame frame)
    {
        var layout = SnesInputLayout.Instance;
        _plug1 = layout.Plugs[0].Read(frame);
        _plug2 = layout.Plugs[1].Read(frame);
        for (int i = 0; i < 3; i++) _tapPad[i] = (ushort)((frame[4 + i * 2] | frame[5 + i * 2] << 8) & 0x0FFF);
        for (int p = 0; p < 2; p++)
        {
            bool mouse = p == 0 ? _plug1 == Port1Mouse : _plug2 == Port2Mouse;
            var slot = SnesInputLayout.MouseSlots[p];
            if (!mouse) { _mouseButtons[p] = 0; continue; }
            var (dx, dy) = slot.Motion(frame);
            _mouseX[p] = Math.Clamp(_mouseX[p] + dx, -1024, 1024);
            _mouseY[p] = Math.Clamp(_mouseY[p] + dy, -1024, 1024);
            _mouseButtons[p] = slot.Buttons(frame);
        }
        int lines = FrameHeight >= 448 ? FrameHeight / 2 : Math.Max(1, FrameHeight);
        for (int g = 0; g < 2; g++)
        {
            var slot = SnesInputLayout.GunSlots[g];
            var (x, y, on) = slot.AimIn(frame, 256, lines);
            _gunX[g] = x; _gunY[g] = y; _gunOn[g] = on;
            _gunButtons[g] = slot.Buttons(frame);
        }
    }

    /// <summary>The strobe went high (or the automatic read starts): every device loads its stream.</summary>
    void StrobeDevices()
    {
        _line[0] = _plug1 == Port1Mouse ? MouseStream(0) : PadStream(_pad[0]);
        switch (_plug2)
        {
            case Port2Mouse: _line[1] = MouseStream(1); break;
            case Port2SuperScope: _line[1] = ScopeStream(); break;
            case Port2Justifier or Port2TwoJustifiers: _line[1] = JustifierStream(); break;
            case Port2Multitap:
                _tapLine[0] = PadStream(_pad[1]);
                for (int i = 0; i < 3; i++) _tapLine[i + 1] = PadStream(_tapPad[i]);
                break;
            default: _line[1] = PadStream(_pad[1]); break;
        }
    }

    /// <summary>A pad: 12 buttons, four 0 bits (its ID), then ones.</summary>
    static ulong PadStream(ushort pad) => pad & 0x0FFFUL | 0xFFFF_FFFF_FFFF_0000UL;

    /// <summary>The mouse (fullsnes "Mouse Bits"): 8 zeros, Right, Left, the sensitivity (bit 1, bit 0), the ID 0001, then the
    /// vertical and horizontal motion (a direction bit, 1 = up / left, and 7 bits, MSB first), then ones. The motion it reports is
    /// taken off what it counted.</summary>
    ulong MouseStream(int p)
    {
        ulong s = 0;
        byte b = _mouseButtons[p];
        if ((b & InputDeviceSlot.MouseRight) != 0) s |= 1UL << 8;
        if ((b & InputDeviceSlot.MouseLeft) != 0) s |= 1UL << 9;
        int speed = _mouseSpeed[p];
        if ((speed & 2) != 0) s |= 1UL << 10;
        if ((speed & 1) != 0) s |= 1UL << 11;
        s |= 1UL << 15;
        int mx = Take(ref _mouseX[p], ref _mouseLeft[p]), my = Take(ref _mouseY[p], ref _mouseUp[p]);
        if (_mouseUp[p]) s |= 1UL << 16;
        s |= (ulong)Msb7(Scale(my, speed)) << 17;
        if (_mouseLeft[p]) s |= 1UL << 24;
        s |= (ulong)Msb7(Scale(mx, speed)) << 25;
        return s | 0xFFFF_FFFF_0000_0000UL;
    }

    /// <summary>Up to 127 counts of a motion (its direction kept in <paramref name="negative"/> while it stays still).</summary>
    static int Take(ref int count, ref bool negative)
    {
        int m = Math.Min(Math.Abs(count), 127);
        if (m != 0) negative = count < 0;
        count -= negative ? -m : m;
        return m;
    }

    /// <summary>The sensitivity (fullsnes "Mouse Sensitivity": 0 slow, linear 1:1; 1 normal and 2 fast, "exponential" up to under
    /// 6:1 and 6:1). The levels' thresholds are not documented: here the factor is the motion itself, capped at 3 (normal) or 6
    /// (fast) (unverified).</summary>
    static int Scale(int m, int speed) => speed switch
    {
        1 => Math.Min(127, m * Math.Min(m, 3)),
        2 => Math.Min(127, m * Math.Min(m, 6)),
        _ => m,
    };

    /// <summary>A 7-bit value in the order the stream sends it (bit 6 first).</summary>
    static int Msb7(int v)
    {
        int r = 0;
        for (int i = 0; i < 7; i++) if ((v >> (6 - i) & 1) != 0) r |= 1 << i;
        return r;
    }

    /// <summary>The Super Scope (fullsnes "Super Scope Bits"): Fire, Cursor, Turbo, Pause, two 0s, Offscreen, Noise, then ones (its
    /// ID). Fire and Pause are set for one strobe per press (Fire as long as it is held with the turbo switch on); the turbo bit
    /// follows the switch only when Fire is set; Offscreen, when Fire or Cursor is set, says the gun did not latch since the last
    /// strobe.</summary>
    ulong ScopeStream()
    {
        byte b = _gunButtons[0];
        bool fire = (b & InputDeviceSlot.GunTrigger) != 0, cursor = (b & InputDeviceSlot.GunA) != 0;
        bool turboButton = (b & InputDeviceSlot.GunB) != 0, pause = (b & InputDeviceSlot.GunStart) != 0;
        if (turboButton && !_scopeTurboHeld) _scopeTurbo = !_scopeTurbo; // the power switch's Turbo position, toggled by the gun's B
        _scopeTurboHeld = turboButton;
        bool fireBit = fire && (_scopeTurbo || !_scopeFireHeld);
        bool pauseBit = pause && !_scopePauseHeld && !fire && !cursor;
        _scopeFireHeld = fire; _scopePauseHeld = pause;
        if (fireBit || cursor) _scopeOffscreen = !_scopeLatched;
        _scopeLatched = false;
        int r = (fireBit ? 1 : 0) | (cursor ? 2 : 0) | (pauseBit ? 8 : 0) | (_scopeOffscreen && (fireBit || cursor) ? 0x40 : 0);
        if (fireBit) r |= _scopeTurbo ? 4 : 0;
        else r |= _scopeReport & 4; // the turbo bit changes only with Fire
        _scopeReport = (byte)r;
        return (ulong)r | 0xFFFF_FFFF_FFFF_FF00UL;
    }

    /// <summary>The Justifier (fullsnes "Justifier Bits"): 12 zeros, the ID 1110, the extra ID 55h (MSB first), the triggers and
    /// Starts of guns 1 and 2, which gun latched last frame (1 = gun 1), three zeros, then ones. The gun on IOBit changes each strobe.</summary>
    ulong JustifierStream()
    {
        ulong s = 0b0111UL << 12; // 1110 read MSB first: bits 12-14 one, 15 zero
        for (int i = 0; i < 8; i++) if ((0x55 >> (7 - i) & 1) != 0) s |= 1UL << (16 + i);
        byte g1 = _gunButtons[0], g2 = _plug2 == Port2TwoJustifiers ? _gunButtons[1] : (byte)0;
        if ((g1 & InputDeviceSlot.GunTrigger) != 0) s |= 1UL << 24;
        if ((g2 & InputDeviceSlot.GunTrigger) != 0) s |= 1UL << 25;
        if ((g1 & InputDeviceSlot.GunStart) != 0) s |= 1UL << 26;
        if ((g2 & InputDeviceSlot.GunStart) != 0) s |= 1UL << 27;
        if (_justifierPreviousGun1) s |= 1UL << 28;
        _justifierPreviousGun1 = _justifierGun == 0;
        _justifierGun ^= 1; // "toggles even when Gun2 is not connected"
        return s | 0xFFFF_FFFF_0000_0000UL;
    }

    /// <summary>Data line 1 and 2 of a port as $4016 / $4017 read them (bit 0 / bit 1), shifting the stream unless the strobe is high.</summary>
    int ReadPort(int p)
    {
        if (p == 1 && _plug2 == Port2Multitap)
        {
            // IOBit (WRIO bit 7) high: pads 2 / 3, low: pads 4 / 5; with the strobe high line 2 reads 1 (fullsnes "Detecting the MP5")
            int a = (Wrio & 0x80) != 0 ? 0 : 2;
            if (_joyLatch) return (int)(_tapLine[a] & 1) | 2;
            int v = (int)(_tapLine[a] & 1) | (int)(_tapLine[a + 1] & 1) << 1;
            _tapLine[a] = _tapLine[a] >> 1 | 1UL << 63;
            _tapLine[a + 1] = _tapLine[a + 1] >> 1 | 1UL << 63;
            return v;
        }
        if (_joyLatch)
        {
            // a clock with the strobe high: the mouse steps its sensitivity (fullsnes "Mouse Sensitivity"); the stream stays at its first bit
            if (p == 0 ? _plug1 == Port1Mouse : _plug2 == Port2Mouse) _mouseSpeed[p] = (byte)((_mouseSpeed[p] + 1) % 3);
            return (int)(_line[p] & 1);
        }
        int bit = (int)(_line[p] & 1);
        _line[p] = _line[p] >> 1 | 1UL << 63;
        return bit;
    }

    /// <summary>The automatic read: a strobe, then 16 bits of each port's two lines into JOY1-JOY4 (the first bit in bit 15).</summary>
    void AutoReadPorts()
    {
        bool latch = _joyLatch;
        StrobeDevices();
        _joyLatch = false;
        for (int i = 0; i < 4; i++) _joy[i] = 0;
        for (int bit = 0; bit < 16; bit++)
            for (int p = 0; p < 2; p++)
            {
                int v = ReadPort(p);
                if ((v & 1) != 0) _joy[p] |= (ushort)(0x8000 >> bit);
                if ((v & 2) != 0) _joy[p + 2] |= (ushort)(0x8000 >> bit);
            }
        _joyLatch = latch;
    }

    /// <summary>Line <paramref name="v"/> (picture row <paramref name="row"/>) was drawn: a light gun aimed at it that sees a bright
    /// spot pulls IOBit low there, which latches the H/V counters while WRIO bit 7 is set (fullsnes "SuperScope": "When Fire or
    /// Cursor is set, IOBit is set to 0 when the gun sees the TV's electron gun"; the Justifier latches whenever it sees it).</summary>
    void GunLine(int v, int row)
    {
        int gun;
        if (_plug2 == Port2SuperScope)
        {
            if ((_scopeReport & 3) == 0) return;
            gun = 0;
        }
        else if (_plug2 is Port2Justifier or Port2TwoJustifiers)
        {
            gun = _justifierGun;
            if (gun == 1 && _plug2 != Port2TwoJustifiers) return;
        }
        else return;
        if (!_gunOn[gun] || v != _gunY[gun] + GunLatchV || (Wrio & 0x80) == 0) return;
        if (!SeesLight(row, _gunX[gun])) return;
        Ppu.LatchCounters();
        Ppu.LatchedH = (ushort)(_gunX[gun] + GunLatchH);
        Ppu.LatchedV = (ushort)v;
        if (gun == 0) _scopeLatched = true;
    }

    /// <summary>The gun's sensor sees light around dot <paramref name="x"/> of a row: a pixel within 2 dots that is bright in green or
    /// blue (fullsnes: "the color red is not detected. For best results, use colors with the blue component over 75% and/or the
    /// green component over 50%").</summary>
    bool SeesLight(int row, int x)
    {
        var px = Ppu.Output;
        bool hires = Ppu.RowHires[row];
        for (int dx = -2; dx <= 2; dx++)
        {
            int c = Math.Clamp(x + dx, 0, 255);
            uint p = px[row * 512 + (hires ? c * 2 : c)];
            if ((p >> 8 & 0xFF) >= 0x80 || (p & 0xFF) >= 0xC0) return true;
        }
        return false;
    }

    /// <summary>The devices public lists tie games to (fullsnes "Detecting Controller Support of ROM-Images"): the Super Scope by its
    /// games' titles, the Justifiers for Lethal Enforcers, the mouse for Mario Paint (it takes it only in port 1; fullsnes warns
    /// that plugging a mouse in for every mouse game is a bad idea), the Multiplayer 5 for games with "START OF MULTI5 BIOS".</summary>
    public IReadOnlyList<int>? SuggestedPlugs()
    {
        if (Cart == null) return null;
        string t = Cart.Title.Trim().ToUpperInvariant();
        if (Array.IndexOf(ScopeTitles, t) >= 0) return [-1, Port2SuperScope];
        if (t.StartsWith("LETHAL ENFORCERS", StringComparison.Ordinal)) return [-1, Port2TwoJustifiers];
        if (t.Replace(" ", "", StringComparison.Ordinal).StartsWith("MARIOPAINT", StringComparison.Ordinal)) return [Port1Mouse, -1]; // "MARIOPAINT" in the header
        if (Contains(Cart.Rom, "START OF MULTI5 BIOS"u8)) return [-1, Port2Multitap];
        return null;
    }

    static readonly string[] ScopeTitles = ["BATTLE CLASH", "METAL COMBAT", "T2 ARCADE", "BAZOOKA BLITZKRIEG", "OPERATION THUNDERBOLT", "TINSTAR",
        "HUNT FOR RED OCTOBER", "SPACE BAZOOKA", "X ZONE", "SUPER SCOPE 6", "YOSHI'S SAFARI"];

    static bool Contains(byte[] rom, ReadOnlySpan<byte> s) => rom.AsSpan().IndexOf(s) >= 0;
}
