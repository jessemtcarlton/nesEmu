using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Widget;
using NesAndroid.Debug;
using NesCore.Achievements;

namespace NesAndroid;

/// <summary>RetroAchievements list for the current game: badge, title, description, points, unlock state / progress, and
/// the leaderboards. Badges are cached in FilesDir/achievements/badges.</summary>
[Activity(Label = "Achievements", Theme = "@android:style/Theme.Material.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class AchievementsActivity : Activity
{
    AchievementSession? _session;
    LinearLayout _list = null!;
    TextView _header = null!;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    readonly Dictionary<string, Bitmap?> _badges = new();
    float _d;
    Action? _changed;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _session = DebugHub.Host?.Achievements;
        _d = Resources!.DisplayMetrics!.Density;
        int p8 = (int)(8 * _d);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));
        var title = UiUtil.Mono(this, 16);
        title.Text = "RetroAchievements";
        root.AddView(title);
        _header = UiUtil.Mono(this, 12);
        _header.SetTextColor(UiUtil.Dim);
        _header.SetPadding(0, p8 / 2, 0, p8);
        root.AddView(_header);
        _list = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var sv = new ScrollView(this);
        sv.AddView(_list);
        root.AddView(sv, new LinearLayout.LayoutParams(-1, 0, 1f));
        SetContentView(frame);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", MainActivity.RaUserAgent(this));
        Fill();
        if (_session != null) { _changed = () => RunOnUiThread(Fill); _session.Changed += _changed; }
    }

    protected override void OnDestroy()
    {
        if (_session != null && _changed != null) _session.Changed -= _changed;
        _http.Dispose();
        base.OnDestroy();
    }

    void Fill()
    {
        if (IsDestroyed) return;
        _list.RemoveAllViews();
        var s = _session;
        if (s == null || !s.IsLoggedIn) { _header.Text = "Not logged in (Menu > RetroAchievements > Log in)."; return; }
        var list = s.GetAchievements();
        if (s.GameTitle.Length == 0) { _header.Text = s.RomHash.Length > 0 ? "No achievements for this ROM (hash " + s.RomHash + ")." : "No game loaded."; return; }
        int unlocked = list.Count(a => a.Unlocked), pts = list.Where(a => a.Unlocked).Sum(a => a.Info.Points), total = list.Sum(a => a.Info.Points);
        _header.Text = $"{s.GameTitle}\n{unlocked} of {list.Count} unlocked · {pts} of {total} points · {(s.HardcoreEnabled ? "hardcore" : "softcore")}"
            + (s.PendingSubmissions > 0 ? $" · {s.PendingSubmissions} waiting to be sent" : "");
        foreach (var a in list.OrderBy(a => a.Unlocked ? 1 : 0))
        {
            string status = a.Unsupported ? "unsupported" : a.UnlockedHardcore ? "unlocked (hardcore)" : a.Unlocked ? "unlocked"
                : a.UnlockedSoftcore ? "softcore only" : a.Progress.Length > 0 ? a.Progress : "locked";
            AddRow(a.Unlocked ? a.Info.BadgeUrl : a.Info.BadgeLockedUrl, a.Info.Title, a.Info.Description, $"{a.Info.Points} pts · {status}", a.Unlocked);
        }
        var lbs = s.GetLeaderboards();
        if (lbs.Count > 0)
        {
            var h = UiUtil.Mono(this, 13);
            h.Text = "Leaderboards" + (s.HardcoreEnabled ? "" : " (hardcore only)");
            h.SetTextColor(UiUtil.Accent);
            h.SetPadding(0, (int)(16 * _d), 0, (int)(4 * _d));
            _list.AddView(h);
            foreach (var l in lbs) AddRow(null, l.Info.Title, l.Info.Description, l.Unsupported ? "unsupported" : l.Tracker ?? "", true);
        }
    }

    void AddRow(string? badge, string title, string desc, string status, bool bright)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetPadding(0, (int)(4 * _d), 0, (int)(4 * _d));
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

    async void LoadBadge(string url, ImageView img)
    {
        if (url.Length == 0) return;
        if (_badges.TryGetValue(url, out var have)) { if (have != null) img.SetImageBitmap(have); return; }
        try
        {
            string dir = System.IO.Path.Combine(FilesDir!.AbsolutePath, "achievements", "badges");
            string file = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(new Uri(url).LocalPath));
            byte[] data;
            if (File.Exists(file)) data = await File.ReadAllBytesAsync(file);
            else
            {
                data = await _http.GetByteArrayAsync(url);
                Directory.CreateDirectory(dir);
                await File.WriteAllBytesAsync(file, data);
            }
            var bmp = BitmapFactory.DecodeByteArray(data, 0, data.Length);
            _badges[url] = bmp;
            if (!IsDestroyed && bmp != null) img.SetImageBitmap(bmp);
        }
        catch { /* offline: no badge */ }
    }
}
