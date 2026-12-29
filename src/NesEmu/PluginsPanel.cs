using System.Diagnostics;

namespace NesEmu;

/// <summary>
/// Settings &gt; Plugins (it was the Help &gt; Plugins window): every plugin DLL found at start-up (loaded, switched off, not allowed,
/// incompatible or failed, with the reason), its version, author, file and SHA-256, and the platforms it added; plus the built-in
/// platforms. A plugin can be switched on or off here; that takes effect at the next start (a loaded plugin's code cannot be taken
/// out of a running app), so Cancel in the Settings window puts the switch back through the settings it is kept in.
/// </summary>
sealed class PluginsPanel : UserControl
{
    readonly Settings _settings;
    readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    readonly TextBox _details = new() { Dock = DockStyle.Bottom, Height = 96, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    readonly Button _toggle = new() { Text = PluginsModel.SwitchOff, AutoSize = true, Enabled = false };

    /// <param name="tips">The window's one tooltip.</param>
    public PluginsPanel(Settings settings, ToolTip tips)
    {
        ArgumentNullException.ThrowIfNull(tips);
        _settings = settings;
        Size = new Size(660, 400);
        _list.Columns.Add("Name", 170);
        _list.Columns.Add("Version", 70);
        _list.Columns.Add("Author", 120);
        _list.Columns.Add("Platforms", 110);
        _list.Columns.Add("State", 260);
        Tips.Columns(_list, tips, "The plugin or platform.", "The plugin's version.", "Who made it.", "The platforms it adds.", "Loaded, switched off, or why it did not load.");
        var plugins = new ListViewGroup(PluginsModel.PluginsGroup);
        var builtIn = new ListViewGroup(PluginsModel.BuiltInGroup);
        _list.Groups.Add(plugins);
        _list.Groups.Add(builtIn);
        Fill(plugins, builtIn);
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _toggle.Click += (_, _) => Toggle();
        var folder = new Button { Text = PluginsModel.FolderButton, AutoSize = true };
        folder.Click += (_, _) => OpenFolder();
        tips.SetToolTip(_toggle, "Switch the chosen plugin on or off, from the next start of BeamRacer.");
        tips.SetToolTip(folder, "The folder BeamRacer loads plugins from.");
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
        buttons.Controls.AddRange([_toggle, folder]);
        Controls.Add(_list);
        Controls.Add(_details);
        Controls.Add(buttons);
        _details.Text = PluginsModel.Intro;
        VisibleChanged += (_, _) => { if (Visible && _list.SelectedItems.Count == 0 && _list.Items.Count > 0 && _list.Items[0].Tag is PluginRecord) _list.Items[0].Selected = true; };
    }

    void Fill(ListViewGroup plugins, ListViewGroup builtIn)
    {
        foreach (var rec in PluginLoader.Records)
        {
            var it = new ListViewItem(PluginsModel.Row(rec), plugins) { Tag = rec };
            if (PluginsModel.Failed(rec)) it.ForeColor = Color.Firebrick;
            _list.Items.Add(it);
        }
        if (PluginLoader.Records.Count == 0)
            _list.Items.Add(new ListViewItem([PluginsModel.NoneName, "", "", "", PluginsModel.NoneState], plugins));
        foreach (var row in PluginsModel.BuiltInRows())
            _list.Items.Add(new ListViewItem(row, builtIn));
    }

    /// <summary>After Cancel or Reset this page: the states as the settings hold them now.</summary>
    public void Reload()
    {
        foreach (ListViewItem it in _list.Items)
            if (it.Tag is PluginRecord rec) it.SubItems[4].Text = PluginsModel.Row(rec)[4];
        ShowSelected();
    }

    void ShowSelected()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not PluginRecord rec) { _toggle.Enabled = false; return; }
        _toggle.Enabled = PluginsModel.CanToggle(rec);
        _toggle.Text = PluginsModel.IsOn(rec, _settings) ? PluginsModel.SwitchOff : PluginsModel.SwitchOn;
        _details.Text = PluginsModel.Details(rec, "\r\n");
    }

    void Toggle()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not PluginRecord rec) return;
        bool turnOn = _toggle.Text == PluginsModel.SwitchOn;
        if (turnOn && MessageBox.Show(FindForm(), PluginsModel.TurnOnQuestion(rec),
                "Plugins", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _list.SelectedItems[0].SubItems[4].Text = PluginsModel.SetEnabled(rec, _settings, turnOn);
        _toggle.Text = turnOn ? PluginsModel.SwitchOff : PluginsModel.SwitchOn;
    }

    void OpenFolder()
    {
        string dir = PluginsModel.Folder;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(FindForm(), "Could not open " + dir + ": " + e.Message, "Plugins", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
