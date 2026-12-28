using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NesCore.Achievements;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Tools &gt; RetroAchievements &gt; Achievements &amp; leaderboards, as the Windows app's AchievementsForm: the logged-in user
/// (picture, name, mode, points; Profile, Switch user, Log in / out), the game line with its page link, and the game's
/// achievements (badge, title, description, points, status) and leaderboards (current attempt). Double-click, Enter or the
/// context menu opens a row's page on RetroAchievements.org. The texts are the shared <see cref="AchievementTexts"/>.
/// </summary>
sealed class AchievementsWindow : Window
{
    readonly AchievementSession _session;
    readonly RaImageCache _badgeCache, _avatarCache;
    readonly ListBox _ach = new(), _lb = new();
    readonly TabControl _tabs = new();
    readonly Image _avatar = new() { Width = 48, Height = 48, Margin = new Thickness(0, 0, 8, 0) };
    readonly TextBlock _user = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _game = new() { Foreground = B(Brand.Dim), TextWrapping = TextWrapping.Wrap };
    readonly Button _profile = new() { Content = "Profile" }, _gamePage = new() { Content = "Game page" };
    readonly Button _switch = new() { Content = "Switch user…" }, _logInOut = new() { Content = "Log out" };
    readonly Dictionary<string, Bitmap?> _badges = [];
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    Bitmap? _avatarImage;
    string? _avatarFor;

    /// <summary>Tests: receives the links that would open in the browser (nothing is started).</summary>
    internal static Func<string, bool>? OpenOverride;

    public AchievementsWindow(AchievementSession session, RaImageCache badges, RaImageCache avatars, Action login, Action logout, Action switchUser)
    {
        _session = session;
        _badgeCache = badges;
        _avatarCache = avatars;
        Title = "RetroAchievements";
        Width = 780;
        Height = 580;
        Background = B(Brand.Night);
        ToolTip.SetTip(_profile, "Your profile page on RetroAchievements.org.");
        ToolTip.SetTip(_gamePage, "This game's page on RetroAchievements.org.");
        ToolTip.SetTip(_switch, AchievementTexts.SwitchTip);
        ToolTip.SetTip(_logInOut, AchievementTexts.LogInOutTip);
        _profile.Click += (_, _) => OpenLink(_session.ProfileUrl);
        _gamePage.Click += (_, _) => OpenLink(RaLinks.Game(_session.GameId));
        _switch.Click += (_, _) => switchUser();
        _logInOut.Click += (_, _) => { if (_session.IsLoggedIn) logout(); else login(); };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(_profile);
        actions.Children.Add(_switch);
        actions.Children.Add(_logInOut);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(10, 10, 10, 6) };
        Grid.SetRowSpan(_avatar, 2);
        head.Children.Add(_avatar);
        Grid.SetColumn(_user, 1);
        head.Children.Add(_user);
        Grid.SetColumn(actions, 2);
        head.Children.Add(actions);
        Grid.SetColumn(_game, 1);
        Grid.SetRow(_game, 1);
        head.Children.Add(_game);
        Grid.SetColumn(_gamePage, 2);
        Grid.SetRow(_gamePage, 1);
        _gamePage.HorizontalAlignment = HorizontalAlignment.Right;
        _gamePage.Margin = new Thickness(0, 4, 0, 0);
        head.Children.Add(_gamePage);

        foreach (var list in new[] { _ach, _lb })
        {
            list.DoubleTapped += (_, _) => OpenSelected(list);
            list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { OpenSelected(list); e.Handled = true; } };
            var open = new MenuItem { Header = "_Open on RetroAchievements.org" };
            open.Click += (_, _) => OpenSelected(list);
            list.ContextMenu = new ContextMenu { Items = { open } };
            list.ContextMenu.Opening += (_, e) => e.Cancel = AchievementTexts.LinkFor(list.SelectedItem is Control c ? c.Tag : null) == null;
        }
        _tabs.Items.Add(new TabItem { Header = "Achievements", Content = Columns(_ach, ["Achievement", "Description", "Points", "Status"], [220, 280, 60, 170], AchievementTexts.AchievementColumnTips) });
        _tabs.Items.Add(new TabItem { Header = "Leaderboards", Content = Columns(_lb, ["Leaderboard", "Description", "Current attempt"], [220, 330, 160], AchievementTexts.LeaderboardColumnTips) });
        var hint = new TextBlock { Text = AchievementTexts.ListHint, Foreground = B(Brand.Dim), Margin = new Thickness(10, 4, 10, 8), TextWrapping = TextWrapping.Wrap };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(hint);
        root.Children.Add(_tabs);
        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        RefreshLists();
        _timer.Tick += (_, _) => RefreshProgress();
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            foreach (var b in _badges.Values) b?.Dispose();
            _badges.Clear();
            _avatar.Source = null;
            _avatarImage?.Dispose();
        };
    }

    static SolidColorBrush B(uint c) => new(Color.FromUInt32(c));

    /// <summary>A list under a row of column headings (each with its tip); the rows are grids of the same widths.</summary>
    static DockPanel Columns(ListBox list, string[] heads, int[] widths, string[] tips)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 6, 0, 4) };
        for (int i = 0; i < heads.Length; i++)
        {
            var t = new TextBlock { Text = heads[i], Width = widths[i] + (i == 0 ? 40 : 0), FontWeight = FontWeight.SemiBold, Foreground = B(Brand.Dim) };
            ToolTip.SetTip(t, tips[i]);
            header.Children.Add(t);
        }
        var d = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        d.Children.Add(header);
        d.Children.Add(list);
        list.Tag = widths;
        return d;
    }

    Grid Row(ListBox list, object tag, IBrush fg, Control? icon, params string[] cells)
    {
        var widths = (int[])list.Tag!;
        var g = new Grid { Tag = tag };
        if (icon != null) { g.ColumnDefinitions.Add(new ColumnDefinition(40, GridUnitType.Pixel)); g.Children.Add(icon); }
        for (int i = 0; i < cells.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(widths[i], GridUnitType.Pixel));
            var t = new TextBlock { Text = cells[i], Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            if (i == 1) ToolTip.SetTip(t, cells[i].Length > 0 && cells[i].EndsWith('.') ? cells[i] : null);
            Grid.SetColumn(t, i + (icon != null ? 1 : 0));
            g.Children.Add(t);
        }
        return g;
    }

    internal TabControl Tabs => _tabs;
    internal ListBox AchievementList => _ach;
    internal ListBox LeaderboardList => _lb;
    internal string UserText => _user.Text ?? "";
    internal string GameText => _game.Text ?? "";
    internal bool HasAvatar => _avatar.Source != null;
    internal int BadgesShown => _ach.Items.OfType<Grid>().Count(g => g.Children.OfType<Image>().Any(i => i.Source != null));
    internal bool ProfileShown => _profile.IsVisible;
    internal bool GamePageShown => _gamePage.IsVisible;
    internal string LogInOutText => _logInOut.Content as string ?? "";
    internal Button LogInOutButton => _logInOut;

    /// <summary>Opens one of the fixed RetroAchievements.org page forms (<see cref="RaLinks.IsSiteLink"/>) in the browser; anything
    /// else is refused.</summary>
    internal bool OpenLink(string? url)
    {
        if (!RaLinks.IsSiteLink(url)) return false;
        if (OpenOverride is { } o) return o(url!);
        _ = Launcher.LaunchUriAsync(new Uri(url!));
        return true;
    }

    internal bool OpenSelected(ListBox list) => OpenLink(AchievementTexts.LinkFor(list.SelectedItem is Control c ? c.Tag : null));

    public void RefreshLists()
    {
        var list = _session.GetAchievements();
        bool on = _session.IsLoggedIn;
        _user.Text = AchievementTexts.UserLine(_session);
        _game.Text = AchievementTexts.GameLine(_session, list);
        _profile.IsVisible = _switch.IsVisible = on;
        _logInOut.Content = on ? "Log out" : "Log in…";
        _gamePage.IsVisible = _session.GameId != 0;
        LoadAvatar();
        _ach.Items.Clear();
        foreach (var a in list.OrderBy(a => a.Unlocked ? 1 : 0))
        {
            string url = a.Unlocked ? a.Info.BadgeUrl : a.Info.BadgeLockedUrl;
            var badge = new Image { Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Left };
            var row = Row(_ach, a, B(a.Unlocked ? Brand.Ink : Brand.Dim), badge, a.Info.Title, a.Info.Description,
                a.Info.Points.ToString(System.Globalization.CultureInfo.InvariantCulture), AchievementTexts.Status(a));
            _ach.Items.Add(row);
            LoadBadge(url, badge);
        }
        _lb.Items.Clear();
        foreach (var l in _session.GetLeaderboards())
            _lb.Items.Add(Row(_lb, l, B(Brand.Ink), null, l.Info.Title, l.Info.Description, AchievementTexts.Status(l, _session.HardcoreEnabled)));
    }

    void RefreshProgress()
    {
        var byId = _session.GetAchievements().ToDictionary(a => a.Info.Id);
        foreach (var g in _ach.Items.OfType<Grid>())
            if (g.Tag is RaAchievementView old && byId.TryGetValue(old.Info.Id, out var now) && g.Children[^1] is TextBlock t)
                t.Text = AchievementTexts.Status(now);
        var lbs = _session.GetLeaderboards();
        var rows = _lb.Items.OfType<Grid>().ToList();
        for (int i = 0; i < Math.Min(lbs.Count, rows.Count); i++)
            if (rows[i].Children[^1] is TextBlock t) t.Text = AchievementTexts.Status(lbs[i], _session.HardcoreEnabled);
    }

    static Bitmap? Decode(byte[]? data)
    {
        if (data == null) return null;
        try
        {
            using var ms = new MemoryStream(data);
            return new Bitmap(ms);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { return null; } // not an image: none
    }

    /// <summary>The user's picture (media.retroachievements.org, cached a day); none when offline or the user has none.</summary>
    async void LoadAvatar()
    {
        string? url = _session.IsLoggedIn ? _session.AvatarUrl : null;
        if (url == _avatarFor) return;
        _avatarFor = url;
        _avatar.Source = null;
        _avatarImage?.Dispose();
        _avatarImage = null;
        if (url == null) return;
        var data = await _avatarCache.GetBytesAsync(url).ConfigureAwait(true);
        if (url != _avatarFor) return;
        _avatarImage = Decode(data);
        _avatar.Source = _avatarImage;
    }

    /// <summary>Badges come from the shared cache (Settings.AchievementsDir/badges), fetched once from media.retroachievements.org.</summary>
    async void LoadBadge(string url, Image into)
    {
        if (url.Length == 0) return;
        if (_badges.TryGetValue(url, out var have)) { into.Source = have; return; }
        _badges[url] = null;
        var bmp = Decode(await _badgeCache.GetBytesAsync(url).ConfigureAwait(true));
        _badges[url] = bmp;
        into.Source = bmp;
        foreach (var g in _ach.Items.OfType<Grid>())
            if (g.Tag is RaAchievementView a && (a.Unlocked ? a.Info.BadgeUrl : a.Info.BadgeLockedUrl) == url && g.Children[0] is Image i) i.Source = bmp;
    }
}

/// <summary>The RetroAchievements login (user name and password; only the token the server answers with is kept).</summary>
sealed class RaLoginWindow : Window
{
    readonly TextBox _user = new() { Width = 240 }, _pass = new() { Width = 240, PasswordChar = '•' };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
    readonly Button _ok = new() { Content = "Log in", IsDefault = true, MinWidth = 80 };
    readonly AchievementSession _session;

    public RaLoginWindow(AchievementSession session, string user)
    {
        _session = session;
        Title = "RetroAchievements login";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _user.Text = user;
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ToolTip.SetTip(_ok, "Log in to retroachievements.org with this name and password.");
        ToolTip.SetTip(cancel, "Close without logging in.");
        cancel.Click += (_, _) => Close(false);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 0, 0, 4) };
        void Put(Control c, int col, int row) { Grid.SetColumn(c, col); Grid.SetRow(c, row); c.Margin = new Thickness(0, 0, 10, 6); grid.Children.Add(c); }
        Put(new TextBlock { Text = "Username", VerticalAlignment = VerticalAlignment.Center }, 0, 0);
        Put(_user, 1, 0);
        Put(new TextBlock { Text = "Password", VerticalAlignment = VerticalAlignment.Center }, 0, 1);
        Put(_pass, 1, 1);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = AchievementTexts.LoginNote, TextWrapping = TextWrapping.Wrap, MaxWidth = 380, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) });
        panel.Children.Add(_status);
        panel.Children.Add(buttons);
        Content = panel;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(false); e.Handled = true; } };
        Opened += (_, _) => { if (string.IsNullOrEmpty(_user.Text)) _user.Focus(); else _pass.Focus(); };
        _ok.Click += async (_, _) => await LogIn().ConfigureAwait(true);
    }

    internal TextBox UserBox => _user;
    internal TextBox PasswordBox => _pass;
    internal string StatusText => _status.Text ?? "";

    internal async Task LogIn()
    {
        string user = (_user.Text ?? "").Trim(), pass = _pass.Text ?? "";
        if (user.Length == 0 || pass.Length == 0) { _status.Text = "Enter your username and password."; return; }
        _ok.IsEnabled = false;
        _status.Text = "Logging in…";
        try
        {
            await _session.LoginAsync(user, pass).ConfigureAwait(true);
            _pass.Text = "";
            Close(true);
        }
        catch (Exception e) when (e is RaApiException or HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            _status.Text = "Login failed: " + e.Message;
            _ok.IsEnabled = true;
        }
    }
}
