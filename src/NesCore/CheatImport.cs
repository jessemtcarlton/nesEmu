using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NesCore;

/// <summary>Result of a cheat import: the parsed cheats plus how many entries / lines could not be used.</summary>
public sealed class CheatImportResult
{
    public readonly List<Cheat> Cheats = new();
    public int Skipped;
    /// <summary>A few reasons for skipped entries (for the UI / tests), at most <see cref="MaxNotes"/>.</summary>
    public readonly List<string> Notes = new();
    public const int MaxNotes = 20;
    internal void Skip(string why) { Skipped++; if (Notes.Count < MaxNotes) Notes.Add(why); }
    public string Summary => $"{Cheats.Count} cheat(s) imported, {Skipped} skipped";
}

/// <summary>
/// Cheat importers: RetroArch <c>.cht</c> files (FCEUmm/Nestopia style <c>cheatN_code</c> entries, '+'-joined multi-codes, and
/// RetroArch's emulator-independent RAM cheats <c>cheatN_address/value/memory_search_size/...</c>) and lenient pasted lists
/// (GameHacking.org copies: "Description  CODE" / "CODE description" / a description line followed by its code lines;
/// Game Genie, "AAAA:VV", "AAAA?CC:VV", "AAAA=VV" and Pro Action Replay "00AAAAVV" RAM writes).
/// </summary>
public static class CheatImport
{
    static readonly Regex RetroArchKey = new(@"^\s*(cheats\s*=|cheat\d+_\w+\s*=)", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>True when the text looks like a RetroArch .cht file.</summary>
    public static bool IsRetroArch(string text) => RetroArchKey.IsMatch(text);

    /// <summary>Parses either format (auto-detected), with the codes of <paramref name="system"/>.</summary>
    public static CheatImportResult Parse(string text, Systems.ConsoleSystem system = Systems.ConsoleSystem.Nes)
        => IsRetroArch(text) ? ParseRetroArch(text, system) : ParseList(text, system);

    /// <summary>One code of <paramref name="system"/> (the NES: <see cref="TryParseCode(string, out Cheat?, out string)"/>;
    /// another system: <see cref="CheatCodes.TryParse"/>).</summary>
    public static bool TryParseCode(Systems.ConsoleSystem system, string token, out Cheat? cheat, out string error)
        => system == Systems.ConsoleSystem.Nes ? TryParseCode(token, out cheat, out error) : CheatCodes.TryParse(system, token, out cheat, out error);

    // ------------------------------------------------------------------ single codes (lenient)

    const string GgLetters = "APZLGITYEOXUKSVN";

    /// <summary>
    /// Parses one code in any supported spelling: Game Genie (also "SXI-OPO"), "AAAA:VV" (addresses below $8000 become RAM
    /// writes "AAAA=VV", as in FCEUX/RetroArch), "AAAA?CC:VV", "AAAA=VV", PAR "00AAAAVV" / "AAAA00VV" (RAM), optional '$'.
    /// Several codes may be joined with '+'.
    /// </summary>
    public static bool TryParseCode(string token, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        string s = (token ?? "").Trim().Trim(',', ';', '(', ')', '[', ']').ToUpperInvariant().Replace("$", "");
        if (s.Length == 0) { error = "empty code"; return false; }
        if (s.Contains('+'))
        {
            var parts = new List<Cheat>();
            foreach (var p in s.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!TryParseCode(p, out var pc, out error)) { error = $"'{p}': {error}"; return false; }
                parts.Add(pc!);
            }
            if (parts.Count == 0) { error = "empty code"; return false; }
            cheat = Cheat.Combine(parts);
            return true;
        }
        // Game Genie with dashes / spaces between letter groups
        string gg = s.Replace("-", "").Replace(" ", "");
        if ((gg.Length == 6 || gg.Length == 8) && gg.All(GgLetters.Contains))
            return CheatSet.TryParse(gg, out cheat, out error);
        // AAAA:VV below $8000 = RAM write
        int colon = s.IndexOf(':');
        if (colon > 0 && s.IndexOf('?') < 0 && s.IndexOf('=') < 0
            && int.TryParse(s[..colon], NumberStyles.HexNumber, null, out int a) && a < 0x8000)
            return CheatSet.TryParse($"{a:X4}={s[(colon + 1)..]}", out cheat, out error);
        // Pro Action Replay: 8 hex digits, 00AAAAVV (or AAAA00VV) RAM write
        if (s.Length == 8 && s.All(Uri.IsHexDigit))
        {
            int x = int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            int a1 = (x >> 8) & 0xFFFF, v1 = x & 0xFF;              // 00AAAAVV
            int a2 = (x >> 16) & 0xFFFF, v2 = x & 0xFF;             // AAAA00VV
            bool ok1 = (x >> 24) == 0, ok2 = ((x >> 8) & 0xFF) == 0;
            static bool Wram(int ad) => ad < 0x800 || (ad >= 0x6000 && ad < 0x8000);
            static bool AnyRam(int ad) => ad < 0x2000 || (ad >= 0x6000 && ad < 0x8000);
            int addr = ok1 && Wram(a1) ? a1 : ok2 && Wram(a2) ? a2 : ok1 && AnyRam(a1) ? a1 : ok2 && AnyRam(a2) ? a2 : -1;
            int val = addr == a1 && ok1 ? v1 : v2; // (same byte either way)
            if (addr < 0) { error = "8-digit code is not a PAR RAM write (00AAAAVV)"; return false; }
            return CheatSet.TryParse($"{addr:X4}={val:X2}", out cheat, out error);
        }
        return CheatSet.TryParse(s, out cheat, out error);
    }

    // ------------------------------------------------------------------ RetroArch .cht

    /// <summary>Parses a RetroArch .cht file. Entries keep the file's enable flag; empty / unsupported entries are skipped.</summary>
    public static CheatImportResult ParseRetroArch(string text, Systems.ConsoleSystem system = Systems.ConsoleSystem.Nes)
    {
        var res = new CheatImportResult();
        var entries = new SortedDictionary<int, Dictionary<string, string>>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            string key = line[..eq].Trim().ToLowerInvariant();
            string val = line[(eq + 1)..].Trim();
            if (val.Length >= 2 && val[0] == '"' && val[^1] == '"') val = val[1..^1];
            if (!key.StartsWith("cheat", StringComparison.Ordinal) || key == "cheats") continue;
            int us = key.IndexOf('_');
            if (us < 0 || !int.TryParse(key.AsSpan(5, us - 5), out int idx)) continue;
            if (!entries.TryGetValue(idx, out var e)) entries[idx] = e = new Dictionary<string, string>();
            e[key[(us + 1)..]] = val;
        }
        foreach (var (idx, e) in entries)
        {
            string desc = e.GetValueOrDefault("desc", "").Trim();
            bool enabled = e.GetValueOrDefault("enable", "false").Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            string code = e.GetValueOrDefault("code", "").Trim();
            string label = desc.Length > 0 ? desc : "cheat" + idx;
            Cheat? c;
            if (code.Length > 0)
            {
                if (!TryParseCode(system, code, out c, out var err)) { res.Skip($"{label}: {err}"); continue; }
            }
            else if (e.ContainsKey("address"))
            {
                // RetroArch's own RAM cheats name an offset in the libretro core's memory map, which is the CPU's address only
                // for the NES cores
                if (system != Systems.ConsoleSystem.Nes) { res.Skip($"{label}: RetroArch RAM cheats (address and value) are read for NES games only"); continue; }
                if (!TryRetroArchRam(e, out c, out var err)) { res.Skip($"{label}: {err}"); continue; }
            }
            else { res.Skip($"{label}: no code"); continue; }
            c!.Description = desc;
            c.Enabled = enabled;
            res.Cheats.Add(c);
        }
        return res;
    }

    /// <summary>RetroArch's own RAM cheats (handler 1): address/value in decimal, size 3 = 8 bit, 4 = 16 bit, 5 = 32 bit; only "set" (type 1).</summary>
    static bool TryRetroArchRam(Dictionary<string, string> e, out Cheat? cheat, out string error)
    {
        cheat = null; error = "";
        int I(string k, int def) => int.TryParse(e.GetValueOrDefault(k, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
        int type = I("cheat_type", 1);
        if (type != 1) { error = "only 'set value' RAM cheats are supported (cheat_type " + type + ")"; return false; }
        int size = I("memory_search_size", 3);
        int bytes = size switch { 3 => 1, 4 => 2, 5 => 4, _ => 0 };
        if (bytes == 0) { error = "bit-sized RAM cheats are not supported"; return false; }
        bool big = e.GetValueOrDefault("big_endian", "false").Equals("true", StringComparison.OrdinalIgnoreCase);
        int addr = I("address", -1);
        long value = long.TryParse(e.GetValueOrDefault("value", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out long lv) ? lv : -1;
        if (addr < 0 || value < 0) { error = "bad address/value"; return false; }
        int count = Math.Clamp(I("repeat_count", 1), 1, 256), addAddr = I("repeat_add_to_address", 1), addVal = I("repeat_add_to_value", 0);
        var parts = new List<Cheat>();
        for (int r = 0; r < count; r++)
        {
            int a0 = addr + r * addAddr * bytes;
            long v0 = value + (long)r * addVal;
            for (int b = 0; b < bytes; b++)
            {
                int sh = big ? (bytes - 1 - b) * 8 : b * 8;
                if (!CheatSet.TryParse($"{a0 + b:X4}={(v0 >> sh) & 0xFF:X2}", out var p, out error)) return false;
                parts.Add(p!);
            }
        }
        cheat = Cheat.Combine(parts);
        return true;
    }

    // ------------------------------------------------------------------ pasted lists

    /// <summary>
    /// Lenient list import: one cheat per line, codes anywhere on the line (several codes on a line form one multi-code cheat),
    /// the remaining text is the description. A line with only text is the description of the code-only lines that follow it
    /// (grouped into one cheat, like GameHacking.org's multi-line codes) until the next text line or blank line.
    /// Other lines are skipped and counted.
    /// </summary>
    public static CheatImportResult ParseList(string text, Systems.ConsoleSystem system = Systems.ConsoleSystem.Nes)
    {
        var res = new CheatImportResult();
        string? pendingDesc = null;
        List<Cheat>? group = null;
        bool pendingUsed = false;

        void FlushGroup()
        {
            if (group is { Count: > 0 })
            {
                var c = Cheat.Combine(group);
                c.Description = pendingDesc ?? "";
                c.Enabled = false;
                res.Cheats.Add(c);
            }
            group = null;
        }
        void EndPending()
        {
            FlushGroup();
            if (pendingDesc != null && !pendingUsed) res.Skip("no code for: " + pendingDesc);
            pendingDesc = null; pendingUsed = false;
        }

        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { EndPending(); continue; }
            if (line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line[0] == '+' || line[0] == '-') // our own "+ CODE description" format
            {
                var rest = line[1..].TrimStart();
                int sp0 = rest.IndexOfAny(new[] { ' ', '\t' });
                string first = sp0 < 0 ? rest : rest[..sp0];
                if (TryParseCode(system, first, out var own, out _))
                {
                    EndPending();
                    own!.Description = sp0 < 0 ? "" : rest[(sp0 + 1)..].Trim();
                    own.Enabled = false;
                    res.Cheats.Add(own);
                    continue;
                }
            }

            var tokens = Tokenize(line, system);
            var codes = new List<Cheat>();
            var words = new List<string>();
            bool onlyToken = tokens.Count == 1;
            foreach (var t in tokens)
            {
                if (LooksLikeCode(t, onlyToken, system) && TryParseCode(system, t, out var c, out _)) codes.Add(c!);
                else words.Add(t);
            }
            string desc = CleanDescription(string.Join(" ", words));
            if (codes.Count == 0)
            {
                // a description line (starts a new group)
                EndPending();
                if (desc.Length > 0 && !LooksLikeBrokenCode(line)) pendingDesc = desc;
                else res.Skip("not a code: " + line);
                continue;
            }
            if (desc.Length == 0 && pendingDesc != null)
            {
                (group ??= new()).AddRange(codes);
                pendingUsed = true;
                continue;
            }
            EndPending();
            var cheat = Cheat.Combine(codes);
            cheat.Description = desc;
            cheat.Enabled = false;
            res.Cheats.Add(cheat);
        }
        EndPending();
        return res;
    }

    /// <summary>Splits on whitespace, keeping "A + B" / "A+B" joined codes together as one token.</summary>
    static List<string> Tokenize(string line, Systems.ConsoleSystem system = Systems.ConsoleSystem.Nes)
    {
        var raw = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (CheatCodes.FamilyOf(system) is CheatFamily.GameBoyAdvance or CheatFamily.Nintendo64) raw = CheatCodes.GbaGlueWords(raw); // "XXXXXXXX YYYY" as one code
        var r = new List<string>();
        for (int i = 0; i < raw.Count; i++)
        {
            string t = raw[i];
            // "CODE + CODE": glue around a lone '+'
            while (i + 2 < raw.Count && raw[i + 1] == "+" && LooksLikeCode(t.Split('+').Last(), false, system) && LooksLikeCode(raw[i + 2], false, system))
            {
                t = t + "+" + raw[i + 2];
                i += 2;
            }
            r.Add(t);
        }
        return r;
    }

    static readonly Regex CodeShape = new(@"^\$?([0-9A-F]{4}(\?[0-9A-F]{1,2})?[:=][0-9A-F]{1,2}|[0-9A-F]{8}|[A-Z]{3}-?[A-Z]{3}(-?[A-Z]{2})?)$", RegexOptions.IgnoreCase);

    /// <summary>
    /// Shape check before parsing a word as a code, so description words are not mistaken for Game Genie codes:
    /// letter-only codes must be written in capitals unless the word is alone on its line.
    /// </summary>
    static bool LooksLikeCode(string token, bool alone, Systems.ConsoleSystem system = Systems.ConsoleSystem.Nes)
    {
        string t = token.Trim(',', ';', '(', ')', '[', ']');
        if (t.Length == 0) return false;
        if (system != Systems.ConsoleSystem.Nes) return CheatCodes.LooksLikeCode(system, t, alone);
        foreach (var part in t.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!CodeShape.IsMatch(part)) return false;
            bool letters = part.All(ch => char.IsLetter(ch) || ch == '-');
            if (letters && !alone && part.Any(char.IsLower)) return false;
        }
        return true;
    }

    /// <summary>Lines that are clearly meant as codes but did not parse (e.g. "8123:ZZ") are reported, not used as descriptions.</summary>
    static bool LooksLikeBrokenCode(string line) => Regex.IsMatch(line, @"^\$?[0-9A-Fa-f]{2,5}[:=?]");

    static string CleanDescription(string d)
    {
        d = d.Trim().Trim('-', ':', '=', '|', '–', '—').Trim();
        var sb = new StringBuilder(d.Length);
        foreach (char ch in d) sb.Append(char.IsControl(ch) ? ' ' : ch);
        return sb.ToString().Trim();
    }
}
