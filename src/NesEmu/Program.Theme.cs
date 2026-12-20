using System.Drawing.Imaging;
using Brand = NesCore.Branding.Theme;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// Selftest: a themed window like RetroAchievements (tabs; a list with 48-px badges, Dim "locked" rows, a selected row without
    /// the focus) drawn off screen to theme-list.png, then checked: the strip beside the tabs is dark (Windows paints it white),
    /// the column headers and every row's text reach WCAG AA against their background, and column widths follow the DPI.
    /// </summary>
    static int ThemeListTest(string outDir)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: theme list: FAIL " + what); } }
        using var f = new Form { Text = "theme list", Size = new Size(720, 420), StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000), ShowInTaskbar = false };
        using var icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(48, 48) };
        using var badge = new Bitmap(48, 48);
        using (var g = Graphics.FromImage(badge)) g.Clear(Theme.Amber);
        icons.Images.Add("badge", badge);
        var lv = new ListView { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, SmallImageList = icons };
        lv.Columns.Add("Achievement", 220); lv.Columns.Add("Description", 280); lv.Columns.Add("Points", 64); lv.Columns.Add("Status", 120);
        for (int i = 0; i < 6; i++)
        {
            var it = new ListViewItem("The Agrabah Market " + i) { ImageKey = i % 2 == 0 ? "badge" : "missing" };
            it.SubItems.Add("Clear Agrabah Market on any difficulty"); it.SubItems.Add("5"); it.SubItems.Add(i == 0 ? "Unlocked" : "Locked");
            if (i > 0) it.ForeColor = Theme.Dim;
            lv.Items.Add(it);
        }
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var t1 = new TabPage("Achievements"); t1.Controls.Add(lv);
        tabs.TabPages.Add(t1); tabs.TabPages.Add(new TabPage("Leaderboards"));
        var other = new Button { Text = "elsewhere", Dock = DockStyle.Top }; // the focus is here: the selected row is drawn as "idle"
        f.Controls.Add(tabs); f.Controls.Add(other);
        Theme.Apply(f);
        f.AutoScale96();
        f.Show();
        lv.Items[2].Selected = true;
        other.Focus();
        Pump(200);
        using var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height);
        tabs.DrawToBitmap(bmp, new Rectangle(tabs.Left, tabs.Top, tabs.Width, tabs.Height));
        bmp.Save(Path.Combine(outDir, "theme-list.png"), ImageFormat.Png);

        static uint Px(Bitmap b, int x, int y) => (uint)b.GetPixel(x, y).ToArgb();
        // 1: the strip right of the last tab is dark (no light system colour)
        var last = tabs.GetTabRect(tabs.TabCount - 1);
        double brightest = 0;
        for (int y = tabs.Top + 1; y < tabs.Top + last.Bottom - 1; y++)
            for (int x = tabs.Left + last.Right + 2; x < tabs.Left + tabs.Width - 2; x += 3)
                brightest = Math.Max(brightest, Brand.Luminance(Px(bmp, x, y)));
        Check(brightest < 0.05, $"strip beside the tabs is dark (brightest luminance {brightest:0.000})");
        // 2: the best text contrast inside a region against a background colour reaches AA
        double Best(Rectangle r, uint bg)
        {
            double best = 1;
            for (int y = Math.Max(0, r.Top); y < Math.Min(bmp.Height, r.Bottom); y++)
                for (int x = Math.Max(0, r.Left); x < Math.Min(bmp.Width, r.Right); x++)
                    best = Math.Max(best, Brand.Contrast(Px(bmp, x, y), bg));
            return best;
        }
        var page = tabs.DisplayRectangle;
        int ox = tabs.Left + page.Left + lv.Left, oy = tabs.Top + page.Top + lv.Top;
        var head = new Rectangle(ox + 4, oy + 1, lv.Columns[0].Width - 8, lv.GetItemRect(0).Top - 2);
        uint headBg = Px(bmp, head.Right - 2, head.Top + 2);
        Check(Brand.Contrast(headBg, Brand.Night) < 1.2, $"column header background is the theme's Night (found #{headBg & 0xFFFFFF:X6})");
        double h = Best(head, headBg);
        Check(h >= 4.5, $"column header text {h:0.0}:1 on its background");
        for (int i = 0; i < lv.Items.Count; i++)
        {
            var rr = lv.GetItemRect(i);
            var cell = new Rectangle(ox + rr.Left + 60, oy + rr.Top + 2, lv.Columns[0].Width - 70, rr.Height - 4);
            uint bg = (uint)(lv.Items[i].Selected ? Theme.SelectionIdle : Theme.Void).ToArgb();
            double c = Best(cell, bg);
            Check(c >= 4.5, $"row {i} text {c:0.0}:1{(lv.Items[i].Selected ? " (selected, list without focus)" : "")}");
        }
        // 3: columns follow the DPI
        Check(lv.Columns[0].Width == lv.LogicalToDeviceUnits(220), $"column width scaled with DPI {lv.DeviceDpi}: {lv.Columns[0].Width} px");
        Console.WriteLine($"selftest: theme list at {lv.DeviceDpi} DPI: header {h:0.0}:1, strip luminance {brightest:0.000} " + (fail == 0 ? "ok" : fail + " failures"));
        f.Close();
        return fail == 0 ? 0 : 41;
    }
}
