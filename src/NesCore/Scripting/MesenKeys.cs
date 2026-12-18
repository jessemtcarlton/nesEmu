namespace NesCore.Scripting;

/// <summary>
/// Key names accepted by emu.isKeyPressed (Mesen 2's key names, plus the shorter names Mesen 0.9 used), mapped to Windows
/// virtual-key codes, which frontends translate to their own key codes. Mouse buttons use the VK_xBUTTON codes.
/// </summary>
public static class MesenKeys
{
    public const int MouseLeft = 0x01, MouseRight = 0x02, MouseMiddle = 0x04, Mouse4 = 0x05, Mouse5 = 0x06;

    static readonly Dictionary<string, int> Map = Build();

    static Dictionary<string, int> Build()
    {
        var m = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Backspace"] = 0x08, ["Tab"] = 0x09, ["Clear"] = 0x0C, ["Enter"] = 0x0D, ["Return"] = 0x0D, ["Pause"] = 0x13, ["Caps Lock"] = 0x14,
            ["Esc"] = 0x1B, ["Escape"] = 0x1B, ["Space"] = 0x20, ["Page Up"] = 0x21, ["Page Down"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24,
            ["Left Arrow"] = 0x25, ["Up Arrow"] = 0x26, ["Right Arrow"] = 0x27, ["Down Arrow"] = 0x28,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
            ["Select"] = 0x29, ["Print"] = 0x2A, ["Execute"] = 0x2B, ["Print Screen"] = 0x2C, ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Help"] = 0x2F,
            ["Left Win"] = 0x5B, ["Right Win"] = 0x5C, ["Apps"] = 0x5D, ["Sleep"] = 0x5F,
            ["Numpad *"] = 0x6A, ["Numpad +"] = 0x6B, ["Separator"] = 0x6C, ["Numpad -"] = 0x6D, ["Numpad ."] = 0x6E, ["Numpad /"] = 0x6F,
            ["Num Lock"] = 0x90, ["Scroll Lock"] = 0x91,
            ["Shift"] = 0x10, ["Ctrl"] = 0x11, ["Control"] = 0x11, ["Alt"] = 0x12,
            ["Left Shift"] = 0xA0, ["Right Shift"] = 0xA1, ["Left Ctrl"] = 0xA2, ["Right Ctrl"] = 0xA3, ["Left Alt"] = 0xA4, ["Right Alt"] = 0xA5,
            ["Browser Back"] = 0xA6, ["Browser Forward"] = 0xA7, ["Browser Refresh"] = 0xA8, ["Browser Stop"] = 0xA9, ["Browser Search"] = 0xAA,
            ["Browser Favorites"] = 0xAB, ["Browser Home"] = 0xAC, ["Volume Mute"] = 0xAD, ["Volume Down"] = 0xAE, ["Volume Up"] = 0xAF,
            ["Next Track"] = 0xB0, ["Previous Track"] = 0xB1, ["Stop"] = 0xB2, ["Play/Pause"] = 0xB3,
            [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0,
            ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE,
            ["Mouse Left"] = MouseLeft, ["Mouse Right"] = MouseRight, ["Mouse Middle"] = MouseMiddle, ["Mouse 4"] = Mouse4, ["Mouse 5"] = Mouse5,
        };
        for (char c = '0'; c <= '9'; c++) m[c.ToString()] = c;
        for (char c = 'A'; c <= 'Z'; c++) m[c.ToString()] = c;
        for (int i = 0; i <= 9; i++) { m["Numpad " + i] = 0x60 + i; m["Num " + i] = 0x60 + i; }
        for (int i = 1; i <= 24; i++) m["F" + i] = 0x6F + i;
        return m;
    }

    /// <summary>Virtual-key code of a Mesen key name (case-insensitive), or 0 when the name is unknown.</summary>
    public static int Lookup(string name) => Map.TryGetValue((name ?? "").Trim(), out int vk) ? vk : 0;
}
