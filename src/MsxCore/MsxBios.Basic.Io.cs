using System.Text;

namespace MsxCore;

// MSX-BASIC's PRINT and INPUT, the screen and key statements, and the event traps (see MsxBios.Basic.cs).
public sealed partial class MsxBios
{
    // ------------------------------------------------------------------ PRINT

    void Print(bool printer)
    {
        int file = 0;
        if (!printer && Accept((byte)'#'))
        {
            file = ByteArg();
            if (file < 1 || file >= _fileDev.Length || _fileDev[file] == 0) throw Err(59);
            if (!Accept((byte)',')) { if (!AtEnd()) throw Syntax; }
        }
        void Out(string s)
        {
            if (printer) return;
            if (file != 0 && _fileDev[file] == 1) { foreach (char c in s) GrpChar((byte)c); return; }
            if (!TextMode) return;
            foreach (char c in s) PutChar((byte)c);
            Cost(s.Length * 300);
        }
        int Column() => Peek(Csrx) - 1;
        bool newline = true;
        while (!AtEnd())
        {
            newline = true;
            if (Accept((byte)';')) { newline = false; continue; }
            if (Accept((byte)','))
            {
                newline = false;
                if (TextMode && file == 0)
                {
                    int col = Column(), w = LineWidth;
                    int next = (col / 14 + 1) * 14;
                    if (next + 14 > w) Out("\r\n"); else Out(new string(' ', next - col));
                }
                continue;
            }
            if (Accept(TkUsing)) { PrintUsing(Out); return; }
            if (Accept(TkSpc)) { int n = ByteArg(); Expect((byte)')'); Out(new string(' ', n)); newline = false; continue; }
            if (Accept(TkTab))
            {
                int n = ByteArg(); Expect((byte)')');
                int col = Column();
                if (n > col) Out(new string(' ', n - col));
                newline = false;
                continue;
            }
            var v = Expr();
            string text = v.T == 3 ? v.S! : NumText(v) + " ";
            if (TextMode && file == 0 && text.Length <= LineWidth && Column() + text.Length > LineWidth && Column() > 0) Out("\r\n");
            Out(text);
            newline = true;
            if (Cur() is (byte)';' or (byte)',') continue;
        }
        if (newline) Out("\r\n");
    }

    /// <summary>PRINT USING: the format's numeric fields (# . , + - ** $$ ^^^^) and string fields (! &amp; \ \).</summary>
    void PrintUsing(Action<string> output)
    {
        string fmt = Str();
        if (!Accept((byte)';')) Expect((byte)',');
        var sb = new StringBuilder();
        int fi = 0;
        bool any = false;
        bool last;
        while (true)
        {
            if (AtEnd()) { last = true; break; }
            var v = Expr();
            any = true;
            // copy literal text up to the next field, then format v with that field
            bool done = false;
            int guard = 0;
            while (!done)
            {
                if (fi >= fmt.Length) { if (guard++ > 1) throw Illegal; fi = 0; }
                char c = fmt[fi];
                if (c == '_' && fi + 1 < fmt.Length) { sb.Append(fmt[fi + 1]); fi += 2; continue; }
                // '@' is a whole-string field like '&': Scope On's score line formats "Hi-SCORE :" with it (from that game, unverified)
                if (v.T == 3 && (c is '!' or '&' or '@' || c == '\\'))
                {
                    if (c == '!') { sb.Append(v.S!.Length > 0 ? v.S[0] : ' '); fi++; }
                    else if (c is '&' or '@') { sb.Append(v.S); fi++; }
                    else
                    {
                        int j = fi + 1;
                        while (j < fmt.Length && fmt[j] == ' ') j++;
                        if (j < fmt.Length && fmt[j] == '\\')
                        {
                            int w = j - fi + 1;
                            sb.Append(v.S!.Length >= w ? v.S[..w] : v.S.PadRight(w));
                            fi = j + 1;
                        }
                        else { sb.Append(c); fi++; continue; }
                    }
                    done = true;
                    continue;
                }
                if (v.T != 3 && (c is '#' or '+' || (c is '*' or '$' && fi + 1 < fmt.Length && fmt[fi + 1] == c) || (c == '.' && fi + 1 < fmt.Length && fmt[fi + 1] == '#')))
                {
                    fi = NumberField(fmt, fi, v.N, sb);
                    done = true;
                    continue;
                }
                if (v.T == 3 && c is '#') throw Err(13);
                sb.Append(c);
                fi++;
            }
            if (Accept((byte)';') || Accept((byte)',')) { if (AtEnd()) { last = false; break; } continue; }
            last = true;
            break;
        }
        // literal text after the last field
        while (any && fi < fmt.Length && fmt[fi] is not ('#' or '!' or '&' or '\\' or '+' or '*' or '$')) sb.Append(fmt[fi++]);
        if (last) sb.Append("\r\n");
        output(sb.ToString());
    }

    static int NumberField(string fmt, int i, double v, StringBuilder sb)
    {
        bool plusFront = false, stars = false, dollar = false, comma = false, minusEnd = false, plusEnd = false;
        int left = 0, right = -1, exp = 0;
        if (fmt[i] == '+') { plusFront = true; i++; }
        if (i + 1 < fmt.Length && fmt[i] == '*' && fmt[i + 1] == '*') { stars = true; left += 2; i += 2; if (i < fmt.Length && fmt[i] == '$') { dollar = true; left++; i++; } }
        else if (i + 1 < fmt.Length && fmt[i] == '$' && fmt[i + 1] == '$') { dollar = true; left += 2; i += 2; }
        while (i < fmt.Length && (fmt[i] == '#' || fmt[i] == ',')) { if (fmt[i] == ',') comma = true; left++; i++; }
        if (i < fmt.Length && fmt[i] == '.') { right = 0; i++; while (i < fmt.Length && fmt[i] == '#') { right++; i++; } }
        if (i + 3 < fmt.Length && fmt.AsSpan(i, 4).SequenceEqual("^^^^")) { exp = 4; i += 4; }
        if (i < fmt.Length && fmt[i] == '-') { minusEnd = true; i++; }
        else if (i < fmt.Length && fmt[i] == '+' && !plusFront) { plusEnd = true; i++; }
        int decimals = Math.Max(0, right);
        string body;
        if (exp > 0)
        {
            body = Math.Abs(v).ToString((left > 0 ? new string('0', Math.Max(1, left - (dollar ? 1 : 0))) : "") + "." + new string('0', decimals) + "E+00", Inv);
        }
        else
        {
            double r = Math.Round(Math.Abs(v), decimals, MidpointRounding.AwayFromZero);
            body = r.ToString((comma ? "#,0" : "0") + (right >= 0 ? "." + new string('0', decimals) : ""), Inv);
            if (body.StartsWith("0.", StringComparison.Ordinal) && left <= 1) body = body[1..];
        }
        string sign = v < 0 ? "-" : plusFront || plusEnd ? "+" : "";
        string lead = (plusFront || (!minusEnd && !plusEnd && v < 0) ? sign : "") + (dollar ? "$" : "") + body;
        int width = left + (right >= 0 ? right + 1 : 0) + exp + (plusFront ? 1 : 0);
        if (lead.Length > width) sb.Append('%').Append(lead);
        else sb.Append(stars ? '*' : ' ', width - lead.Length).Append(lead);
        if (minusEnd) sb.Append(v < 0 ? '-' : ' ');
        if (plusEnd) sb.Append(v < 0 ? '-' : '+');
        return i;
    }

    // ------------------------------------------------------------------ INPUT

    bool _inputReady;
    int _inputStmt;

    void Input(bool line)
    {
        bool prompt = Cur() == 0x22;
        string text = "";
        if (prompt)
        {
            text = Str();
            if (!Accept((byte)';')) Expect((byte)',');
        }
        if (!_inputReady)
        {
            if (TextMode) { Print(text); if (!line) Print("? "); }
            _inputLen = 0;
            _inputStmt = _stmt;
            _basicState = BasicInput;
            throw new BasicWait();
        }
        _inputReady = false;
        string typed = Encoding.Latin1.GetString(_inputBuf, 0, _inputLen);
        if (line)
        {
            var (addr, type) = VarRef(false);
            if (type != 3) throw Err(13);
            StoreString(addr, typed);
            return;
        }
        var items = SplitInput(typed);
        int k = 0;
        do
        {
            var (addr, type) = VarRef(false);
            string item = k < items.Count ? items[k] : "";
            k++;
            if (type == 3) StoreString(addr, item);
            else
            {
                if (!TryParseNumber(item.Trim(), out double d))
                {
                    if (TextMode) Print("?Redo from start\r\n");
                    _txt = _stmt;
                    _inputReady = false;
                    // ask again
                    if (TextMode) { Print(text); Print("? "); }
                    _inputLen = 0;
                    _basicState = BasicInput;
                    throw new BasicWait();
                }
                StoreNum(addr, type, d);
            }
        }
        while (Accept((byte)','));
    }

    static List<string> SplitInput(string s)
    {
        var r = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        foreach (char c in s)
        {
            if (c == '"') { q = !q; continue; }
            if (c == ',' && !q) { r.Add(sb.ToString().Trim()); sb.Clear(); continue; }
            sb.Append(c);
        }
        r.Add(q ? sb.ToString() : sb.ToString().Trim());
        return r;
    }

    void InputStep()
    {
        while (KeyWaiting)
        {
            byte c = TakeKey();
            if (c == 0x0D)
            {
                if (TextMode) { PutChar(0x0D); PutChar(0x0A); }
                // the statement is executed again with the line typed
                _inputReady = true;
                _basicState = BasicRun;
                _txt = _inputStmt;
                return;
            }
            if (c == 0x08) { if (_inputLen > 0) { _inputLen--; if (TextMode) { PutChar(0x08); PutChar(0x20); PutChar(0x08); } } continue; }
            if (c < 0x20 || _inputLen >= 255) continue;
            _inputBuf[_inputLen++] = c;
            if (TextMode) PutChar(c);
        }
    }

    // ------------------------------------------------------------------ the screen

    void ClsStmt()
    {
        Cls();
        _gx = _gy = 0;
        Cost(20000);
    }

    void WidthStmt()
    {
        int w = ByteArg();
        int mode = Peek(Scrmod);
        int max = mode == 1 ? 32 : Msx2 ? 80 : 40;
        if (w < 1 || w > max) throw Illegal;
        if (mode == 1) Poke(Linl32, (byte)w); else Poke(Linl40, (byte)w);
        Poke(Linlen, (byte)w);
        if (mode == 1) Init32(); else Initxt();
    }

    void Locate()
    {
        int x = Peek(Csrx) - 1, y = Peek(Csry) - 1;
        if (!AtEnd() && Cur() != ',') x = ByteArg();
        if (Accept((byte)','))
        {
            if (!AtEnd() && Cur() != ',') y = ByteArg();
            if (Accept((byte)',')) ByteArg();
        }
        x = Math.Clamp(x, 0, LineWidth - 1);
        y = Math.Clamp(y, 0, Rows - 1);
        Poke(Csrx, (byte)(x + 1));
        Poke(Csry, (byte)(y + 1));
    }

    void ColorStmt()
    {
        if (Accept(TkEq))
        {
            // COLOR=(n,r,g,b) on the MSX2; COLOR=NEW / RESTORE
            if (Accept((byte)'('))
            {
                int c = ByteArg(); Expect((byte)','); int r = ByteArg(); Expect((byte)','); int g = ByteArg(); Expect((byte)','); int b = ByteArg();
                Expect((byte)')');
                if (Msx2) SetPalette(c & 15, r & 7, g & 7, b & 7);
                return;
            }
            if (Accept(TkNew)) { if (Msx2) InitPalette(); return; }
            SkipStatement();
            return;
        }
        if (!AtEnd() && Cur() != ',') Poke(Forclr, ByteArg());
        if (Accept((byte)','))
        {
            if (!AtEnd() && Cur() != ',') Poke(Bakclr, ByteArg());
            if (Accept((byte)',') && !AtEnd()) Poke(Bdrclr, ByteArg());
        }
        Chgclr();
    }

    void ScreenStmt()
    {
        if (!AtEnd() && Cur() != ',')
        {
            int mode = ByteArg();
            if (mode > (Msx2 ? 8 : 3)) throw Illegal;
            Cpu.A = (byte)mode;
            Chgmod();
            _gx = _gy = 0;
            Cost(40000);
        }
        if (Accept((byte)','))
        {
            if (!AtEnd() && Cur() != ',')
            {
                int size = ByteArg();
                if (size > 3) throw Illegal;
                byte r1 = (byte)(SavedReg(1) & ~3 | size);
                OutReg(1, r1);
                Clrspr();
            }
            if (Accept((byte)','))
            {
                if (!AtEnd() && Cur() != ',') Poke(Cliksw, ByteArg());
                while (Accept((byte)',')) { if (!AtEnd() && Cur() != ',') Num(); }
            }
        }
    }

    void VdpWrite(int r, byte v)
    {
        if (r > (Msx2 ? 23 : 7)) throw Illegal;
        OutReg(r, v);
    }

    int VdpRead(int r)
    {
        if (r is >= 0 and < 8) return SavedReg(r);
        if (r == 8) return Peek(Statfl);
        if (Msx2 && r is > 8 and <= 24) return SavedReg(r - 1);
        if (Msx2 && r is < 0 and >= -9) { OutReg(15, (byte)-r); int s = _m.In(0x99); OutReg(15, 0); return s; }
        throw Illegal;
    }

    void KeyStmt()
    {
        if (Accept(TkOn)) { Dspfnk(); return; }
        if (Accept(TkOff)) { Erafnk(); return; }
        if (Accept(TkList)) return;
        if (Accept((byte)'('))
        {
            int n = ByteArg();
            Expect((byte)')');
            if (n < 1 || n > 10) throw Illegal;
            TrapSwitch(TrapKey + n - 1);
            return;
        }
        int k = ByteArg();
        if (k < 1 || k > 10) throw Illegal;
        Expect((byte)',');
        string s = Str();
        if (s.Length > 15) s = s[..15];
        int at = Fnkstr + (k - 1) * 16;
        for (int i = 0; i < 16; i++) Poke(at + i, i < s.Length ? (byte)s[i] : (byte)0);
    }

    void BeepStmt()
    {
        // a short tone on channel A (about 1.3 kHz for a tenth of a second; unverified)
        WritePsg(0, 0x55); WritePsg(1, 0);
        WritePsg(8, 13);
        _beepTicks = 6;
        Cost(2000);
    }

    // ------------------------------------------------------------------ event traps

    const int TrapKey = 0, TrapStop = 10, TrapSprite = 11, TrapStrig = 12, TrapInterval = 17, TrapCount = 18;
    /// <summary>Each trap's line (0: none), its switch (0 off, 1 on, 2 stop), its event seen, its handler running.</summary>
    int[] _trapLine = new int[TrapCount];
    byte[] _trapMode = new byte[TrapCount];
    bool[] _trapFlag = new bool[TrapCount], _trapBusy = new bool[TrapCount];
    int _interval, _intervalCount, _beepTicks;
    byte _strigLast, _fkeyLast;

    void ClearTraps()
    {
        Array.Clear(_trapLine); Array.Clear(_trapMode); Array.Clear(_trapFlag); Array.Clear(_trapBusy);
        _interval = _intervalCount = 0;
        _fnCount = 0;
    }

    void OnTrap(int first, int count)
    {
        Expect(TkGosub);
        for (int i = 0; i < count; i++)
        {
            if (AtLineRef()) _trapLine[first + i] = LineRef();
            if (!Accept((byte)',')) return;
        }
    }

    void TrapSwitch(int id)
    {
        if (Accept(TkOn)) { _trapMode[id] = 1; return; }
        if (Accept(TkOff)) { _trapMode[id] = 0; _trapFlag[id] = false; return; }
        if (Accept(TkStop)) { _trapMode[id] = 2; return; }
        throw Syntax;
    }

    void IntervalStmt() => TrapSwitch(TrapInterval);

    void SpriteStmt()
    {
        if (Accept((byte)'$'))
        {
            Expect((byte)'(');
            int n = ByteArg();
            Expect((byte)')');
            Expect(TkEq);
            string s = Str();
            bool big = Big;
            if (n > (big ? 63 : 255)) throw Illegal;
            int size = big ? 32 : 8;
            int at = PeekW(Patbas) + n * size;
            var bytes = new byte[size];
            for (int i = 0; i < size; i++) bytes[i] = i < s.Length ? (byte)s[i] : (byte)0;
            VramWriteBytes(at, bytes);
            Cost(3000);
            return;
        }
        TrapSwitch(TrapSprite);
    }

    /// <summary>Between statements: a trap whose event came and whose switch is on calls its line, as GOSUB does.</summary>
    bool CheckTraps()
    {
        for (int id = 0; id < TrapCount; id++)
        {
            if (!_trapFlag[id] || _trapMode[id] != 1 || _trapBusy[id] || _trapLine[id] == 0) continue;
            _trapFlag[id] = false;
            _trapBusy[id] = true;
            Gosub(_trapLine[id], id);
            Cost(1000);
            return true;
        }
        return false;
    }

    void TrapReturned(int id) => _trapBusy[id] = false;

    /// <summary>The interrupt's part for BASIC: the music, ON INTERVAL, ON SPRITE (the VDP's collision flag), ON STRIG and ON KEY.</summary>
    void BasicTimer()
    {
        if (_basicState == BasicOff) return;
        PlayTick();
        if (_beepTicks > 0 && --_beepTicks == 0) WritePsg(8, 0);
        if (_trapMode[TrapInterval] != 0 && _interval > 0 && --_intervalCount <= 0) { _intervalCount = _interval; _trapFlag[TrapInterval] = true; }
        if (_trapMode[TrapSprite] != 0 && (Peek(Statfl) & 0x20) != 0) _trapFlag[TrapSprite] = true;
        byte trig = 0;
        for (int i = 0; i < 5; i++)
        {
            if (_trapMode[TrapStrig + i] == 0) continue;
            byte a = Cpu.A;
            Cpu.A = (byte)i; Gttrig();
            if (Cpu.A != 0) trig |= (byte)(1 << i);
            Cpu.A = a;
        }
        byte pressed = (byte)(trig & ~_strigLast);
        _strigLast = trig;
        for (int i = 0; i < 5; i++) if ((pressed & 1 << i) != 0) _trapFlag[TrapStrig + i] = true;
        // F1-F5: row 6 bits 5-7, row 7 bits 0-1 (with SHIFT: F6-F10)
        byte f = (byte)((_m.Keys[6] >> 5 & 7) | (_m.Keys[7] & 3) << 3);
        byte fdown = (byte)(f & ~_fkeyLast);
        _fkeyLast = f;
        bool shift = (_m.Keys[6] & 1) != 0;
        for (int i = 0; i < 5; i++)
            if ((fdown & 1 << i) != 0)
            {
                int id = TrapKey + i + (shift ? 5 : 0);
                if (_trapMode[id] != 0) _trapFlag[id] = true;
            }
    }

    // ------------------------------------------------------------------ the GRP: device

    /// <summary>A character drawn on the graphics screen at the graphics cursor in the foreground colour (PRINT #n to GRP:).</summary>
    void GrpChar(byte c)
    {
        if (c < 0x20)
        {
            if (c == 0x0D) _gx = 0;
            else if (c == 0x0A) _gy += 8;
            return;
        }
        int fg = Peek(Forclr);
        int font = FontAddress + c * 8;
        for (int row = 0; row < 8; row++)
        {
            byte bits = MainRom[font + row];
            for (int col = 0; col < 8; col++)
                if ((bits & (0x80 >> col)) != 0) SetPixel(_gx + col, _gy + row, fg);
        }
        _gx += 8;
        Cost(4000);
    }
}
