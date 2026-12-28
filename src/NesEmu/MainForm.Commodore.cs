using CommodoreCore;

namespace NesEmu;

// The descriptions of the Commodore settings: each ends with the same sentence, and the selftest checks the length.
static class CommodoreTips
{
    internal const string Video = "Auto: PAL (50 Hz) in Europe, NTSC (60 Hz) elsewhere. Changing it restarts a running game.";
    internal const string Firmware = "BeamRacer's own KERNAL and BASIC, or your originals. Changing it restarts a running game.";
    internal const string Sid = "C64 sound chip: the original 6581 or the later 8580. Changing it restarts a running game.";
    internal const string Memory = "VIC-20 RAM expansion. Auto: what the program needs. Changing it restarts a running game.";
    internal const string Border = "How much of the border around the picture shows. Changing it restarts a running game.";
}

// Emulation > Commodore: the VIC-20's and the C64's settings (video standard, firmware and the user's original ROMs, the C64's
// SID and joystick port, the VIC-20's memory expansion, the border).
public sealed partial class MainForm
{
    ToolStripMenuItem BuildCommodoreMenu()
    {
        ApplyCommodoreSettings();
        var menu = new ToolStripMenuItem("&Commodore (VIC-20 / C64)");
        var checks = new List<(Func<bool> Is, ToolStripMenuItem Item)>();
        ToolStripMenuItem Sub(string text, string tip)
        {
            var m = new ToolStripMenuItem(text) { ToolTipText = tip };
            menu.DropDownItems.Add(m);
            return m;
        }
        void Choice(ToolStripMenuItem parent, string text, Func<bool> isSet, Action set, bool reload = true)
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => { set(); CommodoreSettingChanged(reload); });
            checks.Add((isSet, it));
            parent.DropDownItems.Add(it);
        }

        var video = Sub("&Video standard", CommodoreTips.Video);
        foreach (var (key, text) in new[] { ("auto", "&Auto (by the file name)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)") })
            Choice(video, text, () => _settings.CbmVideo == key, () => _settings.CbmVideo = key);

        var fw = Sub("&Firmware", CommodoreTips.Firmware);
        foreach (var (key, text) in new[] { ("auto", "&Automatic (the originals if set, else built-in)"), ("builtin", "&Built-in (BeamRacer's own)"), ("original", "&Original ROMs only") })
            Choice(fw, text, () => _settings.CbmFirmware == key, () => _settings.CbmFirmware = key);
        fw.DropDownItems.Add(new ToolStripSeparator());
        fw.DropDownItems.Add(new ToolStripMenuItem("Set &VIC-20 ROMs (zip or folder)…", null, (_, _) => PickCbmRoms(CbmKind.Vic20)));
        fw.DropDownItems.Add(new ToolStripMenuItem("Set &C64 ROMs (zip or folder)…", null, (_, _) => PickCbmRoms(CbmKind.C64)));
        fw.DropDownItems.Add(new ToolStripMenuItem("Set &1541 drive ROM (zip or file)…", null, (_, _) => PickDriveRom()));
        fw.DropDownItems.Add(new ToolStripMenuItem("&Forget the original ROMs", null, (_, _) =>
        {
            _settings.CbmVic20Roms = _settings.CbmC64Roms = _settings.Cbm1541Rom = "";
            CommodoreSettingChanged(true);
        }));

        var sid = Sub("C64 &SID", CommodoreTips.Sid);
        Choice(sid, "&6581 (original)", () => _settings.C64Sid != "8580", () => _settings.C64Sid = "6581");
        Choice(sid, "&8580 (later C64s)", () => _settings.C64Sid == "8580", () => _settings.C64Sid = "8580");

        var mem = Sub("VIC-20 &memory", CommodoreTips.Memory);
        foreach (var (key, text) in new[] { ("auto", "&Auto"), ("none", "&None (5 KB)"), ("3k", "&3 KB"), ("8k", "&8 KB"), ("16k", "&16 KB"), ("24k", "&24 KB"), ("32k", "3&2 KB (with BLK5)") })
            Choice(mem, text, () => _settings.Vic20Memory == key, () => _settings.Vic20Memory = key);

        var border = Sub("&Border", CommodoreTips.Border);
        foreach (var (key, text) in new[] { (0, "&Normal (as a TV showed it)"), (1, "&Full"), (2, "N&one (the picture only)") })
            Choice(border, text, () => _settings.CbmBorder == key, () => _settings.CbmBorder = key);

        var swap = new ToolStripMenuItem("&Joystick in port 1 (C64)", null, (_, _) => { _settings.C64SwapJoysticks = !_settings.C64SwapJoysticks; CommodoreSettingChanged(false); })
        {
            ToolTipText = "Most C64 games read the joystick in port 2. A few read port 1: turn this on for them.",
        };
        menu.DropDownItems.Add(swap);
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (isSet, it) in checks) it.Checked = isSet();
            swap.Checked = _settings.C64SwapJoysticks;
        };
        return menu;
    }

    void ApplyCommodoreSettings()
    {
        Host.CbmPalSetting = _settings.CbmVideo switch { "pal" => true, "ntsc" => false, _ => null };
        Host.CbmFirmwareSetting = _settings.CbmFirmware switch { "builtin" => CbmFirmwareChoice.BuiltIn, "original" => CbmFirmwareChoice.Original, _ => CbmFirmwareChoice.Auto };
        Host.C64SidSetting = _settings.C64Sid == "8580" ? SidModel.Mos8580 : SidModel.Mos6581;
        Host.Vic20MemorySetting = _settings.Vic20Memory switch
        {
            "none" => Vic20Memory.None, "3k" => Vic20Memory.Ram3K, "8k" => Vic20Memory.Ram8K, "16k" => Vic20Memory.Ram16K,
            "24k" => Vic20Memory.Ram24K, "32k" => Vic20Memory.Ram32K, _ => null,
        };
        Host.CbmBorderSetting = _settings.CbmBorder;
        Host.C64SwapJoysticksSetting = _settings.C64SwapJoysticks;
        Host.CbmRomsFor = kind => CbmRomFiles.Read(kind == CbmKind.Vic20 ? _settings.CbmVic20Roms : _settings.CbmC64Roms, kind, _settings.Cbm1541Rom);
    }

    void CommodoreSettingChanged(bool reload)
    {
        ApplyCommodoreSettings();
        _settings.Save();
        if (!Host.CbmActive) return;
        if (!reload) { lock (Host.EmuLock) if (Host.Cbm is C64 c) c.SwapJoysticks = _settings.C64SwapJoysticks; return; }
        if (Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    void PickCbmRoms(CbmKind kind)
    {
        using var dlg = new OpenFileDialog
        {
            Title = kind == CbmKind.Vic20 ? "VIC-20 KERNAL, BASIC and character ROMs (a zip, or one of the files)" : "C64 KERNAL, BASIC and character ROMs (a zip, or one of the files)",
            Filter = "ROM sets (*.zip;*.bin;*.rom;*.u*)|*.zip;*.bin;*.rom;*.u*|All files|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string src = Path.GetExtension(dlg.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : Path.GetDirectoryName(dlg.FileName) ?? dlg.FileName;
        if (CbmRomFiles.Read(src, kind, null) == null)
        {
            MessageBox.Show(this, "No KERNAL (8 KB), BASIC (8 KB) and character ROM (4 KB) were found there.", "Commodore ROMs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (kind == CbmKind.Vic20) _settings.CbmVic20Roms = src; else _settings.CbmC64Roms = src;
        CommodoreSettingChanged(true);
    }

    void PickDriveRom()
    {
        using var dlg = new OpenFileDialog { Title = "1541 drive ROM (16 KB, or a zip with its two 8 KB halves)", Filter = "ROMs (*.zip;*.bin;*.rom;*.u*)|*.zip;*.bin;*.rom;*.u*|All files|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (CbmRomFiles.ReadDrive(dlg.FileName) == null)
        {
            MessageBox.Show(this, "That is not a 1541 drive ROM (16 KB, or two 8 KB halves in a zip).", "Commodore ROMs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _settings.Cbm1541Rom = dlg.FileName;
        CommodoreSettingChanged(true);
    }
}
