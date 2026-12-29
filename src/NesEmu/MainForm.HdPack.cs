namespace NesEmu;

/// <summary>View > HD pack items: use packs on/off, choose a pack folder / zip for the running game, open the HdPacks folder
/// (the actions and texts are the shared HdPackModel, as in the cross-platform app).</summary>
public sealed partial class MainForm
{
    ToolStripMenuItem BuildHdPackMenu()
    {
        HdPackModel.Init(Host, _settings);
        var menu = new ToolStripMenuItem(HdPackModel.MenuText);
        var use = new ToolStripMenuItem(HdPackModel.UseText) { CheckOnClick = true, Checked = _settings.UseHdPacks, ToolTipText = HdPackModel.UseTip };
        use.Click += (_, _) =>
        {
            _statusLabel.Text = HdPackModel.SetUse(Host, _settings, use.Checked);
            _display.Invalidate();
        };
        var load = new ToolStripMenuItem(HdPackModel.LoadText, null, (_, _) => ChooseHdPack()) { ToolTipText = HdPackModel.LoadTip };
        var forget = new ToolStripMenuItem(HdPackModel.ForgetText, null, (_, _) => _statusLabel.Text = HdPackModel.Forget(Host, _settings));
        var info = new ToolStripMenuItem("") { Enabled = false };
        var folder = new ToolStripMenuItem(HdPackModel.FolderText, null, (_, _) => { if (HdPackModel.EnsureFolder() is { } dir) ShellOpen.Folder(dir); });
        var record = new ToolStripMenuItem(HdPackModel.RecordText, null, (_, _) => _statusLabel.Text = HdPackModel.ToggleRecord(Host, _settings)) { ToolTipText = HdPackModel.RecordTip };
        var scale = new ToolStripMenuItem(HdPackModel.ScaleText) { ToolTipText = HdPackModel.ScaleTip };
        foreach (int k in HdPackModel.RecordScales)
        {
            var item = new ToolStripMenuItem($"{k}x", null, (_, _) => _statusLabel.Text = HdPackModel.SetRecordScale(_settings, k));
            scale.DropDownItems.Add(item);
        }
        scale.DropDownOpening += (_, _) =>
        {
            for (int i = 0; i < scale.DropDownItems.Count; i++)
                ((ToolStripMenuItem)scale.DropDownItems[i]).Checked = HdPackModel.RecordScales[i] == _settings.HdRecordScale;
        };
        menu.DropDownItems.AddRange([use, load, forget, new ToolStripSeparator(), info, folder, new ToolStripSeparator(), record, scale]);
        menu.DropDownOpening += (_, _) =>
        {
            use.Checked = _settings.UseHdPacks;
            load.Enabled = Host.IsLoaded;
            forget.Enabled = HdPackModel.HasChoice(Host, _settings);
            info.Text = HdPackModel.Info(Host);
            record.Text = HdPackModel.RecordLabel(Host);
            record.Enabled = Host.HdRecordSupported;
            scale.Enabled = !Host.RecordingHdPack;
        };
        return menu;
    }

    void ChooseHdPack()
    {
        if (Host.RomPath == null) return;
        using var dlg = new OpenFileDialog
        {
            Title = HdPackModel.PickTitle,
            Filter = "HD pack (hires.txt;*.zip)|hires.txt;*.zip|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _statusLabel.Text = HdPackModel.Choose(Host, _settings, dlg.FileName);
        _display.Invalidate();
    }
}
