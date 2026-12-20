using NesCore.Systems;
using static NesCore.Systems.HidKeys;

namespace CommodoreCore;

/// <summary>
/// The VIC-20's and the Commodore 64's keyboard: the same 66 keys in the same places (the Programmer's Reference Guides' keyboard
/// pictures), wired into an 8 x 8 matrix that the two machines scan through different chips (C64: CIA 1 port A drives the
/// columns, port B reads the rows; VIC-20: VIA 2 port B drives, port A reads) and in a different order (the guides' matrix
/// tables). RESTORE is not in the matrix: it pulls the NMI line (through a timer on the C64, directly through VIA 1's CA1 on the
/// VIC-20). SHIFT LOCK is a locking key wired in parallel with the left SHIFT.
/// <para>A key's bit in the input frame is <c>drive * 8 + sense</c> (the matrix line the machine drives low, then the line it
/// reads), so the machine's scan is a table lookup; RESTORE is bit 64, SHIFT LOCK 65.</para>
/// <para>Default PC keys are by position on a US keyboard: the keys left of 1 / right of 0 take the machine's keys in the same
/// places (← on `, + and - on - and =, £ on Insert, @ and * on [ and ], ↑ on Delete, : and ; on ; and ', = on \), RUN/STOP on
/// Escape, CTRL on Tab, C= on the left Ctrl, RESTORE on Page Up, CLR/HOME on Home, INST/DEL on Backspace; the PC's Up and Left
/// arrows press SHIFT with CRSR↓ / CRSR→ as the machines need.</para>
/// </summary>
public static class CbmKeyboard
{
    public const int Restore = 64, ShiftLock = 65;

    // (name, legend, shifted legend, x, y, width, characters, shifted characters, PC key, second PC key)
    readonly record struct K(string Name, string Label, string? Shifted, float X, float Y, float W, string Chars, string ShiftChars, int Host, int Host2 = 0);

    static readonly K[] Physical =
    [
        new("LeftArrow", "←", null, 0, 0, 1, "_", "", Grave),
        new("1", "1", "!", 1, 0, 1, "1", "!", D1), new("2", "2", "\"", 2, 0, 1, "2", "\"", D2), new("3", "3", "#", 3, 0, 1, "3", "#", D3),
        new("4", "4", "$", 4, 0, 1, "4", "$", D4), new("5", "5", "%", 5, 0, 1, "5", "%", D5), new("6", "6", "&", 6, 0, 1, "6", "&", D6),
        new("7", "7", "'", 7, 0, 1, "7", "'", D7), new("8", "8", "(", 8, 0, 1, "8", "(", D8), new("9", "9", ")", 9, 0, 1, "9", ")", D9),
        new("0", "0", null, 10, 0, 1, "0", "", D0), new("Plus", "+", null, 11, 0, 1, "+", "", Minus), new("Minus", "-", null, 12, 0, 1, "-", "", Equal),
        new("Pound", "£", null, 13, 0, 1, "", "", Insert), new("Home", "HOME", "CLR", 14, 0, 1, "", "", HidKeys.Home),
        new("Del", "DEL", "INST", 15, 0, 1, "\b", "", Backspace),
        new("Ctrl", "CTRL", null, 0, 1, 1.5f, "", "", Tab),
        new("Q", "Q", null, 1.5f, 1, 1, "Q", "", Q), new("W", "W", null, 2.5f, 1, 1, "W", "", W), new("E", "E", null, 3.5f, 1, 1, "E", "", E),
        new("R", "R", null, 4.5f, 1, 1, "R", "", R), new("T", "T", null, 5.5f, 1, 1, "T", "", T), new("Y", "Y", null, 6.5f, 1, 1, "Y", "", Y),
        new("U", "U", null, 7.5f, 1, 1, "U", "", U), new("I", "I", null, 8.5f, 1, 1, "I", "", I), new("O", "O", null, 9.5f, 1, 1, "O", "", O),
        new("P", "P", null, 10.5f, 1, 1, "P", "", P), new("At", "@", null, 11.5f, 1, 1, "@", "", LeftBracket),
        new("Asterisk", "*", null, 12.5f, 1, 1, "*", "", RightBracket), new("UpArrow", "↑", "π", 13.5f, 1, 1, "^", "", Delete),
        new("Restore", "RESTORE", null, 14.5f, 1, 1.5f, "", "", PageUp),
        new("RunStop", "RUN STOP", null, 0, 2, 1, "", "", Escape), new("ShiftLock", "SHIFT LOCK", null, 1, 2, 1, "", "", CapsLock),
        new("A", "A", null, 2, 2, 1, "A", "", A), new("S", "S", null, 3, 2, 1, "S", "", S), new("D", "D", null, 4, 2, 1, "D", "", D),
        new("F", "F", null, 5, 2, 1, "F", "", F), new("G", "G", null, 6, 2, 1, "G", "", G), new("H", "H", null, 7, 2, 1, "H", "", H),
        new("J", "J", null, 8, 2, 1, "J", "", J), new("K", "K", null, 9, 2, 1, "K", "", HidKeys.K), new("L", "L", null, 10, 2, 1, "L", "", L),
        new("Colon", ":", "[", 11, 2, 1, ":", "[", Semicolon), new("Semicolon", ";", "]", 12, 2, 1, ";", "]", Quote),
        new("Equals", "=", null, 13, 2, 1, "=", "", Backslash), new("Return", "RETURN", null, 14, 2, 2, "\n", "", Enter, KeypadEnter),
        new("Commodore", "C=", null, 0, 3, 1, "", "", LeftControl), new("LeftShift", "SHIFT", null, 1, 3, 1.5f, "", "", LeftShift),
        new("Z", "Z", null, 2.5f, 3, 1, "Z", "", Z), new("X", "X", null, 3.5f, 3, 1, "X", "", X), new("C", "C", null, 4.5f, 3, 1, "C", "", C),
        new("V", "V", null, 5.5f, 3, 1, "V", "", V), new("B", "B", null, 6.5f, 3, 1, "B", "", B), new("N", "N", null, 7.5f, 3, 1, "N", "", N),
        new("M", "M", null, 8.5f, 3, 1, "M", "", M), new("Comma", ",", "<", 9.5f, 3, 1, ",", "<", Comma), new("Period", ".", ">", 10.5f, 3, 1, ".", ">", Period),
        new("Slash", "/", "?", 11.5f, 3, 1, "/", "?", Slash), new("RightShift", "SHIFT", null, 12.5f, 3, 1.5f, "", "", RightShift),
        new("CursorDown", "CRSR ↓", "↑", 14, 3, 1, "", "", Down), new("CursorRight", "CRSR →", "←", 15, 3, 1, "", "", Right),
        new("Space", "", null, 3, 4, 9, " ", "", HidKeys.Space),
        new("F1", "F1", "F2", 17, 0, 1.5f, "", "", HidKeys.F1), new("F3", "F3", "F4", 17, 1, 1.5f, "", "", HidKeys.F3),
        new("F5", "F5", "F6", 17, 2, 1.5f, "", "", HidKeys.F5), new("F7", "F7", "F8", 17, 3, 1.5f, "", "", HidKeys.F7),
    ];

    // The C64 matrix (Programmer's Reference Guide): column = CIA 1 PA bit driven low, row = CIA 1 PB bit read.
    static readonly string[,] C64Matrix =
    {
        { "Del", "Return", "CursorRight", "F7", "F1", "F3", "F5", "CursorDown" },
        { "3", "W", "A", "4", "Z", "S", "E", "LeftShift" },
        { "5", "R", "D", "6", "C", "F", "T", "X" },
        { "7", "Y", "G", "8", "B", "H", "U", "V" },
        { "9", "I", "J", "0", "M", "K", "O", "N" },
        { "Plus", "P", "L", "Minus", "Period", "Colon", "At", "Comma" },
        { "Pound", "Asterisk", "Semicolon", "Home", "RightShift", "Equals", "UpArrow", "Slash" },
        { "1", "LeftArrow", "Ctrl", "2", "Space", "Commodore", "Q", "RunStop" },
    };

    // The VIC-20 matrix (VIC-20 Programmer's Reference Guide): column = VIA 2 PB bit driven low (9120h), row = VIA 2 PA bit
    // read (9121h). The KERNAL's key number (C5h / CBh) is row * 8 + column.
    static readonly string[,] Vic20Matrix =
    {
        { "1", "3", "5", "7", "9", "Plus", "Pound", "Del" },
        { "LeftArrow", "W", "R", "Y", "I", "P", "Asterisk", "Return" },
        { "Ctrl", "A", "D", "G", "J", "L", "Semicolon", "CursorRight" },
        { "RunStop", "LeftShift", "X", "V", "N", "Comma", "Slash", "CursorDown" },
        { "Space", "Z", "C", "B", "M", "Period", "RightShift", "F1" },
        { "Commodore", "S", "F", "H", "K", "Colon", "Equals", "F3" },
        { "Q", "E", "T", "U", "O", "At", "UpArrow", "F5" },
        { "2", "4", "6", "8", "0", "Minus", "Home", "F7" },
    };

    /// <summary>The C64's keyboard device (frame bytes 12-20).</summary>
    public static readonly InputKeyboard C64 = Build("Commodore 64 keyboard", C64Matrix);
    /// <summary>The VIC-20's keyboard device (frame bytes 12-20).</summary>
    public static readonly InputKeyboard Vic20 = Build("VIC-20 keyboard", Vic20Matrix);

    /// <summary>The frame byte the keyboard starts at.</summary>
    public const int Offset = 12;

    static InputKeyboard Build(string name, string[,] matrix)
    {
        var bitOf = new Dictionary<string, int> { ["Restore"] = Restore, ["ShiftLock"] = ShiftLock };
        for (int d = 0; d < 8; d++)
            for (int s = 0; s < 8; s++) bitOf[matrix[d, s]] = d * 8 + s;
        var keys = new List<KeyboardKey>();
        foreach (var k in Physical)
        {
            var key = new KeyboardKey(k.Name, k.Label, bitOf[k.Name], k.X, k.Y, k.W)
            {
                Shifted = k.Shifted, Chars = k.Chars, ShiftChars = k.ShiftChars, Host = k.Host, Host2 = k.Host2,
                Role = k.Name switch { "LeftShift" or "RightShift" or "ShiftLock" => KeyRole.Shift, "Ctrl" => KeyRole.Control, "Commodore" => KeyRole.Meta, _ => KeyRole.None },
                Locking = k.Name == "ShiftLock",
                // the PC's Up / Left arrows: SHIFT with CRSR down / right (the right SHIFT, so the left one stays free for the PC's shift)
                MoreHosts = k.Name switch { "RightShift" => [Up, Left], "CursorDown" => [Up], "CursorRight" => [Left], _ => [] },
            };
            keys.Add(key);
        }
        return new InputKeyboard(name, Offset, keys);
    }

    /// <summary>The rows (sense lines) pulled low when the machine drives the columns in <paramref name="drive"/> low (bit = 0
    /// means driven), with the keys of <paramref name="keys"/> held: active-low, as the port reads it. Keys connect a drive line
    /// to a sense line; several keys held at once can connect more lines through each other (ghosting) — the real matrix has no
    /// diodes, but programs rarely rely on it, so only direct connections are modelled (documented as a simplification).</summary>
    public static byte Sense(ReadOnlySpan<byte> keys, byte drive)
    {
        int low = 0;
        for (int d = 0; d < 8; d++)
        {
            if ((drive & (1 << d)) != 0) continue;
            low |= keys[d];
        }
        return (byte)~low;
    }

    /// <summary>The columns pulled low when the rows in <paramref name="drive"/> are driven low (reading the matrix backwards,
    /// as some games do to detect any key).</summary>
    public static byte SenseReverse(ReadOnlySpan<byte> keys, byte drive)
    {
        int low = 0;
        for (int d = 0; d < 8; d++)
            if ((keys[d] & ~drive & 0xFF) != 0) low |= 1 << d;
        return (byte)~low;
    }
}
