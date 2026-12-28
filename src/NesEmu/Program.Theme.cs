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

    /// <summary>Problems the theme audit found in the windows shot so far (each printed as it is found).</summary>
    static int _auditFails;

    /// <summary>Every control of a window, nested ones included.</summary>
    static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var k in AllControls(c)) yield return k;
        }
    }

    /// <summary>
    /// Theme audit of a window just shot (Theme.Audit): every standard control themed, drop-downs as high as text boxes, labels on
    /// the centre line of the control beside them. Each problem is printed and counted; the selftest fails at its end if any.
    /// </summary>
    static void AuditShot(Form f, string name, Bitmap? shot = null)
    {
        var issues = Theme.Audit(f);
        if (shot != null) issues.AddRange(HintAudit(f, shot));
        issues.AddRange(TipAudit(f));
        foreach (var i in issues) Console.Error.WriteLine($"selftest: theme audit: FAIL {name}: {i}");
        _auditFails += issues.Count;
    }

    /// <summary>Empty text boxes shown with a hint (PlaceholderText) whose hint is not seen in the window's shot: no pixel inside
    /// the box reaches 4.5:1 against the box's fill (the hint drawn in the system grey on the dark fill could not be read); and
    /// hints too long for their box (cut short with an ellipsis).</summary>
    static List<string> HintAudit(Form f, Bitmap shot)
    {
        var issues = new List<string>();
        var origin = f.Location;
        foreach (var tb in AllControls(f).OfType<TextBox>())
        {
            if (!tb.Visible || !tb.IsHandleCreated || tb.TextLength > 0 || tb.PlaceholderText.Length == 0 || tb.Parent is UpDownBase) continue;
            var at = tb.PointToScreen(Point.Empty);
            var r = Rectangle.Intersect(new Rectangle(at.X - origin.X, at.Y - origin.Y, tb.ClientSize.Width, tb.ClientSize.Height), new Rectangle(Point.Empty, shot.Size));
            if (r.Width < 4 || r.Height < 4) continue;
            uint bg = (uint)tb.BackColor.ToArgb();
            double best = 1;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                    best = Math.Max(best, Brand.Contrast((uint)shot.GetPixel(x, y).ToArgb(), bg));
            if (best < 4.5) issues.Add($"hint \"{tb.PlaceholderText}\" not readable: {best:0.0}:1 against the box");
            else _hintsSeen++;
            if (!Theme.HintFits(tb)) issues.Add($"hint \"{tb.PlaceholderText}\" cut short: the box is too narrow for it");
        }
        return issues;
    }

    /// <summary>
    /// The window's controls that say nothing when the pointer rests on them: every button, check box, radio button, slider
    /// and drop-down has a tooltip (Tips.For), every column of a details list a header tip (Tips.Columns) and every column of a
    /// grid its ToolTipText. Menus are left out on purpose (their descriptions show in the status line).
    /// </summary>
    static List<string> TipAudit(Form f)
    {
        var issues = new List<string>();
        foreach (var c in AllControls(f))
        {
            if (c.Parent is UpDownBase or ComboBox or DataGridView or PropertyGrid) continue; // their own parts
            string What() => $"{c.GetType().Name} \"{(c.Text is { Length: > 0 } t ? (t.Length > 40 ? t[..40] + "…" : t) : c.Name)}\"";
            switch (c)
            {
                case ButtonBase or ComboBox or TrackBar when Tips.For(c) == null:
                    issues.Add("no tooltip: " + What());
                    break;
                case ListView { View: View.Details, HeaderStyle: not ColumnHeaderStyle.None } lv when lv.Columns.Count > 0:
                    var tips = Tips.ColumnsOf(lv);
                    for (int i = 0; i < lv.Columns.Count; i++)
                        if (tips == null || i >= tips.Count || tips[i].Length == 0) issues.Add($"no tooltip: column \"{lv.Columns[i].Text}\" of {What()}");
                    break;
                case DataGridView { ColumnHeadersVisible: true } g:
                    foreach (DataGridViewColumn col in g.Columns)
                        if (col.Visible && col.ToolTipText.Length == 0) issues.Add($"no tooltip: column \"{col.HeaderText}\" of {What()}");
                    break;
            }
        }
        _tipsChecked++;
        return issues;
    }

    /// <summary>Windows <see cref="TipAudit"/> went through.</summary>
    static int _tipsChecked;

    /// <summary>Hints <see cref="HintAudit"/> saw drawn (printed at the end of the run).</summary>
    static int _hintsSeen;

    /// <summary>
    /// The shown window's layout (selftest): every visible control lies inside its parent's client area (the window's for the top
    /// level), tab pages included, not only the one shown; and a netplay intro is neither cut off nor leaves about a line of blank
    /// under its text. Counted as theme problems; nothing is changed.
    /// </summary>
    static void BoundsAudit(Form f, string name)
    {
        int bad = 0;
        void Walk(Control c)
        {
            // a scrolling panel's rows lie past its visible area by design: they are walked, not measured against it
            bool scrolls = c is ScrollableControl { AutoScroll: true };
            foreach (Control k in c.Controls)
            {
                if (k is TabPage || !k.Visible || k.Width == 0 || k.Height == 0) continue; // the pages are walked below
                var r = new Rectangle(k.Location, k.Size);
                if (!scrolls && !c.ClientRectangle.Contains(r))
                {
                    bad++;
                    Console.Error.WriteLine($"selftest: ui screens: FAIL {name}: {k.GetType().Name} \"{k.Text}\" lies outside {(c == f ? "the window" : "its " + c.GetType().Name)} ({r} in {c.ClientSize})");
                }
                Walk(k);
            }
            // a page's controls read as hidden until the page is selected, so each page is selected while it is walked
            if (c is TabControl tabs)
            {
                var shown = tabs.SelectedTab;
                foreach (TabPage page in tabs.TabPages) { tabs.SelectedTab = page; Walk(page); }
                tabs.SelectedTab = shown;
            }
        }
        Walk(f);
        if (f.Controls.Find("netplayIntro", true).FirstOrDefault() is Label info)
        {
            int need = info.GetPreferredSize(new Size(info.Width, 0)).Height, gap = info.Height - need;
            if (gap < 0)
            {
                bad++;
                Console.Error.WriteLine($"selftest: ui screens: FAIL {name}: intro text cut off: needs {need} px, has {info.Height}");
            }
            else if (gap >= info.Font.Height)
            {
                bad++;
                Console.Error.WriteLine($"selftest: ui screens: FAIL {name}: {gap} px of blank under the intro text (more than a line)");
            }
        }
        _auditFails += bad;
    }

    /// <summary>
    /// The windows the other passes don't open, shot and audited (Theme.Audit): netplay host / join and statistics, the
    /// licences (about), NTSC palette adjust, cheat list paste, a prompt, VR settings, tilt controls and the RetroAchievements
    /// login. Modal dialogs are captured and closed by Theme.ShownHook as soon as they show (nothing is applied).
    /// </summary>
    static int UiScreensSelfTest(MainForm form, EmulatorHost host, Action<Form, string> shot)
    {
        int before = _auditFails, shots = 0;
        string? pending = null;
        Theme.ShownHook = f =>
        {
            if (pending == null) return;
            var name = pending;
            pending = null;
            f.BeginInvoke(() => { Pump(100); BoundsAudit(f, name); shot(f, name); shots++; f.Close(); });
        };
        void Modal(string name, Action open)
        {
            pending = name;
            // a dialog that never calls Theme.Apply never reaches the hook: shot as it is, counted as a failure and closed
            using var watchdog = new System.Windows.Forms.Timer { Interval = 4000 };
            watchdog.Tick += (_, _) =>
            {
                watchdog.Stop();
                if (pending == null) return;
                pending = null;
                Console.Error.WriteLine("selftest: theme audit: FAIL " + name + ": the window is not themed (Theme.Apply never ran)");
                _auditFails++;
                if (Form.ActiveForm is { } stuck && stuck != form) { shot(stuck, name + "-unthemed"); stuck.Close(); }
            };
            watchdog.Start();
            open();
            Pump(50);
            if (pending != null) { Console.Error.WriteLine("selftest: ui screens: FAIL " + name + " did not show"); _auditFails++; pending = null; }
        }
        void Modeless(Form f, string name)
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-30000, -30000);
            f.ShowInTaskbar = false;
            f.Show(form);
            Pump(150);
            shot(f, name);
            shots++;
            f.Close();
            f.Dispose();
        }
        try
        {
            if (!host.IsLoaded && _systemGames.FirstOrDefault().Path is string nes) OpenAndRun(form, host, nes, 5);
            if (host.IsLoaded) Modal("netplay-host", () => form.ShowNetplayDialog(true));
            Modal("netplay-join", () => form.ShowNetplayDialog(false));
            Modal("vr-settings", form.ShowVrSettings);
            Modal("tilt-controls", form.ShowTiltControls);
            if (host.IsLoaded) Modal("controllers", () => form.ShowControllers()); // four tab pages: the hidden ones are audited too
            Modal("about", () => { using var a = new AboutForm(); a.ShowDialog(form); });
            Modal("prompt", () => Viewers.PromptDialog.Ask(form, "Rename", ("Name", "Selftest game"), ("Note", "")));
            Modeless(new LicencesForm(), "about-licences");
            var ntsc = new NtscAdjustForm(new Settings { NoSave = true });
            var keepNtsc = ntsc.Original;
            Modeless(ntsc, "ntsc-adjust");
            NesCore.Palettes.NtscSettings = keepNtsc;
            NesCore.Palettes.Select(form.AppSettings.PaletteId);
            Modeless(new CheatPasteForm(), "cheat-paste");
            using (var session = new NesCore.Achievements.AchievementSession(new NesCore.Achievements.RaApi("https://ra.selftest.invalid/dorequest.php", MainForm.RaUserAgent(), new FakeRaHandler()), null))
                Modeless(new RaLoginForm(session, "selftest"), "ra-login");
        }
        finally { Theme.ShownHook = null; }
        Console.WriteLine($"selftest: ui screens: {shots} windows shot, {_auditFails - before} theme problems; {_hintsSeen} text box hints seen in the shots; {_tipsChecked} windows checked for tooltips");
        return 0;
    }
}
