using System.Diagnostics;
using NesCore.Systems;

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
    readonly Button _toggle = new() { Text = "Switch &off", AutoSize = true, Enabled = false };

    public PluginsForm(Settings settings)
    {
        _settings = settings;
        Text = "Plugins";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(980, 460);
        MinimizeBox = false;
        ShowInTaskbar = false;
        _list.Columns.Add("Name", 210);
        _list.Columns.Add("Version", 80);
        _list.Columns.Add("Author", 170);
        _list.Columns.Add("Platforms", 130);
        _list.Columns.Add("State", 360);
        var plugins = new ListViewGroup("Plugins (from " + Path.Combine(AppContext.BaseDirectory, "plugins") + " and the app's folder)");
        var builtIn = new ListViewGroup("Built into BeamRacer");
        _list.Groups.Add(plugins);
        _list.Groups.Add(builtIn);
        foreach (var rec in PluginLoader.Records)
        {
            var it = new ListViewItem([rec.Name, rec.Version, rec.Author, string.Join(", ", rec.Platforms.Select(p => p.Name)), StateText(rec)], plugins) { Tag = rec };
            if (rec.State is PluginState.Failed or PluginState.Incompatible) it.ForeColor = Color.Firebrick;
            _list.Items.Add(it);
        }
        if (PluginLoader.Records.Count == 0)
            _list.Items.Add(new ListViewItem(["No plugins found", "", "", "", "Put a plugin's DLL in the plugins folder and start BeamRacer again"], plugins));
        foreach (var p in Platforms.BuiltIn)
            _list.Items.Add(new ListViewItem([p.Name, "", "", p.Id, "Built in"], builtIn));
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _toggle.Click += (_, _) => Toggle();
        var folder = new Button { Text = "Open plugins &folder", AutoSize = true };
        folder.Click += (_, _) => OpenFolder();
        var close = new Button { Text = "Close", DialogResult = DialogResult.OK, AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        buttons.Controls.AddRange([close, folder, _toggle]);
        Controls.Add(_list);
        Controls.Add(_details);
        Controls.Add(buttons);
        AcceptButton = close;
        CancelButton = close;
        _details.Text = "A plugin runs with BeamRacer's own rights. Only add plugins from people you trust. Changes here apply at the next start.";
        Shown += (_, _) => { if (_list.Items.Count > 0 && _list.Items[0].Tag is PluginRecord) _list.Items[0].Selected = true; }; // the first plugin's details
        Theme.Apply(this, keepFont: true);
    }

    static string StateText(PluginRecord rec) => rec.State switch
    {
        PluginState.Loaded => rec.Reason.Length == 0 ? "Loaded" : "Loaded (" + rec.Reason + ")",
        PluginState.Disabled => "Switched off",
        PluginState.NotApproved => "Not loaded: " + rec.Reason,
        _ => rec.Reason,
    };

    void ShowSelected()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not PluginRecord rec) { _toggle.Enabled = false; return; }
        _toggle.Enabled = rec.State is PluginState.Loaded or PluginState.Disabled or PluginState.NotApproved;
        bool on = rec.State == PluginState.Loaded || (rec.State != PluginState.Disabled && _settings.Plugins.Decision(rec.Path, rec.Sha256) == true);
        _toggle.Text = on && !_settings.Plugins.IsDisabled(rec.Path) ? "Switch &off" : "Switch &on";
        string desc = rec.Info?.Description is { Length: > 0 } d ? d + "\r\n" : "";
        string site = rec.Info?.Website is { Length: > 0 } w ? "Website: " + w + "\r\n" : "";
        string licence = rec.Info?.License is { Length: > 0 } l ? "Licence: " + l + "\r\n" : "";
        _details.Text = desc + site + licence + $"State: {StateText(rec)}\r\nFile: {rec.Path}\r\nSHA-256: {rec.Sha256}\r\n"
            + $"Built against SDK {rec.SdkVersion?.ToString(2) ?? "?"} (this BeamRacer: {BeamRacer.Sdk.SdkVersion.Text})";
    }

    void Toggle()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not PluginRecord rec) return;
        bool turnOn = _toggle.Text.Contains("on", StringComparison.Ordinal) && !_toggle.Text.Contains("off", StringComparison.Ordinal);
        if (turnOn && MessageBox.Show(this, $"Load {rec.Name} {rec.Version} at the next start?\n\nA plugin runs with BeamRacer's own rights.\nSHA-256: {rec.Sha256}",
                "Plugins", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _settings.Plugins.SetEnabled(rec, turnOn);
        _settings.Save();
        _toggle.Text = turnOn ? "Switch &off" : "Switch &on";
        _list.SelectedItems[0].SubItems[4].Text = turnOn ? "Switched on: loads at the next start" : "Switched off from the next start";
    }

    static void OpenFolder()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "plugins");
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
