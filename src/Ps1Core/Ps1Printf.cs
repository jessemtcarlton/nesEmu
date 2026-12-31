using System.Globalization;
using System.Text;

namespace Ps1Core;

/// <summary>
/// The built-in BIOS's printf (psx-spx "A(3Fh) Printf"): %c %s %d %i %D %u %U %o %O %x %X %p %n, the flags + space - # 0,
/// a width and a precision (digits or *), h and l. Only the TTY sees the result.
/// </summary>
public static class Ps1Printf
{
    /// <summary>Formats <paramref name="fmt"/>, taking each argument from <paramref name="next"/> and reading strings with
    /// <paramref name="text"/>.</summary>
    public static string Format(string fmt, Func<uint> next, Func<uint, string> text)
    {
        ArgumentNullException.ThrowIfNull(fmt);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(text);
        var sb = new StringBuilder();
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c != '%' || i + 1 >= fmt.Length) { sb.Append(c); continue; }
            i++;
            bool left = false, plus = false, space = false, alt = false, zero = false, half = false;
            for (; i < fmt.Length; i++)
            {
                char f = fmt[i];
                if (f == '-') left = true;
                else if (f == '+') plus = true;
                else if (f == ' ') space = true;
                else if (f == '#') alt = true;
                else if (f == '0') zero = true;
                else break;
            }
            int width = -1, prec = -1;
            if (i < fmt.Length && fmt[i] == '*') { width = (int)next(); if (width < 0) { left = true; width = -width; } i++; }
            else while (i < fmt.Length && char.IsAsciiDigit(fmt[i])) width = Math.Max(width, 0) * 10 + fmt[i++] - '0';
            if (i < fmt.Length && fmt[i] == '.')
            {
                i++;
                prec = 0;
                if (i < fmt.Length && fmt[i] == '*') { prec = (int)next(); i++; }
                else while (i < fmt.Length && char.IsAsciiDigit(fmt[i])) prec = prec * 10 + fmt[i++] - '0';
            }
            while (i < fmt.Length && fmt[i] is 'h' or 'l' or 'L') { if (fmt[i] == 'h') half = true; i++; }
            if (i >= fmt.Length) break;
            char conv = fmt[i];
            string body;
            switch (conv)
            {
                case '%': sb.Append('%'); continue;
                case 'c': body = ((char)(next() & 0xFF)).ToString(); break;
                case 's':
                    body = text(next());
                    if (prec >= 0 && body.Length > prec) body = body[..prec];
                    break;
                case 'd': case 'i': case 'D':
                    {
                        int v = half && conv != 'D' ? (short)next() : (int)next();
                        body = Math.Abs((long)v).ToString(CultureInfo.InvariantCulture);
                        if (prec > body.Length) body = body.PadLeft(prec, '0');
                        body = (v < 0 ? "-" : plus ? "+" : space ? " " : "") + body;
                        break;
                    }
                case 'u': case 'U': body = Digits(half && conv == 'u' ? (uint)(short)next() : next(), 10, prec, false); break;
                case 'o': case 'O': body = (alt ? "0" : "") + Digits(next(), 8, prec, false); break;
                case 'x': case 'p': body = (alt ? "0x" : "") + Digits(next(), 16, prec, false); break;
                case 'X': body = (alt ? "0X" : "") + Digits(next(), 16, prec, true); break;
                case 'n': next(); continue;
                default: sb.Append('%').Append(conv); continue;
            }
            if (width > body.Length)
            {
                if (left) body = body.PadRight(width);
                else if (zero && conv != 's' && conv != 'c') body = body.PadLeft(width, '0');
                else body = body.PadLeft(width);
            }
            sb.Append(body);
        }
        return sb.ToString();
    }

    static string Digits(uint v, int radix, int prec, bool upper)
    {
        string s = radix switch
        {
            8 => Convert.ToString(v, 8),
            16 => v.ToString(upper ? "X" : "x", CultureInfo.InvariantCulture),
            _ => v.ToString(CultureInfo.InvariantCulture),
        };
        return prec > s.Length ? s.PadLeft(prec, '0') : s;
    }
}
