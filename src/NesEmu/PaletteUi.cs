using NesCore;
using System.Globalization;

namespace NesEmu;

/// <summary>View &gt; Palette submenu, the NTSC adjust dialog and the Vs. System DIP switch dialog.</summary>
static class PaletteUi
{
    /// <summary>Applies the palette stored in settings (call once at startup).</summary>
    public static void ApplySettings(Settings s)
    {
        Palettes.NtscSettings = new NtscParams { Hue = s.NtscHue, Saturation = s.NtscSaturation, Brightness = s.NtscBrightness, Contrast = s.NtscContrast, Gamma = s.NtscGamma };
        if (s.PaletteId == Palettes.Custom)
        {
            try { Palettes.LoadPal(File.ReadAllBytes(s.PaletteFile)); } catch { s.PaletteId = Palettes.Default; }
        }
        Palettes.Select(s.PaletteId);
    }

    public static ToolStripMenuItem BuildMenu(IWin32Window owner, Settings s)
    {
        var menu = new ToolStripMenuItem("&Palette");
        var items = new List<ToolStripMenuItem>();
        void Sync() { foreach (var it in items) it.Checked = (int)it.Tag! == Palettes.ActiveId; }
        void Choose(int id) { s.PaletteId = id; Palettes.Select(id); Sync(); }
        for (int id = 0; id < Palettes.Custom; id++)
        {
            int pid = id;
            var it = new ToolStripMenuItem(Palettes.Names[id], null, (_, _) => Choose(pid)) { Tag = id };
            items.Add(it);
            menu.DropDownItems.Add(it);
        }
        var custom = new ToolStripMenuItem("Custom: (none)") { Tag = Palettes.Custom, Enabled = false };
        items.Add(custom);
        menu.DropDownItems.Add(custom);
        custom.Click += (_, _) => Choose(Palettes.Custom);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(new ToolStripMenuItem("&Load .pal file…", null, (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "Palette files (*.pal)|*.pal|All files|*.*", Title = "Load palette" };
            if (dlg.ShowDialog(owner) != DialogResult.OK) return;
            try
            {
                Palettes.LoadPal(File.ReadAllBytes(dlg.FileName));
                s.PaletteFile = dlg.FileName;
                custom.Text = "Custom: " + Path.GetFileName(dlg.FileName);
                custom.Enabled = true;
                Choose(Palettes.Custom);
            }
            catch (Exception ex) { MessageBox.Show(owner, ex.Message, "Load palette", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }));
        menu.DropDownItems.Add(new ToolStripMenuItem("NTSC &adjust…", null, (_, _) =>
        {
            using var dlg = new NtscAdjustForm(s);
            if (dlg.ShowDialog(owner) == DialogResult.OK) Choose(Palettes.Ntsc);
            else { Palettes.NtscSettings = dlg.Original; Palettes.Select(s.PaletteId); }
            Sync();
        }));
        menu.DropDownOpening += (_, _) =>
        {
            if (Palettes.HasCustom && !string.IsNullOrEmpty(s.PaletteFile)) { custom.Text = "Custom: " + Path.GetFileName(s.PaletteFile); custom.Enabled = true; }
            Sync();
        };
        return menu;
    }

    public static ToolStripMenuItem BuildVsItem(IWin32Window owner, Func<VsSystem?> vs)
    {
        var it = new ToolStripMenuItem("Vs. System &DIP switches…", null, (_, _) =>
        {
            var v = vs();
            if (v == null) return;
            using var dlg = new Form { Text = "Vs. System DIP switches (F2/F3 = coin 1/2, F4 = service)", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(420, 90), MaximizeBox = false, MinimizeBox = false };
            var boxes = new CheckBox[8];
            for (int i = 0; i < 8; i++)
            {
                boxes[i] = new CheckBox { Text = (i + 1).ToString(CultureInfo.InvariantCulture), Checked = (v.Dip & (1 << i)) != 0, Location = new Point(12 + i * 50, 15), Width = 46 };
                dlg.Controls.Add(boxes[i]);
            }
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(250, 50) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(330, 50) };
            Tips.Of(dlg).SetToolTip(ok, "Set the switches as ticked (they act as the arcade board's DIP switches).");
            Tips.Of(dlg).SetToolTip(cancel, "Close without changing the switches.");
            for (int i = 0; i < 8; i++) Tips.Of(dlg).SetToolTip(boxes[i], $"DIP switch {i + 1}: ticked is on. What it does depends on the game.");
            dlg.Controls.Add(ok); dlg.Controls.Add(cancel);
            dlg.AcceptButton = ok; dlg.CancelButton = cancel;
            Theme.Apply(dlg);
            dlg.AutoScale96();
            if (dlg.ShowDialog(owner) != DialogResult.OK) return;
            byte d = 0;
            for (int i = 0; i < 8; i++) if (boxes[i].Checked) d |= (byte)(1 << i);
            v.Dip = d;
        });
        return it;
    }
}

/// <summary>Hue / saturation / brightness / contrast / gamma sliders for the generated NTSC palette, with live preview.</summary>
sealed class NtscAdjustForm : Form
{
    public NtscParams Original;
    readonly Settings _s;
    readonly TrackBar _hue = new() { Minimum = -180, Maximum = 180 }, _sat = new() { Minimum = 0, Maximum = 200 },
        _bri = new() { Minimum = -50, Maximum = 50 }, _con = new() { Minimum = 50, Maximum = 150 }, _gam = new() { Minimum = 50, Maximum = 250 };
    readonly Label[] _labels = new Label[5];
    readonly PictureBox _preview = new() { Size = new Size(384, 96), Location = new Point(12, 12), SizeMode = PictureBoxSizeMode.StretchImage };

    public NtscAdjustForm(Settings s)
    {
        _s = s;
        Original = Palettes.NtscSettings;
        Text = "NTSC palette adjust";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(410, 350);
        Controls.Add(_preview);
        var tb = new[] { _hue, _sat, _bri, _con, _gam };
        string[] names = { "Hue", "Saturation", "Brightness", "Contrast", "Gamma" };
        var p = Palettes.NtscSettings;
        _hue.Value = Clamp(_hue, p.Hue); _sat.Value = Clamp(_sat, p.Saturation * 100); _bri.Value = Clamp(_bri, p.Brightness * 100);
        _con.Value = Clamp(_con, p.Contrast * 100); _gam.Value = Clamp(_gam, p.Gamma * 100);
        for (int i = 0; i < 5; i++)
        {
            int y = 120 + i * 40;
            Controls.Add(new Label { Text = names[i], Location = new Point(12, y + 6), Width = 80 });
            tb[i].Location = new Point(92, y); tb[i].Width = 230; tb[i].TickFrequency = 25;
            tb[i].ValueChanged += (_, _) => Changed();
            Controls.Add(tb[i]);
            _labels[i] = new Label { Location = new Point(330, y + 6), Width = 70 };
            Controls.Add(_labels[i]);
        }
        var reset = new Button { Text = "Reset", Location = new Point(12, 318) };
        reset.Click += (_, _) => { _hue.Value = 0; _sat.Value = 100; _bri.Value = 0; _con.Value = 100; _gam.Value = 100; };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(240, 318) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(325, 318) };
        // one tooltip for the dialog, disposed with it
        var tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 });
        Disposed += (_, _) => tips.Dispose();
        tips.SetToolTip(_hue, "Turns every colour around the colour wheel, in degrees.");
        tips.SetToolTip(_sat, "How vivid the colours are.");
        tips.SetToolTip(_bri, "The overall brightness.");
        tips.SetToolTip(_con, "The difference between light and dark.");
        tips.SetToolTip(_gam, "Mid-tone brightness.");
        tips.SetToolTip(reset, "Set every slider back to its default.");
        tips.SetToolTip(ok, "Keep these colours.");
        tips.SetToolTip(cancel, "Put the colours back as they were when the window opened.");
        Controls.AddRange(new Control[] { reset, ok, cancel });
        AcceptButton = ok; CancelButton = cancel;
        ok.Click += (_, _) => { _s.NtscHue = Cur.Hue; _s.NtscSaturation = Cur.Saturation; _s.NtscBrightness = Cur.Brightness; _s.NtscContrast = Cur.Contrast; _s.NtscGamma = Cur.Gamma; };
        Changed();
        Theme.Apply(this);
        this.AutoScale96();
    }

    static int Clamp(TrackBar t, double v) => (int)Math.Clamp(Math.Round(v), t.Minimum, t.Maximum);

    NtscParams Cur => new() { Hue = _hue.Value, Saturation = _sat.Value / 100.0, Brightness = _bri.Value / 100.0, Contrast = _con.Value / 100.0, Gamma = _gam.Value / 100.0 };

    void Changed()
    {
        var c = Cur;
        _labels[0].Text = $"{_hue.Value}°"; _labels[1].Text = $"{_sat.Value}%"; _labels[2].Text = $"{_bri.Value}%"; _labels[3].Text = $"{_con.Value}%"; _labels[4].Text = $"{c.Gamma:0.00}";
        Palettes.NtscSettings = c;
        Palettes.Select(Palettes.Ntsc); // live preview in the emulator window as well
        var t = Palettes.ActiveTable;
        var bmp = new Bitmap(64, 8);
        for (int e = 0; e < 8; e++)
            for (int i = 0; i < 64; i++) bmp.SetPixel(i, e, Color.FromArgb((int)t[(e << 6) | i]));
        var old = _preview.Image;
        _preview.Image = bmp;
        old?.Dispose();
    }
}
