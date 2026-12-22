using FmTownsCore;

namespace NesEmu;

// Emulation > FM Towns: the firmware (the user's original ROMs), the mouse in the second pad port; and the captured mouse: while
// the keyboard is captured (Scroll Lock) on an FM Towns game with the mouse on, the pointer is hidden and held in the picture,
// and its movement goes to the machine.
public sealed partial class MainForm
{
    bool _townsMouseHooked, _townsCaptured;
    Point _townsCentre;

    ToolStripMenuItem BuildTownsMenu()
    {
        ApplyTownsSettings();
        var menu = new ToolStripMenuItem("FM &Towns");
        var checks = new List<(Func<bool> Is, ToolStripMenuItem Item)>();
        var fw = new ToolStripMenuItem("&Firmware")
        {
            ToolTipText = "The FM Towns runs Fujitsu's ROMs from your own files (a folder or zip with fmt_sys.rom, fmt_dos.rom, fmt_fnt.rom\n"
                + "and optionally fmt_dic.rom) or the ones the library found in its folders. BeamRacer has no boot ROM of its own for it yet. Changing it power-cycles a running game.",
        };
        menu.DropDownItems.Add(fw);
        foreach (var (key, text) in new[] { ("auto", "&Automatic (your ROMs, else the library's)"), ("original", "&Original ROMs only"), ("library", "From the &library") })
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => { _settings.TownsFirmware = key; TownsSettingChanged(true); });
            checks.Add((() => _settings.TownsFirmware == key || (key == "auto" && _settings.TownsFirmware == "builtin"), it));
            fw.DropDownItems.Add(it);
        }
        fw.DropDownItems.Add(new ToolStripSeparator());
        fw.DropDownItems.Add(new ToolStripMenuItem("Set the FM Towns &ROMs (folder or zip)...", null, (_, _) => PickTownsRoms()));
        fw.DropDownItems.Add(new ToolStripMenuItem("&Forget the ROMs", null, (_, _) => { _settings.TownsRoms = ""; TownsSettingChanged(true); }));
        var mouse = new ToolStripMenuItem("&Mouse in pad port 2", null, (_, _) => { _settings.TownsMouse = !_settings.TownsMouse; TownsSettingChanged(false); })
        {
            ToolTipText = "Plugs the Towns mouse into the second pad port. It moves with your mouse while the keyboard is captured\n"
                + "(the keyboard-capture key, Scroll Lock by default): the pointer is then held in the picture.",
        };
        menu.DropDownItems.Add(mouse);
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (isSet, it) in checks) it.Checked = isSet();
            mouse.Checked = _settings.TownsMouse;
        };
        return menu;
    }

    void ApplyTownsSettings()
    {
        Host.TownsFirmwareSetting = _settings.TownsFirmware is "original" or "library" ? TownsFirmwareChoice.Original : TownsFirmwareChoice.Auto;
        Host.TownsRomsFor = () => _settings.TownsFirmware switch
        {
            "library" => TownsRoms.FromLibrary(), // the ROMs the library scan found (NesCore.Firmware)
            "original" => TownsRoms.Read(_settings.TownsRoms),
            _ => TownsRoms.Read(_settings.TownsRoms) ?? TownsRoms.FromLibrary(),
        };
        Host.TownsMouseSetting = _settings.TownsMouse;
        if (!_townsMouseHooked)
        {
            _townsMouseHooked = true;
            _display.MouseMove += TownsMouseMove;
            _display.MouseDown += (_, e) => TownsMouseButtons(e);
            _display.MouseUp += (_, e) => TownsMouseButtons(e);
        }
    }

    void TownsSettingChanged(bool reload)
    {
        ApplyTownsSettings();
        _settings.Save();
        if (!Host.TownsActive) return;
        if (reload && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    void PickTownsRoms()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "FM Towns ROMs (a zip, or one of the files: fmt_sys.rom, fmt_dos.rom, fmt_fnt.rom)",
            Filter = "ROM sets (*.zip;*.rom)|*.zip;*.rom|All files|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string src = Path.GetExtension(dlg.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : Path.GetDirectoryName(dlg.FileName) ?? dlg.FileName;
        if (TownsRoms.Read(src) == null)
        {
            MessageBox.Show(this, "No system ROM (fmt_sys.rom, 256 KB), OS ROM (fmt_dos.rom, 512 KB) and font ROM (fmt_fnt.rom, 256 KB) were found there.",
                "FM Towns ROMs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _settings.TownsRoms = src;
        TownsSettingChanged(true);
    }

    /// <summary>The mouse is captured: an FM Towns game with the mouse on, the keyboard captured, the window active.</summary>
    bool TownsMouseWanted => Host.TownsActive && Host.TownsMouseSetting && Host.KeyboardCapture && ContainsFocus;

    void TownsMouseMove(object? sender, MouseEventArgs e)
    {
        bool want = TownsMouseWanted;
        if (want != _townsCaptured)
        {
            _townsCaptured = want;
            if (want)
            {
                Cursor.Hide();
                var r = _display.RectangleToScreen(_display.ClientRectangle);
                Cursor.Clip = r;
                _townsCentre = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
                Cursor.Position = _townsCentre;
                return;
            }
            Cursor.Clip = Rectangle.Empty;
            Cursor.Show();
        }
        if (!want) return;
        var p = Cursor.Position;
        int dx = p.X - _townsCentre.X, dy = p.Y - _townsCentre.Y;
        if (dx == 0 && dy == 0) return;
        // host pixels to the machine's: the picture's 640 dots across the display's width
        double scale = 640.0 / Math.Max(1, _display.ClientSize.Width);
        Host.TownsMouseInput((int)Math.Round(dx * scale), (int)Math.Round(dy * scale), TownsButtons(MouseButtons));
        Cursor.Position = _townsCentre;
    }

    void TownsMouseButtons(MouseEventArgs e)
    {
        _ = e;
        if (_townsCaptured) Host.TownsMouseInput(0, 0, TownsButtons(MouseButtons));
    }

    static int TownsButtons(MouseButtons b) => ((b & System.Windows.Forms.MouseButtons.Left) != 0 ? 1 : 0) | ((b & System.Windows.Forms.MouseButtons.Right) != 0 ? 2 : 0);
}
