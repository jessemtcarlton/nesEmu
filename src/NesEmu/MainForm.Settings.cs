using NesCore.Systems;

namespace NesEmu;

// The Settings window (SettingsForm.cs, over the shared SettingsModel; docs/site/ux-audit.md, "Step 4 done"): File > Settings…
// (Ctrl+,), Emulation > (running system) settings…, View > Picture settings…, and the "(moved to Settings > …)" entries that
// stand for one release where the windows and lists it replaces were. The model changes the settings and the host; this file is
// the app's side: the picture, the renderer, the on-screen display, achievements, the debug servers and the plugins, and the
// menus' ticks, which follow whatever the window changed.
public sealed partial class MainForm
{
    SettingsForm? _settingsForm;
    /// <summary>Menu items whose tick follows a setting the window can change (refreshed by <see cref="SyncMenuTicks"/>).</summary>
    readonly List<(ToolStripMenuItem Item, Func<bool> On)> _ticks = [];

    /// <summary>The Settings window (selftest), or null when it is closed.</summary>
    internal SettingsForm? SettingsWindow => _settingsForm is { IsDisposed: false } f ? f : null;

    /// <summary>The running system for the window, or null with no game.</summary>
    ConsoleSystem? RunningOrNone => Host.IsLoaded ? Host.RunningSystem : null;

    /// <summary>Opens the Settings window at a page (by id; null: the first, the running system's), or brings it forward.</summary>
    internal SettingsForm ShowSettings(string? pageId = null)
    {
        if (SettingsWindow is { } open)
        {
            if (pageId != null) open.ShowPage(pageId);
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            open.Activate();
            return open;
        }
        var model = new SettingsModel(_settings, Host, new SettingsUi(this), SettingApps.Windows);
        var f = new SettingsForm(this, model, RunningOrNone, Platforms.Plugins, PluginGameOf);
        f.FormClosed += (_, _) => { if (_settingsForm == f) _settingsForm = null; SyncMenuTicks(); };
        _settingsForm = f;
        f.ShowPage(pageId);
        f.Show(this);
        return f;
    }

    /// <summary>A plugin platform's running game (its settings identity), or null.</summary>
    string? PluginGameOf(PlatformEntry platform) =>
        Host.PluginCore is { IsLoaded: true } pc && pc.Platform == platform && Host.RomPath != null ? Host.RomName : null;

    /// <summary>The status line (the window's messages).</summary>
    internal void SetStatus(string text) => _statusLabel.Text = text;

    /// <summary>The window changed something: the menus' ticks follow.</summary>
    internal void SettingsTouched() => SyncMenuTicks();

    /// <summary>OK with a plugin platform's setting that applies at the next start: the game starts again now.</summary>
    internal void RestartForSettings()
    {
        if (Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>The page of the running system (the Emulation menu's item), or the first system's page with no game.</summary>
    string SystemPageId()
    {
        if (RunningOrNone is { } r)
        {
            if (Platforms.IsPlugin(r) && Platforms.Plugins.FirstOrDefault(p => p.System == r) is { } plugin) return NesCore.Help.SettingsTopics.PluginPrefix + plugin.Id;
            if (SettingsModel.Pages.FirstOrDefault(p => p.Systems != null && p.Systems.Contains(r)) is { } page) return page.Id;
        }
        return SettingsModel.Pages.First(p => p.Systems != null).Id;
    }

    /// <summary>The Emulation menu's item text: "(system) settings…" for the running system's page, "System settings…" with no game.</summary>
    string SystemSettingsText()
    {
        if (RunningOrNone is not { } r) return "S&ystem settings…";
        string id = SystemPageId();
        string title = id.StartsWith(NesCore.Help.SettingsTopics.PluginPrefix, StringComparison.Ordinal)
            ? Platforms.Plugins.FirstOrDefault(p => p.System == r)?.Name ?? "System"
            : SettingsModel.Pages.First(p => p.Id == id).Title;
        return title.Replace("&", "&&", StringComparison.Ordinal) + " s&ettings…";
    }

    // ------------------------------------------------------------------ menu items

    /// <summary>File &gt; Settings… (Ctrl+,).</summary>
    ToolStripMenuItem BuildSettingsItem() =>
        new("Settin&gs…", null, (_, _) => ShowSettings()) { ShortcutKeys = Keys.Control | Keys.Oemcomma, ShortcutKeyDisplayString = "Ctrl+,", ToolTipText = "Every setting in one window, a page for each part and system." };

    /// <summary>Emulation &gt; (running system) settings…: the Settings window at that system's page.</summary>
    ToolStripMenuItem BuildSystemSettingsItem(ToolStripMenuItem emu)
    {
        var it = new ToolStripMenuItem(SystemSettingsText(), null, (_, _) => ShowSettings(SystemPageId())) { ToolTipText = "The running system's settings: model, region, BIOS, enhancements." };
        emu.DropDownOpening += (_, _) => it.Text = SystemSettingsText();
        return it;
    }

    /// <summary>
    /// An entry where a list or window the Settings window replaces was (for one release, docs/site/ux-audit.md "Risks"):
    /// "(name) (moved to Settings &gt; (page))", which opens the window at that page and closes the menu. Its Tag is the page id.
    /// </summary>
    ToolStripMenuItem MovedItem(string name, string pageId)
    {
        string title = SettingsModel.Pages.FirstOrDefault(p => p.Id == pageId)?.Title ?? Platforms.Plugins.FirstOrDefault(p => NesCore.Help.SettingsTopics.PluginPrefix + p.Id == pageId)?.Name ?? pageId;
        return MenuStaysOpen.Closes(new ToolStripMenuItem(name + " (moved to Settings > " + title.Replace("&", "&&", StringComparison.Ordinal) + ")", null, (_, _) => ShowSettings(pageId))
        {
            Tag = MovedTag + pageId,
            ToolTipText = "Now on the " + title + " page of the Settings window (File > Settings).",
        });
    }

    /// <summary>The Tag prefix of the moved entries (selftest).</summary>
    internal const string MovedTag = "moved-to:";

    /// <summary>A menu item whose tick follows a setting (the Settings window can change it while the menu is closed).</summary>
    ToolStripMenuItem Tick(ToolStripMenuItem item, Func<bool> on)
    {
        _ticks.Add((item, on));
        return item;
    }

    /// <summary>The ticks and labels of the menus as the settings and the host are now.</summary>
    void SyncMenuTicks()
    {
        foreach (var (item, on) in _ticks) item.Checked = on();
        UpdateSpeedChecks();
        RefreshDisplayChecks();
        _showFps.Checked = _settings.ShowFps;
        _rewindItem.Checked = Host.RewindEnabled;
        _slowdownItem.Checked = _settings.ShowSlowdownIndicator;
        _autoDevices.Checked = _settings.AutoDevices;
        _kbSymbolic.Checked = _settings.KeyboardSymbolic;
        _raSound.Checked = _settings.RaSound;
        foreach (var (r, it) in _turboItems) it.Checked = r == _settings.TurboRate;
        SetVolume(_settings.Volume, _settings.Muted, false);
        _manualConfig = InputSetup.Manual(_settings);
        var c = Host.Nes.InputConfig;
        for (int p = 0; p < 2; p++)
            foreach (var (d, it) in _portItems[p]) it.Checked = !c.FourScore && (int)(p == 0 ? c.Port1 : c.Port2) == d;
        foreach (var (e, it) in _expItems) it.Checked = (int)c.Expansion == e;
        _fourScore.Checked = c.FourScore;
        RaUpdateMenu();
        UpdateIdeUi();
    }

    // ------------------------------------------------------------------ the app's side of the model

    /// <summary>A row the app applies changed (null: after Cancel or Reset this page, anything may have).</summary>
    void SettingChanged(SettingRow? row)
    {
        string k = row?.Key ?? "";
        bool all = row == null;
        if (all || row!.Page == "video" && k is not ("scale" or "nes-palette" or "pal-file") && !k.StartsWith("ntsc-", StringComparison.Ordinal))
            SetDisplayOptions(_settings.Display.Clone().Normalize()); // also fits the window to the scale
        if (k == "scale") ApplyScale(_settings.Scale);
        if (all || k == "renderer")
        {
            bool d3d = !string.Equals(_settings.Renderer, "GDI", StringComparison.OrdinalIgnoreCase);
            if (d3d != _display.GpuActive) SetRenderer(d3d, true);
        }
        if (all || k is "hdr" or "hdr-nits") { _display.SetHdrOptions(_settings.HdrOutput, _settings.HdrWhiteNits); RefreshDisplayChecks(); }
        if (all || k == "show-fps") { _display.ShowFps = _settings.ShowFps; _display.Invalidate(); }
        if (all || k.StartsWith("osd-", StringComparison.Ordinal)) { _display.Osd = HudText.FromSettings(_settings); _display.Redraw(); }
        if (all || k == "gb-camera") SensorsChanged();
        if (k == "sync-folder" && BatterySyncModel.SyncFolder(_settings) != null) SyncNow();
        if (all || k == "ra-hardcore")
        {
            if (Host.Achievements is { } s && s.HardcoreEnabled != _settings.RaHardcore)
            {
                if (all) s.HardcoreEnabled = _settings.RaHardcore;
                else { _settings.RaHardcore = !_settings.RaHardcore; RaToggleHardcore(); } // its question, the tools it closes, the power cycle
            }
        }
        if (all || k == "ra-notify") RaToasts.SetMode(_settings.RaNotify);
        if (all || k == "ide-server")
        {
            if (_settings.DebugServer != (Host.DapPort != 0)) { _settings.DebugServer = Host.DapPort != 0; ToggleDap(); }
            _settings.DebugServer = Host.DapPort != 0;
        }
        if (all || k == "gdb-server")
        {
            if (_settings.GdbServer != (Host.GdbPort != 0)) { _settings.GdbServer = Host.GdbPort != 0; ToggleGdb(); }
            _settings.GdbServer = Host.GdbPort != 0;
        }
        if (all)
        {
            // what Cancel put back that the window holds outside the settings: the bindings, the plugins' store, the palette
            SetInputMap(InputMap.FromSettings(_settings.InputMap));
            Host.ReloadKeyboardBindings();
            Host.PlatformSettings = _settings.PlatformSettings;
            if (Host.PluginCore is { IsLoaded: true } pc) Host.ApplyPluginSettings(pc.Platform);
            PaletteUi.ApplySettings(_settings);
            if (!_fullscreen) ApplyScale(_settings.Scale);
            // strict hardware mode lives in the host's debug tools, which the model's Cancel does not put back
            if (Host.StrictMode != _settings.StrictHardware && !Host.SetStrictMode(_settings.StrictHardware, out _)) _settings.StrictHardware = Host.StrictMode;
            _settings.Save();
        }
        SyncMenuTicks();
    }

    /// <summary>A button row: one of the app's windows or actions.</summary>
    void OpenFromSettings(string key)
    {
        switch (key)
        {
            case "controllers": ShowControllers(); break;
            case "hotkeys":
                var dlg = ShowControllers(false);
                dlg.TestSelectTab(2); // the Hotkeys tab
                break;
            case "gb-tilt": ShowTiltControls(); break;
            case "vr-settings": ShowVrSettings(); break;
            case "display-dialog": ShowDisplayDialog(); break;
            case "sync-now": SyncNow(); break;
            case "sync-stop": _statusLabel.Text = BatterySyncModel.StopSync(_settings); break;
            case "plugins": SettingsWindow?.ShowPage("plugins"); break;
            case "plugin-settings":
                if (Host.PluginCore is { IsLoaded: true } pc) SettingsWindow?.ShowPage(NesCore.Help.SettingsTopics.PluginPrefix + pc.Platform.Id);
                break;
            case "ra-login":
                if (Host.Achievements?.IsLoggedIn == true)
                {
                    if (MessageBox.Show(SettingsWindow ?? (IWin32Window)this, "Log out of RetroAchievements?", "RetroAchievements", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        RaLogout();
                }
                else RaLogin();
                break;
        }
        SyncMenuTicks();
    }

    /// <summary>The Settings window's dialogs and the app's side (<see cref="SettingsModel.IApp"/>): the menus' dialogs owned by the
    /// Settings window while it is open, the app's own windows and what the app applies itself.</summary>
    sealed class SettingsUi(MainForm form) : SettingsModel.IApp
    {
        readonly SystemMenusUi _ui = new(form, () => form.SettingsWindow);

        public void Status(string text) => _ui.Status(text);
        public void Warn(string title, string text) => _ui.Warn(title, text);
        public Task<bool> Ask(string title, string text) => _ui.Ask(title, text);
        public Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types) => _ui.PickFile(title, types);
        public Task<IReadOnlyList<string>?> PickFiles(string title, IReadOnlyList<(string Name, string[] Patterns)> types) => _ui.PickFiles(title, types);
        public void SystemChanged() => _ui.SystemChanged();
        public void RefreshPointer() => _ui.RefreshPointer();
        public string HotkeyText(Hotkey hotkey) => _ui.HotkeyText(hotkey);
        public void Changed(SettingRow? row) => form.SettingChanged(row);
        public void Open(string key) => form.OpenFromSettings(key);

        public Task<string?> PickFolder(string title)
        {
            if (Program.SelfTestMode) return Task.FromResult<string?>(null); // a selftest run never waits on a dialog
            using var dlg = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
            return Task.FromResult(dlg.ShowDialog(form.SettingsWindow ?? (IWin32Window)form) == DialogResult.OK ? dlg.SelectedPath : null);
        }
    }
}
