using System.Runtime.InteropServices;
using NesCore;

namespace NesEmu;

// Computers' keyboards and media in the main window: Input > Keyboard capture (hotkey Scroll Lock, "KEYBOARD" in the status
// bar), symbolic typing, Paste text / Stop typing; while capturing, every key goes to the machine (only the capture hotkey still
// works), the Alt menu and the IME are off so no key is eaten. The Media menu lists the running core's drives and their images.
public sealed partial class MainForm
{
    [DllImport("imm32.dll")] static extern bool ImmAssociateContextEx(IntPtr hWnd, IntPtr hImc, uint dwFlags);
    const uint ImeDefault = 0x10;

    readonly ToolStripStatusLabel _kbLabel = new(KeyboardMenuModel.IndicatorText) { Visible = false, ForeColor = Theme.Cyan, ToolTipText = "Keyboard capture: every key goes to the emulated machine. Scroll Lock (Input > Keyboard capture) gives the keys back." };
    readonly ToolStripMenuItem _kbCapture = new(KeyboardMenuModel.CaptureText) { CheckOnClick = true, ToolTipText = KeyboardMenuModel.CaptureTip };
    readonly ToolStripMenuItem _kbSymbolic = new(KeyboardMenuModel.SymbolicText) { CheckOnClick = true, ToolTipText = KeyboardMenuModel.SymbolicTip };
    readonly ToolStripMenuItem _kbPaste = new(KeyboardMenuModel.PasteText) { ToolTipText = KeyboardMenuModel.PasteTip };
    readonly ToolStripMenuItem _kbStop = new(KeyboardMenuModel.StopText) { ToolTipText = KeyboardMenuModel.StopTip };
    readonly ToolStripMenuItem _mediaMenu = new("&Media") { Visible = false };
    bool _imeOff;

    void BuildKeyboardMenu(ToolStripMenuItem input)
    {
        Host.KeyboardBindingsFor = id => _settings.KeyboardMaps.TryGetValue(id, out var t) ? KeyboardBindings.Parse(t) : null;
        _kbSymbolic.Checked = _settings.KeyboardSymbolic;
        Host.Keyboard.Symbolic = _settings.KeyboardSymbolic;
        _kbCapture.Click += (_, _) => SetKeyboardCapture(_kbCapture.Checked);
        _kbSymbolic.Click += (_, _) => _statusLabel.Text = KeyboardMenuModel.SetSymbolic(Host, _settings, _kbSymbolic.Checked);
        _kbPaste.Click += (_, _) => PasteToMachine();
        _kbStop.Click += (_, _) => _statusLabel.Text = KeyboardMenuModel.StopTyping(Host);
        input.DropDownItems.Add(new ToolStripSeparator());
        // computers only: shown with no game loaded and while a system with a keyboard runs (MainForm.SystemMenus.cs)
        foreach (var it in new ToolStripItem[] { _kbCapture, _kbSymbolic, _kbPaste, _kbStop }) input.DropDownItems.Add(ForSystemsWhere(it, r => r == null || Host.HasKeyboard));
        input.DropDownOpening += (_, _) =>
        {
            bool kb = Host.HasKeyboard;
            _kbCapture.Enabled = _kbSymbolic.Enabled = _kbPaste.Enabled = kb;
            _kbCapture.Checked = Host.KeyboardCapture;
            _kbStop.Enabled = Host.Keyboard.Typer.Busy;
        };
        _mediaMenu.DropDownOpening += (_, _) => BuildMediaMenu();
        _mediaMenu.DropDownItems.Add(new ToolStripMenuItem("(no drives)") { Enabled = false });
        InputLanguageChanged += (_, _) => HidKeyboard.Refresh(GetCurrentThreadId());
        HidKeyboard.Refresh(GetCurrentThreadId());
    }

    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    /// <summary>Turns keyboard capture on or off (menu, hotkey).</summary>
    internal void SetKeyboardCapture(bool on)
    {
        _statusLabel.Text = KeyboardMenuModel.SetCapture(Host, _inputMap, on);
        on = Host.KeyboardCapture;
        _kbCapture.Checked = on;
        _kbLabel.Visible = on;
        SetIme(!on || Host.Keyboard.Symbolic); // positional capture: the IME would eat keys; symbolic typing takes composed text
    }

    void SetIme(bool enabled)
    {
        if (enabled == !_imeOff) return;
        _imeOff = !enabled;
        foreach (var c in new Control[] { this, _display })
            if (c.IsHandleCreated) ImmAssociateContextEx(c.Handle, IntPtr.Zero, enabled ? ImeDefault : 0);
    }

    /// <summary>The running game changed: the capture ends when the new system has no keyboard; the Media menu shows when it has drives.</summary>
    void UpdateKeyboardUi()
    {
        if (Host.KeyboardCapture && !Host.HasKeyboard) SetKeyboardCapture(false);
        _mediaMenu.Visible = Host.MediaBay != null;
    }

    void PasteToMachine()
    {
        string? text = null;
        if (Host.HasKeyboard)
        {
            try { text = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (ExternalException) { text = null; } // the clipboard is busy in another program: said as "no text"
        }
        _statusLabel.Text = KeyboardMenuModel.Paste(Host, text);
    }

    /// <summary>ProcessCmdKey while capturing: true = the key is the machine's (swallowed); false = let it through (the capture
    /// hotkey, or a character key in symbolic mode, which must become WM_CHAR).</summary>
    bool HandleCapturedKey(ref Message msg, Keys keyData)
    {
        if (!Host.KeyboardCapture || !Host.HasKeyboard) return false;
        if (msg.Msg is 0x100 or 0x104)
        {
            int vk = (int)(keyData & Keys.KeyCode);
            int mods = ((keyData & Keys.Shift) != 0 ? Bind.ModShift : 0) | ((keyData & Keys.Control) != 0 ? Bind.ModCtrl : 0) | ((keyData & Keys.Alt) != 0 ? Bind.ModAlt : 0);
            if (Host.Input.Resolver.MatchKey(vk, mods, false) is (int)Hotkey.KeyboardCapture or (int)Hotkey.ToggleFamilyKeyboard) { SetKeyboardCapture(false); return true; }
            if (Host.Keyboard.Symbolic && (keyData & (Keys.Control | Keys.Alt)) == 0 && KeyboardInput.IsCharacterKey(HidKeyboard.FromVirtualKey(vk)))
                return false; // becomes a character (OnKeyPress)
        }
        return true;
    }

    /// <summary>Selftest: keyboard capture on a running computer. A hotkey's key is the machine's while capturing, Scroll Lock
    /// releases it; returns the problems found.</summary>
    internal List<string> KeyboardCaptureSelfTest()
    {
        var problems = new List<string>();
        SetKeyboardCapture(true);
        if (!Host.KeyboardCapture || !Host.Input.KeyboardCaptured) problems.Add("capture turns on on a computer");
        if (!_kbLabel.Visible) problems.Add("the KEYBOARD indicator shows while capturing");
        bool paused = Host.Paused;
        var msg = new Message { Msg = 0x100 };
        if (!ProcessCmdKey(ref msg, Keys.P) || Host.Paused != paused) problems.Add("P goes to the machine while capturing, not to the pause hotkey");
        msg = new Message { Msg = 0x100 };
        ProcessCmdKey(ref msg, Keys.Scroll);
        if (Host.KeyboardCapture || Host.Input.KeyboardCaptured || _kbLabel.Visible) problems.Add("Scroll Lock releases the capture");
        return problems;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Host.KeyboardCapture && Host.HasKeyboard && Host.Keyboard.Symbolic && !char.IsControl(e.KeyChar))
        {
            Host.Keyboard.TypeChar(e.KeyChar);
            e.Handled = true;
            return;
        }
        base.OnKeyPress(e);
    }

    protected override void WndProc(ref Message m)
    {
        // WM_SYSCOMMAND SC_KEYMENU: Alt / F10 would open the menu bar in the middle of a captured game
        if (m.Msg == 0x112 && ((long)m.WParam & 0xFFF0) == 0xF100 && Host.KeyboardCapture && Host.HasKeyboard && m.LParam == IntPtr.Zero) return;
        base.WndProc(ref m);
    }

    // ------------------------------------------------------------------ media

    void BuildMediaMenu()
    {
        _mediaMenu.DropDownItems.Clear();
        var items = MediaMenuModel.Bay(Host, text => _statusLabel.Text = text, RevertMedia);
        if (items.Count == 0) { _mediaMenu.DropDownItems.Add(new ToolStripMenuItem(MediaMenuModel.NoDrives) { Enabled = false }); return; }
        foreach (var it in items) _mediaMenu.DropDownItems.Add(MenuItemOf(it));
    }

    /// <summary>A Media or Disk menu item of the shared model (MediaMenuModel) as a menu item here.</summary>
    internal static ToolStripItem MenuItemOf(MediaMenuItem it)
    {
        if (it.IsSeparator) return new ToolStripSeparator();
        var m = new ToolStripMenuItem(it.Text) { Checked = it.Checked, Enabled = it.Enabled };
        if (it.Click is { } click) m.Click += (_, _) => click();
        if (it.Items != null) foreach (var sub in it.Items) m.DropDownItems.Add(MenuItemOf(sub));
        return m;
    }

    void RevertMedia(int slot)
    {
        if (MediaMenuModel.RevertRefusal(Host) is { } no) { _statusLabel.Text = no; return; }
        if (MediaMenuModel.RevertQuestion(Host, slot) is not { } question) return;
        if (MessageBox.Show(this, question, MediaMenuModel.RevertTitle, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        _statusLabel.Text = MediaMenuModel.Revert(Host, slot);
    }
}
