using NesCore;
namespace FmTownsCore;

// The keyboard interface (an 8042 at 0600h-0604h receiving the keyboard's 2-byte events at 9600 bps, IRQ 1), the two pad ports
// (04D0h / 04D2h, outputs at 04D6h) and the TOWNS mouse on a pad port (FM TOWNS Technical Databook 7.1-7.3).
public sealed partial class Towns
{
    /// <summary>Keys held now (bit = key code), as the last input frame gave them, and as the keyboard last reported them.</summary>
    public readonly byte[] KeysDown = new byte[16], KeysSent = new byte[16];
    /// <summary>Bytes the keyboard has sent that the 8042 has not passed on yet.</summary>
    public readonly byte[] KeyFifo = new byte[64];
    public int KeyHead, KeyCount;
    public byte KeyData;
    public bool KeyObf, KeyboardIrqFlag, KeyboardIrqEnable;
    /// <summary>Microseconds until the next byte arrives from the serial line.</summary>
    public int KeyWait;
    public byte KeyParam;

    /// <summary>Pad buttons: bit 0 up, 1 down, 2 left, 3 right, 4 A, 5 B, 6 Run, 7 Select (1 = pressed).</summary>
    public readonly byte[] Pads = new byte[2];
    /// <summary>04D6h as last written.</summary>
    public byte PadOut = 0x3F;
    /// <summary>Port 1 has the mouse instead of a pad (port 0 = pad 1).</summary>
    public bool MouseOnPort2;
    public sbyte MouseDx, MouseDy;
    public byte MouseButtons;
    /// <summary>The mouse's nibble sequence (0-3), the deltas latched for it, and microseconds since the last strobe edge.</summary>
    public int MousePhase;
    public int MouseLatchX, MouseLatchY, MouseIdle;
    bool _mouseCom;

    bool KeyboardIrq => KeyboardIrqFlag && KeyboardIrqEnable;

    void ResetInput()
    {
        Array.Clear(KeysSent);
        KeyHead = KeyCount = 0;
        KeyData = 0;
        KeyObf = KeyboardIrqFlag = KeyboardIrqEnable = false;
        KeyWait = 0;
        PadOut = 0x3F;
        MousePhase = 0;
        MouseIdle = 0;
    }

    void KeyPush(byte b)
    {
        if (KeyCount >= KeyFifo.Length) return;
        KeyFifo[(KeyHead + KeyCount) % KeyFifo.Length] = b;
        KeyCount++;
    }

    /// <summary>Reads of the pads or the keyboard data since power on (a frame without one is a lag frame; not state).</summary>
    [NonState] public int InputReads;

    /// <summary>Turns key changes since the last frame into make / break events (2 bytes each).</summary>
    public void ScanKeys()
    {
        bool shift = (KeysDown[TownsKeyboard.Shift >> 3] & (1 << (TownsKeyboard.Shift & 7))) != 0;
        bool ctrl = (KeysDown[TownsKeyboard.Ctrl >> 3] & (1 << (TownsKeyboard.Ctrl & 7))) != 0;
        for (int i = 0; i < 16; i++)
        {
            int changed = KeysDown[i] ^ KeysSent[i];
            if (changed == 0) continue;
            for (int b = 0; b < 8; b++)
            {
                if ((changed & (1 << b)) == 0) continue;
                int code = i * 8 + b;
                bool down = (KeysDown[i] & (1 << b)) != 0;
                // byte 1: 1, keyboard type 01 (JIS), break flag, CTRL, SHIFT, thumb-shift bits 0
                KeyPush((byte)(0xA0 | (down ? 0 : 0x10) | (ctrl ? 8 : 0) | (shift ? 4 : 0)));
                KeyPush((byte)(code & 0x7F));
            }
            KeysSent[i] = KeysDown[i];
        }
    }

    void KeyboardTick(int us)
    {
        if (MouseIdle < 100_000) MouseIdle += us;
        if (KeyObf || KeyCount == 0) { KeyWait = Math.Max(KeyWait - us, 0); return; }
        KeyWait -= us;
        if (KeyWait > 0) return;
        KeyData = KeyFifo[KeyHead];
        KeyHead = (KeyHead + 1) % KeyFifo.Length;
        KeyCount--;
        KeyObf = true;
        KeyboardIrqFlag = true;
        KeyWait = 1100; // one byte at 9600 bps, 11 bits
    }

    byte KeyboardReadData()
    {
        InputReads++;
        byte d = KeyData;
        KeyObf = false;
        KeyboardIrqFlag = false;
        return d;
    }

    byte KeyboardStatus() => (byte)(KeyObf ? 1 : 0);

    void KeyboardWriteData(byte v) => KeyParam = v;

    void KeyboardCommand(byte v)
    {
        if (v == 0xA1)
        {
            KeyHead = KeyCount = 0;
            KeyObf = false;
            KeyboardIrqFlag = false;
            Array.Clear(KeysSent);
        }
    }

    // ------------------------------------------------------------------ pads and mouse

    void PadOutput(byte v)
    {
        // the mouse advances one nibble per edge of its port's COM line
        bool com = (v & 0x20) != 0;
        if (MouseOnPort2 && com != _mouseCom)
        {
            if (MouseIdle > 1500) MousePhase = 0;
            if (MousePhase == 0)
            {
                // the mouse reports movement as right / down negative
                MouseLatchX = -MouseDx;
                MouseLatchY = -MouseDy;
                MouseDx = MouseDy = 0;
            }
            MousePhase = (MousePhase + 1) & 3;
            MouseIdle = 0;
        }
        _mouseCom = com;
        PadOut = v;
    }

    byte PadRead(int port)
    {
        InputReads++;
        int trig1 = (PadOut >> (port * 2)) & 1, trig2 = (PadOut >> (port * 2 + 1)) & 1;
        int com = (PadOut >> (4 + port)) & 1;
        if (port == 1 && MouseOnPort2)
        {
            int nib = MousePhase switch
            {
                1 => MouseLatchX >> 4,
                2 => MouseLatchX,
                3 => MouseLatchY >> 4,
                _ => MouseLatchY,
            } & 15;
            int r = nib | com << 6 | 0x30;
            if ((MouseButtons & 1) != 0 || trig1 == 0) r &= ~0x10;
            if ((MouseButtons & 2) != 0 || trig2 == 0) r &= ~0x20;
            return (byte)r;
        }
        int p = Pads[port];
        int v = 0x3F | com << 6;
        if ((p & 1) != 0) v &= ~1;
        if ((p & 2) != 0) v &= ~2;
        if ((p & 4) != 0) v &= ~4;
        if ((p & 8) != 0) v &= ~8;
        if ((p & 0x40) != 0) v &= ~0x0C; // RUN: left and right together
        if ((p & 0x80) != 0) v &= ~0x03; // SELECT: up and down together
        if ((p & 0x10) != 0 || trig1 == 0) v &= ~0x10;
        if ((p & 0x20) != 0 || trig2 == 0) v &= ~0x20;
        return (byte)v;
    }
}
