using NesCore;

namespace MsxCore;

/// <summary>
/// BeamRacer's own MSX-BASIC: an interpreter of the tokenized program text as the MSX BASIC reference and the MSX Technical
/// Handbook describe it (the token values, the number formats in the text, the line links, the statements and functions and
/// their errors), written for the built-in BIOS (docs/cleanroom/MSX.md). No MSX BASIC ROM was looked at.
/// <para>The program runs from a loop in the BIOS ROM: each time the CPU reaches it, one statement is executed in C# and its
/// time charged to the CPU, so the interrupt (the clock, the keyboard, PLAY, the event traps) runs between statements as on the
/// machine. Variables, arrays and strings live in RAM in the documented layout (VARTAB, ARYTAB, STREND, the string space below
/// MEMSIZ), so a save state holds them and programs that PEEK their variables find them; the FOR and GOSUB stacks, the music
/// queues and the trap flags are fields of the BIOS.</para>
/// </summary>
public sealed partial class MsxBios
{
    // the work area BASIC uses (MSX Technical Handbook, the BASIC work area)
    const int Usrtab = 0xF39A, Valtyp = 0xF663, Vartab = 0xF6C2, Arytab = 0xF6C4, Strend = 0xF6C6, Fretop = 0xF69B, Dac = 0xF7F6,
        Curlin = 0xF41C, Errlin = 0xF6B3, Procnm = 0xFD89;

    const int BasicOff = 0, BasicRun = 1, BasicEnd = 2, BasicInput = 3, BasicUsr = 4, BasicCall = 5;

    /// <summary>What the interpreter is doing (off, running, at Ok, waiting for INPUT, in a USR routine).</summary>
    int _basicState;
    /// <summary>The text pointer: the next byte of the program to read; the statement being executed starts at _stmt.</summary>
    int _txt, _stmt;
    /// <summary>The line being executed (65535: none).</summary>
    int _line = 0xFFFF;
    /// <summary>The slot the program text is read from in page 2 (a ROM cartridge), or -1 for a program in RAM.</summary>
    int _textSlot = -1;
    /// <summary>The DATA pointer (0: the program's first DATA).</summary>
    int _dataPtr;
    /// <summary>DEFINT / DEFSNG / DEFDBL / DEFSTR: the type of each initial letter (2, 4, 8, 3).</summary>
    byte[] _defType = new byte[26];
    // FOR loops: the variable's value address and type, the limit, the step, where the loop body starts, its line
    int[] _forVar = new int[32], _forText = new int[32], _forLine = new int[32];
    byte[] _forType = new byte[32];
    double[] _forLimit = new double[32], _forStep = new double[32];
    int _forDepth;
    // GOSUB: where to return, the line, and the event trap that made the call (-1: none)
    int[] _subText = new int[64], _subLine = new int[64], _subTrap = new int[64];
    int _subDepth;
    // ON ERROR GOTO, the error being handled, where it happened
    int _onError, _errCode, _errStmt, _errLine;
    bool _inError;
    // a USR call: the results of the calls the statement already made (it is executed again when the routine returns)
    double[] _usrResult = new double[8];
    byte[] _usrType = new byte[8];
    int _usrDone, _usrIndex;
    // INPUT: the line typed so far
    byte[] _inputBuf = new byte[256];
    int _inputLen;
    /// <summary>RND's generator.</summary>
    ulong _rnd = 0x2545F4914F6CDD1DUL;
    double _rndLast;
    // the graphics cursor (the last point drawn), the DRAW scale and angle
    int _gx, _gy, _drawScale, _drawAngle;
    // OPEN: the device of each file number (0 closed, 1 GRP:)
    byte[] _fileDev = new byte[16];
    /// <summary>The line numbers' addresses (cleared when a program is loaded).</summary>
    [NonState] readonly Dictionary<int, int> _lineCache = [];
    [NonState] int _basLoop, _usrRet;

    /// <summary>A BASIC error (its number), thrown out of a statement and caught by the slice.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1064", Justification = "never leaves the interpreter: thrown and caught inside BasicSlice")]
    sealed class BasicError(int code) : Exception("MSX-BASIC error " + code) { public readonly int Code = code; }
    /// <summary>The statement cannot finish yet (a key, a USR routine, a full music queue): it is executed again.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1064", Justification = "never leaves the interpreter: thrown and caught inside BasicSlice")]
    sealed class BasicWait : Exception { }

    static BasicError Err(int code) => new(code);
    static BasicError Syntax => new(2);
    static BasicError Illegal => new(5);

    /// <summary>The loop the program runs from: trap, then JR back to it.</summary>
    void BuildBasicLoop()
    {
        _basLoop = Stub(BasicSlice, MainTraps, MainRom);
        MainRom[_basLoop] = 0x18; MainRom[_stub++] = 0xFE; // JR to itself
        _usrRet = Stub(UsrReturn, MainTraps, MainRom);
        _callStmtRet = Stub(CallReturn, MainTraps, MainRom);
        _mcRet = Stub(McReturn, MainTraps, MainRom);
    }

    /// <summary>A BASIC cartridge (its TEXT entry at 8000h-BFFFh in <paramref name="slot"/>): run it.</summary>
    void StartRomBasic(int slot, int text)
    {
        Initxt();
        _textSlot = slot;
        _m.SelectSlot(2, slot);
        // TEXT points at the 0 byte that comes before the first line's link
        if (Peek(text) == 0) text++;
        PokeW(Txttab, text);
        // the variables start where page 3's RAM does (the program is in ROM in page 2)
        BasicNew(0xC000);
        RunFrom(text);
    }

    /// <summary>Clears the variables, the stacks and the traps, as NEW / RUN / CLEAR do; <paramref name="vars"/>: where they go.</summary>
    void BasicNew(int vars)
    {
        PokeW(Vartab, vars); PokeW(Arytab, vars); PokeW(Strend, vars);
        if (PeekW(Memsiz) < 0xC100 || PeekW(Memsiz) > 0xF380) PokeW(Memsiz, PeekW(Himem));
        int mem = PeekW(Memsiz);
        PokeW(Stktop, mem - 200);
        PokeW(Fretop, mem);
        Array.Fill(_defType, (byte)8);
        _forDepth = _subDepth = 0;
        _onError = 0; _inError = false; _errCode = 0;
        _dataPtr = 0;
        _usrDone = 0;
        ClearTraps();
        Array.Clear(_fileDev);
        _lineCache.Clear();
    }

    /// <summary>Starts the program at text address <paramref name="text"/> (the first line's link).</summary>
    void RunFrom(int text)
    {
        _txt = text;
        _line = 0xFFFF;
        _basicState = BasicRun;
        BeginLine();
        Cpu.SP = (ushort)(PeekW(Stktop) & 0xFFFE);
        Cpu.PC = (ushort)_basLoop;
        Cpu.Iff1 = Cpu.Iff2 = true;
    }

    /// <summary>At a line's link: the next line, or the end of the program.</summary>
    void BeginLine()
    {
        if (PeekW(_txt) == 0) { EndProgram(false); return; }
        _line = PeekW(_txt + 2);
        PokeW(Curlin, _line);
        _txt += 4;
    }

    void EndProgram(bool stop)
    {
        if (stop) Print($"\r\nBreak in {_line}\r\n");
        _basicState = BasicEnd;
        if (TextMode) Print("Ok\r\n");
        _line = 0xFFFF;
        Cpu.PC = (ushort)_idle;
    }

    // ------------------------------------------------------------------ the slice

    void BasicSlice()
    {
        if (_basicState != BasicRun && _basicState != BasicInput) { Cpu.PC = (ushort)_idle; return; }
        if (_textSlot >= 0 && _m.SlotOfPage(2) != _textSlot) _m.SelectSlot(2, _textSlot);
        Cpu.SP = (ushort)(PeekW(Stktop) & 0xFFFE);
        try
        {
            if (_basicState == BasicInput) { InputStep(); return; }
            if (CheckTraps()) return;
            Cost(500);
            _usrIndex = 0;
            Statement();
            _usrDone = 0;
        }
        catch (BasicWait)
        {
            _txt = _stmt;
        }
        catch (BasicError e)
        {
            _usrDone = 0;
            RaiseError(e.Code);
        }
    }

    void RaiseError(int code)
    {
        _errCode = code;
        _errLine = _line;
        PokeW(Errlin, _line);
        _errStmt = _stmt;
        if (_onError != 0 && !_inError)
        {
            _inError = true;
            try
            {
                GotoLine(_onError);
                return;
            }
            catch (BasicError e)
            {
                // the handler's line is not there: the original stops on that error instead
                _errCode = code = e.Code;
            }
        }
        if (TextMode == false) Totext();
        Print("\r\n" + ErrorText(code) + (_line != 0xFFFF ? $" in {_line}" : "") + "\r\n");
        EndProgram(false);
    }

    /// <summary>The error a BASIC program stopped on ("Syntax error in 720"); null while it runs or when none stopped it.</summary>
    public string? BasicStopped => _basicState == BasicEnd && _errCode != 0 ? ErrorText(_errCode) + (_errLine != 0xFFFF ? $" in {_errLine}" : "") : null;

    static string ErrorText(int code) => code switch
    {
        1 => "NEXT without FOR", 2 => "Syntax error", 3 => "RETURN without GOSUB", 4 => "Out of DATA", 5 => "Illegal function call",
        6 => "Overflow", 7 => "Out of memory", 8 => "Undefined line number", 9 => "Subscript out of range", 10 => "Redimensioned array",
        11 => "Division by zero", 12 => "Illegal direct", 13 => "Type mismatch", 14 => "Out of string space", 15 => "String too long",
        16 => "String formula too complex", 17 => "Can't CONTINUE", 18 => "Undefined user function", 19 => "Device I/O error",
        20 => "Verify error", 21 => "No RESUME", 22 => "RESUME without error", 23 => "Unprintable error", 24 => "Missing operand",
        25 => "Line buffer overflow", 50 => "FIELD overflow", 51 => "Internal error", 52 => "Bad file number", 53 => "File not found",
        54 => "File already open", 55 => "Input past end", 56 => "Bad file name", 57 => "Direct statement in file",
        58 => "Sequential I/O only", 59 => "File not OPEN", 61 => "Bad file mode", _ => "Unprintable error",
    };

    // ------------------------------------------------------------------ reading the text

    byte Tx(int a) => Peek(a);

    /// <summary>The next byte, spaces skipped (not consumed).</summary>
    byte Cur()
    {
        while (Tx(_txt) == 0x20) _txt++;
        return Tx(_txt);
    }

    byte Next() { byte b = Cur(); _txt++; return b; }

    bool Accept(byte b) { if (Cur() != b) return false; _txt++; return true; }

    void Expect(byte b) { if (!Accept(b)) throw Syntax; }

    /// <summary>The end of the statement (":", the end of the line, or ELSE / ' after it).</summary>
    bool AtEnd() { byte b = Cur(); return b == 0 || b == ':' || b == TkElse; }

    const byte TkEnd = 0x81, TkFor = 0x82, TkNext = 0x83, TkData = 0x84, TkInput = 0x85, TkDim = 0x86, TkRead = 0x87, TkLet = 0x88,
        TkGoto = 0x89, TkRun = 0x8A, TkIf = 0x8B, TkRestore = 0x8C, TkGosub = 0x8D, TkReturn = 0x8E, TkRem = 0x8F, TkStop = 0x90,
        TkPrint = 0x91, TkClear = 0x92, TkList = 0x93, TkNew = 0x94, TkOn = 0x95, TkWait = 0x96, TkDef = 0x97, TkPoke = 0x98,
        TkCont = 0x99, TkOut = 0x9C, TkLprint = 0x9D, TkCls = 0x9F, TkWidth = 0xA0, TkElse = 0xA1, TkTron = 0xA2, TkTroff = 0xA3,
        TkSwap = 0xA4, TkErase = 0xA5, TkError = 0xA6, TkResume = 0xA7, TkDefstr = 0xAB, TkDefint = 0xAC, TkDefsng = 0xAD,
        TkDefdbl = 0xAE, TkLine = 0xAF, TkOpen = 0xB0, TkPut = 0xB3, TkClose = 0xB4, TkCircle = 0xBC, TkColor = 0xBD,
        TkDraw = 0xBE, TkPaint = 0xBF, TkBeep = 0xC0, TkPlay = 0xC1, TkPset = 0xC2, TkPreset = 0xC3, TkSound = 0xC4, TkScreen = 0xC5,
        TkVpoke = 0xC6, TkSprite = 0xC7, TkVdp = 0xC8, TkBase = 0xC9, TkCall = 0xCA, TkTime = 0xCB, TkKey = 0xCC, TkMax = 0xCD,
        TkMotor = 0xCE, TkLocate = 0xD8, TkTo = 0xD9, TkThen = 0xDA, TkTab = 0xDB, TkStep = 0xDC, TkUsr = 0xDD, TkFn = 0xDE,
        TkSpc = 0xDF, TkNot = 0xE0, TkErl = 0xE1, TkErr = 0xE2, TkString = 0xE3, TkUsing = 0xE4, TkInstr = 0xE5, TkQuote = 0xE6,
        TkVarptr = 0xE7, TkCsrlin = 0xE8, TkOff = 0xEB, TkInkey = 0xEC, TkPoint = 0xED, TkGt = 0xEE, TkEq = 0xEF,
        TkLt = 0xF0, TkPlus = 0xF1, TkMinus = 0xF2, TkMul = 0xF3, TkDiv = 0xF4, TkPow = 0xF5, TkAnd = 0xF6, TkOr = 0xF7, TkXor = 0xF8,
        TkEqv = 0xF9, TkImp = 0xFA, TkMod = 0xFB, TkIdiv = 0xFC, TkFunc = 0xFF;

    /// <summary>Skips to the end of the statement (strings and DATA kept whole).</summary>
    void SkipStatement()
    {
        while (true)
        {
            byte b = Tx(_txt);
            if (b == 0 || b == ':') return;
            SkipItem();
        }
    }

    /// <summary>Skips one item of the text: a byte, a quoted string, or a number constant with its bytes.</summary>
    void SkipItem()
    {
        byte b = Tx(_txt);
        switch (b)
        {
            case 0x22:
                _txt++;
                while (Tx(_txt) != 0 && Tx(_txt) != 0x22) _txt++;
                if (Tx(_txt) == 0x22) _txt++;
                return;
            case 0x0B: case 0x0C: case 0x0D: case 0x0E: case 0x1C: _txt += 3; return;
            case 0x0F: _txt += 2; return;
            case 0x1D: _txt += 5; return;
            case 0x1F: _txt += 9; return;
            case TkFunc: _txt += 2; return;
            case TkRem: case TkQuote: while (Tx(_txt) != 0) _txt++; return;
            case TkData:
                _txt++;
                bool q = false;
                while (Tx(_txt) != 0 && (q || Tx(_txt) != ':')) { if (Tx(_txt) == 0x22) q = !q; _txt++; }
                return;
            default: _txt++; return;
        }
    }

    /// <summary>The address of line <paramref name="n"/>'s link (Undefined line number when there is none).</summary>
    int FindLine(int n)
    {
        if (_lineCache.TryGetValue(n, out int a)) return a;
        int p = PeekW(Txttab), steps = 0;
        while (PeekW(p) != 0)
        {
            int ln = PeekW(p + 2);
            if (ln == n) { _lineCache[n] = p; Cost(steps * 30); return p; }
            if (ln > n) break;
            p = PeekW(p);
            steps++;
            if (steps > 65535) break;
        }
        throw Err(8);
    }

    void GotoLine(int n)
    {
        _txt = FindLine(n);
        BeginLine();
    }

    /// <summary>A line number in the text: the 0Eh (number) or 0Dh (pointer) form.</summary>
    int LineRef()
    {
        byte b = Cur();
        if (b == 0x0E) { _txt++; int n = PeekW(_txt); _txt += 2; return n; }
        if (b == 0x0D) { _txt++; int p = PeekW(_txt); _txt += 2; return PeekW(p + 3); }
        throw Syntax;
    }

    bool AtLineRef() => Cur() is 0x0E or 0x0D;

    // ------------------------------------------------------------------ statements

    void Statement()
    {
        // the end of a line: the next line
        while (true)
        {
            byte c = Cur();
            if (c == 0) { _txt++; if (_basicState != BasicRun) return; BeginLine(); if (_basicState != BasicRun) return; continue; }
            if (c == ':') { _txt++; continue; }
            break;
        }
        _stmt = _txt;
        byte t = Next();
        switch (t)
        {
            case TkRem: case TkQuote: while (Tx(_txt) != 0) _txt++; return;
            case TkElse: SkipToLineEnd(); return;
            case TkData: _txt--; SkipItem(); return;
            case TkEnd: CloseAll(); EndProgram(false); return;
            case TkStop:
                if (Cur() is TkOn or TkOff or TkStop) { TrapSwitch(TrapStop); return; }
                EndProgram(true); return;
            case TkFor: For(); return;
            case TkNext: NextStmt(); return;
            case TkGoto: GotoLine(LineRef()); return;
            case TkGosub: { int n = LineRef(); Gosub(n, -1); return; }
            case TkReturn: Return(); return;
            case TkIf: If(); return;
            case TkOn: On(); return;
            case TkLet: Assign(); return;
            case TkPrint: Print(false); return;
            case TkLprint: Print(true); return;
            case TkInput: Input(false); return;
            case TkLine: if (Accept(TkInput)) Input(true); else LineStmt(); return;
            case TkDim: Dim(); return;
            case TkRead: Read(); return;
            case TkRestore: _dataPtr = AtLineRef() ? -FindLine(LineRef()) : 0; return;
            case TkDef: Def(); return;
            case TkDefint: DefType(2); return;
            case TkDefsng: DefType(4); return;
            case TkDefdbl: DefType(8); return;
            case TkDefstr: DefType(3); return;
            case TkPoke: { int a = Word(); Expect((byte)','); Poke(a, ByteArg()); return; }
            case TkVpoke: { int a = Word(); Expect((byte)','); VramAddress(a & VramMask, true); _m.Out(0x98, ByteArg()); return; }
            case TkOut: { int p = ByteArg(); Expect((byte)','); _m.Out((byte)p, ByteArg()); return; }
            case TkWait: WaitStmt(); return;
            case TkCls: ClsStmt(); return;
            case TkWidth: WidthStmt(); return;
            case TkLocate: Locate(); return;
            case TkColor: ColorStmt(); return;
            case TkScreen: ScreenStmt(); return;
            case TkKey: KeyStmt(); return;
            case TkBeep: BeepStmt(); return;
            case TkSound: { int r = ByteArg(); Expect((byte)','); WritePsg(r & 15, ByteArg()); return; }
            case TkPlay: PlayStmt(); return;
            case TkPset: PsetStmt(true); return;
            case TkPreset: PsetStmt(false); return;
            case TkCircle: CircleStmt(); return;
            case TkPaint: PaintStmt(); return;
            case TkDraw: DrawStmt(); return;
            case TkPut: if (Accept(TkSprite)) PutSprite(); else throw Err(52); return;
            case TkSprite: SpriteStmt(); return;
            case TkVdp: { Expect((byte)'('); int r = ByteArg(); Expect((byte)')'); Expect(TkEq); VdpWrite(r, ByteArg()); return; }
            case TkBase: { Expect((byte)'('); Num(); Expect((byte)')'); Expect(TkEq); Num(); return; }
            case TkTime: Expect(TkEq); PokeW(Jiffy, Word()); return;
            case TkClear: ClearStmt(); return;
            case TkRun: RunStmt(); return;
            case TkNew: EndProgram(false); return;
            case TkCont: case TkList: case TkTron: case TkTroff: SkipStatement(); return;
            case TkSwap: Swap(); return;
            case TkErase: Erase(); return;
            case TkError: throw Err(Math.Max(1, (int)ByteArg()));
            case TkResume: Resume(); return;
            case TkOpen: Open(); return;
            case TkClose: Close(); return;
            case TkMax: Expect(0xB7); Expect(TkEq); Num(); return; // MAX FILES
            case TkMotor: if (!AtEnd()) { if (Accept(TkOn)) _m.Tape.Motor = true; else if (Accept(TkOff)) _m.Tape.Motor = false; } return;
            case TkCall: CallStmt(); return;
            case TkLoad: LoadProgram(false); return;
            case TkCload: LoadProgram(false, cload: true); return;
            case TkBload: Bload(); return;
            case (byte)'_': CallStmt(); return;
            case TkFunc:
                {
                    byte f = Next();
                    if (f == FnMid) { MidAssign(); return; }
                    if (f == 0x85 && Tx(_txt) == 'E' && Tx(_txt + 1) == 'R' && Tx(_txt + 2) == TkFunc && Tx(_txt + 3) == 0x94) { _txt += 4; IntervalStmt(); return; }
                    if (f == FnStrig) { Expect((byte)'('); int n = ByteArg(); Expect((byte)')'); TrapSwitch(TrapStrig + Math.Clamp(n, 0, 4)); return; }
                    throw Syntax;
                }
            case (byte)'I' when Word("NTERVAL"):
                IntervalStmt(); return;
            default:
                _txt--;
                if (IsLetter(Cur())) { Assign(); return; }
                throw Syntax;
        }
    }

    /// <summary>INTERVAL in the text: stored as INT, "ER", VAL (the tokenizer finds INT and VAL in it); consumed.</summary>
    bool AtInterval()
    {
        if (Cur() == TkFunc && Tx(_txt + 1) == 0x85 && Tx(_txt + 2) == 'E' && Tx(_txt + 3) == 'R' && Tx(_txt + 4) == TkFunc && Tx(_txt + 5) == 0x94) { _txt += 6; return true; }
        return (Cur() & 0xDF) == 'I' && Word("INTERVAL");
    }

    /// <summary>The letters <paramref name="rest"/> follow in the text (a keyword not tokenized, as INTERVAL): consumed.</summary>
    bool Word(string rest)
    {
        for (int i = 0; i < rest.Length; i++)
            if ((Tx(_txt + i) & 0xDF) != rest[i]) return false;
        _txt += rest.Length;
        return true;
    }

    static bool IsLetter(byte b) => b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z';

    void SkipToLineEnd() { while (Tx(_txt) != 0) SkipItem(); }

    void For()
    {
        var (addr, type) = VarRef(false);
        if (type == 3) throw Err(13);
        Expect(TkEq);
        double start = Num();
        Expect(TkTo);
        double limit = Num();
        double step = Accept(TkStep) ? Num() : 1;
        StoreNum(addr, type, start);
        // a loop on the same variable replaces it and those inside it
        for (int i = _forDepth - 1; i >= 0; i--)
            if (_forVar[i] == addr) { _forDepth = i; break; }
        if (_forDepth >= _forVar.Length) throw Err(7);
        int d = _forDepth++;
        _forVar[d] = addr; _forType[d] = type; _forLimit[d] = limit; _forStep[d] = step; _forText[d] = _txt; _forLine[d] = _line;
        double v = LoadNum(addr, type);
        if (step >= 0 ? v > limit : v < limit)
        {
            // the body is skipped: to the matching NEXT
            _forDepth--;
            SkipToNext();
        }
    }

    /// <summary>Skips the body of a loop that does not run: past its NEXT (nested FOR / NEXT counted).</summary>
    void SkipToNext()
    {
        int depth = 1;
        while (true)
        {
            byte b = Tx(_txt);
            if (b == 0)
            {
                _txt++;
                if (PeekW(_txt) == 0) throw Err(1);
                _line = PeekW(_txt + 2);
                _txt += 4;
                continue;
            }
            if (b == TkFor) { depth++; _txt++; continue; }
            if (b == TkNext)
            {
                _txt++;
                if (--depth == 0) return;
                // NEXT I,J closes more than one
                while (true)
                {
                    while (Tx(_txt) == ' ') _txt++;
                    if (!IsLetter(Tx(_txt))) break;
                    while (IsLetter(Tx(_txt)) || Tx(_txt) is >= (byte)'0' and <= (byte)'9' || Tx(_txt) is (byte)'%' or (byte)'!' or (byte)'#') _txt++;
                    while (Tx(_txt) == ' ') _txt++;
                    if (Tx(_txt) != ',') break;
                    _txt++;
                    if (--depth == 0) { SkipStatement(); return; }
                }
                continue;
            }
            SkipItem();
        }
    }

    void NextStmt()
    {
        while (true)
        {
            int d;
            if (AtEnd()) d = _forDepth - 1;
            else
            {
                var (addr, _) = VarRef(false);
                d = _forDepth - 1;
                while (d >= 0 && _forVar[d] != addr) d--;
            }
            if (d < 0) throw Err(1);
            _forDepth = d + 1;
            byte type = _forType[d];
            double v = LoadNum(_forVar[d], type) + _forStep[d];
            Cost(type == 2 ? 700 : 2500);
            StoreNum(_forVar[d], type, v);
            v = LoadNum(_forVar[d], type);
            if (_forStep[d] >= 0 ? v <= _forLimit[d] : v >= _forLimit[d])
            {
                _txt = _forText[d];
                _line = _forLine[d];
                PokeW(Curlin, _line);
                return;
            }
            _forDepth = d;
            if (!Accept((byte)',')) return;
        }
    }

    void Gosub(int line, int trap)
    {
        if (_subDepth >= _subText.Length) throw Err(7);
        _subText[_subDepth] = _txt; _subLine[_subDepth] = _line; _subTrap[_subDepth] = trap;
        _subDepth++;
        GotoLine(line);
    }

    void Return()
    {
        if (_subDepth == 0) throw Err(3);
        _subDepth--;
        int trap = _subTrap[_subDepth];
        if (trap >= 0) TrapReturned(trap);
        if (AtLineRef()) { GotoLine(LineRef()); return; }
        _txt = _subText[_subDepth];
        _line = _subLine[_subDepth];
        PokeW(Curlin, _line);
        // the rest of the GOSUB statement (an ON ... GOSUB list) is skipped
        SkipStatement();
    }

    void If()
    {
        var v = Expr();
        bool yes = v.T == 3 ? throw Err(13) : v.N != 0;
        if (Cur() == ',') _txt++;
        bool then = Accept(TkThen);
        if (!then && !Accept(TkGoto)) throw Syntax;
        if (yes)
        {
            if (AtLineRef()) { GotoLine(LineRef()); return; }
            return; // the statements after THEN run next
        }
        // to ELSE at this IF's level, or the end of the line
        int depth = 0;
        while (true)
        {
            byte b = Tx(_txt);
            if (b == 0) return;
            if (b == TkIf) depth++;
            if (b == TkElse)
            {
                if (depth == 0)
                {
                    _txt++;
                    if (AtLineRef()) GotoLine(LineRef());
                    return;
                }
                depth--;
            }
            SkipItem();
        }
    }

    void On()
    {
        if (Accept(TkError)) { Expect(TkGoto); int n = LineRef(); _onError = n; if (n == 0 && _inError) throw Err(_errCode); return; }
        if (Accept(TkSprite)) { OnTrap(TrapSprite, 1); return; }
        if (Accept(TkKey)) { OnTrap(TrapKey, 10); return; }
        if (Accept(TkStop)) { OnTrap(TrapStop, 1); return; }
        if (Cur() == TkFunc && Tx(_txt + 1) == FnStrig) { _txt += 2; OnTrap(TrapStrig, 5); return; }
        if (AtInterval())
        {
            Expect(TkEq);
            _interval = Math.Max(1, Word());
            _intervalCount = _interval;
            OnTrap(TrapInterval, 1);
            return;
        }
        int k = (int)Math.Round(Num());
        if (k < 0 || k > 255) throw Illegal;
        bool sub = Accept(TkGosub);
        if (!sub) Expect(TkGoto);
        for (int i = 1; ; i++)
        {
            if (!AtLineRef()) { if (AtEnd()) return; throw Syntax; }
            int n = LineRef();
            if (i == k)
            {
                if (sub) { SkipStatement(); Gosub(n, -1); } else GotoLine(n);
                return;
            }
            if (!Accept((byte)',')) return;
        }
    }

    void Assign()
    {
        var (addr, type) = VarRef(false);
        Expect(TkEq);
        var v = Expr();
        Store(addr, type, v);
    }

    void Store(int addr, byte type, Val v)
    {
        if ((type == 3) != (v.T == 3)) throw Err(13);
        // a string constant of the program is not copied: the variable points at it in the text
        if (type == 3 && v.Literal != 0) { Poke(addr, (byte)v.S!.Length); PokeW(addr + 1, v.Literal); Cost(200); return; }
        if (type == 3) StoreString(addr, v.S!);
        else StoreNum(addr, type, v.N);
    }

    void Dim()
    {
        do
        {
            var (name, type) = VarName();
            // DIM of a plain variable only makes it
            if (!Accept((byte)'(')) { SimpleVar(name, type); continue; }
            var dims = new List<int>();
            do dims.Add(Word()); while (Accept((byte)','));
            Expect((byte)')');
            if (FindArray(name, type) != 0) throw Err(10);
            MakeArray(name, type, dims.ToArray());
        }
        while (Accept((byte)','));
    }

    void Read()
    {
        do
        {
            var (addr, type) = VarRef(false);
            string item = NextData(out int itemAt);
            // a string item stays in the DATA text: the variable points at it
            if (type == 3) { Poke(addr, (byte)item.Length); PokeW(addr + 1, itemAt); }
            else
            {
                if (!TryParseNumber(item.Trim(), out double d)) { _line = _dataLine; throw Syntax; }
                StoreNum(addr, type, d);
            }
        }
        while (Accept((byte)','));
    }

    int _dataLine;

    /// <summary>The next DATA item (quoted strings without their quotes). The DATA pointer is 0 (the program's start), minus a
    /// line's link address (RESTORE n), or the address just after the last item read.</summary>
    string NextData(out int itemAt)
    {
        int save = _txt;
        try
        {
            int p = _dataPtr;
            bool atLink;
            if (p <= 0) { _txt = p == 0 ? PeekW(Txttab) : -p; atLink = true; SeekData(atLink); }
            else
            {
                _txt = p;
                if (Tx(_txt) == ',') _txt++;
                else { atLink = Tx(_txt) == 0; _txt++; SeekData(atLink); }
            }
            while (Tx(_txt) == ' ') _txt++;
            var sb = new System.Text.StringBuilder();
            itemAt = _txt;
            if (Tx(_txt) == 0x22)
            {
                _txt++;
                itemAt = _txt;
                while (Tx(_txt) != 0 && Tx(_txt) != 0x22) sb.Append((char)Tx(_txt++));
                if (Tx(_txt) == 0x22) _txt++;
                while (Tx(_txt) == ' ') _txt++;
            }
            else
            {
                while (Tx(_txt) != 0 && Tx(_txt) != ',' && Tx(_txt) != ':') sb.Append((char)Tx(_txt++));
                while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
            }
            _dataPtr = _txt;
            Cost(300);
            return sb.ToString();
        }
        finally { _txt = save; }
    }

    /// <summary>From _txt (a line link when <paramref name="atLink"/>, else inside a line) to the first byte after the next
    /// DATA token.</summary>
    void SeekData(bool atLink)
    {
        while (true)
        {
            if (atLink)
            {
                if (PeekW(_txt) == 0) throw Err(4);
                _dataLine = PeekW(_txt + 2);
                _txt += 4;
                atLink = false;
            }
            byte b = Tx(_txt);
            if (b == 0) { _txt++; atLink = true; continue; }
            if (b == TkData) { _txt++; return; }
            SkipItem();
        }
    }

    void Def()
    {
        if (Accept(TkUsr))
        {
            int n = Cur() is >= (byte)0x11 and <= (byte)0x1A ? Next() - 0x11 : 0;
            Expect(TkEq);
            PokeW(Usrtab + n * 2, Word());
            return;
        }
        Expect(TkFn);
        var (name, type) = VarName();
        // the definition stays in the text: FN finds it by its name
        int at = _txt;
        RegisterFn(name, type, at);
        SkipStatement();
    }

    void DefType(byte type)
    {
        do
        {
            byte a = (byte)(Next() & 0xDF);
            if (a < 'A' || a > 'Z') throw Syntax;
            byte b = a;
            if (Accept(TkMinus)) { b = (byte)(Next() & 0xDF); if (b < a || b > 'Z') throw Syntax; }
            for (int c = a; c <= b; c++) _defType[c - 'A'] = type;
        }
        while (Accept((byte)','));
    }

    void WaitStmt()
    {
        int port = ByteArg(); Expect((byte)',');
        int and = ByteArg();
        int xor = Accept((byte)',') ? ByteArg() : 0;
        if (((_m.In((byte)port) ^ xor) & and) == 0) throw new BasicWait();
    }

    void ClearStmt()
    {
        int strings = 200, top = PeekW(Memsiz);
        if (!AtEnd())
        {
            if (Cur() != ',') strings = Word();
            if (Accept((byte)',')) top = Word();
        }
        if (top < 0x8000 || top > PeekW(Himem) || top - strings < PeekW(Vartab) + 256) throw Err(7);
        PokeW(Memsiz, top);
        BasicNew(PeekW(Vartab));
        PokeW(Stktop, top - strings);
        PokeW(Fretop, top);
        Cpu.SP = (ushort)(PeekW(Stktop) & 0xFFFE);
    }

    void RunStmt()
    {
        int start = PeekW(Txttab);
        int line = AtLineRef() ? LineRef() : -1;
        if (Cur() == 0x22) { LoadProgram(true); return; }
        BasicNew(PeekW(Vartab));
        _txt = line >= 0 ? FindLine(line) : start;
        BeginLine();
    }

    void Swap()
    {
        var (a, ta) = VarRef(false);
        Expect((byte)',');
        var (b, tb) = VarRef(false);
        if (ta != tb) throw Err(13);
        int n = ta == 3 ? 3 : ta;
        for (int i = 0; i < n; i++) { byte x = Peek(a + i); Poke(a + i, Peek(b + i)); Poke(b + i, x); }
    }

    void Erase()
    {
        do
        {
            var (name, type) = VarName();
            int a = FindArray(name, type);
            if (a == 0) throw Illegal;
            RemoveArray(a);
        }
        while (Accept((byte)','));
    }

    void Resume()
    {
        if (!_inError) throw Err(22);
        _inError = false;
        if (Accept(TkNext))
        {
            _txt = _errStmt; _line = _errLine;
            SkipStatement();
            return;
        }
        int n = AtLineRef() ? LineRef() : Cur() == 0x11 ? (Next() - 0x11) : 0;
        if (n != 0) { GotoLine(n); return; }
        _txt = _errStmt; _line = _errLine;
    }

    [NonState] int _callStmtRet;
    bool _callSyntax;

    /// <summary>CALL name (or _name): the name goes to PROCNM, and the cartridges with a STATEMENT entry in their header are
    /// asked in slot order (HL at the text after the name; carry clear: done, HL after the statement).</summary>
    void CallStmt()
    {
        var sb = new System.Text.StringBuilder();
        while (Cur() is var c && (IsLetter(c) || c is >= (byte)'0' and <= (byte)'9')) { sb.Append((char)(c & (IsLetter(c) ? 0xDF : 0xFF))); _txt++; }
        if (sb.Length == 0) throw Syntax;
        string name = sb.Length > 15 ? sb.ToString()[..15] : sb.ToString();
        for (int i = 0; i < 16; i++) Poke(Procnm + i, i < name.Length ? (byte)name[i] : (byte)0);
        int handler = -1, slot = -1;
        for (int i = 0; i + 2 < _bootList.Length && handler < 0; i += 3)
        {
            int s = _bootList[i], page = _bootList[i + 1], at = page * 0x4000;
            int stmt = _m.ReadSlot(s, (ushort)(at + 4)) | _m.ReadSlot(s, (ushort)(at + 5)) << 8;
            if (stmt != 0) { handler = stmt; slot = s; }
        }
        if (handler < 0) throw Syntax;
        _callSyntax = false;
        Cpu.SP = (ushort)(PeekW(Stktop) & 0xFFFE);
        Cpu.HL = (ushort)_txt;
        Push(_callStmtRet);
        _basicState = BasicCall;
        InterSlotCall(SlotId(slot), (ushort)handler);
        throw new BasicWait();
    }

    void CallReturn()
    {
        if (_basicState != BasicCall) { Cpu.PC = (ushort)_idle; return; }
        _basicState = BasicRun;
        Cpu.Iff1 = Cpu.Iff2 = true;
        Cpu.PC = (ushort)_basLoop;
        if (_textSlot >= 0) _m.SelectSlot(2, _textSlot);
        if (Carry || _callSyntax) { RaiseError(2); return; }
        _txt = Cpu.HL;
    }

    // ------------------------------------------------------------------ files: only the GRP: device

    void Open()
    {
        string name = Str();
        int mode = 0;
        if (Accept(TkFor))
        {
            if (Accept(TkOut)) { Accept(TkPut); mode = 1; } // OUTPUT is stored as OUT, PUT
            else if (Accept(TkInput)) mode = 2;
            else if (Word("APPEND")) mode = 3;
            else throw Syntax;
        }
        Expect((byte)'A');
        if ((Next() & 0xDF) != 'S') throw Syntax;
        Accept((byte)'#');
        int n = ByteArg();
        if (n < 1 || n >= _fileDev.Length) throw Err(52);
        if (_fileDev[n] != 0) throw Err(54);
        if (!AtEnd() && Accept((byte)'L')) { Expect(TkEq); Num(); }
        string dev = name.ToUpperInvariant().Trim();
        if (dev.StartsWith("GRP:", StringComparison.Ordinal) && mode != 2) _fileDev[n] = 1;
        else if (dev.StartsWith("CRT:", StringComparison.Ordinal) && mode != 2) _fileDev[n] = 2;
        else throw Err(53);
    }

    void Close()
    {
        if (AtEnd()) { CloseAll(); return; }
        do { Accept((byte)'#'); int n = ByteArg(); if (n >= 0 && n < _fileDev.Length) _fileDev[n] = 0; } while (Accept((byte)','));
    }

    void CloseAll() => Array.Clear(_fileDev);

    // ------------------------------------------------------------------ USR

    /// <summary>USR n(x): the routine at USRTAB n called with x in DAC (its type in VALTYP, HL pointing at DAC); the statement is
    /// executed again when it returns, with the result kept for this call.</summary>
    Val Usr(int n, Val arg)
    {
        if (_usrIndex < _usrDone)
        {
            int i = _usrIndex++;
            return _usrType[i] == 3 ? new Val(3, 0, "") : new Val(_usrType[i], _usrResult[i], null);
        }
        if (_usrDone >= _usrResult.Length) throw Err(16);
        int addr = PeekW(Usrtab + n * 2);
        if (addr == 0) throw Illegal;
        PutDac(arg);
        Cpu.SP = (ushort)(PeekW(Stktop) & 0xFFFE);
        Push(_usrRet);
        Cpu.HL = Dac;
        Cpu.PC = (ushort)addr;
        _basicState = BasicUsr;
        throw new BasicWait();
    }

    void UsrReturn()
    {
        if (_basicState != BasicUsr) { Cpu.PC = (ushort)_idle; return; }
        byte t = Peek(Valtyp);
        double r = t switch { 2 => (short)PeekW(Dac + 2), 4 or 8 => LoadBcd(Dac, t), _ => 0 };
        _usrType[_usrDone] = t is 2 or 4 or 8 ? t : (byte)3;
        _usrResult[_usrDone] = r;
        _usrDone++;
        _basicState = BasicRun;
        Cpu.Iff1 = Cpu.Iff2 = true;
        Cpu.PC = (ushort)_basLoop;
    }

    void PutDac(Val v)
    {
        if (v.T == 3) { Poke(Valtyp, 3); return; }
        if (v.T == 2) { Poke(Valtyp, 2); PokeW(Dac + 2, (int)v.N); return; }
        Poke(Valtyp, v.T);
        StoreBcd(Dac, v.T, v.N);
    }
}
