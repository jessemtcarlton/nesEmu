using MsxCore;

namespace NesEmu;

// Emulation > MSX: the machine (MSX / MSX2), region (keyboard layout), video standard, BIOS and the user's original ROMs, the FM
// unit and the MSX2 mouse.
public sealed partial class MainForm
{
    ToolStripMenuItem BuildMsxMenu()
    {
        ApplyMsxSettings();
        var menu = new ToolStripMenuItem("MS&X / MSX2");
        var checks = new List<(Func<bool> Is, ToolStripMenuItem Item)>();
        ToolStripMenuItem Sub(string text, string tip)
        {
            var m = new ToolStripMenuItem(text) { ToolTipText = tip };
            menu.DropDownItems.Add(m);
            return m;
        }
        void Choice(ToolStripMenuItem parent, string text, Func<bool> isSet, Action set)
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => { set(); MsxSettingChanged(); });
            checks.Add((isSet, it));
            parent.DropDownItems.Add(it);
        }

        var machine = Sub("&Machine", "Auto: MSX2 for MSX2 folders and .mx2 games, else MSX. Changing it power-cycles the game.");
        foreach (var (key, text) in new[] { ("auto", "&Auto (by the file)"), ("msx1", "&MSX"), ("msx2", "MSX&2") })
            Choice(machine, text, () => _settings.MsxMachine == key, () => _settings.MsxMachine = key);

        var region = Sub("&Region", "Keyboard layout: Japanese (JIS) or international. Auto goes by the file name.");
        foreach (var (key, text) in new[] { ("auto", "&Auto (by the file name)"), ("japan", "&Japan"), ("europe", "&Europe"), ("usa", "&USA") })
            Choice(region, text, () => _settings.MsxRegion == key, () => _settings.MsxRegion = key);

        var video = Sub("&Video", "Auto: 50 Hz for European machines, 60 Hz for others. Changing it power-cycles the game.");
        foreach (var (key, text) in new[] { ("auto", "&Auto (by the region)"), ("60", "&60 Hz"), ("50", "&50 Hz") })
            Choice(video, text, () => _settings.MsxVideo == key, () => _settings.MsxVideo = key);

        var fw = Sub("&BIOS", "BeamRacer's own BIOS (no BASIC), or your original MSX ROMs. Changing it power-cycles.");
        foreach (var (key, text) in new[] { ("auto", "&Automatic (the originals if set, else built-in)"), ("builtin", "&Built-in (BeamRacer's own)"), ("original", "&Original ROMs only"),
                                            ("library", "From &library (the ROMs found in the library folders)") })
            Choice(fw, text, () => _settings.MsxFirmware == key, () => _settings.MsxFirmware = key);
        var fromLibrary = (ToolStripMenuItem)fw.DropDownItems[^1];
        fw.DropDownOpening += (_, _) => MarkLibraryChoice(fromLibrary, "msx"); // MainForm.Firmware.cs
        fw.DropDownItems.Add(new ToolStripSeparator());
        fw.DropDownItems.Add(new ToolStripMenuItem("Set &main ROM (32 KB)…", null, (_, _) => PickMsxRom(0)));
        fw.DropDownItems.Add(new ToolStripMenuItem("Set MSX2 &SUB-ROM (16 KB)…", null, (_, _) => PickMsxRom(1)));
        fw.DropDownItems.Add(new ToolStripMenuItem("Set &disk ROM (16 KB)…", null, (_, _) => PickMsxRom(2)));
        fw.DropDownItems.Add(new ToolStripMenuItem("&Forget the original ROMs", null, (_, _) =>
        {
            _settings.MsxMainRom = _settings.MsxSubRom = _settings.MsxDiskRom = "";
            MsxSettingChanged();
        }));

        var fm = new ToolStripMenuItem("&FM unit (MSX-MUSIC)", null, (_, _) => { _settings.MsxFm = !_settings.MsxFm; MsxSettingChanged(); })
        {
            ToolTipText = "YM2413 FM cartridge: many later games play their music on it. Changing it power-cycles.",
        };
        var mouse = new ToolStripMenuItem("M&ouse in port 1 (MSX2)", null, (_, _) => { _settings.MsxMouse = !_settings.MsxMouse; MsxSettingChanged(); })
        {
            ToolTipText = "A mouse in joystick port 1, driven by the host mouse while the keyboard is captured.",
        };
        menu.DropDownItems.Add(fm);
        menu.DropDownItems.Add(mouse);
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (isSet, it) in checks) it.Checked = isSet();
            fm.Checked = _settings.MsxFm;
            mouse.Checked = _settings.MsxMouse;
        };
        AddEnhancementItems(menu, NesCore.Systems.EnhancementFamily.Msx); // MainForm.Enhancements.cs
        return menu;
    }

    void ApplyMsxSettings()
    {
        Host.MsxModelSetting = _settings.MsxMachine switch { "msx1" => MsxModel.Msx1, "msx2" => MsxModel.Msx2, _ => null };
        Host.MsxRegionSetting = _settings.MsxRegion switch { "japan" => MsxRegion.Japan, "europe" => MsxRegion.Europe, "usa" => MsxRegion.Usa, _ => null };
        Host.MsxPalSetting = _settings.MsxVideo switch { "50" => true, "60" => false, _ => null };
        Host.MsxFirmwareSetting = _settings.MsxFirmware switch { "builtin" => MsxFirmwareChoice.BuiltIn, "original" or "library" => MsxFirmwareChoice.Original, _ => MsxFirmwareChoice.Auto };
        Host.MsxFmSetting = _settings.MsxFm;
        Host.MsxMouseSetting = _settings.MsxMouse;
        // "library": only the ROMs the library scan found; Auto: yours, else the library's (NesCore.Firmware)
        Host.MsxRomsFor = () => _settings.MsxFirmware switch
        {
            "library" => MsxContent.LibraryRoms(),
            "original" => MsxContent.ReadRoms(_settings.MsxMainRom, _settings.MsxSubRom, _settings.MsxDiskRom),
            _ => MsxContent.ReadRoms(_settings.MsxMainRom, _settings.MsxSubRom, _settings.MsxDiskRom) ?? MsxContent.LibraryRoms(),
        };
    }

    void MsxSettingChanged()
    {
        ApplyMsxSettings();
        _settings.Save();
        if (Host.MsxActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    void PickMsxRom(int which)
    {
        (string title, int size) = which switch { 0 => ("MSX main ROM (32 KB: BIOS and BASIC)", 0x8000), 1 => ("MSX2 SUB-ROM (16 KB)", 0x4000), _ => ("MSX disk ROM (16 KB)", 0x4000) };
        using var dlg = new OpenFileDialog { Title = title, Filter = "ROMs (*.rom;*.bin;*.zip)|*.rom;*.bin;*.zip|All files|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var f = new FileInfo(dlg.FileName);
        bool ok = which == 0 ? MsxContent.ReadRoms(dlg.FileName, null, null) != null
            : f.Length == size || f.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);
        if (!ok)
        {
            MessageBox.Show(this, $"That is not a {title}.", "MSX ROMs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        switch (which)
        {
            case 0: _settings.MsxMainRom = dlg.FileName; break;
            case 1: _settings.MsxSubRom = dlg.FileName; break;
            default: _settings.MsxDiskRom = dlg.FileName; break;
        }
        MsxSettingChanged();
    }
}
