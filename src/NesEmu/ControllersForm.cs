using NesCore;
using NesCore.Systems;
using System.Globalization;

namespace NesEmu;

/// <summary>
/// Input > Controllers...: what is plugged into the console ports, which physical device drives which player (with live button
/// activity so each pad can be told apart), button bindings per player and keyboard profile, and the hotkeys. Works on a copy:
/// OK hands back <see cref="Map"/>, <see cref="Config"/> and <see cref="AutoDevices"/>.
/// </summary>
public sealed class ControllersForm : Form
{
    readonly Input _input;
    InputDevices Dev => (InputDevices)_input.Devices; // the Windows app's controllers (WindowsPlatform)
    readonly InputMap _map;
    public InputMap Map => _map;
    InputConfig _config;
    public InputConfig Config => _config;
    public bool AutoDevices;

    readonly TabControl _tabs = new() { Left = 8, Top = 8, Width = 804, Height = 782 };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    readonly Label _status = new() { Left = 8, Top = 796, Width = 620, Height = 40 }; // two lines: the hint wraps instead of being cut
    readonly Label _conflicts = new() { Left = 8, Top = 838, Width = 620, Height = 34, ForeColor = Theme.Amber, AutoEllipsis = true };
    bool _loading;

    // players tab
    readonly ComboBox _port1 = Combo(100, 18, 220), _port2 = Combo(384, 18, 210), _exp = Combo(100, 46, 300); // Port 1 and Expansion share a left edge
    readonly CheckBox _four = new() { Left = 604, Top = 19, AutoSize = true, Text = "Four Score (4 players)" };
    readonly CheckBox _auto = new() { Left = 450, Top = 47, Width = 320, Text = "Choose devices by the game" };
    readonly ComboBox[] _kb = new ComboBox[4], _pad = new ComboBox[4];
    readonly Button[] _detect = new Button[4];
    readonly Label[] _now = new Label[4];
    readonly ComboBox _swapA = Combo(100, 152, 50), _swapB = Combo(200, 152, 50);
    readonly ListView _devList = new() { Left = 10, Top = 20, Width = 758, Height = 332, View = View.Details, FullRowSelect = true, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly CheckBox _background = new() { Left = 200, Top = 359, Width = 560, Text = "Controllers keep working while BeamRacer is in the background (keyboard and mouse never do)" };
    readonly CheckBox _playerLights = new() { Left = 200, Top = 383, Width = 560, Text = "PlayStation controllers: the light bar shows the player's colour" };
    int _devVersion = -1;

    // buttons tab
    readonly ComboBox _player = Combo(64, 10, 110);
    readonly Label _kbInfo = new() { Left = 190, Top = 13, Width = 590, Height = 18 };
    readonly ToolTip _kbTip = Tips.Track(new ToolTip());
    const int ShownRows = 14; // the most actions one console reads (the Virtual Boy)
    readonly ComboBox _console = Combo(304, 10, 190);
    // hotkeys tab: what the shoulder buttons do on consoles without such buttons (InputMap.UpperShoulders / LowerShoulders)
    readonly ComboBox _upperRole = Combo(250, 2, 300), _lowerRole = Combo(250, 31, 300);
    static readonly string[] RoleNames = ["Nothing", "Rewind (LB / LT) / fast-forward (RB / RT)", "Load state (LB / LT) / save state (RB / RT)"];
    readonly Button[,] _bindBtn = new Button[ShownRows, 4];
    readonly Label[] _lights = new Label[ShownRows];
    readonly Label[] _rowNames = new Label[ShownRows];
    static readonly (ConsoleSystem System, string Name)[] Consoles =
        [(ConsoleSystem.Nes, "NES and Game Boy"), (ConsoleSystem.SuperNes, "Super NES"), (ConsoleSystem.GameBoyAdvance, "Game Boy Advance"),
         (ConsoleSystem.MasterSystem, "Master System (NES buttons)"), (ConsoleSystem.GameGear, "Game Gear (NES buttons)"),
         (ConsoleSystem.MegaDrive, "Mega Drive / Genesis"),
         (ConsoleSystem.VirtualBoy, "Virtual Boy"), (ConsoleSystem.PokemonMini, "Pokémon Mini (NES buttons)"),
         (ConsoleSystem.GameAndWatch, "Game & Watch (NES buttons)"),
         (ConsoleSystem.PcEngine, "PC Engine / TurboGrafx-16")];
    /// <summary>The console whose buttons the Buttons tab shows.</summary>
    ConsoleSystem ShownConsole => Consoles[Math.Max(0, _console.SelectedIndex)].System;
    /// <summary>The action shown in a row of the Buttons tab (-1: the row is not used by the console shown).</summary>
    int RowAction(int row) { var r = InputMap.RowsFor(ShownConsole); return row < r.Count ? (int)r[row] : -1; }
    readonly Label[] _colHead = new Label[4];
    readonly NumericUpDown _threshold = new() { Left = 670, Top = 638, Width = 56, Minimum = 5, Maximum = 95 };
    readonly Button _resetKb = new() { Left = 120, Top = 636, Width = ResetKeyboardWidth, Height = 26 }, _resetPad = new() { Left = 350, Top = 636, Width = 200, Height = 26, Text = "Reset controller to defaults" };
    /// <summary>The console's controller with each button's binding (Controls/BindingDiagramControl.cs); click a button to rebind it.</summary>
    readonly BindingDiagramControl _diagram = new() { Left = 10, Top = 428, Width = BindingDiagramControl.DesignWidth, Height = BindingDiagramControl.DesignHeight };
    int _capDiagram = -1; // the row being rebound from the diagram (a key goes to the keyboard profile, a button to the controller)

    // hotkeys tab
    readonly Button[,] _hotBtn = new Button[InputMap.HotkeyCount, 2];

    // capture
    CaptureTracker? _cap;
    PadDevice[] _capDevs = Array.Empty<PadDevice>();
    BindTarget _capTarget;
    Button? _capButton;
    int _detectPlayer = -1;
    long _ignoreClickUntil;
    InputResolver? _liveRes;

    static readonly string[] PortNames = { "Controller", "Zapper (mouse: left = shoot, right = shoot off-screen)", "Arkanoid paddle (mouse X, left click = button)", "Power Pad side A (keys 1-4 / Q-R / A-F)", "Power Pad side B (keys 1-4 / Q-R / A-F)" };
    static readonly string[] ExpNames = { "None", "Famicom 4-player adapter (players 3/4)", "Arkanoid paddle (Famicom)", "Family BASIC keyboard and Data Recorder" };

    static ComboBox Combo(int x, int y, int w) => new() { Left = x, Top = y, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };

    /// <summary>The emulated keyboard's bindings as edited (null when the running system has no keyboard).</summary>
    public KeyboardBindings? KeyboardBindings => _kbControl?.Bindings;
    KeyboardBindingControl? _kbControl;

    /// <summary>The widths of the two reset buttons and their texts (the selftest measures both states of each text).</summary>
    internal const int ResetKeyboardWidth = 220, ResetComputerKeyboardWidth = 240;
    internal static string ResetKeyboardText(int k) => k > 0 ? $"Reset keyboard {k}" : "Reset keyboard: none";
    internal const string ResetComputerKeyboardText = "Reset computer keyboard";

    public ControllersForm(Input input, InputMap map, InputConfig config, bool autoDevices, ConsoleSystem console = ConsoleSystem.Nes,
        InputKeyboard? keyboard = null, KeyboardBindings? keyboardBindings = null)
    {
        foreach (var (_, name) in Consoles) _console.Items.Add(name);
        _console.SelectedIndex = Math.Max(0, Array.FindIndex(Consoles, c => c.System == (RomFiles.IsGameBoy(console) ? ConsoleSystem.Nes : console == ConsoleSystem.Sg1000 ? ConsoleSystem.MasterSystem : console)));
        SuspendLayout();
        _input = input;
        _map = map.Clone();
        _config = config;
        AutoDevices = autoDevices;
        Text = "Controllers";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 876); // the hint starts below the tabs (it overlapped their frame)
        KeyPreview = true;

        _tabs.TabPages.Add(BuildPlayersTab());
        _tabs.TabPages.Add(BuildButtonsTab());
        _tabs.TabPages.Add(BuildHotkeysTab());
        if (keyboard != null) _tabs.TabPages.Add(BuildKeyboardTab(keyboard, keyboardBindings, console));
        var ok = new Button { Text = "OK", Left = 646, Top = 840, Width = 80, Height = 28, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Left = 732, Top = 840, Width = 80, Height = 28, DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { _tabs, _status, _conflicts, ok, cancel });
        AcceptButton = ok; CancelButton = cancel;

        Disposed += (_, _) => _kbTip.Dispose(); // the form's one tooltip, made with the form
        _kbTip.SetToolTip(_port1, "The device plugged into this port.");
        _kbTip.SetToolTip(_port2, "The device plugged into this port.");
        _kbTip.SetToolTip(_exp, "Famicom-only devices for the expansion port.");
        _kbTip.SetToolTip(_four, "NES 4-player adapter in both ports; needs a game that supports it.");
        _kbTip.SetToolTip(_auto, "Plug in the Zapper, Power Pad or other device a game is known to want when it starts.");
        _kbTip.SetToolTip(ok, "Keep the changes.");
        _kbTip.SetToolTip(cancel, "Forget the changes made in this window.");
        Theme.Apply(this);
        // laid out in pixels for Segoe UI 9 pt at 96 dpi; scaled to the actual font / dpi like designer-made forms
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ResumeLayout(false);
        LoadAll();
        _timer.Tick += (_, _) => Tick();
        Shown += (_, _) => _timer.Start();
        FormClosing += (_, _) => { EndCapture(); _timer.Stop(); };
        _status.Text = "Press buttons on a controller to see which row lights up. \"Press a button…\" assigns the next device you press to that player.";
        if (Dev.SteamDuplicateHint is { Length: > 0 } hint) { _status.ForeColor = Theme.Amber; _status.Text = hint; }
    }

    // ================================================================ players tab
    TabPage BuildPlayersTab()
    {
        var page = new TabPage("Players");
        var ports = new GroupBox { Text = "Console ports", Left = 8, Top = 4, Width = 780, Height = 78 };
        ports.Controls.AddRange(new Control[]
        {
            new Label { Text = "Port 1", Left = 10, Top = 21, Width = 48 }, _port1, new Label { Text = "Port 2", Left = 330, Top = 21, Width = 52 }, _port2, _four,
            new Label { Text = "Expansion", Left = 10, Top = 49, Width = 88 }, _exp, _auto,
        });
        foreach (var n in PortNames) { _port1.Items.Add(n); _port2.Items.Add(n); }
        foreach (var n in ExpNames) _exp.Items.Add(n);
        _port1.SelectedIndexChanged += (_, _) => { if (!_loading) _config.Port1 = (PortDevice)_port1.SelectedIndex; };
        _port2.SelectedIndexChanged += (_, _) => { if (!_loading) _config.Port2 = (PortDevice)_port2.SelectedIndex; };
        _exp.SelectedIndexChanged += (_, _) => { if (!_loading) _config.Expansion = (ExpansionDevice)_exp.SelectedIndex; };
        _four.CheckedChanged += (_, _) => { if (!_loading) _config.FourScore = _four.Checked; _port1.Enabled = _port2.Enabled = !_four.Checked; };
        _auto.CheckedChanged += (_, _) => { if (!_loading) AutoDevices = _auto.Checked; };

        var players = new GroupBox { Text = "Players: which device drives each player", Left = 8, Top = 86, Width = 780, Height = 184 };
        players.Controls.Add(new Label { Text = "Keyboard", Left = 80, Top = 18, Width = 120 });
        players.Controls.Add(new Label { Text = "Controller", Left = 210, Top = 18, Width = 200 });
        var nowDriven = new Label { Text = "Now driven by", Left = 594, Top = 18, Width = 170 };
        _kbTip.SetToolTip(nowDriven, "The device this player answers to right now.");
        players.Controls.Add(nowDriven);
        for (int p = 0; p < 4; p++)
        {
            int pl = p, y = 38 + p * 28;
            players.Controls.Add(new Label { Text = "Player " + (p + 1), Left = 10, Top = y + 3, Width = 66 });
            _kb[p] = Combo(80, y, 120);
            _kb[p].Items.AddRange(new object[] { "None", "Keyboard 1", "Keyboard 2" });
            _kbTip.SetToolTip(_kb[p], "The key set this player uses. Profiles 1 and 2 can be shared by players.");
            _kb[p].SelectedIndexChanged += (_, _) => { if (_loading) return; _map.Player[pl].Keyboard = _kb[pl].SelectedIndex; Changed(); };
            _pad[p] = Combo(210, y, 250);
            _kbTip.SetToolTip(_pad[p], "Any unassigned controller: the next free one. Pick one to keep it on this player.");
            _pad[p].SelectedIndexChanged += (_, _) =>
            {
                if (_loading || _pad[pl].SelectedItem is not DevItem it) return;
                _map.Player[pl].Controller = it.Id;
                _map.Player[pl].ControllerName = it.Name;
                Changed();
            };
            _detect[p] = new Button { Text = "Press a button…", Left = 466, Top = y - 1, Width = 122, Height = 25 }; // one line in the theme's wider font
            _kbTip.SetToolTip(_detect[p], "Then press a button on the controller this player should use. Esc cancels.");
            _detect[p].Click += (_, _) => StartDetect(pl);
            _now[p] = new Label { Left = 594, Top = y + 3, Width = 178, Height = 18, AutoEllipsis = true };
            players.Controls.AddRange(new Control[] { _kb[p], _pad[p], _detect[p], _now[p] });
        }
        for (int p = 1; p <= 4; p++) { _swapA.Items.Add(p.ToString(CultureInfo.InvariantCulture)); _swapB.Items.Add(p.ToString(CultureInfo.InvariantCulture)); }
        _swapA.SelectedIndex = 0; _swapB.SelectedIndex = 1;
        var swap = new Button { Text = "Swap", Left = 258, Top = 151, Width = 70, Height = 25 };
        _kbTip.SetToolTip(_swapA, "The first player of the two to swap.");
        _kbTip.SetToolTip(_swapB, "The second player of the two to swap.");
        _kbTip.SetToolTip(swap, "Swap the two players' devices and controller bindings.");
        swap.Click += (_, _) => SwapPlayers(_swapA.SelectedIndex, _swapB.SelectedIndex);
        players.Controls.AddRange(new Control[] { new Label { Text = "Swap player", Left = 10, Top = 155, Width = 88 }, _swapA, new Label { Text = "with", Left = 160, Top = 155, Width = 36 }, _swapB, swap,
            new Label { Text = "(devices and controller bindings change places)", Left = 336, Top = 155, Width = 400, ForeColor = Theme.Dim } });

        var devs = new GroupBox { Text = "Devices: press a button and watch its row light up", Left = 8, Top = 274, Width = 780, Height = 414 };
        _devList.Columns.Add("Device", 330);
        _devList.Columns.Add("Drives", 110);
        _devList.Columns.Add("Pressed", 300);
        Tips.Columns(_devList, _kbTip, "Each controller, keyboard and mouse that is connected.", "The player the device drives now.",
            "The buttons held on it now: press one to find its row.");
        _kbTip.SetToolTip(_background, "Controllers still drive the game while another window has the focus; the keyboard and mouse never do.");
        _kbTip.SetToolTip(_playerLights, "A PlayStation controller's light bar takes its player's colour.");
        var identify = new Button { Text = "Identify (rumble)", Left = 10, Top = 357, Width = 130, Height = 26 };
        _kbTip.SetToolTip(identify, "Make the selected controller rumble (Xbox-compatible and PlayStation only).");
        identify.Click += (_, _) =>
        {
            if (_devList.SelectedItems.Count == 0 || _devList.SelectedItems[0].Tag is not PadDevice d) { _status.Text = "Select a controller in the list first."; return; }
            _status.Text = Dev.Identify(d) ? d.Name + " rumbles." : "Only Xbox-compatible and PlayStation controllers can rumble here; press a button on it and watch the list instead.";
        };
        _background.CheckedChanged += (_, _) => { if (!_loading) { _map.BackgroundControllers = _background.Checked; Changed(); } };
        _playerLights.CheckedChanged += (_, _) => { if (!_loading) { _map.PlayerLights = _playerLights.Checked; Changed(); } };
        devs.Controls.AddRange(new Control[] { _devList, identify, _background, _playerLights });
        page.Controls.AddRange(new Control[] { ports, players, devs });
        return page;
    }

    sealed record DevItem(string Id, string Name, string Text) { public override string ToString() => Text; }

    void RebuildDeviceCombos()
    {
        var devs = Dev.Connected;
        bool was = _loading;
        _loading = true;
        for (int p = 0; p < 4; p++)
        {
            var c = _pad[p];
            c.BeginUpdate();
            c.Items.Clear();
            c.Items.Add(new DevItem("", "", "None"));
            c.Items.Add(new DevItem(InputMap.AnyController, "", "Any unassigned controller"));
            foreach (var d in devs) c.Items.Add(new DevItem(d.Id, d.Name, d.Name));
            var pl = _map.Player[p];
            if (pl.Controller.Length > 0 && pl.Controller != InputMap.AnyController && !devs.Any(d => string.Equals(d.Id, pl.Controller, StringComparison.OrdinalIgnoreCase)))
                c.Items.Add(new DevItem(pl.Controller, pl.ControllerName, (pl.ControllerName.Length > 0 ? pl.ControllerName : "Controller") + " (disconnected)"));
            foreach (DevItem it in c.Items) if (string.Equals(it.Id, pl.Controller, StringComparison.OrdinalIgnoreCase)) { c.SelectedItem = it; break; }
            c.EndUpdate();
        }
        _loading = was;
        _devList.BeginUpdate();
        _devList.Items.Clear();
        _devList.Items.Add(new ListViewItem(new[] { "Keyboard", "", "" }) { Tag = "kb" });
        _devList.Items.Add(new ListViewItem(new[] { "Mouse buttons", "", "" }) { Tag = "mouse" });
        foreach (var d in devs) _devList.Items.Add(new ListViewItem(new[] { d.Name, "", "" }) { Tag = d });
        if (devs.Length == 0) _devList.Items.Add(new ListViewItem(new[] { "(no controllers connected)", "", "" }));
        _devList.EndUpdate();
        _devVersion = Dev.Version;
        if (Dev.SteamDuplicateHint is { Length: > 0 } hint) { _status.ForeColor = Theme.Amber; _status.Text = hint; }
        RefreshConflicts(); // which players have a controller decides hotkey clashes
    }

    void SwapPlayers(int a, int b)
    {
        if (a == b) return;
        // "any" players swap the controllers they have right now
        var devs = Dev.Connected;
        var assign = PadAssigner.Assign(devs.Select(d => d.Info).ToList(), _map);
        foreach (int p in new[] { a, b })
            if (_map.Player[p].Controller == InputMap.AnyController && assign[p].Length == 1)
            {
                var d = devs[assign[p][0]];
                _map.Player[p].Controller = d.Id; _map.Player[p].ControllerName = d.Name;
            }
        (_map.Player[a], _map.Player[b]) = (_map.Player[b], _map.Player[a]);
        _status.Text = $"Players {a + 1} and {b + 1} swapped.";
        LoadAll();
        Changed();
    }

    // ================================================================ buttons tab
    TabPage BuildButtonsTab()
    {
        var page = new TabPage("Buttons");
        for (int p = 1; p <= 4; p++) _player.Items.Add("Player " + p);
        _player.SelectedIndex = 0;
        _player.SelectedIndexChanged += (_, _) => { EndCapture(); RefreshBindings(); };
        _console.SelectedIndexChanged += (_, _) => { EndCapture(); RefreshBindings(); };
        _kbTip.SetToolTip(_player, "The player whose buttons are shown.");
        _kbTip.SetToolTip(_console, "The console whose buttons are shown: each family of consoles has its own bindings.");
        _kbTip.SetToolTip(_resetKb, "Put the keys of this player's keyboard profile back to the defaults; players who share it change too.");
        _kbTip.SetToolTip(_resetPad, "Put this player's controller buttons back to the defaults.");
        _kbInfo.Left = 504; _kbInfo.Width = 280; _kbInfo.AutoEllipsis = true;
        page.Controls.AddRange(new Control[] { new Label { Text = "Player", Left = 10, Top = 13, Width = 52 }, _player,
            new Label { Text = "Console", Left = 236, Top = 13, Width = 64 }, _console, _kbInfo });
        page.Controls.Add(new Label { Text = "Button", Left = 10, Top = 42, Width = 100 });
        for (int c = 0; c < 4; c++)
        {
            _colHead[c] = new Label { Left = 120 + c * 150, Top = 42, Width = 146 };
            page.Controls.Add(_colHead[c]);
        }
        page.Controls.Add(new Label { Text = "Live", Left = 724, Top = 42, Width = 60 });
        for (int b = 0; b < ShownRows; b++)
        {
            int y = 60 + b * 26;
            _rowNames[b] = new Label { Left = 10, Top = y + 4, Width = 100 };
            page.Controls.Add(_rowNames[b]);
            for (int c = 0; c < 4; c++)
            {
                int row = b, col = c;
                var btn = new Button { Left = 120 + c * 150, Top = y, Width = 146, Height = 25, AutoEllipsis = true, UseVisualStyleBackColor = true };
                _kbTip.SetToolTip(btn, "Click, then press the key or button for this action.");
                btn.Click += (_, _) => { if (RowAction(row) >= 0) StartCapture(btn, ButtonTarget(RowAction(row), col)); };
                _bindBtn[b, c] = btn;
                page.Controls.Add(btn);
            }
            _lights[b] = new Label { Left = 724, Top = y + 2, Width = 56, Height = 20, BorderStyle = BorderStyle.FixedSingle, TextAlign = ContentAlignment.MiddleCenter };
            page.Controls.Add(_lights[b]);
        }
        _resetKb.Click += (_, _) =>
        {
            int k = _map.Player[_player.SelectedIndex].Keyboard;
            if (k == 0) return;
            InputMap.DefaultKeyboard(k - 1, _map.Keyboard[k - 1]);
            _status.Text = "Keyboard " + k + " reset to its defaults.";
            Changed();
        };
        _resetPad.Click += (_, _) => { InputMap.DefaultPad(_map.Player[_player.SelectedIndex].Pad); _status.Text = "Player " + (_player.SelectedIndex + 1) + " controller buttons reset to the defaults."; Changed(); };
        _threshold.ValueChanged += (_, _) => { if (!_loading) { _map.StickThreshold = (int)Math.Round((double)_threshold.Value * 327.67); Changed(); } };
        _diagram.ButtonActivated += StartDiagramCapture;
        page.Controls.Add(_diagram);
        _kbTip.SetToolTip(_threshold, "How far a stick must move before it counts (5-95%).");
        page.Controls.AddRange(new Control[] { _resetKb, _resetPad, new Label { Text = "Stick deadzone", Left = 566, Top = 641, Width = 100 }, _threshold, new Label { Text = "%", Left = 730, Top = 641, Width = 20 } });
        page.Controls.Add(new Label
        {
            Left = 10, Top = 670, Width = 770, Height = 84, ForeColor = Theme.Dim,
            Text = "Click a binding (or a button on the drawing: the key or controller button you press next goes to the keyboard or controller column), " +
                   "then press the key, controller button, trigger or stick direction. For a mouse button, click it on the binding itself. " +
                   "Esc cancels, Delete clears. Keyboard columns edit the player's keyboard profile (two players can share the keyboard with profiles 1 and 2); " +
                   "controller columns apply to whichever controller drives the player. Controller buttons are named as on the player's controller (Cross, A, B…) and stored by position, so they carry over to any pad.",
        });
        return page;
    }

    BindTarget ButtonTarget(int row, int col)
    {
        int p = _player.SelectedIndex;
        if (col < 2) return new BindTarget(Math.Max(0, _map.Player[p].Keyboard - 1), row, col);
        return new BindTarget(BindTarget.Pad1 + p, row, col - 2);
    }

    void RefreshBindings()
    {
        int p = _player.SelectedIndex;
        if (p < 0) return;
        var pl = _map.Player[p];
        int k = pl.Keyboard;
        _colHead[0].Text = k > 0 ? "Keyboard " + k : "Keyboard (none)";
        _colHead[1].Text = "";
        _colHead[2].Text = pl.Controller.Length > 0 ? "Controller" : "Controller (none)";
        _colHead[3].Text = "";
        // short on the line, the whole of it in the tooltip
        _kbInfo.Text = (k > 0 ? $"Keyboard profile {k} (shared)" : "No keyboard") + (pl.Controller.Length > 0 ? "" : "; no controller");
        _kbTip.SetToolTip(_kbInfo, (k > 0 ? $"Keyboard profile {k}: shared by every player that uses it" : "This player uses no keyboard: choose a profile on the Players tab") +
                       (pl.Controller.Length > 0 ? "" : "; no controller"));
        _resetKb.Text = ResetKeyboardText(k);
        _resetKb.Enabled = k > 0;
        var family = PlayerFamily(p);
        RefreshDiagram(p, k, family);
        for (int b = 0; b < ShownRows; b++)
        {
            int action = RowAction(b);
            _rowNames[b].Text = action < 0 ? "" : InputMap.ButtonLabel((NesButton)action, ShownConsole);
            _lights[b].Visible = action >= 0;
            for (int c = 0; c < 4; c++)
            {
                var btn = _bindBtn[b, c];
                btn.Visible = action >= 0;
                if (btn == _capButton || action < 0) continue;
                bool kbCol = c < 2;
                btn.Enabled = kbCol ? k > 0 : true;
                var t = ButtonTarget(action, c);
                var bind = kbCol && k == 0 ? default : InputConflicts.Table(_map, t.Table)[t.Row, t.Slot];
                btn.Text = bind.IsNone ? "(none)" : kbCol ? bind.Display : PadLabels.Display(bind, family);
                btn.ForeColor = bind.IsNone ? Theme.Dim : Theme.Ink; // an empty binding reads as empty, not as a key called "-"
            }
        }
    }

    /// <summary>Button names for a player's controller column: the controller driving it, else the one it is set to.</summary>
    PadFamily PlayerFamily(int p)
    {
        var devs = Dev.Connected;
        var assign = PadAssigner.Assign(devs.Select(d => d.Info).ToList(), _map);
        if (assign[p].Length > 0) return PadLabels.Common(assign[p].Select(i => devs[i].Family));
        string type = PadAssigner.TypeOfId(_map.Player[p].Controller);
        if (type == "xinput") return PadFamily.Xbox;
        if (type.Length == 13 && int.TryParse(type.AsSpan(4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int vid) &&
            int.TryParse(type.AsSpan(9, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int pid)) return PadFamilies.Of(vid, pid);
        return PadLabels.Default;
    }

    // ================================================================ hotkeys tab
    TabPage BuildHotkeysTab()
    {
        var page = new TabPage("Hotkeys");
        var panel = new Panel { Left = 4, Top = 4, Width = 788, Height = 652, AutoScroll = true };
        panel.Controls.Add(new Label { Text = "LB / RB on consoles without them", Left = 6, Top = 7, Width = 240 });
        panel.Controls.Add(new Label { Text = "LT / RT on consoles without them", Left = 6, Top = 36, Width = 240 });
        foreach (var c in new[] { _upperRole, _lowerRole }) { c.Items.AddRange(RoleNames); panel.Controls.Add(c); }
        _kbTip.SetToolTip(_upperRole, "What LB / RB do where the game's pad has no such button. A hotkey or game button on them wins.");
        _kbTip.SetToolTip(_lowerRole, "What LT / RT do where the game's pad has no such button. A hotkey or game button on them wins.");
        _upperRole.SelectedIndexChanged += (_, _) => { if (!_loading && _upperRole.SelectedIndex >= 0) { _map.UpperShoulders = (ShoulderRole)_upperRole.SelectedIndex; Changed(); } };
        _lowerRole.SelectedIndexChanged += (_, _) => { if (!_loading && _lowerRole.SelectedIndex >= 0) { _map.LowerShoulders = (ShoulderRole)_lowerRole.SelectedIndex; Changed(); } };
        for (int h = 0; h < InputMap.HotkeyCount; h++)
        {
            int y = 66 + h * 29;
            panel.Controls.Add(new Label { Text = InputMap.HotkeyName((Hotkey)h), Left = 6, Top = y + 5, Width = 240 });
            for (int s = 0; s < 2; s++)
            {
                int row = h, slot = s;
                var btn = new Button { Left = 250 + s * 230, Top = y, Width = 224, Height = 27, AutoEllipsis = true, UseVisualStyleBackColor = true };
                _kbTip.SetToolTip(btn, "Click, then press the key or button for this action.");
                btn.Click += (_, _) => StartCapture(btn, new BindTarget(BindTarget.HotkeyTable, row, slot));
                _hotBtn[h, s] = btn;
                panel.Controls.Add(btn);
            }
        }
        var reset = new Button { Text = "Reset hotkeys to defaults", Left = 8, Top = 664, Width = 200, Height = 26 };
        _kbTip.SetToolTip(reset, "Put every hotkey back to its default keys and buttons.");
        reset.Click += (_, _) => { InputMap.DefaultHotkeys(_map.Hotkeys); _status.Text = "Hotkeys reset to the defaults."; Changed(); };
        page.Controls.AddRange(new Control[] { panel, reset, new Label
        {
            Left = 216, Top = 660, Width = 570, Height = 40, ForeColor = Theme.Dim,
            Text = "Keys may use Ctrl / Alt / Shift. Controller hotkeys may be a combination: hold the first button, press the second (e.g. Back + RB). " +
                   "Held hotkeys act while held; the others fire on press.",
        } });
        return page;
    }

    void RefreshHotkeys()
    {
        for (int h = 0; h < InputMap.HotkeyCount; h++)
            for (int s = 0; s < 2; s++)
            {
                if (_hotBtn[h, s] == _capButton) continue;
                var b = _map.Hotkeys[h, s];
                _hotBtn[h, s].Text = b.IsNone ? "(none)" : b.Display;
                _hotBtn[h, s].ForeColor = b.IsNone ? Theme.Dim : Theme.Ink;
            }
    }

    // ================================================================ common
    void LoadAll()
    {
        _loading = true;
        _port1.SelectedIndex = (int)_config.Port1; _port2.SelectedIndex = (int)_config.Port2; _exp.SelectedIndex = (int)_config.Expansion;
        _four.Checked = _config.FourScore; _port1.Enabled = _port2.Enabled = !_config.FourScore; _auto.Checked = AutoDevices;
        for (int p = 0; p < 4; p++) _kb[p].SelectedIndex = Math.Clamp(_map.Player[p].Keyboard, 0, 2);
        _background.Checked = _map.BackgroundControllers;
        _playerLights.Checked = _map.PlayerLights;
        _upperRole.SelectedIndex = (int)_map.UpperShoulders;
        _lowerRole.SelectedIndex = (int)_map.LowerShoulders;
        _threshold.Value = Math.Clamp((decimal)Math.Round(_map.StickThreshold / 327.67), _threshold.Minimum, _threshold.Maximum);
        _loading = false;
        RebuildDeviceCombos();
        RefreshBindings();
        RefreshHotkeys();
        RefreshConflicts();
    }

    void Changed()
    {
        _liveRes = null;
        RefreshBindings();
        RefreshHotkeys();
        RefreshConflicts();
    }

    bool[] PadPlayers() => InputConflicts.PadPlayers(_map, Dev.Connected.Select(d => d.Info).ToList());

    void RefreshConflicts()
    {
        var c = InputConflicts.All(_map, padPlayers: PadPlayers());
        _conflicts.Text = c.Count == 0 ? "" : $"{c.Count} conflict{(c.Count > 1 ? "s" : "")}: " + string.Join("; ", c.Take(4)) + (c.Count > 4 ? "; …" : "");
    }

    PadDevice[] _maskDevs = Array.Empty<PadDevice>();
    ulong[] PadMasks()
    {
        Dev.PollXInput();
        _maskDevs = Dev.Connected;
        var m = new ulong[_maskDevs.Length];
        for (int i = 0; i < m.Length; i++) m[i] = _maskDevs[i].Connected ? _maskDevs[i].State.Active(_map.StickThreshold) : 0;
        return m;
    }

    void StartCapture(Button b, BindTarget t)
    {
        if (Environment.TickCount64 < _ignoreClickUntil) return;
        EndCapture();
        if (t.IsKeyboard && _map.Player[_player.SelectedIndex].Keyboard == 0) return;
        var mode = t.IsHotkey ? CaptureTracker.Mode.Hotkey : t.IsKeyboard ? CaptureTracker.Mode.Keyboard : CaptureTracker.Mode.Pad;
        _cap = new CaptureTracker(mode, Win32Keys.Instance, PadMasks());
        _capDevs = _maskDevs;
        _capTarget = t;
        _capButton = b;
        b.Text = mode switch { CaptureTracker.Mode.Keyboard => "Press a key…", CaptureTracker.Mode.Pad => "Press a button / stick…", _ => "Press a key or button…" };
        b.BackColor = Theme.Waiting;
        _tabs.Focus(); // keep Space / Enter from clicking the button again
        _status.ForeColor = Theme.Ink;
        _status.Text = "Waiting for input for " + t.Describe() + " - Esc cancels, Delete clears.";
    }

    void StartDetect(int p)
    {
        EndCapture();
        _cap = new CaptureTracker(CaptureTracker.Mode.AnyDevice, Win32Keys.Instance, PadMasks());
        _capDevs = _maskDevs;
        _detectPlayer = p;
        _capButton = _detect[p];
        _detect[p].Text = "Waiting…";
        _detect[p].BackColor = Theme.Waiting;
        _tabs.Focus();
        _status.ForeColor = Theme.Ink;
        _status.Text = $"Press a button on the controller (or a key on the keyboard) for player {p + 1} - Esc cancels.";
    }

    void EndCapture()
    {
        if (_capButton != null) { _capButton.BackColor = Theme.Raised; }
        if (_detectPlayer >= 0) _detect[_detectPlayer].Text = "Press a button…";
        _cap = null; _capButton = null; _detectPlayer = -1; _capDiagram = -1;
        _diagram.Capturing = -1;
        RefreshBindings();
        RefreshHotkeys();
    }

    void FinishCapture()
    {
        var cap = _cap!;
        var st = cap.Result;
        if (cap.Bind.IsMouse) _ignoreClickUntil = Environment.TickCount64 + 500; // the click that bound it must not restart capture
        if (_detectPlayer >= 0)
        {
            int p = _detectPlayer;
            if (st == CaptureTracker.State.Done) AssignDetected(p, cap);
            else _status.Text = "Cancelled.";
            EndCapture();
            LoadAll();
            return;
        }
        var t = _capTarget;
        if (_capDiagram >= 0 && !DiagramTarget(cap, ref st, ref t)) { EndCapture(); Changed(); return; }
        var table = InputConflicts.Table(_map, t.Table);
        if (st == CaptureTracker.State.Cleared) { table[t.Row, t.Slot] = default; _status.Text = t.Describe() + ": cleared."; }
        else if (st == CaptureTracker.State.Done)
        {
            table[t.Row, t.Slot] = cap.Bind;
            if (table[t.Row, 1 - t.Slot] == cap.Bind) table[t.Row, 1 - t.Slot] = default;
            var uses = InputConflicts.UsesOf(_map, t, cap.Bind, PadPlayers());
            var family = cap.PadIndex >= 0 && cap.PadIndex < _capDevs.Length ? _capDevs[cap.PadIndex].Family : PadLabels.Default;
            _status.Text = t.Describe() + " = " + PadLabels.Display(cap.Bind, family) + (uses.Count > 0 ? "   (also used by: " + string.Join(", ", uses) + ")" : "");
            _status.ForeColor = uses.Count > 0 ? Theme.Amber : Theme.Ink;
        }
        else _status.Text = "Cancelled.";
        EndCapture();
        Changed();
    }

    void AssignDetected(int p, CaptureTracker cap)
    {
        var pl = _map.Player[p];
        if (cap.PadIndex >= 0 && cap.PadIndex < _capDevs.Length)
        {
            var d = _capDevs[cap.PadIndex];
            for (int o = 0; o < 4; o++)
                if (o != p && string.Equals(_map.Player[o].Controller, d.Id, StringComparison.OrdinalIgnoreCase)) _map.Player[o].Controller = InputMap.AnyController;
            pl.Controller = d.Id;
            pl.ControllerName = d.Name;
            _status.Text = $"Player {p + 1} now uses {d.Name}.";
        }
        else if (cap.Bind.IsKey)
        {
            bool In(int k) { var t = _map.Keyboard[k]; for (int r = 0; r < InputMap.Buttons; r++) for (int s = 0; s < 2; s++) if (t[r, s].IsKey && t[r, s].Code == cap.Bind.Code) return true; return false; }
            pl.Keyboard = In(1) && !In(0) ? 2 : 1;
            _status.Text = $"Player {p + 1} now uses keyboard profile {pl.Keyboard}.";
        }
        _status.ForeColor = Theme.Ink;
        Changed();
    }

    // ================================================================ keyboard tab (computers)
    TabPage BuildKeyboardTab(InputKeyboard keyboard, KeyboardBindings? bindings, ConsoleSystem console)
    {
        var page = new TabPage("Keyboard");
        var help = new Label
        {
            Left = 10, Top = 10, Width = 770, Height = 44,
            Text = $"The {ConsoleSystems.Name(console)} keyboard: each key shows the PC keys that press it (by position on the PC keyboard). Click a key and press "
                + "the PC key for it; right-click (or, with no key waiting, the Menu key or Shift+F10) clears a key or goes back to its default. Keys bound to pads or hotkeys only reach the machine while the keyboard is captured (Scroll Lock).",
        };
        _kbControl = new KeyboardBindingControl(keyboard, bindings ?? NesCore.KeyboardBindings.Defaults) { Left = 10, Top = 60, Width = 770, Height = 560 };
        _kbControl.Status += t => { _status.ForeColor = Theme.Ink; _status.Text = t; };
        _kbTip.SetToolTip(_kbControl, "Click, then press the PC key for it; every key binds, Menu key included. Esc cancels. Right-click a key, or press the Menu key over it while no key waits, to clear it or reset it.");
        var reset = new Button { Text = ResetComputerKeyboardText, Left = 10, Top = 630, Width = ResetComputerKeyboardWidth, Height = 28 };
        _kbTip.SetToolTip(reset, "Put every key of the computer keyboard back to its default.");
        reset.Click += (_, _) => _kbControl.ResetAll();
        page.Controls.AddRange(new Control[] { help, _kbControl, reset });
        return page;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (msg.Msg is 0x100 or 0x104 && _kbControl != null && _kbControl.TakeKey(keyData)) return true; // the keyboard tab waits for a key
        if (_cap != null) return true; // every key goes to the capture
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ================================================================ live view
    void Tick()
    {
        var masks = PadMasks();
        var devs = _maskDevs;
        if (_cap != null && Win32Keys.AppActive()) // keys typed in another program are not captured
        {
            bool over = _capButton != null && _capButton.ClientRectangle.Contains(_capButton.PointToClient(Cursor.Position));
            if (_cap.Feed(Win32Keys.Instance, masks, over) != CaptureTracker.State.Pending) { _capDevs = devs; FinishCapture(); }
        }
        if (Dev.Version != _devVersion) RebuildDeviceCombos();
        if (_tabs.SelectedIndex == 0) UpdatePlayersLive(devs, masks);
        else if (_tabs.SelectedIndex == 1) UpdateLights(devs, masks);
    }

    void UpdatePlayersLive(PadDevice[] devs, ulong[] masks)
    {
        var assign = PadAssigner.Assign(devs.Select(d => d.Info).ToList(), _map);
        var keys = Win32Keys.Instance;
        bool active = Win32Keys.AppActive();
        var down = new List<string>();
        if (active) for (int vk = 8; vk < 256; vk++) if (!Vk.IsMouse(vk) && vk is not (0x10 or 0x11 or 0x12) && keys.Down(vk)) down.Add(Vk.Name(vk));
        var mouse = new List<string>();
        if (active) foreach (int vk in new[] { 1, 2, 4, 5, 6 }) if (keys.Down(vk)) mouse.Add(Vk.Name(vk));
        foreach (ListViewItem it in _devList.Items)
        {
            string drives = "", pressed = "";
            if (it.Tag is "kb")
            {
                drives = string.Join(", ", Enumerable.Range(0, 4).Where(p => _map.Player[p].Keyboard > 0).Select(p => "P" + (p + 1) + " (kb " + _map.Player[p].Keyboard + ")"));
                pressed = string.Join(" ", down);
            }
            else if (it.Tag is "mouse") pressed = string.Join(", ", mouse);
            else if (it.Tag is PadDevice d)
            {
                int idx = Array.IndexOf(devs, d);
                drives = string.Join(", ", Enumerable.Range(0, 4).Where(p => idx >= 0 && assign[p].Contains(idx)).Select(p => "Player " + (p + 1)));
                if (drives.Length == 0) drives = "nobody";
                if (idx >= 0) pressed = Pressed(masks[idx], d.Family);
            }
            Set(it, 1, drives);
            Set(it, 2, pressed);
            var bg = pressed.Length > 0 ? Theme.Lit : Theme.Void;
            if (it.BackColor != bg) it.BackColor = bg;
        }
        for (int p = 0; p < 4; p++)
        {
            var parts = new List<string>();
            var pl = _map.Player[p];
            if (pl.Keyboard > 0) parts.Add("Keyboard " + pl.Keyboard);
            bool lit = false;
            foreach (int i in assign[p]) { parts.Add(devs[i].Name); lit |= masks[i] != 0; }
            if (pl.Controller.Length > 0 && pl.Controller != InputMap.AnyController && !devs.Any(d => string.Equals(d.Id, pl.Controller, StringComparison.OrdinalIgnoreCase)) && assign[p].Length == 0)
                parts.Add((pl.ControllerName.Length > 0 ? pl.ControllerName : "controller") + " (disconnected)");
            string text = parts.Count == 0 ? "nothing" : string.Join(" + ", parts);
            if (_now[p].Text != text) { _now[p].Text = text; }
            var bg = lit ? Theme.Lit : Theme.Night;
            if (_now[p].BackColor != bg) _now[p].BackColor = bg;
        }
    }

    static void Set(ListViewItem it, int col, string text) { if (it.SubItems[col].Text != text) it.SubItems[col].Text = text; }

    static string Pressed(ulong m, PadFamily family)
    {
        if (m == 0) return "";
        var l = new List<string>();
        for (int e = 0; e < PadElem.Count; e++) if ((m >> e & 1) != 0) l.Add(PadLabels.Name(e, family));
        return string.Join(", ", l);
    }

    void UpdateLights(PadDevice[] devs, ulong[] masks)
    {
        _liveRes ??= new InputResolver(_map);
        int p = _player.SelectedIndex;
        var assign = PadAssigner.Assign(devs.Select(d => d.Info).ToList(), _map);
        ulong m = 0;
        foreach (int i in assign[p]) m |= masks[i];
        int v = _cap != null ? 0 : _liveRes.ResolveRows(p, Win32Keys.AppActive() ? Win32Keys.Instance : null, m, false, ShownConsole);
        for (int b = 0; b < ShownRows; b++)
        {
            int action = RowAction(b);
            bool on = action >= 0 && (v >> action & 1) != 0;
            var bg = on ? Theme.Lit : Theme.Raised;
            if (_lights[b].BackColor != bg) { _lights[b].BackColor = bg; _lights[b].Text = on ? "ON" : ""; }
        }
        _diagram.Held = TestHeld ?? DiagramHeld(v);
    }

    // ================================================================ the diagram
    /// <summary>The console's buttons in the table's order, named as on its pad.</summary>
    string[] DiagramNames()
    {
        var rows = InputMap.RowsFor(ShownConsole);
        var n = new string[rows.Count];
        for (int i = 0; i < n.Length; i++) n[i] = InputMap.ButtonLabel(rows[i], ShownConsole);
        return n;
    }

    void RefreshDiagram(int p, int k, PadFamily family)
    {
        var rows = InputMap.RowsFor(ShownConsole);
        _diagram.SetButtons(ShownConsole, DiagramNames());
        var shortText = new string[rows.Count];
        var full = new string[rows.Count];
        var pad = InputConflicts.Table(_map, BindTarget.Pad1 + p);
        var kb = k > 0 ? InputConflicts.Table(_map, k - 1) : null;
        for (int i = 0; i < rows.Count; i++)
        {
            int a = (int)rows[i];
            string Pad(Bind b) => b.IsNone ? "" : PadLabels.Display(b, family) is var d && d.StartsWith("Pad ", StringComparison.Ordinal) ? d[4..] : PadLabels.Display(b, family);
            string Both(string x, string y) => x.Length == 0 ? y : y.Length == 0 ? x : x + ", " + y;
            string keys = kb == null ? "" : Both(kb[a, 0].IsNone ? "" : kb[a, 0].Display, kb[a, 1].IsNone ? "" : kb[a, 1].Display);
            string pads = Both(Pad(pad[a, 0]), Pad(pad[a, 1]));
            string first = kb == null || kb[a, 0].IsNone ? kb == null ? "" : kb[a, 1].IsNone ? "" : kb[a, 1].Display : kb[a, 0].Display;
            string firstPad = !pad[a, 0].IsNone ? Pad(pad[a, 0]) : Pad(pad[a, 1]);
            shortText[i] = first.Length == 0 && firstPad.Length == 0 ? "(none)" : first.Length == 0 ? firstPad : firstPad.Length == 0 ? first : first + "  \u00B7  " + firstPad;
            full[i] = (k > 0 ? $"keyboard {k}: " + (keys.Length > 0 ? keys : "none") : "no keyboard") + "; controller: " + (pads.Length > 0 ? pads : "none") +
                      ". Click to change: press a key or a controller button.";
        }
        _diagram.SetBindings(shortText, full);
    }

    /// <summary>Held actions (bit = <see cref="NesButton"/>) as the diagram's bits (bit = row).</summary>
    uint DiagramHeld(int actions)
    {
        var rows = InputMap.RowsFor(ShownConsole);
        uint m = 0;
        for (int i = 0; i < rows.Count; i++) if ((actions >> (int)rows[i] & 1) != 0) m |= 1u << i;
        return m;
    }

    void StartDiagramCapture(int row)
    {
        if (Environment.TickCount64 < _ignoreClickUntil || RowAction(row) < 0) return;
        EndCapture();
        bool keys = _map.Player[_player.SelectedIndex].Keyboard > 0;
        _cap = new CaptureTracker(keys ? CaptureTracker.Mode.AnyDevice : CaptureTracker.Mode.Pad, Win32Keys.Instance, PadMasks());
        _capDevs = _maskDevs;
        _capTarget = ButtonTarget(RowAction(row), keys ? 0 : 2);
        _capDiagram = row;
        _diagram.Capturing = row;
        _status.ForeColor = Theme.Ink;
        _status.Text = $"Player {_player.SelectedIndex + 1}: press a {(keys ? "key or a " : "")}controller button for {InputMap.ButtonLabel((NesButton)RowAction(row), ShownConsole)} - Esc cancels, Delete clears.";
    }

    /// <summary>A capture started from the diagram: a key goes to the player's keyboard profile, a controller button to the player's
    /// controller (first column); Delete clears both. False when it is handled here (cleared or cancelled).</summary>
    bool DiagramTarget(CaptureTracker cap, ref CaptureTracker.State st, ref BindTarget t)
    {
        int action = RowAction(_capDiagram);
        if (action < 0) return false;
        if (st == CaptureTracker.State.Cleared)
        {
            int p = _player.SelectedIndex, k = _map.Player[p].Keyboard;
            if (k > 0) InputConflicts.Table(_map, k - 1)[action, 0] = default;
            InputConflicts.Table(_map, BindTarget.Pad1 + p)[action, 0] = default;
            _status.Text = $"Player {p + 1} {InputMap.ButtonLabel((NesButton)action, ShownConsole)}: first key and controller button cleared.";
            return false;
        }
        if (st != CaptureTracker.State.Done) { _status.Text = "Cancelled."; return false; }
        t = ButtonTarget(action, cap.Bind.IsKey ? 0 : 2);
        return true;
    }

    // ================================================================ selftest hooks
    internal void TestSelectTab(int i) => _tabs.SelectedIndex = i;
    /// <summary>The open tab's name ("Players", "Buttons", "Hotkeys", "Keyboard"): F1 opens its page (ContextHelp.cs).</summary>
    internal string SelectedTabName => _tabs.SelectedTab?.Text ?? "";
    internal void TestSetBind(BindTarget t, Bind b) { InputConflicts.Table(_map, t.Table)[t.Row, t.Slot] = b; Changed(); }
    internal string TestConflictText => _conflicts.Text;
    internal string TestBindText(int row, int col) => _bindBtn[row, col].Text;
    internal void TestOk() { DialogResult = DialogResult.OK; Close(); }
    internal BindingDiagramControl TestDiagram => _diagram;
    /// <summary>Selftest: the console the Buttons tab shows, and buttons to show held on the diagram (null = live).</summary>
    internal void TestShowConsole(ConsoleSystem s) => _console.SelectedIndex = Math.Max(0, Array.FindIndex(Consoles, c => c.System == s));
    internal uint? TestHeld;
    internal void TestDiagramClick(int row) => StartDiagramCapture(row);
    internal bool TestCapturing => _cap != null;
    internal void TestEndCapture() => EndCapture();
    internal string TestStatus => _status.Text;
}
