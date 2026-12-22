using System.Runtime.InteropServices;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// PC keys by position for the emulated keyboards: each USB HID usage (<see cref="HidKeys"/>) is a scan code (set 1, the codes
/// Windows reports whatever the layout), turned into the current layout's virtual key with MapVirtualKeyEx, so
/// <see cref="Down"/> reads the key in that place on any layout (the key right of Tab is <see cref="HidKeys.Q"/> on a French
/// keyboard too). The map is rebuilt when the input language changes (<see cref="Refresh"/>).
/// </summary>
public static class HidKeyboard
{
    [DllImport("user32.dll")] static extern uint MapVirtualKeyExW(uint uCode, uint uMapType, IntPtr dwhkl);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint idThread);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);

    const uint MapVscToVkEx = 3;
    const int Ext = 0x100; // an E0-prefixed scan code

    // HID usage -> set 1 scan code (Ext for E0 keys), from the HID Usage Tables' keyboard page and the PS/2 set 1 table
    static readonly (int Hid, int Scan)[] Table =
    [
        (HidKeys.A, 0x1E), (HidKeys.B, 0x30), (HidKeys.C, 0x2E), (HidKeys.D, 0x20), (HidKeys.E, 0x12), (HidKeys.F, 0x21), (HidKeys.G, 0x22),
        (HidKeys.H, 0x23), (HidKeys.I, 0x17), (HidKeys.J, 0x24), (HidKeys.K, 0x25), (HidKeys.L, 0x26), (HidKeys.M, 0x32), (HidKeys.N, 0x31),
        (HidKeys.O, 0x18), (HidKeys.P, 0x19), (HidKeys.Q, 0x10), (HidKeys.R, 0x13), (HidKeys.S, 0x1F), (HidKeys.T, 0x14), (HidKeys.U, 0x16),
        (HidKeys.V, 0x2F), (HidKeys.W, 0x11), (HidKeys.X, 0x2D), (HidKeys.Y, 0x15), (HidKeys.Z, 0x2C),
        (HidKeys.D1, 0x02), (HidKeys.D2, 0x03), (HidKeys.D3, 0x04), (HidKeys.D4, 0x05), (HidKeys.D5, 0x06), (HidKeys.D6, 0x07),
        (HidKeys.D7, 0x08), (HidKeys.D8, 0x09), (HidKeys.D9, 0x0A), (HidKeys.D0, 0x0B),
        (HidKeys.Enter, 0x1C), (HidKeys.Escape, 0x01), (HidKeys.Backspace, 0x0E), (HidKeys.Tab, 0x0F), (HidKeys.Space, 0x39),
        (HidKeys.Minus, 0x0C), (HidKeys.Equal, 0x0D), (HidKeys.LeftBracket, 0x1A), (HidKeys.RightBracket, 0x1B), (HidKeys.Backslash, 0x2B),
        (HidKeys.NonUsHash, 0x2B), (HidKeys.Semicolon, 0x27), (HidKeys.Quote, 0x28), (HidKeys.Grave, 0x29), (HidKeys.Comma, 0x33),
        (HidKeys.Period, 0x34), (HidKeys.Slash, 0x35), (HidKeys.CapsLock, 0x3A),
        (HidKeys.F1, 0x3B), (HidKeys.F2, 0x3C), (HidKeys.F3, 0x3D), (HidKeys.F4, 0x3E), (HidKeys.F5, 0x3F), (HidKeys.F6, 0x40),
        (HidKeys.F7, 0x41), (HidKeys.F8, 0x42), (HidKeys.F9, 0x43), (HidKeys.F10, 0x44), (HidKeys.F11, 0x57), (HidKeys.F12, 0x58),
        (HidKeys.ScrollLock, 0x46), (HidKeys.Insert, Ext | 0x52), (HidKeys.Home, Ext | 0x47), (HidKeys.PageUp, Ext | 0x49),
        (HidKeys.Delete, Ext | 0x53), (HidKeys.End, Ext | 0x4F), (HidKeys.PageDown, Ext | 0x51), (HidKeys.Right, Ext | 0x4D),
        (HidKeys.Left, Ext | 0x4B), (HidKeys.Down, Ext | 0x50), (HidKeys.Up, Ext | 0x48),
        (HidKeys.NumLock, 0x45), (HidKeys.KeypadDivide, Ext | 0x35), (HidKeys.KeypadMultiply, 0x37), (HidKeys.KeypadMinus, 0x4A),
        (HidKeys.KeypadPlus, 0x4E), (HidKeys.KeypadEnter, Ext | 0x1C), (HidKeys.Keypad1, 0x4F), (HidKeys.Keypad2, 0x50),
        (HidKeys.Keypad3, 0x51), (HidKeys.Keypad4, 0x4B), (HidKeys.Keypad5, 0x4C), (HidKeys.Keypad6, 0x4D), (HidKeys.Keypad7, 0x47),
        (HidKeys.Keypad8, 0x48), (HidKeys.Keypad9, 0x49), (HidKeys.Keypad0, 0x52), (HidKeys.KeypadPeriod, 0x53),
        (HidKeys.NonUsBackslash, 0x56), (HidKeys.Application, Ext | 0x5D),
        (HidKeys.International1, 0x73), (HidKeys.International2, 0x70), (HidKeys.International3, 0x7D), (HidKeys.International4, 0x79),
        (HidKeys.International5, 0x7B),
        (HidKeys.LeftControl, 0x1D), (HidKeys.LeftShift, 0x2A), (HidKeys.LeftAlt, 0x38), (HidKeys.LeftGui, Ext | 0x5B),
        (HidKeys.RightControl, Ext | 0x1D), (HidKeys.RightShift, 0x36), (HidKeys.RightAlt, Ext | 0x38), (HidKeys.RightGui, Ext | 0x5C),
    ];

    // keys whose virtual key MapVirtualKeyEx gets wrong or ambiguous: fixed ones (sides of modifiers, the keypad with Num Lock off)
    static readonly Dictionary<int, int> FixedVk = new()
    {
        [HidKeys.LeftControl] = 0xA2, [HidKeys.RightControl] = 0xA3, [HidKeys.LeftShift] = 0xA0, [HidKeys.RightShift] = 0xA1,
        [HidKeys.LeftAlt] = 0xA4, [HidKeys.RightAlt] = 0xA5, [HidKeys.LeftGui] = 0x5B, [HidKeys.RightGui] = 0x5C,
        [HidKeys.Keypad0] = 0x60, [HidKeys.Keypad1] = 0x61, [HidKeys.Keypad2] = 0x62, [HidKeys.Keypad3] = 0x63, [HidKeys.Keypad4] = 0x64,
        [HidKeys.Keypad5] = 0x65, [HidKeys.Keypad6] = 0x66, [HidKeys.Keypad7] = 0x67, [HidKeys.Keypad8] = 0x68, [HidKeys.Keypad9] = 0x69,
        [HidKeys.KeypadMultiply] = 0x6A, [HidKeys.KeypadPlus] = 0x6B, [HidKeys.KeypadMinus] = 0x6D, [HidKeys.KeypadPeriod] = 0x6E,
        [HidKeys.KeypadDivide] = 0x6F, [HidKeys.Up] = 0x26, [HidKeys.Down] = 0x28, [HidKeys.Left] = 0x25, [HidKeys.Right] = 0x27,
        [HidKeys.Home] = 0x24, [HidKeys.End] = 0x23, [HidKeys.PageUp] = 0x21, [HidKeys.PageDown] = 0x22, [HidKeys.Insert] = 0x2D,
        [HidKeys.Delete] = 0x2E, [HidKeys.Enter] = 0x0D, [HidKeys.Escape] = 0x1B, [HidKeys.Backspace] = 0x08, [HidKeys.Tab] = 0x09,
        [HidKeys.Space] = 0x20, [HidKeys.CapsLock] = 0x14, [HidKeys.NumLock] = 0x90, [HidKeys.ScrollLock] = 0x91, [HidKeys.Application] = 0x5D,
    };

    static volatile int[] _vk = Build(IntPtr.Zero);
    static IntPtr _layout;

    /// <summary>The ids with a key (every entry of the table).</summary>
    public static readonly int[] Ids = Table.Select(t => t.Hid).Distinct().ToArray();

    static int[] Build(IntPtr hkl)
    {
        var vk = new int[HidKeys.Count];
        foreach (var (hid, scan) in Table)
        {
            if (FixedVk.TryGetValue(hid, out int f)) { vk[hid] = f; continue; }
            uint code = (uint)(scan & 0xFF) | ((scan & Ext) != 0 ? 0xE000u : 0);
            vk[hid] = (int)MapVirtualKeyExW(code, MapVscToVkEx, hkl);
        }
        // the Enter key and the keypad's share VK_RETURN: told apart by the window messages only, so keypad Enter reads as Enter
        vk[HidKeys.KeypadEnter] = 0;
        return vk;
    }

    /// <summary>Re-reads the layout of the UI thread's input language (call on the UI thread, e.g. on InputLanguageChanged).</summary>
    public static void Refresh(uint uiThreadId)
    {
        var hkl = GetKeyboardLayout(uiThreadId);
        if (hkl == _layout) return;
        _layout = hkl;
        _vk = Build(hkl);
    }

    /// <summary>The virtual key in the place of a HID key now, or 0.</summary>
    public static int VirtualKey(int hid) => (uint)hid < HidKeys.Count ? _vk[hid] : 0;

    /// <summary>The HID key whose virtual key this is (the first), or 0.</summary>
    public static int FromVirtualKey(int vk)
    {
        var map = _vk;
        foreach (int id in Ids) if (map[id] == vk) return id;
        return 0;
    }

    /// <summary>The key in that place is held (any thread).</summary>
    public static bool Down(int hid) => VirtualKey(hid) is int v and > 0 && (GetAsyncKeyState(v) & 0x8000) != 0;
}
