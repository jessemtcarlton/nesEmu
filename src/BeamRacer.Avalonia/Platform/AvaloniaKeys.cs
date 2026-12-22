using Avalonia.Input;
using NesCore.Systems;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Avalonia's keys in the app's two key spaces: Windows virtual-key codes (the bindings in settings.json are stored in them,
/// <see cref="NesEmu.Vk"/>) from the logical <see cref="Key"/>, and USB HID usages (<see cref="HidKeys"/>, the emulated computer
/// keyboards read keys by position) from the <see cref="PhysicalKey"/>. Codes from Microsoft's virtual-key list and the HID Usage
/// Tables' keyboard page.
/// </summary>
static class AvaloniaKeys
{
    /// <summary>(position, HID usage, virtual key of that position on a US keyboard).</summary>
    static readonly (PhysicalKey Key, int Hid, int Vk)[] Positions = BuildPositions();

    static (PhysicalKey, int, int)[] BuildPositions()
    {
        var l = new List<(PhysicalKey, int, int)>();
        for (int i = 0; i < 26; i++) l.Add((PhysicalKey.A + i, HidKeys.A + i, 0x41 + i));
        for (int i = 1; i <= 9; i++) l.Add((PhysicalKey.Digit1 + (i - 1), HidKeys.D1 + (i - 1), 0x30 + i));
        l.Add((PhysicalKey.Digit0, HidKeys.D0, 0x30));
        for (int i = 0; i < 12; i++) l.Add((PhysicalKey.F1 + i, HidKeys.F1 + i, 0x70 + i));
        for (int i = 0; i < 12; i++) l.Add((PhysicalKey.F13 + i, HidKeys.F13 + i, 0x7C + i));
        for (int i = 1; i <= 9; i++) l.Add((PhysicalKey.NumPad1 + (i - 1), HidKeys.Keypad1 + (i - 1), 0x60 + i));
        l.AddRange(new (PhysicalKey, int, int)[]
        {
            (PhysicalKey.NumPad0, HidKeys.Keypad0, 0x60), (PhysicalKey.NumPadDecimal, HidKeys.KeypadPeriod, 0x6E),
            (PhysicalKey.NumPadAdd, HidKeys.KeypadPlus, 0x6B), (PhysicalKey.NumPadSubtract, HidKeys.KeypadMinus, 0x6D),
            (PhysicalKey.NumPadMultiply, HidKeys.KeypadMultiply, 0x6A), (PhysicalKey.NumPadDivide, HidKeys.KeypadDivide, 0x6F),
            (PhysicalKey.NumPadEnter, HidKeys.KeypadEnter, 0x0D), (PhysicalKey.NumPadEqual, HidKeys.KeypadEqual, 0),
            (PhysicalKey.NumPadComma, HidKeys.KeypadComma, 0x6C), (PhysicalKey.NumLock, HidKeys.NumLock, 0x90),
            (PhysicalKey.Enter, HidKeys.Enter, 0x0D), (PhysicalKey.Escape, HidKeys.Escape, 0x1B), (PhysicalKey.Backspace, HidKeys.Backspace, 0x08),
            (PhysicalKey.Tab, HidKeys.Tab, 0x09), (PhysicalKey.Space, HidKeys.Space, 0x20), (PhysicalKey.Minus, HidKeys.Minus, 0xBD),
            (PhysicalKey.Equal, HidKeys.Equal, 0xBB), (PhysicalKey.BracketLeft, HidKeys.LeftBracket, 0xDB), (PhysicalKey.BracketRight, HidKeys.RightBracket, 0xDD),
            (PhysicalKey.Backslash, HidKeys.Backslash, 0xDC), (PhysicalKey.Semicolon, HidKeys.Semicolon, 0xBA), (PhysicalKey.Quote, HidKeys.Quote, 0xDE),
            (PhysicalKey.Backquote, HidKeys.Grave, 0xC0), (PhysicalKey.Comma, HidKeys.Comma, 0xBC), (PhysicalKey.Period, HidKeys.Period, 0xBE),
            (PhysicalKey.Slash, HidKeys.Slash, 0xBF), (PhysicalKey.CapsLock, HidKeys.CapsLock, 0x14), (PhysicalKey.IntlBackslash, HidKeys.NonUsBackslash, 0xE2),
            (PhysicalKey.IntlRo, HidKeys.International1, 0xC1), (PhysicalKey.IntlYen, HidKeys.International3, 0xDC),
            (PhysicalKey.KanaMode, HidKeys.International2, 0x15), (PhysicalKey.Convert, HidKeys.International4, 0x1C), (PhysicalKey.NonConvert, HidKeys.International5, 0x1D),
            (PhysicalKey.Lang1, HidKeys.Lang1, 0x15), (PhysicalKey.Lang2, HidKeys.Lang2, 0x19),
            (PhysicalKey.PrintScreen, HidKeys.PrintScreen, 0x2C), (PhysicalKey.ScrollLock, HidKeys.ScrollLock, 0x91), (PhysicalKey.Pause, HidKeys.Pause, 0x13),
            (PhysicalKey.Insert, HidKeys.Insert, 0x2D), (PhysicalKey.Home, HidKeys.Home, 0x24), (PhysicalKey.PageUp, HidKeys.PageUp, 0x21),
            (PhysicalKey.Delete, HidKeys.Delete, 0x2E), (PhysicalKey.End, HidKeys.End, 0x23), (PhysicalKey.PageDown, HidKeys.PageDown, 0x22),
            (PhysicalKey.ArrowRight, HidKeys.Right, 0x27), (PhysicalKey.ArrowLeft, HidKeys.Left, 0x25), (PhysicalKey.ArrowDown, HidKeys.Down, 0x28), (PhysicalKey.ArrowUp, HidKeys.Up, 0x26),
            (PhysicalKey.ContextMenu, HidKeys.Application, 0x5D),
            (PhysicalKey.ControlLeft, HidKeys.LeftControl, 0xA2), (PhysicalKey.ShiftLeft, HidKeys.LeftShift, 0xA0), (PhysicalKey.AltLeft, HidKeys.LeftAlt, 0xA4),
            (PhysicalKey.MetaLeft, HidKeys.LeftGui, 0x5B), (PhysicalKey.ControlRight, HidKeys.RightControl, 0xA3), (PhysicalKey.ShiftRight, HidKeys.RightShift, 0xA1),
            (PhysicalKey.AltRight, HidKeys.RightAlt, 0xA5), (PhysicalKey.MetaRight, HidKeys.RightGui, 0x5C),
        });
        return l.ToArray();
    }

    static readonly int[] HidByPhysical = BuildHidByPhysical();
    static readonly int[] UsVkByHid = BuildUsVk();

    static int[] BuildHidByPhysical()
    {
        int max = Positions.Max(p => (int)p.Key);
        var t = new int[max + 1];
        foreach (var (k, hid, _) in Positions) t[(int)k] = hid;
        return t;
    }

    static int[] BuildUsVk()
    {
        var t = new int[HidKeys.Count];
        foreach (var (_, hid, vk) in Positions) t[hid] = vk;
        return t;
    }

    /// <summary>The HID usages that have a key.</summary>
    public static readonly int[] PositionIds = Positions.Select(p => p.Hid).Distinct().ToArray();

    /// <summary>The HID usage at <paramref name="key"/>'s position (0 = none).</summary>
    public static int ToHid(PhysicalKey key) => (uint)key < (uint)HidByPhysical.Length ? HidByPhysical[(int)key] : 0;

    /// <summary>The virtual key a US keyboard has at HID position <paramref name="hid"/> (0 = none).</summary>
    public static int UsVirtualKey(int hid) => (uint)hid < (uint)UsVkByHid.Length ? UsVkByHid[hid] : 0;

    /// <summary>The virtual-key code of a logical key (0 = none); a key Avalonia cannot name falls back to its position.</summary>
    public static int ToVk(Key key, PhysicalKey physical)
    {
        int vk = key switch
        {
            >= Key.A and <= Key.Z => 0x41 + (key - Key.A),
            >= Key.D0 and <= Key.D9 => 0x30 + (key - Key.D0),
            >= Key.NumPad0 and <= Key.NumPad9 => 0x60 + (key - Key.NumPad0),
            >= Key.F1 and <= Key.F24 => 0x70 + (key - Key.F1),
            Key.Back => 0x08, Key.Tab => 0x09, Key.Clear => 0x0C, Key.Return => 0x0D, Key.Pause => 0x13, Key.CapsLock => 0x14,
            Key.Escape => 0x1B, Key.Space => 0x20, Key.PageUp => 0x21, Key.PageDown => 0x22, Key.End => 0x23, Key.Home => 0x24,
            Key.Left => 0x25, Key.Up => 0x26, Key.Right => 0x27, Key.Down => 0x28, Key.PrintScreen => 0x2C, Key.Insert => 0x2D,
            Key.Delete => 0x2E, Key.LWin => 0x5B, Key.RWin => 0x5C, Key.Apps => 0x5D, Key.Multiply => 0x6A, Key.Add => 0x6B,
            Key.Separator => 0x6C, Key.Subtract => 0x6D, Key.Decimal => 0x6E, Key.Divide => 0x6F, Key.NumLock => 0x90, Key.Scroll => 0x91,
            Key.LeftShift => 0xA0, Key.RightShift => 0xA1, Key.LeftCtrl => 0xA2, Key.RightCtrl => 0xA3, Key.LeftAlt => 0xA4, Key.RightAlt => 0xA5,
            Key.OemSemicolon => 0xBA, Key.OemPlus => 0xBB, Key.OemComma => 0xBC, Key.OemMinus => 0xBD, Key.OemPeriod => 0xBE,
            Key.OemQuestion => 0xBF, Key.Oem3 => 0xC0, Key.Oem4 => 0xDB, Key.OemPipe => 0xDC, Key.OemCloseBrackets => 0xDD,
            Key.OemQuotes => 0xDE, Key.Oem8 => 0xDF, Key.OemBackslash => 0xE2,
            _ => 0,
        };
        return vk != 0 ? vk : UsVirtualKey(ToHid(physical));
    }
}
