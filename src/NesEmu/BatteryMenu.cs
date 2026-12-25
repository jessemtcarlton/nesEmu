
namespace NesEmu;

/// <summary>File > Battery Save submenu: import / export the current game's .sav and open the saves folder.</summary>
public static class BatteryMenu
{
    public static ToolStripMenuItem Build(Form owner, EmulatorHost host, Action<string> status)
    {
        var root = new ToolStripMenuItem("&Battery Save");
        var export = new ToolStripMenuItem("&Export…", null, (_, _) => Export(owner, host, status));
        var import = new ToolStripMenuItem("&Import…", null, (_, _) => Import(owner, host, status));
        var open = new ToolStripMenuItem("&Open saves folder", null, (_, _) => OpenFolder(status));
        root.DropDownItems.AddRange(new ToolStripItem[] { export, import, new ToolStripSeparator(), open });
        root.DropDownOpening += (_, _) =>
        {
            bool battery = host.HasBattery;
            export.Enabled = import.Enabled = battery;
            string why = battery ? "" : " - this game has no battery save";
            export.Text = "&Export…" + why;
            import.Text = "&Import…" + why;
        };
        return root;
    }

    static void Export(Form owner, EmulatorHost host, Action<string> status)
    {
        var data = host.GetBatteryBytes();
        if (data == null) { status("This game has no battery save"); return; }
        using var dlg = new SaveFileDialog { Filter = $"Battery save (*{host.BatteryExtension})|*{host.BatteryExtension}|All files (*.*)|*.*", FileName = host.RomName + host.BatteryExtension, Title = "Export battery save" };
        if (dlg.ShowDialog(owner) != DialogResult.OK) return;
        try { File.WriteAllBytes(dlg.FileName, data); status("Exported battery save to " + dlg.FileName); }
        catch (Exception ex) { MessageBox.Show(owner, "Export failed:\n\n" + ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    static void Import(Form owner, EmulatorHost host, Action<string> status)
    {
        if (!host.HasBattery) { status("This game has no battery save"); return; }
        using var dlg = new OpenFileDialog { Filter = "Battery save (*.sav;*.srm)|*.sav;*.srm|All files (*.*)|*.*", Title = "Import battery save" };
        if (dlg.ShowDialog(owner) != DialogResult.OK) return;
        try
        {
            var data = File.ReadAllBytes(dlg.FileName);
            if (host.NesActive && data.Length != host.BatterySize) // the other consoles check their own sizes (a clock block, a GBA save kind)
            {
                MessageBox.Show(owner, $"This file is {data.Length} bytes but the current game's battery RAM is {host.BatterySize} bytes.", "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(owner, "Overwrite the current save of \"" + host.RomName + "\" and reset the game?", "BeamRacer", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            host.ImportBattery(data);
            status("Imported battery save");
        }
        catch (Exception ex)
        {
            // a plugin fault has stopped the game and the Error event has already shown it: no second box for it
            if (host.IsLoaded) MessageBox.Show(owner, "Import failed:\n\n" + ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    static void OpenFolder(Action<string> status)
    {
        try
        {
            Directory.CreateDirectory(Settings.SaveDir);
            ShellOpen.Folder(Settings.SaveDir, create: true);
        }
        catch (Exception ex) { status("Cannot open folder: " + ex.Message); }
    }
}
