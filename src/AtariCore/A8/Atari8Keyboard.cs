using NesCore.Systems;
using static NesCore.Systems.HidKeys;

namespace AtariCore;

/// <summary>
/// The 400/800/XL/XE keyboard: the 57 keys of the scan matrix with the key codes POKEY latches into KBCODE (Altirra Hardware
/// Reference Manual, table 11), placed as on the 800XL; Shift, Control and Break (which POKEY sees apart from the matrix); and
/// the console keys Start, Select, Option (read through CONSOL), Reset (the reset line) and Help (an XL key code).
/// <para>A key's bit in the input frame is its key code (0-63); Shift is bit 64, Control 65, Break 66, Start 67, Select 68,
/// Option 69, Reset 70.</para>
/// <para>Default PC keys are by position on a US keyboard: Esc, the digits, &lt; and &gt; on - and =, Back S on Backspace, Tab,
/// the letters, - and = on [ and ], Return, Control on the left Ctrl, ; + * on ; ' \, Caps on Caps Lock, the Atari (inverse)
/// key on End, Break on F7, Help on F6, Start / Select / Option on F4 / F3 / F2, Reset on F5. The PC's arrows press Control with
/// - = + * (the Atari's arrow keys).</para>
/// </summary>
public static class Atari8Keyboard
{
    public const int Shift = 64, Control = 65, Break = 66, Start = 67, Select = 68, Option = 69, Reset = 70;
    public const int Offset = 12;

    readonly record struct K(string Name, string Label, string? Shifted, int Code, float X, float Y, float W, string Chars, string ShiftChars, int Host, int Host2 = 0);

    static readonly K[] Physical =
    [
        new("Esc", "ESC", null, 0x1C, 0, 0, 1, "\u001b", "", Escape),
        new("1", "1", "!", 0x1F, 1, 0, 1, "1", "!", D1), new("2", "2", "\"", 0x1E, 2, 0, 1, "2", "\"", D2), new("3", "3", "#", 0x1A, 3, 0, 1, "3", "#", D3),
        new("4", "4", "$", 0x18, 4, 0, 1, "4", "$", D4), new("5", "5", "%", 0x1D, 5, 0, 1, "5", "%", D5), new("6", "6", "&", 0x1B, 6, 0, 1, "6", "&", D6),
        new("7", "7", "'", 0x33, 7, 0, 1, "7", "'", D7), new("8", "8", "@", 0x35, 8, 0, 1, "8", "@", D8), new("9", "9", "(", 0x30, 9, 0, 1, "9", "(", D9),
        new("0", "0", ")", 0x32, 10, 0, 1, "0", ")", D0), new("Less", "<", "CLEAR", 0x36, 11, 0, 1, "<", "", Minus), new("Greater", ">", "INSERT", 0x37, 12, 0, 1, ">", "", Equal),
        new("BackSpace", "BACK S", "DELETE", 0x34, 13, 0, 1.5f, "\b", "", Backspace),
        new("Break", "BREAK", null, Break, 14.5f, 0, 1, "", "", F7),
        new("Tab", "TAB", null, 0x2C, 0, 1, 1.5f, "\t", "", HidKeys.Tab),
        new("Q", "Q", null, 0x2F, 1.5f, 1, 1, "Qq", "", Q), new("W", "W", null, 0x2E, 2.5f, 1, 1, "Ww", "", W), new("E", "E", null, 0x2A, 3.5f, 1, 1, "Ee", "", E),
        new("R", "R", null, 0x28, 4.5f, 1, 1, "Rr", "", R), new("T", "T", null, 0x2D, 5.5f, 1, 1, "Tt", "", T), new("Y", "Y", null, 0x2B, 6.5f, 1, 1, "Yy", "", Y),
        new("U", "U", null, 0x0B, 7.5f, 1, 1, "Uu", "", U), new("I", "I", null, 0x0D, 8.5f, 1, 1, "Ii", "", I), new("O", "O", null, 0x08, 9.5f, 1, 1, "Oo", "", O),
        new("P", "P", null, 0x0A, 10.5f, 1, 1, "Pp", "", P), new("Minus", "-", "_", 0x0E, 11.5f, 1, 1, "-", "_", LeftBracket),
        new("Equals", "=", "|", 0x0F, 12.5f, 1, 1, "=", "|", RightBracket), new("Return", "RETURN", null, 0x0C, 13.5f, 1, 2, "\n", "", Enter, KeypadEnter),
        new("Control", "CONTROL", null, Control, 0, 2, 1.75f, "", "", LeftControl),
        new("A", "A", null, 0x3F, 1.75f, 2, 1, "Aa", "", A), new("S", "S", null, 0x3E, 2.75f, 2, 1, "Ss", "", S), new("D", "D", null, 0x3A, 3.75f, 2, 1, "Dd", "", D),
        new("F", "F", null, 0x38, 4.75f, 2, 1, "Ff", "", F), new("G", "G", null, 0x3D, 5.75f, 2, 1, "Gg", "", G), new("H", "H", null, 0x39, 6.75f, 2, 1, "Hh", "", H),
        new("J", "J", null, 0x01, 7.75f, 2, 1, "Jj", "", J), new("K", "K", null, 0x05, 8.75f, 2, 1, "Kk", "", HidKeys.K), new("L", "L", null, 0x00, 9.75f, 2, 1, "Ll", "", L),
        new("Semicolon", ";", ":", 0x02, 10.75f, 2, 1, ";", ":", Semicolon), new("Plus", "+", "\\", 0x06, 11.75f, 2, 1, "+", "\\", Quote),
        new("Asterisk", "*", "^", 0x07, 12.75f, 2, 1, "*", "^", Backslash), new("Caps", "CAPS", null, 0x3C, 13.75f, 2, 1.25f, "", "", CapsLock),
        new("Shift", "SHIFT", null, Shift, 0, 3, 2.25f, "", "", LeftShift, RightShift),
        new("Z", "Z", null, 0x17, 2.25f, 3, 1, "Zz", "", Z), new("X", "X", null, 0x16, 3.25f, 3, 1, "Xx", "", X), new("C", "C", null, 0x12, 4.25f, 3, 1, "Cc", "", C),
        new("V", "V", null, 0x10, 5.25f, 3, 1, "Vv", "", V), new("B", "B", null, 0x15, 6.25f, 3, 1, "Bb", "", B), new("N", "N", null, 0x23, 7.25f, 3, 1, "Nn", "", N),
        new("M", "M", null, 0x25, 8.25f, 3, 1, "Mm", "", M), new("Comma", ",", "[", 0x20, 9.25f, 3, 1, ",", "[", Comma), new("Period", ".", "]", 0x22, 10.25f, 3, 1, ".", "]", Period),
        new("Slash", "/", "?", 0x26, 11.25f, 3, 1, "/", "?", Slash), new("Inverse", "ATARI", null, 0x27, 12.25f, 3, 1.5f, "", "", End),
        new("Space", "", null, 0x21, 2.75f, 4, 9, " ", "", HidKeys.Space),
        new("Reset", "RESET", null, Reset, 16, 0, 1.5f, "", "", F5), new("Option", "OPTION", null, Option, 16, 1, 1.5f, "", "", F2),
        new("Select", "SELECT", null, Select, 16, 2, 1.5f, "", "", F3), new("Start", "START", null, Start, 16, 3, 1.5f, "", "", F4),
        new("Help", "HELP", null, 0x11, 16, 4, 1.5f, "", "", F6),
    ];

    static InputKeyboard? _keyboard;
    public static InputKeyboard Keyboard => _keyboard ??= Build();

    static InputKeyboard Build()
    {
        var keys = new List<KeyboardKey>();
        foreach (var k in Physical)
            keys.Add(new KeyboardKey(k.Name, k.Label, k.Code, k.X, k.Y, k.W)
            {
                Shifted = k.Shifted, Chars = k.Chars, ShiftChars = k.ShiftChars, Host = k.Host, Host2 = k.Host2,
                Role = k.Name switch { "Shift" => KeyRole.Shift, "Control" => KeyRole.Control, "Inverse" => KeyRole.Meta, _ => KeyRole.None },
                // the PC's arrows: Control with the Atari's arrow keys (- = + *)
                MoreHosts = k.Name switch
                {
                    "Control" => [Up, Down, Left, Right],
                    "Minus" => [Up], "Equals" => [Down], "Plus" => [Left], "Asterisk" => [Right],
                    _ => [],
                },
            });
        return new InputKeyboard("Keyboard", Offset, keys) { TypeHoldFrames = 3, TypeGapFrames = 3, TypeLineFrames = 12 };
    }

    /// <summary>The ATASCII character a key code gives (bits 0-5 the key, bit 6 Shift, bit 7 Control), before Caps / inverse;
    /// -1 for keys that are not characters (Caps, the Atari key, Help, Control-1 ...).</summary>
    public static int Atascii(int code)
    {
        int key = code & 0x3F;
        bool shift = (code & 0x40) != 0, ctrl = (code & 0x80) != 0;
        var k = Array.Find(Physical, p => p.Code == key && p.Code < 64);
        if (k.Name == null) return -1;
        string n = k.Name;
        if (n.Length == 1 && char.IsLetter(n[0]))
        {
            if (ctrl) return n[0] - 'A' + 1;
            return shift ? n[0] : char.ToLowerInvariant(n[0]);
        }
        if (ctrl)
            return n switch
            {
                "Less" => 0x7D, "Greater" => 0xFF, "BackSpace" => 0xFE, "Esc" => 0x1B, "Tab" => 0x9E, "Return" => 0x9B,
                "Minus" => 0x1C, "Equals" => 0x1D, "Plus" => 0x1E, "Asterisk" => 0x1F, "Comma" => 0x00, "Period" => 0x60,
                "Semicolon" => 0x7B, "Space" => 0x20, "2" => 0xFD, _ => -1,
            };
        if (shift)
            return n switch
            {
                "Less" => 0x7D, "Greater" => 0x9D, "BackSpace" => 0x9C, "Esc" => 0x1B, "Tab" => 0x9F, "Return" => 0x9B, "Space" => 0x20,
                _ => k.ShiftChars.Length > 0 ? k.ShiftChars[0] : -1,
            };
        return n switch
        {
            "BackSpace" => 0x7E, "Esc" => 0x1B, "Tab" => 0x7F, "Return" => 0x9B,
            _ => k.Chars.Length > 0 && k.Chars[0] >= 0x20 ? k.Chars[0] : -1,
        };
    }
}
