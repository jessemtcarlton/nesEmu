namespace NesCore;

/// <summary>Standard controller (4021 shift register).</summary>
public sealed class Controller : IInputDevice
{
    public const byte A = 0x01, B = 0x02, Select = 0x04, Start = 0x08, Up = 0x10, Down = 0x20, Left = 0x40, Right = 0x80;

    /// <summary>Current button state, set by the frontend.</summary>
    public volatile byte Buttons;
    /// <summary>Vs. System: the pad's Start button drives the Select line (the cabinet's 1P/2P start buttons sit there, and
    /// Vs. games read Select as start), as in Mesen 2 and FCEUX. Set by the core from the cartridge; not part of save states.</summary>
    [NonState] public bool SwapStartSelect;
    byte _shift;

    byte Lines { get { byte b = Buttons; return SwapStartSelect ? (byte)((b & 0xF3) | (b & 4) << 1 | (b & 8) >> 1) : b; } }
    bool _strobe;

    public void Write(byte value) => Strobe((value & 1) != 0);

    public void Strobe(bool level)
    {
        // the 4021 loads its parallel inputs continuously while the strobe is high; the state at the falling edge is what
        // gets shifted out (a button change between the 1 and 0 writes is seen, as on hardware and in Mesen 2)
        if (_strobe || level) _shift = Lines;
        _strobe = level;
    }

    public byte Read()
    {
        if (_strobe) return (byte)(Buttons & 1);
        byte r = (byte)(_shift & 1);
        _shift = (byte)((_shift >> 1) | 0x80);
        return r;
    }

    public byte Peek() => _strobe ? (byte)(Buttons & 1) : (byte)(_shift & 1);
}
