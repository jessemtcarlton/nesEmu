using System.Globalization;
using System.Text;
using Mos6502Core;

namespace CommodoreCore;

// BeamRacer BASIC: the BASIC V2 language as the Programmer's Reference Guides document it (statements, functions, operators,
// error messages, the token table, the program and variable formats in memory), interpreted here statement by statement. The
// program, the variables (5-byte floating point, integers, string descriptors, arrays) and the strings live in the machine's
// RAM in the documented formats at the documented pointers (2Bh TXTTAB, 2Dh VARTAB, 2Fh ARYTAB, 31h STREND, 33h FRETOP, 37h
// MEMSIZ), so programs that PEEK them, and LOAD / SAVE, see what they expect. Between statements the CPU runs a short delay loop
// in the ROM, so time passes at roughly BASIC's speed and interrupts (keyboard, clock) go on.
public sealed partial class CbmFirmware
{
    static readonly string[] Tokens =
    [
        "END", "FOR", "NEXT", "DATA", "INPUT#", "INPUT", "DIM", "READ", "LET", "GOTO", "RUN", "IF", "RESTORE", "GOSUB", "RETURN", "REM",
        "STOP", "ON", "WAIT", "LOAD", "SAVE", "VERIFY", "DEF", "POKE", "PRINT#", "PRINT", "CONT", "LIST", "CLR", "CMD", "SYS", "OPEN",
        "CLOSE", "GET", "NEW", "TAB(", "TO", "FN", "SPC(", "THEN", "NOT", "STEP", "+", "-", "*", "/", "^", "AND", "OR", ">", "=", "<",
        "SGN", "INT", "ABS", "USR", "FRE", "POS", "SQR", "RND", "LOG", "EXP", "COS", "SIN", "TAN", "ATN", "PEEK", "LEN", "STR$", "VAL",
        "ASC", "CHR$", "LEFT$", "RIGHT$", "MID$", "GO",
    ];

    const byte TkEnd = 0x80, TkFor = 0x81, TkNext = 0x82, TkData = 0x83, TkInputN = 0x84, TkInput = 0x85, TkDim = 0x86, TkRead = 0x87,
        TkLet = 0x88, TkGoto = 0x89, TkRun = 0x8A, TkIf = 0x8B, TkRestore = 0x8C, TkGosub = 0x8D, TkReturn = 0x8E, TkRem = 0x8F,
        TkStop = 0x90, TkOn = 0x91, TkWait = 0x92, TkLoad = 0x93, TkSave = 0x94, TkVerify = 0x95, TkDef = 0x96, TkPoke = 0x97,
        TkPrintN = 0x98, TkPrint = 0x99, TkCont = 0x9A, TkList = 0x9B, TkClr = 0x9C, TkCmd = 0x9D, TkSys = 0x9E, TkOpen = 0x9F,
        TkClose = 0xA0, TkGet = 0xA1, TkNew = 0xA2, TkTab = 0xA3, TkTo = 0xA4, TkFn = 0xA5, TkSpc = 0xA6, TkThen = 0xA7, TkNot = 0xA8,
        TkStep = 0xA9, TkPlus = 0xAA, TkMinus = 0xAB, TkMul = 0xAC, TkDiv = 0xAD, TkPow = 0xAE, TkAnd = 0xAF, TkOr = 0xB0, TkGt = 0xB1,
        TkEq = 0xB2, TkLt = 0xB3, TkSgn = 0xB4, TkGo = 0xCB, TkPi = 0xFF;

    const int TxtTab = 0x2B, VarTab = 0x2D, AryTab = 0x2F, StrEnd = 0x31, FreTop = 0x33, MemSiz = 0x37, CurLin = 0x39,
        DatPtr = 0x41, TxtPtr = 0x7A, RndSeed = 0x8B, Buf = 0x0200, SysA = 0x030C;

    // BASIC's own state (not in RAM on the real machine either: there it is on the CPU stack)
    int _bmode; // 0 READY, 1 reading a direct line, 2 running, 3 INPUT waiting, 4 in SYS, 5 listing
    int _lineAddr; // the current program line (its link field); -1 in direct mode
    int _listAddr, _listTo;
    int _inputAddr, _inputFile = -1;
    const int StackMax = 48;
    readonly int[] _stType = new int[StackMax], _stVar = new int[StackMax], _stTxt = new int[StackMax], _stLine = new int[StackMax];
    readonly double[] _stLimit = new double[StackMax], _stStep = new double[StackMax];
    int _sp;
    int _cmdFile = -1;
    int _contTxt = -1, _contLine = -1;


    // ------------------------------------------------------------------ start, READY, the main loop

    void ColdBasic()
    {
        var c = _host.Cpu;
        BasicRam();
        BasicVectors();
        BasicBanner();
        c.P &= unchecked((byte)~Mos6502.FlagI);
        Ready();
    }

    // the cold start's parts, each also an entry of its own (BASIC's set-up routines in the KERNAL ROM's address range, which
    // cartridges that run a BASIC program from their ROM call: see CbmFirmware.BuildRom)
    void BasicRam()
    {
        var (start, end, _) = _host.Memory;
        PokeWord(TxtTab, start);
        PokeWord(MemSiz, end);
        Poke(start - 1, 0);
        NewProgram();
    }

    // the documented BASIC vectors (error, main) as the ROM BASIC of each machine sets them (C64 E38Bh and A483h; VIC-20 C43Ah and C483h):
    // the built-in BASIC runs no code through them, so they are the values a program reads back, not a dispatch
    void BasicVectors()
    {
        if (_kind == CbmKind.Vic20) { PokeWord(0x0300, 0xC43A); PokeWord(0x0302, 0xC483); }
        else { PokeWord(0x0300, 0xE38B); PokeWord(0x0302, 0xA483); }
    }

    void BasicBanner()
    {
        int free = Word(MemSiz) - Word(TxtTab) - 2;
        Clrchn();
        Print(_kind == CbmKind.C64 ? "\n BEAMRACER BASIC FOR THE COMMODORE 64\n" : "\nBEAMRACER BASIC\nFOR THE VIC-20\n");
        Print("\n " + free.ToString(CultureInfo.InvariantCulture) + " BYTES FREE\n");
    }

    // the end of the cold start: BASIC's main loop with a fresh stack, taking what is in the keyboard buffer
    void BasicMainLoop()
    {
        var c = _host.Cpu;
        c.S = 0xFA;
        c.P &= unchecked((byte)~(Mos6502.FlagI | Mos6502.FlagD));
        Clrchn();
        Ready();
    }

    void WarmStart()
    {
        var c = _host.Cpu;
        c.S = 0xFA;
        c.P &= unchecked((byte)~(Mos6502.FlagI | Mos6502.FlagD));
        Clrchn();
        _cmdFile = -1;
        Poke(Ndx, 0);
        Ready();
    }

    void Ready()
    {
        Print("\nREADY.\n");
        _bmode = 1;
        _lineAddr = -1;
        _linePos = -1;
        PokeWord(CurLin, 0xFF00);
        Jump(StubOf(Trap.BasicStep));
    }

    void BasicStep()
    {
        var c = _host.Cpu;
        c.P &= unchecked((byte)~Mos6502.FlagI);
        try
        {
            switch (_bmode)
            {
                case 1:
                    if (!EditorPoll()) { Wait(); return; }
                    DirectLine();
                    break;
                case 2:
                    if (Peek(StopFlag) == 0x7F) { Break(); Ready(); return; }
                    Statement();
                    break;
                case 3:
                    if (Peek(StopFlag) == 0x7F) { Break(); Ready(); return; }
                    if (!EditorPoll()) { Wait(); return; }
                    FinishInput();
                    break;
                case 5:
                    if (Peek(StopFlag) == 0x7F || !ListOne()) { _bmode = _lineAddr < 0 && Peek(CurLin + 1) == 0xFF ? 0 : 2; if (_bmode == 0) { Ready(); return; } }
                    break;
                default: Ready(); return;
            }
        }
        catch (CbmBasicException e) { Error(e.Message); return; }
        if (_bmode == 0) { Ready(); return; }
        if (_bmode == 4) return; // SYS: the CPU runs the program
        if (_bmode is 1 or 3) { Wait(); return; }
        c.X = 80; // about 400 cycles a statement
        Jump(_delayLoop);
    }

    void Break()
    {
        Poke(Ndx, 0);
        _contTxt = Word(TxtPtr); _contLine = _lineAddr;
        Print("\nBREAK" + (_lineAddr >= 0 ? " IN " + Word(CurLin) : "") + "\n");
        _bmode = 0;
    }

    void Error(string message)
    {
        Clrchn();
        _cmdFile = -1;
        Print("\n?" + message + "  ERROR" + (_lineAddr >= 0 ? " IN " + Word(CurLin) : "") + "\n");
        _bmode = 0;
        _sp = 0;
        Ready();
    }

    // ------------------------------------------------------------------ direct lines, tokenizing, the program text

    void DirectLine()
    {
        int n = _lineLen;
        _linePos = -1;
        int i = 0;
        while (i < n && _lineBuf[i] == ' ') i++;
        if (i >= n) return;
        if (_lineBuf[i] is >= (byte)'0' and <= (byte)'9')
        {
            int num = 0;
            while (i < n && _lineBuf[i] is >= (byte)'0' and <= (byte)'9') { num = num * 10 + (_lineBuf[i] - '0'); i++; if (num > 63999) throw new CbmBasicException("SYNTAX"); }
            while (i < n && _lineBuf[i] == ' ') i++; // the spaces after the number are not stored (LIST puts one back)
            var tokens = Crunch(_lineBuf.AsSpan(i, n - i));
            StoreLine(num, tokens);
            return;
        }
        var t = Crunch(_lineBuf.AsSpan(i, n - i));
        for (int k = 0; k < t.Length; k++) Poke(Buf + k, t[k]);
        Poke(Buf + t.Length, 0);
        PokeWord(TxtPtr, Buf);
        PokeWord(CurLin, 0xFF00);
        _lineAddr = -1;
        _bmode = 2;
        Statement();
    }

    /// <summary>Tokenizes a line: keywords (and their abbreviations: first letters then the next one shifted) outside quotes
    /// and after REM / DATA left alone.</summary>
    static byte[] Crunch(ReadOnlySpan<byte> text)
    {
        var o = new List<byte>();
        bool quote = false, rem = false, data = false;
        for (int i = 0; i < text.Length;)
        {
            byte ch = text[i];
            if (ch == '"') quote = !quote;
            if (quote || rem || (data && ch != ':'))
            {
                o.Add(ch); i++;
                continue;
            }
            if (ch == ':') data = false;
            if (ch == '?') { o.Add(TkPrint); i++; continue; }
            if (ch == 0xFF) { o.Add(TkPi); i++; continue; }
            if (ch == ' ') { o.Add(ch); i++; continue; }
            int tk = -1, len = 0;
            for (int t = 0; t < Tokens.Length && tk < 0; t++)
            {
                var w = Tokens[t];
                int k = 0;
                while (k < w.Length && i + k < text.Length && text[i + k] == w[k]) k++;
                if (k == w.Length) { tk = t; len = k; break; }
                // abbreviation: the letters so far then the next letter shifted
                if (k > 0 && k < w.Length && i + k < text.Length && text[i + k] == w[k] + 0x80 && w[k] is >= 'A' and <= 'Z') { tk = t; len = k + 1; }
            }
            if (tk >= 0)
            {
                byte code = (byte)(0x80 + tk);
                o.Add(code);
                i += len;
                if (code == TkRem) rem = true;
                if (code == TkData) data = true;
                continue;
            }
            o.Add(ch); i++;
        }
        return o.ToArray();
    }

    void NewProgram()
    {
        int t = Word(TxtTab);
        Poke(t, 0); Poke(t + 1, 0);
        PokeWord(VarTab, t + 2);
        Clr();
    }

    void Clr()
    {
        int v = Word(VarTab);
        PokeWord(AryTab, v);
        PokeWord(StrEnd, v);
        PokeWord(FreTop, Word(MemSiz));
        _sp = 0;
        Restore();
        Clall();
    }

    void Clall()
    {
        Poke(Ldtnd, 0);
        Array.Clear(_fileMode);
        Clrchn();
    }

    void Restore()
    {
        PokeWord(DatPtr, Word(TxtTab) - 1);
        _dataLine = -1;
    }

    int _dataLine = -1;

    /// <summary>Links the program's lines again (after LOAD / editing) and sets VARTAB after its end.</summary>
    void Relink()
    {
        int a = Word(TxtTab);
        while (a < 0xFFFF && (Peek(a) | Peek(a + 1)) != 0)
        {
            int p = a + 4;
            while (p < 0xFFFF && Peek(p) != 0) p++;
            PokeWord(a, p + 1);
            a = p + 1;
        }
        PokeWord(VarTab, a + 2);
    }

    int FindLine(int num, out bool exact)
    {
        int a = Word(TxtTab);
        while ((Peek(a) | Peek(a + 1)) != 0)
        {
            int n = Word(a + 2);
            if (n >= num) { exact = n == num; return a; }
            a = Word(a);
        }
        exact = false;
        return a;
    }

    void StoreLine(int num, byte[] tokens)
    {
        Clr();
        int at = FindLine(num, out bool exact);
        int end = Word(VarTab);
        if (exact)
        {
            int next = Word(at);
            int len = next - at;
            for (int a = next; a < end; a++) Poke(a - len, Peek(a));
            end -= len;
            PokeWord(VarTab, end);
        }
        // trailing spaces do not make a line
        int tl = tokens.Length;
        while (tl > 0 && tokens[tl - 1] == ' ') tl--;
        if (tl > 0)
        {
            int size = 4 + tl + 1;
            if (end + size >= Word(MemSiz)) throw new CbmBasicException("OUT OF MEMORY");
            for (int a = end - 1; a >= at; a--) Poke(a + size, Peek(a));
            PokeWord(at, 0x0101); // any non-zero link: Relink makes the real ones (zero would end the program here)
            PokeWord(at + 2, num);
            for (int k = 0; k < tl; k++) Poke(at + 4 + k, tokens[k]);
            Poke(at + 4 + tl, 0);
        }
        Relink();
        Clr();
    }

    // ------------------------------------------------------------------ the text pointer

    int Ptr { get => Word(TxtPtr); set => PokeWord(TxtPtr, value); }

    byte Cur() { int p = Ptr; byte b = Peek(p); while (b == ' ') { p++; b = Peek(p); } Ptr = p; return b; }
    byte Next() { byte b = Cur(); Ptr++; return b; }
    bool Accept(byte b) { if (Cur() != b) return false; Ptr++; return true; }
    void Expect(byte b) { if (!Accept(b)) throw new CbmBasicException("SYNTAX"); }
    bool AtEnd() { byte b = Cur(); return b is 0 or (byte)':'; }

    // ------------------------------------------------------------------ statements

    void Statement()
    {
        byte b = Cur();
        if (b == ':') { Ptr++; return; }
        if (b == 0) { NextLine(); return; }
        Ptr++;
        switch (b)
        {
            case TkEnd: _contTxt = Ptr; _contLine = _lineAddr; _bmode = 0; return;
            case TkStop: Break(); return;
            case TkRem: SkipLine(); return;
            case TkData: SkipStatement(); return;
            case TkPrint: PrintStatement(); return;
            case TkPrintN: { int f = ByteExpr(); int prev = Peek(Dflto); int e = Chkout(f); if (e != 0) throw new CbmBasicException("FILE NOT OPEN"); if (!AtEnd()) Expect((byte)','); PrintStatement(); RestoreOut(prev); return; }
            case TkCmd: { int f = ByteExpr(); if (Chkout(f) != 0) throw new CbmBasicException("FILE NOT OPEN"); _cmdFile = f; if (!AtEnd()) { Expect((byte)','); PrintStatement(); } return; }
            case TkGoto: Goto(LineNumber()); return;
            case TkGo: Expect(TkTo); Goto(LineNumber()); return;
            case TkGosub: PushFrame(1, 0, 0, 0); Goto(LineNumber()); return;
            case TkReturn: Return(); return;
            case TkIf: If(); return;
            case TkOn: On(); return;
            case TkFor: For(); return;
            case TkNext: NextStatement(); return;
            case TkLet: Assign(); return;
            case TkDim: Dim(); return;
            case TkRead: Read(); return;
            case TkRestore: Restore(); return;
            case TkPoke: { int a = WordExpr(); Expect((byte)','); int v = ByteExpr(); _host.Write((ushort)a, (byte)v); return; }
            case TkSys: Sys(); return;
            case TkWait: Wait3(); return;
            case TkInput: Input(-1); return;
            case TkInputN: { int f = ByteExpr(); Expect((byte)','); Input(f); return; }
            case TkGet: Get(-1); return;
            case TkRun: Run(); return;
            case TkList: List(); return;
            case TkNew: NewProgram(); _bmode = 0; return;
            case TkClr: Clr(); return;
            case TkCont: Cont(); return;
            case TkLoad: LoadStatement(false); return;
            case TkVerify: LoadStatement(true); return;
            case TkSave: SaveStatement(); return;
            case TkOpen: OpenStatement(); return;
            case TkClose: { int f = ByteExpr(); CloseFile(f); if (_cmdFile == f) _cmdFile = -1; return; }
            case TkDef: Def(); return;
            default:
                if (b >= 0x80 && b != TkPi) throw new CbmBasicException("SYNTAX");
                Ptr--;
                Assign();
                return;
        }
    }

    void RestoreOut(int prev) { Poke(Dflto, prev); if (_cmdFile >= 0) Chkout(_cmdFile); }

    void NextLine()
    {
        if (_lineAddr < 0) { _bmode = 0; return; }
        int next = Word(_lineAddr);
        if (next == 0 || (Peek(next) | Peek(next + 1)) == 0) { _bmode = 0; _contTxt = -1; return; }
        SetLine(next);
    }

    void SetLine(int addr)
    {
        _lineAddr = addr;
        PokeWord(CurLin, Word(addr + 2));
        Ptr = addr + 4;
    }

    void SkipLine() { int p = Ptr; while (Peek(p) != 0) p++; Ptr = p; }

    void SkipStatement()
    {
        int p = Ptr;
        bool quote = false;
        while (Peek(p) != 0 && (quote || Peek(p) != ':')) { if (Peek(p) == '"') quote = !quote; p++; }
        Ptr = p;
    }

    int LineNumber()
    {
        Cur();
        int n = 0, p = Ptr;
        bool any = false;
        while (Peek(p) is >= (byte)'0' and <= (byte)'9') { n = n * 10 + Peek(p) - '0'; p++; any = true; if (n > 63999) throw new CbmBasicException("SYNTAX"); }
        if (!any) throw new CbmBasicException("SYNTAX");
        Ptr = p;
        return n;
    }

    void Goto(int num)
    {
        int a = FindLine(num, out bool exact);
        if (!exact) throw new CbmBasicException("UNDEF'D STATEMENT");
        SetLine(a);
        _bmode = 2;
    }

    void PushFrame(int type, int var, double limit, double step)
    {
        if (_sp >= StackMax) throw new CbmBasicException("OUT OF MEMORY");
        _stType[_sp] = type; _stVar[_sp] = var; _stLimit[_sp] = limit; _stStep[_sp] = step; _stTxt[_sp] = Ptr; _stLine[_sp] = _lineAddr;
        _sp++;
    }

    void Return()
    {
        while (_sp > 0 && _stType[_sp - 1] != 1) _sp--;
        if (_sp == 0) throw new CbmBasicException("RETURN WITHOUT GOSUB");
        _sp--;
        _lineAddr = _stLine[_sp];
        if (_lineAddr >= 0) PokeWord(CurLin, Word(_lineAddr + 2));
        Ptr = _stTxt[_sp];
        SkipStatement();
    }

    void If()
    {
        var v = Expr();
        bool t = v is string s ? s.Length > 0 : (double)v != 0;
        if (Accept(TkThen))
        {
            if (!t) { SkipLine(); return; }
            if (Cur() is >= (byte)'0' and <= (byte)'9') Goto(LineNumber());
            return;
        }
        if (Accept(TkGoto)) { if (t) Goto(LineNumber()); else SkipLine(); return; }
        throw new CbmBasicException("SYNTAX");
    }

    void On()
    {
        int k = ByteExpr();
        byte how = Next();
        if (how is not (TkGoto or TkGosub)) throw new CbmBasicException("SYNTAX");
        int i = 1;
        while (true)
        {
            int n = LineNumber();
            if (i == k)
            {
                if (how == TkGosub) { SkipStatement(); PushFrame(1, 0, 0, 0); }
                Goto(n);
                return;
            }
            i++;
            if (!Accept((byte)',')) return;
        }
    }

    void For()
    {
        var (addr, type) = VarRef(true);
        if (type != 0) throw new CbmBasicException("TYPE MISMATCH");
        Expect(TkEq);
        SetNum(addr, type, Num());
        Expect(TkTo);
        double limit = Num(), step = 1;
        if (Accept(TkStep)) step = Num();
        // a FOR with the same variable ends the older loop and the loops inside it
        for (int i = _sp - 1; i >= 0; i--)
            if (_stType[i] == 2 && _stVar[i] == addr) { _sp = i; break; }
        PushFrame(2, addr, limit, step);
    }

    void NextStatement()
    {
        while (true)
        {
            int addr = -1;
            if (!AtEnd() && Cur() != ',') addr = VarRef(false).Addr;
            int i = _sp - 1;
            while (i >= 0 && !(_stType[i] == 2 && (addr < 0 || _stVar[i] == addr))) i--;
            if (i < 0) throw new CbmBasicException("NEXT WITHOUT FOR");
            _sp = i + 1;
            int v = _stVar[i];
            double val = GetNum(v, 0) + _stStep[i];
            SetNum(v, 0, val);
            bool more = _stStep[i] >= 0 ? val <= _stLimit[i] : val >= _stLimit[i];
            if (more)
            {
                _lineAddr = _stLine[i];
                if (_lineAddr >= 0) PokeWord(CurLin, Word(_lineAddr + 2));
                Ptr = _stTxt[i];
                return;
            }
            _sp = i;
            if (!Accept((byte)',')) return;
        }
    }

    void Assign()
    {
        var (addr, type) = VarRef(true);
        Expect(TkEq);
        var v = Expr();
        Store(addr, type, v);
    }

    void Store(int addr, int type, object v)
    {
        if (type == 2) { if (v is not string s) throw new CbmBasicException("TYPE MISMATCH"); SetString(addr, s); }
        else { if (v is not double d) throw new CbmBasicException("TYPE MISMATCH"); SetNum(addr, type, d); }
    }

    void Dim()
    {
        do
        {
            var (n1, n2) = VarName(out int type);
            Expect((byte)'(');
            var dims = new List<int>();
            do dims.Add(WordExpr()); while (Accept((byte)','));
            Expect((byte)')');
            if (FindArray(n1, n2) >= 0) throw new CbmBasicException("REDIM'D ARRAY");
            CreateArray(n1, n2, type, dims.ToArray());
        }
        while (Accept((byte)','));
    }

    void Read()
    {
        do
        {
            var (addr, type) = VarRef(true);
            Store(addr, type, NextData(type == 2));
        }
        while (Accept((byte)','));
    }

    object NextData(bool str)
    {
        int p = Word(DatPtr);
        if (_dataLine >= 0 && Peek(p) == ',') p++;
        else
        {
            // the next DATA statement, from here on (or from the program's start)
            int line = _dataLine;
            if (line < 0) { line = Word(TxtTab); p = line + 4; }
            while (true)
            {
                if ((Peek(line) | Peek(line + 1)) == 0) throw new CbmBasicException("OUT OF DATA");
                if (ScanData(ref p)) break;
                line = Word(line);
                p = line + 4;
            }
            _dataLine = line;
        }
        // read the item up to a comma / colon / end
        while (Peek(p) == ' ') p++;
        var sb = new StringBuilder();
        if (Peek(p) == '"')
        {
            p++;
            while (Peek(p) is not 0 and not (byte)'"') sb.Append((char)Peek(p++));
            if (Peek(p) == '"') p++;
        }
        else while (Peek(p) is not 0 and not (byte)',' and not (byte)':') sb.Append((char)Peek(p++));
        PokeWord(DatPtr, p);
        if (str) return sb.ToString();
        string t = sb.ToString().Trim();
        if (t.Length == 0) return 0.0;
        if (!TryNumber(t, out double d)) throw new CbmBasicException("SYNTAX");
        return d;
    }

    // moves p to the first item of the next DATA statement in this line; false at the line's end
    bool ScanData(ref int p)
    {
        bool quote = false;
        while (Peek(p) != 0)
        {
            byte b = Peek(p);
            if (b == '"') quote = !quote;
            if (!quote && b == TkData) { p++; return true; }
            p++;
        }
        return false;
    }

    void PrintStatement()
    {
        bool newline = true;
        while (!AtEnd())
        {
            byte b = Cur();
            if (b == ';') { Ptr++; newline = false; continue; }
            if (b == ',')
            {
                Ptr++;
                int pos = Peek(Dflto) == 3 ? Peek(Pntr) : 0;
                int n = 10 - pos % 10;
                for (int i = 0; i < n; i++) Out(32);
                newline = false;
                continue;
            }
            if (b is TkTab or TkSpc)
            {
                Ptr++;
                int n = ByteExpr();
                Expect((byte)')');
                if (b == TkTab) { int pos = Peek(Dflto) == 3 ? Peek(Pntr) : 0; n -= pos; }
                for (int i = 0; i < n; i++) Out(b == TkTab ? (byte)32 : (byte)29);
                newline = false;
                continue;
            }
            var v = Expr();
            if (v is string s) foreach (char ch in s) Out((byte)ch);
            else { foreach (char ch in NumStr((double)v)) Out((byte)ch); Out(32); }
            newline = true;
        }
        if (newline) Out(13);
    }

    void Out(byte b) => Chrout(b);

    void Input(int file)
    {
        if (_lineAddr < 0 && file < 0) throw new CbmBasicException("ILLEGAL DIRECT");
        if (file < 0 && Cur() == '"')
        {
            var prompt = (string)Primary();
            foreach (char ch in prompt) Out((byte)ch);
            Expect((byte)';');
        }
        _inputFile = file;
        _inputAddr = Ptr;
        if (file >= 0)
        {
            if (Chkin(file) != 0) throw new CbmBasicException("FILE NOT OPEN");
            var sb = new StringBuilder();
            for (int i = 0; i < 88; i++) { byte ch = ChannelRead(); if (ch == 13) break; sb.Append((char)ch); if ((Peek(Status) & 0x40) != 0) break; }
            Clrchn();
            AssignInput(sb.ToString());
            return;
        }
        Print("? ");
        _bmode = 3;
    }

    void FinishInput()
    {
        // the typed line, without the prompt the screen line starts with
        string line = Encoding.Latin1.GetString(_lineBuf, 0, _lineLen);
        int q = line.IndexOf("? ", StringComparison.Ordinal);
        if (q >= 0) line = line[(q + 2)..];
        Ptr = _inputAddr;
        _bmode = 2;
        AssignInput(line);
    }

    void AssignInput(string line)
    {
        var items = SplitInput(line);
        int k = 0;
        do
        {
            var (addr, type) = VarRef(true);
            if (k >= items.Count) { Store(addr, type, type == 2 ? "" : 0.0); k++; continue; }
            if (type == 2) Store(addr, type, items[k]);
            else
            {
                if (!TryNumber(items[k].Trim(), out double d) && items[k].Trim().Length > 0) { Print("?REDO FROM START\n"); Ptr = _inputAddr; Print("? "); _bmode = 3; return; }
                Store(addr, type, d);
            }
            k++;
        }
        while (Accept((byte)','));
        if (k < items.Count) Print("?EXTRA IGNORED\n");
    }

    static List<string> SplitInput(string line)
    {
        var l = new List<string>();
        var sb = new StringBuilder();
        bool quote = false;
        foreach (char ch in line)
        {
            if (ch == '"') { quote = !quote; continue; }
            if (ch == ',' && !quote) { l.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(ch);
        }
        l.Add(sb.ToString());
        return l;
    }

    void Get(int file)
    {
        if (Accept((byte)'#')) { file = ByteExpr(); Expect((byte)','); }
        do
        {
            var (addr, type) = VarRef(true);
            byte ch;
            if (file >= 0) { if (Chkin(file) != 0) throw new CbmBasicException("FILE NOT OPEN"); ch = ChannelRead(); Clrchn(); }
            else ch = Dequeue();
            if (type == 2) SetString(addr, ch == 0 ? "" : ((char)ch).ToString());
            else SetNum(addr, type, ch is >= (byte)'0' and <= (byte)'9' ? ch - '0' : 0);
        }
        while (Accept((byte)','));
    }

    void Sys()
    {
        int a = WordExpr();
        var c = _host.Cpu;
        c.A = Peek(SysA); c.X = Peek(SysA + 1); c.Y = Peek(SysA + 2);
        c.P = (byte)((Peek(SysA + 3) & ~Mos6502.FlagB) | Mos6502.FlagU);
        int ret = StubOf(Trap.SysReturn) - 1;
        _host.Write((ushort)(0x100 | c.S), (byte)(ret >> 8)); c.S--;
        _host.Write((ushort)(0x100 | c.S), (byte)ret); c.S--;
        _bmode = 4;
        Jump((ushort)a);
    }

    void SysReturned()
    {
        var c = _host.Cpu;
        Poke(SysA, c.A); Poke(SysA + 1, c.X); Poke(SysA + 2, c.Y); Poke(SysA + 3, c.P);
        if (_bmode != 4) { Ready(); return; }
        _bmode = 2;
        Jump(StubOf(Trap.BasicStep));
    }

    void Wait3()
    {
        int start = Ptr - 1;
        int a = WordExpr();
        Expect((byte)',');
        int and = ByteExpr(), xor = 0;
        if (Accept((byte)',')) xor = ByteExpr();
        if (((Peek(a) ^ xor) & and) == 0) Ptr = start; // not yet: the same statement again
    }

    void Run()
    {
        if (!AtEnd() && Cur() is >= (byte)'0' and <= (byte)'9')
        {
            int n = LineNumber();
            Clr();
            Goto(n);
            return;
        }
        if (!AtEnd()) { LoadStatement(false); if (_bmode == 0) RunFromStart(); return; }
        RunFromStart();
    }

    void RunFromStart()
    {
        Clr();
        int a = Word(TxtTab);
        if ((Peek(a) | Peek(a + 1)) == 0) { _bmode = 0; return; }
        SetLine(a);
        _bmode = 2;
    }

    void Cont()
    {
        if (_contTxt < 0) throw new CbmBasicException("CAN'T CONTINUE");
        _lineAddr = _contLine;
        if (_lineAddr >= 0) PokeWord(CurLin, Word(_lineAddr + 2));
        Ptr = _contTxt;
        _bmode = 2;
    }

    void List()
    {
        int from = 0, to = 63999;
        if (!AtEnd())
        {
            if (Cur() is >= (byte)'0' and <= (byte)'9') { from = LineNumber(); to = from; }
            if (Accept(TkMinus)) to = AtEnd() ? 63999 : LineNumber();
        }
        _listAddr = FindLine(from, out _);
        _listTo = to;
        _bmode = 5;
    }

    bool ListOne()
    {
        int a = _listAddr;
        if ((Peek(a) | Peek(a + 1)) == 0) return false;
        int num = Word(a + 2);
        if (num > _listTo) return false;
        var sb = new StringBuilder();
        sb.Append(num.ToString(CultureInfo.InvariantCulture)).Append(' ');
        bool quote = false;
        for (int p = a + 4; Peek(p) != 0; p++)
        {
            byte b = Peek(p);
            if (b == '"') quote = !quote;
            if (b >= 0x80 && !quote) sb.Append(b == TkPi ? "ÿ" : b - 0x80 < Tokens.Length ? Tokens[b - 0x80] : "?");
            else sb.Append((char)b);
        }
        foreach (char ch in sb.ToString()) Out((byte)ch);
        Out(13);
        Poke(Qtsw, 0);
        _listAddr = Word(a);
        return true;
    }

    void LoadStatement(bool verify)
    {
        string name = "";
        int dev = 1, sa = 0;
        if (!AtEnd()) { name = StrExpr(); if (Accept((byte)',')) { dev = ByteExpr(); if (Accept((byte)',')) sa = ByteExpr(); } }
        if (dev >= 8 && name.Length == 0) throw new CbmBasicException("MISSING FILE NAME");
        if (_lineAddr < 0) Print(dev == 1 ? "\nPRESS PLAY ON TAPE\nOK\n" : "\n");
        if (_lineAddr < 0) Print("SEARCHING" + (name.Length > 0 ? " FOR " + name : "") + "\n");
        CbmProgram? p = name == "$" && dev >= 8 ? (_host.Directory(dev) is { } d ? CbmProgram.FromPrg("$", d) : null) : _host.LoadFile(dev, name, out _);
        if (p == null) throw new CbmBasicException(dev >= 8 && _host.Directory(dev) == null ? "DEVICE NOT PRESENT" : "FILE NOT FOUND");
        if (_lineAddr < 0) Print((verify ? "VERIFYING" : "LOADING") + "\n");
        int at = sa == 0 ? Word(TxtTab) : p.LoadAddress;
        bool same = true;
        for (int i = 0; i < p.Data.Length && at + i < 0x10000; i++)
        {
            if (verify) same &= _host.RamPeek((ushort)(at + i)) == p.Data[i];
            else _host.RamPoke((ushort)(at + i), p.Data[i]);
        }
        if (verify) { if (!same) throw new CbmBasicException("VERIFY"); if (_lineAddr < 0) Print("OK\n"); return; }
        int end = Math.Min(0xFFFF, at + p.Data.Length);
        PokeWord(LoadEnd, end);
        bool program = at == Word(TxtTab);
        if (_lineAddr >= 0)
        {
            // LOAD in a program: the program starts again from its first line, the variables kept (chaining)
            if (program) Relink();
            int a = Word(TxtTab);
            SetLine(a);
            return;
        }
        if (program || sa == 0) { PokeWord(VarTab, end); Relink(); }
        Clr();
        _bmode = 0;
    }

    void SaveStatement()
    {
        string name = "";
        int dev = 1;
        if (!AtEnd()) { name = StrExpr(); if (Accept((byte)',')) { dev = ByteExpr(); if (Accept((byte)',')) ByteExpr(); } }
        if (dev >= 8 && name.Length == 0) throw new CbmBasicException("MISSING FILE NAME");
        int start = Word(TxtTab), end = Word(VarTab);
        var data = new byte[end - start];
        for (int i = 0; i < data.Length; i++) data[i] = _host.RamPeek((ushort)(start + i));
        if (_lineAddr < 0) Print("\nSAVING " + name + "\n");
        int e = _host.SaveFile(dev, name, (ushort)start, data);
        if (e == 5) throw new CbmBasicException("DEVICE NOT PRESENT");
        if (e != 0) throw new CbmBasicException("FILE NOT FOUND");
    }

    void OpenStatement()
    {
        int la = ByteExpr(), fa = 1, sa = 0;
        string name = "";
        if (Accept((byte)',')) { fa = ByteExpr(); if (Accept((byte)',')) { sa = ByteExpr(); if (Accept((byte)',')) name = StrExpr(); } }
        Poke(La, la); Poke(Fa, fa); Poke(Sa, sa);
        // the name goes into the tape buffer for the KERNAL's OPEN
        var nb = Petscii.FromText(name);
        for (int i = 0; i < nb.Length && i < 64; i++) Poke(0x033C + i, nb[i]);
        Poke(FnLen, Math.Min(nb.Length, 64)); PokeWord(FnAdr, 0x033C);
        int e = OpenFile();
        if (e == 2) throw new CbmBasicException("FILE OPEN");
        if (e == 1) throw new CbmBasicException("TOO MANY FILES");
        if (e == 5) throw new CbmBasicException("DEVICE NOT PRESENT");
    }

    void Def()
    {
        Expect(TkFn);
        var (n1, n2) = VarName(out _);
        // DEF FN: a variable entry with the FN flag holding the text pointer of the expression and the parameter's address
        Expect((byte)'(');
        var (param, ptype) = VarRef(true);
        if (ptype != 0) throw new CbmBasicException("TYPE MISMATCH");
        Expect((byte)')');
        Expect(TkEq);
        int addr = FindVar((byte)(n1 | 0x80), (byte)(n2 & 0x7F), true);
        PokeWord(addr, Ptr);
        PokeWord(addr + 2, param);
        SkipStatement();
    }

    // ------------------------------------------------------------------ expressions

    double Num() => Expr() is double d ? d : throw new CbmBasicException("TYPE MISMATCH");
    string StrExpr() => Expr() is string s ? s : throw new CbmBasicException("TYPE MISMATCH");

    int ByteExpr()
    {
        double d = Num();
        if (d < 0 || d >= 256) throw new CbmBasicException("ILLEGAL QUANTITY");
        return (int)d;
    }

    int WordExpr()
    {
        double d = Num();
        if (d < -32768 || d >= 65536) throw new CbmBasicException("ILLEGAL QUANTITY");
        return (int)d & 0xFFFF;
    }

    object Expr() => OrExpr();

    object OrExpr()
    {
        var a = AndExpr();
        while (Accept(TkOr)) a = (double)(ToInt(a) | ToInt(AndExpr()));
        return a;
    }

    object AndExpr()
    {
        var a = NotExpr();
        while (Accept(TkAnd)) a = (double)(ToInt(a) & ToInt(NotExpr()));
        return a;
    }

    object NotExpr() => Accept(TkNot) ? (double)~ToInt(NotExpr()) : Relation();

    static int ToInt(object v)
    {
        if (v is not double d) throw new CbmBasicException("TYPE MISMATCH");
        if (d < -32768 || d > 32767) throw new CbmBasicException("ILLEGAL QUANTITY");
        return (int)Math.Floor(d);
    }

    object Relation()
    {
        var a = Sum();
        while (true)
        {
            int rel = 0;
            while (true)
            {
                byte b = Cur();
                if (b == TkGt) rel |= 1; else if (b == TkEq) rel |= 2; else if (b == TkLt) rel |= 4; else break;
                Ptr++;
            }
            if (rel == 0) return a;
            var b2 = Sum();
            int cmp;
            if (a is string s1 && b2 is string s2) cmp = string.CompareOrdinal(s1, s2);
            else if (a is double d1 && b2 is double d2) cmp = d1.CompareTo(d2);
            else throw new CbmBasicException("TYPE MISMATCH");
            bool r = (cmp > 0 && (rel & 1) != 0) || (cmp == 0 && (rel & 2) != 0) || (cmp < 0 && (rel & 4) != 0);
            a = r ? -1.0 : 0.0;
        }
    }

    object Sum()
    {
        var a = Product();
        while (true)
        {
            if (Accept(TkPlus))
            {
                var b = Product();
                if (a is string s1 && b is string s2) { if (s1.Length + s2.Length > 255) throw new CbmBasicException("STRING TOO LONG"); a = s1 + s2; }
                else if (a is double d1 && b is double d2) a = Check(d1 + d2);
                else throw new CbmBasicException("TYPE MISMATCH");
            }
            else if (Accept(TkMinus)) a = Check(AsNum(a) - AsNum(Product()));
            else return a;
        }
    }

    static double AsNum(object v) => v is double d ? d : throw new CbmBasicException("TYPE MISMATCH");

    static double Check(double d) => double.IsFinite(d) && Math.Abs(d) < 1.7e38 ? d : throw new CbmBasicException("OVERFLOW");

    object Product()
    {
        var a = Unary();
        while (true)
        {
            if (Accept(TkMul)) a = Check(AsNum(a) * AsNum(Unary()));
            else if (Accept(TkDiv)) { double b = AsNum(Unary()); if (b == 0) throw new CbmBasicException("DIVISION BY ZERO"); a = Check(AsNum(a) / b); }
            else return a;
        }
    }

    object Unary()
    {
        if (Accept(TkMinus)) return -AsNum(Unary());
        if (Accept(TkPlus)) return Unary();
        return Power();
    }

    object Power()
    {
        var a = Primary();
        while (Accept(TkPow)) a = Check(Math.Pow(AsNum(a), AsNum(UnaryPow())));
        return a;
    }

    object UnaryPow() => Accept(TkMinus) ? -AsNum(Primary()) : Primary();

    object Primary()
    {
        byte b = Cur();
        if (b == '(') { Ptr++; var v = Expr(); Expect((byte)')'); return v; }
        if (b == '"')
        {
            int p = Ptr + 1;
            var sb = new StringBuilder();
            while (Peek(p) is not 0 and not (byte)'"') sb.Append((char)Peek(p++));
            if (Peek(p) == '"') p++;
            Ptr = p;
            return sb.ToString();
        }
        if (b is >= (byte)'0' and <= (byte)'9' or (byte)'.') return ParseNumber();
        if (b == '$' || b == '%') throw new CbmBasicException("SYNTAX");
        if (b == TkPi) { Ptr++; return Math.PI; }
        if (b == TkFn) { Ptr++; return CallFn(); }
        if (b >= TkSgn && b <= 0xCA) { Ptr++; return Function(b); }
        if (b is >= (byte)'A' and <= (byte)'Z')
        {
            // the reserved variables TI, TI$, ST
            int p = Ptr;
            if (Peek(p) == 'T' && Peek(p + 1) == 'I' && !IsNameChar(Peek(p + 2)) || Peek(p) == 'T' && Peek(p + 1) == 'I' && Peek(p + 2) == '$')
            {
                if (Peek(p + 2) == '$') { Ptr = p + 3; int t = Peek(Jiffy) << 16 | Peek(Jiffy + 1) << 8 | Peek(Jiffy + 2); int s = t / 60; return $"{s / 3600 % 24:00}{s / 60 % 60:00}{s % 60:00}"; }
                Ptr = p + 2;
                return (double)(Peek(Jiffy) << 16 | Peek(Jiffy + 1) << 8 | Peek(Jiffy + 2));
            }
            if (Peek(p) == 'S' && Peek(p + 1) == 'T' && !IsNameChar(Peek(p + 2))) { Ptr = p + 2; return (double)Peek(Status); }
            var (addr, type) = VarRef(false);
            return type == 2 ? GetString(addr) : GetNum(addr, type);
        }
        throw new CbmBasicException("SYNTAX");
    }

    static bool IsNameChar(byte b) => b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9' or (byte)'$' or (byte)'%';

    object CallFn()
    {
        var (n1, n2) = VarName(out _);
        int addr = FindVar((byte)(n1 | 0x80), (byte)(n2 & 0x7F), false);
        if (addr < 0) throw new CbmBasicException("UNDEF'D FUNCTION");
        Expect((byte)'(');
        double arg = Num();
        Expect((byte)')');
        int body = Word(addr), param = Word(addr + 2);
        double saved = GetNum(param, 0);
        SetNum(param, 0, arg);
        int keep = Ptr;
        Ptr = body;
        double r = Num();
        Ptr = keep;
        SetNum(param, 0, saved);
        return r;
    }

    object Function(byte f)
    {
        if (f >= 0xC8) // LEFT$ RIGHT$ MID$
        {
            Expect((byte)'(');
            string s = StrExpr();
            Expect((byte)',');
            int n = ByteExpr();
            int m = 255;
            if (f == 0xCA && Accept((byte)',')) m = ByteExpr();
            Expect((byte)')');
            return f switch
            {
                0xC8 => s[..Math.Min(n, s.Length)],
                0xC9 => s[Math.Max(0, s.Length - n)..],
                _ => n == 0 ? throw new CbmBasicException("ILLEGAL QUANTITY") : n > s.Length ? "" : s.Substring(n - 1, Math.Min(m, s.Length - n + 1)),
            };
        }
        Expect((byte)'(');
        var arg = Expr();
        Expect((byte)')');
        switch (f)
        {
            case 0xC3: return (double)AsStr(arg).Length;
            case 0xC4: { string s = NumStr(AsNum(arg)); return s; }
            case 0xC5: { TryNumber(AsStr(arg).Trim(), out double d, prefix: true); return d; }
            case 0xC6: { string s = AsStr(arg); if (s.Length == 0) throw new CbmBasicException("ILLEGAL QUANTITY"); return (double)s[0]; }
            case 0xC7: { double d = AsNum(arg); if (d < 0 || d > 255) throw new CbmBasicException("ILLEGAL QUANTITY"); return ((char)(int)d).ToString(); }
        }
        double x = AsNum(arg);
        return f switch
        {
            0xB4 => (double)Math.Sign(x),
            0xB5 => Math.Floor(x),
            0xB6 => Math.Abs(x),
            0xB7 => x,
            0xB8 => Fre(),
            0xB9 => (double)(Peek(Pntr) % Columns),
            0xBA => x < 0 ? throw new CbmBasicException("ILLEGAL QUANTITY") : Math.Sqrt(x),
            0xBB => Rnd(x),
            0xBC => x <= 0 ? throw new CbmBasicException("ILLEGAL QUANTITY") : Math.Log(x),
            0xBD => Check(Math.Exp(x)),
            0xBE => Math.Cos(x),
            0xBF => Math.Sin(x),
            0xC0 => Check(Math.Tan(x)),
            0xC1 => Math.Atan(x),
            0xC2 => x < 0 || x > 65535 ? throw new CbmBasicException("ILLEGAL QUANTITY") : _host.Read((ushort)x),
            _ => throw new CbmBasicException("SYNTAX"),
        };
    }

    double Fre()
    {
        Collect();
        int f = Word(FreTop) - Word(StrEnd);
        return f > 32767 ? f - 65536 : f;
    }

    static string AsStr(object v) => v as string ?? throw new CbmBasicException("TYPE MISMATCH");

    // RND: a 32-bit generator whose seed lives at 8Bh (as BASIC keeps its seed there); a negative argument seeds it, 0 takes the
    // clock as the seed's source, a positive one gives the next number
    double Rnd(double x)
    {
        uint seed = (uint)(Peek(RndSeed) | Peek(RndSeed + 1) << 8 | Peek(RndSeed + 2) << 16 | Peek(RndSeed + 3) << 24);
        if (x < 0) seed = (uint)BitConverter.DoubleToInt64Bits(x) ^ 0x9E3779B9;
        else if (x == 0) seed ^= (uint)(Peek(Jiffy + 2) | Peek(Jiffy + 1) << 8) * 2654435761u;
        seed = seed * 1664525u + 1013904223u;
        Poke(RndSeed, (int)(seed & 0xFF)); Poke(RndSeed + 1, (int)(seed >> 8 & 0xFF)); Poke(RndSeed + 2, (int)(seed >> 16 & 0xFF)); Poke(RndSeed + 3, (int)(seed >> 24));
        return (seed >> 8) / 16777216.0;
    }

    double ParseNumber()
    {
        int p = Ptr;
        var sb = new StringBuilder();
        bool exp = false;
        while (true)
        {
            byte b = Peek(p);
            if (b == ' ') { p++; continue; }
            if (b is >= (byte)'0' and <= (byte)'9' or (byte)'.') { sb.Append((char)b); p++; continue; }
            if (b == 'E' && !exp) { exp = true; sb.Append('E'); p++; byte s = Peek(p); if (s is TkMinus or TkPlus or (byte)'-' or (byte)'+') { sb.Append(s is TkMinus or (byte)'-' ? '-' : '+'); p++; } continue; }
            break;
        }
        Ptr = p;
        if (!TryNumber(sb.ToString(), out double d)) throw new CbmBasicException("SYNTAX");
        return Check(d);
    }

    static bool TryNumber(string s, out double d, bool prefix = false)
    {
        if (prefix)
        {
            int n = 0;
            while (n < s.Length && (char.IsDigit(s[n]) || s[n] is '.' or '-' or '+' or 'E')) n++;
            s = s[..n];
        }
        if (s.Length == 0 || s == ".") { d = 0; return s.Length > 0 || prefix; }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
    }

    /// <summary>A number as BASIC prints it: a space or minus sign, up to 9 significant digits, scientific notation outside
    /// 0.01 .. 999999999.</summary>
    public static string NumStr(double v)
    {
        string sign = v < 0 ? "-" : " ";
        v = Math.Abs(v);
        if (v == 0) return " 0";
        string r = v.ToString("G9", CultureInfo.InvariantCulture);
        if (double.Parse(r, CultureInfo.InvariantCulture) is var rv && rv >= 0.01 && rv < 1e9)
        {
            r = rv.ToString("0.#########", CultureInfo.InvariantCulture);
            if (r.StartsWith("0.", StringComparison.Ordinal)) r = r[1..];
            return sign + r;
        }
        int e = (int)Math.Floor(Math.Log10(v));
        double m = v / Math.Pow(10, e);
        if (Math.Round(m, 8) >= 10) { m /= 10; e++; }
        string ms = Math.Round(m, 8).ToString("0.########", CultureInfo.InvariantCulture);
        return sign + ms + "E" + (e < 0 ? "-" : "+") + Math.Abs(e).ToString("00", CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ variables in RAM

    (byte, byte) VarName(out int type)
    {
        byte a = Cur();
        if (a is < (byte)'A' or > (byte)'Z') throw new CbmBasicException("SYNTAX");
        int p = Ptr + 1;
        byte b = 0;
        if (Peek(p) is >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9') { b = Peek(p); p++; }
        while (Peek(p) is >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9') p++; // longer names: only two letters count
        type = 0;
        if (Peek(p) == '$') { type = 2; p++; }
        else if (Peek(p) == '%') { type = 1; p++; }
        Ptr = p;
        return type switch { 1 => ((byte)(a | 0x80), (byte)(b | 0x80)), 2 => (a, (byte)(b | 0x80)), _ => (a, b) };
    }

    /// <summary>A variable or array element: the address of its value (5 bytes) and its type (0 float, 1 integer, 2 string).</summary>
    (int Addr, int Type) VarRef(bool create)
    {
        _ = create; // a variable that is read before it is set is created, as in BASIC V2
        var (n1, n2) = VarName(out int type);
        if (Accept((byte)'('))
        {
            var idx = new List<int>();
            do
            {
                double d = Num();
                if (d < 0 || d > 32767) throw new CbmBasicException("ILLEGAL QUANTITY");
                idx.Add((int)d);
            }
            while (Accept((byte)','));
            Expect((byte)')');
            int arr = FindArray(n1, n2);
            if (arr < 0) arr = CreateArray(n1, n2, type, [.. Enumerable.Repeat(10, idx.Count)]);
            return (Element(arr, type, idx), type);
        }
        int a = FindVar(n1, n2, true);
        return (a, type);
    }

    int FindVar(byte n1, byte n2, bool create)
    {
        int a = Word(VarTab), end = Word(AryTab);
        for (; a < end; a += 7)
            if (Peek(a) == n1 && Peek(a + 1) == n2) return a + 2;
        if (!create) return -1;
        // a new variable: the arrays move up 7 bytes
        int strEnd = Word(StrEnd);
        if (strEnd + 7 >= Word(FreTop)) { Collect(); if (strEnd + 7 >= Word(FreTop)) throw new CbmBasicException("OUT OF MEMORY"); }
        for (int p = strEnd - 1; p >= end; p--) Poke(p + 7, Peek(p));
        Poke(end, n1); Poke(end + 1, n2);
        for (int i = 2; i < 7; i++) Poke(end + i, 0);
        PokeWord(AryTab, end + 7);
        PokeWord(StrEnd, strEnd + 7);
        return end + 2;
    }

    int FindArray(byte n1, byte n2)
    {
        int a = Word(AryTab), end = Word(StrEnd);
        while (a < end)
        {
            if (Peek(a) == n1 && Peek(a + 1) == n2) return a;
            int size = Word(a + 2);
            if (size == 0) break;
            a += size;
        }
        return -1;
    }

    int CreateArray(byte n1, byte n2, int type, int[] dims)
    {
        int elem = type == 1 ? 2 : type == 2 ? 3 : 5;
        long count = 1;
        foreach (int d in dims) count *= d + 1;
        long size = 5 + 2L * dims.Length + count * elem;
        int a = Word(StrEnd);
        if (a + size >= Word(FreTop)) { Collect(); if (a + size >= Word(FreTop)) throw new CbmBasicException("OUT OF MEMORY"); }
        Poke(a, n1); Poke(a + 1, n2); PokeWord(a + 2, (int)size); Poke(a + 4, dims.Length);
        // dimensions are stored high byte first, the last one first
        for (int i = 0; i < dims.Length; i++)
        {
            int d = dims[dims.Length - 1 - i] + 1;
            Poke(a + 5 + i * 2, d >> 8); Poke(a + 6 + i * 2, d & 0xFF);
        }
        for (long i = 5 + 2L * dims.Length; i < size; i++) Poke((int)(a + i), 0);
        PokeWord(StrEnd, (int)(a + size));
        return a;
    }

    int Element(int arr, int type, List<int> idx)
    {
        int nd = Peek(arr + 4);
        if (nd != idx.Count) throw new CbmBasicException("BAD SUBSCRIPT");
        int elem = type == 1 ? 2 : type == 2 ? 3 : 5;
        long offset = 0;
        // the first index varies fastest
        for (int i = nd - 1; i >= 0; i--)
        {
            int size = Peek(arr + 5 + (nd - 1 - i) * 2) << 8 | Peek(arr + 6 + (nd - 1 - i) * 2);
            if (idx[i] >= size) throw new CbmBasicException("BAD SUBSCRIPT");
            offset = offset * size + idx[i];
        }
        return (int)(arr + 5 + nd * 2 + offset * elem);
    }

    double GetNum(int addr, int type)
    {
        if (type == 1) return (short)(Peek(addr) << 8 | Peek(addr + 1));
        return FromMbf(Peek(addr), Peek(addr + 1), Peek(addr + 2), Peek(addr + 3), Peek(addr + 4));
    }

    void SetNum(int addr, int type, double v)
    {
        if (type == 1)
        {
            if (v < -32768 || v > 32767) throw new CbmBasicException("ILLEGAL QUANTITY");
            int i = (int)Math.Floor(v);
            Poke(addr, i >> 8); Poke(addr + 1, i);
            return;
        }
        Span<byte> m = stackalloc byte[5];
        ToMbf(Check(v), m);
        for (int i = 0; i < 5; i++) Poke(addr + i, m[i]);
    }

    /// <summary>The 5-byte floating point format: exponent (bias 129, 0 = zero), 32-bit mantissa with the sign in its top bit.</summary>
    public static void ToMbf(double v, Span<byte> o)
    {
        o.Clear();
        if (v == 0) return;
        bool neg = v < 0;
        v = Math.Abs(v);
        int e = (int)Math.Floor(Math.Log2(v)) + 1;
        double m = v / Math.Pow(2, e);
        while (m >= 1) { m /= 2; e++; }
        while (m < 0.5) { m *= 2; e--; }
        ulong mant = (ulong)Math.Round(m * 4294967296.0);
        if (mant >= 0x100000000UL) { mant >>= 1; e++; }
        if (e + 128 <= 0) return;
        if (e + 128 > 255) throw new CbmBasicException("OVERFLOW");
        o[0] = (byte)(e + 128);
        o[1] = (byte)(((mant >> 24) & 0x7F) | (neg ? 0x80u : 0));
        o[2] = (byte)(mant >> 16); o[3] = (byte)(mant >> 8); o[4] = (byte)mant;
    }

    public static double FromMbf(byte e, byte m1, byte m2, byte m3, byte m4)
    {
        if (e == 0) return 0;
        ulong mant = (ulong)((m1 | 0x80) << 24 | m2 << 16 | m3 << 8 | m4) & 0xFFFFFFFF;
        double v = mant / 4294967296.0 * Math.Pow(2, e - 128);
        return (m1 & 0x80) != 0 ? -v : v;
    }

    string GetString(int addr)
    {
        int len = Peek(addr), p = Word(addr + 1);
        var sb = new StringBuilder(len);
        for (int i = 0; i < len; i++) sb.Append((char)Peek(p + i));
        return sb.ToString();
    }

    void SetString(int addr, string s)
    {
        if (s.Length > 255) throw new CbmBasicException("STRING TOO LONG");
        int top = Word(FreTop) - s.Length;
        if (top < Word(StrEnd))
        {
            Poke(addr, 0); // the old value is garbage now
            Collect();
            top = Word(FreTop) - s.Length;
            if (top < Word(StrEnd)) throw new CbmBasicException("OUT OF MEMORY");
        }
        for (int i = 0; i < s.Length; i++) Poke(top + i, s[i]);
        PokeWord(FreTop, top);
        Poke(addr, s.Length);
        PokeWord(addr + 1, top);
    }

    /// <summary>Garbage collection: moves every live string to the top of memory, leaving no gaps.</summary>
    void Collect()
    {
        var live = new List<(int Desc, byte[] Data)>();
        int memTop = Word(MemSiz);
        void Take(int desc)
        {
            int len = Peek(desc), p = Word(desc + 1);
            if (len == 0 || p < Word(StrEnd) || p >= memTop) return;
            var d = new byte[len];
            for (int i = 0; i < len; i++) d[i] = Peek(p + i);
            live.Add((desc, d));
        }
        for (int a = Word(VarTab); a < Word(AryTab); a += 7)
            if ((Peek(a) & 0x80) == 0 && (Peek(a + 1) & 0x80) != 0) Take(a + 2);
        for (int a = Word(AryTab); a < Word(StrEnd);)
        {
            int size = Word(a + 2);
            if (size == 0) break;
            if ((Peek(a) & 0x80) == 0 && (Peek(a + 1) & 0x80) != 0)
                for (int e = a + 5 + Peek(a + 4) * 2; e + 3 <= a + size; e += 3) Take(e);
            a += size;
        }
        int top = memTop;
        foreach (var (desc, data) in live)
        {
            top -= data.Length;
            for (int i = 0; i < data.Length; i++) Poke(top + i, data[i]);
            PokeWord(desc + 1, top);
        }
        PokeWord(FreTop, top);
    }
}

/// <summary>A BASIC error ("SYNTAX", "OUT OF DATA", ...): ends the program with "?message  ERROR".</summary>
public sealed class CbmBasicException(string message) : Exception(message);
