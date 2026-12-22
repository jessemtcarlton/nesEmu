namespace MsxCore;

// The MSX2 mouse on a joystick port: it answers the PSG's port A with its movement in four nibbles, the next one each time pin 8
// (PSG R15 bit 4 / 5) changes level (X high, X low, Y high, Y low; the MSX2 Technical Handbook's mouse protocol), the buttons
// on the trigger lines. The movement comes from the input frame (bytes 2-5).
public sealed partial class Msx
{
    int _mouseNibble;
    byte _mousePin8;
    sbyte _mouseX, _mouseY;
    long _mouseToggleAt;

    /// <summary>A mouse is plugged into port <paramref name="port"/>.</summary>
    public bool MouseConnected(int port) => Model == MsxModel.Msx2 && MousePort[port & 1];

    /// <summary>The mouse's X movement since the last request (the frame's); <paramref name="latch"/> takes the frame's values.</summary>
    public int MouseDx(int port, bool latch)
    {
        if (latch) { _mouseX = MouseMove[(port & 1) * 2]; _mouseY = MouseMove[(port & 1) * 2 + 1]; }
        return MouseConnected(port) ? _mouseX : 0;
    }

    public int MouseDy(int port) => MouseConnected(port) ? _mouseY : 0;

    /// <summary>The mouse's nibble for port A's low bits, stepping on each change of pin 8.</summary>
    int MouseNibble(int port)
    {
        byte pin8 = (byte)((Psg.Regs[15] >> (4 + port)) & 1);
        if (pin8 != _mousePin8)
        {
            _mousePin8 = pin8;
            // after a pause the mouse starts again with X's high nibble and takes the movement so far
            if (Cpu.Cycles - _mouseToggleAt > 3000) { _mouseNibble = 0; MouseDx(port, true); }
            else _mouseNibble = (_mouseNibble + 1) & 3;
            _mouseToggleAt = Cpu.Cycles;
        }
        // the machine reads the negated movement (left / up positive), high nibble first
        int x = -_mouseX, y = -_mouseY;
        return _mouseNibble switch { 0 => (x >> 4) & 15, 1 => x & 15, 2 => (y >> 4) & 15, _ => y & 15 };
    }
}
