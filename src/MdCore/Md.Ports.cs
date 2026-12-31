using NesCore;
using NesCore.Systems;

namespace MdCore;

// What the controller ports hold besides a pad (the frame's plugs, MdInputLayout). Sources: plutiedev.com "Mouse", "Sega
// multitap", "EA multitap", "Peripheral ID"; Eke-Eke's "Sega Genesis Lightguns" notes (the Menacer and the Justifier); Sega's
// Genesis software manual for the HL input, the level-2 interrupt and the HV counter latch (docs/cleanroom/MDCORE.md).
//
// The Mega Mouse and the Team Player answer a three-line handshake: with TH and TR outputs, TH low starts a packet, each change
// of TR asks for the next nibble, and TL follows TR when the nibble is ready. The EA 4-Way Play takes both ports: port 2's
// output bits 6-4 pick which pad port 1 reads. The Menacer and the Justifier pull TH low when their sensor sees the beam, which
// with the port's HL bit raises the VDP's external interrupt and latches the HV counter.
public sealed partial class Md : IDevicePlugCore
{
    /// <summary>Port 1's choices.</summary>
    public const int Port1Pad = 0, Port1Mouse = 1, Port1TeamPlayer = 2, Port1EaFourWay = 3;
    /// <summary>Port 2's choices.</summary>
    public const int Port2Pad = 0, Port2Mouse = 1, Port2TeamPlayer = 2, Port2Menacer = 3, Port2Justifier = 4, Port2TwoJustifiers = 5;

    [NonState] int _plug1, _plug2;
    /// <summary>Players 3-8's pads (players 1 and 2 are <see cref="_pad"/>).</summary>
    readonly ushort[] _morePads = new ushort[6];
    /// <summary>Each port's handshake: the packet being sent and the nibble TR has asked for.</summary>
    readonly ulong[] _packet = new ulong[2];
    readonly int[] _packetLength = new int[2], _nibble = new int[2];
    // each port's mouse: movement not yet reported, and the buttons
    readonly int[] _mouseDx = new int[2], _mouseDy = new int[2];
    /// <summary>The motion the packet being read carries, taken from the counters once it has been read.</summary>
    readonly int[] _sentDx = new int[2], _sentDy = new int[2];
    [NonState] readonly byte[] _mouseButtons = new byte[2];
    // the light guns (gun 0: the Menacer or the blue Justifier, gun 1: the pink one): aim in picture pixels, buttons
    [NonState] readonly int[] _gunX = new int[2], _gunY = new int[2];
    [NonState] readonly bool[] _gunOn = new bool[2];
    [NonState] readonly byte[] _gunButtons = new byte[2];
    /// <summary>The gun pulled port 2's TH low this frame (the Menacer holds it until its counter reset).</summary>
    bool _gunTh;

    /// <summary>The frame's plugs, the extra pads and the devices.</summary>
    void ApplyDevices(in InputFrame frame)
    {
        var layout = MdInputLayout.Instance;
        _plug1 = layout.Plugs[0].Read(frame);
        _plug2 = _plug1 == Port1EaFourWay ? Port2Pad : layout.Plugs[1].Read(frame);
        for (int i = 0; i < 6; i++) _morePads[i] = (ushort)(layout.GetButtons(frame, 2 + i) & 0xFFF);
        for (int p = 0; p < 2; p++)
        {
            bool mouse = p == 0 ? _plug1 == Port1Mouse : _plug2 == Port2Mouse;
            if (!mouse) { _mouseButtons[p] = 0; continue; }
            var (dx, dy) = MdInputLayout.MouseSlots[p].Motion(frame);
            _mouseDx[p] = Math.Clamp(_mouseDx[p] + dx, -255, 255);
            _mouseDy[p] = Math.Clamp(_mouseDy[p] + dy, -255, 255);
            _mouseButtons[p] = MdInputLayout.MouseSlots[p].Buttons(frame);
        }
        for (int g = 0; g < 2; g++)
        {
            var (x, y, on) = MdInputLayout.GunSlots[g].AimIn(frame, FrameWidth, Vdp.PictureLines);
            _gunX[g] = x; _gunY[g] = y; _gunOn[g] = on;
            _gunButtons[g] = MdInputLayout.GunSlots[g].Buttons(frame);
        }
    }

    /// <summary>Player <paramref name="player"/>'s pad (0-7).</summary>
    ushort PadOf(int player) => player < 2 ? _pad[player] : player < 8 ? _morePads[player - 2] : (ushort)0;

    /// <summary>The player whose pad is on port <paramref name="p"/>'s multitap socket <paramref name="socket"/> (or the port's
    /// own pad for socket 0 without a multitap): a multitap in port 1 takes players 1-4, port 2's pad or multitap the next.</summary>
    int PlayerOf(int p, int socket)
    {
        if (p == 0) return _plug1 is Port1TeamPlayer or Port1EaFourWay ? socket : 0;
        int first = _plug1 == Port1TeamPlayer ? 4 : 1;
        return first + (_plug2 == Port2TeamPlayer ? socket : 0);
    }

    /// <summary>The TR line of a port: driven by the data register when it is an output, else pulled high.</summary>
    bool Tr(int p) => (_ioCtrl[p] & 0x20) == 0 || (_ioData[p] & 0x20) != 0;

    /// <summary>A handshake device's lines changed: TH falling starts a packet, each change of TR then asks for the next nibble.</summary>
    void HandshakeLines(int p, bool thBefore, bool trBefore)
    {
        if (!Handshakes(p)) return;
        bool th = Th(p), tr = Tr(p);
        if (thBefore && !th) { BuildPacket(p); _nibble[p] = 0; }
        else if (!th && tr != trBefore)
        {
            // the mouse's motion is taken once the game has read the Y nibbles (a packet started and left early keeps it)
            if (++_nibble[p] == 8 && _packetLength[p] == 9) { _mouseDx[p] -= _sentDx[p]; _mouseDy[p] -= _sentDy[p]; _sentDx[p] = _sentDy[p] = 0; }
        }
        else if (th) _nibble[p] = 0;
    }

    bool Handshakes(int p) => p == 0 ? _plug1 is Port1Mouse or Port1TeamPlayer : _plug2 is Port2Mouse or Port2TeamPlayer;

    void BuildPacket(int p)
    {
        Span<int> n = stackalloc int[40];
        int len = 0;
        bool tap = p == 0 ? _plug1 == Port1TeamPlayer : _plug2 == Port2TeamPlayer;
        if (tap)
        {
            // header: 1111 (the TH-low read), 0000, 0000, the four sockets' kinds; then each socket's nibbles
            n[len++] = 0xF; n[len++] = 0; n[len++] = 0;
            int kind = SixButton[p] ? 1 : 0;
            for (int s = 0; s < 4; s++) n[len++] = kind;
            for (int s = 0; s < 4; s++)
            {
                int b = ~PadOf(PlayerOf(p, s));
                n[len++] = b & 0xF;                                               // Right Left Down Up
                n[len++] = (b >> 7 & 1) << 3 | (b >> 4 & 1) << 2 | (b >> 6 & 1) << 1 | (b >> 5 & 1); // Start A C B
                if (kind == 1) n[len++] = (b >> 11 & 1) << 3 | (b >> 8 & 1) << 2 | (b >> 9 & 1) << 1 | (b >> 10 & 1); // Mode X Y Z
            }
        }
        else
        {
            // the mouse: 1011, 1111, 1111, overflow and sign, buttons, X, Y (Y counts up; a frame's motion holds -255..255)
            int dx = _mouseDx[p], dy = -_mouseDy[p];
            _sentDx[p] = _mouseDx[p]; _sentDy[p] = _mouseDy[p];
            byte b = _mouseButtons[p];
            int buttons = ((b & InputDeviceSlot.MouseStart) != 0 ? 8 : 0) | ((b & InputDeviceSlot.MouseMiddle) != 0 ? 4 : 0)
                | ((b & InputDeviceSlot.MouseRight) != 0 ? 2 : 0) | ((b & InputDeviceSlot.MouseLeft) != 0 ? 1 : 0);
            n[len++] = 0xB; n[len++] = 0xF; n[len++] = 0xF;
            n[len++] = (dy < 0 ? 2 : 0) | (dx < 0 ? 1 : 0);
            n[len++] = buttons;
            n[len++] = dx >> 4 & 0xF; n[len++] = dx & 0xF;
            n[len++] = dy >> 4 & 0xF; n[len++] = dy & 0xF;
        }
        ulong packet = 0;
        for (int i = 0; i < len && i < 16; i++) packet |= (ulong)n[i] << (i * 4);
        _packet[p] = packet;
        _packetLength[p] = Math.Min(len, 16);
        // a Team Player of four six-button pads sends 19 nibbles: the rest follow from the pads at the read
        _tapTail[p] = len > 16 ? len : 0;
    }

    /// <summary>A Team Player's nibbles past the first 16 (only four six-button pads need them).</summary>
    readonly int[] _tapTail = new int[2];

    int PacketNibble(int p, int i)
    {
        if (i < _packetLength[p]) return (int)(_packet[p] >> (i * 4) & 0xF);
        if (i < _tapTail[p])
        {
            // the fourth socket's pad (the only one past nibble 16): its three nibbles are 16-18
            int b = ~PadOf(PlayerOf(p, 3));
            return (i - 16) switch
            {
                0 => b & 0xF,
                1 => (b >> 7 & 1) << 3 | (b >> 4 & 1) << 2 | (b >> 6 & 1) << 1 | (b >> 5 & 1),
                _ => (b >> 11 & 1) << 3 | (b >> 8 & 1) << 2 | (b >> 9 & 1) << 1 | (b >> 10 & 1),
            };
        }
        return 0xF;
    }

    /// <summary>The lines port <paramref name="p"/>'s device drives (bits 0-6; 1 = high).</summary>
    int ReadPort(int p)
    {
        if (p == 0)
        {
            switch (_plug1)
            {
                case Port1Mouse or Port1TeamPlayer: return ReadHandshake(0);
                case Port1EaFourWay:
                {
                    // port 2's bits 6-4 pick the pad; 7 = the adapter's ID (bits 1-0 read 00)
                    int sel = _ioData[1] >> 4 & 7;
                    if (sel >= 4) return 0x7C;
                    return ReadPadLines(0, PadOf(sel));
                }
            }
            return ReadPad(0);
        }
        switch (_plug2)
        {
            case Port2Mouse or Port2TeamPlayer: return ReadHandshake(1);
            case Port2Menacer:
            {
                // TH low while the sensor saw the beam; Start C A B active high (Eke-Eke: the trigger is A)
                byte g = _gunButtons[0];
                int b = ((g & InputDeviceSlot.GunStart) != 0 ? 8 : 0) | ((g & InputDeviceSlot.GunB) != 0 ? 4 : 0)
                    | ((g & InputDeviceSlot.GunTrigger) != 0 ? 2 : 0) | ((g & InputDeviceSlot.GunA) != 0 ? 1 : 0);
                return (_gunTh ? 0 : 0x40) | 0x30 | b;
            }
            case Port2Justifier or Port2TwoJustifiers:
            {
                // TH driven high: the Justifier's ID reads (0000 in bits 3-0); else bits 1-0 Start and trigger of the gun TR picks
                // (0 = pressed), TL and TR high, bits 3-2 low, TH low while the gun enabled by TL low sees the beam
                if ((_ioCtrl[1] & 0x40) != 0 && (_ioData[1] & 0x40) != 0) return 0x70;
                int gun = (_ioData[1] & 0x20) != 0 ? 1 : 0;
                byte g = gun == 1 && _plug2 != Port2TwoJustifiers ? (byte)0 : _gunButtons[gun];
                int b = ((g & InputDeviceSlot.GunStart) != 0 ? 0 : 2) | ((g & InputDeviceSlot.GunTrigger) != 0 ? 0 : 1);
                return (_gunTh ? 0 : 0x40) | 0x30 | b;
            }
        }
        return ReadPad(1);
    }

    /// <summary>A handshake device: TH high, the idle nibble (the Team Player's 0011, the mouse's 0000); TH low, the nibble TR asked
    /// for with TL following TR.</summary>
    int ReadHandshake(int p)
    {
        bool tap = p == 0 ? _plug1 == Port1TeamPlayer : _plug2 == Port2TeamPlayer;
        bool tr = Tr(p);
        if (Th(p)) return 0x40 | (tr ? 0x30 : 0x10) | (tap ? 3 : 0);
        return (tr ? 0x30 : 0) | PacketNibble(p, _nibble[p]);
    }

    /// <summary>A three-button pad's lines with TH at <paramref name="p"/>'s level (the EA 4-Way Play passes a pad's lines through).</summary>
    int ReadPadLines(int p, ushort pad)
    {
        int b = ~pad;
        int up = b & 1, down = b >> 1 & 1, left = b >> 2 & 1, right = b >> 3 & 1;
        int a = b >> 4 & 1, bb = b >> 5 & 1, c = b >> 6 & 1, start = b >> 7 & 1;
        if (Th(p)) return 0x40 | c << 5 | bb << 4 | right << 3 | left << 2 | down << 1 | up;
        return start << 5 | a << 4 | down << 1 | up;
    }

    /// <summary>Line <paramref name="line"/> was drawn: a gun aimed at it that sees a bright spot pulls port 2's TH low, which with
    /// port 2's HL bit (control bit 7) raises the external interrupt and latches the HV counter at the gun's dot. The Menacer
    /// signals once a frame, the Justifier only while TL enables the gun TR picks (Eke-Eke).</summary>
    void GunLine(int line)
    {
        if (line == 0) _gunTh = false;
        if (_plug2 is not (Port2Menacer or Port2Justifier or Port2TwoJustifiers)) return;
        int gun = 0;
        if (_plug2 != Port2Menacer)
        {
            if ((_ioData[1] & 0x10) != 0 && (_ioCtrl[1] & 0x10) != 0) { _gunTh = false; return; } // TL high: disabled
            gun = (_ioData[1] & 0x20) != 0 && (_ioCtrl[1] & 0x20) != 0 ? 1 : 0;
            if (gun == 1 && _plug2 != Port2TwoJustifiers) return;
            _gunTh = false;
        }
        else if (_gunTh) return;
        if (!_gunOn[gun] || line != _gunY[gun]) return;
        if (!SeesLight(Vdp.RowOf(line), _gunX[gun])) return;
        _gunTh = true;
        if ((_ioCtrl[1] & 0x80) == 0) return;
        int width = Vdp.H40 ? 420 : 342;
        Vdp.ExternalInput(_lineStart + MdVdp.ActiveStart + (long)_gunX[gun] * MdVdp.LineClocks / width);
        UpdateIrq();
    }

    /// <summary>The sensor sees light around pixel <paramref name="x"/> of a picture row: a pixel within 2 that is bright in any
    /// colour (a light gun's photodiode; the threshold is not documented, unverified).</summary>
    bool SeesLight(int row, int x)
    {
        if ((uint)row >= 480) return false;
        var px = Vdp.Screen;
        int w = FrameWidth;
        for (int dx = -2; dx <= 2; dx++)
        {
            int c = Math.Clamp(x + dx, 0, w - 1);
            uint p = px[row * 320 + c];
            if ((p >> 16 & 0xFF) >= 0xA0 || (p >> 8 & 0xFF) >= 0xA0 || (p & 0xFF) >= 0xA0) return true;
        }
        return false;
    }

    /// <summary>The devices the game asks for: the Menacer's and the Justifier's games by title (Eke-Eke's list), the I/O field of
    /// the header (plutiedev "Peripheral ID in ROM header": "M" a mouse, "4" a multitap).</summary>
    public IReadOnlyList<int>? SuggestedPlugs()
    {
        if (Cart == null) return null;
        string t = Cart.Title.ToUpperInvariant();
        if (t.Contains("LETHAL ENFORCERS", StringComparison.Ordinal)) return [-1, Port2TwoJustifiers];
        if (t.Contains("MENACER", StringComparison.Ordinal) || t.Contains("T2", StringComparison.Ordinal) && t.Contains("ARCADE", StringComparison.Ordinal)
            || t.Contains("BODY COUNT", StringComparison.Ordinal)) return [-1, Port2Menacer];
        var rom = Cart.Rom;
        if (rom.Length < 0x1A0) return null;
        var io = rom.AsSpan(0x190, 16);
        if (io.IndexOf((byte)'4') >= 0) return [Port1TeamPlayer, -1];
        if (io.IndexOf((byte)'M') >= 0 && io.IndexOf((byte)'J') < 0 && io.IndexOf((byte)'6') < 0) return [Port1Mouse, -1];
        return null;
    }
}
