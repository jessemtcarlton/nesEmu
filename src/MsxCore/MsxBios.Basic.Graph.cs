using NesCore;

namespace MsxCore;

// MSX-BASIC's graphics statements (PSET, LINE, CIRCLE, PAINT, DRAW, PUT SPRITE) and PLAY (see MsxBios.Basic.cs).
public sealed partial class MsxBios
{
    // ------------------------------------------------------------------ pixels

    int GraphWidth => Peek(Scrmod) switch { 3 => 64, 6 or 7 => 512, _ => 256 };
    int GraphHeight => Peek(Scrmod) switch { 3 => 48, >= 5 => Msx2 && (SavedReg(9) & 0x80) != 0 ? 212 : 212, _ => 192 };

    void VramPoke(int a, byte v) { VramAddress(a & VramMask, true); _m.Out(0x98, v); }

    int PageBase => Peek(Scrmod) switch { 5 or 6 => Peek(Acpage) * 0x8000, 7 or 8 => Peek(Acpage) * 0x10000, _ => 0 };

    /// <summary>A pixel's colour on the graphics screen (SCREEN 2-8).</summary>
    int GetPixel(int x, int y)
    {
        int mode = Peek(Scrmod);
        if (mode < 2) throw Illegal;
        if (x < 0 || y < 0 || x >= GraphWidth || y >= GraphHeight) return -1;
        switch (mode)
        {
            case 2: case 4:
                {
                    int o = (y >> 3) * 256 + (x & 0xF8) + (y & 7);
                    byte p = VramPeek(PeekW(Grpnam + 4) + o), c = VramPeek(PeekW(Grpnam + 2) + o);
                    return (p & (0x80 >> (x & 7))) != 0 ? c >> 4 : c & 15;
                }
            case 3:
                {
                    int a = MultiAddress(x, y);
                    byte b = VramPeek(a);
                    return (x & 1) == 0 ? b >> 4 : b & 15;
                }
            case 5: { byte b = VramPeek(PageBase + y * 128 + (x >> 1)); return (x & 1) == 0 ? b >> 4 : b & 15; }
            case 6: { byte b = VramPeek(PageBase + y * 128 + (x >> 2)); return b >> ((3 - (x & 3)) * 2) & 3; }
            case 7: { byte b = VramPeek(PageBase + y * 256 + (x >> 1)); return (x & 1) == 0 ? b >> 4 : b & 15; }
            default: return VramPeek(PageBase + y * 256 + x);
        }
    }

    /// <summary>The VRAM byte of a SCREEN 3 block (64 x 48 blocks of 4 x 4 pixels, two to a byte), from the name table.</summary>
    int MultiAddress(int bx, int by)
    {
        int name = VramPeek(PeekW(Mltnam) + (by >> 1) * 32 + (bx >> 1));
        return PeekW(Mltnam + 4) + name * 8 + ((by >> 1) & 3) * 2 + (by & 1);
    }

    void SetPixel(int x, int y, int c)
    {
        int mode = Peek(Scrmod);
        if (mode < 2) throw Illegal;
        if (x < 0 || y < 0 || x >= GraphWidth || y >= GraphHeight) return;
        switch (mode)
        {
            case 2: case 4:
                {
                    int o = (y >> 3) * 256 + (x & 0xF8) + (y & 7);
                    int pa = PeekW(Grpnam + 4) + o, ca = PeekW(Grpnam + 2) + o;
                    byte p = VramPeek(pa), col = VramPeek(ca);
                    byte bit = (byte)(0x80 >> (x & 7));
                    // each 8-pixel row has two colours: the background colour of the row clears the pixel, any other sets it
                    // and becomes the row's foreground colour
                    if ((c & 15) == (col & 15)) p &= (byte)~bit;
                    else { p |= bit; col = (byte)((c & 15) << 4 | (col & 15)); }
                    VramPoke(pa, p); VramPoke(ca, col);
                    break;
                }
            case 3:
                {
                    int a = MultiAddress(x, y);
                    byte b = VramPeek(a);
                    b = (x & 1) == 0 ? (byte)((c & 15) << 4 | (b & 15)) : (byte)(b & 0xF0 | (c & 15));
                    VramPoke(a, b);
                    break;
                }
            case 5: case 7:
                {
                    int a = PageBase + y * (mode == 5 ? 128 : 256) + (x >> 1);
                    byte b = VramPeek(a);
                    b = (x & 1) == 0 ? (byte)((c & 15) << 4 | (b & 15)) : (byte)(b & 0xF0 | (c & 15));
                    VramPoke(a, b);
                    break;
                }
            case 6:
                {
                    int a = PageBase + y * 128 + (x >> 2), sh = (3 - (x & 3)) * 2;
                    byte b = VramPeek(a);
                    VramPoke(a, (byte)(b & ~(3 << sh) | (c & 3) << sh));
                    break;
                }
            default: VramPoke(PageBase + y * 256 + x, (byte)c); break;
        }
        Cost(120);
    }

    /// <summary>A point: (x, y), or STEP (dx, dy) from the last point.</summary>
    (int X, int Y) Point()
    {
        bool step = Accept(TkStep);
        Expect((byte)'(');
        int x = IntArg(); Expect((byte)','); int y = IntArg();
        Expect((byte)')');
        return step ? (_gx + x, _gy + y) : (x, y);
    }

    int ColourArg(int fallback) => Accept((byte)',') && !AtEnd() && Cur() != ',' ? ByteArg() : fallback;

    void PsetStmt(bool set)
    {
        var (x, y) = Point();
        int c = set ? Peek(Forclr) : Peek(Bakclr);
        if (Accept((byte)',') && !AtEnd() && Cur() != ',') c = ByteArg();
        SkipLogop();
        SetPixel(x, y, c);
        _gx = x; _gy = y;
    }

    /// <summary>The MSX2's logical operation (,PSET / ,AND ...) after a colour: accepted, drawn as PSET.</summary>
    void SkipLogop() { if (Accept((byte)',')) { if (!AtEnd()) Next(); } }

    void LineStmt()
    {
        int x0 = _gx, y0 = _gy;
        if (Cur() != TkMinus) (x0, y0) = Point();
        Expect(TkMinus);
        var (x1, y1) = Point();
        int c = Peek(Forclr);
        bool box = false, fill = false;
        if (Accept((byte)','))
        {
            if (!AtEnd() && Cur() != ',') c = ByteArg();
            if (Accept((byte)','))
            {
                if ((Cur() & 0xDF) == 'B') { _txt++; box = true; if ((Cur() & 0xDF) == 'F') { _txt++; fill = true; } }
                SkipLogop();
            }
        }
        if (fill)
        {
            for (int y = Math.Min(y0, y1); y <= Math.Max(y0, y1); y++)
                for (int x = Math.Min(x0, x1); x <= Math.Max(x0, x1); x++) SetPixel(x, y, c);
        }
        else if (box)
        {
            DrawLine(x0, y0, x1, y0, c); DrawLine(x1, y0, x1, y1, c);
            DrawLine(x1, y1, x0, y1, c); DrawLine(x0, y1, x0, y0, c);
        }
        else DrawLine(x0, y0, x1, y1, c);
        _gx = x1; _gy = y1;
    }

    void DrawLine(int x0, int y0, int x1, int y1, int c)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        for (int guard = 0; guard < 4096; guard++)
        {
            SetPixel(x0, y0, c);
            if (x0 == x1 && y0 == y1) return;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    void CircleStmt()
    {
        var (cx, cy) = Point();
        Expect((byte)',');
        double r = Num();
        int c = Peek(Forclr);
        double start = 0, end = 2 * Math.PI, aspect = 1;
        bool hasStart = false, hasEnd = false;
        if (Accept((byte)','))
        {
            if (!AtEnd() && Cur() != ',') c = ByteArg();
            if (Accept((byte)','))
            {
                if (!AtEnd() && Cur() != ',') { start = Num(); hasStart = true; }
                if (Accept((byte)','))
                {
                    if (!AtEnd() && Cur() != ',') { end = Num(); hasEnd = true; }
                    if (Accept((byte)',') && !AtEnd()) aspect = Num();
                }
            }
        }
        bool radiusStart = hasStart && start < 0, radiusEnd = hasEnd && end < 0;
        start = Math.Abs(start); end = Math.Abs(end);
        if (start > 2 * Math.PI + 1e-9 || end > 2 * Math.PI + 1e-9) throw Illegal;
        double rx = r, ry = r;
        if (aspect < 1) ry = r * aspect; else rx = r / aspect;
        if (end < start) end += 2 * Math.PI;
        int steps = Math.Clamp((int)(Math.Max(rx, ry) * 8), 16, 2048);
        double span = end - start;
        int n = Math.Max(1, (int)(steps * span / (2 * Math.PI)));
        int px = 0, py = 0;
        for (int i = 0; i <= n; i++)
        {
            double a = start + span * i / n;
            int x = cx + (int)Math.Round(rx * Math.Cos(a)), y = cy - (int)Math.Round(ry * Math.Sin(a));
            if (i > 0) DrawLine(px, py, x, y, c); else SetPixel(x, y, c);
            px = x; py = y;
        }
        if (radiusStart) DrawLine(cx, cy, cx + (int)Math.Round(rx * Math.Cos(start)), cy - (int)Math.Round(ry * Math.Sin(start)), c);
        if (radiusEnd) DrawLine(cx, cy, cx + (int)Math.Round(rx * Math.Cos(end)), cy - (int)Math.Round(ry * Math.Sin(end)), c);
        _gx = cx; _gy = cy;
    }

    void PaintStmt()
    {
        var (x, y) = Point();
        int c = Peek(Forclr);
        int border = -1;
        if (Accept((byte)','))
        {
            if (!AtEnd() && Cur() != ',') c = ByteArg();
            if (Accept((byte)',') && !AtEnd()) border = ByteArg();
        }
        int mode = Peek(Scrmod);
        // SCREEN 2 and 3 paint up to the paint colour itself (the border colour is for the MSX2's bitmap modes)
        if (border < 0 || mode is 2 or 3 or 4) border = c;
        Fill(x, y, c, border);
        _gx = x; _gy = y;
    }

    void Fill(int x0, int y0, int c, int border)
    {
        int w = GraphWidth, h = GraphHeight;
        if (x0 < 0 || y0 < 0 || x0 >= w || y0 >= h) return;
        var seen = new bool[w * h];
        var stack = new Stack<(int, int)>();
        stack.Push((x0, y0));
        bool Open(int x, int y) => !seen[y * w + x] && GetPixel(x, y) != border;
        while (stack.Count > 0)
        {
            var (x, y) = stack.Pop();
            if (!Open(x, y)) continue;
            int l = x, r = x;
            while (l > 0 && Open(l - 1, y)) l--;
            while (r < w - 1 && Open(r + 1, y)) r++;
            for (int i = l; i <= r; i++) { seen[y * w + i] = true; SetPixel(i, y, c); }
            for (int i = l; i <= r; i++)
            {
                if (y > 0 && Open(i, y - 1)) stack.Push((i, y - 1));
                if (y < h - 1 && Open(i, y + 1)) stack.Push((i, y + 1));
            }
        }
    }

    // ------------------------------------------------------------------ DRAW

    void DrawStmt()
    {
        string s = Str();
        if (_drawScale == 0) _drawScale = 4;
        RunDraw(s, 0);
    }

    void RunDraw(string s, int depth)
    {
        if (depth > 8) throw Illegal;
        int i = 0;
        int c = Peek(Forclr);
        while (i < s.Length)
        {
            char k = char.ToUpperInvariant(s[i++]);
            if (k is ' ' or ';') continue;
            bool blank = false, back = false;
            while (k is 'B' or 'N')
            {
                if (k == 'B') blank = true; else back = true;
                if (i >= s.Length) return;
                k = char.ToUpperInvariant(s[i++]);
            }
            switch (k)
            {
                case 'U': case 'D': case 'L': case 'R': case 'E': case 'F': case 'G': case 'H':
                    {
                        double n = DrawNumber(s, ref i, 1);
                        var (dx, dy) = k switch { 'U' => (0, -1), 'D' => (0, 1), 'L' => (-1, 0), 'R' => (1, 0), 'E' => (1, -1), 'F' => (1, 1), 'G' => (-1, 1), _ => (-1, -1) };
                        DrawMove(dx * n, dy * n, true, blank, back, c);
                        break;
                    }
                case 'M':
                    {
                        while (i < s.Length && s[i] == ' ') i++;
                        bool rel = i < s.Length && s[i] is '+' or '-';
                        double x = DrawNumber(s, ref i, 0);
                        while (i < s.Length && s[i] == ' ') i++;
                        if (i < s.Length && s[i] == ',') i++;
                        double y = DrawNumber(s, ref i, 0);
                        if (rel) DrawMove(x, y, true, blank, back, c);
                        else
                        {
                            int ox = _gx, oy = _gy;
                            if (!blank) DrawLine(_gx, _gy, (int)x, (int)y, c);
                            _gx = (int)x; _gy = (int)y;
                            if (back) { _gx = ox; _gy = oy; }
                        }
                        break;
                    }
                case 'C': c = (int)DrawNumber(s, ref i, Peek(Forclr)) & 255; break;
                case 'S': _drawScale = Math.Clamp((int)DrawNumber(s, ref i, 4), 0, 255); break;
                case 'A': _drawAngle = (int)DrawNumber(s, ref i, 0) & 3; break;
                case 'X':
                    {
                        string sub = DrawVariable(s, ref i, true).S ?? throw Err(13);
                        RunDraw(sub, depth + 1);
                        break;
                    }
                default: throw Illegal;
            }
        }
    }

    void DrawMove(double dx, double dy, bool scaled, bool blank, bool back, int c)
    {
        double scale = scaled ? (_drawScale == 0 ? 1 : _drawScale / 4.0) : 1;
        dx *= scale; dy *= scale;
        for (int a = 0; a < _drawAngle; a++) (dx, dy) = (dy, -dx);
        int x = _gx + (int)Math.Round(dx), y = _gy + (int)Math.Round(dy);
        if (!blank) DrawLine(_gx, _gy, x, y, c);
        if (!back) { _gx = x; _gy = y; }
    }

    double DrawNumber(string s, ref int i, double fallback)
    {
        while (i < s.Length && s[i] == ' ') i++;
        if (i < s.Length && s[i] == '=') return N(DrawVariable(s, ref i, false));
        int start = i;
        if (i < s.Length && s[i] is '+' or '-') i++;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        if (i == start) return fallback;
        string t = s[start..i];
        if (t is "+" or "-") return fallback;
        return double.Parse(t, Inv);
    }

    /// <summary>A variable named inside a DRAW / PLAY string: "X&lt;var&gt;;" or "=&lt;var&gt;;", its value read from RAM.</summary>
    Val DrawVariable(string s, ref int i, bool isX)
    {
        if (!isX) i++; // the =
        int end = s.IndexOf(';', i);
        if (end < 0) end = s.Length;
        string name = s[i..end];
        i = Math.Min(s.Length, end + 1);
        // evaluate the name as an expression: run it from a scratch copy in RAM below the stack
        return EvalText(name);
    }

    [NonState] bool _evalScratch;

    /// <summary>Evaluates <paramref name="expr"/> (a variable name, possibly an array element with numbers) written as text.</summary>
    Val EvalText(string expr)
    {
        var bytes = Tokenize(expr);
        int at = PeekW(Strend) + 16;
        if (at + bytes.Length + 1 >= PeekW(Stktop) - 64) throw Err(7);
        var old = new byte[bytes.Length + 1];
        for (int k = 0; k < old.Length; k++) old[k] = Peek(at + k);
        for (int k = 0; k < bytes.Length; k++) Poke(at + k, bytes[k]);
        Poke(at + bytes.Length, 0);
        int save = _txt;
        bool scratch = _evalScratch;
        try { _txt = at; _evalScratch = true; return Expr(); }
        finally
        {
            _evalScratch = scratch;
            _txt = save;
            for (int k = 0; k < old.Length; k++) Poke(at + k, old[k]);
        }
    }

    /// <summary>The few tokens a variable reference inside a string needs: digits as numbers; the rest kept as text.</summary>
    static byte[] Tokenize(string s)
    {
        var r = new List<byte>();
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (char.IsAsciiDigit(ch) && (r.Count == 0 || !char.IsAsciiLetterOrDigit((char)r[^1])))
            {
                int v = 0;
                while (i < s.Length && char.IsAsciiDigit(s[i])) v = v * 10 + (s[i++] - '0');
                i--;
                if (v < 10) r.Add((byte)(0x11 + v));
                else { r.Add(0x1C); r.Add((byte)v); r.Add((byte)(v >> 8)); }
                continue;
            }
            r.Add(ch switch { '+' => TkPlus, '-' => TkMinus, '*' => TkMul, '/' => TkDiv, _ => (byte)ch });
        }
        return [.. r];
    }

    // ------------------------------------------------------------------ sprites

    void PutSprite()
    {
        int n = ByteArg();
        if (n > 31) throw Illegal;
        int at = PeekW(Atrbas) + n * 4;
        if (Accept((byte)','))
        {
            if (!AtEnd() && Cur() != ',')
            {
                var (x, y) = Point();
                // the attribute's Y is one line above where the sprite shows
                int ec = VramPeek(at + 3);
                if (x < 0) { x += 32; VramPoke(at + 3, (byte)(ec | 0x80)); } else VramPoke(at + 3, (byte)(ec & 0x7F));
                VramPoke(at, (byte)(y - 1));
                VramPoke(at + 1, (byte)x);
            }
            if (Accept((byte)','))
            {
                if (!AtEnd() && Cur() != ',') { int c = ByteArg(); VramPoke(at + 3, (byte)(VramPeek(at + 3) & 0xF0 | c & 15)); }
                if (Accept((byte)',') && !AtEnd())
                {
                    int p = ByteArg();
                    VramPoke(at + 2, (byte)(Big ? p * 4 : p));
                }
            }
        }
        Cost(2500);
    }

    // ------------------------------------------------------------------ PLAY

    const int QueueSize = 256;
    /// <summary>The three voices' queues of notes: the tone period (0 a rest), the volume (16 the envelope), the length in
    /// interrupts; with the read and write positions.</summary>
    int[] _qPeriod = new int[3 * QueueSize], _qTicks = new int[3 * QueueSize];
    byte[] _qVol = new byte[3 * QueueSize];
    int[] _qRead = new int[3], _qWrite = new int[3], _qLeft = new int[3];
    // each voice's settings: octave, length, tempo, volume, the envelope's shape and period
    int[] _vOctave = [4, 4, 4], _vLength = [4, 4, 4], _vTempo = [120, 120, 120], _vVolume = [8, 8, 8], _vShape = [1, 1, 1], _vEnv = [255, 255, 255];
    bool[] _vEnvelope = new bool[3], _vPlaying = new bool[3];

    int QueueCount(int v) => (_qWrite[v] - _qRead[v] + QueueSize) % QueueSize;

    bool PlayBusy(int n)
    {
        if (n == 0) return PlayBusy(1) || PlayBusy(2) || PlayBusy(3);
        if (n < 1 || n > 3) throw Illegal;
        return QueueCount(n - 1) > 0 || _qLeft[n - 1] > 0;
    }

    void PlayStmt()
    {
        var strings = new string?[3];
        for (int v = 0; v < 3; v++)
        {
            if (v > 0 && !Accept((byte)',')) break;
            if (!AtEnd() && Cur() != ',') strings[v] = Str();
        }
        // the notes of each voice; the statement waits while a queue has no room for them
        var notes = new List<(int Period, byte Vol, int Ticks)>[3];
        int[] oct = (int[])_vOctave.Clone(), len = (int[])_vLength.Clone(), tempo = (int[])_vTempo.Clone(), vol = (int[])_vVolume.Clone(), shape = (int[])_vShape.Clone(), env = (int[])_vEnv.Clone();
        bool[] envOn = (bool[])_vEnvelope.Clone();
        for (int v = 0; v < 3; v++)
        {
            notes[v] = [];
            if (strings[v] is { } s) ParseMml(s, v, notes[v], oct, len, tempo, vol, shape, env, envOn, 0);
            if (QueueSize - 1 - QueueCount(v) < notes[v].Count) throw new BasicWait();
        }
        Array.Copy(oct, _vOctave, 3); Array.Copy(len, _vLength, 3); Array.Copy(tempo, _vTempo, 3);
        Array.Copy(vol, _vVolume, 3); Array.Copy(shape, _vShape, 3); Array.Copy(env, _vEnv, 3); Array.Copy(envOn, _vEnvelope, 3);
        for (int v = 0; v < 3; v++)
            foreach (var (p, vo, t) in notes[v])
            {
                int w = v * QueueSize + _qWrite[v];
                _qPeriod[w] = p; _qVol[w] = vo; _qTicks[w] = t;
                _qWrite[v] = (_qWrite[v] + 1) % QueueSize;
            }
        Cost(3000 + (strings[0]?.Length ?? 0) * 200);
    }

    static readonly int[] Semitone = [9, 11, 0, 2, 4, 5, 7]; // A B C D E F G

    void ParseMml(string s, int v, List<(int, byte, int)> notes, int[] oct, int[] len, int[] tempo, int[] vol, int[] shape, int[] env, bool[] envOn, int depth)
    {
        if (depth > 8) throw Illegal;
        int i = 0;
        double rate = _m.Vdp.Pal ? 50 : 60;
        int Ticks(int l, int dots)
        {
            double t = rate * 60.0 / tempo[v] * 4.0 / l;
            double add = t;
            for (int d = 0; d < dots; d++) { add /= 2; t += add; }
            return Math.Max(1, (int)Math.Round(t));
        }
        int Dots() { int d = 0; while (i < s.Length && s[i] == '.') { d++; i++; } return d; }
        int Arg(int fallback)
        {
            while (i < s.Length && s[i] == ' ') i++;
            if (i < s.Length && s[i] == '=') return (int)N(DrawVariable(s, ref i, false));
            int start = i;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            return i == start ? fallback : int.Parse(s.AsSpan(start, i - start), provider: Inv);
        }
        byte Vol() => envOn[v] ? (byte)16 : (byte)vol[v];
        void Note(int key, int l, int dots)
        {
            // key 1 = O1 C; O4 A (key 46) = 440 Hz
            double f = 440 * Math.Pow(2, (key - 46) / 12.0);
            int period = Math.Clamp((int)Math.Round(1789772.5 / (16 * f)), 1, 4095);
            notes.Add((period, Vol(), Ticks(l, dots)));
        }
        while (i < s.Length)
        {
            char k = char.ToUpperInvariant(s[i++]);
            switch (k)
            {
                case >= 'A' and <= 'G':
                    {
                        int semi = Semitone[k - 'A'];
                        if (i < s.Length && s[i] is '#' or '+') { semi++; i++; }
                        else if (i < s.Length && s[i] == '-') { semi--; i++; }
                        int l = Arg(len[v]);
                        if (l < 1 || l > 64) throw Illegal;
                        Note((oct[v] - 1) * 12 + semi + 1, l, Dots());
                        break;
                    }
                case 'N':
                    {
                        int n = Arg(0);
                        if (n > 96) throw Illegal;
                        int d = Dots();
                        if (n == 0) notes.Add((0, 0, Ticks(len[v], d))); else Note(n, len[v], d);
                        break;
                    }
                case 'R': { int l = Arg(len[v]); if (l < 1 || l > 64) throw Illegal; notes.Add((0, 0, Ticks(l, Dots()))); break; }
                case 'O': oct[v] = Math.Clamp(Arg(4), 1, 8); break;
                case 'L': len[v] = Math.Clamp(Arg(4), 1, 64); break;
                case 'T': tempo[v] = Math.Clamp(Arg(120), 32, 255); break;
                case 'V': vol[v] = Math.Clamp(Arg(8), 0, 15); envOn[v] = false; break;
                case 'S': shape[v] = Arg(1) & 15; envOn[v] = true; notes.Add((-1, (byte)shape[v], 0)); break;
                case 'M': env[v] = Math.Clamp(Arg(255), 1, 65535); notes.Add((-2, 0, env[v])); break;
                case '<': if (oct[v] > 1) oct[v]--; break;
                case '>': if (oct[v] < 8) oct[v]++; break;
                case 'X': { string sub = DrawVariable(s, ref i, true).S ?? throw Err(13); ParseMml(sub, v, notes, oct, len, tempo, vol, shape, env, envOn, depth + 1); break; }
                case ' ': case ';': break;
                default: throw Illegal;
            }
        }
    }

    /// <summary>Each interrupt: a voice whose note has ended starts its next one (the period, the volume or the envelope).</summary>
    void PlayTick()
    {
        for (int v = 0; v < 3; v++)
        {
            if (_qLeft[v] > 0 && --_qLeft[v] > 0) continue;
            while (QueueCount(v) > 0)
            {
                int r = v * QueueSize + _qRead[v];
                _qRead[v] = (_qRead[v] + 1) % QueueSize;
                int p = _qPeriod[r];
                if (p == -1) { WritePsg(13, _qVol[r]); continue; }
                if (p == -2) { WritePsg(11, (byte)_qTicks[r]); WritePsg(12, (byte)(_qTicks[r] >> 8)); continue; }
                if (p == 0) WritePsg(8 + v, 0);
                else
                {
                    WritePsg(v * 2, (byte)p); WritePsg(v * 2 + 1, (byte)(p >> 8));
                    WritePsg(8 + v, _qVol[r]);
                    if (_qVol[r] == 16) WritePsg(13, (byte)_vShape[v]);
                }
                _qLeft[v] = _qTicks[r];
                break;
            }
            if (_qLeft[v] > 0) _vPlaying[v] = true;
            else if (_vPlaying[v]) { _vPlaying[v] = false; WritePsg(8 + v, 0); }
        }
    }
}
