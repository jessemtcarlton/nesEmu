using NesCore.Achievements;
using System.Globalization;

namespace NesEmu;

// Tools > RetroAchievements: the logged-in user (log out, switch user, profile), hardcore mode, the achievement / leaderboard
// window, and where popups go (Windows notifications, the game window, or both).
public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer _raTimer = new() { Interval = 100 };
    readonly ToolStripMenuItem _raMenu = new("Retro&Achievements"), _raUser = new("Not logged in") { Enabled = false };
    readonly ToolStripMenuItem _raLogin = new("&Log in…"), _raSwitch = new("&Switch user…"), _raProfile = new("Your &profile on RetroAchievements.org");
    readonly ToolStripMenuItem _raGamePage = new("&Game page on RetroAchievements.org");
    readonly ToolStripMenuItem _raHardcore = new("&Hardcore mode"), _raSound = new("Unlock &sound") { CheckOnClick = true };
    readonly ToolStripMenuItem[] _raNotifyItems =
        [new("&Windows notifications"), new("In the &game window"), new("&Both")];
    readonly ToolStripMenuItem _raUnregister = new("&Remove Windows notification registration");
    AchievementsForm? _raForm;
    RaImageCache? _raBadges, _raAvatars;
    string _raHudKey = "";
    bool _raToastRegistered, _raToastFailed;

    /// <summary>User-Agent for RetroAchievements: product/version (numeric, rising with each release) + OS + runtime version.</summary>
    internal static string RaUserAgent()
    {
        var v = typeof(MainForm).Assembly.GetName().Version ?? new Version(1, 0);
        string os = $"Windows {Environment.OSVersion.Version.Major}.{Environment.OSVersion.Version.Minor}.{Environment.OSVersion.Version.Build}";
        return RaApi.BuildUserAgent("BeamRacer", $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}", os);
    }

    ToolStripMenuItem BuildAchievementsMenu()
    {
        var ra = _raMenu;
        ra.DropDownItems.Add(_raUser);
        _raLogin.Click += (_, _) => { if (Host.Achievements?.IsLoggedIn == true) RaLogout(); else RaLogin(); };
        ra.DropDownItems.Add(_raLogin);
        _raSwitch.ToolTipText = "Log out and log in as someone else; unsent unlocks stay with the user who earned them.";
        _raSwitch.Click += (_, _) => { RaLogout(); RaLogin(); };
        ra.DropDownItems.Add(_raSwitch);
        _raProfile.Click += (_, _) => AchievementsForm.OpenLink(Host.Achievements?.ProfileUrl);
        ra.DropDownItems.Add(_raProfile);
        _raGamePage.Click += (_, _) => AchievementsForm.OpenLink(RaLinks.Game(Host.Achievements?.GameId ?? 0));
        ra.DropDownItems.Add(_raGamePage);
        ra.DropDownItems.Add(new ToolStripSeparator());
        _raHardcore.ToolTipText = "Unlocks count as hardcore. It turns off loading states, rewind, cheats and the debugger.";
        _raHardcore.Click += (_, _) => RaToggleHardcore();
        ra.DropDownItems.Add(_raHardcore);
        _raSound.Checked = _settings.RaSound;
        _raSound.Click += (_, _) => { _settings.RaSound = _raSound.Checked; _settings.Save(); };
        ra.DropDownItems.Add(_raSound);
        var notify = new ToolStripMenuItem("&Notifications");
        for (int i = 0; i < _raNotifyItems.Length; i++)
        {
            int mode = i;
            _raNotifyItems[i].Click += (_, _) => RaSetNotify(mode);
            notify.DropDownItems.Add(_raNotifyItems[i]);
        }
        _raNotifyItems[0].ToolTipText = "Unlocks as Windows notifications; progress stays in the game window.";
        notify.DropDownItems.Add(new ToolStripSeparator());
        _raUnregister.ToolTipText = "Remove what Windows notifications registered; popups then show in the game window.";
        _raUnregister.Click += (_, _) => RaRemoveToastRegistration();
        notify.DropDownItems.Add(_raUnregister);
        notify.DropDownOpening += (_, _) =>
        {
            bool registered = SafeIsRegistered();
            _raUnregister.Enabled = registered;
            _raUnregister.Text = "&Remove Windows notification registration" + (registered ? "" : " - nothing registered");
        };
        ra.DropDownItems.Add(notify);
        ra.DropDownItems.Add(new ToolStripSeparator());
        ra.DropDownItems.Add(new ToolStripMenuItem("&Achievements && leaderboards…", null, (_, _) => ShowAchievements()));
        ra.DropDownOpening += (_, _) => RaUpdateMenu();
        return ra;
    }

    void InitAchievements()
    {
        var session = new AchievementSession(new RaApi(RaApi.DefaultUrl, RaUserAgent()), Path.Combine(Settings.AchievementsDir, "pending.json"));
        session.HardcoreEnabled = _settings.RaHardcore;
        Host.InitAchievements(session);
        _raBadges = new RaImageCache(Path.Combine(Settings.AchievementsDir, "badges"), RaUserAgent());
        _raAvatars = new RaImageCache(Path.Combine(Settings.AchievementsDir, "avatars"), RaUserAgent(), TimeSpan.FromDays(1));
        session.Changed += () => BeginInvokeSafe(() => { RaUpdateMenu(); _raForm?.RefreshLists(); });
        // a logout (from the menu, the window, or the server refusing the token): the stored token goes too
        session.LoggedOut += _ => BeginInvokeSafe(() =>
        {
            if (_settings.RaToken.Length == 0) return;
            _settings.RaToken = "";
            _settings.Save();
        });
        Host.ShowAchievementOnScreen = RaOnScreen;
        Host.AchievementNotification += n =>
        {
            if (n.Kind is RaNotificationKind.Unlocked or RaNotificationKind.Mastered && _settings.RaSound)
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            if (n.Kind is RaNotificationKind.Error or RaNotificationKind.Info) BeginInvokeSafe(() => _statusLabel.Text = n.Title + ": " + n.Text);
            if (RaWantsToast(n)) BeginInvokeSafe(() => _ = RaToastAsync(n));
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
        FormClosed += (_, _) => { _raTimer.Stop(); session.Dispose(); _raBadges?.Dispose(); _raAvatars?.Dispose(); };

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

    /// <summary>"Tester - hardcore - 1234 points (56 softcore)", or "Not logged in".</summary>
    internal static string RaUserLine(AchievementSession? s)
    {
        if (s?.IsLoggedIn != true) return "Not logged in";
        string pts = s.Score.ToString("N0", CultureInfo.CurrentCulture) + " points" +
                     (s.SoftcoreScore > 0 ? $" ({s.SoftcoreScore.ToString("N0", CultureInfo.CurrentCulture)} softcore)" : "");
        return $"{s.User} - {(s.HardcoreEnabled ? "hardcore" : "softcore")} - {pts}";
    }

    void RaUpdateMenu()
    {
        var s = Host.Achievements;
        bool on = s?.IsLoggedIn == true;
        _raMenu.Text = on ? "Retro&Achievements: " + s!.User!.Replace("&", "&&", StringComparison.Ordinal) : "Retro&Achievements";
        _raUser.Text = on ? "Logged in as " + RaUserLine(s).Replace("&", "&&", StringComparison.Ordinal) : "Not logged in";
        _raLogin.Text = on ? "&Log out" : "&Log in…";
        _raSwitch.Visible = _raProfile.Visible = on;
        _raGamePage.Visible = (s?.GameId ?? 0) != 0;
        _raHardcore.Checked = _settings.RaHardcore;
        for (int i = 0; i < _raNotifyItems.Length; i++) _raNotifyItems[i].Checked = _settings.RaNotify == i;
        RefreshHardcoreMarks();
    }

    // The items hardcore mode turns off: disabled while it is on, with the reason in the label, and enabled again when it is off
    // (the enabled state they had is kept). Keyed by item; the value is the state before hardcore disabled it, or null.
    readonly Dictionary<ToolStripMenuItem, bool?> _hardcoreItems = new();

    void MarkHardcoreOff(params ToolStripMenuItem[] items)
    {
        foreach (var it in items) _hardcoreItems.TryAdd(it, null);
    }

    void RefreshHardcoreMarks() => ApplyHardcoreMarks(HardcoreHostOn);

    bool _hardcoreMarksOn;

    /// <summary>Hardcore mode is on: the host's state, which the marks mirror (refreshed on every menu opening and RetroAchievements
    /// update). Either one refuses the features it turns off.</summary>
    bool HardcoreRulesOn => HardcoreHostOn || _hardcoreMarksOn;

    /// <summary>The host's hardcore state (the selftest sets it to drive the marks without a RetroAchievements login).</summary>
    internal bool? HardcoreForTest;
    bool HardcoreHostOn => HardcoreForTest ?? Host.Hardcore;
    internal bool HardcoreMarksAreOn => _hardcoreMarksOn;

    // selftest hooks: the shortcut and menu paths as the user reaches them
    internal bool PressCmdKeyForTest(Keys key) { var m = Message.Create(IntPtr.Zero, 0x100, IntPtr.Zero, IntPtr.Zero); return ProcessCmdKey(ref m, key); }
    internal void ToggleSlowMoForTest() => ToggleSlowMo();
    internal void StatusTextClearForTest() => _statusLabel.Text = "";
    internal ToolStripItemCollection MenuRootsForTest => _menu.Items;

    /// <summary>True when the item is marked and the marks are on (its Enabled is then false).</summary>
    bool HardcoreMarkedOn(ToolStripMenuItem it) => _hardcoreMarksOn && _hardcoreItems.ContainsKey(it);

    /// <summary>A shortcut of a marked item that this system's menus show is refused with the item's name while hardcore mode is on.</summary>
    bool HardcoreShortcutRefused(Keys keyData)
    {
        var item = _hardcoreItems.Keys.FirstOrDefault(it => it.ShortcutKeys == keyData && SystemRuleShows(it));
        if (item == null) return false;
        string text = item.Text ?? "";
        if (text.EndsWith(HardcoreRules.MenuSuffix, StringComparison.Ordinal)) text = text[..^HardcoreRules.MenuSuffix.Length];
        return HardcoreBlocked(text.Replace("&", "", StringComparison.Ordinal).Replace("…", "", StringComparison.Ordinal));
    }

    /// <summary>Disables or enables the marked items, with or without the reason in their labels (also the selftest's way in).</summary>
    internal void ApplyHardcoreMarks(bool on)
    {
        _hardcoreMarksOn = on;
        foreach (var it in _hardcoreItems.Keys.ToList())
        {
            bool? was = _hardcoreItems[it];
            // the label is read from the item each time (the Rewind item's label changes with its hotkey)
            string text = it.Text ?? "";
            string label = text.EndsWith(HardcoreRules.MenuSuffix, StringComparison.Ordinal) ? text[..^HardcoreRules.MenuSuffix.Length] : text;
            if (on)
            {
                _hardcoreItems[it] = was ?? (SystemRuleShows(it) ? it.Enabled : true); // a hidden item's Enabled is the system rule's false
                it.Enabled = false;
                it.Text = label + HardcoreRules.MenuSuffix;
            }
            else if (was is { } wasEnabled)
            {
                it.Enabled = wasEnabled && SystemRuleShows(it); // a hidden item stays off (its shortcut would still fire)
                it.Text = label;
                _hardcoreItems[it] = null;
            }
        }
    }

    /// <summary>The marked items and their state (selftest): each item, its label, and whether it is enabled.</summary>
    internal IEnumerable<(ToolStripMenuItem Item, string Text, bool Enabled)> HardcoreMarks() =>
        _hardcoreItems.Keys.Select(it => (it, it.Text ?? "", it.Enabled));

    void RaLogout()
    {
        var s = Host.Achievements;
        if (s == null || !s.IsLoggedIn) return;
        s.Logout(); // LoggedOut clears the stored token
        _settings.RaToken = "";
        _settings.Save();
        _statusLabel.Text = "Logged out of RetroAchievements";
        RaUpdateMenu();
    }

    void RaLogin()
    {
        var s = Host.Achievements;
        if (s == null || s.IsLoggedIn) return;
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
                HardcoreRules.Caption + " Unsaved progress is lost.\n\nContinue?",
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

    // ------------------------------------------------------------------ where popups go

    /// <summary>Popups that become Windows notifications: what the player earned and the game summary. Progress and leaderboard
    /// attempts are moment-to-moment and stay in the game window, as do status and error lines.</summary>
    static bool RaToastKind(RaNotification n) =>
        n.Kind is RaNotificationKind.Unlocked or RaNotificationKind.Mastered or RaNotificationKind.LeaderboardSubmitted or RaNotificationKind.GameLoaded;

    /// <summary>Test runs never write the registry or show toasts; otherwise the setting decides.</summary>
    bool RaWantsToast(RaNotification n) => RaToastKind(n) && _settings.RaNotify != Settings.RaNotifyInGame && !_raToastFailed && !_settings.NoSave;

    /// <summary>EmulatorHost.ShowAchievementOnScreen: in the game window unless it went to Windows instead. While Windows holds
    /// notifications back (full-screen game, Do not disturb) the popup is shown in the game window as well.</summary>
    bool RaOnScreen(RaNotification n) => !RaWantsToast(n) || _settings.RaNotify == Settings.RaNotifyBoth || !WindowsToasts.AcceptsNotifications();

    async Task RaToastAsync(RaNotification n)
    {
        string? badge = null;
        if (n.BadgeUrl != null && _raBadges != null)
        {
            try { badge = await _raBadges.GetFileAsync(n.BadgeUrl).WaitAsync(TimeSpan.FromSeconds(4)); }
            catch (TimeoutException) { /* slow network: the toast goes without its picture */ }
        }
        if (IsDisposed) return;
        string? error = RaEnsureToastRegistration();
        error ??= WindowsToasts.Show(WindowsToasts.AppId, WindowsToasts.BuildXml(n, badge));
        if (error == null) return;
        // no toasts here (old Windows, notifications off, policy): this popup and the rest go to the game window; say so once
        Host.AddAchievementPopup(n);
        if (_raToastFailed) return;
        _raToastFailed = true;
        System.Diagnostics.Debug.WriteLine("RetroAchievements: Windows notifications unavailable: " + error);
        _statusLabel.Text = "Windows notifications unavailable (" + error + "); achievements show in the game window";
    }

    /// <summary>Registers the AppUserModelID once per run (and again if the icon moved with a portable copy). Null on success.</summary>
    string? RaEnsureToastRegistration()
    {
        if (_raToastRegistered) return null;
        try
        {
            string icon = Path.Combine(Settings.AchievementsDir, "toast-icon.png");
            if (!File.Exists(icon)) WindowsToasts.WriteIcon(icon);
            WindowsToasts.Register(WindowsToasts.AppId, "BeamRacer", icon);
            _raToastRegistered = true;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return "registration failed: " + e.Message;
        }
    }

    void RaSetNotify(int mode)
    {
        _settings.RaNotify = Math.Clamp(mode, 0, 2);
        _settings.Save();
        _raToastFailed = false; // try Windows again (the user may have turned notifications back on)
        if (mode == Settings.RaNotifyInGame && SafeIsRegistered()) RaRemoveToastRegistration();
        RaUpdateMenu();
    }

    /// <summary>Deletes BeamRacer's toast registration (and its notifications); popups go to the game window from now on.</summary>
    void RaRemoveToastRegistration()
    {
        try
        {
            WindowsToasts.Unregister(WindowsToasts.AppId);
            File.Delete(Path.Combine(Settings.AchievementsDir, "toast-icon.png"));
            _statusLabel.Text = "Windows notification registration removed; achievements show in the game window";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _statusLabel.Text = "Could not remove the Windows notification registration: " + e.Message;
        }
        _raToastRegistered = false;
        if (_settings.RaNotify != Settings.RaNotifyInGame) { _settings.RaNotify = Settings.RaNotifyInGame; _settings.Save(); }
        RaUpdateMenu();
    }

    static bool SafeIsRegistered()
    {
        try { return WindowsToasts.IsRegistered(WindowsToasts.AppId); }
        catch (System.Security.SecurityException) { return false; }
    }

    void ShowAchievements()
    {
        if (Host.Achievements == null) return;
        if (_raForm == null || _raForm.IsDisposed)
        {
            _raForm = new AchievementsForm(Host.Achievements, _raBadges!, _raAvatars!, RaLogin, RaLogout, () => { RaLogout(); RaLogin(); }) { Owner = this };
            _raForm.Location = new Point(Left + this.Px(40), Top + this.Px(40));
            _raForm.Show();
        }
        else _raForm.Activate();
    }

    /// <summary>Tool windows RetroAchievements hardcore mode forbids: refuse with a status message.</summary>
    bool HardcoreBlocked(string what)
    {
        if (!HardcoreRulesOn) return false;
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
        t.Controls.Add(new Label { Text = "Username", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0); t.Controls.Add(_user, 1, 0);
        t.Controls.Add(new Label { Text = "Password", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1); t.Controls.Add(_pass, 1, 1);
        var note = new Label { AutoSize = true, MaximumSize = new Size(360, 0), Text = "Your password is sent once to retroachievements.org to get a login token; only the token is saved." };
        t.Controls.Add(note, 0, 2); t.SetColumnSpan(note, 2);
        t.Controls.Add(_status, 0, 3); t.SetColumnSpan(_status, 2);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel); buttons.Controls.Add(_ok);
        t.Controls.Add(buttons, 0, 4); t.SetColumnSpan(buttons, 2);
        Controls.Add(t);
        AcceptButton = _ok; CancelButton = cancel;
        Tips.Of(this).SetToolTip(_ok, "Log in to retroachievements.org with this name and password.");
        Tips.Of(this).SetToolTip(cancel, "Close without logging in.");
        Theme.Apply(this);
        this.AutoScale96();
        _ok.Click += async (_, _) =>
        {
            if (_user.Text.Trim().Length == 0 || _pass.Text.Length == 0) { _status.Text = "Enter your username and password."; return; }
            _ok.Enabled = false;
            _status.Text = "Logging in…";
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

/// <summary>The logged-in user (picture, name, mode, points; profile, switch user, log out) and the game's achievements (badge,
/// title, description, points, unlock state, progress) and leaderboards. Double-click, Enter or the context menu opens an
/// achievement's or leaderboard's page on RetroAchievements.org.</summary>
sealed class AchievementsForm : Form
{
    readonly AchievementSession _session;
    readonly RaImageCache _badgeCache, _avatarCache;
    readonly ListView _ach = new() { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, MultiSelect = false };
    readonly ListView _lb = new() { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, MultiSelect = false };
    readonly ImageList _icons = new() { ColorDepth = ColorDepth.Depth32Bit };
    readonly PictureBox _avatar = new() { SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48), Margin = new Padding(0, 0, 8, 0) };
    readonly Label _user = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 0, 2) };
    readonly Label _game = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 0, 4), ForeColor = Theme.Dim };
    readonly LinkLabel _profileLink = new() { Text = "Profile", AutoSize = true, Margin = new Padding(0, 6, 8, 0) };
    readonly LinkLabel _gameLink = new() { Text = "Game page", AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 2, 0, 0) };
    readonly Button _switch = new() { Text = "Switch user…", AutoSize = true }, _logInOut = new() { Text = "Log out", AutoSize = true };
    readonly Label _hint = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 22, Padding = new Padding(6, 0, 6, 0), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Dim,
        Text = "Double-click an achievement or leaderboard (or right-click it) to open its page on RetroAchievements.org." };
    readonly ContextMenuStrip _menu = new();
    readonly HashSet<string> _loading = new();
    readonly List<Bitmap> _badges = new(); // the ImageList keeps (and never disposes) the images added to it
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    Bitmap? _avatarImage;
    string? _avatarFor;

    /// <summary>Tests: receives the links that would open in the browser (nothing is started).</summary>
    internal static Func<string, bool>? OpenOverride;

    public AchievementsForm(AchievementSession session, RaImageCache badges, RaImageCache avatars, Action login, Action logout, Action switchUser)
    {
        _session = session;
        _badgeCache = badges;
        _avatarCache = avatars;
        Text = "RetroAchievements";
        Size = new Size(760, 580);
        _icons.ImageSize = new Size(48, 48);
        _ach.SmallImageList = _icons;
        _ach.Columns.Add("Achievement", 220); _ach.Columns.Add("Description", 280); _ach.Columns.Add("Points", 64); _ach.Columns.Add("Status", 150);
        _lb.Columns.Add("Leaderboard", 220); _lb.Columns.Add("Description", 330); _lb.Columns.Add("Current attempt", 120);
        var tips = Tips.Of(this);
        Tips.Columns(_ach, tips, "The achievement; double-click or Enter opens its page on RetroAchievements.org.", "What earns it.",
            "Its points.", "Locked, unlocked (hardcore or softcore), its progress, or Unsupported (the app cannot check it).");
        Tips.Columns(_lb, tips, "The leaderboard; double-click or Enter opens its page on RetroAchievements.org.", "What it ranks.",
            "Your score in the attempt now running, while one is.");
        tips.SetToolTip(_switch, "Log out and log in as someone else; unsent unlocks stay with the user who earned them.");
        tips.SetToolTip(_logInOut, "Log in to RetroAchievements, or log out (the saved login is forgotten).");

        _user.Font = Theme.Font(FontRole.Semi, 10f);
        _avatar.BackColor = Theme.Raised;
        _profileLink.LinkClicked += (_, _) => OpenLink(_session.ProfileUrl);
        _gameLink.LinkClicked += (_, _) => OpenLink(RaLinks.Game(_session.GameId));
        _switch.Click += (_, _) => switchUser();
        _logInOut.Click += (_, _) => { if (_session.IsLoggedIn) logout(); else login(); };
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        actions.Controls.Add(_profileLink); actions.Controls.Add(_switch); actions.Controls.Add(_logInOut);
        var head = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 2, Padding = new Padding(8, 8, 8, 6) };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        head.Controls.Add(_avatar, 0, 0); head.SetRowSpan(_avatar, 2);
        head.Controls.Add(_user, 1, 0); head.Controls.Add(actions, 2, 0);
        head.Controls.Add(_game, 1, 1); head.Controls.Add(_gameLink, 2, 1);

        var open = new ToolStripMenuItem("&Open on RetroAchievements.org", null, (_, _) => OpenSelected(_menu.SourceControl as ListView));
        _menu.Items.Add(open);
        _menu.Opening += (_, e) => e.Cancel = LinkFor(_menu.SourceControl as ListView) == null;
        foreach (var lv in new[] { _ach, _lb })
        {
            lv.ContextMenuStrip = _menu;
            lv.DoubleClick += (_, _) => OpenSelected(lv);
            lv.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { OpenSelected(lv); e.Handled = true; } };
        }

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var t1 = new TabPage("Achievements"); t1.Controls.Add(_ach);
        var t2 = new TabPage("Leaderboards"); t2.Controls.Add(_lb);
        tabs.TabPages.Add(t1); tabs.TabPages.Add(t2);
        Tabs = tabs;
        Controls.Add(tabs);
        Controls.Add(_hint);
        Controls.Add(head);
        Theme.Apply(this);
        this.AutoScale96();
        RefreshLists();
        _timer.Tick += (_, _) => RefreshProgress();
        _timer.Start();
        FormClosed += (_, _) =>
        {
            _timer.Stop(); _timer.Dispose(); _menu.Dispose();
            _ach.SmallImageList = null; _icons.Dispose();
            foreach (var b in _badges) b.Dispose();
            _badges.Clear();
            _avatar.Image = null; _avatarImage?.Dispose();
        };
    }

    internal TabControl Tabs { get; }
    internal ListView AchievementList => _ach;
    internal ListView LeaderboardList => _lb;
    internal string UserText => _user.Text;
    internal string GameText => _game.Text;
    internal bool HasAvatar => _avatar.Image != null;
    internal bool ProfileLinkShown => _profileLink.Visible;
    internal bool GameLinkShown => _gameLink.Visible;
    internal string LogInOutText => _logInOut.Text;

    /// <summary>Opens one of the fixed RetroAchievements.org page forms (<see cref="RaLinks.IsSiteLink"/>) in the default browser.
    /// Anything else is refused.</summary>
    internal static bool OpenLink(string? url)
    {
        if (!RaLinks.IsSiteLink(url)) return false;
        if (OpenOverride is { } o) return o(url!);
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url!) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    /// <summary>The page of the selected achievement or leaderboard.</summary>
    internal static string? LinkFor(ListView? lv) => lv?.SelectedItems.Count > 0 ? lv.SelectedItems[0].Tag switch
    {
        RaAchievementView a => RaLinks.Achievement(a.Info.Id),
        RaLeaderboardView l => RaLinks.Leaderboard(l.Info.Id),
        _ => null,
    } : null;

    internal static bool OpenSelected(ListView? lv) => OpenLink(LinkFor(lv));

    public void RefreshLists()
    {
        var list = _session.GetAchievements();
        int unlocked = list.Count(a => a.Unlocked), pts = list.Where(a => a.Unlocked).Sum(a => a.Info.Points), total = list.Sum(a => a.Info.Points);
        bool on = _session.IsLoggedIn;
        _user.Text = on ? MainForm.RaUserLine(_session) : "Not logged in";
        _game.Text = !on ? "Log in to see this game's achievements and to earn them."
            : _session.GameTitle.Length == 0 ? (_session.RomHash.Length > 0 ? "No achievements for this ROM (hash " + _session.RomHash + ")" : "No game loaded")
            : $"{_session.GameTitle} - {unlocked} of {list.Count} unlocked ({pts} of {total} points) - {(_session.HardcoreEnabled ? "hardcore" : "softcore")}" +
              (_session.PendingSubmissions > 0 ? $" - {_session.PendingSubmissions} waiting to be sent" : "");
        _profileLink.Visible = _switch.Visible = on;
        _logInOut.Text = on ? "Log out" : "Log in…";
        _gameLink.Visible = _session.GameId != 0;
        LoadAvatar();

        _ach.BeginUpdate();
        _ach.Items.Clear();
        foreach (var a in list.OrderBy(a => a.Unlocked ? 1 : 0))
        {
            string url = a.Unlocked ? a.Info.BadgeUrl : a.Info.BadgeLockedUrl;
            var it = new ListViewItem(a.Info.Title) { ImageKey = url, Tag = a, ToolTipText = RaLinks.Achievement(a.Info.Id) ?? "" };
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
            var it = new ListViewItem(l.Info.Title) { Tag = l };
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

    /// <summary>The user's picture (media.retroachievements.org, cached a day); none when offline or the user has none.</summary>
    async void LoadAvatar()
    {
        string? url = _session.IsLoggedIn ? _session.AvatarUrl : null;
        if (url == _avatarFor) return;
        _avatarFor = url;
        _avatar.Image = null;
        _avatarImage?.Dispose();
        _avatarImage = null;
        if (url == null) return;
        var data = await _avatarCache.GetBytesAsync(url);
        if (IsDisposed || data == null || url != _avatarFor) return;
        try
        {
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms);
            _avatarImage = new Bitmap(img); // a copy: GDI+ images need their stream for their whole life
            _avatar.Image = _avatarImage;
        }
        catch (ArgumentException) { /* not an image GDI+ can read: no picture */ }
    }

    /// <summary>Badge images come from the shared cache (Settings.AchievementsDir/badges), fetched once from media.retroachievements.org.</summary>
    async void LoadBadge(string url)
    {
        if (url.Length == 0 || _icons.Images.ContainsKey(url) || !_loading.Add(url)) return;
        var data = await _badgeCache.GetBytesAsync(url);
        if (IsDisposed || data == null) return; // offline: no badge
        try
        {
            using var ms = new MemoryStream(data);
            using var img = Image.FromStream(ms);
            var copy = new Bitmap(img); // a copy: GDI+ images need their stream for their whole life
            _badges.Add(copy);
            _icons.Images.Add(url, copy);
            _ach.Invalidate();
        }
        catch (ArgumentException) { /* not an image GDI+ can read: no badge */ }
    }
}
