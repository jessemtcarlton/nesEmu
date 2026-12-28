using System.Text.RegularExpressions;

namespace NesCore.Scripting;

public enum LuaTokenKind : byte { Keyword, String, Comment, Number, Api }

public readonly record struct LuaToken(int Start, int Length, LuaTokenKind Kind);

/// <summary>Editor helpers shared by the frontends: a small Lua lexer for syntax highlighting and the error-location parser.</summary>
public static partial class LuaSyntax
{
    static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "goto", "if", "in", "local", "nil", "not", "or",
        "repeat", "return", "then", "true", "until", "while",
    };

    /// <summary>Global tables and functions of the scripting API and the Lua standard library (highlighted as "Api").</summary>
    static readonly HashSet<string> ApiNames = new(StringComparer.Ordinal)
    {
        "emu", "memory", "gui", "joypad", "savestate", "ppu", "oam", "debugger", "mainmemory", "event", "client", "console", "bizstring",
        "movie", "input", "inputdisplay", "layers", "zapper", "sound", "rom", "FCEU", "memorysavestate", "bit", "bit32", "math", "string", "table", "os", "coroutine",
        "print", "pairs", "ipairs", "tostring", "tonumber", "type", "require", "dofile", "pcall", "error", "assert", "select", "next",
        "setmetatable", "getmetatable", "rawget", "rawset", "unpack", "loadstring", "load",
    };

    /// <summary>
    /// Lexes <paramref name="text"/> from the start (so long comments / strings opened above are known) up to <paramref name="end"/> and adds
    /// the tokens that overlap [<paramref name="from"/>, <paramref name="end"/>) to <paramref name="output"/> (clipped to that range).
    /// Linear time; a 1 MB file takes a few milliseconds.
    /// </summary>
    public static void Tokenize(string text, int from, int end, List<LuaToken> output)
    {
        end = Math.Min(end, text.Length);
        from = Math.Clamp(from, 0, end);
        int i = 0;
        void Emit(int s, int e, LuaTokenKind k)
        {
            if (e <= from || s >= end) return;
            int cs = Math.Max(s, from), ce = Math.Min(e, end);
            if (ce > cs) output.Add(new LuaToken(cs, ce - cs, k));
        }
        while (i < end)
        {
            char ch = text[i];
            if (ch == '-' && i + 1 < text.Length && text[i + 1] == '-')
            {
                int s = i;
                int lvl = LongBracket(text, i + 2);
                if (lvl >= 0) i = CloseLong(text, i + 2 + lvl + 2, lvl);
                else { while (i < text.Length && text[i] != '\n') i++; }
                Emit(s, i, LuaTokenKind.Comment);
                continue;
            }
            if (ch == '"' || ch == '\'')
            {
                int s = i++;
                while (i < text.Length && text[i] != ch && text[i] != '\n')
                {
                    if (text[i] == '\\' && i + 1 < text.Length) i++;
                    i++;
                }
                if (i < text.Length && text[i] == ch) i++;
                Emit(s, i, LuaTokenKind.String);
                continue;
            }
            if (ch == '[')
            {
                int lvl = LongBracket(text, i);
                if (lvl >= 0)
                {
                    int s = i;
                    i = CloseLong(text, i + lvl + 2, lvl);
                    Emit(s, i, LuaTokenKind.String);
                    continue;
                }
                i++;
                continue;
            }
            if (char.IsAsciiDigit(ch) || (ch == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                int s = i;
                if (ch == '0' && i + 1 < text.Length && (text[i + 1] == 'x' || text[i + 1] == 'X'))
                {
                    i += 2;
                    while (i < text.Length && (char.IsAsciiHexDigit(text[i]) || text[i] == '.')) i++;
                    if (i < text.Length && (text[i] == 'p' || text[i] == 'P')) { i++; if (i < text.Length && (text[i] == '+' || text[i] == '-')) i++; while (i < text.Length && char.IsAsciiDigit(text[i])) i++; }
                }
                else
                {
                    while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.')) i++;
                    if (i < text.Length && (text[i] == 'e' || text[i] == 'E')) { i++; if (i < text.Length && (text[i] == '+' || text[i] == '-')) i++; while (i < text.Length && char.IsAsciiDigit(text[i])) i++; }
                }
                Emit(s, i, LuaTokenKind.Number);
                continue;
            }
            if (char.IsAsciiLetter(ch) || ch == '_')
            {
                int s = i;
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_')) i++;
                if (i > from && s < end)
                {
                    var word = text.AsSpan(s, i - s);
                    // a name after '.' or ':' is a field, not a keyword / global
                    bool field = s > 0 && (text[s - 1] == '.' || text[s - 1] == ':') && !(s > 1 && text[s - 2] == '.');
                    if (!field)
                    {
                        var lookup = Keywords.GetAlternateLookup<ReadOnlySpan<char>>();
                        if (lookup.Contains(word)) Emit(s, i, LuaTokenKind.Keyword);
                        else if (ApiNames.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word)) Emit(s, i, LuaTokenKind.Api);
                    }
                }
                continue;
            }
            i++;
        }
    }

    /// <summary>Level of a long bracket "[==[" starting at <paramref name="i"/>, or -1.</summary>
    static int LongBracket(string t, int i)
    {
        if (i >= t.Length || t[i] != '[') return -1;
        int j = i + 1, lvl = 0;
        while (j < t.Length && t[j] == '=') { lvl++; j++; }
        return j < t.Length && t[j] == '[' ? lvl : -1;
    }

    /// <summary>Index just after the "]==]" closing a long bracket of level <paramref name="lvl"/>, searching from <paramref name="i"/> (or the text end).</summary>
    static int CloseLong(string t, int i, int lvl)
    {
        while (i < t.Length)
        {
            int k = t.IndexOf(']', i);
            if (k < 0) return t.Length;
            int j = k + 1, n = 0;
            while (j < t.Length && t[j] == '=') { n++; j++; }
            if (n == lvl && j < t.Length && t[j] == ']') return j + 1;
            i = k + 1;
        }
        return t.Length;
    }

    [GeneratedRegex(@"(?<chunk>[^\s:()][^:()\r\n]*):\((?<line>\d+),(?<col>\d+)(?:-\d+(?:,\d+)?)?\)")]
    private static partial Regex ErrorRx();

    /// <summary>
    /// Finds the source position in a MoonSharp error message, e.g. <c>myscript.lua:(12,5-9): attempt to index a nil value</c>
    /// -> chunk "myscript.lua", line 12, column 5. Returns false when the message has no position.
    /// </summary>
    public static bool TryParseError(string? message, out string chunk, out int line, out int column)
    {
        chunk = ""; line = column = 0;
        if (string.IsNullOrEmpty(message)) return false;
        var m = ErrorRx().Match(message);
        if (!m.Success) return false;
        chunk = m.Groups["chunk"].Value.Trim();
        if (chunk.StartsWith("Lua error: ", StringComparison.Ordinal)) chunk = chunk["Lua error: ".Length..];
        line = int.Parse(m.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture);
        column = int.Parse(m.Groups["col"].Value, System.Globalization.CultureInfo.InvariantCulture);
        return true;
    }
}
