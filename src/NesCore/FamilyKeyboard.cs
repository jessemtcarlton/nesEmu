namespace NesCore;

/// <summary>
/// Family BASIC keyboard (HVC-007) on the Famicom expansion port (clean room: docs/cleanroom/FAMILYBASIC.md).
///
/// The matrix is 9 rows of 2 columns of 4 keys. Writes to $4016 drive it: bit 0 returns to the first row, bit 1 selects the
/// column (the row advances when it goes from 1 to 0), bit 2 enables the matrix. $4017 bits 1-4 read the selected row and
/// column, 0 = held. With the matrix disabled every bit reads 0; the keyless tenth row reads all ones, and advancing from it
/// wraps to the first row. The Data Recorder hangs off the same board (see <see cref="FamilyTape"/>).
///
/// Key codes are 1..<see cref="KeyCount"/>: code = row * 8 + column * 4 + (bit - 1) + 1, where bit is the $4017 bit (1-4).
/// A frame carries up to <see cref="MaxHeld"/> held keys as codes in the <see cref="PortInput"/> bytes the keyboard setup leaves
/// unused (<see cref="SetKeys"/> / <see cref="ReadKeys"/>), so movies and netplay carry the keys without a bigger frame.
/// </summary>
public sealed class FamilyKeyboard
{
    /// <summary>Keys on the matrix (9 rows x 2 columns x 4 bits).</summary>
    public const int KeyCount = 72;
    /// <summary>Most keys one frame can carry (the bytes of <see cref="PortInput"/> listed at <see cref="SetKeys"/>).</summary>
    public const int MaxHeld = 7;
    const int Rows = 9;

    // Key caps in code order: per row, column 0 bits 1-4 then column 1 bits 1-4 (the wiki's table lists bits 4 down to 1).
    // The kana printed on the keys are not named: each key goes by its Latin cap.
    static readonly string[] Names =
    {
        "F8", "RETURN", "[", "]", "KANA", "RSHIFT", "¥", "STOP",
        "F7", "@", ":", ";", "_", "/", "-", "^",
        "F6", "O", "L", "K", ".", ",", "P", "0",
        "F5", "I", "U", "J", "M", "N", "9", "8",
        "F4", "Y", "G", "H", "B", "V", "7", "6",
        "F3", "T", "R", "D", "F", "C", "5", "4",
        "F2", "W", "S", "A", "X", "Z", "E", "3",
        "F1", "ESC", "Q", "CTR", "LSHIFT", "GRPH", "1", "2",
        "CLR HOME", "UP", "RIGHT", "LEFT", "DOWN", "SPACE", "DEL", "INS",
    };

    /// <summary>Codes of keys with a meaning a host often needs.</summary>
    public static readonly int Return = Code("RETURN"), Space = Code("SPACE"), LeftShift = Code("LSHIFT"), RightShift = Code("RSHIFT"),
        Ctr = Code("CTR"), Grph = Code("GRPH"), Kana = Code("KANA"), Stop = Code("STOP"), Esc = Code("ESC"), ClrHome = Code("CLR HOME"),
        Ins = Code("INS"), Del = Code("DEL"), Up = Code("UP"), Down = Code("DOWN"), Left = Code("LEFT"), Right = Code("RIGHT"), Yen = Code("¥");

    /// <summary>Modifiers survive first when more than <see cref="MaxHeld"/> keys are held (a shifted key stays shifted).</summary>
    static bool IsModifier(int code) => code == Ctr || code == LeftShift || code == RightShift || code == Grph || code == Kana;

    /// <summary>The key cap's name ("A", "RETURN", "CLR HOME", "¥"); "" for an invalid code.</summary>
    public static string KeyName(int code) => (uint)(code - 1) < KeyCount ? Names[code - 1] : "";

    /// <summary>The code of a key cap name (as <see cref="KeyName"/> gives it, case ignored; "YEN" also names ¥), 0 if none.</summary>
    public static int Code(string name)
    {
        if (string.Equals(name, "YEN", StringComparison.OrdinalIgnoreCase)) name = "¥";
        for (int i = 0; i < Names.Length; i++)
            if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i + 1;
        return 0;
    }

    /// <summary>Matrix position of a key: row 0-8, column 0-1, $4017 bit 1-4.</summary>
    public static (int Row, int Column, int Bit) Position(int code)
    {
        if ((uint)(code - 1) >= KeyCount) throw new ArgumentOutOfRangeException(nameof(code));
        int i = code - 1;
        return (i >> 3, (i >> 2) & 1, (i & 3) + 1);
    }

    /// <summary>
    /// The key and SHIFT state that type <paramref name="c"/> in Family BASIC's normal (alphanumeric) mode, or (0, false) when no
    /// key types it. Letters are typed unshifted (they print as capitals); shifted digits give the symbols printed above them.
    /// </summary>
    public static (int Code, bool Shift) KeyForChar(char c)
    {
        if (c is >= 'a' and <= 'z') c = (char)(c - 32);
        if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return (Code(c.ToString()), false);
        return c switch
        {
            ' ' => (Space, false),
            '\r' or '\n' => (Return, false),
            '[' or ']' or '@' or ':' or ';' or '_' or '/' or '-' or '^' or '.' or ',' => (Code(c.ToString()), false),
            '¥' or '\\' => (Yen, false),
            '!' => (Code("1"), true), '"' => (Code("2"), true), '#' => (Code("3"), true), '$' => (Code("4"), true),
            '%' => (Code("5"), true), '&' => (Code("6"), true), '\'' => (Code("7"), true), '(' => (Code("8"), true),
            ')' => (Code("9"), true), '=' => (Code("-"), true), '+' => (Code(";"), true), '*' => (Code(":"), true),
            '<' => (Code(","), true), '>' => (Code("."), true), '?' => (Code("/"), true),
            _ => (0, false),
        };
    }

    /// <summary>
    /// Puts the held keys into a frame: codes go, in this order, to ZapperX, ZapperY, Paddle, PowerPad low, PowerPad high, Pad3
    /// and Pad4 (0 = none). None of these is used while the keyboard is the expansion device (the Famicom pads 3/4, light gun,
    /// paddle and mat need ports or adapters the keyboard setup doesn't have); Pad3/Pad4 come last because netplay's merge
    /// writes the third and fourth player's pad there. Invalid and repeated codes are ignored; past <see cref="MaxHeld"/> keys the
    /// modifiers (CTR, SHIFT, GRPH, KANA) are kept first, then the lowest codes, so the result doesn't depend on the order given.
    /// </summary>
    public static void SetKeys(ref PortInput p, ReadOnlySpan<int> codes)
    {
        Span<int> pick = stackalloc int[MaxHeld];
        int n = 0;
        for (int pass = 0; pass < 2 && n < MaxHeld; pass++)
            for (int code = 1; code <= KeyCount && n < MaxHeld; code++)
                if (IsModifier(code) == (pass == 0) && codes.Contains(code)) pick[n++] = code;
        for (int i = n; i < MaxHeld; i++) pick[i] = 0;
        p.ZapperX = (byte)pick[0]; p.ZapperY = (byte)pick[1]; p.Paddle = (byte)pick[2];
        p.PowerPad = (ushort)(pick[3] | pick[4] << 8); p.Pad3 = (byte)pick[5]; p.Pad4 = (byte)pick[6];
    }

    /// <summary>The key codes a frame carries (see <see cref="SetKeys"/>) into <paramref name="codes"/> (at least
    /// <see cref="MaxHeld"/> long); returns how many. Bytes that are not a valid code are skipped.</summary>
    public static int ReadKeys(in PortInput p, Span<int> codes)
    {
        Span<byte> slots = [p.ZapperX, p.ZapperY, p.Paddle, (byte)p.PowerPad, (byte)(p.PowerPad >> 8), p.Pad3, p.Pad4];
        int n = 0;
        foreach (byte b in slots)
            if (b is >= 1 and <= KeyCount && !codes[..n].Contains(b)) codes[n++] = b;
        return n;
    }

    /// <summary>Held keys: one nibble per row and column (index row * 2 + column), bit n = $4017 bit n+1.</summary>
    readonly byte[] _held = new byte[Rows * 2];
    int _row;
    bool _column, _enabled;

    /// <summary>The matrix is enabled ($4016 bit 2 last written as 1). The Data Recorder's input reads 0 while it is clear.</summary>
    public bool Enabled => _enabled;

    /// <summary>Takes the held keys from this frame's input (see <see cref="SetKeys"/>).</summary>
    public void Update(in PortInput p)
    {
        Array.Clear(_held);
        Span<int> codes = stackalloc int[MaxHeld];
        int n = ReadKeys(p, codes);
        for (int i = 0; i < n; i++)
        {
            int k = codes[i] - 1;
            _held[k >> 2] |= (byte)(1 << (k & 3));
        }
    }

    /// <summary>$4016 write as it reaches the expansion port (OUT0-OUT2).</summary>
    public void Write(byte value)
    {
        bool column = (value & 2) != 0;
        if ((value & 1) != 0) _row = 0;
        else if (_column && !column) _row = _row >= Rows ? 0 : _row + 1; // row Rows is the keyless tenth row
        _column = column;
        _enabled = (value & 4) != 0;
    }

    /// <summary>$4017 bits 1-4 for the selected row and column (no side effects: the matrix moves only on writes).</summary>
    public byte Read()
    {
        if (!_enabled) return 0;
        int i = _row * 2 + (_column ? 1 : 0);
        if ((uint)i >= (uint)_held.Length) return 0x1E; // the keyless tenth row (or a row number from a damaged state)
        return (byte)((~_held[i] & 0x0F) << 1);
    }
}
