using NesCore;

namespace NesEmu;

// The Family BASIC keyboard and Data Recorder: keyboard mode (the PC keyboard types on the Family BASIC keyboard and no other
// binding or hotkey fires, except the toggle) and the Tape menu (load, play, stop, rewind, record to a .wav).
public sealed partial class MainForm
{
    readonly ToolStripMenuItem _kbModeItem = new("Family BASIC &keyboard mode");

    bool KeyboardPlugged => Host.IsLoaded && Host.RunningSystem == NesCore.Systems.ConsoleSystem.Nes
        && Host.Nes.InputConfig.Expansion == ExpansionDevice.FamilyBasicKeyboard;

    /// <summary>The Input menu's Family BASIC items: keyboard mode and the Tape submenu.</summary>
    ToolStripItem[] BuildFamilyBasicItems()
    {
        _kbModeItem.Click += (_, _) => ToggleKeyboardMode();
        var tape = new ToolStripMenuItem("Family BASIC &tape");
        var load = new ToolStripMenuItem("&Load tape (.wav, .zip)...", null, (_, _) => LoadTapeDialog());
        var play = new ToolStripMenuItem("&Play", null, (_, _) => TapeAction(Host.PlayTape, "Tape playing"));
        var stop = new ToolStripMenuItem("&Stop", null, (_, _) => StopTape());
        var rewind = new ToolStripMenuItem("&Rewind", null, (_, _) => TapeAction(Host.RewindTape, "Tape rewound"));
        var record = new ToolStripMenuItem("R&ecord to file...", null, (_, _) => RecordTapeDialog());
        tape.DropDownItems.AddRange(new ToolStripItem[] { load, new ToolStripSeparator(), play, stop, rewind, new ToolStripSeparator(), record });
        tape.DropDownOpening += (_, _) =>
        {
            bool on = KeyboardPlugged && Host.TapeBlocked == null;
            var t = Host.Tape;
            load.Enabled = on && !t.Recording;
            play.Enabled = on && t.HasTape && !t.Playing && !t.Recording;
            stop.Enabled = on && (t.Playing || t.Recording);
            rewind.Enabled = on && t.HasTape && !t.Recording;
            record.Enabled = on && !t.Recording;
            load.ToolTipText = t.HasTape ? "Inserted: " + t.Name : null;
        };
        return new ToolStripItem[] { NesOnly(_kbModeItem), NesOnly(tape) };
    }

    void RefreshKeyboardModeItem()
    {
        _kbModeItem.Checked = Host.Input.KeyboardMode;
        _kbModeItem.Enabled = KeyboardPlugged || Host.Input.KeyboardMode;
        _kbModeItem.ShortcutKeyDisplayString = _inputMap.HotkeyText(Hotkey.ToggleFamilyKeyboard);
    }

    void ToggleKeyboardMode() => SetKeyboardMode(!Host.Input.KeyboardMode);

    void SetKeyboardMode(bool on)
    {
        if (on && !KeyboardPlugged) { _statusLabel.Text = "Keyboard mode needs the Family BASIC keyboard (Input > Expansion port)"; on = false; }
        if (Host.Input.KeyboardMode == on) { RefreshKeyboardModeItem(); return; }
        Host.Input.KeyboardMode = on;
        RefreshKeyboardModeItem();
        string toggle = _inputMap.HotkeyText(Hotkey.ToggleFamilyKeyboard);
        _statusLabel.Text = on ? "Keyboard mode: typing on the Family BASIC keyboard" + (toggle.Length > 0 ? " (" + toggle + " to leave)" : "")
            : "Keyboard mode off";
        UpdateInfo();
    }

    /// <summary>A key in the main window while keyboard mode is on: only the toggle runs; everything else is typing (true = eaten).</summary>
    bool HandleKeyboardModeKey(Keys keyData)
    {
        if (!Host.Input.KeyboardMode) return false;
        if (!KeyboardPlugged) { SetKeyboardMode(false); return false; }
        int vk = (int)(keyData & Keys.KeyCode);
        int mods = ((keyData & Keys.Shift) != 0 ? Bind.ModShift : 0) | ((keyData & Keys.Control) != 0 ? Bind.ModCtrl : 0) | ((keyData & Keys.Alt) != 0 ? Bind.ModAlt : 0);
        if (Host.Input.Resolver.MatchKey(vk, mods, false) == (int)Hotkey.ToggleFamilyKeyboard) ToggleKeyboardMode();
        return true;
    }

    /// <summary>Alt is GRPH while typing: releasing it must not open the menu bar.</summary>
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (Host.Input.KeyboardMode && KeyboardPlugged && (keyData & Keys.KeyCode) is Keys.Menu or Keys.LMenu or Keys.RMenu or Keys.F10) return true;
        return base.ProcessDialogKey(keyData);
    }

    /// <summary>The status bar's hint while keyboard mode is on ("" otherwise).</summary>
    string KeyboardModeHint()
    {
        if (!Host.Input.KeyboardMode) return "";
        string toggle = _inputMap.HotkeyText(Hotkey.ToggleFamilyKeyboard);
        return "KEYBOARD MODE" + (toggle.Length > 0 ? " (" + toggle + " to leave)" : "");
    }

    void TapeAction(Action a, string done)
    {
        if (Host.TapeBlocked is { } why) { _statusLabel.Text = why; return; }
        a();
        _statusLabel.Text = done;
    }

    void LoadTapeDialog()
    {
        using var dlg = new OpenFileDialog { Filter = "Family BASIC tape (*.wav;*.zip)|*.wav;*.zip|All files|*.*", Title = "Load tape" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { _statusLabel.Text = "Tape inserted: " + Host.LoadTape(dlg.FileName) + " (Tape > Play to start it)"; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "Load tape", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    void RecordTapeDialog()
    {
        using var dlg = new SaveFileDialog { Filter = "WAV tape (*.wav)|*.wav", Title = "Record tape to", FileName = Host.RomName + " tape.wav" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { Host.RecordTape(dlg.FileName); _statusLabel.Text = "Recording the tape output: type SAVE, then Tape > Stop to finish the file"; }
        catch (InvalidOperationException ex) { _statusLabel.Text = ex.Message; }
    }

    void StopTape()
    {
        try
        {
            string? file = Host.StopTape();
            _statusLabel.Text = file != null ? "Tape recording saved: " + Path.GetFileName(file) : "Tape stopped";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Save tape", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    InputConfig _fbSelfTestKeep;

    /// <summary>Selftest (Program.FamilyBasic.cs): plugs the keyboard in, checks keyboard mode and the key path, and starts a
    /// tape recording to <paramref name="wavPath"/>. Returns the problems found.</summary>
    internal List<string> FamilyBasicSelfTest(string wavPath)
    {
        var problems = new List<string>();
        _fbSelfTestKeep = Host.Nes.InputConfig;
        SetInputConfig(_fbSelfTestKeep with { Expansion = ExpansionDevice.FamilyBasicKeyboard, FourScore = false }, false);
        SetKeyboardMode(true);
        if (!Host.Input.KeyboardMode) problems.Add("keyboard mode turns on with the keyboard plugged in");
        bool paused = Host.Paused;
        if (!HandleKeyboardModeKey(Keys.P) || Host.Paused != paused) problems.Add("P is typed in keyboard mode, not the pause hotkey");
        Span<int> held = stackalloc int[16];
        int n = FamilyKeyboardKeys.Held(new FakeKeys(Vk.LShift, 'A', Vk.Return, Vk.Oem5), held);
        var sampler = new InputSampler { FamilyKeyboard = true };
        sampler.SetFamilyKeys(held[..n]);
        Span<int> got = stackalloc int[FamilyKeyboard.MaxHeld];
        int m = FamilyKeyboard.ReadKeys(sampler.Sample(), got);
        string names = string.Join(" ", got[..m].ToArray().Select(FamilyKeyboard.KeyName).Order(StringComparer.Ordinal));
        if (names != "A LSHIFT RETURN ¥") problems.Add("Shift+A+Enter+\\ reach the frame as LSHIFT A RETURN ¥ (got " + names + ")");
        if (!HandleKeyboardModeKey(Keys.Scroll) || Host.Input.KeyboardMode) problems.Add("Scroll Lock leaves keyboard mode");
        try { Host.RecordTape(wavPath); }
        catch (InvalidOperationException e) { problems.Add("record: " + e.Message); }
        return problems;
    }

    /// <summary>Selftest: puts the input configuration back.</summary>
    internal void FamilyBasicSelfTestDone() => SetInputConfig(_fbSelfTestKeep, false);

    sealed class FakeKeys(params int[] down) : KeyReader
    {
        public override bool Down(int vk) => Array.IndexOf(down, vk) >= 0;
    }
}
