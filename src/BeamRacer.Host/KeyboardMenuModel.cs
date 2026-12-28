using NesCore;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// The keyboard items of the Input menu and the TAS input extras, the same in the Windows app and the cross-platform app: a
/// computer's keyboard capture, symbolic typing, Paste text and Stop typing; the Family BASIC keyboard mode and tape; autofire /
/// autohold and frame rewind. Texts carry an &amp; before their access key; each action returns the status line it leaves.
/// </summary>
public static class KeyboardMenuModel
{
    // ------------------------------------------------------------------ a computer's keyboard
    public const string CaptureText = "Keyboard &capture";
    public const string CaptureTip = "Every key goes to the emulated computer, by position, not to pads or hotkeys.";
    public const string SymbolicText = "&Type characters (symbolic keyboard)";
    public const string SymbolicTip = "Type characters as written (\" is Shift+2 on a C64) instead of by key position.";
    public const string PasteText = "&Paste text into the machine";
    public const string PasteTip = "Types the clipboard's text on the emulated keyboard.";
    public const string StopText = "&Stop typing";
    public const string StopTip = "Stops typing the pasted text.";
    /// <summary>The status bar field shown while the keyboard is captured.</summary>
    public const string IndicatorText = "KEYBOARD";
    /// <summary>Why the capture, paste items are off (after " - ", STYLE.md).</summary>
    public const string NoKeyboardReason = " - this system has no keyboard";
    public const string NotTypingReason = " - nothing is being typed";

    /// <summary>The capture items show: no game loaded (settings in advance), or a system with a keyboard runs.</summary>
    public static bool ComputerItemsShow(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return !host.IsLoaded || host.HasKeyboard;
    }

    /// <summary>The keys that toggle capture: its own hotkey when bound, else the keyboard-mode key (Scroll Lock by default), which
    /// toggles capture on a computer and the Family BASIC keyboard mode on the NES.</summary>
    public static string CaptureHotkeyText(InputMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        string own = map.HotkeyText(Hotkey.KeyboardCapture);
        return own.Length > 0 ? own : map.HotkeyText(Hotkey.ToggleFamilyKeyboard);
    }

    /// <summary>The KEYBOARD field's tip, with the key that gives the keys back.</summary>
    public static string IndicatorTip(InputMap map)
    {
        string hk = CaptureHotkeyText(map);
        return "Keyboard capture: every key goes to the emulated machine. " + (hk.Length > 0 ? hk + " (Input > Keyboard capture)" : "Input > Keyboard capture") + " gives the keys back.";
    }

    /// <summary>The hotkey (a <see cref="Hotkey"/> value, -1 = none) gives the keys back while capturing or typing.</summary>
    public static bool IsCaptureToggle(int hotkey) => hotkey is (int)Hotkey.KeyboardCapture or (int)Hotkey.ToggleFamilyKeyboard;

    /// <summary>Turns keyboard capture on or off (menu, hotkey); the status line.</summary>
    public static string SetCapture(EmulatorHost host, InputMap map, bool on)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (on && !host.HasKeyboard) { host.KeyboardCapture = false; return "This system has no keyboard to capture"; }
        host.KeyboardCapture = on;
        string hk = CaptureHotkeyText(map);
        return on ? "Keyboard captured: every key goes to the machine" + (hk.Length > 0 ? " (" + hk + " to release)" : "")
                  : "Keyboard released: keys drive pads and hotkeys again";
    }

    /// <summary>The running game changed: the capture ends when the new system has no keyboard. The status line, or null when
    /// nothing changed.</summary>
    public static string? GameChanged(EmulatorHost host, InputMap map)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.KeyboardCapture && !host.HasKeyboard ? SetCapture(host, map, false) : null;
    }

    /// <summary>Puts the symbolic setting on the host (at start).</summary>
    public static void Apply(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        host.Keyboard.Symbolic = settings.KeyboardSymbolic;
    }

    /// <summary>Input &gt; Type characters: keeps the setting and applies it; the status line.</summary>
    public static string SetSymbolic(EmulatorHost host, Settings settings, bool on)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        settings.KeyboardSymbolic = on;
        host.Keyboard.Symbolic = on;
        settings.Save();
        return on ? "Keyboard: characters are typed as written" : "Keyboard: keys by position";
    }

    /// <summary>Types <paramref name="text"/> (the clipboard's, null = none) on the emulated keyboard; the status line.</summary>
    public static string Paste(EmulatorHost host, string? text)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!host.HasKeyboard) return "This system has no keyboard";
        if (string.IsNullOrEmpty(text)) return "The clipboard holds no text";
        int n = host.TypeText(text);
        return n < text.Length ? $"Typing {n} of {text.Length} characters (the rest did not fit) - Input > Stop typing cancels"
                               : $"Typing {n} characters - Input > Stop typing cancels";
    }

    /// <summary>Input &gt; Stop typing; the status line.</summary>
    public static string StopTyping(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Keyboard.Typer.Cancel();
        return "Typing stopped";
    }

    // ------------------------------------------------------------------ the Family BASIC keyboard
    public const string ModeText = "Family BASIC &keyboard mode";
    public const string ModeTip = "The PC keyboard types on the Family BASIC keyboard; only this item's key leaves it.";
    public const string NoFamilyKeyboard = "Keyboard mode needs the Family BASIC keyboard (Input > Expansion port)";
    /// <summary>Why the keyboard mode and the tape are off (after " - ").</summary>
    public const string NoFamilyKeyboardReason = " - plug in the Family BASIC keyboard first";

    /// <summary>The running game is on the NES with the Family BASIC keyboard plugged in.</summary>
    public static bool KeyboardPlugged(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.IsLoaded && host.RunningSystem == ConsoleSystem.Nes && host.Nes.InputConfig.Expansion == ExpansionDevice.FamilyBasicKeyboard;
    }

    /// <summary>The keyboard mode item can be chosen (to turn it on, or to leave it).</summary>
    public static bool ModeEnabled(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return KeyboardPlugged(host) || host.Input.KeyboardMode;
    }

    /// <summary>Turns keyboard mode on or off; the status line, or null when nothing changed.</summary>
    public static string? SetKeyboardMode(EmulatorHost host, InputMap map, bool on)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(map);
        string? refusal = null;
        if (on && !KeyboardPlugged(host)) { refusal = NoFamilyKeyboard; on = false; }
        if (host.Input.KeyboardMode == on) return refusal;
        host.Input.KeyboardMode = on;
        string toggle = map.HotkeyText(Hotkey.ToggleFamilyKeyboard);
        return on ? "Keyboard mode: typing on the Family BASIC keyboard" + (toggle.Length > 0 ? " (" + toggle + " to leave)" : "") : "Keyboard mode off";
    }

    /// <summary>
    /// A key pressed in the main window while keyboard mode may be on (<paramref name="hotkey"/>: the hotkey bound to it, -1 =
    /// none): only the toggle runs, everything else is typing. Eaten = the key is the keyboard's; the status line or null.
    /// </summary>
    public static (bool Eaten, string? Status) ModeKey(EmulatorHost host, InputMap map, int hotkey)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!host.Input.KeyboardMode) return (false, null);
        if (!KeyboardPlugged(host)) return (false, SetKeyboardMode(host, map, false));
        return (true, hotkey == (int)Hotkey.ToggleFamilyKeyboard ? SetKeyboardMode(host, map, false) : null);
    }

    /// <summary>The one key for both (<see cref="Hotkey.ToggleFamilyKeyboard"/>): a computer's capture, else the Family BASIC
    /// keyboard mode; the status line ("" when nothing changed).</summary>
    public static string ToggleKey(EmulatorHost host, InputMap map)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.HasKeyboard ? SetCapture(host, map, !host.KeyboardCapture) : SetKeyboardMode(host, map, !host.Input.KeyboardMode) ?? "";
    }

    /// <summary>The status bar's field: "KEYBOARD" while capturing, the keyboard mode hint while it is on, else "".</summary>
    public static string Indicator(EmulatorHost host, InputMap map)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(map);
        return host.KeyboardCapture && host.HasKeyboard ? IndicatorText : ModeHint(host, map);
    }

    /// <summary>The status bar's hint while the Family BASIC keyboard mode is on ("" otherwise).</summary>
    public static string ModeHint(EmulatorHost host, InputMap map)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(map);
        if (!host.Input.KeyboardMode) return "";
        string toggle = map.HotkeyText(Hotkey.ToggleFamilyKeyboard);
        return "KEYBOARD MODE" + (toggle.Length > 0 ? " (" + toggle + " to leave)" : "");
    }

    /// <summary>The status line when a game plugs the keyboard in by itself (auto-select devices).</summary>
    public static string PluggedText(InputMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return "Family BASIC keyboard plugged in: " + map.HotkeyText(Hotkey.ToggleFamilyKeyboard) + " (Input > Family BASIC keyboard mode) types on it";
    }

    // ------------------------------------------------------------------ the Family BASIC tape
    public const string TapeMenuText = "Family BASIC &tape";
    public const string TapeMenuTip = "The Data Recorder: load, play and record Family BASIC programs on tape.";
    public const string TapeLoadText = "&Load tape (.wav, .zip)…";
    public const string TapePlayText = "&Play";
    public const string TapeStopText = "&Stop";
    public const string TapeRewindText = "&Rewind";
    public const string TapeRecordText = "R&ecord to file…";
    public const string TapeLoadTitle = "Load tape";
    public const string TapeRecordTitle = "Record tape to";
    public const string TapeSaveTitle = "Save tape";
    /// <summary>The Load tape dialog's file types.</summary>
    public static readonly (string Name, string[] Patterns) TapeFiles = ("Family BASIC tape (*.wav, *.zip)", ["*.wav", "*.zip"]);
    /// <summary>The Record to file dialog's file type.</summary>
    public static readonly (string Name, string[] Patterns) TapeWavFile = ("WAV tape (*.wav)", ["*.wav"]);

    /// <summary>The name Record to file suggests.</summary>
    public static string TapeFileName(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.RomName + " tape.wav";
    }

    /// <summary>The deck can be used (the keyboard is plugged in, no netplay) and its state, read once.</summary>
    static (bool On, FamilyTape Tape) Deck(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return (KeyboardPlugged(host) && host.TapeBlocked == null, host.Tape);
    }

    public static bool CanLoadTape(EmulatorHost host) { var (on, t) = Deck(host); return on && !t.Recording; }
    public static bool CanPlayTape(EmulatorHost host) { var (on, t) = Deck(host); return on && t.HasTape && !t.Playing && !t.Recording; }
    public static bool CanStopTape(EmulatorHost host) { var (on, t) = Deck(host); return on && (t.Playing || t.Recording); }
    public static bool CanRewindTape(EmulatorHost host) { var (on, t) = Deck(host); return on && t.HasTape && !t.Recording; }
    public static bool CanRecordTape(EmulatorHost host) { var (on, t) = Deck(host); return on && !t.Recording; }

    /// <summary>Why a tape item is off (after " - "): netplay, no keyboard, else the deck's state (<paramref name="state"/>).</summary>
    public static string TapeReason(EmulatorHost host, string state)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!KeyboardPlugged(host)) return NoFamilyKeyboardReason;
        if (host.TapeBlocked != null) return " - off in netplay";
        return " - " + state;
    }

    /// <summary>The deck's state for <see cref="TapeReason"/> while a recording runs (Load, Record).</summary>
    public const string RecordingState = "a recording runs";
    /// <summary>The deck's state for <see cref="TapeReason"/> while nothing plays or records (Stop).</summary>
    public const string StoppedState = "the tape is stopped";

    /// <summary>The deck's state for <see cref="TapeReason"/>: what the Play / Rewind items wait for.</summary>
    public static string TapeWaits(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.Tape.Recording ? RecordingState : !host.Tape.HasTape ? "load a tape first" : "the tape is playing";
    }

    /// <summary>Tape &gt; Play; the status line.</summary>
    public static string PlayTape(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.TapeBlocked is { } why) return why;
        host.PlayTape();
        return "Tape playing";
    }

    /// <summary>Tape &gt; Rewind; the status line.</summary>
    public static string RewindTape(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.TapeBlocked is { } why) return why;
        host.RewindTape();
        return "Tape rewound";
    }

    /// <summary>Tape &gt; Load tape: inserts the file; the status line, or the error to show in a message box (Error true).</summary>
    public static (string Text, bool Error) LoadTape(EmulatorHost host, string path)
    {
        ArgumentNullException.ThrowIfNull(host);
        try { return ("Tape inserted: " + host.LoadTape(path) + " (Input > Family BASIC tape > Play starts it)", false); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException) { return (ex.Message, true); }
    }

    /// <summary>Tape &gt; Record to file: starts recording to <paramref name="path"/>; the status line.</summary>
    public static string RecordTape(EmulatorHost host, string path)
    {
        ArgumentNullException.ThrowIfNull(host);
        try { host.RecordTape(path); return "Recording the tape output: type SAVE, then Input > Family BASIC tape > Stop to finish the file"; }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    /// <summary>Tape &gt; Stop: a recording is written; the status line, or the error to show in a message box (Error true).</summary>
    public static (string Text, bool Error) StopTape(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        try
        {
            string? file = host.StopTape();
            return (file != null ? "Tape recording saved: " + Path.GetFileName(file) : "Tape stopped", false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (ex.Message, true); }
    }

    // ------------------------------------------------------------------ TAS input: frame rewind, autofire / autohold
    public const string FrameRewindText = "Frame re&wind (step back one frame)";
    public const string FrameRewindTip = "Steps back one frame through the rewind buffer, or the TAS editor's greenzone.";
    public const string AutoMenuText = "Auto&fire / autohold (TAS)";
    public const string AutoMenuTip = "Buttons the emulator holds on every frame or presses every other frame.";
    public const string AutoOddText = "Autofire on &odd frames (instead of even)";

    static readonly (byte Bit, string Name)[] AutoButtons =
    [
        (Controller.A, "A"), (Controller.B, "B"), (Controller.Select, "Select"), (Controller.Start, "Start"),
        (Controller.Up, "Up"), (Controller.Down, "Down"), (Controller.Left, "Left"), (Controller.Right, "Right"),
    ];

    /// <summary>The Autofire / autohold submenu as it is now: Autohold and Autofire, a submenu per player with a tick per button
    /// (a button is in one of the two at most), the odd-frame phase and Clear all. Made again each time the menu opens.</summary>
    public static List<MediaMenuItem> AutoItems(EmulatorHost host, Action<string> status)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(status);
        var list = new List<MediaMenuItem>();
        int players = host.Nes.InputConfig.PlayerCount;
        foreach (var (arr, fire) in new[] { (host.AutoHold, false), (host.AutoFire, true) })
        {
            string kind = fire ? "Autofire" : "Autohold";
            var other = fire ? host.AutoHold : host.AutoFire;
            var subs = new List<MediaMenuItem>();
            for (int p = 0; p < players; p++)
            {
                int pp = p;
                var buttons = new List<MediaMenuItem>();
                foreach (var (bit, name) in AutoButtons)
                {
                    byte b = bit;
                    string n = name;
                    buttons.Add(new MediaMenuItem(n, (Volatile.Read(ref arr[pp]) & b) != 0, true, () =>
                    {
                        int v = Volatile.Read(ref arr[pp]) ^ b;
                        Volatile.Write(ref arr[pp], v);
                        if ((v & b) != 0) Volatile.Write(ref other[pp], Volatile.Read(ref other[pp]) & ~b); // held or fired, not both
                        status($"{kind} player {pp + 1} {n}: {((v & b) != 0 ? "on" : "off")}");
                    }));
                }
                subs.Add(new MediaMenuItem("Player &" + (p + 1), Items: buttons));
            }
            list.Add(new MediaMenuItem(fire ? "Auto&fire (pressed every other frame)" : "Auto&hold (held every frame)", Items: subs));
        }
        list.Add(new MediaMenuItem(AutoOddText, host.AutoFireOffset == 1, true, () =>
        {
            host.AutoFireOffset ^= 1;
            status(host.AutoFireOffset == 1 ? "Autofire on odd frames" : "Autofire on even frames");
        }));
        bool any = host.AutoActive;
        list.Add(new MediaMenuItem(any ? "&Clear all" : "&Clear all - nothing is set", false, any, () => { host.ClearAuto(); status("Autofire / autohold cleared"); }));
        return list;
    }
}
