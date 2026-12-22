using NesCore.Systems;

namespace BeamRacer.Libretro.Abi;

/// <summary>
/// libretro key codes (libretro.h <c>enum retro_key</c>, <c>RETROK_*</c>) and the USB HID usage of the same key
/// (<see cref="HidKeys"/>), which is how BeamRacer's emulated keyboards name the PC key a console key sits on
/// (<see cref="KeyboardKey.Host"/>). Both number keys by their place on a US keyboard.
/// </summary>
public static class RetroKeys
{
    /// <summary>Highest <c>RETROK_*</c> value a key of this table has, plus one.</summary>
    public const int Count = 324;

    static readonly (int Retro, int Hid)[] Pairs =
    [
        (8, HidKeys.Backspace), (9, HidKeys.Tab), (13, HidKeys.Enter), (19, HidKeys.Pause), (27, HidKeys.Escape), (32, HidKeys.Space),
        (39, HidKeys.Quote), (44, HidKeys.Comma), (45, HidKeys.Minus), (46, HidKeys.Period), (47, HidKeys.Slash),
        (48, HidKeys.D0), (49, HidKeys.D1), (50, HidKeys.D2), (51, HidKeys.D3), (52, HidKeys.D4), (53, HidKeys.D5), (54, HidKeys.D6),
        (55, HidKeys.D7), (56, HidKeys.D8), (57, HidKeys.D9), (59, HidKeys.Semicolon), (61, HidKeys.Equal),
        (91, HidKeys.LeftBracket), (92, HidKeys.Backslash), (93, HidKeys.RightBracket), (96, HidKeys.Grave),
        (97, HidKeys.A), (98, HidKeys.B), (99, HidKeys.C), (100, HidKeys.D), (101, HidKeys.E), (102, HidKeys.F), (103, HidKeys.G),
        (104, HidKeys.H), (105, HidKeys.I), (106, HidKeys.J), (107, HidKeys.K), (108, HidKeys.L), (109, HidKeys.M), (110, HidKeys.N),
        (111, HidKeys.O), (112, HidKeys.P), (113, HidKeys.Q), (114, HidKeys.R), (115, HidKeys.S), (116, HidKeys.T), (117, HidKeys.U),
        (118, HidKeys.V), (119, HidKeys.W), (120, HidKeys.X), (121, HidKeys.Y), (122, HidKeys.Z), (127, HidKeys.Delete),
        (256, HidKeys.Keypad0), (257, HidKeys.Keypad1), (258, HidKeys.Keypad2), (259, HidKeys.Keypad3), (260, HidKeys.Keypad4),
        (261, HidKeys.Keypad5), (262, HidKeys.Keypad6), (263, HidKeys.Keypad7), (264, HidKeys.Keypad8), (265, HidKeys.Keypad9),
        (266, HidKeys.KeypadPeriod), (267, HidKeys.KeypadDivide), (268, HidKeys.KeypadMultiply), (269, HidKeys.KeypadMinus),
        (270, HidKeys.KeypadPlus), (271, HidKeys.KeypadEnter), (272, HidKeys.KeypadEqual),
        (273, HidKeys.Up), (274, HidKeys.Down), (275, HidKeys.Right), (276, HidKeys.Left), (277, HidKeys.Insert), (278, HidKeys.Home),
        (279, HidKeys.End), (280, HidKeys.PageUp), (281, HidKeys.PageDown),
        (282, HidKeys.F1), (283, HidKeys.F2), (284, HidKeys.F3), (285, HidKeys.F4), (286, HidKeys.F5), (287, HidKeys.F6),
        (288, HidKeys.F7), (289, HidKeys.F8), (290, HidKeys.F9), (291, HidKeys.F10), (292, HidKeys.F11), (293, HidKeys.F12),
        (300, HidKeys.NumLock), (301, HidKeys.CapsLock), (302, HidKeys.ScrollLock), (303, HidKeys.RightShift), (304, HidKeys.LeftShift),
        (305, HidKeys.RightControl), (306, HidKeys.LeftControl), (307, HidKeys.RightAlt), (308, HidKeys.LeftAlt),
        (310, HidKeys.LeftGui), (311, HidKeys.LeftGui), (312, HidKeys.RightGui), (316, HidKeys.PrintScreen), (323, HidKeys.NonUsBackslash),
    ];

    static readonly int[] ToHidTable = BuildToHid();
    static readonly int[] ToRetroTable = BuildToRetro();

    /// <summary>The HID usage of a <c>RETROK_*</c> code, 0 when the key has none.</summary>
    public static int ToHid(int retroKey) => (uint)retroKey < (uint)ToHidTable.Length ? ToHidTable[retroKey] : 0;

    /// <summary>The <c>RETROK_*</c> code of a HID usage, 0 when none.</summary>
    public static int ToRetro(int hid) => (uint)hid < (uint)ToRetroTable.Length ? ToRetroTable[hid] : 0;

    static int[] BuildToHid()
    {
        var t = new int[Count];
        foreach (var (r, h) in Pairs) if (t[r] == 0) t[r] = h;
        return t;
    }

    static int[] BuildToRetro()
    {
        var t = new int[256];
        foreach (var (r, h) in Pairs) if (t[h] == 0) t[h] = r;
        return t;
    }
}
