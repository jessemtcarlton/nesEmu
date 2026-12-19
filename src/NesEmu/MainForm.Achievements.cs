using NesCore.Achievements;
using System.Globalization;

namespace NesEmu;

// Tools > RetroAchievements: login, hardcore mode, achievement / leaderboard list, on-screen notifications.
public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer _raTimer = new() { Interval = 100 };
    readonly ToolStripMenuItem _raLogin = new("&Log in..."), _raHardcore = new("&Hardcore mode"), _raSound = new("Unlock &sound") { CheckOnClick = true };
    AchievementsForm? _raForm;
    string _raHudKey = "";

    /// <summary>User-Agent for RetroAchievements: product/version (numeric, rising with each release) + OS + runtime version.</summary>
    static string RaUserAgent()
    {
        var v = typeof(MainForm).Assembly.GetName().Version ?? new Version(1, 0);
        string os = $"Windows {Environment.OSVersion.Version.Major}.{Environment.OSVersion.Version.Minor}.{Environment.OSVersion.Version.Build}";
        return RaApi.BuildUserAgent("BeamRacer", $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}", os);
    }

    ToolStripMenuItem BuildAchievementsMenu()
    {
        var ra = new ToolStripMenuItem("Retro&Achievements");
        _raLogin.Click += (_, _) => RaLoginOrOut();
        ra.DropDownItems.Add(_raLogin);
        _raHardcore.ToolTipText = "Hardcore: unlocks count for the hardcore leaderboards. Save-state loading, rewind, cheats, slow motion, frame advance,\n" +
                                  "movie playback, the TAS editor, Lua memory writes, the debugger and memory tools are disabled. Turning it on restarts the game.";
        _raHardcore.Click += (_, _) => RaToggleHardcore();
        ra.DropDownItems.Add(_raHardcore);
        _raSound.Checked = _settings.RaSound;
        _raSound.Click += (_, _) => { _settings.RaSound = _raSound.Checked; _settings.Save(); };
        ra.DropDownItems.Add(_raSound);
        ra.DropDownItems.Add(new ToolStripSeparator());
        ra.DropDownItems.Add(new ToolStripMenuItem("&Achievements && leaderboards...", null, (_, _) => ShowAchievements()));
        ra.DropDownOpening += (_, _) => RaUpdateMenu();
        return ra;
    }

    void InitAchievements()
    {
        var session = new AchievementSession(new RaApi(RaApi.DefaultUrl, RaUserAgent()), Path.Combine(Settings.AchievementsDir, "pending.json"));
        session.HardcoreEnabled = _settings.RaHardcore;
        Host.InitAchievements(session);
        session.Changed += () => BeginInvokeSafe(() => { RaUpdateMenu(); _raForm?.RefreshLists(); });
        Host.AchievementNotification += n =>
        {
            if (n.Kind is RaNotificationKind.Unlocked or RaNotificationKind.Mastered && _settings.RaSound)
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            if (n.Kind is RaNotificationKind.Error or RaNotificationKind.Info) BeginInvokeSafe(() => _statusLabel.Text = n.Title + ": " + n.Text);
        };
        _raTimer.Tick += (_, _) =>
        {
            Host.PumpAchievementNotifications();
            // the HUD only needs a repaint when its RetroAchievements lines change (also while paused)
            var lines = Host.AchievementOsdLines();
            string key = string.Join("\n", lines.Select(l => l.Text));
            if (key != _raHudKey) { _raHudKey = key; _display.Redraw(); }
        };
        _raTimer.Start();
        FormClosed += (_, _) => { _raTimer.Stop(); session.Dispose(); };

        if (_settings.RaUser.Length > 0 && _settings.RaToken.Length > 0)
        {
            string user = _settings.RaUser, token = _settings.RaToken;
            _ = Task.Run(async () =>
            {
                try { await session.LoginWithTokenAsync(user, token); }
                catch (RaApiException ex) when (!ex.Retryable)
                {
                    BeginInvokeSafe(() => { _settings.RaToken = ""; _settings.Save(); _statusLabel.Text = "RetroAchievements: please log in again (" + ex.Message + ")"; });
                }
                catch (Exception ex) { BeginInvokeSafe(() => _statusLabel.Text = "RetroAchievements: offline (" + ex.Message + ")"); }
                // a ROM opened before the login finished: fetch its set now
                if (session.IsLoggedIn && Host.GameImage is { } img && session.GameId == 0) _ = session.LoadGameAsync(img, Host.RunningSystem);
            });
        }
    }

    void RaUpdateMenu()
    {
        var s = Host.Achievements;
        _raLogin.Text = s?.IsLoggedIn == true ? $"&Log out ({s.User})" : "&Log in...";
        _raHardcore.Checked = _settings.RaHardcore;
    }

    void RaLoginOrOut()
    {
        var s = Host.Achievements;
        if (s == null) return;
        if (s.IsLoggedIn)
        {
            s.Logout();
            _settings.RaToken = "";
            _settings.Save();
            _statusLabel.Text = "Logged out of RetroAchievements";
            return;
        }
        using var dlg = new RaLoginForm(s, _settings.RaUser);
        if (dlg.ShowDialog(this) == DialogResult.OK && s.IsLoggedIn)
        {
            _settings.RaUser = s.User ?? "";
            _settings.RaToken = s.Token ?? "";
            _settings.Save();
            if (Host.GameImage is { } img) _ = s.LoadGameAsync(img, Host.RunningSystem);
        }
        RaUpdateMenu();
    }

    void RaToggleHardcore()
    {
        var s = Host.Achievements;
        if (s == null) return;
        bool on = !_settings.RaHardcore;
        if (on && Host.IsLoaded && s.GameId != 0 && MessageBox.Show(this,
                "Turning on hardcore mode restarts the game (power cycle). Unsaved progress is lost.\n\nContinue?",
                "RetroAchievements", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        if (on)
        {
            // tools that hardcore forbids
            foreach (var v in new Form?[] { _debugger, _cdl, _ramSearch, _mem, _tas, _luaForm }) if (v is { IsDisposed: false }) v.Close();
            Host.StopLuaScript();
            Host.StopMovie();
            SetSpeed(Host.SpeedPercent is > 0 and < 100 ? 100 : Host.SpeedPercent);
        }
        _settings.RaHardcore = on;
        _settings.Save();
        s.HardcoreEnabled = on; // a loaded game is power-cycled (EmulatorHost.InitAchievements)
        _statusLabel.Text = "RetroAchievements: hardcore mode " + (on ? "on" : "off");
        RaUpdateMenu();
    }

    void ShowAchievements()
    {
        if (Host.Achievements == null) return;
        if (_raForm == null || _raForm.IsDisposed)
        {
            _raForm = new AchievementsForm(Host.Achievements, RaUserAgent()) { Owner = this };
            _raForm.Location = new Point(Left + this.Px(40), Top + this.Px(40));
            _raForm.Show();
        }
        else _raForm.Activate();
    }

    /// <summary>Tool windows RetroAchievements hardcore mode forbids: refuse with a status message.</summary>
    bool HardcoreBlocked(string what)
    {
        if (!Host.Hardcore) return false;
        _statusLabel.Text = what + " is disabled in RetroAchievements hardcore mode";
        return true;
    }
}

/// <summary>Username + password; only the API token the server returns is kept.</summary>
sealed class RaLoginForm : Form
{
    readonly TextBox _user = new() { Width = 220 }, _pass = new() { Width = 220, UseSystemPasswordChar = true };
    readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(360, 0) };
    readonly Button _ok = new() { Text = "Log in", AutoSize = true };

    public RaLoginForm(AchievementSession session, string user)
    {
        Text = "RetroAchievements login";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _user.Text = user;
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(10), Dock = DockStyle.Fill };
        t.Controls.Add(new Label { Text = "Username:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0); t.Controls.Add(_user, 1, 0);
        t.Controls.Add(new Label { Text = "Password:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1); t.Controls.Add(_pass, 1, 1);
        var note = new Label { AutoSize = true, MaximumSize = new Size(360, 0), Text = "Your password is sent once to retroachievements.org to get a login token; only the token is saved." };
        t.Controls.Add(note, 0, 2); t.SetColumnSpan(note, 2);
        t.Controls.Add(_status, 0, 3); t.SetColumnSpan(_status, 2);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel); buttons.Controls.Add(_ok);
        t.Controls.Add(buttons, 0, 4); t.SetColumnSpan(buttons, 2);
        Controls.Add(t);
        AcceptButton = _ok; CancelButton = cancel;
        Theme.Apply(this);
        this.AutoScale96();
        _ok.Click += async (_, _) =>
        {
            if (_user.Text.Trim().Length == 0 || _pass.Text.Length == 0) { _status.Text = "Enter your username and password."; return; }
            _ok.Enabled = false;
            _status.Text = "Logging in...";
            try
            {
                await session.LoginAsync(_user.Text.Trim(), _pass.Text);
                _pass.Text = "";
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                _status.Text = "Login failed: " + ex.Message;
                _ok.Enabled = true;
            }
        };
    }
}

/// <summary>The game's achievements (badge, title, description, points, unlock state, progress) and leaderboards.</summary>
sealed class AchievementsForm : Form
{
    readonly AchievementSession _session;
    readonly ListView _ach = new() { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly ListView _lb = new() { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly ImageList _icons = new() { ColorDepth = ColorDepth.Depth32Bit };
    readonly Label _header = new() { Dock = DockStyle.Top, AutoSize = false, Height = 40, Padding = new Padding(6), TextAlign = ContentAlignment.MiddleLeft };
    readonly HttpClient _http = new();
    readonly HashSet<string> _loading = new();
    readonly List<Bitmap> _badges = new(); // the ImageList keeps (and never disposes) the images added to it
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    public AchievementsForm(AchievementSession session, string userAgent)
    {
        _session = session;
        Text = "RetroAchievements";
        Size = new Size(720, 560);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
        _http.Timeout = TimeSpan.FromSeconds(20);
        _icons.ImageSize = new Size(48, 48);
        _ach.SmallImageList = _icons;
        _ach.Columns.Add("Achievement", 220); _ach.Columns.Add("Description", 280); _ach.Columns.Add("Points", 50); _ach.Columns.Add("Status", 120);
        _lb.Columns.Add("Leaderboard", 220); _lb.Columns.Add("Description", 330); _lb.Columns.Add("Current attempt", 120);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var t1 = new TabPage("Achievements"); t1.Controls.Add(_ach);
        var t2 = new TabPage("Leaderboards"); t2.Controls.Add(_lb);
        tabs.TabPages.Add(t1); tabs.TabPages.Add(t2);
        Controls.Add(tabs);
        Controls.Add(_header);
        Theme.Apply(this);
        this.AutoScale96();
        RefreshLists();
        _timer.Tick += (_, _) => RefreshProgress();
        _timer.Start();
        FormClosed += (_, _) =>
        {
            _timer.Stop(); _timer.Dispose(); _http.Dispose();
            _ach.SmallImageList = null; _icons.Dispose();
            foreach (var b in _badges) b.Dispose();
            _badges.Clear();
        };
    }

    public void RefreshLists()
    {
        var list = _session.GetAchievements();
        int unlocked = list.Count(a => a.Unlocked), pts = list.Where(a => a.Unlocked).Sum(a => a.Info.Points), total = list.Sum(a => a.Info.Points);
        _header.Text = !_session.IsLoggedIn ? "Not logged in (Tools > RetroAchievements > Log in)"
            : _session.GameTitle.Length == 0 ? (_session.RomHash.Length > 0 ? "No achievements for this ROM (hash " + _session.RomHash + ")" : "No game loaded")
            : $"{_session.GameTitle} - {unlocked} of {list.Count} unlocked ({pts} of {total} points) - {(_session.HardcoreEnabled ? "HARDCORE" : "softcore")}" +
              (_session.PendingSubmissions > 0 ? $" - {_session.PendingSubmissions} waiting to be sent" : "");

        _ach.BeginUpdate();
        _ach.Items.Clear();
        foreach (var a in list.OrderBy(a => a.Unlocked ? 1 : 0))
        {
            string url = a.Unlocked ? a.Info.BadgeUrl : a.Info.BadgeLockedUrl;
            var it = new ListViewItem(a.Info.Title) { ImageKey = url, Tag = a };
            it.SubItems.Add(a.Info.Description);
            it.SubItems.Add(a.Info.Points.ToString(CultureInfo.InvariantCulture));
            it.SubItems.Add(Status(a));
            if (!a.Unlocked) it.ForeColor = Theme.Dim;
            _ach.Items.Add(it);
            LoadBadge(url);
        }
        _ach.EndUpdate();

        _lb.BeginUpdate();
        _lb.Items.Clear();
        foreach (var l in _session.GetLeaderboards())
        {
            var it = new ListViewItem(l.Info.Title);
            it.SubItems.Add(l.Info.Description);
            it.SubItems.Add(l.Unsupported ? "unsupported" : l.Tracker ?? (_session.HardcoreEnabled ? "" : "hardcore only"));
            _lb.Items.Add(it);
        }
        _lb.EndUpdate();
    }

    static string Status(RaAchievementView a) =>
        a.Unsupported ? "Unsupported" :
        a.UnlockedHardcore ? "Unlocked (hardcore)" :
        a.Unlocked ? "Unlocked" :
        a.UnlockedSoftcore ? "Softcore only" :
        a.Progress.Length > 0 ? a.Progress : "Locked";

    void RefreshProgress()
    {
        var byId = _session.GetAchievements().ToDictionary(a => a.Info.Id);
        foreach (ListViewItem it in _ach.Items)
            if (it.Tag is RaAchievementView old && byId.TryGetValue(old.Info.Id, out var now))
            {
                string s = Status(now);
                if (it.SubItems[3].Text != s) it.SubItems[3].Text = s;
            }
        var lbs = _session.GetLeaderboards();
        for (int i = 0; i < Math.Min(lbs.Count, _lb.Items.Count); i++)
        {
            string s = lbs[i].Unsupported ? "unsupported" : lbs[i].Tracker ?? (_session.HardcoreEnabled ? "" : "hardcore only");
            if (_lb.Items[i].SubItems[2].Text != s) _lb.Items[i].SubItems[2].Text = s;
        }
    }

    /// <summary>Badge images are cached on disk (Settings.AchievementsDir/badges) and fetched once from media.retroachievements.org.</summary>
    async void LoadBadge(string url)
    {
        if (url.Length == 0 || _icons.Images.ContainsKey(url) || !_loading.Add(url)) return;
        try
        {
            string dir = Path.Combine(Settings.AchievementsDir, "badges");
            string file = Path.Combine(dir, Path.GetFileName(new Uri(url).LocalPath));
            byte[] data;
            if (File.Exists(file)) data = await File.ReadAllBytesAsync(file);
            else
            {
                data = await _http.GetByteArrayAsync(url);
                Directory.CreateDirectory(dir);
                await File.WriteAllBytesAsync(file, data);
            }
            if (IsDisposed) return;
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms);
            var copy = new Bitmap(img); // a copy: GDI+ images need their stream for their whole life
            _badges.Add(copy);
            _icons.Images.Add(url, copy);
            _ach.Invalidate();
        }
        catch { /* offline: no badge */ }
    }
}
