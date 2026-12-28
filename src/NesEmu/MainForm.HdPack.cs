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
        menu.DropDownItems.AddRange([use, load, forget, new ToolStripSeparator(), info, folder]);
        menu.DropDownOpening += (_, _) =>
        {
            use.Checked = _settings.UseHdPacks;
            load.Enabled = Host.IsLoaded;
            forget.Enabled = HdPackModel.HasChoice(Host, _settings);
            info.Text = HdPackModel.Info(Host);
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
