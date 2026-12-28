using System.Globalization;
using NesCore.Achievements;

namespace NesEmu;

/// <summary>The RetroAchievements texts both desktop apps show: the menu's user line, the window's game line, an achievement's
/// and a leaderboard's status, the column tips, and the login note.</summary>
public static class AchievementTexts
{
    public const string LoginNote = "Your password is sent once to retroachievements.org to get a login token; only the token is saved.";
    public const string SwitchTip = "Log out and log in as someone else; unsent unlocks stay with the user who earned them.";
    public const string HardcoreTip = "Unlocks count as hardcore. It turns off loading states, rewind, cheats and the debugger.";
    public const string LogInOutTip = "Log in to RetroAchievements, or log out (the saved login is forgotten).";
    public const string ListHint = "Double-click an achievement or leaderboard (or right-click it) to open its page on RetroAchievements.org.";
    public static readonly string[] AchievementColumnTips =
        ["The achievement; double-click or Enter opens its page on RetroAchievements.org.", "What earns it.", "Its points.",
         "Locked, unlocked (hardcore or softcore), its progress, or Unsupported (the app cannot check it)."];
    public static readonly string[] LeaderboardColumnTips =
        ["The leaderboard; double-click or Enter opens its page on RetroAchievements.org.", "What it ranks.", "Your score in the attempt now running, while one is."];

    /// <summary>User-Agent for RetroAchievements: product/version (numeric, rising with each release) + OS + runtime version.</summary>
    public static string UserAgent(Version? version, string os)
    {
        var v = version ?? new Version(1, 0);
        return RaApi.BuildUserAgent("BeamRacer", $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}", os);
    }

    /// <summary>"Tester - hardcore - 1234 points (56 softcore)", or "Not logged in".</summary>
    public static string UserLine(AchievementSession? s)
    {
        if (s?.IsLoggedIn != true) return "Not logged in";
        string pts = s.Score.ToString("N0", CultureInfo.CurrentCulture) + " points" +
                     (s.SoftcoreScore > 0 ? $" ({s.SoftcoreScore.ToString("N0", CultureInfo.CurrentCulture)} softcore)" : "");
        return $"{s.User} - {(s.HardcoreEnabled ? "hardcore" : "softcore")} - {pts}";
    }

    /// <summary>The window's game line: "Selftest Quest - 1 of 3 unlocked (5 of 40 points) - hardcore", or why there is none.</summary>
    public static string GameLine(AchievementSession s, IReadOnlyList<RaAchievementView> list)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(list);
        if (!s.IsLoggedIn) return "Log in to see this game's achievements and to earn them.";
        if (s.GameTitle.Length == 0) return s.RomHash.Length > 0 ? "No achievements for this ROM (hash " + s.RomHash + ")" : "No game loaded";
        int unlocked = list.Count(a => a.Unlocked), pts = list.Where(a => a.Unlocked).Sum(a => a.Info.Points), total = list.Sum(a => a.Info.Points);
        return $"{s.GameTitle} - {unlocked} of {list.Count} unlocked ({pts} of {total} points) - {(s.HardcoreEnabled ? "hardcore" : "softcore")}" +
               (s.PendingSubmissions > 0 ? $" - {s.PendingSubmissions} waiting to be sent" : "");
    }

    /// <summary>An achievement's status column.</summary>
    public static string Status(RaAchievementView a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return a.Unsupported ? "Unsupported" :
            a.UnlockedHardcore ? "Unlocked (hardcore)" :
            a.Unlocked ? "Unlocked" :
            a.UnlockedSoftcore ? "Softcore only" :
            a.Progress.Length > 0 ? a.Progress : "Locked";
    }

    /// <summary>A leaderboard's "current attempt" column.</summary>
    public static string Status(RaLeaderboardView l, bool hardcore)
    {
        ArgumentNullException.ThrowIfNull(l);
        return l.Unsupported ? "unsupported" : l.Tracker ?? (hardcore ? "" : "hardcore only");
    }

    /// <summary>The page of an achievement or a leaderboard row.</summary>
    public static string? LinkFor(object? row) => row switch
    {
        RaAchievementView a => RaLinks.Achievement(a.Info.Id),
        RaLeaderboardView l => RaLinks.Leaderboard(l.Info.Id),
        _ => null,
    };
}
