using System.Globalization;
using System.Text;

namespace NesCore.Achievements;

/// <summary>
/// The RetroAchievements web pages the apps open in the browser, and the user picture they show. Every link is one of a fixed
/// set of https forms built here from a numeric id or a percent-encoded user name; a URL taken from server text (badge URLs,
/// rich presence, error messages) is never opened. Returns null when there is nothing sensible to link to (id 0, an empty
/// or dot-only user name), so callers simply leave the link out.
/// </summary>
public static class RaLinks
{
    public const string Site = "https://retroachievements.org";
    public const string Media = "https://media.retroachievements.org";

    /// <summary>The game's page: https://retroachievements.org/game/{id}.</summary>
    public static string? Game(uint gameId) => gameId == 0 ? null : Site + "/game/" + U(gameId);

    /// <summary>An achievement's page: https://retroachievements.org/achievement/{id}.</summary>
    public static string? Achievement(uint achievementId) => achievementId == 0 ? null : Site + "/achievement/" + U(achievementId);

    /// <summary>A leaderboard's page: https://retroachievements.org/leaderboardinfo.php?i={id}.</summary>
    public static string? Leaderboard(uint leaderboardId) => leaderboardId == 0 ? null : Site + "/leaderboardinfo.php?i=" + U(leaderboardId);

    /// <summary>A user's profile: https://retroachievements.org/user/{name}, the name percent-encoded.</summary>
    public static string? User(string? name) => EncodeName(name) is { } n ? Site + "/user/" + n : null;

    /// <summary>A user's picture: https://media.retroachievements.org/UserPic/{name}.png, the name percent-encoded.</summary>
    public static string? UserPic(string? name) => EncodeName(name) is { } n ? Media + "/UserPic/" + n + ".png" : null;

    /// <summary>True when <paramref name="url"/> is exactly one of the forms above (what a front end may hand to the browser).</summary>
    public static bool IsSiteLink(string? url)
    {
        if (url == null) return false;
        foreach (var prefix in new[] { "/game/", "/achievement/", "/leaderboardinfo.php?i=" })
            if (url.StartsWith(Site + prefix, StringComparison.Ordinal))
            {
                var id = url.AsSpan((Site + prefix).Length);
                return id.Length is > 0 and <= 10 && IsDigits(id) && id[0] != '0';
            }
        if (url.StartsWith(Site + "/user/", StringComparison.Ordinal))
        {
            var name = url.AsSpan((Site + "/user/").Length);
            if (name.Length == 0) return false;
            foreach (char c in name) if (!IsUnreserved(c) && c != '%') return false;
            return !IsAllDots(Uri.UnescapeDataString(name.ToString())); // browsers read %2E%2E as ".." too
        }
        return false;
    }

    /// <summary>A user name as one path segment: letters, digits, '-' and '_' as they are, every other UTF-8 byte (including '.',
    /// '/', '?', '#' and '%') as %XX. Null for names that are empty, longer than 64 characters or would read as "." / "..".</summary>
    public static string? EncodeName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 64) return null;
        if (IsAllDots(name)) return null;
        var sb = new StringBuilder(name.Length * 3);
        foreach (byte b in Encoding.UTF8.GetBytes(name))
        {
            char c = (char)b;
            if (b < 0x80 && IsUnreserved(c) && c != '.' && c != '~') sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    static bool IsUnreserved(char c) => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_' or '.' or '~';
    static bool IsDigits(ReadOnlySpan<char> s) { foreach (char c in s) if (c is < '0' or > '9') return false; return true; }
    static bool IsAllDots(ReadOnlySpan<char> s) { foreach (char c in s) if (c != '.') return false; return true; }
    static string U(uint v) => v.ToString(CultureInfo.InvariantCulture);
}
