namespace NesCore;

/// <summary>Standard controller (4021 shift register).</summary>
public sealed class Controller : IInputDevice
{
    public const byte A = 0x01, B = 0x02, Select = 0x04, Start = 0x08, Up = 0x10, Down = 0x20, Left = 0x40, Right = 0x80;

    /// <summary>Current button state, set by the frontend.</summary>
    public volatile byte Buttons;
    byte _shift;
    bool _strobe;

    public void Write(byte value) => Strobe((value & 1) != 0);

    public void Strobe(bool level)
    {
        _strobe = level;
        if (_strobe) _shift = Buttons;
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
