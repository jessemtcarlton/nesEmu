using NesCore;

namespace PceCore;

// The joypad port (1000h): pads read four bits at a time through a multiplexer on SEL, the multitap (TurboTap / MultiTap: five
// pads, stepped on each rising SEL and restarted by CLR), six-button pads (every other scan shows III-VI with impossible
// directions) and the pads' turbo switches (counted on CLR pulses). Sources: pcetech.txt, the pce-devel PCE_Controller_Info notes.
public sealed partial class Pce
{
    /// <summary>Pad button bits (the input frame's and <see cref="SetButtons"/>' layout).</summary>
    public const ushort ButtonUp = 0x001, ButtonDown = 0x002, ButtonLeft = 0x004, ButtonRight = 0x008, ButtonI = 0x010, ButtonII = 0x020,
        ButtonSelect = 0x040, ButtonRun = 0x080, ButtonIII = 0x100, ButtonIV = 0x200, ButtonV = 0x400, ButtonVI = 0x800,
        ButtonTurboI = 0x1000, ButtonTurboII = 0x2000;

    /// <summary>Pads plugged in: 5 with the multitap.</summary>
    public const int MaxPads = 5;

    readonly ushort[] _pads = new ushort[MaxPads];
    /// <summary>A multitap is plugged into the port (five pads); without it only pad 1 answers.</summary>
    public bool Multitap;
    /// <summary>Six-button pads (Avenue Pad 6) instead of two-button ones, per pad.</summary>
    public readonly bool[] SixButton = new bool[MaxPads];

    bool _sel, _clr;
    int _tapIndex;
    bool _sixPhase;
    int _clrPulses;
    [NonState] bool _polled;
    [NonState] bool _lagFrame;

    /// <summary>The last frame never read the joypad port.</summary>
    public bool LagFrame => _lagFrame;

    void ResetInput()
    {
        _sel = _clr = false;
        _tapIndex = 0;
        _sixPhase = false;
        _clrPulses = 0;
    }

    void BeginFrameInput()
    {
        _lagFrame = !_polled;
        _polled = false;
    }

    /// <summary>The live buttons of pad <paramref name="pad"/> (0-4).</summary>
    public ushort GetButtons(int pad) => (uint)pad < MaxPads ? _pads[pad] : (ushort)0;

    /// <summary>Sets the live buttons of pad <paramref name="pad"/>; opposite directions cannot both be pressed on a real pad.</summary>
    public void SetButtons(int pad, ushort buttons)
    {
        if ((uint)pad >= MaxPads) return;
        if ((buttons & (ButtonUp | ButtonDown)) == (ButtonUp | ButtonDown)) buttons &= unchecked((ushort)~(ButtonUp | ButtonDown));
        if ((buttons & (ButtonLeft | ButtonRight)) == (ButtonLeft | ButtonRight)) buttons &= unchecked((ushort)~(ButtonLeft | ButtonRight));
        _pads[pad] = buttons;
    }

    void WriteJoypad(byte v)
    {
        bool sel = (v & 1) != 0, clr = (v & 2) != 0;
        if (clr && !_clr)
        {
            if (sel) _tapIndex = 0;
            _sixPhase = !_sixPhase;
            _clrPulses++;
        }
        if (sel && !_sel && !clr && _tapIndex < MaxPads) _tapIndex++;
        _sel = sel;
        _clr = clr;
    }

    byte ReadJoypad()
    {
        _polled = true;
        int nibble;
        if (_clr) nibble = 0;
        else
        {
            int pad = Multitap ? _tapIndex : 0;
            nibble = pad >= MaxPads ? 0 : PadNibble(pad); // the tap returns 0 once all five were read
        }
        int v = nibble | 0x30;
        if (!TurboGrafx) v |= 0x40;
        if (Cd == null) v |= 0x80;
        return (byte)v;
    }

    /// <summary>The four data lines of a pad as the port reads them (a pressed button reads 0).</summary>
    int PadNibble(int pad)
    {
        int b = _pads[pad];
        // the turbo switches press I / II on alternate pairs of scans (the pad counts CLR pulses)
        if ((_clrPulses & 2) == 0)
        {
            if ((b & ButtonTurboI) != 0) b |= ButtonI;
            if ((b & ButtonTurboII) != 0) b |= ButtonII;
        }
        int pressed;
        if (SixButton[pad] && _sixPhase)
        {
            if (_sel) return 0; // the impossible "all four directions" marks the extra buttons' scan
            pressed = (b >> 8) & 0xF; // III, IV, V, VI
        }
        else if (_sel)
            pressed = ((b & ButtonUp) != 0 ? 1 : 0) | ((b & ButtonRight) != 0 ? 2 : 0) | ((b & ButtonDown) != 0 ? 4 : 0) | ((b & ButtonLeft) != 0 ? 8 : 0);
        else
            pressed = ((b & ButtonI) != 0 ? 1 : 0) | ((b & ButtonII) != 0 ? 2 : 0) | ((b & ButtonSelect) != 0 ? 4 : 0) | ((b & ButtonRun) != 0 ? 8 : 0);
        return ~pressed & 0xF;
    }
}
