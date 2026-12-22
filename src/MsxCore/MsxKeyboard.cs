using NesCore.Systems;
using static NesCore.Systems.HidKeys;

namespace MsxCore;

/// <summary>
/// The MSX keyboard: the 11 x 8 matrix the PPI scans (port C bits 0-3 select the row, port B reads its eight keys, 0 = pressed),
/// in the two layouts of the MSX Technical Handbook's keyboard matrix tables: the international one (Europe, USA) and the
/// Japanese JIS one, which differ in the punctuation keys of rows 1 and 2 only. Rows 9 and 10 are the numeric keypad.
/// <para>A key's bit in the input frame is <c>row * 8 + column</c>, so the PPI's read is a byte copy (frame bytes 12-22).</para>
/// <para>Default PC keys are by position on a US keyboard; GRAPH is the left Alt, CODE / KANA the right Alt, STOP is F8 (and
/// End), SELECT is F7, the international layout's dead-accent key is the ISO key left of Z.</para>
/// </summary>
public static class MsxKeyboard
{
    /// <summary>The frame byte the keyboard starts at.</summary>
    public const int Offset = 12;
    /// <summary>Rows of the matrix.</summary>
    public const int Rows = 11;

    public const int Shift = 6 * 8 + 0, Ctrl = 6 * 8 + 1, Graph = 6 * 8 + 2, Caps = 6 * 8 + 3, Code = 6 * 8 + 4;
    public const int Stop = 7 * 8 + 4, Return = 7 * 8 + 7, Space = 8 * 8 + 0;
    public const int Left = 8 * 8 + 4, Up = 8 * 8 + 5, Down = 8 * 8 + 6, Right = 8 * 8 + 7;

    // (name, legend, shifted legend, x, y, width, characters, shifted characters, bit, PC key, second PC key)
    readonly record struct K(string Name, string Label, string? Shifted, float X, float Y, float W, string Chars, string ShiftChars, int Bit, int Host, int Host2 = 0);

    static int B(int row, int col) => row * 8 + col;

    // keys that are the same on both layouts
    static IEnumerable<K> Common()
    {
        // function row
        for (int i = 0; i < 5; i++)
            yield return new($"F{i + 1}", $"F{i + 1}", $"F{i + 6}", i * 1.5f, 0, 1.5f, "", "", i < 3 ? B(6, 5 + i) : B(7, i - 3), HidKeys.F1 + i);
        yield return new("Select", "SELECT", null, 8, 0, 1.5f, "", "", B(7, 6), F7);
        yield return new("Stop", "STOP", null, 9.5f, 0, 1.5f, "", "", B(7, 4), F8, End);
        yield return new("Home", "HOME", "CLS", 11.5f, 0, 1.2f, "", "", B(8, 1), HidKeys.Home);
        yield return new("Ins", "INS", null, 12.7f, 0, 1.2f, "", "", B(8, 2), Insert);
        yield return new("Del", "DEL", null, 13.9f, 0, 1.2f, "\u007F", "", B(8, 3), Delete);
        // main block
        yield return new("Esc", "ESC", null, 0, 1, 1, "\u001B", "", B(7, 2), Escape);
        yield return new("Bs", "BS", null, 14, 1, 1, "\b", "", B(7, 5), Backspace);
        yield return new("Tab", "TAB", null, 0, 2, 1.5f, "\t", "", B(7, 3), HidKeys.Tab);
        yield return new("Return", "RETURN", null, 13.5f, 2, 1.5f, "\n", "", B(7, 7), Enter, KeypadEnter);
        yield return new("Ctrl", "CTRL", null, 0, 3, 1.75f, "", "", B(6, 1), LeftControl, RightControl);
        yield return new("LeftShift", "SHIFT", null, 0, 4, 2.25f, "", "", B(6, 0), LeftShift);
        yield return new("RightShift", "SHIFT", null, 13.25f, 4, 1.75f, "", "", B(6, 0) + 0x100, RightShift); // fixed up below
        yield return new("Caps", "CAPS", null, 1, 5, 1.5f, "", "", B(6, 3), CapsLock);
        yield return new("Graph", "GRAPH", null, 2.5f, 5, 1.5f, "", "", B(6, 2), LeftAlt);
        yield return new("Space", "", null, 4, 5, 7, " ", "", B(8, 0), HidKeys.Space);
        yield return new("Code", "CODE", null, 11, 5, 1.5f, "", "", B(6, 4), RightAlt);
        // letters (rows 2-5 of the matrix: A, B at row 2 bits 6-7, C-J row 3, K-R row 4, S-Z row 5)
        string top = "QWERTYUIOP", mid = "ASDFGHJKL", bot = "ZXCVBNM";
        for (int i = 0; i < top.Length; i++) yield return Letter(top[i], 1.5f + i, 2);
        for (int i = 0; i < mid.Length; i++) yield return Letter(mid[i], 1.75f + i, 3);
        for (int i = 0; i < bot.Length; i++) yield return Letter(bot[i], 2.25f + i, 4);
        // the cursor keys
        yield return new("Up", "↑", null, 16.5f, 4, 1, "", "", B(8, 5), HidKeys.Up);
        yield return new("Left", "←", null, 15.5f, 5, 1, "", "", B(8, 4), HidKeys.Left);
        yield return new("Down", "↓", null, 16.5f, 5, 1, "", "", B(8, 6), HidKeys.Down);
        yield return new("Right", "→", null, 17.5f, 5, 1, "", "", B(8, 7), HidKeys.Right);
        // the keypad (rows 9 and 10)
        (string n, string l, int bit, int host, float x, float y)[] pad =
        [
            ("Pad7", "7", B(10, 2), Keypad7, 19, 1), ("Pad8", "8", B(10, 3), Keypad8, 20, 1), ("Pad9", "9", B(10, 4), Keypad9, 21, 1), ("PadMinus", "-", B(10, 5), KeypadMinus, 22, 1),
            ("Pad4", "4", B(9, 7), Keypad4, 19, 2), ("Pad5", "5", B(10, 0), Keypad5, 20, 2), ("Pad6", "6", B(10, 1), Keypad6, 21, 2), ("PadComma", ",", B(10, 6), KeypadComma, 22, 2),
            ("Pad1", "1", B(9, 4), Keypad1, 19, 3), ("Pad2", "2", B(9, 5), Keypad2, 20, 3), ("Pad3", "3", B(9, 6), Keypad3, 21, 3), ("PadPeriod", ".", B(10, 7), KeypadPeriod, 22, 3),
            ("Pad0", "0", B(9, 3), Keypad0, 19, 4), ("PadSlash", "/", B(9, 2), KeypadDivide, 20, 4), ("PadAsterisk", "*", B(9, 0), KeypadMultiply, 21, 4), ("PadPlus", "+", B(9, 1), KeypadPlus, 22, 4),
        ];
        foreach (var (n, l, bit, host, x, y) in pad) yield return new(n, l, null, x, y, 1, "", "", bit, host);
    }

    static K Letter(char c, float x, float y)
    {
        int i = c - 'A';
        int bit = i < 2 ? B(2, 6 + i) : B(3 + (i - 2) / 8, (i - 2) % 8);
        return new(c.ToString(), c.ToString(), null, x, y, 1, char.ToLowerInvariant(c).ToString(), c.ToString(), bit, HidKeys.A + i);
    }

    // the digit row and punctuation: (legend, shifted, row, column, x, y, PC key)
    static IEnumerable<K> Punctuation(bool japan)
    {
        string digitsShift = japan ? "\0!\"#$%&'()" : ")!@#$%^&*(";
        for (int d = 0; d <= 9; d++)
        {
            int bit = d < 8 ? B(0, d) : B(1, d - 8);
            float x = d == 0 ? 10 : d;
            string sh = digitsShift[d] == '\0' ? "" : digitsShift[d].ToString();
            string ds = ((char)('0' + d)).ToString();
            yield return new(ds, ds, sh.Length == 0 ? null : sh, x, 1, 1, ds, sh, bit, d == 0 ? D0 : D1 + d - 1);
        }
        (string name, string ch, string sh, int bit, float x, float y, int host)[] p = japan
            ?
            [
                ("Minus", "-", "=", B(1, 2), 11, 1, HidKeys.Minus), ("Caret", "^", "~", B(1, 3), 12, 1, Equal), ("Yen", "¥", "|", B(1, 4), 13, 1, International3),
                ("At", "@", "`", B(1, 5), 11.5f, 2, LeftBracket), ("LeftBracket", "[", "{", B(1, 6), 12.5f, 2, RightBracket),
                ("Semicolon", ";", "+", B(1, 7), 10.75f, 3, HidKeys.Semicolon), ("Colon", ":", "*", B(2, 0), 11.75f, 3, Quote), ("RightBracket", "]", "}", B(2, 1), 12.75f, 3, HidKeys.Backslash),
                ("Comma", ",", "<", B(2, 2), 9.25f, 4, HidKeys.Comma), ("Period", ".", ">", B(2, 3), 10.25f, 4, HidKeys.Period), ("Slash", "/", "?", B(2, 4), 11.25f, 4, HidKeys.Slash),
                ("Underscore", "_", null!, B(2, 5), 12.25f, 4, International1),
            ]
            :
            [
                ("Minus", "-", "_", B(1, 2), 11, 1, HidKeys.Minus), ("Equals", "=", "+", B(1, 3), 12, 1, Equal), ("Backslash", "\\", "|", B(1, 4), 13, 1, HidKeys.Backslash),
                ("LeftBracket", "[", "{", B(1, 5), 11.5f, 2, LeftBracket), ("RightBracket", "]", "}", B(1, 6), 12.5f, 2, RightBracket),
                ("Semicolon", ";", ":", B(1, 7), 10.75f, 3, HidKeys.Semicolon), ("Quote", "'", "\"", B(2, 0), 11.75f, 3, Quote), ("Grave", "`", "~", B(2, 1), 12.75f, 3, HidKeys.Grave),
                ("Comma", ",", "<", B(2, 2), 9.25f, 4, HidKeys.Comma), ("Period", ".", ">", B(2, 3), 10.25f, 4, HidKeys.Period), ("Slash", "/", "?", B(2, 4), 11.25f, 4, HidKeys.Slash),
                ("Accent", "DEAD", null!, B(2, 5), 12.25f, 4, NonUsBackslash),
            ];
        foreach (var (name, ch, sh, bit, x, y, host) in p)
            yield return new(name, name == "Accent" ? "´" : ch, sh, x, y, 1, name == "Accent" ? "" : ch, sh ?? "", bit, host);
    }

    /// <summary>The international keyboard (MSX machines of Europe and the USA).</summary>
    public static readonly InputKeyboard International = Build("MSX keyboard", false);
    /// <summary>The Japanese (JIS) keyboard.</summary>
    public static readonly InputKeyboard Japanese = Build("MSX keyboard (Japanese)", true);

    /// <summary>The keyboard of a region.</summary>
    public static InputKeyboard For(MsxRegion region) => region == MsxRegion.Japan ? Japanese : International;

    static InputKeyboard Build(string name, bool japan)
    {
        var keys = new List<KeyboardKey>();
        foreach (var k in Common().Concat(Punctuation(japan)))
        {
            // the matrix has one SHIFT: the right shift key is drawn and bound, but presses it through the left one's bit
            if (k.Name == "RightShift") continue;
            keys.Add(new KeyboardKey(k.Name, k.Label, k.Bit, k.X, k.Y, k.W)
            {
                Shifted = k.Shifted, Chars = k.Chars, ShiftChars = k.ShiftChars, Host = k.Host, Host2 = k.Name == "LeftShift" ? RightShift : k.Host2,
                Role = k.Name switch { "LeftShift" => KeyRole.Shift, "Ctrl" => KeyRole.Control, "Graph" => KeyRole.Alt, "Code" => KeyRole.Meta, _ => KeyRole.None },
            });
        }
        return new InputKeyboard(name, Offset, keys);
    }
}
