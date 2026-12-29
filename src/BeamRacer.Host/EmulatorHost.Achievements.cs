using NesCore.Achievements;

namespace NesEmu;

// RetroAchievements: per-frame evaluation on real frames, hardcore enforcement, on-screen notifications.
public sealed partial class EmulatorHost
{
    /// <summary>The RetroAchievements session (created by the UI at start-up; null in tools/tests).</summary>
    public AchievementSession? Achievements { get; private set; }

    public void InitAchievements(AchievementSession session)
    {
        Achievements = session;
        session.ResetRequired += () =>
        {
            // hardcore switched on mid-game: start the game over (and drop the rewind history / movie state with it)
            lock (EmuLock)
            {
                if (!_core.IsLoaded) return;
                StopMovieLocked();
                Tas?.Stop(_core); Tas = null;
                _core.PowerOn();
                ResetRewind();
                session.Reset();
            }
            Notice?.Invoke("Hardcore mode: the game was restarted");
        };
    }

    /// <summary>Test seam: the selftest sets it to drive the hardcore rules without a RetroAchievements login (null: the session's state).</summary>
    internal bool? HardcoreForTest;

    /// <summary>True while RetroAchievements hardcore rules apply (see <see cref="AchievementSession.HardcoreActive"/>).</summary>
    public bool Hardcore => HardcoreForTest ?? (Achievements?.HardcoreActive == true);

    /// <summary>Returns true (and tells the user) when <paramref name="feature"/> is blocked by hardcore mode.</summary>
    public bool HardcoreBlocks(string feature)
    {
        if (!Hardcore) return false;
        Achievements!.NotifyBlocked(feature);
        Notice?.Invoke(feature + " is disabled in RetroAchievements hardcore mode");
        return true;
    }

    /// <summary>Emulation thread, under EmuLock, after a real (non-speculative, non-rewind) frame.</summary>
    void AchievementsFrame(bool tasOrPlayback)
    {
        var a = Achievements;
        if (a == null) return;
        // movie playback / the TAS editor replay recorded input: nothing they do may unlock anything
        if (tasOrPlayback) return;
        a.DoFrame(_core);
    }

    /// <summary>A ROM was loaded: hash it and fetch its achievement set (network work runs in the background).</summary>
    void AchievementsRomLoaded()
    {
        var a = Achievements;
        var img = GameImage;
        if (a == null) return;
        if (img == null) { a.UnloadGame(); return; }
        _ = a.LoadGameAsync(img, _core.System);
    }

    // ------------------------------------------------------------------ on-screen popups

    readonly object _raOsdLock = new();
    readonly List<(string Text, RaNotificationKind Kind, long Until)> _raOsd = new();

    /// <summary>Fired on the UI thread (from <see cref="PumpAchievementNotifications"/>) for each achievement notification, e.g.
    /// to play a sound or show a Windows notification.</summary>
    public event Action<RaNotification>? AchievementNotification;

    /// <summary>Which notifications the game window shows (null: all). The desktop sends some to Windows notifications instead.</summary>
    public Predicate<RaNotification>? ShowAchievementOnScreen { get; set; }

    /// <summary>UI timer: moves new notifications into the on-screen list.</summary>
    public void PumpAchievementNotifications()
    {
        var a = Achievements;
        if (a == null) return;
        while (a.TryDequeueNotification(out var n))
        {
            AchievementNotification?.Invoke(n);
            if (ShowAchievementOnScreen?.Invoke(n) != false) AddAchievementPopup(n);
        }
    }

    /// <summary>Shows a notification in the game window (also the fallback when a Windows notification could not be shown).</summary>
    public void AddAchievementPopup(RaNotification n)
    {
        ArgumentNullException.ThrowIfNull(n);
        long now = Environment.TickCount64;
        int ms = n.Kind switch
        {
            RaNotificationKind.Progress => 2500,
            RaNotificationKind.Unlocked or RaNotificationKind.Mastered or RaNotificationKind.GameLoaded => 6000,
            _ => 4000,
        };
        lock (_raOsdLock)
        {
            if (n.Kind == RaNotificationKind.Progress) _raOsd.RemoveAll(x => x.Kind == RaNotificationKind.Progress);
            _raOsd.Add((n.Title, n.Kind, now + ms));
            if (n.Text.Length > 0) _raOsd.Add(("  " + n.Text, n.Kind, now + ms));
            while (_raOsd.Count > 8) _raOsd.RemoveAt(0);
        }
    }

    /// <summary>Lines for the HUD: current popups (newest last) and running leaderboard trackers.</summary>
    public List<(string Text, RaNotificationKind Kind)> AchievementOsdLines()
    {
        var lines = new List<(string, RaNotificationKind)>();
        long now = Environment.TickCount64;
        lock (_raOsdLock)
        {
            _raOsd.RemoveAll(x => x.Until <= now);
            foreach (var x in _raOsd) lines.Add((x.Text, x.Kind));
        }
        var a = Achievements;
        if (a != null)
            foreach (var t in a.GetActiveTrackers())
                lines.Add(("Leaderboard: " + t, RaNotificationKind.LeaderboardStarted));
        return lines;
    }
}
