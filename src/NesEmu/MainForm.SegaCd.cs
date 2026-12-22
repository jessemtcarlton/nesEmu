using MdCore;

namespace NesEmu;

/// <summary>Emulation &gt; Sega CD: the BIOS (BeamRacer's own or the user's file for each region) and the RAM cartridge. The
/// region and the pads are the Mega Drive's settings.</summary>
public sealed partial class MainForm
{
    static readonly (string Region, int Index)[] McdRegions = [("USA (Sega CD)", 1), ("Europe (Mega-CD)", 2), ("Japan (Mega-CD)", 0)];
    static readonly int[] McdCartSizes = [0, 8, 32, 128, 512];

    ToolStripMenuItem BuildSegaCdMenu()
    {
        var menu = new ToolStripMenuItem("Sega &CD");
        var bios = new ToolStripMenuItem("&BIOS");
        var choices = new List<(McdBiosMode Mode, ToolStripMenuItem Item)>();
        foreach (var (text, mode) in new[] {
            ("&Automatic (the original for the disc's region if found, else built-in)", McdBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", McdBiosMode.BuiltIn),
            ("&Original files only", McdBiosMode.Original),
            ("From &library (the disc's region first)", McdBiosMode.Library) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) => SetMcdBios(m));
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (region, index) in McdRegions)
        {
            int r = index;
            bios.DropDownItems.Add(new ToolStripMenuItem($"Set the {region} BIOS...", null, (_, _) => LocateMcdBios(false, null, r)));
        }
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) { it.Checked = m == McdBiosFile.Mode; if (m == McdBiosMode.Library) MarkLibraryChoice(it, "segacd"); } };
        menu.DropDownItems.Add(bios);

        var cart = new ToolStripMenuItem("&RAM cartridge");
        var sizes = new List<(int Kb, ToolStripMenuItem Item)>();
        foreach (int kb in McdCartSizes)
        {
            int k = kb;
            var it = new ToolStripMenuItem(k == 0 ? "&None" : $"{k} KB", null, (_, _) => SetMcdCartRam(k));
            sizes.Add((k, it));
            cart.DropDownItems.Add(it);
        }
        cart.DropDownOpening += (_, _) => { foreach (var (k, it) in sizes) it.Checked = k == _settings.McdCartRam; };
        menu.DropDownItems.Add(cart);
        return menu;
    }

    /// <summary>Chooses the Sega CD BIOS; a running disc restarts with it.</summary>
    void SetMcdBios(McdBiosMode mode)
    {
        McdBiosFile.Mode = mode;
        _settings.McdBios = (int)mode;
        _settings.Save();
        if (Host.RunningSystem == NesCore.Systems.ConsoleSystem.SegaCd && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Sets the RAM cartridge (its contents are saved with the disc's backup RAM); a running disc restarts with it.</summary>
    void SetMcdCartRam(int kb)
    {
        _settings.McdCartRam = kb;
        _settings.Save();
        Host.McdCartRamSetting = kb;
        if (Host.RunningSystem == NesCore.Systems.ConsoleSystem.SegaCd && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Asks for a Sega CD BIOS file (128 KB) and keeps a copy in the settings folder under the region's usual name.
    /// <paramref name="required"/>: asked because "Original files only" found none (<paramref name="why"/> says so first; the
    /// user then picks the region). True when one was installed.</summary>
    bool LocateMcdBios(bool required, string? why, int region = -1)
    {
        if (required && MessageBox.Show(this,
                (why ?? "No Sega CD BIOS was found.") + "\n\nThe Sega CD BIOS is set to \"Original files only\". Place the file (bios_CD_U.bin, bios_CD_E.bin or " +
                "bios_CD_J.bin) next to BeamRacer.exe, next to the disc, or select it now. It will be copied to:\n" + EmulatorHost.DataDir +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Sega CD > BIOS > Built-in.\n\nSelect a USA BIOS file now?",
                "BeamRacer - Sega CD BIOS required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        if (region < 0) region = 1;
        using var dlg = new OpenFileDialog { Title = "Locate the Sega CD / Mega-CD BIOS (128 KB)", Filter = "Sega CD BIOS (*.bin;*.rom)|*.bin;*.rom|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            var data = File.ReadAllBytes(dlg.FileName);
            _ = McdBios.FromFile(data); // checks the size
            Directory.CreateDirectory(EmulatorHost.DataDir);
            string dest = Path.Combine(EmulatorHost.DataDir, McdBios.FileNames[region][0]);
            File.WriteAllBytes(dest, data);
            _statusLabel.Text = "Sega CD BIOS set: " + dest;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
}
