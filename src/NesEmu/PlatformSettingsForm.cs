using System.Globalization;
using BeamRacer.Sdk;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// Emulation &gt; Platforms &gt; (a plugin platform) settings: the window is made from the platform's settings schema (docs/PLUGINS.md,
/// Settings), so a plugin needs no UI code. One row per setting, under its group's heading: a tick box, a list, a number, a file or
/// folder with Browse, or a colour; the help text as a tooltip and under the row. With a game of the platform running, the
/// settings a plugin marks per-game can be stored for that game alone ("This game").
/// </summary>
sealed class PlatformSettingsForm : Form
{
    readonly PlatformEntry _platform;
    readonly PluginSettings _store;
    readonly string? _game;
    readonly ComboBox _scope = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    readonly TableLayoutPanel _table = new() { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, Padding = new Padding(8) };
    readonly ToolTip _tips = Tips.Track(new ToolTip { AutoPopDelay = 20000 });
    readonly List<(SettingDef Def, Func<string> Read, Action<string> Write, CheckBox? Own, Control Editor)> _rows = [];

    /// <summary>The settings whose stored value changed (with their apply rule), after OK.</summary>
    public List<SettingDef> Changed { get; } = [];

    /// <param name="game">The running game of this platform (its settings identity), or null.</param>
    public PlatformSettingsForm(PlatformEntry platform, PluginSettings store, string? game)
    {
        _platform = platform;
        _store = store;
        _game = game;
        Text = platform.Name + " settings";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(720, 560);
        MinimizeBox = false;
        ShowInTaskbar = false;
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bool anyPerGame = platform.Settings.Items.Any(d => d.PerGame);
        _scope.Items.Add("All " + platform.Name + " games");
        if (game != null && anyPerGame) _scope.Items.Add("This game only: " + game);
        _scope.SelectedIndex = 0;
        _scope.Enabled = _scope.Items.Count > 1;
        _scope.SelectedIndexChanged += (_, _) => LoadValues();
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 0) };
        top.Controls.Add(new Label { Text = "Settings for", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        top.Controls.Add(_scope);
        Build();
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var defaults = new Button { Text = "&Defaults", AutoSize = true };
        defaults.Click += (_, _) => { foreach (var r in _rows) { r.Write(PluginSettings.Normalize(r.Def, null)); if (r.Own != null) r.Own.Checked = false; } };
        _tips.SetToolTip(ok, "Keep these settings.");
        _tips.SetToolTip(cancel, "Close without changing anything.");
        _tips.SetToolTip(defaults, "Set every setting back to its default (OK keeps it).");
        _tips.SetToolTip(_scope, "Change the settings for every game of the platform, or for this game only.");
        ok.Click += (_, _) => Store();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        buttons.Controls.AddRange([cancel, ok, defaults]);
        Controls.Add(_table);
        Controls.Add(top);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        LoadValues();
        Theme.Apply(this, keepFont: true);
    }

    string? Game => _scope.SelectedIndex == 1 ? _game : null;

    void Build()
    {
        string? group = null;
        foreach (var d in _platform.Settings.Items)
        {
            string g = d.Group ?? "";
            if (g != group && g.Length > 0)
            {
                var head = new Label { Text = Tr(g), AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(0, 10, 0, 2) };
                _table.Controls.Add(head);
                _table.SetColumnSpan(head, 2);
            }
            group = g;
            AddRow(d);
        }
        if (_platform.Settings.Items.Count == 0)
            _table.Controls.Add(new Label { Text = _platform.Name + " has no settings.", AutoSize = true });
    }

    string Tr(string text) => _platform.Text(text, CultureInfo.CurrentUICulture.Name);

    void AddRow(SettingDef d)
    {
        var label = new Label { Text = Tr(d.Label), AutoSize = true, Padding = new Padding(0, 6, 0, 0), MaximumSize = new Size(200, 0) };
        Control editor;
        Func<string> read;
        Action<string> write;
        switch (d.Kind)
        {
            case SettingKind.Bool:
                var cb = new CheckBox { AutoSize = true, Text = "" };
                (editor, read, write) = (cb, () => cb.Checked ? "true" : "false", v => cb.Checked = v == "true");
                break;
            case SettingKind.Choice:
                var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380 };
                foreach (var c in d.Choices) combo.Items.Add(Tr(c.Label));
                (editor, read, write) = (combo,
                    () => combo.SelectedIndex >= 0 && combo.SelectedIndex < d.Choices.Count ? d.Choices[combo.SelectedIndex].Value : "",
                    v => combo.SelectedIndex = Math.Max(0, d.Choices.ToList().FindIndex(c => c.Value == v)));
                break;
            case SettingKind.Int:
                var num = new NumericUpDown { Minimum = d.Min, Maximum = Math.Max(d.Min, d.Max), Width = 100 };
                (editor, read, write) = (num, () => ((int)num.Value).ToString(CultureInfo.InvariantCulture),
                    v => num.Value = Math.Clamp(int.Parse(v, CultureInfo.InvariantCulture), (int)num.Minimum, (int)num.Maximum));
                break;
            case SettingKind.Colour:
                var swatch = new Button { Width = 90, Text = "", FlatStyle = FlatStyle.Flat };
                swatch.Click += (_, _) =>
                {
                    using var dlg = new ColorDialog { Color = swatch.BackColor, FullOpen = true };
                    if (dlg.ShowDialog(this) == DialogResult.OK) swatch.BackColor = Color.FromArgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
                };
                (editor, read, write) = (swatch, () => $"#{swatch.BackColor.R:X2}{swatch.BackColor.G:X2}{swatch.BackColor.B:X2}",
                    v => swatch.BackColor = ColorTranslator.FromHtml(v));
                break;
            default: // a file or a folder: a path and Browse
                var path = new TextBox { Width = 230 };
                var browse = new Button { Text = "Browse…", AutoSize = true };
                bool folder = d.Kind == SettingKind.Folder;
                browse.Click += (_, _) =>
                {
                    if (folder)
                    {
                        using var dlg = new FolderBrowserDialog { SelectedPath = path.Text };
                        if (dlg.ShowDialog(this) == DialogResult.OK) path.Text = dlg.SelectedPath;
                    }
                    else
                    {
                        using var dlg = new OpenFileDialog { Filter = d.FileFilter.Length > 0 ? d.FileFilter + "|All files (*.*)|*.*" : "All files (*.*)|*.*", Title = Tr(d.Label) };
                        if (dlg.ShowDialog(this) == DialogResult.OK) path.Text = dlg.FileName;
                    }
                };
                var clear = new Button { Text = "Clear", AutoSize = true };
                clear.Click += (_, _) => path.Text = "";
                var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                flow.Controls.AddRange([path, browse, clear]);
                (editor, read, write) = (flow, () => path.Text.Trim(), v => path.Text = v);
                break;
        }
        CheckBox? own = null;
        var cell = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        cell.Controls.Add(editor);
        if (d.PerGame && _game != null)
        {
            own = new CheckBox { Text = "Own value for this game", AutoSize = true, Visible = false };
            cell.Controls.Add(own);
        }
        if (d.Help.Length > 0)
        {
            cell.Controls.Add(new Label { Text = Tr(d.Help), AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText });
            _tips.SetToolTip(label, Tr(d.Help));
            _tips.SetToolTip(editor, Tr(d.Help));
        }
        if (d.Apply == SettingApply.NextLoad && d.Kind != SettingKind.Bool && d.Help.Length == 0) _tips.SetToolTip(editor, "Applies when the game is next started (OK offers a power cycle).");
        _table.Controls.Add(label);
        _table.Controls.Add(cell);
        _rows.Add((d, read, write, own, editor));
    }

    void LoadValues()
    {
        string? game = Game;
        foreach (var r in _rows)
        {
            bool perGameRow = game != null && r.Def.PerGame;
            r.Write(_store.Get(_platform, r.Def.Key, perGameRow ? game : null));
            r.Editor.Enabled = game == null || r.Def.PerGame; // "This game" changes only what a game may have of its own
            if (r.Own != null)
            {
                r.Own.Visible = perGameRow;
                r.Own.Checked = perGameRow && _store.HasGameValue(_platform, r.Def.Key, game!);
            }
        }
    }

    void Store()
    {
        string? game = Game;
        foreach (var r in _rows)
        {
            string before = _store.Get(_platform, r.Def.Key, _game);
            if (game != null && r.Def.PerGame)
                _store.Set(_platform, r.Def.Key, r.Own?.Checked == true ? r.Read() : null, game); // unticked: the platform's value
            else if (game == null)
                _store.Set(_platform, r.Def.Key, r.Read());
            if (_store.Get(_platform, r.Def.Key, _game) != before) Changed.Add(r.Def);
        }
    }
}
