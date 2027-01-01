using System.Text.RegularExpressions;
using NesCore.Systems;

namespace NesCore;

// The shape check the list importer runs before trying a word as a code (CheatImport.ParseList), per system.
public static partial class CheatCodes
{
    static readonly Regex RawShape = new(@"^\$?[0-9A-F]{1,8}(\?[0-9A-F]{1,8})?[:=][0-9A-F]{1,8}$", RegexOptions.IgnoreCase);
    static readonly Regex GameBoyShape = new(@"^\$?([0-9A-F]{8}|[0-9A-F]{3}-?[0-9A-F]{3}(-?[0-9A-F]{3})?)$", RegexOptions.IgnoreCase);
    static readonly Regex SuperNesShape = new(@"^\$?([0-9A-F]{8}|[0-9A-F]{4}-[0-9A-F]{4})$", RegexOptions.IgnoreCase);
    static readonly Regex GbaShape = new(@"^[0-9A-F]{8}[+ ]?([0-9A-F]{4}|[0-9A-F]{8})$", RegexOptions.IgnoreCase);
    static readonly Regex MegaDriveShape = new(@"^[A-Z0-9]{4}-?[A-Z0-9]{4}$", RegexOptions.IgnoreCase);
    static readonly Regex N64Shape = new(@"^[0-9A-F]{8}[+ ]?[0-9A-F]{4}$", RegexOptions.IgnoreCase);
    static readonly Regex SmsShape = new(@"^\$?([0-9A-F]{4}-?[0-9A-F]{4}|[0-9A-F]{3}-[0-9A-F]{3}(-[0-9A-F]{3})?)$", RegexOptions.IgnoreCase);

    /// <summary>
    /// The word has the shape of one of the system's codes (every '+'-joined part). Words of letters only (a Mega Drive Game
    /// Genie code without its dash) count only when alone on their line, so that description words such as "STRENGTH" are not
    /// taken for codes.
    /// </summary>
    public static bool LooksLikeCode(ConsoleSystem system, string word, bool alone)
    {
        ArgumentNullException.ThrowIfNull(word);
        var family = FamilyOf(system);
        var parts = family is CheatFamily.GameBoyAdvance or CheatFamily.Nintendo64 ? GbaJoinHalves(word.Split('+', StringSplitOptions.RemoveEmptyEntries)) : word.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        foreach (var p in parts)
        {
            if (RawShape.IsMatch(p)) continue;
            bool ok = family switch
            {
                CheatFamily.GameBoy => GameBoyShape.IsMatch(p),
                CheatFamily.SuperNes => SuperNesShape.IsMatch(p),
                CheatFamily.GameBoyAdvance => GbaShape.IsMatch(p),
                CheatFamily.MegaDrive => MegaDriveShape.IsMatch(p) && (alone || p.Contains('-', StringComparison.Ordinal) || p.Any(char.IsDigit)) && !p.Any(char.IsLower),
                CheatFamily.Sms => SmsShape.IsMatch(p),
                CheatFamily.Nintendo64 => N64Shape.IsMatch(p),
                _ => false,
            };
            if (!ok) return false;
        }
        return true;
    }

    /// <summary>Game Boy Advance codes are written with a space between their halves: an 8-digit word and the 4- or 8-digit word
    /// after it become one word ("XXXXXXXX+YYYY").</summary>
    public static List<string> GbaGlueWords(List<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var r = new List<string>(words.Count);
        for (int i = 0; i < words.Count; i++)
        {
            string w = words[i];
            if (w.Length == 8 && AllHex(w) && i + 1 < words.Count && words[i + 1].Length is 4 or 8 && AllHex(words[i + 1])) { r.Add(w + "+" + words[i + 1]); i++; }
            else r.Add(w);
        }
        return r;
    }
}
