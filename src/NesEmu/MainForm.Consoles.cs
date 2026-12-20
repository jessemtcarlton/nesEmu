using GbaCore;

namespace NesEmu;

// Super NES and Game Boy Advance settings in the main window (Emulation > Super NES, Emulation > Game Boy Advance), and the
// messages for games those cores cannot run.
public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Super NES: the video standard. A change re-inserts a running Super NES game.</summary>
    ToolStripMenuItem BuildSnesMenu()
    {
        Host.SnesRegionSetting = ParseSnesRegion(_settings.SnesRegion);
        var menu = new ToolStripMenuItem("&Super NES")
        {
            ToolTipText = "The video standard Super NES games run on. Auto = the one the cartridge was made for (PAL games at 50 Hz).\n"
                + "Changing it power-cycles a running Super NES game.",
        };
        var items = new List<(string Key, ToolStripMenuItem Item)>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (the cartridge's region)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)") })
        {
            var k = key;
            var it = new ToolStripMenuItem(name, null, (_, _) =>
            {
                _settings.SnesRegion = k;
                Host.SnesRegionSetting = ParseSnesRegion(k);
                _settings.Save();
                if (Host.SnesActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
            });
            items.Add((k, it));
            menu.DropDownItems.Add(it);
        }
        menu.DropDownOpening += (_, _) => { foreach (var (k, it) in items) it.Checked = k == _settings.SnesRegion; };
        return menu;
    }

    static bool? ParseSnesRegion(string key) => key switch { "ntsc" => false, "pal" => true, _ => null };

    /// <summary>Emulation &gt; Game Boy Advance: which BIOS runs the games (the built-in one, or the user's gba_bios.bin).</summary>
    ToolStripMenuItem BuildGbaMenu()
    {
        var menu = new ToolStripMenuItem("Game Boy &Advance");
        var bios = new ToolStripMenuItem("&BIOS");
        var choices = new List<(GbaBiosMode Mode, ToolStripMenuItem Item)>();
        foreach (var (text, mode) in new[] {
            ("&Automatic (gba_bios.bin if found, else built-in)", GbaBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", GbaBiosMode.BuiltIn),
            ("&Original gba_bios.bin only", GbaBiosMode.Original) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) => SetGbaBios(m));
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("&Set gba_bios.bin...", null, (_, _) => LocateGbaBios(false)));
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) it.Checked = m == GbaBiosFile.Mode; };
        menu.DropDownItems.Add(bios);
        return menu;
    }

    /// <summary>Chooses the GBA BIOS; a running GBA game restarts with it.</summary>
    void SetGbaBios(GbaBiosMode mode)
    {
        GbaBiosFile.Mode = mode;
        _settings.GbaBios = (int)mode;
        _settings.Save();
        if (Host.GbaActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Asks for a Game Boy Advance BIOS file and keeps a copy as gba_bios.bin. <paramref name="required"/>: asked because
    /// "Original only" found none (says so first). True when one was installed.</summary>
    bool LocateGbaBios(bool required)
    {
        if (required && MessageBox.Show(this,
                "The Game Boy Advance BIOS is set to \"Original gba_bios.bin only\", and gba_bios.bin (16 KB) was not found.\n\n" +
                "Place gba_bios.bin next to BeamRacer.exe, next to the game, or select it now. It will be copied to:\n" + EmulatorHost.GbaBiosPath +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Game Boy Advance > BIOS > Built-in.\n\nSelect the BIOS file now?",
                "BeamRacer - Game Boy Advance BIOS required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        using var dlg = new OpenFileDialog { Title = "Locate the Game Boy Advance BIOS (gba_bios.bin)", Filter = "GBA BIOS (*.bin;*.rom;*.gba)|*.bin;*.rom;*.gba|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            EmulatorHost.InstallGbaBios(dlg.FileName);
            _statusLabel.Text = "Game Boy Advance BIOS set: " + EmulatorHost.GbaBiosPath;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
}
