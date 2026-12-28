using NesCore;

namespace NesEmu;

// The Family BASIC keyboard and Data Recorder: keyboard mode (the PC keyboard types on the Family BASIC keyboard and no other
// binding or hotkey fires, except the toggle) and the Tape menu (load, play, stop, rewind, record to a .wav).
public sealed partial class MainForm
{
    readonly ToolStripMenuItem _kbModeItem = new(KeyboardMenuModel.ModeText) { ToolTipText = KeyboardMenuModel.ModeTip };

    bool KeyboardPlugged => KeyboardMenuModel.KeyboardPlugged(Host);

    /// <summary>The Input menu's Family BASIC items: keyboard mode and the Tape submenu.</summary>
    ToolStripItem[] BuildFamilyBasicItems()
    {
        _kbModeItem.Click += (_, _) => ToggleKeyboardMode();
        var tape = new ToolStripMenuItem(KeyboardMenuModel.TapeMenuText) { ToolTipText = KeyboardMenuModel.TapeMenuTip };
        var load = new ToolStripMenuItem(KeyboardMenuModel.TapeLoadText, null, (_, _) => LoadTapeDialog());
        var play = new ToolStripMenuItem(KeyboardMenuModel.TapePlayText, null, (_, _) => _statusLabel.Text = KeyboardMenuModel.PlayTape(Host));
        var stop = new ToolStripMenuItem(KeyboardMenuModel.TapeStopText, null, (_, _) => StopTape());
        var rewind = new ToolStripMenuItem(KeyboardMenuModel.TapeRewindText, null, (_, _) => _statusLabel.Text = KeyboardMenuModel.RewindTape(Host));
        var record = new ToolStripMenuItem(KeyboardMenuModel.TapeRecordText, null, (_, _) => RecordTapeDialog());
        tape.DropDownItems.AddRange(new ToolStripItem[] { load, new ToolStripSeparator(), play, stop, rewind, new ToolStripSeparator(), record });
        tape.DropDownOpening += (_, _) =>
        {
            var t = Host.Tape;
            load.Enabled = KeyboardMenuModel.CanLoadTape(Host);
            play.Enabled = KeyboardMenuModel.CanPlayTape(Host);
            stop.Enabled = KeyboardMenuModel.CanStopTape(Host);
            rewind.Enabled = KeyboardMenuModel.CanRewindTape(Host);
            record.Enabled = KeyboardMenuModel.CanRecordTape(Host);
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
        bool was = Host.Input.KeyboardMode;
        if (KeyboardMenuModel.SetKeyboardMode(Host, _inputMap, on) is { } text) _statusLabel.Text = text;
        RefreshKeyboardModeItem();
        if (Host.Input.KeyboardMode != was) UpdateInfo();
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
    string KeyboardModeHint() => KeyboardMenuModel.ModeHint(Host, _inputMap);

    void LoadTapeDialog()
    {
        using var dlg = new OpenFileDialog { Filter = "Family BASIC tape (*.wav;*.zip)|*.wav;*.zip|All files|*.*", Title = KeyboardMenuModel.TapeLoadTitle };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var (text, error) = KeyboardMenuModel.LoadTape(Host, dlg.FileName);
        if (error) MessageBox.Show(this, text, KeyboardMenuModel.TapeLoadTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        else _statusLabel.Text = text;
    }

    void RecordTapeDialog()
    {
        using var dlg = new SaveFileDialog { Filter = "WAV tape (*.wav)|*.wav", Title = KeyboardMenuModel.TapeRecordTitle, FileName = KeyboardMenuModel.TapeFileName(Host) };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _statusLabel.Text = KeyboardMenuModel.RecordTape(Host, dlg.FileName);
    }

    void StopTape()
    {
        var (text, error) = KeyboardMenuModel.StopTape(Host);
        if (error) MessageBox.Show(this, text, KeyboardMenuModel.TapeSaveTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        else _statusLabel.Text = text;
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
