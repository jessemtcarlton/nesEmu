namespace MdCore;

// The I/O chip (A10000h-A1001Fh): the version register, the data and control registers of the two controller ports and the
// expansion port, the serial registers (nothing connected). The pads: the three-button pad (TH high: C B Right Left Down Up;
// TH low: Start A 0 0 Down Up) and the six-button pad's documented TH sequence (the third TH-low read shows 0000 in the low
// bits, the next TH-high read gives Mode X Y Z, the fourth TH-low read 1111; the count restarts when TH has not changed for
// about 1.5 ms). Sources: Sega's Genesis software manual (I/O), plutiedev.com "Controllers" (docs/cleanroom/MDCORE.md).
public sealed partial class Md
{
    /// <summary>Pad bits (1 = pressed) as <see cref="MdInputLayout"/> lays them out.</summary>
    public const int ButtonUp = 1, ButtonDown = 2, ButtonLeft = 4, ButtonRight = 8, ButtonA = 0x10, ButtonB = 0x20, ButtonC = 0x40,
        ButtonStart = 0x80, ButtonX = 0x100, ButtonY = 0x200, ButtonZ = 0x400, ButtonMode = 0x800;

    readonly byte[] _ioData = new byte[3];
    readonly byte[] _ioCtrl = new byte[3];
    readonly ushort[] _pad = new ushort[2];
    /// <summary>Six-button pads on ports 1 and 2 (else three-button pads). A console setting: saved with the state.</summary>
    public readonly bool[] SixButton = [true, true];
    readonly int[] _thCount = new int[2];
    readonly long[] _thFell = new long[2];
    bool _polled;

    /// <summary>Master clocks after which a six-button pad's TH count starts again (about 1.5 ms).</summary>
    const long SixButtonTimeout = 80000;

    /// <summary>The last frame did not read a pad.</summary>
    public bool Lagged => !_polled;

    void ResetIo()
    {
        Array.Clear(_ioData); Array.Clear(_ioCtrl);
        Array.Clear(_thCount); Array.Clear(_thFell);
        Array.Clear(_nibble); Array.Clear(_packet); Array.Clear(_packetLength); Array.Clear(_tapTail); Array.Clear(_sentDx); Array.Clear(_sentDy);
        _gunTh = false;
    }

    /// <summary>A pad's buttons (1 = pressed).</summary>
    public void SetButtons(int port, ushort buttons)
    {
        if ((uint)port < 2) _pad[port] = (ushort)(buttons & 0xFFF);
    }

    public ushort GetButtons(int port) => (uint)port < 8 ? PadOf(port) : (ushort)0;

    /// <summary>Player <paramref name="port"/>'s pad (0-7; players 3-8 on multitaps).</summary>
    public void SetAnyButtons(int port, ushort buttons)
    {
        if ((uint)port < 2) _pad[port] = (ushort)(buttons & 0xFFF);
        else if ((uint)port < 8) _morePads[port - 2] = (ushort)(buttons & 0xFFF);
    }

    /// <summary>A10001h: overseas (bit 7), PAL (bit 6), no expansion unit (bit 5), version 0 (a console without TMSS, which
    /// is what runs here: no licence screen).</summary>
    byte Version => (byte)((Japanese ? 0 : 0x80) | (Pal ? 0x40 : 0) | 0x20);

    byte ReadIo(uint a)
    {
        int r = (int)(a & 0x1F) >> 1;
        switch (r)
        {
            case 0: return Version;
            case 1:
            case 2:
            case 3:
                {
                    int p = r - 1;
                    byte ctrl = _ioCtrl[p];
                    int input = p < 2 ? ReadPort(p) : 0x7F; // Md.Ports.cs
                    if (p < 2) _polled = true;
                    return (byte)((_ioData[p] & 0x80) | ((_ioData[p] & ctrl) | (input & ~ctrl)) & 0x7F);
                }
            case 4:
            case 5:
            case 6: return _ioCtrl[r - 4];
            case 7:
            case 10:
            case 13: return 0xFF; // serial send data
            default: return 0;
        }
    }

    void WriteIo(uint a, byte v)
    {
        int r = (int)(a & 0x1F) >> 1;
        if (r is >= 1 and <= 3)
        {
            int p = r - 1;
            bool before = Th(p), trBefore = Tr(p);
            _ioData[p] = v;
            ThChanged(p, before);
            if (p < 2) HandshakeLines(p, before, trBefore);
        }
        else if (r is >= 4 and <= 6)
        {
            int p = r - 4;
            bool before = Th(p), trBefore = Tr(p);
            _ioCtrl[p] = v;
            ThChanged(p, before);
            if (p < 2) HandshakeLines(p, before, trBefore);
        }
    }

    /// <summary>The TH line of a port: driven by the data register when it is an output, else pulled high.</summary>
    bool Th(int p) => (_ioCtrl[p] & 0x40) == 0 || (_ioData[p] & 0x40) != 0;

    void ThChanged(int p, bool before)
    {
        if (p >= 2) return;
        bool th = Th(p);
        if (before && !th)
        {
            long now = Now;
            if (now - _thFell[p] > SixButtonTimeout) _thCount[p] = 0;
            _thCount[p] = _thCount[p] >= 4 ? 1 : _thCount[p] + 1;
            _thFell[p] = now;
        }
    }

    /// <summary>The pad's lines as it drives them (bits 0-5; bit 6 the TH level; 1 = released).</summary>
    int ReadPad(int p)
    {
        bool th = Th(p);
        int b = ~_pad[p];
        int count = SixButton[p] && Now - _thFell[p] <= SixButtonTimeout ? _thCount[p] : 0;
        int up = b & 1, down = b >> 1 & 1, left = b >> 2 & 1, right = b >> 3 & 1;
        int a = b >> 4 & 1, bb = b >> 5 & 1, c = b >> 6 & 1, start = b >> 7 & 1;
        if (th)
        {
            if (count == 3)
                return 0x40 | c << 5 | bb << 4 | (b >> 11 & 1) << 3 | (b >> 8 & 1) << 2 | (b >> 9 & 1) << 1 | (b >> 10 & 1);
            return 0x40 | c << 5 | bb << 4 | right << 3 | left << 2 | down << 1 | up;
        }
        if (count == 3) return start << 5 | a << 4;
        if (count == 4) return start << 5 | a << 4 | 0x0F;
        return start << 5 | a << 4 | down << 1 | up;
    }
}
