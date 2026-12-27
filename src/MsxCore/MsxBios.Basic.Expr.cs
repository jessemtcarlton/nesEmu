using System.Globalization;
using System.Text;

namespace MsxCore;

// MSX-BASIC's expressions, numbers and variables (see MsxBios.Basic.cs).
public sealed partial class MsxBios
{
    /// <summary>A value: T is its type as VALTYP gives it (2 integer, 4 single, 8 double, 3 string).</summary>
    readonly record struct Val(byte T, double N, string? S, int Literal = 0)
    {
        public static Val Int(double n) => new(2, n, null);
        public static Val Dbl(double n) => new(8, n, null);
        public static Val Str(string s) => new(3, 0, s);
    }

    const byte FnLeft = 0x81, FnRight = 0x82, FnMid = 0x83, FnStrig = 0xA3;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ the entry points

    Val Expr() => Imp();

    double Num()
    {
        var v = Expr();
        if (v.T == 3) throw Err(13);
        return v.N;
    }

    string Str()
    {
        var v = Expr();
        if (v.T != 3) throw Err(13);
        return v.S!;
    }

    /// <summary>A number as an integer (the fraction dropped), -32768 to 32767.</summary>
    int IntArg()
    {
        double d = Math.Truncate(Num());
        if (d < -32768 || d > 32767) throw Err(6);
        return (int)d;
    }

    /// <summary>An address or a 16-bit value: -32768 to 65535, as 0 to 65535.</summary>
    int Word()
    {
        double d = Math.Truncate(Num());
        if (d < -32768 || d > 65535) throw Err(6);
        return (int)d & 0xFFFF;
    }

    byte ByteArg()
    {
        double d = Math.Truncate(Num());
        if (d < 0 || d > 255) throw Illegal;
        return (byte)d;
    }

    static int ToInt16(double v)
    {
        double d = Math.Truncate(v);
        if (d < -32768 || d > 65535) throw Err(6);
        return (short)(int)d;
    }

    static Val Bool(bool b) => Val.Int(b ? -1 : 0);

    // ------------------------------------------------------------------ the operators, lowest first

    Val Imp()
    {
        var a = Eqv();
        while (Accept(TkImp)) { var b = Eqv(); a = Val.Int((short)(~ToInt16(N(a)) | ToInt16(N(b)))); }
        return a;
    }

    Val Eqv()
    {
        var a = Xor();
        while (Accept(TkEqv)) { var b = Xor(); a = Val.Int((short)~(ToInt16(N(a)) ^ ToInt16(N(b)))); }
        return a;
    }

    Val Xor()
    {
        var a = Or();
        while (Accept(TkXor)) { var b = Or(); a = Val.Int((short)(ToInt16(N(a)) ^ ToInt16(N(b)))); }
        return a;
    }

    Val Or()
    {
        var a = And();
        while (Accept(TkOr)) { var b = And(); a = Val.Int((short)(ToInt16(N(a)) | ToInt16(N(b)))); Cost(150); }
        return a;
    }

    Val And()
    {
        var a = Not();
        while (Accept(TkAnd)) { var b = Not(); a = Val.Int((short)(ToInt16(N(a)) & ToInt16(N(b)))); Cost(150); }
        return a;
    }

    Val Not()
    {
        if (Accept(TkNot)) { var a = Not(); return Val.Int((short)~ToInt16(N(a))); }
        return Relation();
    }

    static double N(Val v) => v.T == 3 ? throw Err(13) : v.N;

    Val Relation()
    {
        var a = AddSub();
        while (true)
        {
            int rel = 0; // bit 0 <, bit 1 =, bit 2 >
            while (true)
            {
                byte c = Cur();
                if (c == TkLt) rel |= 1; else if (c == TkEq) rel |= 2; else if (c == TkGt) rel |= 4; else break;
                _txt++;
            }
            if (rel == 0) return a;
            var b = AddSub();
            if ((a.T == 3) != (b.T == 3)) throw Err(13);
            int cmp = a.T == 3 ? string.CompareOrdinal(a.S, b.S) : a.N.CompareTo(b.N);
            bool r = (cmp < 0 && (rel & 1) != 0) || (cmp == 0 && (rel & 2) != 0) || (cmp > 0 && (rel & 4) != 0);
            Cost(a.T == 2 && b.T == 2 ? 150 : 500);
            a = Bool(r);
        }
    }

    Val AddSub()
    {
        var a = Mod();
        while (true)
        {
            if (Accept(TkPlus))
            {
                var b = Mod();
                if (a.T == 3 || b.T == 3)
                {
                    if (a.T != 3 || b.T != 3) throw Err(13);
                    if (a.S!.Length + b.S!.Length > 255) throw Err(15);
                    a = Val.Str(a.S + b.S);
                    Cost(400);
                }
                else a = Arith(a, b, a.N + b.N);
            }
            else if (Accept(TkMinus)) { var b = Mod(); a = Arith(a, b, N(a) - N(b)); }
            else return a;
        }
    }

    /// <summary>The result of + - * with the operands' types: integers stay integers while they fit.</summary>
    Val Arith(Val a, Val b, double r, int cost = 0)
    {
        if (a.T == 3 || b.T == 3) throw Err(13);
        if (a.T == 2 && b.T == 2)
        {
            Cost(cost > 0 ? cost / 4 : 150);
            return r is >= -32768 and <= 32767 ? Val.Int(r) : new Val(4, r, null);
        }
        Cost(cost > 0 ? cost : 700);
        byte t = a.T == 8 || b.T == 8 ? (byte)8 : (byte)4;
        if (double.IsInfinity(r) || Math.Abs(r) >= 1e63) throw Err(6);
        return new Val(t, t == 4 ? RoundDigits(r, 6) : r, null);
    }

    Val Mod()
    {
        var a = IntDiv();
        while (Accept(TkMod))
        {
            var b = IntDiv();
            int x = ToInt16(N(a)), y = ToInt16(N(b));
            if (y == 0) throw Err(11);
            a = Val.Int(x % y);
            Cost(600);
        }
        return a;
    }

    Val IntDiv()
    {
        var a = MulDiv();
        while (Accept(TkIdiv))
        {
            var b = MulDiv();
            int x = ToInt16(N(a)), y = ToInt16(N(b));
            if (y == 0) throw Err(11);
            a = Val.Int(x / y);
            Cost(600);
        }
        return a;
    }

    Val MulDiv()
    {
        var a = Negate();
        while (true)
        {
            if (Accept(TkMul)) { var b = Negate(); a = Arith(a, b, N(a) * N(b), 1500); }
            else if (Accept(TkDiv))
            {
                var b = Negate();
                if (N(b) == 0) throw Err(11);
                double r = N(a) / N(b);
                byte t = a.T == 8 || b.T == 8 || (a.T == 2 && b.T == 2) ? (byte)8 : (byte)4;
                Cost(2500);
                a = new Val(t, t == 4 ? RoundDigits(r, 6) : r, null);
            }
            else return a;
        }
    }

    Val Negate()
    {
        if (Accept(TkMinus))
        {
            var a = Negate();
            if (a.T == 3) throw Err(13);
            return a.T == 2 && a.N == -32768 ? new Val(4, 32768, null) : a with { N = -a.N };
        }
        if (Accept(TkPlus)) return Negate();
        return Power();
    }

    Val Power()
    {
        var a = Primary();
        while (Accept(TkPow))
        {
            Val b;
            if (Accept(TkMinus)) { var x = Primary(); b = x with { N = -N(x) }; }
            else b = Primary();
            double r = Math.Pow(N(a), N(b));
            if (double.IsNaN(r)) throw Illegal;
            Cost(15000);
            byte t = a.T == 4 && b.T != 8 || b.T == 4 && a.T != 8 ? (byte)4 : (byte)8;
            if (a.T == 2 && b.T == 2) t = 8;
            a = new Val(t, r, null);
        }
        return a;
    }

    // ------------------------------------------------------------------ the operands

    Val Primary()
    {
        byte c = Cur();
        Cost(150);
        switch (c)
        {
            case (byte)'(': { _txt++; var v = Expr(); Expect((byte)')'); return v; }
            case 0x22:
                {
                    _txt++;
                    int at = _txt;
                    var sb = new StringBuilder();
                    while (Tx(_txt) != 0 && Tx(_txt) != 0x22) sb.Append((char)Tx(_txt++));
                    if (Tx(_txt) == 0x22) _txt++;
                    // the text in the program: an assignment points the variable at it (the EvalText scratch copy is not kept)
                    return new Val(3, 0, sb.ToString(), _evalScratch ? 0 : at);
                }
            case >= 0x11 and <= 0x1A: _txt++; return Val.Int(c - 0x11);
            case 0x0F: { _txt += 2; return Val.Int(Tx(_txt - 1)); }
            case 0x1C: { _txt += 3; return Val.Int((short)PeekW(_txt - 2)); }
            case 0x0B: case 0x0C: { _txt += 3; return Val.Int((short)PeekW(_txt - 2)); }
            case 0x0E: case 0x0D: { int n = LineRef(); return new Val(4, n, null); }
            case 0x1D: { double d = LoadBcd(_txt + 1, 4); _txt += 5; return new Val(4, d, null); }
            case 0x1F: { double d = LoadBcd(_txt + 1, 8); _txt += 9; return new Val(8, d, null); }
            case (byte)'&': return AmpersandNumber();
            case (byte)'.': case >= (byte)'0' and <= (byte)'9': return AsciiNumber();
            case TkFunc: _txt++; return Function(Next());
            case TkUsr:
                {
                    _txt++;
                    int n = Cur() is >= 0x11 and <= 0x1A ? Next() - 0x11 : 0;
                    Expect((byte)'(');
                    var arg = Expr();
                    Expect((byte)')');
                    return Usr(n, arg);
                }
            case TkFn: _txt++; return CallFn();
            case TkString:
                {
                    _txt++;
                    Expect((byte)'(');
                    int n = ByteArg();
                    Expect((byte)',');
                    var x = Expr();
                    Expect((byte)')');
                    char ch = x.T == 3 ? (x.S!.Length > 0 ? x.S[0] : throw Illegal) : (char)ToByte(x.N);
                    return Val.Str(new string(ch, n));
                }
            case TkInstr:
                {
                    _txt++;
                    Expect((byte)'(');
                    var first = Expr();
                    int start = 1;
                    string a;
                    if (first.T != 3) { start = ToByte(first.N); if (start < 1) throw Illegal; Expect((byte)','); a = Str(); }
                    else a = first.S!;
                    Expect((byte)',');
                    string b = Str();
                    Expect((byte)')');
                    if (start > a.Length) return Val.Int(0);
                    if (b.Length == 0) return Val.Int(start);
                    int at = a.IndexOf(b, start - 1, StringComparison.Ordinal);
                    return Val.Int(at + 1);
                }
            case TkVarptr:
                {
                    _txt++;
                    Expect((byte)'(');
                    if (Accept((byte)'#')) { Num(); Expect((byte)')'); return Val.Int(0); }
                    var (addr, _) = VarRef(false);
                    Expect((byte)')');
                    return Val.Int((short)addr);
                }
            case TkCsrlin: _txt++; return Val.Int(Peek(Csry) - 1);
            case TkInput when Tx(_txt + 1) == (byte)'$':
                {
                    // INPUT$(n[,#f]): n keys, waited for (the statement runs again until they are there)
                    _txt += 2;
                    Expect((byte)'(');
                    int n = IntArg();
                    if (Accept((byte)',')) { Accept((byte)'#'); IntArg(); }
                    Expect((byte)')');
                    if (n is < 1 or > 255) throw Illegal;
                    int ring = KeybufEnd - Keybuf, waiting = ((PeekW(Putpnt) - PeekW(Getpnt)) % ring + ring) % ring;
                    if (waiting < n) throw new BasicWait();
                    var sb = new StringBuilder();
                    for (int i = 0; i < n; i++) sb.Append((char)TakeKey());
                    return Val.Str(sb.ToString());
                }
            case TkInkey:
                _txt++;
                if (!KeyWaiting) return Val.Str("");
                return Val.Str(((char)TakeKey()).ToString());
            case TkPoint:
                {
                    _txt++;
                    Expect((byte)'(');
                    int x = IntArg(); Expect((byte)','); int y = IntArg();
                    Expect((byte)')');
                    return Val.Int(GetPixel(x, y));
                }
            case TkTime: _txt++; return new Val(4, PeekW(Jiffy), null);
            case TkVdp:
                {
                    _txt++;
                    Expect((byte)'('); int r = IntArg(); Expect((byte)')');
                    return Val.Int(VdpRead(r));
                }
            case TkBase:
                {
                    _txt++;
                    Expect((byte)'('); int n = IntArg(); Expect((byte)')');
                    if (n < 0 || n > 19) throw Illegal;
                    return new Val(4, PeekW(Txtnam + n * 2), null);
                }
            case TkErl: _txt++; return new Val(4, _errLine == 0xFFFF ? 0 : _errLine, null);
            case TkErr: _txt++; return Val.Int(_errCode);
            case TkPlay:
                {
                    _txt++;
                    Expect((byte)'('); int n = IntArg(); Expect((byte)')');
                    return Bool(PlayBusy(n));
                }
            case TkMinus: _txt++; { var v = Negate(); return v.T == 3 ? throw Err(13) : v with { N = -v.N }; }
            case TkPlus: _txt++; return Negate();
            case TkNot: _txt++; { var v = Relation(); return Val.Int((short)~ToInt16(N(v))); }
            default:
                if (IsLetter(c)) { var (addr, type) = VarRef(false); return Load(addr, type); }
                throw Err(c == 0 || c == ':' || c == ')' || c == ',' ? 24 : 2);
        }
    }

    static int ToByte(double v)
    {
        double d = Math.Truncate(v);
        if (d < 0 || d > 255) throw Illegal;
        return (int)d;
    }

    Val AmpersandNumber()
    {
        _txt++;
        char k = (char)(Tx(_txt) & 0xDF);
        int radix = k == 'H' ? 16 : k == 'O' ? 8 : k == 'B' ? 2 : 8;
        if (k is 'H' or 'O' or 'B') _txt++;
        int v = 0, digits = 0;
        while (true)
        {
            char ch = (char)Tx(_txt);
            int d = ch is >= '0' and <= '9' ? ch - '0' : (ch & 0xDF) is >= 'A' and <= 'F' ? (ch & 0xDF) - 'A' + 10 : 99;
            if (d >= radix) break;
            v = v * radix + d;
            if (v > 0xFFFF) throw Err(6);
            digits++;
            _txt++;
        }
        if (digits == 0) throw Syntax;
        return Val.Int((short)v);
    }

    Val AsciiNumber()
    {
        int start = _txt;
        var sb = new StringBuilder();
        while (true)
        {
            char ch = (char)Tx(_txt);
            if (ch is >= '0' and <= '9' or '.') { sb.Append(ch); _txt++; continue; }
            if ((ch & 0xDF) is 'E' or 'D' && sb.Length > 0)
            {
                sb.Append('E'); _txt++;
                if (Tx(_txt) is (byte)'+' or (byte)'-' or TkPlus or TkMinus) { sb.Append(Tx(_txt) is (byte)'-' or TkMinus ? '-' : '+'); _txt++; }
                continue;
            }
            break;
        }
        if (_txt == start || !double.TryParse(sb.ToString(), NumberStyles.Float, Inv, out double d)) throw Syntax;
        if (Tx(_txt) is (byte)'%') { _txt++; return Val.Int(d); }
        if (Tx(_txt) is (byte)'!') { _txt++; return new Val(4, RoundDigits(d, 6), null); }
        if (Tx(_txt) is (byte)'#') { _txt++; return Val.Dbl(d); }
        return Val.Dbl(d);
    }

    // ------------------------------------------------------------------ the functions

    Val Function(byte f)
    {
        if (f == FnLeft || f == FnRight || f == FnMid)
        {
            Expect((byte)'(');
            string s = Str();
            Expect((byte)',');
            int n = ToByte(Num());
            Val r;
            if (f == FnLeft) r = Val.Str(s[..Math.Min(n, s.Length)]);
            else if (f == FnRight) r = Val.Str(s[Math.Max(0, s.Length - n)..]);
            else
            {
                if (n < 1) throw Illegal;
                int len = Accept((byte)',') ? ToByte(Num()) : 255;
                r = n > s.Length ? Val.Str("") : Val.Str(s.Substring(n - 1, Math.Min(len, s.Length - n + 1)));
            }
            Expect((byte)')');
            Cost(400);
            return r;
        }
        if (f is 0x8F or 0x91 or 0x9C)
        {
            // FRE / POS / LPOS: an argument of any type
            Expect((byte)'('); var a = Expr(); Expect((byte)')');
            if (f == 0x91) return Val.Int(Peek(Csrx) - 1);
            if (f == 0x9C) return Val.Int(0);
            return a.T == 3 ? Val.Int((short)(PeekW(Fretop) - PeekW(Stktop))) : new Val(4, Math.Max(0, Cpu.SP - PeekW(Strend) - 256), null);
        }
        Expect((byte)'(');
        var x = Expr();
        Val result;
        switch (f)
        {
            case 0x84: result = Val.Int(Math.Sign(N(x))); break;                         // SGN
            case 0x85: result = x with { N = Math.Floor(N(x)) }; break;                   // INT
            case 0x86: result = AbsOf(x); break;                                         // ABS
            case 0x87: { double v = N(x); if (v < 0) throw Illegal; result = Real(x, Math.Sqrt(v)); Cost(12000); break; }
            case 0x88: result = Val.Dbl(Rnd(N(x))); Cost(3000); break;                     // RND
            case 0x89: result = Real(x, Math.Sin(N(x))); Cost(15000); break;
            case 0x8A: { double v = N(x); if (v <= 0) throw Illegal; result = Real(x, Math.Log(v)); Cost(15000); break; }
            case 0x8B: { double r = Math.Exp(N(x)); if (r >= 1e63) throw Err(6); result = Real(x, r); Cost(15000); break; }
            case 0x8C: result = Real(x, Math.Cos(N(x))); Cost(15000); break;
            case 0x8D: result = Real(x, Math.Tan(N(x))); Cost(15000); break;
            case 0x8E: result = Real(x, Math.Atan(N(x))); Cost(15000); break;
            case 0x90: result = Val.Int(_m.In((byte)ToByte(N(x)))); break;               // INP
            case 0x92: result = Val.Int(S(x).Length); break;                             // LEN
            case 0x93: result = Val.Str(NumText(x)); break;                              // STR$
            case 0x94: result = ValOf(S(x)); Cost(1500); break;                          // VAL
            case 0x95: { string s = S(x); if (s.Length == 0) throw Illegal; result = Val.Int(s[0]); break; } // ASC
            case 0x96: result = Val.Str(((char)ToByte(N(x))).ToString()); break;         // CHR$
            case 0x97: result = Val.Int(Peek(Word(x))); break;                           // PEEK
            case 0x98: result = Val.Int(VramPeek(ToInt16(N(x)) & VramMask)); break;      // VPEEK
            case 0x99: result = Val.Str(new string(' ', ToByte(N(x)))); break;           // SPACE$
            case 0x9A: result = Val.Str(Convert.ToString(ToInt16(N(x)) & 0xFFFF, 8)); break;  // OCT$
            case 0x9B: result = Val.Str((ToInt16(N(x)) & 0xFFFF).ToString("X", Inv)); break;  // HEX$
            case 0x9D: result = Val.Str(Convert.ToString(ToInt16(N(x)) & 0xFFFF, 2)); break;  // BIN$
            case 0x9E: result = Val.Int(ToInt16Strict(N(x))); break;                     // CINT
            case 0x9F: result = new Val(4, RoundDigits(N(x), 6), null); break;           // CSNG
            case 0xA0: result = Val.Dbl(N(x)); break;                                    // CDBL
            case 0xA1: result = x with { N = Math.Truncate(N(x)) }; break;               // FIX
            case 0xA2: Cpu.A = (byte)ToByte(N(x)); Gtstck(); result = Val.Int(Cpu.A); break;    // STICK
            case 0xA3: Cpu.A = (byte)ToByte(N(x)); Gttrig(); result = Val.Int(Cpu.A != 0 ? -1 : 0); break; // STRIG
            case 0xA4: Cpu.A = (byte)ToByte(N(x)); Gtpdl(); result = Val.Int(Cpu.A); break;     // PDL
            case 0xA5: Cpu.A = (byte)ToByte(N(x)); Gtpad(); result = Val.Int(Cpu.A); break;     // PAD
            default: throw Syntax;
        }
        Expect((byte)')');
        return result;
    }

    static string S(Val v) => v.T == 3 ? v.S! : throw Err(13);

    int Word(Val v)
    {
        double d = Math.Truncate(N(v));
        if (d < -32768 || d > 65535) throw Err(6);
        return (int)d & 0xFFFF;
    }

    static int ToInt16Strict(double v)
    {
        double d = Math.Truncate(v);
        if (d < -32768 || d > 32767) throw Err(6);
        return (int)d;
    }

    static Val AbsOf(Val x)
    {
        if (x.T == 3) throw Err(13);
        if (x.T == 2 && x.N == -32768) return new Val(4, 32768, null);
        return x with { N = Math.Abs(x.N) };
    }

    static Val Real(Val x, double r) => new(x.T == 4 ? (byte)4 : (byte)8, x.T == 4 ? RoundDigits(r, 6) : r, null);

    double Rnd(double x)
    {
        if (x < 0)
        {
            ulong seed = (ulong)BitConverter.DoubleToInt64Bits(x);
            _rnd = seed ^ 0x9E3779B97F4A7C15UL;
            if (_rnd == 0) _rnd = 1;
        }
        if (x == 0) return _rndLast;
        // xorshift64*: a fraction with 14 digits
        _rnd ^= _rnd >> 12; _rnd ^= _rnd << 25; _rnd ^= _rnd >> 27;
        ulong r = _rnd * 0x2545F4914F6CDD1DUL;
        _rndLast = RoundDigits((r >> 11) / (double)(1UL << 53), 14);
        if (_rndLast >= 1) _rndLast = 0.99999999999999;
        return _rndLast;
    }

    static Val ValOf(string s)
    {
        s = s.TrimStart(' ');
        int end = 0;
        // the longest prefix that is a number
        for (int i = s.Length; i > 0; i--)
            if (TryParseNumber(s[..i], out _)) { end = i; break; }
        if (end == 0 || !TryParseNumber(s[..end], out double d)) return Val.Int(0);
        string t = s[..end].Trim();
        bool integer = !t.Contains('.', StringComparison.Ordinal) && !t.Contains('E', StringComparison.OrdinalIgnoreCase) && !t.Contains('D', StringComparison.OrdinalIgnoreCase) && Math.Abs(d) <= 32767;
        return integer ? Val.Int(d) : Val.Dbl(d);
    }

    /// <summary>A number as BASIC reads it from DATA, INPUT or VAL: sign, digits, point, E / D exponent, &amp;H / &amp;O / &amp;B.</summary>
    static bool TryParseNumber(string s, out double d)
    {
        d = 0;
        s = s.Replace(" ", "", StringComparison.Ordinal);
        if (s.Length == 0) return true;
        if (s[0] == '&' && s.Length > 1)
        {
            char k = char.ToUpperInvariant(s[1]);
            int radix = k == 'H' ? 16 : k == 'B' ? 2 : 8;
            string digits = k is 'H' or 'O' or 'B' ? s[2..] : s[1..];
            if (digits.Length == 0) return false;
            try { d = (short)Convert.ToInt32(digits, radix); return true; } catch (FormatException) { return false; } catch (OverflowException) { return false; } catch (ArgumentException) { return false; }
        }
        if (s[^1] is '%' or '!' or '#') s = s[..^1];
        s = s.Replace('D', 'E').Replace('d', 'E');
        if (s.EndsWith('E') || s.EndsWith("E+", StringComparison.Ordinal) || s.EndsWith("E-", StringComparison.Ordinal)) return false;
        foreach (char ch in s) if (!(ch is >= '0' and <= '9' or '.' or '+' or '-' or 'E' or 'e')) return false;
        return double.TryParse(s, NumberStyles.Float, Inv, out d);
    }

    // ------------------------------------------------------------------ numbers as text

    static double RoundDigits(double v, int digits)
    {
        if (v == 0 || double.IsNaN(v) || double.IsInfinity(v)) return v;
        string s = v.ToString("E" + (digits - 1), Inv);
        return double.Parse(s, NumberStyles.Float, Inv);
    }

    /// <summary>A number as PRINT and STR$ show it: a space or a minus sign, then the digits (6 for single precision, 14 for
    /// double); a leading 0 is left out before the point; very large or small numbers in E / D notation.</summary>
    static string NumText(Val v)
    {
        if (v.T == 3) throw Err(13);
        double x = v.N;
        string sign = x < 0 ? "-" : " ";
        x = Math.Abs(x);
        if (v.T == 2) return sign + ((int)x).ToString(Inv);
        if (x == 0) return " 0";
        int n = v.T == 4 ? 6 : 14;
        string e = x.ToString("E" + (n - 1), Inv); // d.dddddE+xxx
        int ep = e.IndexOf('E', StringComparison.Ordinal);
        string digits = e[..ep].Replace(".", "", StringComparison.Ordinal).TrimEnd('0');
        if (digits.Length == 0) digits = "0";
        int exp = int.Parse(e[(ep + 1)..], Inv);
        string body;
        if (exp >= 0 && exp < n)
        {
            body = exp + 1 >= digits.Length ? digits + new string('0', exp + 1 - digits.Length) : digits[..(exp + 1)] + "." + digits[(exp + 1)..];
        }
        else if (exp < 0 && digits.Length - exp - 1 <= n)
        {
            body = "." + new string('0', -exp - 1) + digits;
        }
        else
        {
            body = digits[..1] + (digits.Length > 1 ? "." + digits[1..] : "") + (v.T == 8 ? "D" : "E") + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", Inv);
        }
        return sign + body;
    }

    // ------------------------------------------------------------------ BCD numbers in memory

    /// <summary>A single (4 bytes) or double (8 bytes) in the BCD format: the exponent byte (bit 7 the sign, 40h = 10^0, 0 for
    /// zero), then the mantissa's digits two to a byte, the first digit after the point.</summary>
    double LoadBcd(int a, byte type)
    {
        byte ex = Peek(a);
        if ((ex & 0x7F) == 0) return 0;
        int bytes = type == 4 ? 3 : 7;
        var sb = new StringBuilder("0.");
        for (int i = 1; i <= bytes; i++)
        {
            byte b = Peek(a + i);
            sb.Append((char)('0' + Math.Min(9, b >> 4))).Append((char)('0' + Math.Min(9, b & 15)));
        }
        sb.Append('E').Append(((ex & 0x7F) - 0x40).ToString(Inv));
        double d = double.Parse(sb.ToString(), NumberStyles.Float, Inv);
        return (ex & 0x80) != 0 ? -d : d;
    }

    void StoreBcd(int a, byte type, double v)
    {
        int bytes = type == 4 ? 3 : 7, digitsN = bytes * 2;
        if (v == 0) { for (int i = 0; i <= bytes; i++) Poke(a + i, 0); return; }
        string e = Math.Abs(v).ToString("E" + (digitsN - 1), Inv);
        int ep = e.IndexOf('E', StringComparison.Ordinal);
        string digits = e[..ep].Replace(".", "", StringComparison.Ordinal);
        int exp = int.Parse(e[(ep + 1)..], Inv) + 1;
        if (exp > 63) throw Err(6);
        if (exp < -63) { for (int i = 0; i <= bytes; i++) Poke(a + i, 0); return; }
        Poke(a, (byte)((exp + 0x40) | (v < 0 ? 0x80 : 0)));
        for (int i = 0; i < bytes; i++) Poke(a + 1 + i, (byte)((digits[i * 2] - '0') << 4 | (digits[i * 2 + 1] - '0')));
    }

    // ------------------------------------------------------------------ variables

    /// <summary>A variable's name as stored (two characters, the second 0 for a one-letter name) and its type.</summary>
    (int Name, byte Type) VarName()
    {
        byte c = Cur();
        if (!IsLetter(c)) throw Syntax;
        _txt++;
        int c1 = c & 0xDF, c2 = 0;
        while (true)
        {
            byte b = Tx(_txt);
            if (IsLetter(b) || b is >= (byte)'0' and <= (byte)'9')
            {
                if (c2 == 0) c2 = IsLetter(b) ? b & 0xDF : b;
                _txt++;
                continue;
            }
            break;
        }
        byte type = Tx(_txt) switch { (byte)'%' => 2, (byte)'!' => 4, (byte)'#' => 8, (byte)'$' => 3, _ => 0 };
        if (type != 0) _txt++;
        else type = _defType[c1 - 'A'];
        return (c1 | c2 << 8, type);
    }

    static int Size(byte type) => type == 3 ? 3 : type;

    /// <summary>The address of a variable's (or array element's) value, made when it does not exist yet.</summary>
    (int Addr, byte Type) VarRef(bool _)
    {
        var (name, type) = VarName();
        if (Cur() is (byte)'(' or (byte)'[')
        {
            _txt++;
            Span<int> idx = stackalloc int[8];
            int n = 0;
            do
            {
                if (n == 8) throw Syntax;
                idx[n++] = IntArg();
            }
            while (Accept((byte)','));
            if (!Accept((byte)')')) Expect((byte)']');
            return (Element(name, type, idx[..n]), type);
        }
        return (SimpleVar(name, type), type);
    }

    int SimpleVar(int name, byte type)
    {
        int p = PeekW(Vartab), end = PeekW(Arytab), scanned = 0;
        while (p < end)
        {
            byte t = Peek(p);
            if (t == type && PeekW(p + 1) == name) { Cost(100 + scanned * 30); return p + 3; }
            p += 3 + Size(t);
            scanned++;
        }
        // a new one: the arrays move up to make room
        int size = 3 + Size(type);
        MoveArrays(size);
        Poke(end, type);
        PokeW(end + 1, name);
        for (int i = 0; i < Size(type); i++) Poke(end + 3 + i, 0);
        PokeW(Arytab, end + size);
        Cost(300);
        return end + 3;
    }

    void MoveArrays(int by)
    {
        int start = PeekW(Arytab), end = PeekW(Strend);
        if (end + by + 128 > PeekW(Stktop) - 64) throw Err(7);
        for (int a = end - 1; a >= start; a--) Poke(a + by, Peek(a));
        PokeW(Strend, end + by);
    }

    int FindArray(int name, byte type)
    {
        int p = PeekW(Arytab), end = PeekW(Strend);
        while (p < end)
        {
            if (Peek(p) == type && PeekW(p + 1) == name) return p;
            p += 5 + PeekW(p + 3);
        }
        return 0;
    }

    void MakeArray(int name, byte type, int[] dims)
    {
        int count = 1;
        foreach (int d in dims) { if (d < 0) throw Illegal; count *= d + 1; }
        int body = 1 + dims.Length * 2 + count * Size(type);
        int at = PeekW(Strend);
        if (at + 5 + body + 128 > PeekW(Stktop) - 64 || count > 32768) throw Err(7);
        Poke(at, type);
        PokeW(at + 1, name);
        PokeW(at + 3, body);
        Poke(at + 5, (byte)dims.Length);
        for (int i = 0; i < dims.Length; i++) PokeW(at + 6 + i * 2, dims[i] + 1);
        int data = at + 6 + dims.Length * 2;
        for (int i = 0; i < count * Size(type); i++) Poke(data + i, 0);
        PokeW(Strend, at + 5 + body);
        Cost(500 + count * 20);
    }

    void RemoveArray(int at)
    {
        int len = 5 + PeekW(at + 3), end = PeekW(Strend);
        for (int a = at + len; a < end; a++) Poke(a - len, Peek(a));
        PokeW(Strend, end - len);
    }

    int Element(int name, byte type, ReadOnlySpan<int> idx)
    {
        int at = FindArray(name, type);
        if (at == 0)
        {
            var dims = new int[idx.Length];
            Array.Fill(dims, 10);
            MakeArray(name, type, dims);
            at = FindArray(name, type);
        }
        int n = Peek(at + 5);
        if (n != idx.Length) throw Err(9);
        int offset = 0, mul = 1;
        for (int i = 0; i < n; i++)
        {
            int size = PeekW(at + 6 + i * 2);
            if (idx[i] < 0 || idx[i] >= size) throw Err(9);
            offset += idx[i] * mul;
            mul *= size;
        }
        Cost(200 + n * 300);
        return at + 6 + n * 2 + offset * Size(type);
    }

    Val Load(int addr, byte type) => type switch
    {
        2 => Val.Int((short)PeekW(addr)),
        3 => Val.Str(LoadString(addr)),
        _ => new Val(type, LoadBcd(addr, type), null),
    };

    double LoadNum(int addr, byte type) => type == 2 ? (short)PeekW(addr) : LoadBcd(addr, type);

    void StoreNum(int addr, byte type, double v)
    {
        if (type == 2) { PokeW(addr, ToInt16Strict(v)); return; }
        StoreBcd(addr, type, v);
    }

    string LoadString(int desc)
    {
        int len = Peek(desc), a = PeekW(desc + 1);
        var c = new char[len];
        for (int i = 0; i < len; i++) c[i] = (char)Peek(a + i);
        return new string(c);
    }

    /// <summary>A string into the string space (below MEMSIZ, down to STKTOP), collecting the garbage when it is full.</summary>
    void StoreString(int desc, string s)
    {
        if (s.Length > 255) throw Err(15);
        int top = PeekW(Fretop);
        if (top - s.Length < PeekW(Stktop))
        {
            Poke(desc, 0); // the old value is garbage now
            CollectStrings();
            top = PeekW(Fretop);
            if (top - s.Length < PeekW(Stktop)) throw Err(14);
        }
        top -= s.Length;
        for (int i = 0; i < s.Length; i++) Poke(top + i, (byte)s[i]);
        PokeW(Fretop, top);
        Poke(desc, (byte)s.Length);
        PokeW(desc + 1, top);
        Cost(200 + s.Length * 20);
    }

    /// <summary>Moves every live string (in string variables and string arrays) to the top of the string space.</summary>
    void CollectStrings()
    {
        var live = new List<(int Desc, string S)>();
        int lo = PeekW(Stktop), hi = PeekW(Memsiz);
        bool InSpace(int d) => Peek(d) > 0 && PeekW(d + 1) >= lo && PeekW(d + 1) < hi;
        int p = PeekW(Vartab), end = PeekW(Arytab);
        while (p < end)
        {
            byte t = Peek(p);
            if (t == 3 && InSpace(p + 3)) live.Add((p + 3, LoadString(p + 3)));
            p += 3 + Size(t);
        }
        p = end; end = PeekW(Strend);
        while (p < end)
        {
            int len = PeekW(p + 3);
            if (Peek(p) == 3)
            {
                int n = Peek(p + 5), data = p + 6 + n * 2;
                for (int d = data; d + 3 <= p + 5 + len; d += 3) if (InSpace(d)) live.Add((d, LoadString(d)));
            }
            p += 5 + len;
        }
        int top = hi;
        foreach (var (d, s) in live)
        {
            top -= s.Length;
            for (int i = 0; i < s.Length; i++) Poke(top + i, (byte)s[i]);
            PokeW(d + 1, top);
        }
        PokeW(Fretop, top);
        Cost(2000 + live.Count * 200);
    }

    // ------------------------------------------------------------------ DEF FN

    /// <summary>DEF FN definitions: the name and type, where the parameter list starts in the text.</summary>
    int[] _fnName = new int[32], _fnText = new int[32];
    byte[] _fnType = new byte[32];
    int _fnCount;

    void RegisterFn(int name, byte type, int text)
    {
        for (int i = 0; i < _fnCount; i++)
            if (_fnName[i] == name && _fnType[i] == type) { _fnText[i] = text; return; }
        if (_fnCount >= _fnName.Length) throw Err(7);
        _fnName[_fnCount] = name; _fnType[_fnCount] = type; _fnText[_fnCount] = text;
        _fnCount++;
    }

    Val CallFn()
    {
        var (name, type) = VarName();
        int i = 0;
        while (i < _fnCount && !(_fnName[i] == name && _fnType[i] == type)) i++;
        if (i == _fnCount) throw Err(18);
        var args = new List<Val>();
        if (Accept((byte)'('))
        {
            do args.Add(Expr()); while (Accept((byte)','));
            Expect((byte)')');
        }
        int back = _txt;
        _txt = _fnText[i];
        // the parameters: their variables take the arguments for the time of the call
        var saved = new List<(int Addr, byte Type, byte[] Old)>();
        try
        {
            if (Accept((byte)'('))
            {
                int k = 0;
                do
                {
                    var (pa, pt) = VarRef(false);
                    if (k >= args.Count) throw Syntax;
                    var old = new byte[Size(pt)];
                    for (int j = 0; j < old.Length; j++) old[j] = Peek(pa + j);
                    saved.Add((pa, pt, old));
                    Store(pa, pt, ToType(args[k++], pt));
                }
                while (Accept((byte)','));
                Expect((byte)')');
                if (k != args.Count) throw Syntax;
            }
            else if (args.Count != 0) throw Syntax;
            Expect(TkEq);
            var v = Expr();
            return ToType(v, type);
        }
        finally
        {
            for (int j = saved.Count - 1; j >= 0; j--)
                for (int b = 0; b < saved[j].Old.Length; b++) Poke(saved[j].Addr + b, saved[j].Old[b]);
            _txt = back;
        }
    }

    static Val ToType(Val v, byte type)
    {
        if ((type == 3) != (v.T == 3)) throw Err(13);
        if (type == 3) return v;
        return type switch { 2 => Val.Int(ToInt16Strict(v.N)), 4 => new Val(4, RoundDigits(v.N, 6), null), _ => Val.Dbl(v.N) };
    }

    // ------------------------------------------------------------------ MID$ as a statement

    void MidAssign()
    {
        Expect((byte)'(');
        var (addr, type) = VarRef(false);
        if (type != 3) throw Err(13);
        Expect((byte)',');
        int start = ToByte(Num());
        if (start < 1) throw Illegal;
        int len = Accept((byte)',') ? ToByte(Num()) : 255;
        Expect((byte)')');
        Expect(TkEq);
        string r = Str();
        string s = LoadString(addr);
        if (start > s.Length) throw Illegal;
        int n = Math.Min(Math.Min(len, r.Length), s.Length - start + 1);
        var c = s.ToCharArray();
        for (int i = 0; i < n; i++) c[start - 1 + i] = r[i];
        StoreString(addr, new string(c));
    }
}
