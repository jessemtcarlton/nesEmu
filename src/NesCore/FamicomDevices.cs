namespace NesCore;

// Famicom expansion port devices from the NESdev wiki: the Family Trainer mat ("Power Pad", section "Family Trainer Mat"), the
// Oeka Kids tablet, the Konami Hyper Shot, the Exciting Boxing punching bag, the Yonezawa Party Tap and the Coconuts Pachinko
// controller. Each gets every $4016 write and gives its bits of a $4016 or $4017 read (in their place, D0-D4); their held
// buttons come from the frame's bytes once per frame (FromInput). Their shift and select state is part of save states.

/// <summary>The Family Trainer mat (Bandai; the Power Pad's Famicom side): $4016 bits 2 / 1 / 0 skip the top / middle / bottom
/// row when 1; $4017 bit 4 is the left-most column (1, 5, 9), bit 2 the next (2, 6, 10), bit 1 the next (3, 7, 11), bit 0 the
/// right-most (4, 8, 12); a column reads 0 when a button of it in a scanned row is pressed. Bit 3 is not connected (here 1).
/// Buttons are numbered 1-12 row by row from the top left, as on the Power Pad (side A or B: the printed overlay only).</summary>
public sealed class FamilyTrainer
{
    /// <summary>Held buttons (bit n = button n+1).</summary>
    public int Buttons;
    byte _skip = 7;

    public void Write(byte value) => _skip = (byte)(value & 7);

    /// <summary>The $4017 bits D0-D4.</summary>
    public byte Read() => Columns(Buttons, _skip);

    /// <summary>The column bits for held <paramref name="buttons"/> with the rows <paramref name="skip"/> leaves out (bit 2 top,
    /// bit 1 middle, bit 0 bottom).</summary>
    public static byte Columns(int buttons, int skip)
    {
        int pressed = 0;
        for (int row = 0; row < 3; row++)
        {
            if ((skip >> (2 - row) & 1) != 0) continue; // 1: this row is ignored
            pressed |= buttons >> (row * 4) & 0xF;      // column 0 (left) .. 3 (right)
        }
        int v = 0x1F;
        if ((pressed & 1) != 0) v &= ~0x10;
        if ((pressed & 2) != 0) v &= ~0x04;
        if ((pressed & 4) != 0) v &= ~0x02;
        if ((pressed & 8) != 0) v &= ~0x01;
        return (byte)v;
    }
}

/// <summary>
/// The Oeka Kids tablet (Bandai): $4016 bit 0 = S (0 latches, 1 reads), bit 1 = A (advance: a 0-to-1 edge while S is 1 moves to
/// the next bit). $4017 bit 2 is the tablet's handshake and bit 3 the report bit (0 while S is 0, else the inverted bit). The
/// 18-bit report is sent most significant bit first: X (0-239) in bits 17-10, Y (0-255) in bits 9-2, touching in bit 1, the
/// click in bit 0. The wiki's one-line rule for the handshake ("1 if strobe is 0 or advance is 1") and its read routine (write
/// 3, wait for 0; write 1, wait for 1) disagree when A is 1; this follows the routine, which is what games wait on
/// (docs/cleanroom). The tablet answers at once (the real one's microcontroller takes about 67 lines for 18 bits).
/// </summary>
public sealed class OekaKids
{
    /// <summary>The frame's pen: X 0-255, Y 0-239 in NES pixels (the Zapper's bytes), touching, click.</summary>
    public int X, Y;
    public bool Touch, Click;
    bool _s, _a;
    int _report, _bit = -1;

    /// <summary>The report for the pen at NES pixel (<paramref name="x"/>, <paramref name="y"/>): the tablet scales X to 0-239 and
    /// Y to 0-255 (backwards on purpose, the wiki).</summary>
    public static int Report(int x, int y, bool touch, bool click)
    {
        int tx = Math.Clamp(x, 0, 255) * 240 / 256, ty = Math.Clamp(y, 0, 239) * 256 / 240;
        return tx << 10 | ty << 2 | (touch ? 2 : 0) | (click ? 1 : 0);
    }

    public void Write(byte value)
    {
        bool s = (value & 1) != 0, a = (value & 2) != 0;
        if (!s) { _report = Report(X, Y, Touch, Click); _bit = -1; }
        else if (a && !_a && _s) _bit = Math.Min(_bit + 1, 17);
        _s = s; _a = a;
    }

    /// <summary>The $4017 bits D2-D3.</summary>
    public byte Read()
    {
        int v = !_s || !_a ? 0x04 : 0;
        if (_s) v |= (_report >> (17 - Math.Max(_bit, 0)) & 1) == 0 ? 0x08 : 0;
        return (byte)v;
    }
}

/// <summary>The Konami Hyper Shot: $4016 bit 1 = 0 enables player 1's buttons, bit 2 = 0 player 2's; $4017 bit 1 player 1 Run,
/// bit 2 player 1 Jump, bit 3 player 2 Run, bit 4 player 2 Jump. A disabled player's bits read 0, so a pressed button reads 1
/// (inferred; the wiki does not give the level). Run is the pad's B, Jump its A.</summary>
public sealed class KonamiHyperShot
{
    public byte Pad1, Pad2;
    byte _enable = 6;

    public void Write(byte value) => _enable = (byte)(value & 6);

    public byte Read()
    {
        int v = 0;
        if ((_enable & 2) == 0) v |= ((Pad1 & Controller.B) != 0 ? 0x02 : 0) | ((Pad1 & Controller.A) != 0 ? 0x04 : 0);
        if ((_enable & 4) == 0) v |= ((Pad2 & Controller.B) != 0 ? 0x08 : 0) | ((Pad2 & Controller.A) != 0 ? 0x10 : 0);
        return (byte)v;
    }
}

/// <summary>The Exciting Boxing punching bag (Konami): $4016 bit 1 = A selects the sensors; $4017 bit 4 = Right Hook (A 0) /
/// Straight (A 1), bit 3 = Move Left / Right Jab, bit 2 = Move Right / Body, bit 1 = Left Hook / Left Jab. The level of a hit
/// is not on the wiki: here a hit reads 0 (unverified). Sensors in <see cref="Hits"/>: bit n = <see cref="Names"/>[n].</summary>
public sealed class ExcitingBoxing
{
    public static readonly string[] Names = ["Left Hook", "Move Right", "Move Left", "Right Hook", "Left Jab", "Body", "Right Jab", "Straight"];
    public int Hits;
    bool _a;

    public void Write(byte value) => _a = (value & 2) != 0;

    public byte Read()
    {
        int group = _a ? Hits >> 4 & 0xF : Hits & 0xF; // bit 0 -> D1 ... bit 3 -> D4
        return (byte)(~(group << 1) & 0x1E);
    }
}

/// <summary>The Yonezawa Party Tap: six buttons in a shift register strobed by $4016 bit 0; $4017 bits 0-2 give buttons 1-3 on
/// the first read, 4-6 on the second, then the detection value 14h (as bits 0-4; after it the same, unverified). A pressed
/// button reads 1 (the wiki does not say; unverified).</summary>
public sealed class PartyTap
{
    public int Buttons;
    bool _strobe;
    int _read;

    public void Write(byte value)
    {
        _strobe = (value & 1) != 0;
        if (_strobe) _read = 0;
    }

    public byte Read(bool peek)
    {
        int n = _strobe ? 0 : _read;
        byte v = n switch { 0 => (byte)(Buttons & 7), 1 => (byte)(Buttons >> 3 & 7), _ => (byte)0x14 };
        if (!peek && !_strobe && _read < 2) _read++;
        return v;
    }
}

/// <summary>The Coconuts Pachinko controller: a serial report on $4016 bit 1, strobed like a pad: its pad buttons (the standard
/// order), a 1, the lever's 7-bit value inverted and most significant bit first, then ones. The lever's 0-255 in the frame is
/// spread over the 00h-63h the games expect.</summary>
public sealed class Pachinko
{
    public byte Pad;
    public int Lever;
    bool _strobe;
    int _shift;

    /// <summary>The 16 report bits, first sent in bit 0.</summary>
    public static int Report(byte pad, int lever)
    {
        int raw = Math.Clamp(lever, 0, 255) * 0x63 / 255;
        int r = pad; // A, B, Select, Start, Up, Down, Left, Right: Controller's bit order is the order they are sent
        r |= 1 << 8;
        int inv = ~raw & 0x7F;
        for (int i = 0; i < 7; i++) r |= (inv >> (6 - i) & 1) << (9 + i);
        return r;
    }

    public void Write(byte value)
    {
        bool s = (value & 1) != 0;
        if (s) _shift = Report(Pad, Lever);
        _strobe = s;
    }

    /// <summary>The $4016 bit 1.</summary>
    public byte Read(bool peek)
    {
        if (_strobe) _shift = Report(Pad, Lever);
        byte v = (byte)((_shift & 1) << 1);
        if (!peek && !_strobe) _shift = _shift >> 1 | 1 << 15;
        return v;
    }
}
