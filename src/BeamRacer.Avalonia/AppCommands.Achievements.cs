using Avalonia.Threading;
using NesCore.Achievements;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Tools > RetroAchievements, as the Windows app's MainForm.Achievements.cs: the session (shared NesCore.Achievements, run by the
// host), the login kept as a token in the settings, hardcore mode, Notifications (Windows toasts, the game window or both: the
// shared AchievementToasts; off Windows the game window), and the window.
sealed partial class AppCommands
{
    NesEmu.Settings Prefs => session.Settings;

    /// <summary>Starts the RetroAchievements session (once): <paramref name="server"/> stands in for retroachievements.org in the
    /// selftest. A saved login is resumed in the background.</summary>
    public void InitAchievements(HttpMessageHandler? server = null)
    {
        if (Host.Achievements != null) return;
        string agent = AchievementTexts.UserAgent(typeof(AppCommands).Assembly.GetName().Version, System.Runtime.InteropServices.RuntimeInformation.OSDescription);
        var s = new AchievementSession(new RaApi(server == null ? RaApi.DefaultUrl : RaStandIn.Url, agent, server),
            server == null ? Path.Combine(NesEmu.Settings.AchievementsDir, "pending.json") : null) { HardcoreEnabled = Prefs.RaHardcore };
        Host.InitAchievements(s);
        session.RaBadges = new RaImageCache(Path.Combine(NesEmu.Settings.AchievementsDir, "badges"), agent, null, server);
        session.RaAvatars = new RaImageCache(Path.Combine(NesEmu.Settings.AchievementsDir, "avatars"), agent, TimeSpan.FromDays(1), server);
        s.Changed += () => Dispatcher.UIThread.Post(() => AchievementsChanged?.Invoke());
        // a logout (from the menu, the window, or the server refusing the token): the stored token goes too
        s.LoggedOut += _ => Dispatcher.UIThread.Post(() => { if (Prefs.RaToken.Length > 0) { Prefs.RaToken = ""; Prefs.Save(); } });
        Host.ShowAchievementOnScreen = Toasts.OnScreen;
        Host.AchievementNotification += n =>
        {
            if (n.Kind is RaNotificationKind.Error or RaNotificationKind.Info) ui.Status(n.Title + ": " + n.Text);
            if (Toasts.WantsToast(n)) Dispatcher.UIThread.Post(() => _ = Toasts.ToastAsync(n, session.RaBadges));
        };
        if (Prefs.RaUser.Length > 0 && Prefs.RaToken.Length > 0) _ = ResumeLogin(s, Prefs.RaUser, Prefs.RaToken);
    }

    AchievementToasts? _toasts;

    /// <summary>Where popups go (Tools &gt; RetroAchievements &gt; Notifications).</summary>
    public AchievementToasts Toasts => _toasts ??= new AchievementToasts(Host, Prefs, t => Dispatcher.UIThread.Post(() => ui.Status(t)));

    public void RaSetNotify(int mode) => Toasts.SetMode(mode);

    public void RaRemoveToastRegistration() => Toasts.RemoveRegistration();

    /// <summary>Raised on the UI thread when the session changes (login, game set, unlocks).</summary>
    public event Action? AchievementsChanged;

    async Task ResumeLogin(AchievementSession s, string user, string token)
    {
        try { await Task.Run(() => s.LoginWithTokenAsync(user, token)).ConfigureAwait(true); }
        catch (RaApiException e) when (!e.Retryable)
        {
            Prefs.RaToken = "";
            Prefs.Save();
            ui.Status("RetroAchievements: please log in again (" + e.Message + ")");
        }
        catch (Exception e) when (e is RaApiException or HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            ui.Status("RetroAchievements: offline (" + e.Message + ")");
        }
        // a game opened before the login finished: fetch its set now
        if (s.IsLoggedIn && Host.GameImage is { } img && s.GameId == 0) _ = s.LoadGameAsync(img, Host.RunningSystem);
    }

    /// <summary>The login was made (the window or the selftest): keep the token and fetch the running game's set.</summary>
    public void RaLoggedIn()
    {
        var s = Host.Achievements;
        if (s?.IsLoggedIn != true) return;
        Prefs.RaUser = s.User ?? "";
        Prefs.RaToken = s.Token ?? "";
        Prefs.Save();
        if (Host.GameImage is { } img) _ = s.LoadGameAsync(img, Host.RunningSystem);
        ui.Status("Logged in to RetroAchievements as " + s.User);
    }

    /// <summary>Tools &gt; RetroAchievements &gt; Log in (the login window) or Log out.</summary>
    public void RaLogInOut()
    {
        if (Host.Achievements?.IsLoggedIn == true) RaLogout();
        else ui.ShowRaLogin();
    }

    public void RaLogout()
    {
        var s = Host.Achievements;
        if (s == null || !s.IsLoggedIn) return;
        s.Logout();
        Prefs.RaToken = "";
        Prefs.Save();
        ui.Status("Logged out of RetroAchievements");
        AchievementsChanged?.Invoke();
    }

    /// <summary>Log out and log in as someone else.</summary>
    public void RaSwitchUser()
    {
        RaLogout();
        ui.ShowRaLogin();
    }

    /// <summary>Tools &gt; RetroAchievements &gt; Hardcore mode: turning it on during a game with a set restarts the game (asked first),
    /// stops the Lua script and the movie, and puts slow motion back to full speed.</summary>
    public async void RaToggleHardcore()
    {
        var s = Host.Achievements;
        if (s == null) return;
        bool on = !Prefs.RaHardcore;
        if (on && Host.IsLoaded && s.GameId != 0 && !await ui.Ask("RetroAchievements", HardcoreRules.Caption + " Unsaved progress is lost.\n\nContinue?").ConfigureAwait(true))
            return;
        if (on)
        {
            StopLua();
            Host.StopMovie();
            if (Host.SpeedPercent is > 0 and < 100) SetSpeed(100);
        }
        Prefs.RaHardcore = on;
        Prefs.Save();
        s.HardcoreEnabled = on; // a loaded game is power-cycled (EmulatorHost.InitAchievements)
        ui.Status("RetroAchievements: hardcore mode " + (on ? "on" : "off"));
        AchievementsChanged?.Invoke();
    }

    /// <summary>The Settings window's Hardcore mode row changed the setting (or Cancel put it back): the session follows, with what
    /// turning it on stops, as the menu item does (the window asked first).</summary>
    public void ApplyHardcoreSetting()
    {
        var s = Host.Achievements;
        if (s == null || s.HardcoreEnabled == Prefs.RaHardcore) return;
        bool on = Prefs.RaHardcore;
        if (on)
        {
            StopLua();
            Host.StopMovie();
            if (Host.SpeedPercent is > 0 and < 100) SetSpeed(100);
        }
        s.HardcoreEnabled = on;
        ui.Status("RetroAchievements: hardcore mode " + (on ? "on" : "off"));
        AchievementsChanged?.Invoke();
    }

    /// <summary>Before hardcore mode goes on: the menu's question during a game with achievements (true at once without one).</summary>
    public Task<bool> ConfirmHardcore() =>
        Host.Achievements is { GameId: not 0 } && Host.IsLoaded ? ui.Ask("RetroAchievements", HardcoreRules.Caption + " Unsaved progress is lost.\n\nContinue?") : Task.FromResult(true);

    /// <summary>Opens a RetroAchievements.org page (only the site's fixed page forms).</summary>
    public void RaOpen(string? url)
    {
        if (RaLinks.IsSiteLink(url)) _ = ui.OpenUrl(url!);
    }
}
