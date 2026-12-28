namespace NesEmu;

/// <summary>File > Battery Save submenu: import / export the current game's .sav and open the saves folder (the texts and actions
/// are the shared BatterySyncModel, as in the cross-platform app).</summary>
public static class BatteryMenu
{
    public static ToolStripMenuItem Build(Form owner, EmulatorHost host, Action<string> status)
    {
        var root = new ToolStripMenuItem(BatterySyncModel.MenuText);
        var export = new ToolStripMenuItem(BatterySyncModel.ExportText, null, (_, _) => Export(owner, host, status));
        var import = new ToolStripMenuItem(BatterySyncModel.ImportText, null, (_, _) => Import(owner, host, status));
        var open = new ToolStripMenuItem(BatterySyncModel.FolderText, null, (_, _) =>
        {
            if (BatterySyncModel.EnsureSaveFolder() is { } dir) ShellOpen.Folder(dir, create: true); else status("Cannot open the saves folder");
        });
        root.DropDownItems.AddRange(new ToolStripItem[] { export, import, new ToolStripSeparator(), open });
        root.DropDownOpening += (_, _) =>
        {
            bool battery = host.HasBattery;
            export.Enabled = import.Enabled = battery;
            string why = battery ? "" : BatterySyncModel.NoBatteryReason;
            export.Text = BatterySyncModel.ExportText + why;
            import.Text = BatterySyncModel.ImportText + why;
        };
        return root;
    }

    static void Export(Form owner, EmulatorHost host, Action<string> status)
    {
        if (!host.HasBattery) { status(BatterySyncModel.NoBattery); return; }
        using var dlg = new SaveFileDialog { Filter = $"Battery save (*{host.BatteryExtension})|*{host.BatteryExtension}|All files (*.*)|*.*", FileName = host.RomName + host.BatteryExtension, Title = BatterySyncModel.ExportTitle };
        if (dlg.ShowDialog(owner) != DialogResult.OK) return;
        var (text, error) = BatterySyncModel.Export(host, dlg.FileName);
        if (error) MessageBox.Show(owner, text, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); else status(text);
    }

    static void Import(Form owner, EmulatorHost host, Action<string> status)
    {
        if (!host.HasBattery) { status(BatterySyncModel.NoBattery); return; }
        using var dlg = new OpenFileDialog { Filter = "Battery save (*.sav;*.srm)|*.sav;*.srm|All files (*.*)|*.*", Title = BatterySyncModel.ImportTitle };
        if (dlg.ShowDialog(owner) != DialogResult.OK) return;
        var (data, refusal) = BatterySyncModel.ReadImport(host, dlg.FileName);
        if (data == null) { MessageBox.Show(owner, refusal, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (MessageBox.Show(owner, BatterySyncModel.ImportQuestion(host), "BeamRacer", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        var (result, failed) = BatterySyncModel.Import(host, data);
        // a plugin fault has stopped the game and the Error event has already shown it: no second box for it
        if (failed) { if (host.IsLoaded) MessageBox.Show(owner, result, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        else status(result);
    }
}
