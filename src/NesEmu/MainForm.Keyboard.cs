using System.Runtime.InteropServices;
using NesCore;
using NesCore.Media;

namespace NesEmu;

// Computers' keyboards and media in the main window: Input > Keyboard capture (hotkey Scroll Lock, "KEYBOARD" in the status
// bar), symbolic typing, Paste text / Stop typing; while capturing, every key goes to the machine (only the capture hotkey still
// works), the Alt menu and the IME are off so no key is eaten. The Media menu lists the running core's drives and their images.
public sealed partial class MainForm
{
    [DllImport("imm32.dll")] static extern bool ImmAssociateContextEx(IntPtr hWnd, IntPtr hImc, uint dwFlags);
    const uint ImeDefault = 0x10;

    readonly ToolStripStatusLabel _kbLabel = new("KEYBOARD") { Visible = false, ForeColor = Theme.Cyan, ToolTipText = "Keyboard capture: every key goes to the emulated machine. Scroll Lock (Input > Keyboard capture) gives the keys back." };
    readonly ToolStripMenuItem _kbCapture = new("Keyboard &capture") { CheckOnClick = true, ToolTipText = "Every PC key goes to the emulated computer's keyboard (by position), none drives a pad or a hotkey.\nWithout capture only keys that are bound to nothing reach it." };
    readonly ToolStripMenuItem _kbSymbolic = new("&Type characters (symbolic keyboard)") { CheckOnClick = true, ToolTipText = "While capturing: the characters you type are typed on the machine with its own keys (\" is Shift+2 on a C64),\ninstead of the key in the same place. Arrows, function keys and Return stay positional." };
    readonly ToolStripMenuItem _kbPaste = new("&Paste text into the machine");
    readonly ToolStripMenuItem _kbStop = new("&Stop typing");
    readonly ToolStripMenuItem _mediaMenu = new("&Media") { Visible = false };
    bool _imeOff;

    void BuildKeyboardMenu(ToolStripMenuItem input)
    {
        Host.KeyboardBindingsFor = id => _settings.KeyboardMaps.TryGetValue(id, out var t) ? KeyboardBindings.Parse(t) : null;
        _kbSymbolic.Checked = _settings.KeyboardSymbolic;
        Host.Keyboard.Symbolic = _settings.KeyboardSymbolic;
        _kbCapture.Click += (_, _) => SetKeyboardCapture(_kbCapture.Checked);
        _kbSymbolic.Click += (_, _) => { _settings.KeyboardSymbolic = _kbSymbolic.Checked; Host.Keyboard.Symbolic = _kbSymbolic.Checked; _settings.Save(); };
        _kbPaste.Click += (_, _) => PasteToMachine();
        _kbStop.Click += (_, _) => { Host.Keyboard.Typer.Cancel(); _statusLabel.Text = "Typing stopped"; };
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

    /// <summary>The keys that toggle capture: its own hotkey when bound, else the keyboard-mode key (Scroll Lock by default), which
    /// toggles capture on a computer and the Family BASIC keyboard mode on the NES.</summary>
    string CaptureHotkeyText()
    {
        string own = _inputMap.HotkeyText(Hotkey.KeyboardCapture);
        return own.Length > 0 ? own : _inputMap.HotkeyText(Hotkey.ToggleFamilyKeyboard);
    }

    /// <summary>Turns keyboard capture on or off (menu, hotkey).</summary>
    internal void SetKeyboardCapture(bool on)
    {
        if (on && !Host.HasKeyboard) { _statusLabel.Text = "This system has no keyboard to capture"; on = false; }
        Host.KeyboardCapture = on;
        _kbCapture.Checked = on;
        _kbLabel.Visible = on;
        SetIme(!on || Host.Keyboard.Symbolic); // positional capture: the IME would eat keys; symbolic typing takes composed text
        string hk = CaptureHotkeyText();
        _statusLabel.Text = on ? "Keyboard captured: every key goes to the machine" + (hk.Length > 0 ? " (" + hk + " to release)" : "")
                               : "Keyboard released: keys drive pads and hotkeys again";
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
        if (!Host.HasKeyboard) { _statusLabel.Text = "This system has no keyboard"; return; }
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (ExternalException) { text = ""; } // the clipboard is busy in another program
        if (text.Length == 0) { _statusLabel.Text = "The clipboard holds no text"; return; }
        int n = Host.TypeText(text);
        _statusLabel.Text = n < text.Length ? $"Typing {n} of {text.Length} characters (the rest did not fit) - Input > Stop typing cancels"
                                            : $"Typing {n} characters - Input > Stop typing cancels";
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
        var bay = Host.MediaBay;
        if (bay == null) { _mediaMenu.DropDownItems.Add(new ToolStripMenuItem("(no drives)") { Enabled = false }); return; }
        MediaSet set; int[] mounted, sides; bool[] protect;
        lock (Host.EmuLock)
        {
            set = bay.Set;
            mounted = Enumerable.Range(0, bay.Slots.Count).Select(bay.Mounted).ToArray();
            sides = Enumerable.Range(0, bay.Slots.Count).Select(bay.Side).ToArray();
            protect = Enumerable.Range(0, bay.Slots.Count).Select(bay.Protected).ToArray();
        }
        for (int s = 0; s < bay.Slots.Count; s++)
        {
            var slot = bay.Slots[s];
            int si = s;
            var sub = new ToolStripMenuItem(slot.Name + (mounted[s] >= 0 && mounted[s] < set.Count ? ": " + set[mounted[s]].Name : ": empty"));
            for (int i = 0; i < set.Count; i++)
            {
                if (!slot.Takes(set[i].FileName)) continue;
                int ii = i;
                sub.DropDownItems.Add(new ToolStripMenuItem(set[i].Name, null, (_, _) => PostMedia(new MediaCommand(MediaAction.Insert, si, ii), "Inserted " + set[ii].Name)) { Checked = mounted[s] == i });
            }
            if (sub.DropDownItems.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
            sub.DropDownItems.Add(new ToolStripMenuItem("&Next disk", null, (_, _) => PostMedia(new MediaCommand(MediaAction.Next, si, 0), "Next disk")) { Enabled = set.Count > 1 || mounted[s] < 0 });
            if (mounted[s] >= 0 && mounted[s] < set.Count && set[mounted[s]].Sides > 1)
                for (int side = 0; side < set[mounted[s]].Sides; side++)
                {
                    int sd = side;
                    sub.DropDownItems.Add(new ToolStripMenuItem("Side " + (char)('A' + side), null, (_, _) => PostMedia(new MediaCommand(MediaAction.Side, si, sd), "Side " + (char)('A' + sd))) { Checked = sides[s] == side });
                }
            if (slot.Removable) sub.DropDownItems.Add(new ToolStripMenuItem("&Eject", null, (_, _) => PostMedia(new MediaCommand(MediaAction.Eject, si, 0), "Ejected")) { Enabled = mounted[s] >= 0 });
            if (slot.Writable)
            {
                sub.DropDownItems.Add(new ToolStripMenuItem("&Write protect", null, (_, _) => PostMedia(new MediaCommand(MediaAction.WriteProtect, si, protect[si] ? 0 : 1), protect[si] ? "Write protection off" : "Write protected")) { Checked = protect[s] });
                sub.DropDownItems.Add(new ToolStripMenuItem("&Revert disk to the original...", null, (_, _) => RevertMedia(si)) { Enabled = mounted[s] >= 0 });
            }
            _mediaMenu.DropDownItems.Add(sub);
        }
    }

    void PostMedia(MediaCommand c, string status)
    {
        if (Host.Movies.Mode == MovieMode.Playing) { _statusLabel.Text = "A movie is playing: media changes come from the movie"; return; }
        if (Host.Netplay != null && Host.Netplay.PlayerIndex != 0) { _statusLabel.Text = "In netplay only the host changes disks"; return; }
        Host.PostMedia(c);
        _statusLabel.Text = status;
    }

    void RevertMedia(int slot)
    {
        if (Host.Netplay != null || Host.Movies.Active) { _statusLabel.Text = "Not during netplay or a movie"; return; }
        var img = Host.MediaBay?.Image(slot);
        if (img == null) return;
        if (MessageBox.Show(this, $"Forget everything the machine wrote to {img.Name} and go back to the original image?", "Revert disk", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        lock (Host.EmuLock) img.Revert();
        _statusLabel.Text = img.Name + " is the original again";
    }
}
