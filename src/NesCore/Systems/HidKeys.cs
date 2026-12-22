namespace NesCore.Systems;

/// <summary>
/// The host's keys by position, as USB HID keyboard usage ids (HID Usage Tables, page 07h "Keyboard/Keypad"): one neutral
/// numbering both apps translate their own key codes into (Windows scan codes, Android key codes), so an emulated keyboard's
/// default mapping (<see cref="KeyboardKey.Host"/>) and the user's remapping mean the same physical key on every PC and phone.
/// The ids name the key at that place on a US keyboard: <see cref="Q"/> is the key right of Tab whatever letter a French
/// keyboard prints on it, which is what "positional" mapping wants.
/// </summary>
public static class HidKeys
{
    public const int None = 0;
    public const int A = 0x04, B = 0x05, C = 0x06, D = 0x07, E = 0x08, F = 0x09, G = 0x0A, H = 0x0B, I = 0x0C, J = 0x0D, K = 0x0E,
        L = 0x0F, M = 0x10, N = 0x11, O = 0x12, P = 0x13, Q = 0x14, R = 0x15, S = 0x16, T = 0x17, U = 0x18, V = 0x19, W = 0x1A,
        X = 0x1B, Y = 0x1C, Z = 0x1D;
    /// <summary>The digit row: <c>D1</c> (1 !) to <c>D9</c>, then <see cref="D0"/>.</summary>
    public const int D1 = 0x1E, D2 = 0x1F, D3 = 0x20, D4 = 0x21, D5 = 0x22, D6 = 0x23, D7 = 0x24, D8 = 0x25, D9 = 0x26, D0 = 0x27;
    public const int Enter = 0x28, Escape = 0x29, Backspace = 0x2A, Tab = 0x2B, Space = 0x2C, Minus = 0x2D, Equal = 0x2E,
        LeftBracket = 0x2F, RightBracket = 0x30, Backslash = 0x31, NonUsHash = 0x32, Semicolon = 0x33, Quote = 0x34, Grave = 0x35,
        Comma = 0x36, Period = 0x37, Slash = 0x38, CapsLock = 0x39;
    public const int F1 = 0x3A, F2 = 0x3B, F3 = 0x3C, F4 = 0x3D, F5 = 0x3E, F6 = 0x3F, F7 = 0x40, F8 = 0x41, F9 = 0x42, F10 = 0x43,
        F11 = 0x44, F12 = 0x45;
    public const int PrintScreen = 0x46, ScrollLock = 0x47, Pause = 0x48, Insert = 0x49, Home = 0x4A, PageUp = 0x4B, Delete = 0x4C,
        End = 0x4D, PageDown = 0x4E, Right = 0x4F, Left = 0x50, Down = 0x51, Up = 0x52;
    public const int NumLock = 0x53, KeypadDivide = 0x54, KeypadMultiply = 0x55, KeypadMinus = 0x56, KeypadPlus = 0x57,
        KeypadEnter = 0x58, Keypad1 = 0x59, Keypad2 = 0x5A, Keypad3 = 0x5B, Keypad4 = 0x5C, Keypad5 = 0x5D, Keypad6 = 0x5E,
        Keypad7 = 0x5F, Keypad8 = 0x60, Keypad9 = 0x61, Keypad0 = 0x62, KeypadPeriod = 0x63;
    /// <summary>The extra key left of Z on ISO keyboards (\ | on a UK keyboard, &lt; &gt; on a German one).</summary>
    public const int NonUsBackslash = 0x64;
    public const int Application = 0x65, KeypadEqual = 0x67;
    public const int F13 = 0x68, F14 = 0x69, F15 = 0x6A, F16 = 0x6B, F17 = 0x6C, F18 = 0x6D, F19 = 0x6E, F20 = 0x6F, F21 = 0x70,
        F22 = 0x71, F23 = 0x72, F24 = 0x73;
    public const int KeypadComma = 0x85;
    /// <summary>Japanese keyboards: ろ (International1), かな (International2), ¥ (International3), 変換 (International4),
    /// 無変換 (International5); Korean Hangul / Hanja (Lang1 / Lang2).</summary>
    public const int International1 = 0x87, International2 = 0x88, International3 = 0x89, International4 = 0x8A, International5 = 0x8B,
        Lang1 = 0x90, Lang2 = 0x91;
    public const int LeftControl = 0xE0, LeftShift = 0xE1, LeftAlt = 0xE2, LeftGui = 0xE3, RightControl = 0xE4, RightShift = 0xE5,
        RightAlt = 0xE6, RightGui = 0xE7;

    /// <summary>Highest id + 1 (arrays indexed by id).</summary>
    public const int Count = 0xE8;

    static readonly Dictionary<int, string> _names = Build();

    static Dictionary<int, string> Build()
    {
        var d = new Dictionary<int, string>();
        for (int i = 0; i < 26; i++) d[A + i] = ((char)('A' + i)).ToString();
        for (int i = 0; i < 9; i++) d[D1 + i] = ((char)('1' + i)).ToString();
        d[D0] = "0";
        string[] mid = ["Enter", "Esc", "Backspace", "Tab", "Space", "-", "=", "[", "]", "\\", "# (ISO)", ";", "'", "`", ",", ".", "/", "Caps Lock"];
        for (int i = 0; i < mid.Length; i++) d[Enter + i] = mid[i];
        for (int i = 0; i < 12; i++) d[F1 + i] = "F" + (i + 1);
        string[] nav = ["Print Screen", "Scroll Lock", "Pause", "Insert", "Home", "Page Up", "Delete", "End", "Page Down", "Right", "Left", "Down", "Up"];
        for (int i = 0; i < nav.Length; i++) d[PrintScreen + i] = nav[i];
        string[] pad = ["Num Lock", "Num /", "Num *", "Num -", "Num +", "Num Enter", "Num 1", "Num 2", "Num 3", "Num 4", "Num 5", "Num 6", "Num 7", "Num 8", "Num 9", "Num 0", "Num ."];
        for (int i = 0; i < pad.Length; i++) d[NumLock + i] = pad[i];
        d[NonUsBackslash] = "\\ (ISO)"; d[Application] = "Menu"; d[KeypadEqual] = "Num =";
        for (int i = 0; i < 12; i++) d[F13 + i] = "F" + (13 + i);
        d[KeypadComma] = "Num ,";
        d[International1] = "Ro"; d[International2] = "Kana"; d[International3] = "Yen"; d[International4] = "Henkan"; d[International5] = "Muhenkan";
        d[Lang1] = "Hangul"; d[Lang2] = "Hanja";
        string[] mods = ["Left Ctrl", "Left Shift", "Left Alt", "Left Win", "Right Ctrl", "Right Shift", "Right Alt", "Right Win"];
        for (int i = 0; i < mods.Length; i++) d[LeftControl + i] = mods[i];
        return d;
    }

    /// <summary>The key's name for users ("A", "Left Shift", "Num 5"); "Key 3Ah" for an id without a name, "" for <see cref="None"/>.</summary>
    public static string Name(int id) => id == None ? "" : _names.TryGetValue(id, out var n) ? n : $"Key {id:X2}h";

    /// <summary>The id of a name <see cref="Name"/> gives (case-insensitive), or a "Key 3Ah" / hex form; <see cref="None"/> when unknown.</summary>
    public static int Parse(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return None;
        foreach (var (id, n) in _names) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return id;
        var s = name.Trim();
        if (s.StartsWith("Key ", StringComparison.OrdinalIgnoreCase) && s.EndsWith('h')
            && int.TryParse(s.AsSpan(4, s.Length - 5), System.Globalization.NumberStyles.HexNumber, null, out int v) && v is > 0 and < Count) return v;
        return None;
    }

    /// <summary>The key is a modifier (Ctrl, Shift, Alt, Windows), left or right.</summary>
    public static bool IsModifier(int id) => id is >= LeftControl and <= RightGui;
}
