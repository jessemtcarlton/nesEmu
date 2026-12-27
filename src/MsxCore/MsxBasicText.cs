using System.Globalization;
using System.Text;

namespace MsxCore;

/// <summary>
/// MSX-BASIC program text: turns a program saved as ASCII (SAVE "CAS:name",A, a .BAS file in ASCII) into the tokenized form
/// the interpreter runs, by the token table of the MSX BASIC reference (statements and operators 81h-FCh, functions FFh 81h-B0h)
/// and its number forms (0Eh line numbers, 11h-1Ah for 0-9, 0Fh a byte, 1Ch a word, 0Ch hexadecimal, 0Bh octal, 1Dh / 1Fh BCD
/// single / double).
/// </summary>
public static class MsxBasicText
{
    static readonly string[] Statements =
    [
        "END", "FOR", "NEXT", "DATA", "INPUT", "DIM", "READ", "LET", "GOTO", "RUN", "IF", "RESTORE", "GOSUB", "RETURN", "REM", "STOP",
        "PRINT", "CLEAR", "LIST", "NEW", "ON", "WAIT", "DEF", "POKE", "CONT", "CSAVE", "CLOAD", "OUT", "LPRINT", "LLIST", "CLS", "WIDTH",
        "ELSE", "TRON", "TROFF", "SWAP", "ERASE", "ERROR", "RESUME", "DELETE", "AUTO", "RENUM", "DEFSTR", "DEFINT", "DEFSNG", "DEFDBL",
        "LINE", "OPEN", "FIELD", "GET", "PUT", "CLOSE", "LOAD", "MERGE", "FILES", "LSET", "RSET", "SAVE", "LFILES", "CIRCLE", "COLOR",
        "DRAW", "PAINT", "BEEP", "PLAY", "PSET", "PRESET", "SOUND", "SCREEN", "VPOKE", "SPRITE", "VDP", "BASE", "CALL", "TIME", "KEY",
        "MAX", "MOTOR", "BLOAD", "BSAVE", "DSKO$", "SET", "NAME", "KILL", "IPL", "COPY", "CMD", "LOCATE", "TO", "THEN", "TAB(", "STEP",
        "USR", "FN", "SPC(", "NOT", "ERL", "ERR", "STRING$", "USING", "INSTR", "'", "VARPTR", "CSRLIN", "ATTR$", "DSKI$", "OFF", "INKEY$",
        "POINT", ">", "=", "<", "+", "-", "*", "/", "^", "AND", "OR", "XOR", "EQV", "IMP", "MOD", "\\",
    ];

    static readonly string[] Functions =
    [
        "LEFT$", "RIGHT$", "MID$", "SGN", "INT", "ABS", "SQR", "RND", "SIN", "LOG", "EXP", "COS", "TAN", "ATN", "FRE", "INP", "POS",
        "LEN", "STR$", "VAL", "ASC", "CHR$", "PEEK", "VPEEK", "SPACE$", "OCT$", "HEX$", "LPOS", "BIN$", "CINT", "CSNG", "CDBL", "FIX",
        "STICK", "STRIG", "PDL", "PAD", "DSKF", "FPOS", "CVI", "CVS", "CVD", "EOF", "LOC", "LOF", "MKI$", "MKS$", "MKD$",
    ];

    /// <summary>The keywords longest first, with their token bytes.</summary>
    static readonly (string Word, byte[] Code)[] Keywords = BuildKeywords();

    static (string, byte[])[] BuildKeywords()
    {
        var list = new List<(string, byte[])>();
        for (int i = 0; i < Statements.Length; i++) list.Add((Statements[i], [(byte)(0x81 + i)]));
        for (int i = 0; i < Functions.Length; i++) list.Add((Functions[i], [0xFF, (byte)(0x81 + i)]));
        list.Sort((a, b) => b.Item1.Length.CompareTo(a.Item1.Length));
        return [.. list];
    }

    /// <summary>The tokenized program for <paramref name="source"/> (one BASIC line per text line), linked as if loaded at
    /// <paramref name="start"/> (the byte after TXTTAB's leading 0), ending with the two-zero link.</summary>
    public static byte[] Tokenize(string source, int start = 0x8001)
    {
        var lines = new SortedDictionary<int, byte[]>();
        foreach (string raw in source.Split('\n'))
        {
            string line = raw.TrimEnd('\r', '\x1A');
            int i = 0;
            while (i < line.Length && line[i] == ' ') i++;
            int n0 = i;
            while (i < line.Length && char.IsAsciiDigit(line[i])) i++;
            if (i == n0) continue;
            int number = int.Parse(line.AsSpan(n0, i - n0), CultureInfo.InvariantCulture);
            if (number > 65529) continue;
            if (i < line.Length && line[i] == ' ') i++;
            lines[number] = TokenizeLine(line[i..]);
        }
        var r = new List<byte>();
        int at = start;
        foreach (var (number, code) in lines)
        {
            int next = at + 4 + code.Length + 1;
            r.Add((byte)next); r.Add((byte)(next >> 8));
            r.Add((byte)number); r.Add((byte)(number >> 8));
            r.AddRange(code);
            r.Add(0);
            at = next;
        }
        r.Add(0); r.Add(0);
        return [.. r];
    }

    /// <summary>One line's statements as tokens.</summary>
    public static byte[] TokenizeLine(string s)
    {
        var r = new List<byte>();
        int i = 0;
        bool lineNumbers = false; // after GOTO, GOSUB, THEN, ELSE, RESTORE, RESUME, RUN...: numbers are line numbers
        bool data = false, inName = false;
        while (i < s.Length)
        {
            char c = s[i];
            if (data)
            {
                if (c == '"')
                {
                    int q = s.IndexOf('"', i + 1);
                    q = q < 0 ? s.Length : q + 1;
                    foreach (char ch in s[i..q]) r.Add((byte)ch);
                    i = q;
                    continue;
                }
                if (c == ':') data = false;
                r.Add((byte)c); i++;
                continue;
            }
            if (c == '"')
            {
                int q = s.IndexOf('"', i + 1);
                q = q < 0 ? s.Length : q + 1;
                foreach (char ch in s[i..q]) r.Add((byte)ch);
                i = q;
                inName = lineNumbers = false;
                continue;
            }
            if (c == '\'')
            {
                r.Add((byte)':'); r.Add(0x8F); r.Add(0xE6);
                foreach (char ch in s[(i + 1)..]) r.Add((byte)ch);
                break;
            }
            if (inName && char.IsAsciiDigit(c)) { r.Add((byte)c); i++; continue; }
            inName = false;
            if (c == '?') { r.Add(0x91); i++; lineNumbers = false; continue; } // PRINT
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
            {
                i = Number(s, i, r, lineNumbers);
                continue;
            }
            if (c == '&' && i + 1 < s.Length && char.ToUpperInvariant(s[i + 1]) is 'H' or 'O')
            {
                bool hex = char.ToUpperInvariant(s[i + 1]) == 'H';
                int j = i + 2, v = 0;
                while (j < s.Length && (hex ? Uri.IsHexDigit(s[j]) : s[j] is >= '0' and <= '7')) { v = (v * (hex ? 16 : 8) + Uri.FromHex(s[j])) & 0xFFFF; j++; }
                r.Add(hex ? (byte)0x0C : (byte)0x0B); r.Add((byte)v); r.Add((byte)(v >> 8));
                i = j;
                lineNumbers = false;
                continue;
            }
            var kw = Match(s, i);
            if (kw.Word != null)
            {
                string w = kw.Word;
                i += w.Length;
                if (w == "ELSE") { r.Add((byte)':'); r.Add(0xA1); lineNumbers = true; continue; }
                r.AddRange(kw.Code!);
                if (w is "REM") { foreach (char ch in s[i..]) r.Add((byte)ch); break; }
                if (w is "DATA") { data = true; continue; }
                lineNumbers = w is "GOTO" or "GOSUB" or "THEN" or "RESTORE" or "RESUME" or "RUN" or "LIST" or "LLIST" or "DELETE" or "RENUM";
                continue;
            }
            if (char.IsAsciiLetter(c)) { r.Add((byte)char.ToUpperInvariant(c)); i++; inName = true; lineNumbers = false; continue; }
            if (c is not (',' or ' ')) lineNumbers = false;
            r.Add((byte)c);
            i++;
        }
        return [.. r];
    }

    static (string? Word, byte[]? Code) Match(string s, int i)
    {
        foreach (var (w, code) in Keywords)
            if (i + w.Length <= s.Length && string.Compare(s, i, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) == 0) return (w, code);
        return (null, null);
    }

    static int Number(string s, int i, List<byte> r, bool lineNumber)
    {
        int j = i;
        while (j < s.Length && (char.IsAsciiDigit(s[j]) || s[j] == '.')) j++;
        bool exponent = false;
        if (j < s.Length && char.ToUpperInvariant(s[j]) is 'E' or 'D' && j + 1 < s.Length && (char.IsAsciiDigit(s[j + 1]) || s[j + 1] is '+' or '-'))
        {
            exponent = true;
            j += 2;
            while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
        }
        string text = s[i..j];
        char suffix = j < s.Length && s[j] is '%' or '!' or '#' ? s[j] : '\0';
        if (suffix != '\0') j++;
        double v = double.Parse(text.Replace('D', 'E').Replace('d', 'E'), NumberStyles.Float, CultureInfo.InvariantCulture);
        bool integer = !text.Contains('.', StringComparison.Ordinal) && !exponent && v <= 32767 && suffix is '\0' or '%';
        if (lineNumber && integer)
        {
            r.Add(0x0E); r.Add((byte)v); r.Add((byte)((int)v >> 8));
        }
        else if (integer)
        {
            int n = (int)v;
            if (n < 10) r.Add((byte)(0x11 + n));
            else if (n < 256) { r.Add(0x0F); r.Add((byte)n); }
            else { r.Add(0x1C); r.Add((byte)n); r.Add((byte)(n >> 8)); }
        }
        else
        {
            bool single = suffix == '!';
            r.Add(single ? (byte)0x1D : (byte)0x1F);
            r.AddRange(Bcd(v, single ? 3 : 7));
        }
        return j;
    }

    /// <summary>A number in the BCD format: the exponent byte (40h = 10^0), then the mantissa's digits two to a byte.</summary>
    public static byte[] Bcd(double v, int mantissaBytes)
    {
        var r = new byte[mantissaBytes + 1];
        if (v == 0) return r;
        string e = Math.Abs(v).ToString("E" + (mantissaBytes * 2 - 1), CultureInfo.InvariantCulture);
        int ep = e.IndexOf('E', StringComparison.Ordinal);
        string digits = e[..ep].Replace(".", "", StringComparison.Ordinal);
        int exp = int.Parse(e[(ep + 1)..], CultureInfo.InvariantCulture) + 1;
        r[0] = (byte)((exp + 0x40) | (v < 0 ? 0x80 : 0));
        for (int k = 0; k < mantissaBytes; k++) r[1 + k] = (byte)((digits[k * 2] - '0') << 4 | (digits[k * 2 + 1] - '0'));
        return r;
    }

    /// <summary>The tokenized program at the start of <paramref name="text"/> (a CSAVE block, a disk file after its FFh) with its
    /// line links rewritten for loading at <paramref name="origin"/>: each line's end is found by its bytes (a 0 ends a line;
    /// number constants carry their bytes, which may be 0), not by the links saved, which belong to where it was saved from.
    /// The result ends with the 00 00 link; null when the text is not a program.</summary>
    public static byte[]? Relink(ReadOnlySpan<byte> text, int origin = 0x8001)
    {
        var r = new List<byte>();
        int i = 0;
        while (true)
        {
            if (i + 2 > text.Length) return r.Count > 0 ? Finish(r) : null;
            if (text[i] == 0 && text[i + 1] == 0) return r.Count > 0 ? Finish(r) : null;
            if (i + 4 > text.Length) return null;
            int start = i;
            i += 4;
            bool raw = false, quote = false, toColon = false;
            while (true)
            {
                if (i >= text.Length) return null;
                byte b = text[i];
                if (b == 0) break;
                if (quote) { if (b == 0x22) quote = false; i++; continue; }
                if (raw) { i++; if (b == 0x22) quote = true; else if (b == (byte)':' && toColon) raw = false; continue; }
                i++;
                switch (b)
                {
                    case 0x22: quote = true; break;
                    case 0x8F: raw = true; toColon = false; break; // REM: the rest of the line
                    case 0x84: raw = true; toColon = true; break; // DATA: to the next colon
                    case 0x0B or 0x0C or 0x0D or 0x0E or 0x1C: i += 2; break;
                    case 0x0F or 0xFF: i += 1; break;
                    case 0x1D: i += 4; break;
                    case 0x1F: i += 8; break;
                }
            }
            int length = i + 1 - start;
            int next = origin + r.Count + length;
            r.Add((byte)next); r.Add((byte)(next >> 8));
            for (int k = start + 2; k <= i; k++) r.Add(text[k]);
            i++;
        }
    }

    static byte[] Finish(List<byte> r) { r.Add(0); r.Add(0); return [.. r]; }

    /// <summary>True when <paramref name="text"/> reads as an ASCII BASIC program (its first line starts with a line number).</summary>
    public static bool LooksLikeAscii(ReadOnlySpan<byte> text)
    {
        int i = 0;
        while (i < text.Length && text[i] is (byte)' ' or (byte)'\r' or (byte)'\n') i++;
        int d = i;
        while (i < text.Length && text[i] is >= (byte)'0' and <= (byte)'9') i++;
        return i > d && i < text.Length && text[i] is (byte)' ' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z';
    }

    /// <summary>Latin-1 text of a file's bytes, up to the end-of-file mark (1Ah).</summary>
    public static string AsciiOf(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0x1A);
        return Encoding.Latin1.GetString(end >= 0 ? bytes[..end] : bytes);
    }
}
