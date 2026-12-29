using NesCore;
using System.Globalization;

namespace NesEmu;

/// <summary>View &gt; Palette submenu (the palettes; a .pal file and the NTSC knobs are on Settings > Video) and the Vs. System DIP
/// switch dialog.</summary>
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

    public static ToolStripMenuItem BuildMenu(Settings s)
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
        // a .pal file and the NTSC palette's knobs: Settings > Video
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
