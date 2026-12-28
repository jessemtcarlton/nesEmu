namespace NesCore;

/// <summary>
/// The Jissen Mahjong controller (Capcom, for the two Ide Yousuke Meijin no Jissen Mahjong games; NESdev wiki "Jissen Mahjong
/// controller"; NES 2.0 expansion device 0x15) on the Famicom expansion port: 21 buttons on a 3 x 8 matrix read through a 4021
/// shift register. A write to $4016 sets the strobe (bit 0) and the row (bits 1-2); while the strobe is high the row is loaded;
/// each $4017 read returns one bit on D1, 1 = held, then shifts. Row 1 holds I-N, row 2 A-H, row 3 Select, Start, Kan, Pon, Chii,
/// Riichi and Ron; row 0 reads rows 1 and 2 ORed. The register's serial input is grounded, which the Famicom's inverting buffer
/// reads as 1 after the eighth bit. The matrix has no diodes against ghosting; three held buttons that make a fourth are not
/// emulated.
/// </summary>
public sealed class JissenMahjong
{
    /// <summary>The buttons, in <see cref="Buttons"/> bit order (bit 0 = A).</summary>
    public static readonly string[] Names =
        ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "Select", "Start", "Kan", "Pon", "Chii", "Riichi", "Ron"];

    /// <summary>Not a console: the id the controller setup screens file this controller's bindings under (a "console" of their
    /// own in their console list, so its 21 buttons get rows and a drawing). No game runs as it.</summary>
    public const Systems.ConsoleSystem SetupId = (Systems.ConsoleSystem)248;

    /// <summary>Number of buttons.</summary>
    public const int Count = 21;
    /// <summary>Bit numbers in <see cref="Buttons"/>.</summary>
    public const int Select = 14, Start = 15, Kan = 16, Pon = 17, Chii = 18, Riichi = 19, Ron = 20;

    /// <summary>Held buttons (bit n = <see cref="Names"/>[n]); set once per frame from the input.</summary>
    public int Buttons;
    int _row;
    bool _strobe;
    byte _shift;

    /// <summary>The eight bits a row loads, first read in bit 0, in the order the wiki lists each row's reads: row 2 "H, G, F, E,
    /// D, C, B, A", row 1 "-, -, N, M, L, K, J, I", row 3 "-, Ron, Riichi, Chii, Pon, Kan, Start, Select". The games confirm it:
    /// Start (row 3's seventh read) starts them (NesTest compat, the sweep notes of both games).</summary>
    public static byte RowBits(int buttons, int row) => row switch
    {
        1 => Reverse((byte)(buttons >> 8 & 0x3F)),          // I..N in bits 7..2
        2 => Reverse((byte)buttons),                         // A..H in bits 7..0
        3 => Reverse((byte)(buttons >> Select & 0x7F)),     // Select..Ron in bits 7..1
        _ => (byte)(Reverse((byte)(buttons >> 8 & 0x3F)) | Reverse((byte)buttons)),
    };

    static byte Reverse(byte b)
    {
        int r = 0;
        for (int i = 0; i < 8; i++) r |= (b >> i & 1) << (7 - i);
        return (byte)r;
    }

    /// <summary>A write to $4016.</summary>
    public void Write(byte value)
    {
        _strobe = (value & 1) != 0;
        _row = value >> 1 & 3;
        if (_strobe) _shift = RowBits(Buttons, _row);
    }

    /// <summary>The bit on $4017 D1 (0 or 1); advances the register unless <paramref name="peek"/>.</summary>
    public byte Read(bool peek)
    {
        if (_strobe) _shift = RowBits(Buttons, _row);
        byte v = (byte)(_shift & 1);
        if (!peek && !_strobe) _shift = (byte)(_shift >> 1 | 0x80);
        return v;
    }

    /// <summary>The button bits a frame carries (<see cref="PortInput.Pad3"/>, <see cref="PortInput.Pad4"/> and the low five bits
    /// of <see cref="PortInput.Paddle"/>: bytes 2, 3 and 8 of the frame, unused while this controller is plugged in).</summary>
    public static int FromInput(in PortInput p) => p.Pad3 | p.Pad4 << 8 | (p.Paddle & 0x1F) << 16;

    /// <summary>Puts <paramref name="buttons"/> into a frame's bytes (see <see cref="FromInput"/>).</summary>
    public static void ToInput(ref PortInput p, int buttons)
    {
        p.Pad3 = (byte)buttons; p.Pad4 = (byte)(buttons >> 8); p.Paddle = (byte)(buttons >> 16 & 0x1F);
    }
}
