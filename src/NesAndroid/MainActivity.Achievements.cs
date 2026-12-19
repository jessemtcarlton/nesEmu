using Android.Content;
using Android.OS;
using Android.Text;
using NesCore.Achievements;
using System.Globalization;

namespace NesAndroid;

// RetroAchievements: login (the API token is kept, never the password), hardcore mode, toasts for unlocks.
public partial class MainActivity
{
    const string PrefRaUser = "ra_user", PrefRaToken = "ra_token", PrefRaHardcore = "ra_hardcore";
    Handler? _raHandler;
    Action? _raPump;

    /// <summary>User-Agent: product/version (ApplicationVersion: an integer that rises with each release) + OS + rcheevos version.</summary>
    internal static string RaUserAgent(Context c)
    {
        string ver = "1";
        try
        {
            var pi = c.PackageManager!.GetPackageInfo(c.PackageName!, 0)!;
            ver = (OperatingSystem.IsAndroidVersionAtLeast(28) ? pi.LongVersionCode : pi.VersionCode).ToString(CultureInfo.InvariantCulture);
        }
        catch { }
        return RaApi.BuildUserAgent("BeamRacerAndroid", ver, "Android " + Build.VERSION.Release);
    }

    void InitAchievements()
    {
        var p = Store;
        var session = new AchievementSession(new RaApi(RaApi.DefaultUrl, RaUserAgent(this)),
            System.IO.Path.Combine(FilesDir!.AbsolutePath, "achievements", "pending.json"));
        session.HardcoreEnabled = p.GetBoolean(PrefRaHardcore, false);
        _host.InitAchievements(session);
        session.Changed += () => RunOnUiThread(RefreshPanel);

        _raHandler = new Handler(Looper.MainLooper!);
        _raPump = () =>
        {
            if (_destroyed) return;
            while (session.TryDequeueNotification(out var n)) ShowRaNotification(n);
            _raHandler.PostDelayed(_raPump!, 250);
        };
        _raHandler.PostDelayed(_raPump, 250);

        string user = p.GetString(PrefRaUser, "") ?? "", token = p.GetString(PrefRaToken, "") ?? "";
        if (user.Length > 0 && token.Length > 0)
            _ = Task.Run(async () =>
            {
                try { await session.LoginWithTokenAsync(user, token); }
                catch (RaApiException ex) when (!ex.Retryable)
                {
                    RunOnUiThread(() => { Store.Edit()!.Remove(PrefRaToken)!.Apply(); Toast.MakeText(this, "RetroAchievements: please log in again (" + ex.Message + ")", ToastLength.Long)!.Show(); });
                }
                catch { /* offline: unlocks wait in the queue */ }
                if (session.IsLoggedIn && _host.GameImage is { } img && session.GameId == 0) _ = session.LoadGameAsync(img, _host.RunningSystem);
            });
    }

    void ShowRaNotification(RaNotification n)
    {
        if (n.Kind == RaNotificationKind.Progress) return; // too chatty for toasts; shown in the achievement list
        string text = n.Text.Length > 0 ? n.Title + "\n" + n.Text : n.Title;
        bool big = n.Kind is RaNotificationKind.Unlocked or RaNotificationKind.Mastered or RaNotificationKind.GameLoaded;
        Toast.MakeText(this, text, big ? ToastLength.Long : ToastLength.Short)!.Show();
    }

    string RaStatus()
    {
        var s = _host.Achievements;
        if (s == null || !s.IsLoggedIn) return "Not logged in.";
        string g = s.GameTitle.Length > 0 ? " · " + s.GameTitle : _host.IsLoaded && s.RomHash.Length > 0 ? " · no achievements for this ROM" : "";
        return "Logged in as " + s.User + (s.HardcoreEnabled ? " (hardcore)" : " (softcore)") + g
            + (s.PendingSubmissions > 0 ? " · " + s.PendingSubmissions + " unlock(s) waiting to be sent" : "");
    }

    void RaLoginOrOut()
    {
        var s = _host.Achievements;
        if (s == null) return;
        if (s.IsLoggedIn)
        {
            s.Logout();
            Store.Edit()!.Remove(PrefRaToken)!.Apply();
            Toast.MakeText(this, "Logged out of RetroAchievements", ToastLength.Short)!.Show();
            return;
        }
        float d = Resources!.DisplayMetrics!.Density;
        var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding((int)(20 * d), (int)(8 * d), (int)(20 * d), 0);
        var user = new EditText(this) { Hint = "Username", Text = Store.GetString(PrefRaUser, "") };
        user.SetSingleLine(true);
        var pass = new EditText(this) { Hint = "Password", InputType = InputTypes.ClassText | InputTypes.TextVariationPassword };
        pass.SetSingleLine(true);
        var note = new TextView(this) { Text = "The password is sent once to retroachievements.org to get a login token; only the token is saved.", TextSize = 12 };
        box.AddView(user); box.AddView(pass); box.AddView(note);
        var dlg = new AlertDialog.Builder(this)!.SetTitle("RetroAchievements login")!.SetView(box)!
            .SetPositiveButton("Log in", (_, _) => { })! // replaced below so a failed login keeps the dialog open
            .SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        var ok = dlg.GetButton((int)DialogButtonType.Positive)!;
        ok.Click += async (_, _) =>
        {
            string u = user.Text?.Trim() ?? "", pw = pass.Text ?? "";
            if (u.Length == 0 || pw.Length == 0) { note.Text = "Enter your username and password."; return; }
            ok.Enabled = false;
            note.Text = "Logging in…";
            try
            {
                await s.LoginAsync(u, pw);
                Store.Edit()!.PutString(PrefRaUser, s.User)!.PutString(PrefRaToken, s.Token)!.Apply();
                pass.Text = "";
                dlg.Dismiss();
                if (_host.GameImage is { } img) _ = s.LoadGameAsync(img, _host.RunningSystem);
                RefreshPanel();
            }
            catch (Exception ex) { note.Text = "Login failed: " + ex.Message; ok.Enabled = true; }
        };
    }

    void SetRaHardcore(bool on)
    {
        var s = _host.Achievements;
        if (s == null) return;
        void Apply()
        {
            Store.Edit()!.PutBoolean(PrefRaHardcore, on)!.Apply();
            if (on)
            {
                _host.StopMovie();
                _host.StopLuaScript();
                if (_host.SpeedPercent is > 0 and < 100) SetGameSpeed(100);
            }
            s.HardcoreEnabled = on; // a loaded game is power-cycled (EmulatorHost.InitAchievements)
            RefreshPanel();
        }
        if (on && _host.IsLoaded && s.GameId != 0)
            new AlertDialog.Builder(this)!.SetTitle("Hardcore mode")!
                .SetMessage("Turning on hardcore mode restarts the game. Unsaved progress is lost.")!
                .SetPositiveButton("Restart", (_, _) => Apply())!
                .SetNegativeButton("Cancel", (_, _) => RefreshPanel())!.Show();
        else Apply();
    }

    /// <summary>Menu actions hardcore mode forbids: refuse with a toast.</summary>
    bool HardcoreBlocked(string what)
    {
        if (!_host.Hardcore) return false;
        Toast.MakeText(this, what + " is disabled in RetroAchievements hardcore mode", ToastLength.Short)!.Show();
        return true;
    }

    void OpenAchievements() => StartActivity(new Intent(this, typeof(AchievementsActivity)));
}
