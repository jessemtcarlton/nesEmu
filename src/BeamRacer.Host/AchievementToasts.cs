using NesCore.Achievements;

namespace NesEmu;

/// <summary>
/// Where RetroAchievements popups go in both desktop apps (Tools &gt; RetroAchievements &gt; Notifications): Windows
/// notifications through <see cref="WindowsToasts"/>, the game window, or both. What the player earned and the game summary
/// can become notifications; progress, leaderboard attempts, status and errors stay in the game window. When Windows has no
/// toasts (old Windows, notifications off, policy) the popups go to the game window and the status line says so once. Off
/// Windows every popup is in the game window (the menu says why).
/// </summary>
public sealed class AchievementToasts(EmulatorHost host, Settings settings, Action<string> status)
{
    public const string MenuText = "&Notifications";
    public static readonly string[] Choices = ["&Windows notifications", "In the &game window", "&Both"];
    public const string WindowsTip = "Unlocks as Windows notifications; progress stays in the game window.";
    public const string UnregisterText = "&Remove Windows notification registration";
    public const string UnregisterTip = "Remove what Windows notifications registered; popups then show in the game window.";
    public const string NothingRegistered = "nothing registered";
    public const string NotWindows = "Windows only: popups show in the game window here";

    bool _registered, _failed;

    /// <summary>The notifications can be Windows toasts here.</summary>
    public static bool Offered => OperatingSystem.IsWindows();

    /// <summary>The choice in effect: off Windows always "in the game window".</summary>
    public int Mode => Offered ? Math.Clamp(settings.RaNotify, 0, 2) : Settings.RaNotifyInGame;

    /// <summary>Popups that become Windows notifications: what the player earned and the game summary.</summary>
    public static bool ToastKind(RaNotification n) =>
        n.Kind is RaNotificationKind.Unlocked or RaNotificationKind.Mastered or RaNotificationKind.LeaderboardSubmitted or RaNotificationKind.GameLoaded;

    /// <summary>Test runs never write the registry or show toasts; otherwise the setting decides.</summary>
    public bool WantsToast(RaNotification n) => ToastKind(n) && Mode != Settings.RaNotifyInGame && !_failed && !settings.NoSave;

    /// <summary>EmulatorHost.ShowAchievementOnScreen: in the game window unless it went to Windows instead. While Windows holds
    /// notifications back (full-screen game, Do not disturb) the popup shows in the game window as well.</summary>
    public bool OnScreen(RaNotification n) => !WantsToast(n) || Mode == Settings.RaNotifyBoth || !OperatingSystem.IsWindows() || !WindowsToasts.AcceptsNotifications();

    /// <summary>Shows a notification as a toast (its badge from <paramref name="badges"/> when it comes within 4 s); on failure
    /// it goes to the game window, and this and later popups stay there.</summary>
    public async Task ToastAsync(RaNotification n, RaImageCache? badges)
    {
        ArgumentNullException.ThrowIfNull(n);
        if (!OperatingSystem.IsWindows()) return;
        string? badge = null;
        if (n.BadgeUrl != null && badges != null)
        {
            try { badge = await badges.GetFileAsync(n.BadgeUrl).WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(true); }
            catch (TimeoutException) { /* slow network: the toast goes without its picture */ }
        }
        string? error = EnsureRegistration();
        error ??= WindowsToasts.Show(WindowsToasts.AppId, WindowsToasts.BuildXml(n, badge));
        if (error == null) return;
        host.AddAchievementPopup(n);
        if (_failed) return;
        _failed = true;
        status("Windows notifications unavailable (" + error + "); achievements show in the game window");
    }

    /// <summary>Registers the AppUserModelID once per run (and again if the icon moved with a portable copy). Null on success.</summary>
    string? EnsureRegistration()
    {
        if (_registered || !OperatingSystem.IsWindows()) return null;
        try
        {
            string icon = Path.Combine(Settings.AchievementsDir, "toast-icon.png");
            if (!File.Exists(icon)) WindowsToasts.WriteIcon(icon);
            WindowsToasts.Register(WindowsToasts.AppId, "BeamRacer", icon);
            _registered = true;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return "registration failed: " + e.Message;
        }
    }

    /// <summary>Notifications: a choice (Windows, game window, both). "In the game window" removes the registration.</summary>
    public void SetMode(int mode)
    {
        settings.RaNotify = Math.Clamp(mode, 0, 2);
        settings.Save();
        _failed = false; // try Windows again (the user may have turned notifications back on)
        if (mode == Settings.RaNotifyInGame && !settings.NoSave && IsRegistered()) RemoveRegistration(); // a test run leaves the registry alone
    }

    /// <summary>Deletes BeamRacer's toast registration (and its notifications); popups go to the game window from now on.</summary>
    public void RemoveRegistration()
    {
        if (!OperatingSystem.IsWindows() || settings.NoSave) return; // a test run leaves the registry alone
        try
        {
            WindowsToasts.Unregister(WindowsToasts.AppId);
            File.Delete(Path.Combine(Settings.AchievementsDir, "toast-icon.png"));
            status("Windows notification registration removed; achievements show in the game window");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            status("Could not remove the Windows notification registration: " + e.Message);
        }
        _registered = false;
        if (settings.RaNotify != Settings.RaNotifyInGame) { settings.RaNotify = Settings.RaNotifyInGame; settings.Save(); }
    }

    /// <summary>BeamRacer has a toast registration (Remove is offered).</summary>
    public static bool IsRegistered()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return WindowsToasts.IsRegistered(WindowsToasts.AppId); }
        catch (System.Security.SecurityException) { return false; }
    }
}
