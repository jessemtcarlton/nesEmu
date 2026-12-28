using NesEmu;

namespace BeamRacer.CrossPlatform;

// A computer's keyboard capture, symbolic typing and pasted text; the Family BASIC keyboard mode and tape; frame advance / frame
// rewind with hold-to-repeat, as the Windows app's MainForm.Keyboard.cs, .FamilyBasic.cs and .Tas.cs (the texts and the logic
// in the shared KeyboardMenuModel).
sealed partial class AppCommands
{
    const int RepeatDelayMs = 400;
    Hotkey _repeatKey;
    long _repeatStart;
    bool _repeating;

    InputMap Map => session.Map;

    // ------------------------------------------------------------------ a computer's keyboard
    /// <summary>Input &gt; Keyboard capture, and its hotkey.</summary>
    public void SetKeyboardCapture(bool on) => ui.Status(KeyboardMenuModel.SetCapture(Host, Map, on));

    public void ToggleKeyboardCapture() => SetKeyboardCapture(!Host.KeyboardCapture);

    /// <summary>Input &gt; Type characters (symbolic keyboard).</summary>
    public void ToggleSymbolicKeyboard() => ui.Status(KeyboardMenuModel.SetSymbolic(Host, session.Settings, !session.Settings.KeyboardSymbolic));

    /// <summary>Input &gt; Paste text into the machine, and its hotkey: types the clipboard's text.</summary>
    public async Task PasteToMachine()
    {
        if (!Host.HasKeyboard) { ui.Status(KeyboardMenuModel.Paste(Host, null)); return; }
        string? text = await ui.ClipboardText().ConfigureAwait(true);
        ui.Status(KeyboardMenuModel.Paste(Host, text));
    }

    /// <summary>Input &gt; Stop typing.</summary>
    public void StopTyping() => ui.Status(KeyboardMenuModel.StopTyping(Host));

    /// <summary>The window's key handler while the keyboard is captured: every key is the machine's; the capture's own key
    /// (<paramref name="hotkey"/>: the hotkey bound to the key, -1 = none) gives the keys back.</summary>
    public void CapturedKey(int hotkey)
    {
        if (KeyboardMenuModel.IsCaptureToggle(hotkey)) SetKeyboardCapture(false);
    }

    /// <summary>The running game changed (the window's timer): the capture ends on a system without a keyboard.</summary>
    public void KeyboardGameChanged()
    {
        if (KeyboardMenuModel.GameChanged(Host, Map) is { } t) ui.Status(t);
    }

    // ------------------------------------------------------------------ the Family BASIC keyboard and tape
    /// <summary>Input &gt; Family BASIC keyboard mode.</summary>
    public void ToggleKeyboardMode()
    {
        if (KeyboardMenuModel.SetKeyboardMode(Host, Map, !Host.Input.KeyboardMode) is { } t) ui.Status(t);
    }

    /// <summary>The keyboard-mode hotkey: a computer's capture, else the Family BASIC keyboard mode.</summary>
    public void ToggleKeyboardKey()
    {
        string t = KeyboardMenuModel.ToggleKey(Host, Map);
        if (t.Length > 0) ui.Status(t);
    }

    /// <summary>The window's key handler while keyboard mode may be on (<paramref name="hotkey"/>: the hotkey bound to the key,
    /// -1 = none); true when the key is typing (no other hotkey runs).</summary>
    public bool KeyboardModeKey(int hotkey)
    {
        var (eaten, t) = KeyboardMenuModel.ModeKey(Host, Map, hotkey);
        if (t != null) ui.Status(t);
        return eaten;
    }

    /// <summary>Input &gt; Family BASIC tape &gt; Load tape.</summary>
    public async Task LoadTape()
    {
        string? path = await ui.PickFile(KeyboardMenuModel.TapeLoadTitle, [KeyboardMenuModel.TapeFiles, ("All files", ["*"])], null).ConfigureAwait(true);
        if (path == null) return;
        var (text, error) = KeyboardMenuModel.LoadTape(Host, path);
        if (error) ui.Warn(KeyboardMenuModel.TapeLoadTitle, text); else ui.Status(text);
    }

    /// <summary>Input &gt; Family BASIC tape &gt; Record to file.</summary>
    public async Task RecordTape()
    {
        string? path = await ui.PickSaveFile(KeyboardMenuModel.TapeRecordTitle, KeyboardMenuModel.TapeWavFile, KeyboardMenuModel.TapeFileName(Host)).ConfigureAwait(true);
        if (path != null) ui.Status(KeyboardMenuModel.RecordTape(Host, path));
    }

    /// <summary>Input &gt; Family BASIC tape &gt; Stop (a recording is written).</summary>
    public void StopTape()
    {
        var (text, error) = KeyboardMenuModel.StopTape(Host);
        if (error) ui.Warn(KeyboardMenuModel.TapeSaveTitle, text); else ui.Status(text);
    }

    public void PlayTape() => ui.Status(KeyboardMenuModel.PlayTape(Host));
    public void RewindTape() => ui.Status(KeyboardMenuModel.RewindTape(Host));

    // ------------------------------------------------------------------ frame advance / rewind with hold-to-repeat
    /// <summary>The frame advance hotkey: one frame, then frames while the key stays down (<see cref="RepeatTick"/>).</summary>
    public void FrameAdvancePressed(bool fromMenu = false)
    {
        if (!Host.IsLoaded) return;
        if (!fromMenu && _repeating && _repeatKey == Hotkey.FrameAdvance) return;
        FrameAdvance();
        if (!fromMenu) StartRepeat(Hotkey.FrameAdvance);
    }

    /// <summary>Emulation &gt; Frame rewind, and its hotkey: one frame back (paused), then more while the key stays down.</summary>
    public void FrameRewindPressed(bool fromMenu = false)
    {
        if (!Host.IsLoaded) return;
        if (!fromMenu && _repeating && _repeatKey == Hotkey.FrameRewind) return;
        DoFrameRewind();
        if (!fromMenu) StartRepeat(Hotkey.FrameRewind);
    }

    void DoFrameRewind()
    {
        string t = Host.FrameRewind();
        if (t.Length > 0) ui.Status(t);
    }

    void StartRepeat(Hotkey h)
    {
        _repeatKey = h;
        _repeatStart = Environment.TickCount64;
        _repeating = true;
    }

    /// <summary>The window's timer (every 16 ms): repeats frame advance / rewind while its key is held, after a short delay.</summary>
    public void RepeatTick()
    {
        if (!_repeating) return;
        if (!Host.Input.HotkeyHeld(_repeatKey)) { _repeating = false; return; }
        if (Environment.TickCount64 - _repeatStart < RepeatDelayMs) return;
        if (_repeatKey == Hotkey.FrameAdvance) { if (Host.Paused) Host.StepFrame(); }
        else DoFrameRewind();
    }
}
