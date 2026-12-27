using Android.Content.PM;
using Android.Graphics;
using Android.Views;
using NesAndroid.Debug;
using NesCore.Achievements;

namespace NesAndroid;

/// <summary>RetroAchievements: the logged-in user (picture, name, mode, points; profile, switch user, log out) and the current
/// game's achievements (badge, title, description, points, unlock state / progress) and leaderboards. Tapping (or long-pressing)
/// a row opens its page on RetroAchievements.org. Badges and the user picture are cached in FilesDir/achievements.</summary>
[Activity(Label = "Achievements", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class AchievementsActivity : Activity
{
    AchievementSession? _session;
    LinearLayout _list = null!;
    TextView _user = null!, _header = null!;
    ImageView _avatar = null!;
    Button _profile = null!, _switch = null!, _logInOut = null!, _gamePage = null!;
    RaImageCache _badgeCache = null!, _avatarCache = null!;
    readonly Dictionary<string, Bitmap?> _badges = new();
    float _d;
    Action? _changed;
    string? _avatarFor;

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _session = DebugHub.Host?.Achievements;
        _d = Resources!.DisplayMetrics!.Density;
        string dir = System.IO.Path.Combine(FilesDir!.AbsolutePath, "achievements");
        _badgeCache = new RaImageCache(System.IO.Path.Combine(dir, "badges"), MainActivity.RaUserAgent(this));
        _avatarCache = new RaImageCache(System.IO.Path.Combine(dir, "avatars"), MainActivity.RaUserAgent(this), TimeSpan.FromDays(1));
        int p8 = (int)(8 * _d);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));
        var title = UiUtil.TitleText(this, "", 22);
        title.Text = "RetroAchievements";
        root.AddView(HelpActivity.TitleRow(this, title, NesCore.Help.HelpTopics.AndroidAchievements)); // context help

        // the user: picture, name · mode · points, and what to do with the account
        var userRow = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        userRow.SetGravity(GravityFlags.CenterVertical);
        userRow.SetPadding(0, p8, 0, p8 / 2);
        _avatar = new ImageView(this);
        _avatar.SetBackgroundColor(UiUtil.Panel);
        userRow.AddView(_avatar, new LinearLayout.LayoutParams((int)(48 * _d), (int)(48 * _d)) { RightMargin = p8 });
        _user = UiUtil.Label(this, 15);
        _user.Typeface = UiUtil.Semi(this);
        userRow.AddView(_user, new LinearLayout.LayoutParams(0, -2, 1f));
        root.AddView(userRow);
        var actions = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        _profile = ActionButton("Profile (web)", () => RaAccount.Open(this, _session?.ProfileUrl));
        _switch = ActionButton("Switch user…", () =>
        {
            if (_session == null) return;
            if (_session.IsLoggedIn) RaAccount.Logout(this, _session);
            RaAccount.ShowLogin(this, _session, LoggedIn);
        });
        _logInOut = ActionButton("Log out", () =>
        {
            if (_session == null) return;
            if (_session.IsLoggedIn) RaAccount.Logout(this, _session);
            else RaAccount.ShowLogin(this, _session, LoggedIn);
        });
        foreach (var b in new[] { _profile, _switch, _logInOut })
            actions.AddView(b, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = b == _logInOut ? 0 : p8 / 2 });
        root.AddView(actions);

        _header = UiUtil.Mono(this, 12);
        _header.SetTextColor(UiUtil.Dim);
        _header.SetPadding(0, p8, 0, p8 / 2);
        root.AddView(_header);
        _gamePage = ActionButton("Game page (web)", () => RaAccount.Open(this, RaLinks.Game(_session?.GameId ?? 0)));
        root.AddView(_gamePage, new LinearLayout.LayoutParams(-2, -2) { BottomMargin = p8 });
        var hint = UiUtil.Label(this, 11);
        hint.SetTextColor(UiUtil.Dim);
        hint.Text = "Tap an achievement or leaderboard to open its page on RetroAchievements.org.";
        root.AddView(hint);
        _list = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var sv = new ScrollView(this);
        sv.AddView(_list);
        root.AddView(sv, new LinearLayout.LayoutParams(-1, 0, 1f));
        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
        Fill();
        if (_session != null) { _changed = () => RunOnUiThread(Fill); _session.Changed += _changed; }
    }

    Button ActionButton(string text, Action click)
    {
        var b = UiUtil.Btn(this, text);
        b.SetAllCaps(false);
        b.Click += (_, _) => click();
        return b;
    }

    void LoggedIn()
    {
        if (DebugHub.Host is { } h && _session != null && h.GameImage is { } img) _ = _session.LoadGameAsync(img, h.RunningSystem);
        Fill();
    }

    protected override void OnDestroy()
    {
        if (_session != null && _changed != null) _session.Changed -= _changed;
        _badgeCache.Dispose();
        _avatarCache.Dispose();
        base.OnDestroy();
    }

    void Fill()
    {
        if (IsDestroyed) return;
        _list.RemoveAllViews();
        var s = _session;
        bool on = s?.IsLoggedIn == true;
        _user.Text = RaAccount.UserLine(s);
        _profile.Visibility = _switch.Visibility = on ? ViewStates.Visible : ViewStates.Invisible;
        _logInOut.Text = on ? "Log out" : "Log in…";
        _gamePage.Visibility = (s?.GameId ?? 0) != 0 ? ViewStates.Visible : ViewStates.Gone;
        LoadAvatar(on ? s!.AvatarUrl : null);
        if (s == null || !on) { _header.Text = "Log in to see this game's achievements and to earn them."; return; }
        var list = s.GetAchievements();
        if (s.GameTitle.Length == 0) { _header.Text = s.RomHash.Length > 0 ? "No achievements for this ROM (hash " + s.RomHash + ")." : "No game loaded."; return; }
        int unlocked = list.Count(a => a.Unlocked), pts = list.Where(a => a.Unlocked).Sum(a => a.Info.Points), total = list.Sum(a => a.Info.Points);
        _header.Text = $"{s.GameTitle}\n{unlocked} of {list.Count} unlocked · {pts} of {total} points · {(s.HardcoreEnabled ? "hardcore" : "softcore")}"
            + (s.PendingSubmissions > 0 ? $" · {s.PendingSubmissions} waiting to be sent" : "");
        foreach (var a in list.OrderBy(a => a.Unlocked ? 1 : 0))
        {
            string status = a.Unsupported ? "unsupported" : a.UnlockedHardcore ? "unlocked (hardcore)" : a.Unlocked ? "unlocked"
                : a.UnlockedSoftcore ? "softcore only" : a.Progress.Length > 0 ? a.Progress : "locked";
            AddRow(a.Unlocked ? a.Info.BadgeUrl : a.Info.BadgeLockedUrl, a.Info.Title, a.Info.Description, $"{a.Info.Points} pts · {status}", a.Unlocked,
                RaLinks.Achievement(a.Info.Id));
        }
        var lbs = s.GetLeaderboards();
        if (lbs.Count > 0)
        {
            var h = UiUtil.Header(this, "Leaderboards" + (s.HardcoreEnabled ? "" : " (hardcore only)"));
            h.SetPadding(0, (int)(16 * _d), 0, (int)(4 * _d));
            _list.AddView(h);
            foreach (var l in lbs) AddRow(null, l.Info.Title, l.Info.Description, l.Unsupported ? "unsupported" : l.Tracker ?? "", true, RaLinks.Leaderboard(l.Info.Id));
        }
    }

    void AddRow(string? badge, string title, string desc, string status, bool bright, string? link)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal, Clickable = true, Focusable = true };
        row.SetPadding(0, (int)(4 * _d), 0, (int)(4 * _d));
        if (link != null)
        {
            row.Click += (_, _) => RaAccount.Open(this, link);
            row.LongClick += (_, e) => { RaAccount.Open(this, link); e.Handled = true; };
            var tv = new Android.Util.TypedValue();
            if (Theme!.ResolveAttribute(Android.Resource.Attribute.SelectableItemBackground, tv, true)) row.SetBackgroundResource(tv.ResourceId);
        }
        if (badge != null)
        {
            var img = new ImageView(this);
            row.AddView(img, new LinearLayout.LayoutParams((int)(48 * _d), (int)(48 * _d)) { RightMargin = (int)(8 * _d) });
            LoadBadge(badge, img);
        }
        var col = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var t = UiUtil.Mono(this, 14); t.Text = title; t.SetTextColor(bright ? UiUtil.Fg : UiUtil.Dim);
        var dsc = UiUtil.Mono(this, 12); dsc.Text = desc; dsc.SetTextColor(UiUtil.Dim);
        var st = UiUtil.Mono(this, 11); st.Text = status; st.SetTextColor(bright ? UiUtil.Accent : UiUtil.Dim);
        col.AddView(t); col.AddView(dsc); if (status.Length > 0) col.AddView(st);
        row.AddView(col, new LinearLayout.LayoutParams(0, -2, 1f));
        _list.AddView(row);
    }

    /// <summary>The user's picture from media.retroachievements.org (cached a day); a plain square when it can't be had.</summary>
    async void LoadAvatar(string? url)
    {
        if (url == _avatarFor) return;
        _avatarFor = url;
        _avatar.SetImageBitmap(null);
        if (url == null) return;
        var data = await _avatarCache.GetBytesAsync(url);
        if (IsDestroyed || data == null || url != _avatarFor) return;
        var bmp = BitmapFactory.DecodeByteArray(data, 0, data.Length);
        if (bmp != null) _avatar.SetImageBitmap(bmp);
    }

    async void LoadBadge(string url, ImageView img)
    {
        if (url.Length == 0) return;
        if (_badges.TryGetValue(url, out var have)) { if (have != null) img.SetImageBitmap(have); return; }
        var data = await _badgeCache.GetBytesAsync(url);
        if (data == null) return; // offline: no badge
        var bmp = BitmapFactory.DecodeByteArray(data, 0, data.Length);
        _badges[url] = bmp;
        if (!IsDestroyed && bmp != null) img.SetImageBitmap(bmp);
    }
}
