using NesCore.Systems;
using static NesCore.Systems.HidKeys;

namespace FmTownsCore;

/// <summary>
/// The FM Towns JIS keyboard: the keys of the JIS layout with the Towns' extra keys (PF1-PF20 are cut to the ten on the top row
/// here, plus 実行 / 取消 and the kana / kanji keys). A key's bit in the input frame is its key code ("key address"), the 7-bit
/// value the keyboard sends after the event byte (FM TOWNS Technical Databook 7.1). The codes follow the FM-series layout: Escape
/// 01h, the digit row from 02h, the Q row from 10h, the A row from 1Eh, the Z row from 2Ah, space 35h, the keypad from 36h, the
/// editing and cursor keys from 48h, the modifiers from 52h, the function keys from 5Dh. The Databook's key address diagram is
/// not in the public translation; typing at MS-DOS 6.2's prompt checked the main block, the cursor keys (they send the FMR
/// control codes 1Ch-1Fh), Home, PF1 / PF3 (DOS's F1 / F3), CAPS and カタカナ (docs/cleanroom/FMTOWNS.md); the rest is unverified.
/// </summary>
public static class TownsKeyboard
{
    /// <summary>The frame byte the keyboard starts at.</summary>
    public const int Offset = 12;
    public const int Ctrl = 0x52, Shift = 0x53;

    readonly record struct K(string Name, string Label, string? Shifted, int Code, float X, float Y, float W, string Chars, string ShiftChars, int Host, int Host2 = 0);

    static readonly K[] Keys =
    [
        new("Esc", "ESC", null, 0x01, 0, 0, 1, "", "", Escape),
        new("1", "1", "!", 0x02, 1, 0, 1, "1", "!", D1), new("2", "2", "\"", 0x03, 2, 0, 1, "2", "\"", D2),
        new("3", "3", "#", 0x04, 3, 0, 1, "3", "#", D3), new("4", "4", "$", 0x05, 4, 0, 1, "4", "$", D4),
        new("5", "5", "%", 0x06, 5, 0, 1, "5", "%", D5), new("6", "6", "&", 0x07, 6, 0, 1, "6", "&", D6),
        new("7", "7", "'", 0x08, 7, 0, 1, "7", "'", D7), new("8", "8", "(", 0x09, 8, 0, 1, "8", "(", D8),
        new("9", "9", ")", 0x0A, 9, 0, 1, "9", ")", D9), new("0", "0", null, 0x0B, 10, 0, 1, "0", "", D0),
        new("Minus", "-", "=", 0x0C, 11, 0, 1, "-", "=", Minus), new("Caret", "^", "~", 0x0D, 12, 0, 1, "^", "~", Equal),
        new("Yen", "¥", "|", 0x0E, 13, 0, 1, "\\", "|", International3), new("BS", "BS", null, 0x0F, 14, 0, 1, "\b", "", Backspace),
        new("Tab", "TAB", null, 0x10, 0, 1, 1.5f, "\t", "", HidKeys.Tab),
        new("Q", "Q", null, 0x11, 1.5f, 1, 1, "q", "Q", Q), new("W", "W", null, 0x12, 2.5f, 1, 1, "w", "W", W),
        new("E", "E", null, 0x13, 3.5f, 1, 1, "e", "E", E), new("R", "R", null, 0x14, 4.5f, 1, 1, "r", "R", R),
        new("T", "T", null, 0x15, 5.5f, 1, 1, "t", "T", T), new("Y", "Y", null, 0x16, 6.5f, 1, 1, "y", "Y", Y),
        new("U", "U", null, 0x17, 7.5f, 1, 1, "u", "U", U), new("I", "I", null, 0x18, 8.5f, 1, 1, "i", "I", I),
        new("O", "O", null, 0x19, 9.5f, 1, 1, "o", "O", O), new("P", "P", null, 0x1A, 10.5f, 1, 1, "p", "P", P),
        new("At", "@", "`", 0x1B, 11.5f, 1, 1, "@", "`", LeftBracket), new("LeftBracket", "[", "{", 0x1C, 12.5f, 1, 1, "[", "{", RightBracket),
        new("Return", "RETURN", null, 0x1D, 13.5f, 1, 1.5f, "\n", "", Enter),
        new("A", "A", null, 0x1E, 1.75f, 2, 1, "a", "A", A), new("S", "S", null, 0x1F, 2.75f, 2, 1, "s", "S", S),
        new("D", "D", null, 0x20, 3.75f, 2, 1, "d", "D", D), new("F", "F", null, 0x21, 4.75f, 2, 1, "f", "F", F),
        new("G", "G", null, 0x22, 5.75f, 2, 1, "g", "G", G), new("H", "H", null, 0x23, 6.75f, 2, 1, "h", "H", H),
        new("J", "J", null, 0x24, 7.75f, 2, 1, "j", "J", J), new("K", "K", null, 0x25, 8.75f, 2, 1, "k", "K", HidKeys.K),
        new("L", "L", null, 0x26, 9.75f, 2, 1, "l", "L", L), new("Semicolon", ";", "+", 0x27, 10.75f, 2, 1, ";", "+", Semicolon),
        new("Colon", ":", "*", 0x28, 11.75f, 2, 1, ":", "*", Quote), new("RightBracket", "]", "}", 0x29, 12.75f, 2, 1, "]", "}", NonUsHash, Backslash),
        new("Z", "Z", null, 0x2A, 2.25f, 3, 1, "z", "Z", Z), new("X", "X", null, 0x2B, 3.25f, 3, 1, "x", "X", X),
        new("C", "C", null, 0x2C, 4.25f, 3, 1, "c", "C", C), new("V", "V", null, 0x2D, 5.25f, 3, 1, "v", "V", V),
        new("B", "B", null, 0x2E, 6.25f, 3, 1, "b", "B", B), new("N", "N", null, 0x2F, 7.25f, 3, 1, "n", "N", N),
        new("M", "M", null, 0x30, 8.25f, 3, 1, "m", "M", M), new("Comma", ",", "<", 0x31, 9.25f, 3, 1, ",", "<", Comma),
        new("Period", ".", ">", 0x32, 10.25f, 3, 1, ".", ">", Period), new("Slash", "/", "?", 0x33, 11.25f, 3, 1, "/", "?", Slash),
        new("Ro", "_", null, 0x34, 12.25f, 3, 1, "_", "", International1, Grave),
        new("Space", "", null, 0x35, 4, 4, 6, " ", "", HidKeys.Space),
        new("KpMultiply", "*", null, 0x36, 21, 0, 1, "*", "", KeypadMultiply), new("KpDivide", "/", null, 0x37, 20, 0, 1, "/", "", KeypadDivide),
        new("KpPlus", "+", null, 0x38, 23, 1, 1, "+", "", KeypadPlus), new("KpMinus", "-", null, 0x39, 22, 0, 1, "-", "", KeypadMinus),
        new("Kp7", "7", null, 0x3A, 20, 1, 1, "7", "", Keypad7), new("Kp8", "8", null, 0x3B, 21, 1, 1, "8", "", Keypad8),
        new("Kp9", "9", null, 0x3C, 22, 1, 1, "9", "", Keypad9), new("KpEqual", "=", null, 0x3D, 23, 0, 1, "=", "", KeypadEqual),
        new("Kp4", "4", null, 0x3E, 20, 2, 1, "4", "", Keypad4), new("Kp5", "5", null, 0x3F, 21, 2, 1, "5", "", Keypad5),
        new("Kp6", "6", null, 0x40, 22, 2, 1, "6", "", Keypad6),
        new("Kp1", "1", null, 0x42, 20, 3, 1, "1", "", Keypad1), new("Kp2", "2", null, 0x43, 21, 3, 1, "2", "", Keypad2),
        new("Kp3", "3", null, 0x44, 22, 3, 1, "3", "", Keypad3), new("KpEnter", "ENTER", null, 0x45, 23, 2, 1, "", "", KeypadEnter),
        new("Kp0", "0", null, 0x46, 20, 4, 1, "0", "", Keypad0), new("KpPeriod", ".", null, 0x47, 22, 4, 1, ".", "", KeypadPeriod),
        new("Ins", "INS", null, 0x48, 16, 1, 1, "", "", Insert), new("Del", "DEL", null, 0x4B, 17, 1, 1, "", "", Delete),
        new("Up", "↑", null, 0x4D, 17, 3, 1, "", "", HidKeys.Up), new("Home", "HOME", null, 0x4E, 16, 0, 1, "", "", HidKeys.Home),
        new("Left", "←", null, 0x4F, 16, 4, 1, "", "", HidKeys.Left), new("Down", "↓", null, 0x50, 17, 4, 1, "", "", HidKeys.Down),
        new("Right", "→", null, 0x51, 18, 4, 1, "", "", HidKeys.Right),
        new("Ctrl", "CTRL", null, Ctrl, 0, 2, 1.75f, "", "", LeftControl, RightControl),
        new("Shift", "SHIFT", null, Shift, 0, 3, 2.25f, "", "", LeftShift, RightShift),
        new("Caps", "CAPS", null, 0x55, 0, 4, 1, "", "", CapsLock),
        new("Hiragana", "ひらがな", null, 0x56, 12, 4, 1, "", "", International2),
        new("Muhenkan", "無変換", null, 0x57, 2.5f, 4, 1.5f, "", "", International5, LeftAlt),
        new("Henkan", "変換", null, 0x58, 10, 4, 1, "", "", International4, RightAlt),
        new("Kanji", "漢字", null, 0x59, 1, 4, 1.5f, "", "", 0),
        new("Katakana", "カタカナ", null, 0x5A, 13, 4, 1, "", "", 0),
        new("Execute", "実行", null, 0x73, 18, 0, 1, "", "", End),
        new("Cancel", "取消", null, 0x72, 18, 1, 1, "", "", PageDown),
        new("F1", "PF1", null, 0x5D, 1, -1.25f, 1, "", "", HidKeys.F1), new("F2", "PF2", null, 0x5E, 2, -1.25f, 1, "", "", HidKeys.F2),
        new("F3", "PF3", null, 0x5F, 3, -1.25f, 1, "", "", HidKeys.F3), new("F4", "PF4", null, 0x60, 4, -1.25f, 1, "", "", HidKeys.F4),
        new("F5", "PF5", null, 0x61, 5, -1.25f, 1, "", "", HidKeys.F5), new("F6", "PF6", null, 0x62, 6.5f, -1.25f, 1, "", "", HidKeys.F6),
        new("F7", "PF7", null, 0x63, 7.5f, -1.25f, 1, "", "", HidKeys.F7), new("F8", "PF8", null, 0x64, 8.5f, -1.25f, 1, "", "", HidKeys.F8),
        new("F9", "PF9", null, 0x65, 9.5f, -1.25f, 1, "", "", HidKeys.F9), new("F10", "PF10", null, 0x66, 10.5f, -1.25f, 1, "", "", HidKeys.F10),
        new("F11", "PF11", null, 0x69, 12, -1.25f, 1, "", "", HidKeys.F11), new("F12", "PF12", null, 0x5B, 13, -1.25f, 1, "", "", HidKeys.F12),
        new("PageUp", "前行", null, 0x6E, 17, 0, 1, "", "", HidKeys.PageUp),
    ];

    /// <summary>The keyboard device (frame bytes 12-27).</summary>
    public static readonly InputKeyboard Device = Build();

    static InputKeyboard Build()
    {
        var keys = new List<KeyboardKey>();
        foreach (var k in Keys)
        {
            keys.Add(new KeyboardKey(k.Name, k.Label, k.Code, k.X, k.Y + 1.25f, k.W)
            {
                Shifted = k.Shifted, Chars = k.Chars, ShiftChars = k.ShiftChars, Host = k.Host, Host2 = k.Host2,
                Role = k.Code switch { Shift => KeyRole.Shift, Ctrl => KeyRole.Control, 0x56 => KeyRole.Meta, _ => KeyRole.None },
            });
        }
        return new InputKeyboard("Keyboard", Offset, keys);
    }
}
