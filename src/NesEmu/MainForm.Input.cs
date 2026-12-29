using NesCore;

namespace NesEmu;

// Bindings: the Controllers dialog, hotkey dispatch (keys through ProcessCmdKey, controller buttons through a UI timer) and the
// menu / status texts that show the current bindings.
public sealed partial class MainForm
{
    /// <summary>The Windows controllers (XInput / Raw Input) the host reads through <see cref="WindowsPlatform"/>.</summary>
    InputDevices Pads => (InputDevices)Host.Input.Devices;

    void InitInput()
    {
        _inputMap = InputMap.FromSettings(_settings.InputMap);
        Host.Input.Resolver = new InputResolver(_inputMap);
        Pads.Hotplug += (d, on) => BeginInvokeSafe(() => OnHotplug(d, on));
        Pads.Start();
        _padHotTimer.Tick += (_, _) =>
        {
            if (_controllersOpen) return;
            UInt128 fired = Host.Input.PollPadHotkeys();
            for (int h = 0; fired != 0; h++, fired >>= 1) if ((fired & 1) != 0) RunHotkey((Hotkey)h);
        };
        UpdatePadHotkeyTimer();
        FormClosed += (_, _) => { _padHotTimer.Stop(); Pads.Stop(); };
    }

    void UpdatePadHotkeyTimer()
    {
        if (Host.Input.Resolver.HasPadHotkeys) _padHotTimer.Start(); else _padHotTimer.Stop();
    }

    void OnHotplug(PadDevice d, bool connected)
    {
        if (_controllersOpen) return; // the dialog shows it live
        if (!connected) { _statusLabel.Text = "Controller disconnected: " + d.Name; return; }
        var players = Host.Input.PlayersOf(d, _inputMap);
        _statusLabel.Text = "Controller connected: " + d.Name + (players.Count > 0 ? " - player " + string.Join(", ", players.Select(p => p + 1)) : " - not assigned (Input > Controllers)");
    }

    internal InputMap InputBindings => _inputMap;
    internal string PauseMenuText => _pause.ShortcutKeyDisplayString ?? "";

    /// <summary>Input > Controllers: modal for the user; <paramref name="modal"/> false = shown and returned (selftest).</summary>
    public ControllersForm ShowControllers(bool modal = true)
    {
        var kb = Host.Core.Input.Keyboard;
        string kbId = EmulatorHost.SystemIdOf(Host.RunningSystem);
        var dlg = new ControllersForm(Host.Input, _inputMap, Host.Nes.InputConfig, _settings.AutoDevices, NesCore.Systems.ConsoleSystems.InputFamily(Host.RunningSystem),
            kb, kb != null && _settings.KeyboardMaps.TryGetValue(kbId, out var kt) ? KeyboardBindings.Parse(kt) : null);
        _controllersOpen = true;
        if (!modal)
        {
            dlg.FormClosed += (_, _) => { _controllersOpen = false; if (dlg.DialogResult == DialogResult.OK) ApplyControllers(dlg); };
            dlg.Show(this);
            return dlg;
        }
        try { if (dlg.ShowDialog(this) == DialogResult.OK) ApplyControllers(dlg); }
        finally { _controllersOpen = false; dlg.Dispose(); }
        return dlg;
    }

    internal void ApplyControllers(ControllersForm dlg)
    {
        SetInputMap(dlg.Map);
        if (dlg.KeyboardBindings is { } kb)
        {
            string id = EmulatorHost.SystemIdOf(Host.RunningSystem);
            if (kb.IsDefault) _settings.KeyboardMaps.Remove(id); else _settings.KeyboardMaps[id] = kb.ToString();
            Host.ReloadKeyboardBindings();
        }
        _settings.AutoDevices = _autoDevices.Checked = dlg.AutoDevices;
        if (!dlg.Config.Equals(Host.Nes.InputConfig)) SetInputConfig(dlg.Config, true);
        _settings.Save();
    }

    /// <summary>Applies and persists new bindings.</summary>
    internal void SetInputMap(InputMap map)
    {
        _inputMap = map.Clone();
        _settings.InputMap = _inputMap.ToSettings();
        Host.Input.Resolver = new InputResolver(_inputMap);
        UpdatePadHotkeyTimer();
        RefreshInputTexts();
    }

    bool PowerPadPlugged()
    {
        var ic = Host.Nes.InputConfig;
        return ic.Port1 is PortDevice.PowerPadA or PortDevice.PowerPadB || ic.Port2 is PortDevice.PowerPadA or PortDevice.PowerPadB;
    }

    /// <summary>A key pressed in the main window: runs the hotkey bound to it (exact modifiers), if any.</summary>
    bool HandleHotkeyKey(Keys keyData)
    {
        int vk = (int)(keyData & Keys.KeyCode);
        int mods = ((keyData & Keys.Shift) != 0 ? Bind.ModShift : 0) | ((keyData & Keys.Control) != 0 ? Bind.ModCtrl : 0) | ((keyData & Keys.Alt) != 0 ? Bind.ModAlt : 0);
        if (vk is Vk.Shift or Vk.Control or Vk.Menu)
        {
            // a modifier bound on its own (e.g. "Right Shift"): Windows reports the generic key, find which side
            var k = Win32Keys.Instance;
            int side = vk switch { Vk.Shift => k.Down(Vk.RShift) ? Vk.RShift : Vk.LShift, Vk.Control => k.Down(Vk.RControl) ? Vk.RControl : Vk.LControl, _ => k.Down(Vk.RMenu) ? Vk.RMenu : Vk.LMenu };
            int own = vk switch { Vk.Shift => Bind.ModShift, Vk.Control => Bind.ModCtrl, _ => Bind.ModAlt };
            int h0 = Host.Input.Resolver.MatchKey(side, mods & ~own, false);
            if (h0 >= 0) { RunHotkey((Hotkey)h0); return true; }
            return false;
        }
        int h = Host.Input.Resolver.MatchKey(vk, mods, PowerPadPlugged());
        if (h < 0) return false;
        RunHotkey((Hotkey)h);
        return true;
    }

    readonly int[] _turboRates = { 30, 20, 15, 10 };

    void RunHotkey(Hotkey h)
    {
        switch (h)
        {
            case Hotkey.ToggleFastForward: ToggleFastForward(); break;
            case Hotkey.ToggleSlowMotion: ToggleSlowMo(); break;
            case Hotkey.Pause: TogglePause(); break;
            case Hotkey.Reset: Host.Reset(); _statusLabel.Text = "Reset"; break;
            case Hotkey.PowerCycle: Host.PowerCycle(); _statusLabel.Text = "Power cycle"; break;
            case Hotkey.SaveState: DoSaveState(); break;
            case Hotkey.LoadState: DoLoadState(); break;
            case Hotkey.NextSlot: SelectSlot((_slot + 1) % 10); break;
            case Hotkey.PreviousSlot: SelectSlot((_slot + 9) % 10); break;
            case >= Hotkey.Slot0 and <= Hotkey.Slot9: SelectSlot(h - Hotkey.Slot0); break;
            case Hotkey.Screenshot: TakeScreenshot(false); break;
            case Hotkey.ScreenshotFiltered: TakeScreenshot(true); break;
            case Hotkey.Fullscreen: ToggleFullscreen(); break;
            case Hotkey.RecordVideo: ToggleVideoHotkey(); break; // MainForm.Video.cs
            case Hotkey.SwitchDiskSide:
                if (Host.DiskSides > 0) Host.NextDiskSide();
                else if (Host.MediaBay is { } bay && bay.Slots.Count > 0) _statusLabel.Text = MediaMenuModel.PostText(Host, new NesCore.Media.MediaCommand(NesCore.Media.MediaAction.Next, 0, 0), "Next disk");
                break;
            case Hotkey.KeyboardCapture: SetKeyboardCapture(!Host.KeyboardCapture); break;
            // one key for both: a computer's keyboard capture, else the Family BASIC keyboard mode (MainForm.FamilyBasic.cs)
            case Hotkey.ToggleFamilyKeyboard: if (Host.HasKeyboard) SetKeyboardCapture(!Host.KeyboardCapture); else ToggleKeyboardMode(); break;
            case Hotkey.PasteText: PasteToMachine(); break;
            case Hotkey.CloseGame: CloseGame(true); break; // MainForm.CloseGame.cs
            case Hotkey.LoadAutoState: LoadAutoState(0); break;
            case >= Hotkey.ToggleLayer1 and <= Hotkey.ToggleLayer8: lock (Host.EmuLock) _statusLabel.Text = Host.Layers.Toggle(Host.Core, h - Hotkey.ToggleLayer1); break;
            case Hotkey.ResetLayers: lock (Host.EmuLock) _statusLabel.Text = Host.Layers.ResetAll(Host.Core); break; // MainForm.Layers.cs
            case Hotkey.VolumeUp: SetVolume(NesCore.Audio.MasterVolume.Up(_settings.Volume), false, true); break; // MainForm.Sound.cs
            case Hotkey.VolumeDown: SetVolume(NesCore.Audio.MasterVolume.Down(_settings.Volume), false, true); break;
            case Hotkey.Mute: SetVolume(_settings.Volume, !_settings.Muted, true); break;
            case >= Hotkey.NextFilter and <= Hotkey.PreviousTvFrame: CycleHotkey(h); break; // MainForm.Cycle.cs
            case Hotkey.CycleTurboRate:
                {
                    int i = Array.IndexOf(_turboRates, _settings.TurboRate);
                    SetTurbo(_turboRates[(i + 1) % _turboRates.Length]);
                    _statusLabel.Text = "Turbo: " + _settings.TurboRate + " presses / second";
                    break;
                }
            default: RunTasHotkey(h); break; // frame advance / rewind, movie, OSD, TAS editor (MainForm.Tas.cs)
            // held hotkeys (fast forward, rewind, Vs. coins / service, microphone) are read by the emulation thread
        }
    }

    string SlotHint()
    {
        var m = _inputMap;
        var parts = new List<string>();
        string save = m.HotkeyText(Hotkey.SaveState), load = m.HotkeyText(Hotkey.LoadState), next = m.HotkeyText(Hotkey.NextSlot);
        if (save.Length > 0) parts.Add(save + " save");
        if (load.Length > 0) parts.Add(load + " load");
        bool digits = true;
        for (int i = 0; i < 10; i++) digits &= m.Hotkeys[(int)Hotkey.Slot0 + i, 0] == Bind.Key(Vk.D0 + i) || m.Hotkeys[(int)Hotkey.Slot0 + i, 1] == Bind.Key(Vk.D0 + i);
        string sel = string.Join(" / ", new[] { digits ? "0-9" : "", next }.Where(x => x.Length > 0));
        if (sel.Length > 0) parts.Add(sel + " select");
        return parts.Count == 0 ? "" : "  (" + string.Join(", ", parts) + ")";
    }

    /// <summary>Menu shortcut texts and hints from the current bindings.</summary>
    void RefreshInputTexts()
    {
        var m = _inputMap;
        string T(Hotkey h) => m.HotkeyText(h);
        _saveItem.ShortcutKeyDisplayString = T(Hotkey.SaveState);
        _loadItem.ShortcutKeyDisplayString = T(Hotkey.LoadState);
        _pause.ShortcutKeyDisplayString = T(Hotkey.Pause);
        _frameAdvance.ShortcutKeyDisplayString = T(Hotkey.FrameAdvance);
        _resetItem.ShortcutKeyDisplayString = T(Hotkey.Reset);
        _powerItem.ShortcutKeyDisplayString = T(Hotkey.PowerCycle);
        _ffToggle.ShortcutKeyDisplayString = T(Hotkey.ToggleFastForward);
        _slowItem.ShortcutKeyDisplayString = T(Hotkey.ToggleSlowMotion);
        _fullscreenItem.ShortcutKeyDisplayString = T(Hotkey.Fullscreen);
        _shotItem.ShortcutKeyDisplayString = T(Hotkey.Screenshot);
        _shotFItem.ShortcutKeyDisplayString = T(Hotkey.ScreenshotFiltered);
        _closeGameItem.ShortcutKeyDisplayString = T(Hotkey.CloseGame);
        _muteItem.ShortcutKeyDisplayString = T(Hotkey.Mute); // MainForm.Sound.cs
        for (int i = 0; i < 10; i++) _slotItems[i].ShortcutKeyDisplayString = T(Hotkey.Slot0 + i);
        string ff = T(Hotkey.FastForward), rw = T(Hotkey.Rewind), mic = T(Hotkey.Microphone);
        _ffHoldItem.Text = ff.Length > 0 ? "Hold " + ff + " = fast-forward" : "Fast-forward (hold): no hotkey";
        _rewindItem.Text = "Re&wind" + (rw.Length > 0 ? " (hold " + rw + ")" : " (hotkey not bound)");
        _micItem.Text = mic.Length > 0 ? "Microphone: hold " + mic + " (Famicom player 2 mic)" : "Microphone: not bound (Input > Controllers > Hotkeys)";
        _turboMenu.Text = "Turbo rate (player 1: turbo A = " + m.ButtonText(0, NesButton.TurboA) + "; turbo B = " + m.ButtonText(0, NesButton.TurboB) + ")";
        RefreshTasTexts();
        RefreshVideoUi();
        UpdateSlotUi();
    }
}
