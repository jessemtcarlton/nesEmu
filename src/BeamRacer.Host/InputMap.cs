using NesCore;
using NesCore.Systems;
using System.Globalization;

namespace NesEmu;

// Input bindings: model, defaults, settings.json form, runtime resolution, player <-> controller assignment, conflicts and capture.
// No WinForms / Win32 here (src/BeamRacer.Host, shared with the cross-platform app; NesTest "inputmaptest"); the Windows devices are in src/NesEmu/InputDevices.cs.

/// <summary>
/// Controller actions a player can bind, for every console (<see cref="InputMap.RowsFor"/> says which a console reads: the NES
/// and the Game Boy the first ten, the Super NES its own face buttons and L / R, the Game Boy Advance A / B and L / R). Append
/// only (settings store the names, tables are indexed by value).
/// </summary>
public enum NesButton
{
    Up, Down, Left, Right, A, B, Select, Start, TurboA, TurboB, SnesA, SnesB, SnesX, SnesY, L, R,
    /// <summary>The Virtual Boy's right d-pad (its left one is <see cref="Up"/> ... <see cref="Right"/>).</summary>
    VbRightUp, VbRightDown, VbRightLeft, VbRightRight,
    /// <summary>The Jissen Mahjong controller's tile buttons A-N and its call buttons (its Select and Start are the
    /// <see cref="Select"/> and <see cref="Start"/> rows); <see cref="JissenMahjong.SetupId"/> lists them.</summary>
    MjA, MjB, MjC, MjD, MjE, MjF, MjG, MjH, MjI, MjJ, MjK, MjL, MjM, MjN, MjKan, MjPon, MjChii, MjRiichi, MjRon,
    /// <summary>The PlayStation pad's shoulder buttons, stick clicks and Analog button (its face buttons are the Super NES rows
    /// by position: Cross on <see cref="SnesB"/>, Circle on <see cref="SnesA"/>, Square on <see cref="SnesY"/>, Triangle on
    /// <see cref="SnesX"/>), and its sticks' directions (a key or button pushes the stick all the way; a stick bound to them
    /// moves it as far as the stick is moved).</summary>
    PsL1, PsR1, PsL2, PsR2, PsL3, PsR3, PsAnalog,
    PsLStickUp, PsLStickDown, PsLStickLeft, PsLStickRight, PsRStickUp, PsRStickDown, PsRStickLeft, PsRStickRight,
}

/// <summary>Emulator hotkeys. Append only.</summary>
public enum Hotkey
{
    FastForward, Rewind, ToggleFastForward, ToggleSlowMotion, Pause, FrameAdvance, Reset, PowerCycle,
    SaveState, LoadState, NextSlot, PreviousSlot,
    Slot0, Slot1, Slot2, Slot3, Slot4, Slot5, Slot6, Slot7, Slot8, Slot9,
    Screenshot, ScreenshotFiltered, Fullscreen, SwitchDiskSide, VsCoin1, VsCoin2, VsService, Microphone, CycleTurboRate,
    // TAS tools
    FrameRewind, ToggleReadOnly, PlayMovieFromStart, TasEditor,
    ToggleFrameCounter, ToggleLagCounter, ToggleInputDisplay, ToggleRerecordCount, ToggleMovieMode,
    // video recording (start / stop, to the video folder)
    RecordVideo,
    // the input display's look: text line or controller diagram
    ToggleInputDisplayMode,
    // computers: keyboard capture on / off, paste the clipboard as typing
    KeyboardCapture, PasteText,
    /// <summary>The Pokémon Mini's shock sensor (hold: one shake per press).</summary>
    PokemonMiniShake,
    /// <summary>Family BASIC keyboard mode on / off (the only hotkey that works while it is on).</summary>
    ToggleFamilyKeyboard,
    /// <summary>Close game: back to the library (or its Systems view).</summary>
    CloseGame,
    /// <summary>Load the running game's "on close" auto state.</summary>
    LoadAutoState,
    /// <summary>View > Layers: show or hide the first eight layers of the running system, in the menu's order.</summary>
    ToggleLayer1, ToggleLayer2, ToggleLayer3, ToggleLayer4, ToggleLayer5, ToggleLayer6, ToggleLayer7, ToggleLayer8,
    /// <summary>View > Layers > Reset all.</summary>
    ResetLayers,
    /// <summary>Emulation > Sound > Volume: one step (NesCore.Audio.MasterVolume.Step) louder or quieter, and mute on / off.</summary>
    VolumeUp, VolumeDown, Mute,
    /// <summary>The next or previous choice of View > Filter, Video signal, Palette (NES) and TV frame, named on screen
    /// (NesCore.Display.DisplayChoices).</summary>
    NextFilter, PreviousFilter, NextVideoSignal, PreviousVideoSignal, NextPalette, PreviousPalette, NextTvFrame, PreviousTvFrame,
    /// <summary>The arcade panel's other switches (NesCore.Arcade.ArcadePanel; coin 1 and 2 and Service are <see cref="VsCoin1"/>,
    /// <see cref="VsCoin2"/> and <see cref="VsService"/>): held.</summary>
    ArcadeCoin3, ArcadeCoin4, ArcadeTest, ArcadeTilt,
}

/// <summary>
/// Controller elements in one normalized layout (Xbox names / positions: A = bottom face button, B = right, X = left, Y = top).
/// Every physical pad is translated into it (XInput directly; DirectInput/HID pads through a per-family table), so one binding
/// table works for any pad. Elements 0-31 are buttons (16-31 = raw HID buttons 1-16 the layout does not name), 32-43 are
/// stick / trigger directions (32 + axis * 2 + (negative ? 1 : 0)).
/// </summary>
public static class PadElem
{
    public const int A = 0, B = 1, X = 2, Y = 3, LB = 4, RB = 5, Back = 6, Start = 7, LS = 8, RS = 9, Guide = 10,
        DUp = 11, DDown = 12, DLeft = 13, DRight = 14, Misc = 15, ExtraBase = 16, AxisBase = 32, Count = 44;
    /// <summary>Axes of <see cref="PadState"/>: sticks -32768..32767 (Y: up = positive), triggers 0..32767.</summary>
    public const int AxLX = 0, AxLY = 1, AxRX = 2, AxRY = 3, AxLT = 4, AxRT = 5;

    public static int Axis(int axis, bool negative) => AxisBase + axis * 2 + (negative ? 1 : 0);
    public static readonly int LStickRight = Axis(AxLX, false), LStickLeft = Axis(AxLX, true), LStickUp = Axis(AxLY, false), LStickDown = Axis(AxLY, true);
    public static readonly int RStickRight = Axis(AxRX, false), RStickLeft = Axis(AxRX, true), RStickUp = Axis(AxRY, false), RStickDown = Axis(AxRY, true);
    public static readonly int LT = Axis(AxLT, false), RT = Axis(AxRT, false);

    static readonly string[] Tokens = BuildTokens(false), Names = BuildTokens(true);

    static string[] BuildTokens(bool display)
    {
        var t = new string[Count];
        string[] b = display
            ? new[] { "A", "B", "X", "Y", "LB", "RB", "Back", "Start", "Left stick click", "Right stick click", "Guide", "D-pad Up", "D-pad Down", "D-pad Left", "D-pad Right", "Misc" }
            : new[] { "A", "B", "X", "Y", "LB", "RB", "Back", "Start", "LS", "RS", "Guide", "DpadUp", "DpadDown", "DpadLeft", "DpadRight", "Misc" };
        for (int i = 0; i < 16; i++) t[i] = b[i];
        for (int i = 0; i < 16; i++) t[ExtraBase + i] = (display ? "Button " : "Button") + (i + 1);
        string[] ax = display
            ? new[] { "Left stick Right", "Left stick Left", "Left stick Up", "Left stick Down", "Right stick Right", "Right stick Left", "Right stick Up", "Right stick Down", "LT", "LT (released)", "RT", "RT (released)" }
            : new[] { "LStickRight", "LStickLeft", "LStickUp", "LStickDown", "RStickRight", "RStickLeft", "RStickUp", "RStickDown", "LT", "LTNeg", "RT", "RTNeg" };
        for (int i = 0; i < 12; i++) t[AxisBase + i] = ax[i];
        return t;
    }

    public static string Token(int e) => e >= 0 && e < Count ? Tokens[e] : "?";
    public static string Name(int e) => e >= 0 && e < Count ? Names[e] : "?";
    public static int Parse(string s)
    {
        for (int i = 0; i < Count; i++) if (string.Equals(Tokens[i], s, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

/// <summary>One controller's state in the normalized layout (<see cref="PadElem"/>).</summary>
public struct PadState
{
    /// <summary>Bit n = button element n (0-31).</summary>
    public uint Buttons;
    public int LX, LY, RX, RY, LT, RT;

    public readonly int Axis(int a) => a switch { 0 => LX, 1 => LY, 2 => RX, 3 => RY, 4 => LT, _ => RT };
    public void SetAxis(int a, int v) { switch (a) { case 0: LX = v; break; case 1: LY = v; break; case 2: RX = v; break; case 3: RY = v; break; case 4: LT = v; break; default: RT = v; break; } }

    /// <summary>Active elements as a bit mask (bit = element index): buttons held, axis directions past <paramref name="threshold"/>.</summary>
    public readonly ulong Active(int threshold)
    {
        ulong m = Buttons;
        for (int a = 0; a < 6; a++)
        {
            int v = Axis(a);
            if (v > threshold) m |= 1UL << (PadElem.AxisBase + a * 2);
            else if (v < -threshold) m |= 1UL << (PadElem.AxisBase + a * 2 + 1);
        }
        return m;
    }
}

/// <summary>
/// One binding: a keyboard key / mouse button (Windows virtual-key code; hotkeys add Shift/Ctrl/Alt) or a controller element
/// (hotkeys may combine two, e.g. Back+RB). Serialized as text: "X", "Shift+F12", "Mouse Left", "Pad A", "Pad Back+RB".
/// </summary>
public readonly struct Bind : IEquatable<Bind>
{
    public const int KindNone = 0, KindKey = 1, KindPad = 2;
    public const int ModShift = 1, ModCtrl = 2, ModAlt = 4;
    public readonly int Kind;
    /// <summary>Virtual-key code (key) or element (pad).</summary>
    public readonly int Code;
    /// <summary>Key: ModShift | ModCtrl | ModAlt. Pad: second element + 1 of a combo, 0 = single element.</summary>
    public readonly int Mod;

    Bind(int kind, int code, int mod) { Kind = kind; Code = code; Mod = mod; }
    public static Bind Key(int vk, int mods = 0) => vk is > 0 and < 256 ? new(KindKey, vk, mods & 7) : default;
    public static Bind Pad(int elem, int second = -1) => elem is >= 0 and < PadElem.Count
        ? new(KindPad, elem, second is >= 0 and < PadElem.Count && second != elem ? second + 1 : 0) : default;
    public bool IsNone => Kind == KindNone;
    public bool IsKey => Kind == KindKey;
    public bool IsPad => Kind == KindPad;
    public bool IsMouse => Kind == KindKey && Vk.IsMouse(Code);
    public bool IsCombo => Kind == KindPad && Mod != 0;
    public int Second => Kind == KindPad ? Mod - 1 : -1;
    /// <summary>Pad element mask that must all be held.</summary>
    public ulong PadMask => Kind != KindPad ? 0 : 1UL << Code | (Mod != 0 ? 1UL << (Mod - 1) : 0);

    public bool Equals(Bind o) => Kind == o.Kind && Code == o.Code && Mod == o.Mod;
    public override bool Equals(object? o) => o is Bind b && Equals(b);
    public override int GetHashCode() => HashCode.Combine(Kind, Code, Mod);
    public static bool operator ==(Bind a, Bind b) => a.Equals(b);
    public static bool operator !=(Bind a, Bind b) => !a.Equals(b);

    static string Mods(int m) => ((m & ModCtrl) != 0 ? "Ctrl+" : "") + ((m & ModAlt) != 0 ? "Alt+" : "") + ((m & ModShift) != 0 ? "Shift+" : "");

    /// <summary>Settings text (parsed back by <see cref="Parse"/>).</summary>
    public override string ToString() => Kind switch
    {
        KindKey => Mods(Mod) + Vk.Token(Code),
        KindPad => "Pad " + PadElem.Token(Code) + (Mod != 0 ? "+" + PadElem.Token(Mod - 1) : ""),
        _ => "",
    };

    /// <summary>Text for the user (menus, dialog), with the button names of the connected controllers (<see cref="PadLabels.Default"/>).</summary>
    public string Display => Kind switch
    {
        KindKey => Mods(Mod) + Vk.Name(Code),
        KindPad => "Pad " + PadLabels.Name(Code) + (Mod != 0 ? " + " + PadLabels.Name(Mod - 1) : ""),
        _ => "",
    };

    public static Bind Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return default;
        s = s.Trim();
        if (s.StartsWith("Pad ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = s[4..].Split('+');
            int a = PadElem.Parse(parts[0].Trim()), b = parts.Length > 1 ? PadElem.Parse(parts[1].Trim()) : -1;
            if (a < 0 || parts.Length > 2 || (parts.Length == 2 && b < 0)) return default;
            return Pad(a, b);
        }
        int mods = 0;
        while (true)
        {
            if (s.StartsWith("Ctrl+", StringComparison.OrdinalIgnoreCase) && s.Length > 5) { mods |= ModCtrl; s = s[5..]; }
            else if (s.StartsWith("Alt+", StringComparison.OrdinalIgnoreCase) && s.Length > 4) { mods |= ModAlt; s = s[4..]; }
            else if (s.StartsWith("Shift+", StringComparison.OrdinalIgnoreCase) && s.Length > 6) { mods |= ModShift; s = s[6..]; }
            else break;
        }
        int vk = Vk.Parse(s);
        return vk > 0 ? Key(vk, mods) : default;
    }
}

/// <summary>Windows virtual-key codes: names for the settings file and the UI (same values as WinForms Keys).</summary>
public static class Vk
{
    public const int LButton = 1, RButton = 2, MButton = 4, XButton1 = 5, XButton2 = 6, Back = 8, Tab = 9, Return = 13, Shift = 0x10, Control = 0x11, Menu = 0x12,
        Escape = 0x1B, Space = 0x20, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Delete = 0x2E, D0 = 0x30, A = 0x41, F1 = 0x70,
        LShift = 0xA0, RShift = 0xA1, LControl = 0xA2, RControl = 0xA3, LMenu = 0xA4, RMenu = 0xA5, Oem5 = 0xDC, Oemtilde = 0xC0;

    static readonly string?[] Tokens = new string?[256], Names = new string?[256];

    static Vk()
    {
        void N(int vk, string token, string? name = null) { Tokens[vk] = token; Names[vk] = name ?? token; }
        N(1, "Mouse Left", "Left mouse button"); N(2, "Mouse Right", "Right mouse button"); N(4, "Mouse Middle", "Middle mouse button");
        N(5, "Mouse X1", "Mouse button 4"); N(6, "Mouse X2", "Mouse button 5");
        N(8, "Backspace"); N(9, "Tab"); N(0x0C, "Clear"); N(13, "Enter"); N(0x10, "Shift"); N(0x11, "Ctrl"); N(0x12, "Alt"); N(0x13, "Pause"); N(0x14, "CapsLock", "Caps Lock");
        N(0x1B, "Escape", "Esc"); N(0x20, "Space"); N(0x21, "PageUp", "Page Up"); N(0x22, "PageDown", "Page Down"); N(0x23, "End"); N(0x24, "Home");
        N(0x25, "Left"); N(0x26, "Up"); N(0x27, "Right"); N(0x28, "Down"); N(0x2C, "PrintScreen", "Print Screen"); N(0x2D, "Insert"); N(0x2E, "Delete");
        for (int i = 0; i < 10; i++) N(0x30 + i, ((char)('0' + i)).ToString());
        for (int i = 0; i < 26; i++) N(0x41 + i, ((char)('A' + i)).ToString());
        N(0x5B, "LWin", "Left Windows"); N(0x5C, "RWin", "Right Windows"); N(0x5D, "Apps", "Menu key");
        for (int i = 0; i < 10; i++) N(0x60 + i, "Num" + i, "Numpad " + i);
        N(0x6A, "Num*", "Numpad *"); N(0x6B, "Num+", "Numpad +"); N(0x6C, "NumSeparator", "Numpad separator"); N(0x6D, "Num-", "Numpad -"); N(0x6E, "Num.", "Numpad ."); N(0x6F, "Num/", "Numpad /");
        for (int i = 0; i < 24; i++) N(0x70 + i, "F" + (i + 1));
        N(0x90, "NumLock", "Num Lock"); N(0x91, "ScrollLock", "Scroll Lock");
        N(0xA0, "LShift", "Left Shift"); N(0xA1, "RShift", "Right Shift"); N(0xA2, "LCtrl", "Left Ctrl"); N(0xA3, "RCtrl", "Right Ctrl"); N(0xA4, "LAlt", "Left Alt"); N(0xA5, "RAlt", "Right Alt");
        N(0xBA, ";"); N(0xBB, "="); N(0xBC, ","); N(0xBD, "-"); N(0xBE, "."); N(0xBF, "/"); N(0xC0, "`"); N(0xDB, "["); N(0xDC, "\\"); N(0xDD, "]"); N(0xDE, "'"); N(0xE2, "OEM102", "\\ (102nd key)");
    }

    public static bool IsMouse(int vk) => vk is 1 or 2 or 4 or 5 or 6;
    public static bool IsModifier(int vk) => vk is >= 0x10 and <= 0x12 or >= 0xA0 and <= 0xA5;
    public static string Token(int vk) => vk is > 0 and < 256 && Tokens[vk] != null ? Tokens[vk]! : "VK" + vk;
    public static string Name(int vk) => vk is > 0 and < 256 && Names[vk] != null ? Names[vk]! : "Key " + vk;

    public static int Parse(string s)
    {
        for (int i = 1; i < 256; i++) if (Tokens[i] != null && string.Equals(Tokens[i], s, StringComparison.OrdinalIgnoreCase)) return i;
        if (s.StartsWith("VK", StringComparison.OrdinalIgnoreCase) && int.TryParse(s.AsSpan(2), out int v) && v is > 0 and < 256) return v;
        return 0;
    }

    /// <summary>Keys of the Power Pad mat grid (1-4 / Q-R / A-F): bindings on them are ignored while a Power Pad is plugged in.</summary>
    public static readonly int[] PowerPadKeys = { 0x31, 0x32, 0x33, 0x34, 'Q', 'W', 'E', 'R', 'A', 'S', 'D', 'F' };
    static readonly bool[] PowerPadSet = Build();
    static bool[] Build() { var b = new bool[256]; foreach (var k in PowerPadKeys) b[k] = true; return b; }
    public static bool IsPowerPadKey(int vk) => vk is >= 0 and < 256 && PowerPadSet[vk];
}

/// <summary>Reads keyboard / mouse buttons (GetAsyncKeyState in the app; a fake in tests).</summary>
public abstract class KeyReader
{
    public abstract bool Down(int vk);
    public int Mods() => (Down(Vk.Shift) ? Bind.ModShift : 0) | (Down(Vk.Control) ? Bind.ModCtrl : 0) | (Down(Vk.Menu) ? Bind.ModAlt : 0);
}

/// <summary>Which devices drive one player, and the player's controller bindings.</summary>
public sealed class PlayerMap
{
    /// <summary>Keyboard profile: 0 = none, 1 or 2 (two people can share one keyboard).</summary>
    public int Keyboard;
    /// <summary>"" = no controller, <see cref="InputMap.AnyController"/>, or a device id ("xinput:0", "hid:\\?\hid#vid_054c...").</summary>
    public string Controller = InputMap.AnyController;
    /// <summary>Name of the assigned controller, to show it while it is disconnected.</summary>
    public string ControllerName = "";
    /// <summary>Controller bindings [NesButton, slot].</summary>
    public readonly Bind[,] Pad = new Bind[InputMap.Buttons, InputMap.Slots];

    public PlayerMap Clone()
    {
        var p = new PlayerMap { Keyboard = Keyboard, Controller = Controller, ControllerName = ControllerName };
        Array.Copy(Pad, p.Pad, Pad.Length);
        return p;
    }
}

/// <summary>
/// Every binding: players 1-8 (devices + controller bindings; players 5-8 for the multitaps and netplay), keyboard profiles 1-2,
/// hotkeys, stick threshold. A settings file written for four players loads with players 5-8 at their defaults.
/// <see cref="Defaults"/> reproduces the original hard-coded input exactly.
/// </summary>
public sealed class InputMap
{
    public const int Players = 8, Slots = 2, Profiles = 2;
    public const string AnyController = "any";
    public static readonly int Buttons = Enum.GetValues<NesButton>().Length;
    public static readonly int HotkeyCount = Enum.GetValues<Hotkey>().Length;
    public const int DefaultStickThreshold = 16000;

    public readonly PlayerMap[] Player = [.. Enumerable.Range(0, Players).Select(_ => new PlayerMap())];
    /// <summary>Keyboard profile bindings [profile 0-1][NesButton, slot]; keys or mouse buttons.</summary>
    public readonly Bind[][,] Keyboard = { new Bind[Buttons, Slots], new Bind[Buttons, Slots] };
    /// <summary>Hotkey bindings [Hotkey, slot].</summary>
    public readonly Bind[,] Hotkeys = new Bind[HotkeyCount, Slots];
    /// <summary>Stick / trigger travel (0-32767) past which a direction counts as pressed.</summary>
    public int StickThreshold = DefaultStickThreshold;
    /// <summary>Controllers keep working while another program has the focus (keyboard and mouse never do).</summary>
    public bool BackgroundControllers;
    /// <summary>PlayStation controllers' light bar (and DualSense player lights) show the player they drive.</summary>
    public bool PlayerLights = true;
    /// <summary>What LB / RB do on a console whose pad has no button on them (<see cref="ShoulderRole"/>; off by default: LB / RB are often the turbo or the L / R rows).</summary>
    public ShoulderRole UpperShoulders = ShoulderRole.None;
    /// <summary>What LT / RT do on a console whose pad has no button on them: rewind / fast-forward by default.</summary>
    public ShoulderRole LowerShoulders = ShoulderRole.RewindFastForward;

    public static bool IsHeld(Hotkey h) => h is Hotkey.FastForward or Hotkey.Rewind or Hotkey.VsCoin1 or Hotkey.VsCoin2 or Hotkey.VsService or Hotkey.Microphone
        or Hotkey.PokemonMiniShake or Hotkey.ArcadeCoin3 or Hotkey.ArcadeCoin4 or Hotkey.ArcadeTest or Hotkey.ArcadeTilt;

    public static string ButtonName(NesButton b) => b switch
    {
        NesButton.TurboA => "Turbo A", NesButton.TurboB => "Turbo B",
        NesButton.SnesA => "Super NES A", NesButton.SnesB => "Super NES B", NesButton.SnesX => "Super NES X", NesButton.SnesY => "Super NES Y",
        NesButton.VbRightUp => "Right d-pad Up", NesButton.VbRightDown => "Right d-pad Down", NesButton.VbRightLeft => "Right d-pad Left",
        NesButton.VbRightRight => "Right d-pad Right",
        >= NesButton.MjA and <= NesButton.MjN => "Mahjong " + (char)('A' + (b - NesButton.MjA)),
        NesButton.MjKan => "Mahjong Kan", NesButton.MjPon => "Mahjong Pon", NesButton.MjChii => "Mahjong Chii",
        NesButton.MjRiichi => "Mahjong Riichi", NesButton.MjRon => "Mahjong Ron",
        NesButton.PsL1 => "PlayStation L1", NesButton.PsR1 => "PlayStation R1", NesButton.PsL2 => "PlayStation L2", NesButton.PsR2 => "PlayStation R2",
        NesButton.PsL3 => "PlayStation L3", NesButton.PsR3 => "PlayStation R3", NesButton.PsAnalog => "PlayStation Analog",
        NesButton.PsLStickUp => "Left stick Up", NesButton.PsLStickDown => "Left stick Down", NesButton.PsLStickLeft => "Left stick Left",
        NesButton.PsLStickRight => "Left stick Right", NesButton.PsRStickUp => "Right stick Up", NesButton.PsRStickDown => "Right stick Down",
        NesButton.PsRStickLeft => "Right stick Left", NesButton.PsRStickRight => "Right stick Right",
        _ => b.ToString(),
    };

    /// <summary>A button's name on a console's own pad ("A" for <see cref="NesButton.SnesA"/> on the Super NES). The Sega 8-bit
    /// consoles read the NES rows: B is button 1, A button 2, Start the Master System's Pause (the Game Gear's Start), Select a
    /// second Pause / Start (SmsCore.SegaInput).</summary>
    public static string ButtonLabel(NesButton b, ConsoleSystem system) => system switch
    {
        ConsoleSystem.SuperNes => b switch
        {
            NesButton.SnesA => "A", NesButton.SnesB => "B", NesButton.SnesX => "X", NesButton.SnesY => "Y",
            _ => ButtonName(b),
        },
        ConsoleSystem.MegaDrive => b switch
        {
            NesButton.SnesY => "A", NesButton.SnesB => "B", NesButton.SnesA => "C", NesButton.L => "X", NesButton.SnesX => "Y",
            NesButton.R => "Z", NesButton.Select => "Mode",
            _ => ButtonName(b),
        },
        ConsoleSystem.PcEngine => b switch
        {
            NesButton.SnesA => "I", NesButton.SnesB => "II", NesButton.Start => "Run",
            NesButton.SnesY => "III", NesButton.SnesX => "IV", NesButton.L => "V", NesButton.R => "VI",
            _ => ButtonName(b),
        },
        ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear => b switch
        {
            NesButton.A => "2", NesButton.B => "1", NesButton.TurboA => "Turbo 2", NesButton.TurboB => "Turbo 1",
            NesButton.Start => system == ConsoleSystem.GameGear ? "Start" : "Pause",
            NesButton.Select => system == ConsoleSystem.GameGear ? "Start (second key)" : "Pause (second key)",
            _ => ButtonName(b),
        },
        // the Virtual Boy pad's own names (VbCore.VbInputLayout): two d-pads, A / B where the Super NES has them
        ConsoleSystem.VirtualBoy => b switch
        {
            NesButton.Up => "Left Up", NesButton.Down => "Left Down", NesButton.Left => "Left Left", NesButton.Right => "Left Right",
            NesButton.VbRightUp => "Right Up", NesButton.VbRightDown => "Right Down", NesButton.VbRightLeft => "Right Left", NesButton.VbRightRight => "Right Right",
            NesButton.SnesA => "A", NesButton.SnesB => "B",
            _ => ButtonName(b),
        },
        // the PlayStation pad's own names (Ps1Core.Playstation.PadButtons): the face buttons by position on the Super NES rows
        ConsoleSystem.PlayStation => b switch
        {
            NesButton.SnesB => "Cross", NesButton.SnesA => "Circle", NesButton.SnesY => "Square", NesButton.SnesX => "Triangle",
            NesButton.PsL1 => "L1", NesButton.PsR1 => "R1", NesButton.PsL2 => "L2", NesButton.PsR2 => "R2",
            NesButton.PsL3 => "L3", NesButton.PsR3 => "R3", NesButton.PsAnalog => "Analog",
            _ => ButtonName(b),
        },
        // the Nintendo 64 pad (N64Core.Nintendo64.PadButtons) on the PlayStation's rows: A / B where Cross / Square are, Z on L2,
        // the stick on the left stick's rows and the C buttons on the right stick's
        ConsoleSystem.Nintendo64 => b switch
        {
            NesButton.SnesB => "A", NesButton.SnesY => "B", NesButton.PsL2 => "Z", NesButton.PsL1 => "L", NesButton.PsR1 => "R",
            NesButton.PsLStickUp => "Stick Up", NesButton.PsLStickDown => "Stick Down", NesButton.PsLStickLeft => "Stick Left", NesButton.PsLStickRight => "Stick Right",
            NesButton.PsRStickUp => "C Up", NesButton.PsRStickDown => "C Down", NesButton.PsRStickLeft => "C Left", NesButton.PsRStickRight => "C Right",
            _ => ButtonName(b),
        },
        // the Saturn pad (SaturnCore.Saturn.PadButtons) on the PlayStation's rows: A / B / C on Cross / Circle / R1, X / Y / Z on
        // Square / Triangle / L1, L / R on L2 / R2
        ConsoleSystem.Saturn => b switch
        {
            NesButton.SnesB => "A", NesButton.SnesA => "B", NesButton.PsR1 => "C", NesButton.SnesY => "X", NesButton.SnesX => "Y",
            NesButton.PsL1 => "Z", NesButton.PsL2 => "L", NesButton.PsR2 => "R",
            _ => ButtonName(b),
        },
        // the Pokémon Mini reads the NES rows (PmCore.PmNesPad): Select is its C key, Start its power key
        ConsoleSystem.PokemonMini => b switch
        {
            NesButton.Select => "C",
            NesButton.Start => "Power",
            _ => ButtonName(b),
        },
        // the Game & Watch reads the NES rows too (GwCore.GwNesPad): its turbo B row is the Alarm key
        ConsoleSystem.GameAndWatch => b switch
        {
            NesButton.A => "Action", NesButton.B => "Time", NesButton.Start => "Game A", NesButton.Select => "Game B",
            NesButton.TurboA => "Turbo Action", NesButton.TurboB => "Alarm",
            _ => ButtonName(b),
        },
        // the Jissen Mahjong controller: its own names (the tile letters, the calls), Select and Start as they are
        JissenMahjong.SetupId => b is >= NesButton.MjA and <= NesButton.MjRon ? JissenMahjong.Names[MahjongBit(b)] : ButtonName(b),
        _ when Platforms.Find(system) is { IsBuiltIn: false } p => PluginLabel(p, b) ?? ButtonName(b),
        _ => ButtonName(b),
    };

    /// <summary>The <see cref="JissenMahjong.Buttons"/> bit a row sets (-1: none).</summary>
    public static int MahjongBit(NesButton b) => b switch
    {
        >= NesButton.MjA and <= NesButton.MjN => b - NesButton.MjA,
        NesButton.Select => JissenMahjong.Select, NesButton.Start => JissenMahjong.Start,
        >= NesButton.MjKan and <= NesButton.MjRon => JissenMahjong.Kan + (b - NesButton.MjKan),
        _ => -1,
    };

    /// <summary>A plugin platform's own name for the button a row plays (player 1's port), or null when none has that role.</summary>
    static string? PluginLabel(PlatformEntry p, NesButton b)
    {
        int role = b switch
        {
            NesButton.Up => 1, NesButton.Down => 2, NesButton.Left => 3, NesButton.Right => 4,
            NesButton.A or NesButton.SnesA => 5, NesButton.B or NesButton.SnesB => 6, NesButton.SnesX => 7, NesButton.SnesY => 8,
            NesButton.L => 9, NesButton.R => 10, NesButton.Select => 11, NesButton.Start => 12, _ => 0,
        };
        if (role == 0 || p.Info is not { } info || info.Input.Ports.Count == 0) return null;
        foreach (var btn in info.Input.Ports[0].Buttons)
            if ((int)btn.Role == role) return btn.Name;
        return null;
    }

    static readonly NesButton[] NesRows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right, NesButton.A, NesButton.B, NesButton.Select, NesButton.Start, NesButton.TurboA, NesButton.TurboB];
    static readonly NesButton[] SnesRows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right, NesButton.SnesA, NesButton.SnesB, NesButton.SnesX, NesButton.SnesY, NesButton.L, NesButton.R, NesButton.Select, NesButton.Start];
    // the Mega Drive reads the Super NES rows: its A / B / C on the Super NES's Y / B / A (the bottom row of a modern pad), X / Y / Z
    // on L / X / R, Mode on Select
    static readonly NesButton[] MdRows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right, NesButton.SnesY, NesButton.SnesB, NesButton.SnesA, NesButton.L, NesButton.SnesX, NesButton.R, NesButton.Start, NesButton.Select];
    // the PC Engine reads the NES rows (I on A, II on B, Run on Start, the turbo switches on the turbo rows) and, for six-button
    // pads, III / IV on the Super NES's Y / X and V / VI on L / R
    // the PC Engine on the Super NES rows (as the Mega Drive): I / II on the right / bottom buttons, III-VI on Y, X, L, R; no
    // turbo rows (their default keys are the Super NES X / Y keys, which no other console reads together with turbo)
    static readonly NesButton[] PceRows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right, NesButton.SnesA, NesButton.SnesB, NesButton.Select, NesButton.Start, NesButton.SnesY, NesButton.SnesX, NesButton.L, NesButton.R];
    static readonly NesButton[] GbaRows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right, NesButton.A, NesButton.B, NesButton.L, NesButton.R, NesButton.Select, NesButton.Start];
    static readonly NesButton[] VbRows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right,
        NesButton.VbRightUp, NesButton.VbRightDown, NesButton.VbRightLeft, NesButton.VbRightRight,
        NesButton.SnesA, NesButton.SnesB, NesButton.L, NesButton.R, NesButton.Select, NesButton.Start];
    // the Jissen Mahjong controller in the order its buttons sit: the tiles, then Select, Start and the calls
    static readonly NesButton[] MahjongRows = [NesButton.MjA, NesButton.MjB, NesButton.MjC, NesButton.MjD, NesButton.MjE, NesButton.MjF, NesButton.MjG,
        NesButton.MjH, NesButton.MjI, NesButton.MjJ, NesButton.MjK, NesButton.MjL, NesButton.MjM, NesButton.MjN, NesButton.Select, NesButton.Start,
        NesButton.MjKan, NesButton.MjPon, NesButton.MjChii, NesButton.MjRiichi, NesButton.MjRon];
    // the PlayStation pad: the d-pad, Cross / Circle / Square / Triangle on the Super NES rows by position, the shoulders, the
    // stick clicks, Select, Start, Analog and the sticks
    static readonly NesButton[] Ps1Rows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right,
        NesButton.SnesB, NesButton.SnesA, NesButton.SnesY, NesButton.SnesX, NesButton.PsL1, NesButton.PsR1, NesButton.PsL2, NesButton.PsR2,
        NesButton.PsL3, NesButton.PsR3, NesButton.Select, NesButton.Start, NesButton.PsAnalog,
        NesButton.PsLStickUp, NesButton.PsLStickDown, NesButton.PsLStickLeft, NesButton.PsLStickRight,
        NesButton.PsRStickUp, NesButton.PsRStickDown, NesButton.PsRStickLeft, NesButton.PsRStickRight];
    // the Nintendo 64 pad: the d-pad, A, B, Z, L, R, Start, the stick and the C buttons (PlayStation rows, labelled for the N64)
    static readonly NesButton[] N64Rows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right,
        NesButton.SnesB, NesButton.SnesY, NesButton.PsL2, NesButton.PsL1, NesButton.PsR1, NesButton.Start,
        NesButton.PsLStickUp, NesButton.PsLStickDown, NesButton.PsLStickLeft, NesButton.PsLStickRight,
        NesButton.PsRStickUp, NesButton.PsRStickDown, NesButton.PsRStickLeft, NesButton.PsRStickRight];

    // the Saturn pad: the d-pad, A B C, X Y Z, L R, Start (PlayStation rows, labelled for the Saturn)
    static readonly NesButton[] SaturnRows = [NesButton.Up, NesButton.Down, NesButton.Left, NesButton.Right,
        NesButton.SnesB, NesButton.SnesA, NesButton.PsR1, NesButton.SnesY, NesButton.SnesX, NesButton.PsL1, NesButton.PsL2, NesButton.PsR2, NesButton.Start];

    /// <summary>The actions a console reads, in the order the setup screen lists them: the NES and Game Boy the NES pad with turbo;
    /// the Super NES the D-pad, A B X Y, L R, Select, Start (its face buttons are rows of their own, so their defaults can sit
    /// where the Super NES pad has them); the Game Boy Advance the NES's A / B plus L / R; the Virtual Boy the D-pad as its left
    /// d-pad, the right d-pad's rows of its own, the Super NES's A / B (by position, as on the Super NES pad), L R, Select, Start.</summary>
    public static IReadOnlyList<NesButton> RowsFor(ConsoleSystem system) => system switch
    {
        ConsoleSystem.SuperNes => SnesRows,
        ConsoleSystem.GameBoyAdvance => GbaRows,
        ConsoleSystem.MegaDrive => MdRows,
        ConsoleSystem.PcEngine => PceRows,
        ConsoleSystem.VirtualBoy => VbRows,
        ConsoleSystem.PlayStation => Ps1Rows,
        ConsoleSystem.Nintendo64 => N64Rows,
        ConsoleSystem.Saturn => SaturnRows,
        JissenMahjong.SetupId => MahjongRows,
        _ when Platforms.Find(system) is { IsBuiltIn: false } p => p.FourFaceButtons ? SnesRows : GbaRows, // a plugin platform: by the roles it declared
        _ => NesRows,
    };

    /// <summary>Consoles reading an action (bit 0 the NES and Game Boy, 1 the Super NES, 2 the GBA, 3 the Mega Drive, 4 the Virtual
    /// Boy, 5 the PC Engine, 6 the Jissen Mahjong controller, which player 1's bindings drive instead of pad 1 while it is plugged
    /// in, 7 the PlayStation): two actions on one key only clash when one console reads both.</summary>
    public static int ConsolesOf(NesButton b) => b switch
    {
        NesButton.A or NesButton.B => 1 | 4,
        NesButton.TurboA or NesButton.TurboB => 1,
        NesButton.SnesA or NesButton.SnesB => 2 | 8 | 16 | 32 | 128,
        NesButton.SnesX or NesButton.SnesY => 2 | 8 | 32 | 128,
        NesButton.L or NesButton.R => 2 | 4 | 8 | 16 | 32,
        NesButton.VbRightUp or NesButton.VbRightDown or NesButton.VbRightLeft or NesButton.VbRightRight => 16,
        >= NesButton.MjA and <= NesButton.MjRon => 64,
        >= NesButton.PsL1 and <= NesButton.PsRStickRight => 128,
        NesButton.Select or NesButton.Start => 255,
        _ => 63 | 128,
    };
    public static string HotkeyName(Hotkey h) => h switch
    {
        Hotkey.FastForward => "Fast-forward (hold)", Hotkey.Rewind => "Rewind (hold)", Hotkey.ToggleFastForward => "Fast-forward on / off",
        Hotkey.ToggleSlowMotion => "Slow motion on / off", Hotkey.Pause => "Pause / resume", Hotkey.FrameAdvance => "Frame advance",
        Hotkey.Reset => "Reset", Hotkey.PowerCycle => "Power cycle", Hotkey.SaveState => "Save state", Hotkey.LoadState => "Load state",
        Hotkey.NextSlot => "Next state slot", Hotkey.PreviousSlot => "Previous state slot",
        >= Hotkey.Slot0 and <= Hotkey.Slot9 => "Select state slot " + (h - Hotkey.Slot0),
        Hotkey.Screenshot => "Screenshot", Hotkey.ScreenshotFiltered => "Screenshot (as displayed)", Hotkey.Fullscreen => "Fullscreen",
        Hotkey.SwitchDiskSide => "Switch disk side (FDS) / next disk", Hotkey.VsCoin1 => "Arcade: coin 1 (hold)", Hotkey.VsCoin2 => "Arcade: coin 2 (hold)",
        Hotkey.VsService => "Arcade: service (hold)", Hotkey.ArcadeCoin3 => "Arcade: coin 3 (hold)", Hotkey.ArcadeCoin4 => "Arcade: coin 4 (hold)",
        Hotkey.ArcadeTest => "Arcade: test (hold)", Hotkey.ArcadeTilt => "Arcade: tilt (hold)", Hotkey.Microphone => "Famicom microphone (hold)", Hotkey.CycleTurboRate => "Cycle turbo rate",
        Hotkey.FrameRewind => "Frame rewind (step back one frame)", Hotkey.ToggleReadOnly => "Movie: read-only playback on / off", Hotkey.PlayMovieFromStart => "Movie: play from start",
        Hotkey.TasEditor => "TAS Editor", Hotkey.ToggleFrameCounter => "OSD: frame counter", Hotkey.ToggleLagCounter => "OSD: lag counter",
        Hotkey.ToggleInputDisplay => "OSD: input display", Hotkey.ToggleRerecordCount => "OSD: rerecord count", Hotkey.ToggleMovieMode => "OSD: movie mode",
        Hotkey.RecordVideo => "Record video (start / stop)", Hotkey.ToggleInputDisplayMode => "OSD: input display text / diagram",
        Hotkey.KeyboardCapture => "Computers: keyboard capture on / off (the keyboard-mode key does it too)", Hotkey.PasteText => "Computers: paste text into the machine",
        Hotkey.PokemonMiniShake => "Pokémon Mini: shake (hold)",
        Hotkey.ToggleFamilyKeyboard => "Keyboard mode on / off (Family BASIC; a computer's keyboard capture)",
        Hotkey.CloseGame => "Close game (back to the library)", Hotkey.LoadAutoState => "Load auto state (on close)",
        >= Hotkey.ToggleLayer1 and <= Hotkey.ToggleLayer8 => "Layers: show / hide layer " + (h - Hotkey.ToggleLayer1 + 1),
        Hotkey.ResetLayers => "Layers: reset all",
        Hotkey.VolumeUp => "Volume up", Hotkey.VolumeDown => "Volume down", Hotkey.Mute => "Mute / unmute",
        Hotkey.NextFilter => "Next filter", Hotkey.PreviousFilter => "Previous filter",
        Hotkey.NextVideoSignal => "Next video signal", Hotkey.PreviousVideoSignal => "Previous video signal",
        Hotkey.NextPalette => "Next NES palette", Hotkey.PreviousPalette => "Previous NES palette",
        Hotkey.NextTvFrame => "Next TV frame", Hotkey.PreviousTvFrame => "Previous TV frame",
        _ => h.ToString(),
    };

    static void Set(Bind[,] t, int row, Bind a, Bind b = default) { t[row, 0] = a; t[row, 1] = b; }

    public static void DefaultKeyboard(int profile, Bind[,] t)
    {
        Array.Clear(t);
        static Bind K(int vk) => Bind.Key(vk);
        if (profile == 0)
        {
            Set(t, (int)NesButton.Up, K(Vk.Up)); Set(t, (int)NesButton.Down, K(Vk.Down)); Set(t, (int)NesButton.Left, K(Vk.Left)); Set(t, (int)NesButton.Right, K(Vk.Right));
            Set(t, (int)NesButton.A, K('X')); Set(t, (int)NesButton.B, K('Z')); Set(t, (int)NesButton.Select, K(Vk.RShift), K(Vk.Space)); Set(t, (int)NesButton.Start, K(Vk.Return));
            Set(t, (int)NesButton.TurboA, K('S')); Set(t, (int)NesButton.TurboB, K('A'));
            // Super NES: B / A where the NES has B / A, Y / X above them (the NES's turbo keys: no console reads both), L / R on Q / W
            Set(t, (int)NesButton.SnesB, K('Z')); Set(t, (int)NesButton.SnesA, K('X')); Set(t, (int)NesButton.SnesY, K('A')); Set(t, (int)NesButton.SnesX, K('S'));
            Set(t, (int)NesButton.L, K('Q')); Set(t, (int)NesButton.R, K('W'));
            // Virtual Boy: the right d-pad on I / K / J / L (the arrows are the left one)
            Set(t, (int)NesButton.VbRightUp, K('I')); Set(t, (int)NesButton.VbRightDown, K('K'));
            Set(t, (int)NesButton.VbRightLeft, K('J')); Set(t, (int)NesButton.VbRightRight, K('L'));
            // the Jissen Mahjong controller: each tile on its letter, but M (the microphone's key) on O; the calls on Q W T R U
            for (int i = 0; i < 14; i++) Set(t, (int)NesButton.MjA + i, K(i == 12 ? 'O' : 'A' + i));
            Set(t, (int)NesButton.MjKan, K('Q')); Set(t, (int)NesButton.MjPon, K('W')); Set(t, (int)NesButton.MjChii, K('T'));
            Set(t, (int)NesButton.MjRiichi, K('R')); Set(t, (int)NesButton.MjRon, K('U'));
            // the PlayStation: L1 / R1 on Q / W (the Super NES's L / R), L2 / R2 on C / F, L3 / R3 on B / N, Analog on ; (keys the
            // second keyboard profile leaves free), the left stick on the number pad (8 / 5 / 4 / 6), the right stick on I / K / J / L
            // (the Virtual Boy's right d-pad)
            Set(t, (int)NesButton.PsL1, K('Q')); Set(t, (int)NesButton.PsR1, K('W')); Set(t, (int)NesButton.PsL2, K('C')); Set(t, (int)NesButton.PsR2, K('F'));
            Set(t, (int)NesButton.PsL3, K('B')); Set(t, (int)NesButton.PsR3, K('N')); Set(t, (int)NesButton.PsAnalog, K(0xBA));
            Set(t, (int)NesButton.PsLStickUp, K(0x68)); Set(t, (int)NesButton.PsLStickDown, K(0x65));
            Set(t, (int)NesButton.PsLStickLeft, K(0x64)); Set(t, (int)NesButton.PsLStickRight, K(0x66));
            Set(t, (int)NesButton.PsRStickUp, K('I')); Set(t, (int)NesButton.PsRStickDown, K('K'));
            Set(t, (int)NesButton.PsRStickLeft, K('J')); Set(t, (int)NesButton.PsRStickRight, K('L'));
        }
        else
        {
            // second person on the same keyboard: left-hand cluster (W/A/S/D overlap profile 1's turbo keys: the dialog warns)
            Set(t, (int)NesButton.Up, K('W')); Set(t, (int)NesButton.Down, K('S')); Set(t, (int)NesButton.Left, K('A')); Set(t, (int)NesButton.Right, K('D'));
            Set(t, (int)NesButton.A, K('H')); Set(t, (int)NesButton.B, K('G')); Set(t, (int)NesButton.Select, K('Q')); Set(t, (int)NesButton.Start, K('E'));
            Set(t, (int)NesButton.TurboA, K('Y')); Set(t, (int)NesButton.TurboB, K('T'));
            Set(t, (int)NesButton.SnesB, K('G')); Set(t, (int)NesButton.SnesA, K('H')); Set(t, (int)NesButton.SnesY, K('T')); Set(t, (int)NesButton.SnesX, K('Y'));
            Set(t, (int)NesButton.L, K('R')); Set(t, (int)NesButton.R, K('U'));
            Set(t, (int)NesButton.PsL1, K('R')); Set(t, (int)NesButton.PsR1, K('U')); // the PlayStation's L1 / R1 where the Super NES has L / R
            // the Virtual Boy's right d-pad on the number pad (8 / 5 / 4 / 6)
            Set(t, (int)NesButton.VbRightUp, K(0x68)); Set(t, (int)NesButton.VbRightDown, K(0x65));
            Set(t, (int)NesButton.VbRightLeft, K(0x64)); Set(t, (int)NesButton.VbRightRight, K(0x66));
        }
    }

    /// <summary>The original XInput mapping: D-pad or left stick, A = A, B or X = B, Back / Start, Y = turbo A, RB = turbo B. The Super
    /// NES by position (its B is the bottom button: A, its A the right one: B, Y left: X, X top: Y), L / R = LB / RB or the triggers;
    /// the GBA's L / R the same. The Virtual Boy's left d-pad is the D-pad / left stick, its right d-pad the right stick.</summary>
    public static void DefaultPad(Bind[,] t)
    {
        Array.Clear(t);
        static Bind P(int e) => Bind.Pad(e);
        Set(t, (int)NesButton.Up, P(PadElem.DUp), P(PadElem.LStickUp)); Set(t, (int)NesButton.Down, P(PadElem.DDown), P(PadElem.LStickDown));
        Set(t, (int)NesButton.Left, P(PadElem.DLeft), P(PadElem.LStickLeft)); Set(t, (int)NesButton.Right, P(PadElem.DRight), P(PadElem.LStickRight));
        Set(t, (int)NesButton.A, P(PadElem.A)); Set(t, (int)NesButton.B, P(PadElem.B), P(PadElem.X));
        Set(t, (int)NesButton.Select, P(PadElem.Back)); Set(t, (int)NesButton.Start, P(PadElem.Start));
        Set(t, (int)NesButton.TurboA, P(PadElem.Y)); Set(t, (int)NesButton.TurboB, P(PadElem.RB));
        Set(t, (int)NesButton.SnesB, P(PadElem.A)); Set(t, (int)NesButton.SnesA, P(PadElem.B)); Set(t, (int)NesButton.SnesY, P(PadElem.X)); Set(t, (int)NesButton.SnesX, P(PadElem.Y));
        Set(t, (int)NesButton.L, P(PadElem.LB), P(PadElem.LT)); Set(t, (int)NesButton.R, P(PadElem.RB), P(PadElem.RT));
        Set(t, (int)NesButton.VbRightUp, P(PadElem.RStickUp)); Set(t, (int)NesButton.VbRightDown, P(PadElem.RStickDown));
        Set(t, (int)NesButton.VbRightLeft, P(PadElem.RStickLeft)); Set(t, (int)NesButton.VbRightRight, P(PadElem.RStickRight));
        // the PlayStation: its shoulders on the pad's, the stick clicks on the stick clicks, the sticks on the sticks (Analog has no
        // button of its own on a modern pad: it is bound to a key, and Settings > PlayStation can start the pads in analog mode)
        Set(t, (int)NesButton.PsL1, P(PadElem.LB)); Set(t, (int)NesButton.PsR1, P(PadElem.RB)); Set(t, (int)NesButton.PsL2, P(PadElem.LT)); Set(t, (int)NesButton.PsR2, P(PadElem.RT));
        Set(t, (int)NesButton.PsL3, P(PadElem.LS)); Set(t, (int)NesButton.PsR3, P(PadElem.RS));
        Set(t, (int)NesButton.PsLStickUp, P(PadElem.LStickUp)); Set(t, (int)NesButton.PsLStickDown, P(PadElem.LStickDown));
        Set(t, (int)NesButton.PsLStickLeft, P(PadElem.LStickLeft)); Set(t, (int)NesButton.PsLStickRight, P(PadElem.LStickRight));
        Set(t, (int)NesButton.PsRStickUp, P(PadElem.RStickUp)); Set(t, (int)NesButton.PsRStickDown, P(PadElem.RStickDown));
        Set(t, (int)NesButton.PsRStickLeft, P(PadElem.RStickLeft)); Set(t, (int)NesButton.PsRStickRight, P(PadElem.RStickRight));
    }

    public static void DefaultHotkeys(Bind[,] t)
    {
        Array.Clear(t);
        static Bind K(int vk, int m = 0) => Bind.Key(vk, m);
        void H(Hotkey h, Bind a, Bind b = default) => Set(t, (int)h, a, b);
        H(Hotkey.FastForward, K(Vk.Tab)); H(Hotkey.Rewind, K(Vk.Back));
        H(Hotkey.ToggleFastForward, K(Vk.Oemtilde), K(Vk.Tab, Bind.ModShift)); H(Hotkey.ToggleSlowMotion, K(Vk.Oem5));
        H(Hotkey.Pause, K('P')); H(Hotkey.FrameAdvance, K(0x75)); H(Hotkey.Reset, K('R', Bind.ModCtrl));
        H(Hotkey.SaveState, K(0x74)); H(Hotkey.LoadState, K(0x76)); H(Hotkey.NextSlot, K(0x77));
        for (int i = 0; i < 10; i++) H(Hotkey.Slot0 + i, K(Vk.D0 + i));
        H(Hotkey.Screenshot, K(0x7B)); H(Hotkey.ScreenshotFiltered, K(0x7B, Bind.ModShift));
        H(Hotkey.Fullscreen, K(0x7A), K(Vk.Return, Bind.ModAlt)); H(Hotkey.SwitchDiskSide, K(0x78));
        // the arcade panel: coins on F2 / F3 (Shift for coins 3 / 4), Service F4, Test Shift+F4. MAME's 5 / 6 (coins), 1 / 2 (Start)
        // and 9 (Service) are the state slots here; Start is each player's Start row. Tilt has no default (nothing free nearby).
        H(Hotkey.VsCoin1, K(0x71)); H(Hotkey.VsCoin2, K(0x72)); H(Hotkey.VsService, K(0x73)); H(Hotkey.Microphone, K('M'));
        H(Hotkey.ArcadeCoin3, K(0x71, Bind.ModShift)); H(Hotkey.ArcadeCoin4, K(0x72, Bind.ModShift)); H(Hotkey.ArcadeTest, K(0x73, Bind.ModShift));
        H(Hotkey.FrameRewind, K(0x75, Bind.ModShift)); H(Hotkey.ToggleReadOnly, K('R', Bind.ModCtrl | Bind.ModShift));
        H(Hotkey.PlayMovieFromStart, K('P', Bind.ModCtrl | Bind.ModShift)); H(Hotkey.TasEditor, K('T', Bind.ModCtrl | Bind.ModShift));
        H(Hotkey.ToggleFrameCounter, K(0xBE)); H(Hotkey.ToggleInputDisplay, K(0xBC)); H(Hotkey.ToggleLagCounter, K(0xBE, Bind.ModShift));
        H(Hotkey.ToggleRerecordCount, K(0xBC, Bind.ModShift)); H(Hotkey.ToggleMovieMode, K(0xBF));
        H(Hotkey.RecordVideo, K(0x7B, Bind.ModCtrl)); // Ctrl+F12, beside the screenshot keys
        H(Hotkey.ToggleInputDisplayMode, K(0xBC, Bind.ModCtrl | Bind.ModShift)); // Ctrl+Shift+comma, beside the input display's comma (Ctrl+comma opens Settings)
        H(Hotkey.PasteText, K('V', Bind.ModCtrl | Bind.ModShift));
        H(Hotkey.PokemonMiniShake, K('V')); // beside the Pokémon Mini's buttons on Z / X (no other key uses V)
        H(Hotkey.ToggleFamilyKeyboard, K(0x91)); // Scroll Lock: no Family BASIC key sits there, and nothing else uses it
        H(Hotkey.CloseGame, K('W', Bind.ModCtrl)); // Ctrl+W closes a document elsewhere too
        H(Hotkey.LoadAutoState, K(0x76, Bind.ModShift)); // Shift+F7, beside Load state (F7)
    }

    /// <summary>Player defaults: player 1 = keyboard profile 1; every player takes "any unassigned controller", which hands
    /// XInput controller n to player n+1 first (the original fixed assignment) and other controllers to players without one.</summary>
    public static void DefaultPlayer(int p, PlayerMap m)
    {
        m.Keyboard = p == 0 ? 1 : 0;
        m.Controller = AnyController;
        m.ControllerName = "";
        DefaultPad(m.Pad);
    }

    public static InputMap Defaults()
    {
        var m = new InputMap();
        for (int p = 0; p < Players; p++) DefaultPlayer(p, m.Player[p]);
        for (int k = 0; k < Profiles; k++) DefaultKeyboard(k, m.Keyboard[k]);
        DefaultHotkeys(m.Hotkeys);
        return m;
    }

    public InputMap Clone()
    {
        var m = new InputMap { StickThreshold = StickThreshold, BackgroundControllers = BackgroundControllers, PlayerLights = PlayerLights, UpperShoulders = UpperShoulders, LowerShoulders = LowerShoulders };
        for (int p = 0; p < Players; p++) m.Player[p] = Player[p].Clone();
        for (int k = 0; k < Profiles; k++) Array.Copy(Keyboard[k], m.Keyboard[k], Keyboard[k].Length);
        Array.Copy(Hotkeys, m.Hotkeys, Hotkeys.Length);
        return m;
    }

    // ---------------------------------------------------------------- settings.json
    static Dictionary<string, List<string>> Save<T>(Bind[,] t) where T : struct, Enum
    {
        var d = new Dictionary<string, List<string>>();
        foreach (var v in Enum.GetValues<T>())
        {
            int r = Convert.ToInt32(v, CultureInfo.InvariantCulture);
            var l = new List<string>();
            for (int s = 0; s < Slots; s++) if (!t[r, s].IsNone) l.Add(t[r, s].ToString());
            d[v.ToString()] = l;
        }
        return d;
    }

    /// <summary>Rows present in the file replace the defaults already in <paramref name="t"/> (an empty list = unbound); missing rows keep them.</summary>
    static void Load<T>(Dictionary<string, List<string>>? d, Bind[,] t, bool keys, bool pads) where T : struct, Enum
    {
        if (d == null) return;
        foreach (var (name, list) in d)
        {
            if (!Enum.TryParse<T>(name, true, out var v)) continue;
            int r = Convert.ToInt32(v, CultureInfo.InvariantCulture);
            if (r < 0 || r >= t.GetLength(0)) continue;
            t[r, 0] = t[r, 1] = default;
            int s = 0;
            foreach (var str in list ?? new())
            {
                var b = Bind.Parse(str);
                if (b.IsNone || (b.IsKey && !keys) || (b.IsPad && !pads) || s >= Slots) continue;
                t[r, s++] = b;
            }
        }
    }

    public InputMapSettings ToSettings()
    {
        var s = new InputMapSettings { StickThreshold = StickThreshold, BackgroundControllers = BackgroundControllers, PlayerLights = PlayerLights, UpperShoulders = UpperShoulders.ToString(), LowerShoulders = LowerShoulders.ToString() };
        foreach (var p in Player)
            s.Players.Add(new PlayerSettings { Keyboard = p.Keyboard, Controller = p.Controller, ControllerName = p.ControllerName, Pad = Save<NesButton>(p.Pad) });
        foreach (var k in Keyboard) s.Keyboards.Add(Save<NesButton>(k));
        s.Hotkeys = Save<Hotkey>(Hotkeys);
        return s;
    }

    /// <summary>Settings (null = an old settings.json without bindings) to a map; anything missing keeps its default.</summary>
    public static InputMap FromSettings(InputMapSettings? s)
    {
        var m = Defaults();
        if (s == null) return m;
        m.StickThreshold = Math.Clamp(s.StickThreshold, 1000, 32000);
        m.BackgroundControllers = s.BackgroundControllers;
        m.PlayerLights = s.PlayerLights;
        if (Enum.TryParse<ShoulderRole>(s.UpperShoulders, true, out var up) && Enum.IsDefined(up)) m.UpperShoulders = up;
        if (Enum.TryParse<ShoulderRole>(s.LowerShoulders, true, out var low) && Enum.IsDefined(low)) m.LowerShoulders = low;
        if (s.Players != null)
            for (int p = 0; p < Players && p < s.Players.Count; p++)
            {
                var ps = s.Players[p];
                if (ps == null) continue;
                m.Player[p].Keyboard = Math.Clamp(ps.Keyboard, 0, Profiles);
                m.Player[p].Controller = ps.Controller ?? "";
                m.Player[p].ControllerName = ps.ControllerName ?? "";
                Load<NesButton>(ps.Pad, m.Player[p].Pad, false, true);
            }
        if (s.Keyboards != null)
            for (int k = 0; k < Profiles && k < s.Keyboards.Count; k++) Load<NesButton>(s.Keyboards[k], m.Keyboard[k], true, false);
        Load<Hotkey>(s.Hotkeys, m.Hotkeys, true, true);
        return m;
    }

    // ---------------------------------------------------------------- descriptions
    /// <summary>"X / Z" style text of a table row (both slots), "" if unbound.</summary>
    public static string Describe(Bind[,] t, int row, string sep = " / ")
    {
        string a = t[row, 0].Display, b = t[row, 1].Display;
        return a.Length > 0 && b.Length > 0 ? a + sep + b : a + b;
    }
    public string HotkeyText(Hotkey h, string sep = " / ") => Describe(Hotkeys, (int)h, sep);

    /// <summary>Short text of what drives a player's NES button (keyboard profile + controller), e.g. "S, pad Y".</summary>
    public string ButtonText(int player, NesButton b)
    {
        var parts = new List<string>();
        var pl = Player[player];
        if (pl.Keyboard > 0) { string k = Describe(Keyboard[pl.Keyboard - 1], (int)b); if (k.Length > 0) parts.Add(k); }
        if (pl.Controller.Length > 0) { string c = Describe(pl.Pad, (int)b); if (c.Length > 0) parts.Add(c); }
        return parts.Count == 0 ? "unbound" : string.Join(", ", parts);
    }
}

/// <summary>settings.json form of <see cref="InputMap"/> (Settings.InputMap; null in files written before remapping existed).</summary>
public sealed class InputMapSettings
{
    public List<PlayerSettings> Players { get; set; } = new();
    /// <summary>Keyboard profiles 1-2: NesButton name -> bindings ("X", "Mouse Left", ...).</summary>
    public List<Dictionary<string, List<string>>> Keyboards { get; set; } = new();
    /// <summary>Hotkey name -> bindings ("F5", "Shift+F12", "Pad Back+RB", ...).</summary>
    public Dictionary<string, List<string>> Hotkeys { get; set; } = new();
    public int StickThreshold { get; set; } = InputMap.DefaultStickThreshold;
    public bool BackgroundControllers { get; set; }
    /// <summary>PlayStation light bars show the player colour (absent in older files: on).</summary>
    public bool PlayerLights { get; set; } = true;
    /// <summary>LB / RB on consoles without such buttons (<see cref="ShoulderRole"/> name; absent in older files: None).</summary>
    public string UpperShoulders { get; set; } = nameof(ShoulderRole.None);
    /// <summary>LT / RT on consoles without such buttons (absent in older files: rewind / fast-forward).</summary>
    public string LowerShoulders { get; set; } = nameof(ShoulderRole.RewindFastForward);
}

public sealed class PlayerSettings
{
    public int Keyboard { get; set; }
    public string Controller { get; set; } = InputMap.AnyController;
    public string ControllerName { get; set; } = "";
    public Dictionary<string, List<string>> Pad { get; set; } = new();
}

/// <summary>A controller as the assignment logic sees it.</summary>
public readonly record struct PadInfo(string Id, string TypeKey, string Name);

/// <summary>
/// Player &lt;-&gt; controller assignment, by stable device id:
/// 1. a player's explicit controller drives it whenever that device is connected (whatever its position in the list);
/// 2. if it is not connected, a connected controller of the same type (vendor/product) that nobody names takes its place
///    (the same pad plugged into another USB port gets another id);
/// 3. "any unassigned controller" players: XInput controller n goes to player n+1 if that player takes "any" (the original
///    fixed assignment), then the remaining controllers are dealt one per "any" player without a controller, in player order;
///    controllers left over after that also drive the first "any" player.
/// </summary>
public static class PadAssigner
{
    /// <summary>For each player, indexes into <paramref name="pads"/> (connected controllers, any order).</summary>
    public static int[][] Assign(IReadOnlyList<PadInfo> pads, InputMap map)
    {
        int n = pads.Count;
        var owner = new int[n];
        Array.Fill(owner, -1);
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in map.Player) if (p.Controller.Length > 0 && p.Controller != InputMap.AnyController) named.Add(p.Controller);
        // 1. exact ids
        for (int pl = 0; pl < InputMap.Players; pl++)
        {
            string c = map.Player[pl].Controller;
            if (c.Length == 0 || c == InputMap.AnyController) continue;
            for (int i = 0; i < n; i++) if (owner[i] < 0 && string.Equals(pads[i].Id, c, StringComparison.OrdinalIgnoreCase)) { owner[i] = pl; break; }
        }
        // 2. same type stands in for a disconnected explicit controller
        for (int pl = 0; pl < InputMap.Players; pl++)
        {
            string c = map.Player[pl].Controller;
            if (c.Length == 0 || c == InputMap.AnyController || Array.IndexOf(owner, pl) >= 0) continue;
            string type = TypeOfId(c);
            if (type.Length == 0) continue;
            for (int i = 0; i < n; i++)
                if (owner[i] < 0 && !named.Contains(pads[i].Id) && string.Equals(pads[i].TypeKey, type, StringComparison.OrdinalIgnoreCase)) { owner[i] = pl; break; }
        }
        // 3. "any"
        var any = new List<int>();
        for (int pl = 0; pl < InputMap.Players; pl++) if (map.Player[pl].Controller == InputMap.AnyController) any.Add(pl);
        if (any.Count > 0)
        {
            foreach (int pl in any)
                for (int i = 0; i < n; i++)
                    if (owner[i] < 0 && !named.Contains(pads[i].Id) && string.Equals(pads[i].Id, "xinput:" + pl, StringComparison.OrdinalIgnoreCase)) { owner[i] = pl; break; }
            foreach (int pl in any)
            {
                if (Array.IndexOf(owner, pl) >= 0) continue;
                for (int i = 0; i < n; i++) if (owner[i] < 0 && !named.Contains(pads[i].Id)) { owner[i] = pl; break; }
            }
            for (int i = 0; i < n; i++) if (owner[i] < 0 && !named.Contains(pads[i].Id)) owner[i] = any[0];
        }
        var res = new int[InputMap.Players][];
        for (int pl = 0; pl < InputMap.Players; pl++)
        {
            int c = 0;
            for (int i = 0; i < n; i++) if (owner[i] == pl) c++;
            res[pl] = new int[c];
            c = 0;
            for (int i = 0; i < n; i++) if (owner[i] == pl) res[pl][c++] = i;
        }
        return res;
    }

    /// <summary>Type key of a device id: "xinput" for "xinput:N"; "hid:vvvv:pppp" from the vid_/pid_ of a HID path; "" if unknown.</summary>
    public static string TypeOfId(string id)
    {
        if (id.StartsWith("xinput:", StringComparison.OrdinalIgnoreCase)) return "xinput";
        int v = id.IndexOf("vid_", StringComparison.OrdinalIgnoreCase), p = id.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
        if (v >= 0 && p >= 0 && v + 8 <= id.Length && p + 8 <= id.Length)
            return string.Concat("hid:", id.AsSpan(v + 4, 4), ":", id.AsSpan(p + 4, 4)).ToLowerInvariant();
        // Bluetooth HID paths spell it "VID&0002054c_PID&09cc" (4-digit vendor-id source, then the vendor id)
        v = id.IndexOf("vid&", StringComparison.OrdinalIgnoreCase); p = id.IndexOf("pid&", StringComparison.OrdinalIgnoreCase);
        if (v >= 0 && p >= 0 && v + 12 <= id.Length && p + 8 <= id.Length)
            return string.Concat("hid:", id.AsSpan(v + 8, 4), ":", id.AsSpan(p + 4, 4)).ToLowerInvariant();
        return "";
    }
}

/// <summary>
/// Compiled bindings for the emulation thread: flat arrays, no allocation per frame. Rebuilt (UI thread) whenever the map changes.
/// </summary>
public sealed class InputResolver
{
    public const int TurboABit = 0x100, TurboBBit = 0x200;

    readonly int _buttons = InputMap.Buttons;
    readonly int[] _keys;        // [profile][button][slot] vk (0 = none)
    readonly int[] _pad;         // [player][button][slot] element (-1 = none)
    readonly int[] _kbProfile;   // per player 0-2
    readonly bool[] _hasPad;     // player has a controller source
    readonly Bind[] _hot;        // [hotkey][slot]
    readonly ulong[] _padHotMask;// [hotkey] union of the hotkey's pad elements (for combo suppression)
    public readonly int Threshold;
    public readonly bool Background;
    public readonly InputMap Map;

    public InputResolver(InputMap m)
    {
        Map = m.Clone();
        int nb = _buttons;
        _keys = new int[InputMap.Profiles * nb * InputMap.Slots];
        for (int k = 0; k < InputMap.Profiles; k++)
            for (int b = 0; b < nb; b++)
                for (int s = 0; s < InputMap.Slots; s++)
                {
                    var bd = m.Keyboard[k][b, s];
                    _keys[(k * nb + b) * InputMap.Slots + s] = bd.IsKey ? bd.Code : 0;
                }
        _pad = new int[InputMap.Players * nb * InputMap.Slots];
        _kbProfile = new int[InputMap.Players];
        _hasPad = new bool[InputMap.Players];
        for (int p = 0; p < InputMap.Players; p++)
        {
            _kbProfile[p] = m.Player[p].Keyboard;
            _hasPad[p] = m.Player[p].Controller.Length > 0;
            for (int b = 0; b < nb; b++)
                for (int s = 0; s < InputMap.Slots; s++)
                {
                    var bd = m.Player[p].Pad[b, s];
                    _pad[(p * nb + b) * InputMap.Slots + s] = bd.IsPad ? bd.Code : -1;
                }
        }
        _hot = new Bind[InputMap.HotkeyCount * InputMap.Slots];
        _padHotMask = new ulong[InputMap.HotkeyCount];
        for (int h = 0; h < InputMap.HotkeyCount; h++)
            for (int s = 0; s < InputMap.Slots; s++) { _hot[h * InputMap.Slots + s] = m.Hotkeys[h, s]; _padHotMask[h] |= m.Hotkeys[h, s].PadMask; }
        Threshold = m.StickThreshold;
        Background = m.BackgroundControllers;
        foreach (int vk in _keys) if (vk is > 0 and < 256) _boundVk[vk] = true;
        foreach (var b in _hot) if (b.IsKey && b.Code is > 0 and < 256) _boundVk[b.Code] = true;
    }

    readonly bool[] _boundVk = new bool[256];

    /// <summary>The key (a virtual key) is bound to a pad button or a hotkey in any profile: an emulated keyboard leaves it alone
    /// unless the keyboard is captured.</summary>
    public bool KeyBound(int vk) => vk is > 0 and < 256 && _boundVk[vk];

    /// <summary>
    /// One player's buttons for the NES / Game Boy: low 8 bits = NesCore.Controller bits, plus <see cref="TurboABit"/> /
    /// <see cref="TurboBBit"/>; for the Super NES its pad bits (B Y Select Start Up Down Left Right A X L R); for the GBA its
    /// KEYINPUT bits (A B Select Start Right Left Up Down R L); for the Virtual Boy its pad bits (VbCore.VbInputLayout). <paramref name="keys"/> null = keyboard / mouse inactive (window
    /// not in front); <paramref name="padElems"/> = OR of <see cref="PadState.Active"/> of the player's controllers;
    /// <paramref name="powerPad"/> ignores keys of the mat grid.
    /// </summary>
    public int Resolve(int player, KeyReader? keys, ulong padElems, bool powerPad, ConsoleSystem system = ConsoleSystem.Nes)
    {
        long rows = ResolveRows(player, keys, padElems, powerPad, system);
        int r = 0;
        var map = system switch { ConsoleSystem.SuperNes => SnesBits, ConsoleSystem.GameBoyAdvance => GbaBits, ConsoleSystem.MegaDrive => MdBits, ConsoleSystem.VirtualBoy => VbBits, ConsoleSystem.PcEngine => PceBits, ConsoleSystem.PlayStation => Ps1Bits, ConsoleSystem.Nintendo64 => N64Bits, ConsoleSystem.Saturn => SaturnBits, _ when Platforms.IsPlugin(system) => PluginBits, _ => NesBits };
        for (int b = 0; b < map.Length; b++) if ((rows >> b & 1) != 0) r |= map[b];
        return r;
    }

    // per NesButton row: the bit it sets on each console (0 = that console does not read the row)
    static readonly int[] NesBits = [Controller.Up, Controller.Down, Controller.Left, Controller.Right, Controller.A, Controller.B, Controller.Select, Controller.Start, TurboABit, TurboBBit, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    static readonly int[] SnesBits = [1 << 4, 1 << 5, 1 << 6, 1 << 7, 0, 0, 1 << 2, 1 << 3, 0, 0, 1 << 8, 1 << 0, 1 << 9, 1 << 1, 1 << 10, 1 << 11, 0, 0, 0, 0];
    // the Mega Drive pad's bits (MdCore.Md.Button*: Up Down Left Right A B C Start X Y Z Mode)
    static readonly int[] MdBits = [1, 2, 4, 8, 0, 0, 0x800, 0x80, 0, 0, 0x40, 0x20, 0x200, 0x10, 0x100, 0x400, 0, 0, 0, 0];
    // the PC Engine pad's bits (PceCore.Pce.Button*: Up Down Left Right I II Select Run III IV V VI) by NesButton
    static readonly int[] PceBits = [1, 2, 4, 8, 0, 0, 0x40, 0x80, 0, 0, 0x10, 0x20, 0x200, 0x100, 0x400, 0x800, 0, 0, 0, 0];
    // plugin platforms: the standard controller's bits (bit n = StandardButton n + 1: Up Down Left Right A B X Y L R Select Start),
    // put on the plugin's own buttons by EmulatorHost.PluginFrame; NES A / B and the diamond's A / B are the same roles
    static readonly int[] PluginBits = [1, 2, 4, 8, 0x10, 0x20, 0x400, 0x800, 0, 0, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200, 0, 0, 0, 0];
    // the Virtual Boy pad (VbCore.VbInputLayout bit order: left d-pad, right d-pad, A, B, L, R, Start, Select)
    static readonly int[] VbBits = [1 << 0, 1 << 1, 1 << 2, 1 << 3, 0, 0, 1 << 13, 1 << 12, 0, 0, 1 << 8, 1 << 9, 0, 0, 1 << 10, 1 << 11, 1 << 4, 1 << 5, 1 << 6, 1 << 7];
    // the PlayStation pad (Ps1Core.Playstation.PadButtons: Up Down Left Right Cross Circle Square Triangle Start Select L1 R1 L2
    // R2 L3 R3), then <see cref="Ps1AnalogBit"/> and the sticks' directions from <see cref="Ps1StickBit"/> (left up, down, left,
    // right, then the right stick's)
    static readonly int[] Ps1Bits = Ps1Map();
    static int[] Ps1Map()
    {
        var m = new int[InputMap.Buttons];
        m[(int)NesButton.Up] = 1 << 0; m[(int)NesButton.Down] = 1 << 1; m[(int)NesButton.Left] = 1 << 2; m[(int)NesButton.Right] = 1 << 3;
        m[(int)NesButton.SnesB] = 1 << 4; m[(int)NesButton.SnesA] = 1 << 5; m[(int)NesButton.SnesY] = 1 << 6; m[(int)NesButton.SnesX] = 1 << 7;
        m[(int)NesButton.Start] = 1 << 8; m[(int)NesButton.Select] = 1 << 9;
        for (int i = 0; i < 6; i++) m[(int)NesButton.PsL1 + i] = 1 << (10 + i);
        m[(int)NesButton.PsAnalog] = Ps1AnalogBit;
        for (int i = 0; i < 8; i++) m[(int)NesButton.PsLStickUp + i] = Ps1StickBit << i;
        return m;
    }
    // the Nintendo 64 pad (N64Core.Nintendo64.PadButtons: A B Z Start Up Down Left Right L R C-Up C-Down C-Left C-Right), then the
    // stick's directions from <see cref="N64StickBit"/> (up, down, left, right): the host turns those into the analog stick
    static readonly int[] N64Bits = N64Map();
    static int[] N64Map()
    {
        var m = new int[InputMap.Buttons];
        m[(int)NesButton.SnesB] = 1 << 0; m[(int)NesButton.SnesY] = 1 << 1; m[(int)NesButton.PsL2] = 1 << 2; m[(int)NesButton.Start] = 1 << 3;
        m[(int)NesButton.Up] = 1 << 4; m[(int)NesButton.Down] = 1 << 5; m[(int)NesButton.Left] = 1 << 6; m[(int)NesButton.Right] = 1 << 7;
        m[(int)NesButton.PsL1] = 1 << 8; m[(int)NesButton.PsR1] = 1 << 9;
        for (int i = 0; i < 4; i++) m[(int)NesButton.PsRStickUp + i] = 1 << (10 + i);
        for (int i = 0; i < 4; i++) m[(int)NesButton.PsLStickUp + i] = N64StickBit << i;
        return m;
    }
    // the Saturn pad (SaturnCore.Saturn.PadButtons: Up Down Left Right A B C X Y Z L R Start), by its rows (InputMap.RowsFor)
    static readonly int[] SaturnBits = SaturnMap();
    static int[] SaturnMap()
    {
        var m = new int[InputMap.Buttons];
        var rows = InputMap.RowsFor(ConsoleSystem.Saturn);
        for (int i = 0; i < rows.Count; i++) m[(int)rows[i]] = 1 << i;
        return m;
    }
    /// <summary>The Nintendo 64 stick's first direction (up) in a <see cref="Resolve"/> result.</summary>
    public const int N64StickBit = 1 << 14;

    /// <summary>The PlayStation's Analog button and its first stick direction in a <see cref="Resolve"/> result.</summary>
    public const int Ps1AnalogBit = 1 << 16, Ps1StickBit = 1 << 17;
    // the rows each console reads, as masks (bit n = NesButton n): resolving allocates nothing
    static readonly long NesUse = RowMask(ConsoleSystem.Nes), SnesUse = RowMask(ConsoleSystem.SuperNes), GbaUse = RowMask(ConsoleSystem.GameBoyAdvance),
        MdUse = RowMask(ConsoleSystem.MegaDrive), VbUse = RowMask(ConsoleSystem.VirtualBoy), PceUse = RowMask(ConsoleSystem.PcEngine),
        MahjongUse = RowMask(JissenMahjong.SetupId), Ps1Use = RowMask(ConsoleSystem.PlayStation), N64Use = RowMask(ConsoleSystem.Nintendo64),
        SaturnUse = RowMask(ConsoleSystem.Saturn);
    static long RowMask(ConsoleSystem system)
    {
        long m = 0;
        foreach (var b in InputMap.RowsFor(system)) m |= 1L << (int)b;
        return m;
    }

    /// <summary>The Jissen Mahjong controller's buttons (<see cref="JissenMahjong.Buttons"/> bits) held in a
    /// <see cref="ResolveRows"/> result for <see cref="JissenMahjong.SetupId"/>.</summary>
    public static int MahjongButtons(long rows)
    {
        int r = 0;
        for (int b = 0; b < InputMap.Buttons; b++)
            if ((rows >> b & 1) != 0 && InputMap.MahjongBit((NesButton)b) is var bit and >= 0) r |= 1 << bit;
        return r;
    }
    static readonly int[] GbaBits = [1 << 6, 1 << 7, 1 << 5, 1 << 4, 1 << 0, 1 << 1, 1 << 2, 1 << 3, 0, 0, 0, 0, 0, 0, 1 << 9, 1 << 8, 0, 0, 0, 0];

    /// <summary>The player's held actions on a console: bit n = <see cref="NesButton"/> n (only the rows the console reads).</summary>
    public long ResolveRows(int player, KeyReader? keys, ulong padElems, bool powerPad, ConsoleSystem system = ConsoleSystem.Nes)
    {
        long r = 0;
        int nb = _buttons;
        long use = UseOf(system);
        int prof = _kbProfile[player];
        if (keys != null && prof > 0)
        {
            int baseK = (prof - 1) * nb * InputMap.Slots;
            for (int b = 0; b < nb; b++)
                for (int s = 0; s < InputMap.Slots; s++)
                {
                    int vk = _keys[baseK + b * InputMap.Slots + s];
                    if ((use >> b & 1) != 0 && vk != 0 && !(powerPad && Vk.IsPowerPadKey(vk)) && keys.Down(vk)) { r |= 1L << b; break; }
                }
        }
        if (padElems != 0 && _hasPad[player])
        {
            int baseP = player * nb * InputMap.Slots;
            for (int b = 0; b < nb; b++)
                for (int s = 0; s < InputMap.Slots; s++)
                {
                    int e = _pad[baseP + b * InputMap.Slots + s];
                    if ((use >> b & 1) != 0 && e >= 0 && (padElems >> e & 1) != 0) { r |= 1L << b; break; }
                }
        }
        return r;
    }

    /// <summary>The controller elements bound to the PlayStation's stick rows for <paramref name="player"/>: on the PlayStation
    /// they move its sticks and press none of its buttons (the d-pad rows' defaults share the left stick, for the other consoles).
    /// <paramref name="leftOnly"/>: the left stick's rows only (the Nintendo 64, whose C buttons are the right stick's rows).</summary>
    public ulong Ps1StickElems(int player, bool leftOnly = false)
    {
        ulong m = 0;
        if (!_hasPad[player]) return 0;
        for (int b = (int)NesButton.PsLStickUp; b <= (int)(leftOnly ? NesButton.PsLStickRight : NesButton.PsRStickRight) && b < _buttons; b++)
            for (int s = 0; s < InputMap.Slots; s++)
                if (_pad[(player * _buttons + b) * InputMap.Slots + s] is int e and >= 0 and < 64) m |= 1UL << e;
        return m;
    }

    /// <summary>How far a controller pushes a row through the row's bindings to stick or trigger directions (0-32767, the
    /// furthest of them; 0 when none is bound to one): the PlayStation's sticks follow the controller's sticks this way.</summary>
    public int AxisAmount(int player, NesButton row, in PadState state)
    {
        if (!_hasPad[player] || (int)row >= _buttons) return 0;
        int best = 0, at = (player * _buttons + (int)row) * InputMap.Slots;
        for (int s = 0; s < InputMap.Slots; s++)
        {
            int e = _pad[at + s];
            if (e < PadElem.AxisBase || e >= PadElem.Count) continue;
            int axis = (e - PadElem.AxisBase) / 2, v = state.Axis(axis);
            if (((e - PadElem.AxisBase) & 1) != 0) v = -v;
            best = Math.Max(best, Math.Min(v, 32767));
        }
        return best;
    }

    /// <summary>Opposite directions together cancel on a console's own bits (<see cref="Resolve"/>).</summary>
    public static int Clean(int b, ConsoleSystem system)
    {
        if (system == ConsoleSystem.SuperNes) return CleanPair(CleanPair(b, 1 << 4, 1 << 5), 1 << 6, 1 << 7) & 0xFFF;
        if (system == ConsoleSystem.GameBoyAdvance) return CleanPair(CleanPair(b, 1 << 6, 1 << 7), 1 << 4, 1 << 5) & 0x3FF;
        if (system == ConsoleSystem.VirtualBoy) // both d-pads
            return CleanPair(CleanPair(CleanPair(CleanPair(b, 1 << 0, 1 << 1), 1 << 2, 1 << 3), 1 << 4, 1 << 5), 1 << 6, 1 << 7) & 0x3FFF;
        if (system == ConsoleSystem.MegaDrive) return CleanPair(CleanPair(b, 1, 2), 4, 8) & 0xFFF;
        if (system == ConsoleSystem.PcEngine) return CleanPair(CleanPair(b, 1, 2), 4, 8) & 0x3FFF;
        if (system == ConsoleSystem.Saturn) return CleanPair(CleanPair(b, 1, 2), 4, 8) & 0x1FFF;
        if (system == ConsoleSystem.PlayStation) return CleanPair(CleanPair(b, 1, 2), 4, 8) & 0x1FFFFFF; // the pad, Analog, the stick directions
        if (system == ConsoleSystem.Nintendo64) // the d-pad, the C buttons and the stick's directions
            return CleanPair(CleanPair(CleanPair(CleanPair(CleanPair(CleanPair(b, 1 << 4, 1 << 5), 1 << 6, 1 << 7), 1 << 10, 1 << 11), 1 << 12, 1 << 13), 1 << 14, 1 << 15), 1 << 16, 1 << 17) & 0x3FFFF;
        if (Platforms.IsPlugin(system)) return CleanPair(CleanPair(b, 1, 2), 4, 8) & 0xFFF; // the standard controller's bits
        return Clean(b);
    }

    static int CleanPair(int b, int x, int y) => (b & (x | y)) == (x | y) ? b & ~(x | y) : b;

    /// <summary>Opposite directions together cancel (a real D-pad cannot press both; some games crash on it).</summary>
    public static byte Clean(int b)
    {
        if ((b & (Controller.Left | Controller.Right)) == (Controller.Left | Controller.Right)) b &= ~(Controller.Left | Controller.Right);
        if ((b & (Controller.Up | Controller.Down)) == (Controller.Up | Controller.Down)) b &= ~(Controller.Up | Controller.Down);
        return (byte)b;
    }

    static bool KeyBindDown(Bind b, KeyReader keys, bool powerPad)
    {
        if (!keys.Down(b.Code) || (powerPad && b.Mod == 0 && Vk.IsPowerPadKey(b.Code))) return false;
        if ((b.Mod & Bind.ModShift) != 0 && !keys.Down(Vk.Shift)) return false;
        if ((b.Mod & Bind.ModCtrl) != 0 && !keys.Down(Vk.Control)) return false;
        if ((b.Mod & Bind.ModAlt) != 0 && !keys.Down(Vk.Menu)) return false;
        return true;
    }

    /// <summary>A held hotkey (fast forward, rewind, coins, mic): any binding down (keys need their modifiers; extra modifiers are fine).</summary>
    public bool Held(Hotkey h, KeyReader? keys, ulong anyPadElems, bool powerPad)
    {
        for (int s = 0; s < InputMap.Slots; s++)
        {
            var b = _hot[(int)h * InputMap.Slots + s];
            if (b.IsKey && keys != null && KeyBindDown(b, keys, powerPad)) return true;
            if (b.IsPad && (anyPadElems & b.PadMask) == b.PadMask) return true;
        }
        return false;
    }

    /// <summary>The triggered hotkey (not a held one) for a key press with these modifiers, or -1 (window key events).</summary>
    public int MatchKey(int vk, int mods, bool powerPad)
    {
        if (powerPad && mods == 0 && Vk.IsPowerPadKey(vk)) return -1;
        for (int h = 0; h < InputMap.HotkeyCount; h++)
        {
            if (InputMap.IsHeld((Hotkey)h)) continue;
            for (int s = 0; s < InputMap.Slots; s++)
            {
                var b = _hot[h * InputMap.Slots + s];
                if (b.IsKey && b.Code == vk && b.Mod == mods) return h;
            }
        }
        return -1;
    }

    /// <summary>The controller elements that rewind, fast-forward, save or load a state on one console through the shoulder
    /// roles (<see cref="InputMap.UpperShoulders"/>, <see cref="InputMap.LowerShoulders"/>): bit = <see cref="PadElem"/>.</summary>
    public readonly record struct ShoulderMasks(ulong Rewind, ulong FastForward, ulong Save, ulong Load);

    sealed record ShoulderCache(ConsoleSystem System, ShoulderMasks Masks);
    volatile ShoulderCache? _shoulders;

    /// <summary>
    /// The shoulder roles on <paramref name="system"/>: LB / RB and LT / RT get their pair's role (left: rewind or load state,
    /// right: fast-forward or save state) only where they are free, that is bound to no button the console reads for any player
    /// and to no hotkey. So the NES's turbo B on RB keeps RB, and the Super NES's L / R keep LB / LT and RB / RT.
    /// </summary>
    public ShoulderMasks Shoulders(ConsoleSystem system)
    {
        var c = _shoulders;
        if (c != null && c.System == system) return c.Masks;
        long use = UseOf(system);
        int nb = _buttons;
        bool Free(int e)
        {
            for (int p = 0; p < InputMap.Players; p++)
            {
                if (!_hasPad[p]) continue;
                for (int b = 0; b < nb; b++)
                    for (int s = 0; s < InputMap.Slots; s++)
                        if ((use >> b & 1) != 0 && _pad[(p * nb + b) * InputMap.Slots + s] == e) return false;
            }
            foreach (var h in _hot) if (h.IsPad && (h.PadMask >> e & 1) != 0) return false;
            return true;
        }
        ulong rw = 0, ff = 0, save = 0, load = 0;
        void Role(ShoulderRole role, int left, int right)
        {
            ulong l = Free(left) ? 1UL << left : 0, r = Free(right) ? 1UL << right : 0;
            if (role == ShoulderRole.RewindFastForward) { rw |= l; ff |= r; }
            else if (role == ShoulderRole.SaveLoadState) { load |= l; save |= r; }
        }
        Role(Map.UpperShoulders, PadElem.LB, PadElem.RB);
        Role(Map.LowerShoulders, PadElem.LT, PadElem.RT);
        var m = new ShoulderMasks(rw, ff, save, load);
        _shoulders = new ShoulderCache(system, m);
        return m;
    }

    static long UseOf(ConsoleSystem system) => system switch
    {
        ConsoleSystem.SuperNes => SnesUse, ConsoleSystem.GameBoyAdvance => GbaUse, ConsoleSystem.MegaDrive => MdUse, ConsoleSystem.VirtualBoy => VbUse, ConsoleSystem.PcEngine => PceUse,
        ConsoleSystem.PlayStation => Ps1Use,
        ConsoleSystem.Nintendo64 => N64Use,
        ConsoleSystem.Saturn => SaturnUse,
        JissenMahjong.SetupId => MahjongUse,
        _ when Platforms.IsPlugin(system) && Platforms.Find(system) is { } p => p.FourFaceButtons ? SnesUse : GbaUse,
        _ => NesUse,
    };

    /// <summary>True if any triggered hotkey has a controller binding (the UI polls controllers for them only then).</summary>
    public bool HasPadHotkeys
    {
        get
        {
            for (int h = 0; h < InputMap.HotkeyCount; h++) if (!InputMap.IsHeld((Hotkey)h) && _padHotMask[h] != 0) return true;
            return Map.UpperShoulders == ShoulderRole.SaveLoadState || Map.LowerShoulders == ShoulderRole.SaveLoadState; // shoulder save / load (Shoulders)
        }
    }

    /// <summary>
    /// Triggered hotkeys whose controller binding became satisfied between two element masks (bit = Hotkey). A combo that fires
    /// suppresses single-element hotkeys on its own elements (Back+RB does not also fire an "RB" hotkey).
    /// </summary>
    public UInt128 PadEdges(ulong prev, ulong now)
    {
        UInt128 fired = 0; ulong comboElems = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int h = 0; h < InputMap.HotkeyCount; h++)
            {
                if (InputMap.IsHeld((Hotkey)h)) continue;
                for (int s = 0; s < InputMap.Slots; s++)
                {
                    var b = _hot[h * InputMap.Slots + s];
                    if (!b.IsPad || b.IsCombo != (pass == 0)) continue;
                    ulong m = b.PadMask;
                    if ((now & m) == m && (prev & m) != m)
                    {
                        if (pass == 1 && (m & comboElems) != 0) continue;
                        fired |= UInt128.One << h;
                        if (pass == 0) comboElems |= m;
                    }
                }
            }
        return fired;
    }
}

/// <summary>Where a binding lives (for conflict messages and capture).</summary>
public readonly record struct BindTarget(int Table, int Row, int Slot)
{
    /// <summary>Table: 0-1 = keyboard profile, 2-9 = player 1-8 controller, 10 = hotkeys.</summary>
    public const int Keyboard1 = 0, Keyboard2 = 1, Pad1 = 2, HotkeyTable = Pad1 + InputMap.Players;
    public bool IsHotkey => Table == HotkeyTable;
    public bool IsKeyboard => Table is Keyboard1 or Keyboard2;
    public bool IsPad => Table is >= Pad1 and < Pad1 + InputMap.Players;
    public string Describe() => Table switch
    {
        Keyboard1 or Keyboard2 => $"Keyboard {Table + 1}: {InputMap.ButtonName((NesButton)Row)}",
        HotkeyTable => "Hotkey: " + InputMap.HotkeyName((Hotkey)Row),
        _ => $"Player {Table - Pad1 + 1} controller: {InputMap.ButtonName((NesButton)Row)}",
    };
}

public static class InputConflicts
{
    /// <summary>Fixed menu shortcuts (not rebindable): Ctrl+O, Ctrl+Shift+O, Ctrl+F, Ctrl+L, Ctrl+D; Esc leaves fullscreen.</summary>
    public static readonly (Bind Key, string What)[] Reserved =
    {
        (Bind.Key('O', Bind.ModCtrl), "Open game"), (Bind.Key('O', Bind.ModCtrl | Bind.ModShift), "Library"), (Bind.Key('F', Bind.ModCtrl), "RAM Search"),
        (Bind.Key('L', Bind.ModCtrl), "Lua window"), (Bind.Key('D', Bind.ModCtrl), "Debugger"), (Bind.Key(Vk.Escape), "leave fullscreen"),
    };

    public static Bind[,] Table(InputMap m, int table) => table switch
    {
        BindTarget.Keyboard1 or BindTarget.Keyboard2 => m.Keyboard[table],
        BindTarget.HotkeyTable => m.Hotkeys,
        _ => m.Player[table - BindTarget.Pad1].Pad,
    };

    static IEnumerable<(BindTarget T, Bind B)> All(InputMap m)
    {
        for (int t = 0; t <= BindTarget.HotkeyTable; t++)
        {
            var tab = Table(m, t);
            for (int r = 0; r < tab.GetLength(0); r++)
                for (int s = 0; s < InputMap.Slots; s++)
                    if (!tab[r, s].IsNone) yield return (new BindTarget(t, r, s), tab[r, s]);
        }
    }

    /// <summary>
    /// Whether two bindings collide: the same key (game keys are read without modifiers, so a game key collides with the
    /// hotkey on the same key without modifiers), or the same controller element for two things one controller reaches.
    /// </summary>
    static bool Collide(InputMap m, BindTarget ta, Bind a, BindTarget tb, Bind b, bool[]? padPlayers)
    {
        if (ta.Table == tb.Table && ta.Row == tb.Row) return false; // two slots of one action: redundant, not a conflict
        if (!ta.IsHotkey && !tb.IsHotkey && (InputMap.ConsolesOf((NesButton)ta.Row) & InputMap.ConsolesOf((NesButton)tb.Row)) == 0)
            return false; // no console reads both (the NES's turbo A and the Super NES's X may share a key)
        if (a.IsKey && b.IsKey)
        {
            if (a.Code != b.Code) return false;
            if (ta.IsHotkey && tb.IsHotkey) return a.Mod == b.Mod;
            if (ta.IsHotkey) return a.Mod == 0;
            if (tb.IsHotkey) return b.Mod == 0;
            if (ta.Table == tb.Table) return true;
            return ProfileInUse(m, ta.Table) && ProfileInUse(m, tb.Table); // both keyboard profiles active
        }
        if (a.IsPad && b.IsPad)
        {
            if (ta.IsPad && tb.IsPad) // different players = different controllers; on the PlayStation an element bound to a stick row
                // moves the stick and presses no button (InputResolver.Ps1StickElems), so a d-pad row may share it (the default left stick)
                return ta.Table == tb.Table && a.Code == b.Code && !(IsPs1Stick(ta.Row) && IsDpad(tb.Row) || IsPs1Stick(tb.Row) && IsDpad(ta.Row));
            if (ta.IsHotkey && tb.IsHotkey) return a == b;
            // hotkey vs game button: a single element shared; combos (Back+RB) deliberately overlap game buttons
            var (h, g) = ta.IsHotkey ? (a, b) : (b, a);
            var gt = ta.IsHotkey ? tb : ta;
            return !h.IsCombo && h.Code == g.Code && PlayerHasPad(m, gt.Table - BindTarget.Pad1, padPlayers);
        }
        return false;
    }

    static bool IsPs1Stick(int row) => row is >= (int)NesButton.PsLStickUp and <= (int)NesButton.PsRStickRight;
    static bool IsDpad(int row) => row is (int)NesButton.Up or (int)NesButton.Down or (int)NesButton.Left or (int)NesButton.Right;

    static bool ProfileInUse(InputMap m, int table) => m.Player.Any(p => p.Keyboard == table + 1);

    /// <summary>
    /// Whether a player's controller buttons can clash with a controller hotkey (hotkeys are read from every controller).
    /// A player set to "no controller" never can. With <paramref name="padPlayers"/> (players that have a controller right
    /// now) only player 1 and players with a connected controller count, so one-controller setups are not warned about
    /// players 2-4's unused default mappings; null = every player with a controller setting (tests, no device info).
    /// </summary>
    static bool PlayerHasPad(InputMap m, int p, bool[]? padPlayers)
    {
        if (m.Player[p].Controller.Length == 0) return false;
        return padPlayers == null || p == 0 || padPlayers[p];
    }

    /// <summary>Players that have a connected controller under <paramref name="m"/> (for <see cref="UsesOf"/> / <see cref="All(InputMap, bool, bool[])"/>).</summary>
    public static bool[] PadPlayers(InputMap m, IReadOnlyList<PadInfo> pads)
    {
        var a = PadAssigner.Assign(pads, m);
        var res = new bool[InputMap.Players];
        for (int p = 0; p < InputMap.Players; p++) res[p] = a[p].Length > 0;
        return res;
    }

    /// <summary>Every other place that collides with binding <paramref name="b"/> placed at <paramref name="at"/> (capture warning).</summary>
    public static List<string> UsesOf(InputMap m, BindTarget at, Bind b, bool[]? padPlayers = null)
    {
        var res = new List<string>();
        if (b.IsNone) return res;
        foreach (var (t, o) in All(m))
            if (t != at && Collide(m, at, b, t, o, padPlayers)) res.Add(t.Describe());
        if (b.IsKey)
            foreach (var (k, what) in Reserved)
                if (k.Code == b.Code && (k.Mod == b.Mod || (!at.IsHotkey && k.Mod == 0))) res.Add($"{k.Display} ({what})");
        return res;
    }

    /// <summary>All conflicts in the map, one line each.</summary>
    public static List<string> All(InputMap m, bool includeReserved = true, bool[]? padPlayers = null)
    {
        var list = All(m).ToList();
        var res = new List<string>();
        for (int i = 0; i < list.Count; i++)
        {
            for (int j = i + 1; j < list.Count; j++)
                if (Collide(m, list[i].T, list[i].B, list[j].T, list[j].B, padPlayers))
                    res.Add($"{list[i].B.Display}: {list[i].T.Describe()} and {list[j].T.Describe()}");
            if (includeReserved && list[i].B.IsKey)
                foreach (var (k, what) in Reserved)
                    if (k.Code == list[i].B.Code && k.Mod == list[i].B.Mod) res.Add($"{k.Display}: {list[i].T.Describe()} and the fixed shortcut ({what})");
        }
        return res;
    }
}

/// <summary>
/// "Press a key / button / stick" capture. Keys and elements already held when capture starts are ignored until released
/// (so the click or key that started it does not bind itself). Esc cancels, Delete clears. Mouse buttons count only while
/// the pointer is over the capturing control (otherwise clicking Cancel would bind the left button).
/// </summary>
public sealed class CaptureTracker
{
    public enum Mode { Keyboard, Pad, Hotkey, AnyDevice }
    public enum State { Pending, Done, Cancelled, Cleared }

    readonly Mode _mode;
    readonly bool[] _ignoreKey = new bool[256];
    ulong[] _ignorePad = Array.Empty<ulong>();
    int _pendingMod = -1;               // hotkey mode: a modifier pressed alone
    int _firstPad = -1, _firstElem = -1; // hotkey mode: first controller element of a possible combo
    public State Result { get; private set; }
    public Bind Bind { get; private set; }
    /// <summary>Index (in the masks passed to <see cref="Feed"/>) of the controller that was pressed, -1 for keyboard.</summary>
    public int PadIndex { get; private set; } = -1;

    public CaptureTracker(Mode mode, KeyReader keys, ReadOnlySpan<ulong> pads)
    {
        _mode = mode;
        for (int vk = 1; vk < 256; vk++) _ignoreKey[vk] = keys.Down(vk);
        _ignorePad = pads.ToArray();
    }

    bool WantKeys => _mode != Mode.Pad;
    bool WantPads => _mode != Mode.Keyboard;

    static bool Skip(int vk) => vk is 0x10 or 0x11 or 0x12 or 3 or >= 0x15 and <= 0x1A or >= 0x1C and <= 0x1F or 0xE5 or 0xE7 or 0xFF or 0x5B or 0x5C;

    /// <summary>Feeds the current state; returns <see cref="Result"/>.</summary>
    public State Feed(KeyReader keys, ReadOnlySpan<ulong> pads, bool mouseOverTarget)
    {
        if (Result != State.Pending) return Result;
        if (keys.Down(Vk.Escape) && !_ignoreKey[Vk.Escape]) return Result = State.Cancelled;
        if (keys.Down(Vk.Delete) && !_ignoreKey[Vk.Delete]) return Result = State.Cleared;
        for (int vk = 1; vk < 256; vk++)
        {
            bool d = keys.Down(vk);
            if (_ignoreKey[vk]) { if (!d) _ignoreKey[vk] = false; continue; }
            if (!d || Skip(vk) || !WantKeys) continue;
            if (Vk.IsMouse(vk) && (!mouseOverTarget || _mode == Mode.AnyDevice)) continue;
            if (vk == Vk.Escape || vk == Vk.Delete) continue;
            if (Vk.IsModifier(vk) && _mode == Mode.Hotkey) { if (_pendingMod < 0) _pendingMod = vk; continue; }
            Bind = _mode == Mode.Hotkey ? Bind.Key(vk, keys.Mods()) : Bind.Key(vk);
            PadIndex = -1;
            return Result = State.Done;
        }
        if (_pendingMod > 0 && !keys.Down(_pendingMod)) { Bind = Bind.Key(_pendingMod); PadIndex = -1; return Result = State.Done; }
        if (pads.Length > _ignorePad.Length) Array.Resize(ref _ignorePad, pads.Length);
        for (int i = 0; i < pads.Length; i++)
        {
            ulong held = pads[i];
            _ignorePad[i] &= held;                  // released elements can be pressed again
            ulong fresh = held & ~_ignorePad[i];
            if (!WantPads) continue;
            if (_mode == Mode.Hotkey && _firstPad == i)
            {
                if ((held >> _firstElem & 1) == 0) { Bind = Bind.Pad(_firstElem); PadIndex = i; return Result = State.Done; }
                ulong other = fresh & ~(1UL << _firstElem);
                if (other != 0) { Bind = Bind.Pad(_firstElem, System.Numerics.BitOperations.TrailingZeroCount(other)); PadIndex = i; return Result = State.Done; }
                continue;
            }
            if (fresh == 0 || _firstPad >= 0) continue;
            int e = System.Numerics.BitOperations.TrailingZeroCount(fresh);
            if (_mode == Mode.Hotkey) { _firstPad = i; _firstElem = e; continue; }
            Bind = Bind.Pad(e);
            PadIndex = i;
            return Result = State.Done;
        }
        return Result;
    }
}

/// <summary>
/// DirectInput / HID controllers into the normalized layout (<see cref="PadElem"/>), by vendor / product. Button orders follow
/// SDL's controller database for these families; anything unknown gets the common DirectInput order (DualShock 4 / Logitech
/// D-mode: 1 = left face button, 2 = bottom, 3 = right, 4 = top, 5/6 = shoulders, 9/10 = select/start). Positions, not labels:
/// a Nintendo-style pad's bottom button (labelled B) is "A" here, like the Xbox pad's bottom button.
/// </summary>
public static class HidLayout
{
    static readonly int[] Generic = Map((1, PadElem.X), (2, PadElem.A), (3, PadElem.B), (4, PadElem.Y), (5, PadElem.LB), (6, PadElem.RB),
        (9, PadElem.Back), (10, PadElem.Start), (11, PadElem.LS), (12, PadElem.RS), (13, PadElem.Guide), (14, PadElem.Misc));
    static readonly int[] SwitchPro = Map((1, PadElem.A), (2, PadElem.B), (3, PadElem.X), (4, PadElem.Y), (5, PadElem.LB), (6, PadElem.RB),
        (9, PadElem.Back), (10, PadElem.Start), (11, PadElem.LS), (12, PadElem.RS), (13, PadElem.Guide), (14, PadElem.Misc));
    static readonly int[] EightBitDo = Map((2, PadElem.A), (1, PadElem.B), (5, PadElem.X), (4, PadElem.Y), (7, PadElem.LB), (8, PadElem.RB),
        (11, PadElem.Back), (12, PadElem.Start), (14, PadElem.LS), (15, PadElem.RS), (13, PadElem.Guide));

    /// <summary>Table raw button (1-32, index = button - 1) -> element; unnamed raw buttons 1-16 become Button n, 17+ are dropped (-1).</summary>
    static int[] Map(params (int Raw, int Elem)[] named)
    {
        var t = new int[32];
        for (int i = 0; i < 32; i++) t[i] = i < 16 ? PadElem.ExtraBase + i : -1;
        foreach (var (raw, e) in named) t[raw - 1] = e;
        return t;
    }

    public static int[] ButtonMap(int vid, int pid) => vid switch
    {
        0x057E => SwitchPro,
        0x2DC8 => EightBitDo,
        _ => Generic,
    };

    /// <summary>Friendly family name for known controllers (shown before the product string), or "".</summary>
    public static string Family(int vid, int pid) => (vid, pid) switch
    {
        (0x054C, 0x05C4 or 0x09CC or 0x0BA0) => "DualShock 4",
        (0x054C, 0x0CE6 or 0x0DF2) => "DualSense",
        (0x057E, 0x2009) => "Switch Pro Controller",
        (0x057E, _) => "Nintendo controller",
        (0x2DC8, _) => "8BitDo (D-input)",
        _ => "",
    };

    public const int UsageX = 0x30, UsageY = 0x31, UsageZ = 0x32, UsageRx = 0x33, UsageRy = 0x34, UsageRz = 0x35, UsageHat = 0x39;

    /// <summary>
    /// Axis of a generic-desktop usage given which axes the device has: X/Y = left stick; Z/Rz = right stick; with all six
    /// (DualShock 4 / DualSense) Rx/Ry are the analog triggers, otherwise Rx/Ry are the right stick when Z/Rz are missing.
    /// Returns -1 for axes not used. Y axes are inverted (HID: down = positive).
    /// </summary>
    public static int AxisFor(int usage, bool hasZ, bool hasRz, bool hasRx, bool hasRy, out bool invert, out bool trigger)
    {
        invert = trigger = false;
        bool zrz = hasZ && hasRz;
        switch (usage)
        {
            case UsageX: return PadElem.AxLX;
            case UsageY: invert = true; return PadElem.AxLY;
            case UsageZ: return zrz ? PadElem.AxRX : -1;
            case UsageRz: invert = true; return zrz ? PadElem.AxRY : -1;
            case UsageRx: if (zrz) { trigger = true; return PadElem.AxLT; } return hasRy ? PadElem.AxRX : -1;
            case UsageRy: if (zrz) { trigger = true; return PadElem.AxRT; } invert = true; return hasRx ? PadElem.AxRY : -1;
        }
        return -1;
    }

    /// <summary>Hat switch value to D-pad element bits (8-way or 4-way hats; out of range = centred).</summary>
    public static uint HatButtons(int value, int min, int max)
    {
        int n = max - min + 1, v = value - min;
        if (v < 0 || v >= n || (n != 8 && n != 4)) return 0;
        if (n == 4) v *= 2;
        const uint U = 1u << PadElem.DUp, R = 1u << PadElem.DRight, D = 1u << PadElem.DDown, L = 1u << PadElem.DLeft;
        return v switch { 0 => U, 1 => U | R, 2 => R, 3 => R | D, 4 => D, 5 => D | L, 6 => L, _ => L | U };
    }

    /// <summary>Raw value to the normalized range: sticks -32768..32767, triggers 0..32767.</summary>
    public static int Normalize(long raw, long min, long max, bool invert, bool trigger)
    {
        if (max <= min) return 0;
        double f = (raw - min) / (double)(max - min);
        f = Math.Clamp(f, 0, 1);
        if (trigger) return (int)Math.Round(f * 32767);
        int v = (int)Math.Round(f * 65535 - 32768);
        if (invert) v = -v - 1;
        return Math.Clamp(v, -32768, 32767);
    }
}

/// <summary>XINPUT_GAMEPAD into the normalized layout (identity apart from the element numbering; triggers 0-255 -> 0-32767).</summary>
public static class XInputLayout
{
    static readonly (ushort Bit, int Elem)[] Buttons =
    {
        (0x0001, PadElem.DUp), (0x0002, PadElem.DDown), (0x0004, PadElem.DLeft), (0x0008, PadElem.DRight), (0x0010, PadElem.Start), (0x0020, PadElem.Back),
        (0x0040, PadElem.LS), (0x0080, PadElem.RS), (0x0100, PadElem.LB), (0x0200, PadElem.RB), (0x1000, PadElem.A), (0x2000, PadElem.B), (0x4000, PadElem.X), (0x8000, PadElem.Y),
    };

    public static PadState ToState(ushort buttons, byte lt, byte rt, short lx, short ly, short rx, short ry)
    {
        uint b = 0;
        foreach (var (bit, e) in Buttons) if ((buttons & bit) != 0) b |= 1u << e;
        return new PadState { Buttons = b, LX = lx, LY = ly, RX = rx, RY = ry, LT = lt * 32767 / 255, RT = rt * 32767 / 255 };
    }
}
