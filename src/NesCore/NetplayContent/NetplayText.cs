using System.Globalization;
using System.Text;

namespace NesCore.NetplayContent;

/// <summary>
/// The one cleaner for text from another netplay player (names, the reasons they give for leaving, chat, the game's names): the
/// text is shown in status lines, dialogs and window titles, so control characters (line breaks included) and invisible format
/// characters (the right-to-left override U+202E that makes "a‮gnp.ips" look like "aspi.png", zero-width characters) are
/// dropped, runs of white space become one space, and the result is cut to a length that fits a line.
/// </summary>
public static class NetplayText
{
    /// <summary>Longest player name, and longest reason or chat line, after cleaning.</summary>
    public const int MaxName = 40, MaxLine = 200;

    /// <summary>Cleans <paramref name="s"/> (null = empty) and cuts it to <paramref name="max"/> characters (never inside a
    /// surrogate pair).</summary>
    public static string Clean(string? s, int max)
    {
        if (string.IsNullOrEmpty(s) || max <= 0) return "";
        var sb = new StringBuilder(Math.Min(s.Length, max + 1));
        bool space = false;
        for (int i = 0; i < s.Length && sb.Length < max + 2; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    var cat = CharUnicodeInfo.GetUnicodeCategory(s, i);
                    if (cat is not (UnicodeCategory.Format or UnicodeCategory.PrivateUse))
                    {
                        if (space && sb.Length > 0) sb.Append(' ');
                        space = false;
                        sb.Append(c).Append(s[i + 1]);
                    }
                    i++;
                }
                continue; // an unpaired half: dropped
            }
            if (char.IsLowSurrogate(c)) continue;
            if (char.IsWhiteSpace(c)) { space = true; continue; } // tab, line breaks, line / paragraph separators: one space
            var k = CharUnicodeInfo.GetUnicodeCategory(c);
            if (k is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) continue;
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        int n = Math.Min(sb.Length, max);
        if (n > 0 && n < sb.Length && char.IsHighSurrogate(sb[n - 1])) n--;
        return sb.ToString(0, n).Trim();
    }
}
