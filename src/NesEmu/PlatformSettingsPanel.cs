using System.Globalization;
using BeamRacer.Sdk;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// A plugin platform's page of the Settings window (it was Emulation &gt; Platforms &gt; (a platform) settings): made from the
/// platform's settings schema (docs/PLUGINS.md, Settings), so a plugin needs no UI code. One row per setting, under its group's
/// heading: a tick box, a list, a number, a file or folder with Browse, or a colour; the help text as a tooltip and under the row.
/// With a game of the platform running, the settings a plugin marks per-game can be stored for that game alone ("This game").
/// Every change is kept at once (the Settings window's Cancel puts the store back with the rest of the settings) and reported
/// with <see cref="ValueChanged"/>, so the window applies it as the setting's rule says.
/// </summary>
sealed class PlatformSettingsPanel : UserControl
{
    readonly PlatformEntry _platform;
    readonly Func<PluginSettings> _store;
    readonly string? _game;
    readonly ToolTip _tips;
    readonly ComboBox _scope = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
    readonly TableLayoutPanel _table = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 0, Margin = Padding.Empty };
    readonly List<(SettingDef Def, Func<string> Read, Action<string> Write, CheckBox? Own, Control Editor)> _rows = [];
    bool _loading;

    /// <summary>A setting's stored value changed (the window applies it now or at the next start, by its rule).</summary>
    public event Action<SettingDef>? ValueChanged;

    /// <summary>The platform this page is for.</summary>
    public PlatformEntry Platform => _platform;

    /// <param name="store">The settings' plugin store (read each time: Cancel replaces it).</param>
    /// <param name="game">The running game of this platform (its settings identity), or null.</param>
    /// <param name="tips">The window's one tooltip.</param>
    public PlatformSettingsPanel(PlatformEntry platform, Func<PluginSettings> store, string? game, ToolTip tips)
    {
        ArgumentNullException.ThrowIfNull(platform);
        _platform = platform;
        _store = store;
        _game = game;
        _tips = tips;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bool anyPerGame = platform.Settings.Items.Any(d => d.PerGame);
        _scope.Items.Add("All " + platform.Name + " games");
        if (game != null && anyPerGame) _scope.Items.Add("This game only: " + game);
        _scope.SelectedIndex = 0;
        _scope.Enabled = _scope.Items.Count > 1;
        _scope.SelectedIndexChanged += (_, _) => LoadValues();
        _tips.SetToolTip(_scope, "Change the settings for every game of the platform, or for this game only.");
        var scopeLabel = new Label { Text = "Settings for", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) };
        Put(scopeLabel, _scope);
        Build();
        Controls.Add(_table);
        LoadValues();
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
                var head = new Label { Text = Tr(g), AutoSize = true, ForeColor = Theme.Cyan, Margin = new Padding(3, 12, 3, 3) };
                Put(head, null);
            }
            group = g;
            AddRow(d);
        }
        if (_platform.Settings.Items.Count == 0)
        {
            var none = new Label { Text = _platform.Name + " has no settings.", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            Put(none, null);
        }
    }

    string Tr(string text) => _platform.Text(text, CultureInfo.CurrentUICulture.Name);

    void AddRow(SettingDef d)
    {
        var label = new Label { Text = Tr(d.Label), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3), MaximumSize = new Size(220, 0), UseMnemonic = false };
        Control editor;
        Func<string> read;
        Action<string> write;
        switch (d.Kind)
        {
            case SettingKind.Bool:
                var cb = new CheckBox { AutoSize = true, Text = Tr(d.Label), UseMnemonic = false };
                label.Text = "";
                cb.CheckedChanged += (_, _) => Edited(d);
                (editor, read, write) = (cb, () => cb.Checked ? "true" : "false", v => cb.Checked = v == "true");
                break;
            case SettingKind.Choice:
                var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
                foreach (var c in d.Choices) combo.Items.Add(Tr(c.Label));
                combo.SelectedIndexChanged += (_, _) => Edited(d);
                (editor, read, write) = (combo,
                    () => combo.SelectedIndex >= 0 && combo.SelectedIndex < d.Choices.Count ? d.Choices[combo.SelectedIndex].Value : "",
                    v => combo.SelectedIndex = Math.Max(0, d.Choices.ToList().FindIndex(c => c.Value == v)));
                break;
            case SettingKind.Int:
                var num = new NumericUpDown { Minimum = d.Min, Maximum = Math.Max(d.Min, d.Max), Width = 100 };
                num.ValueChanged += (_, _) => Edited(d);
                (editor, read, write) = (num, () => ((int)num.Value).ToString(CultureInfo.InvariantCulture),
                    v => num.Value = Math.Clamp(int.Parse(v, CultureInfo.InvariantCulture), (int)num.Minimum, (int)num.Maximum));
                break;
            case SettingKind.Colour:
                var swatch = new Button { Width = 90, Text = "", FlatStyle = FlatStyle.Flat };
                swatch.Click += (_, _) =>
                {
                    using var dlg = new ColorDialog { Color = swatch.BackColor, FullOpen = true };
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                    swatch.BackColor = Color.FromArgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
                    Edited(d);
                };
                (editor, read, write) = (swatch, () => $"#{swatch.BackColor.R:X2}{swatch.BackColor.G:X2}{swatch.BackColor.B:X2}",
                    v => swatch.BackColor = ColorTranslator.FromHtml(v));
                break;
            default: // a file or a folder: a path and Browse
                var path = new TextBox { Width = 220, ReadOnly = true };
                var browse = new Button { Text = "Browse…", AutoSize = true };
                bool folder = d.Kind == SettingKind.Folder;
                browse.Click += (_, _) =>
                {
                    if (folder)
                    {
                        using var dlg = new FolderBrowserDialog { SelectedPath = path.Text };
                        if (dlg.ShowDialog(FindForm()) == DialogResult.OK) path.Text = dlg.SelectedPath;
                    }
                    else
                    {
                        using var dlg = new OpenFileDialog { Filter = d.FileFilter.Length > 0 ? d.FileFilter + "|All files (*.*)|*.*" : "All files (*.*)|*.*", Title = Tr(d.Label) };
                        if (dlg.ShowDialog(FindForm()) == DialogResult.OK) path.Text = dlg.FileName;
                    }
                };
                var clear = new Button { Text = "Clear", AutoSize = true };
                clear.Click += (_, _) => path.Text = "";
                path.TextChanged += (_, _) => Edited(d);
                _tips.SetToolTip(browse, folder ? "Choose the folder." : "Choose the file.");
                _tips.SetToolTip(clear, "No file: the platform's default.");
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
            own.CheckedChanged += (_, _) => Edited(d, fromOwn: true);
            _tips.SetToolTip(own, "This game keeps its own value; untick for the platform's.");
            cell.Controls.Add(own);
        }
        string help = d.Help.Length > 0 ? Tr(d.Help) : "";
        if (d.Apply == SettingApply.NextLoad) help = (help + " " + SettingsModel.RestartsText).Trim();
        if (help.Length > 0)
        {
            cell.Controls.Add(new Label { Text = help, AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Theme.Dim, UseMnemonic = false });
            _tips.SetToolTip(label, help);
        }
        _tips.SetToolTip(editor is FlowLayoutPanel f ? f.Controls[0] : editor, help.Length > 0 ? help : Tr(d.Label) + ".");
        Put(label, cell);
        _rows.Add((d, read, write, own, editor));
    }

    /// <summary>A row of the table in cells of its own: <paramref name="first"/> and <paramref name="second"/> beside it, or
    /// <paramref name="first"/> across both columns.</summary>
    void Put(Control first, Control? second)
    {
        int row = _table.RowCount;
        _table.RowCount = row + 1;
        _table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _table.Controls.Add(first, 0, row);
        if (second != null) _table.Controls.Add(second, 1, row);
        else _table.SetColumnSpan(first, 2);
    }

    /// <summary>The values as the store holds them now (after Cancel, Reset this page or a change of scope).</summary>
    public void LoadValues()
    {
        string? game = Game;
        _loading = true;
        try
        {
            foreach (var r in _rows)
            {
                bool perGameRow = game != null && r.Def.PerGame;
                r.Write(_store().Get(_platform, r.Def.Key, perGameRow ? game : null));
                r.Editor.Enabled = game == null || r.Def.PerGame; // "This game" changes only what a game may have of its own
                if (r.Own != null)
                {
                    r.Own.Visible = perGameRow;
                    r.Own.Checked = perGameRow && _store().HasGameValue(_platform, r.Def.Key, game!);
                }
            }
        }
        finally { _loading = false; }
    }

    /// <summary>Reset this page: every setting to the platform's default (for every game; a game's own values go).</summary>
    public void ResetToDefaults()
    {
        foreach (var r in _rows)
        {
            string before = _store().Get(_platform, r.Def.Key, _game);
            _store().Set(_platform, r.Def.Key, PluginSettings.Normalize(r.Def, null));
            if (_game != null && r.Def.PerGame) _store().Set(_platform, r.Def.Key, null, _game);
            if (_store().Get(_platform, r.Def.Key, _game) != before) ValueChanged?.Invoke(r.Def);
        }
        LoadValues();
    }

    /// <summary>One row was edited: its value is kept, for the chosen scope.</summary>
    void Edited(SettingDef def, bool fromOwn = false)
    {
        if (_loading) return;
        var r = _rows.First(x => x.Def == def);
        string? game = Game;
        if (!fromOwn && game != null && def.PerGame && r.Own is { Checked: false } own)
        {
            // a value changed for this game alone: it becomes the game's own
            _loading = true;
            own.Checked = true;
            _loading = false;
        }
        string before = _store().Get(_platform, def.Key, _game);
        if (game != null && def.PerGame)
            _store().Set(_platform, def.Key, r.Own?.Checked == true ? r.Read() : null, game); // unticked: the platform's value
        else if (game == null)
            _store().Set(_platform, def.Key, r.Read());
        if (_store().Get(_platform, def.Key, _game) != before) ValueChanged?.Invoke(def);
    }
}
