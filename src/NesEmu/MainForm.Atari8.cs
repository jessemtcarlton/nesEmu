using AtariCore;

namespace NesEmu;

// Emulation > Atari computers: the 400/800/XL/XE's model, video standard, OS choice and the user's original ROMs.
public sealed partial class MainForm
{
    ToolStripMenuItem BuildAtari8Menu()
    {
        ApplyAtari8Settings();
        var menu = new ToolStripMenuItem("A&tari computers (400 / 800 / XL / XE)");
        var checks = new List<(Func<bool> Is, ToolStripMenuItem Item)>();
        ToolStripMenuItem Sub(string text, string tip)
        {
            var m = new ToolStripMenuItem(text) { ToolTipText = tip };
            menu.DropDownItems.Add(m);
            return m;
        }
        void Choice(ToolStripMenuItem parent, string text, Func<bool> isSet, Action set)
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => { set(); Atari8SettingChanged(); });
            checks.Add((isSet, it));
            parent.DropDownItems.Add(it);
        }

        var model = Sub("&Model", "The computer: the 800 (48 KB), the 800XL (64 KB) or the 130XE (128 KB, banked).\nChanging it power-cycles a running game.");
        foreach (var (key, text) in new[] { ("800", "&400 / 800"), ("xl", "&800XL"), ("xe", "&130XE") })
            Choice(model, text, () => _settings.A8Model == key, () => _settings.A8Model = key);

        var video = Sub("&Video standard", "Auto = PAL (50 Hz) for European releases, NTSC (60 Hz) for the others.\nChanging it power-cycles a running game.");
        foreach (var (key, text) in new[] { ("auto", "&Auto (by the file name)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)") })
            Choice(video, text, () => _settings.A8Video == key, () => _settings.A8Video = key);

        var fw = Sub("&Operating system", "BeamRacer's own OS (boots disks, tapes, programs and cartridges; no BASIC) or Atari's original OS and BASIC\n"
            + "from your own files. Programs that call undocumented OS routines need the original. Changing it power-cycles a running game.");
        foreach (var (key, text) in new[] { ("auto", "&Automatic (your originals if set, else the library's, else built-in)"), ("builtin", "&Built-in (BeamRacer's own)"),
            ("library", "From the &library (the ROMs the library scan found)") })
            Choice(fw, text, () => _settings.A8Firmware == key, () => _settings.A8Firmware = key);
        fw.DropDownItems.Add(new ToolStripSeparator());
        fw.DropDownItems.Add(new ToolStripMenuItem("Set the original &ROMs (zip, folder or file)...", null, (_, _) => PickAtari8Roms()));
        fw.DropDownItems.Add(new ToolStripMenuItem("&Forget the original ROMs", null, (_, _) => { _settings.A8Roms = ""; Atari8SettingChanged(); }));
        AddEnhancementItems(menu, NesCore.Systems.EnhancementFamily.Atari8); // MainForm.Enhancements.cs
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (isSet, it) in checks) it.Checked = isSet();
        };
        return menu;
    }

    void ApplyAtari8Settings()
    {
        Host.A8ModelSetting = _settings.A8Model switch { "800" => Atari8Model.Atari800, "xe" => Atari8Model.Xe, _ => Atari8Model.Xl };
        Host.A8PalSetting = _settings.A8Video switch { "pal" => true, "ntsc" => false, _ => null };
        Host.A8PreferOriginal = _settings.A8Firmware != "builtin";
        string fw = _settings.A8Firmware;
        Host.A8Roms = () => fw == "library" ? Atari8RomFiles.LibraryRoms() : Atari8RomFiles.Read(_settings.A8Roms) ?? Atari8RomFiles.LibraryRoms();
    }

    void Atari8SettingChanged()
    {
        ApplyAtari8Settings();
        _settings.Save();
        if (Host.A8Active && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    void PickAtari8Roms()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Atari OS (10 KB for the 400/800, 16 KB for the XL/XE) and BASIC (8 KB) ROMs: a zip, or one of the files",
            Filter = "ROMs (*.zip;*.rom;*.bin)|*.zip;*.rom;*.bin|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string src = dlg.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : Path.GetDirectoryName(dlg.FileName) ?? dlg.FileName;
        if (Atari8RomFiles.Read(src) == null)
        {
            MessageBox.Show(this, "No OS ROM (10 KB or 16 KB) or BASIC ROM (8 KB) was found there.", "Atari ROMs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _settings.A8Roms = src;
        Atari8SettingChanged();
    }
}
