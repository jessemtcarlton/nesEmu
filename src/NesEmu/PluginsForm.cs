using System.Diagnostics;

namespace NesEmu;

/// <summary>
/// Help &gt; Plugins: every plugin DLL found at start-up (loaded, switched off, not allowed, incompatible or failed, with the reason),
/// its version, author, file and SHA-256, and the platforms it added; plus the built-in platforms. A plugin can be switched on or
/// off here; that takes effect at the next start (a loaded plugin's code cannot be taken out of a running app).
/// </summary>
sealed class PluginsForm : Form
{
    readonly Settings _settings;
    readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    readonly TextBox _details = new() { Dock = DockStyle.Bottom, Height = 120, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    readonly Button _toggle = new() { Text = PluginsModel.SwitchOff, AutoSize = true, Enabled = false };

    public PluginsForm(Settings settings)
    {
        _settings = settings;
        Text = PluginsModel.Title;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(980, 460);
        MinimizeBox = false;
        ShowInTaskbar = false;
        _list.Columns.Add("Name", 210);
        _list.Columns.Add("Version", 80);
        _list.Columns.Add("Author", 170);
        _list.Columns.Add("Platforms", 130);
        _list.Columns.Add("State", 360);
        var plugins = new ListViewGroup(PluginsModel.PluginsGroup);
        var builtIn = new ListViewGroup(PluginsModel.BuiltInGroup);
        _list.Groups.Add(plugins);
        _list.Groups.Add(builtIn);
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
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _toggle.Click += (_, _) => Toggle();
        var folder = new Button { Text = PluginsModel.FolderButton, AutoSize = true };
        folder.Click += (_, _) => OpenFolder();
        var close = new Button { Text = "Close", DialogResult = DialogResult.OK, AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        buttons.Controls.AddRange([close, folder, _toggle]);
        Controls.Add(_list);
        Controls.Add(_details);
        Controls.Add(buttons);
        AcceptButton = close;
        CancelButton = close;
        _details.Text = PluginsModel.Intro;
        Shown += (_, _) => { if (_list.Items.Count > 0 && _list.Items[0].Tag is PluginRecord) _list.Items[0].Selected = true; }; // the first plugin's details
        Theme.Apply(this, keepFont: true);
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
        if (turnOn && MessageBox.Show(this, PluginsModel.TurnOnQuestion(rec),
                "Plugins", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _list.SelectedItems[0].SubItems[4].Text = PluginsModel.SetEnabled(rec, _settings, turnOn);
        _toggle.Text = turnOn ? PluginsModel.SwitchOff : PluginsModel.SwitchOn;
    }

    static void OpenFolder()
    {
        string dir = PluginsModel.Folder;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show("Could not open " + dir + ": " + e.Message, "Plugins", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
