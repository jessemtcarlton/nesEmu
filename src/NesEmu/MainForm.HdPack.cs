namespace NesEmu;

/// <summary>View > HD pack items: use packs on/off, choose a pack folder / zip for the running game, open the HdPacks folder.</summary>
public sealed partial class MainForm
{
    ToolStripMenuItem BuildHdPackMenu()
    {
        Host.HdPackChoice = name => _settings.HdPackPaths.TryGetValue(name, out var p) && (Directory.Exists(p) || File.Exists(p)) ? p : null;
        Host.SetHdPacks(_settings.UseHdPacks);
        var menu = new ToolStripMenuItem("&HD pack");
        var use = new ToolStripMenuItem("&Use HD pack") { CheckOnClick = true, Checked = _settings.UseHdPacks,
            ToolTipText = "Mesen-format HD packs: HdPacks\\<ROM file name>\\hires.txt (or HdPacks\\<ROM file name>.zip) next to BeamRacer.exe, in the settings folder or next to the ROM" };
        use.Click += (_, _) =>
        {
            _settings.UseHdPacks = use.Checked;
            _settings.Save();
            Host.SetHdPacks(use.Checked);
            _statusLabel.Text = Host.HdPackStatus ?? "";
            _display.Invalidate();
        };
        var load = new ToolStripMenuItem("&Load HD pack for this game...", null, (_, _) => ChooseHdPack());
        var forget = new ToolStripMenuItem("&Forget chosen pack (use the HdPacks folder)", null, (_, _) =>
        {
            if (Host.RomPath == null) return;
            _settings.HdPackPaths.Remove(Host.RomName);
            _settings.Save();
            Host.SetHdPacks(_settings.UseHdPacks);
            _statusLabel.Text = Host.HdPackStatus ?? "";
        });
        var info = new ToolStripMenuItem("") { Enabled = false };
        var folder = new ToolStripMenuItem("Open HdPacks &folder", null, (_, _) =>
        {
            try
            {
                var dir = Path.Combine(Settings.DataDir, "HdPacks");
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start("explorer.exe", dir);
            }
            catch { }
        });
        menu.DropDownItems.AddRange([use, load, forget, new ToolStripSeparator(), info, folder]);
        menu.DropDownOpening += (_, _) =>
        {
            use.Checked = _settings.UseHdPacks;
            load.Enabled = Host.IsLoaded;
            forget.Enabled = Host.RomPath != null && _settings.HdPackPaths.ContainsKey(Host.RomName);
            var hd = Host.HdPack;
            info.Text = hd == null ? "No HD pack active" : $"Active: {Path.GetFileName(hd.Pack.Location.TrimEnd('\\', '/'))} ({hd.Scale}x, last frame {hd.LastRenderMs:0.0} ms)";
        };
        return menu;
    }

    void ChooseHdPack()
    {
        if (Host.RomPath == null) return;
        using var dlg = new OpenFileDialog
        {
            Title = "Choose an HD pack (its hires.txt, or a .zip)",
            Filter = "HD pack (hires.txt;*.zip)|hires.txt;*.zip|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : Path.GetDirectoryName(dlg.FileName)!;
        _settings.HdPackPaths[Host.RomName] = path;
        _settings.UseHdPacks = true;
        _settings.Save();
        Host.SetHdPacks(true);
        _statusLabel.Text = (Host.HdPackStatus ?? "") + (Host.HdPack?.Pack.Patches.Count > 0 ? " (reload the ROM to apply the pack's patch)" : "");
        _display.Invalidate();
    }
}
