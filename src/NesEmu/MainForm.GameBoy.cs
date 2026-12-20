using GbCore;

namespace NesEmu;

// Game Boy / Game Boy Color in the main window: the model and boot ROM settings (Emulation > Game Boy), and the NES-only menus
// and windows that are hidden while a Game Boy game runs.
public sealed partial class MainForm
{
    /// <summary>Menu items that only mean something for NES games (hidden and disabled while another console runs).</summary>
    readonly List<ToolStripItem> _nesOnlyItems = new();
    /// <summary>Picture size the window was last sized for (the NES's until a Game Boy game runs).</summary>
    (int, int, NesCore.Systems.ConsoleSystem) _sizedFor = (NesCore.Ppu.Width, NesCore.Ppu.Height, NesCore.Systems.ConsoleSystem.Nes);

    /// <summary>NES-only menu items currently offered (selftest: none while a Game Boy game runs).</summary>
    internal int NesOnlyItemsAvailable => _nesOnlyItems.Count(i => i.Available);

    /// <summary>Marks a menu item NES-only (see <see cref="UpdateSystemUi"/>) and returns it.</summary>
    T NesOnly<T>(T item) where T : ToolStripItem
    {
        _nesOnlyItems.Add(item);
        return item;
    }

    /// <summary>Emulation &gt; Game Boy: which model runs Game Boy games, and the optional boot ROMs. A change re-inserts a running
    /// Game Boy game (power cycle on the new console).</summary>
    ToolStripMenuItem BuildGameBoyMenu()
    {
        Host.GbModelSetting = ParseGbModel(_settings.GameBoyModel);
        Host.GbBootRomDmg = NullIfEmpty(_settings.GameBoyBootRom);
        Host.GbBootRomCgb = NullIfEmpty(_settings.GameBoyColorBootRom);
        Host.GbBootIntro = _settings.GameBoyBootIntro;
        Host.SetGbPalette(_settings.Display.GameBoyPalette == NesCore.Display.GameBoyPalette.ClassicGreen);

        var menu = new ToolStripMenuItem("&Game Boy")
        {
            ToolTipText = "The console Game Boy and Game Boy Color games run on. Auto = the Game Boy Color for games made for it, the original\n"
                + "Game Boy for the rest. Changing it power-cycles a running Game Boy game.",
        };
        var models = new List<(GbModel, ToolStripMenuItem)>();
        foreach (var (m, name) in new[] { (GbModel.Auto, "&Auto (Game Boy Color for Color games)"), (GbModel.Dmg, "Game &Boy"), (GbModel.Cgb, "Game Boy &Color") })
        {
            var model = m;
            var it = new ToolStripMenuItem(name, null, (_, _) =>
            {
                Host.GbModelSetting = model; _settings.GameBoyModel = GbModelKey(model); GbChanged();
            });
            models.Add((model, it));
            menu.DropDownItems.Add(it);
        }
        menu.DropDownItems.Add(new ToolStripSeparator());
        var dmgBoot = new ToolStripMenuItem("", null, (_, _) => PickBootRom(false));
        var cgbBoot = new ToolStripMenuItem("", null, (_, _) => PickBootRom(true));
        void NoFiles(bool intro)
        {
            _settings.GameBoyBootRom = _settings.GameBoyColorBootRom = "";
            Host.GbBootRomDmg = Host.GbBootRomCgb = null;
            _settings.GameBoyBootIntro = Host.GbBootIntro = intro;
            GbChanged();
        }
        var noBoot = new ToolStripMenuItem("Start games &without a boot ROM", null, (_, _) => NoFiles(false));
        var intro = new ToolStripMenuItem("Start games with BeamRacer's own boot &intro", null, (_, _) => NoFiles(true))
        {
            ToolTipText = "A short start-up of BeamRacer's own before each game (no original boot ROM needed). An original boot ROM,\n"
                + "when one is chosen below, runs instead for its console.",
        };
        menu.DropDownItems.Add(noBoot);
        menu.DropDownItems.Add(intro);
        menu.DropDownItems.Add(dmgBoot);
        menu.DropDownItems.Add(cgbBoot);
        menu.DropDownItems.AddRange(BuildSensorItems()); // camera and tilt (MainForm.GameBoySensors.cs)
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (m, it) in models) it.Checked = m == Host.GbModelSetting;
            dmgBoot.Text = "Original Game Boy boot ROM" + BootName(_settings.GameBoyBootRom) + "...";
            cgbBoot.Text = "Original Game Boy Color boot ROM" + BootName(_settings.GameBoyColorBootRom) + "...";
            bool noFiles = _settings.GameBoyBootRom.Length == 0 && _settings.GameBoyColorBootRom.Length == 0;
            noBoot.Checked = noFiles && !_settings.GameBoyBootIntro;
            intro.Checked = noFiles && _settings.GameBoyBootIntro;
        };
        return menu;
    }

    static string BootName(string path) => path.Length == 0 ? " (none)" : ": " + Path.GetFileName(path);
    static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    static GbModel ParseGbModel(string key) => key switch { "dmg" => GbModel.Dmg, "cgb" => GbModel.Cgb, _ => GbModel.Auto };
    static string GbModelKey(GbModel m) => m switch { GbModel.Dmg => "dmg", GbModel.Cgb => "cgb", _ => "auto" };

    void PickBootRom(bool color)
    {
        using var dlg = new OpenFileDialog
        {
            Title = color ? "Game Boy Color boot ROM (2304 bytes)" : "Game Boy boot ROM (256 bytes)",
            Filter = "Boot ROM (*.bin;*.rom;*.gb;*.gbc)|*.bin;*.rom;*.gb;*.gbc|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        long size;
        try { size = new FileInfo(dlg.FileName).Length; }
        catch (IOException ex) { Warn("Could not read the boot ROM:\n\n" + ex.Message, "BeamRacer"); return; }
        catch (UnauthorizedAccessException ex) { Warn("Could not read the boot ROM:\n\n" + ex.Message, "BeamRacer"); return; }
        if (size != (color ? 0x900 : 0x100))
        {
            Warn($"This file has {size} bytes; a {(color ? "Game Boy Color boot ROM has 2304" : "Game Boy boot ROM has 256")}.", "BeamRacer - not a boot ROM");
            return;
        }
        if (color) { _settings.GameBoyColorBootRom = dlg.FileName; Host.GbBootRomCgb = dlg.FileName; }
        else { _settings.GameBoyBootRom = dlg.FileName; Host.GbBootRomDmg = dlg.FileName; }
        GbChanged();
    }

    /// <summary>Saves the settings and re-inserts a running Game Boy game so the change takes effect.</summary>
    void GbChanged()
    {
        _settings.Save();
        if (Host.GbActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>After a game was loaded: shows the menus of the running console, closes NES-only windows when the Game Boy runs,
    /// and sizes the window for the console's picture.</summary>
    void UpdateSystemUi()
    {
        bool nes = Host.NesActive;
        foreach (var it in _nesOnlyItems) { it.Visible = nes; it.Enabled = nes; }
        if (!nes)
        {
            foreach (var v in OpenViewers.Where(v => v != _ramSearch).ToList()) v.Close(); // PPU, APU, memory viewers and the debugger read the NES
            if (_luaForm is { IsDisposed: false }) _luaForm.Close();
            if (_tas is { IsDisposed: false }) _tas.Close();
        }
        var source = (Host.FrameSource.Width, Host.FrameSource.Height, Host.RunningSystem);
        if (source != _sizedFor && !_fullscreen && WindowState == FormWindowState.Normal) ApplyScale(_settings.Scale); // only when the picture size (or its frame: Game Boy or Color) changed
        _sizedFor = source;
        RefreshPointerDevice(); // MainForm.Consoles.cs
        UpdateKeyboardUi(); // MainForm.Keyboard.cs
        _display.Invalidate();
    }
}
