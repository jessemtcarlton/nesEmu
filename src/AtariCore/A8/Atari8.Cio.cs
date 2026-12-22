
using static AtariCore.Atari8Os;

namespace AtariCore;

/// <summary>
/// The built-in OS's central I/O (CIO) and its handlers: the screen editor (E:), the display (S:, graphics 0-15 with the
/// text window), the keyboard (K:), the cassette (C:, reading) and an absent printer (P:). CIO follows the documented
/// interface (De Re Atari chapter 8, the OS manual's CIO chapter): eight IOCBs at 340h, the device table HATABS at 31Ah (DOS
/// adds D: there, and its handler is called as 6502 code), the zero-page IOCB at 20h, the commands (open 3, get record 5, get
/// characters 7, put record 9, put characters 11, close 12, status 13, special 14 and up) and the status codes in Y.
/// </summary>
public sealed partial class Atari8
{
    const int ZIOCB = 0x20, LMARGN = 0x52, RMARGN = 0x53, ROWCRS = 0x54, COLCRS = 0x55, DINDEX = 0x57, SAVMSC = 0x58,
        OLDROW = 0x5A, OLDCOL = 0x5B, TXTROW = 0x290, TXTCOL = 0x291, TXTMSC = 0x294, INVFLG = 0x2B6, BOTSCR = 0x2BF,
        CRSINH = 0x2F0, ATACHR = 0x2FB, DSPFLG = 0x2FE, ESCFLG = 0xA2;

    public int CioStage, CioX, CioCount, CioCmd, CioTable;
    public byte CioStatus, CioByte;
    public bool CioTruncated, CioTempOpen;

    // ---------------------------------------------------------------- CIO

    void CioEnter()
    {
        int x = Cpu.X;
        Spend(30);
        if ((x & 0x8F) != 0) { CioReturn(134); return; }
        CioX = x;
        for (int i = 0; i < 12; i++) Ram[ZIOCB + i] = Ram[0x340 + x + i];
        Ram[ZIOCB + 14] = (byte)x;
        Ram[ZIOCB + 15] = Cpu.A;
        CioCmd = Ram[0x342 + x];
        CioCount = 0;
        CioByte = Cpu.A;
        CioTruncated = false;
        CioTempOpen = false;
        int hid = Ram[0x340 + x];
        DebugLog?.Invoke($"CIO x={x:X2} cmd={CioCmd} hid={hid:X2} buf={CioBuffer:X4} name={(char)PeekBus(CioBuffer)}{(char)PeekBus(CioBuffer + 1)}{(char)PeekBus(CioBuffer + 2)}{(char)PeekBus(CioBuffer + 3)}");
        if (CioCmd == 3)
        {
            if (hid != 0xFF) { CioReturn(129); return; }
            int found = FindDevice(out int unit);
            if (found < 0) { CioReturn(130); return; }
            Ram[ZIOCB] = (byte)found;
            Ram[ZIOCB + 1] = (byte)unit;
            CioTable = RamWord(HATABS + found + 1);
            CioStage = 1;
            CallHandler(Open, Cpu.A);
            return;
        }
        if (hid == 0xFF)
        {
            if (CioCmd == 12) { CioReturn(1); return; }
            if (CioCmd >= 13)
            {
                // status / special on a closed IOCB: the device named in the buffer
                int found = FindDevice(out int unit);
                if (found < 0) { CioReturn(130); return; }
                Ram[ZIOCB] = (byte)found;
                Ram[ZIOCB + 1] = (byte)unit;
                CioTable = RamWord(HATABS + found + 1);
                CioTempOpen = true;
                CioStage = 6;
                CallHandler(CioCmd == 13 ? Status : Special, Cpu.A);
                return;
            }
            CioReturn(133);
            return;
        }
        CioTable = RamWord(HATABS + hid + 1);
        switch (CioCmd)
        {
            case 12: CioStage = 2; CallHandler(Close, Cpu.A); return;
            case 5: case 7:
                if ((Ram[ZIOCB + 10] & 4) == 0) { CioReturn(131); return; }
                CioStage = 3;
                if (CioLength == 0 && CioCmd == 7) { CioStage = 7; }
                CallHandler(Get, Cpu.A);
                return;
            case 9: case 11:
                if ((Ram[ZIOCB + 10] & 8) == 0) { CioReturn(135); return; }
                CioStage = 4;
                if (CioLength == 0 && CioCmd == 11) { CioStage = 5; CallHandler(Put, Cpu.A); return; }
                PutNext();
                return;
            case 13: CioStage = 6; CallHandler(Status, Cpu.A); return;
            default:
                if (CioCmd < 13) { CioReturn(132); return; }
                CioStage = 6;
                CallHandler(Special, Cpu.A);
                return;
        }
    }

    int CioLength => Ram[ZIOCB + 8] | Ram[ZIOCB + 9] << 8;
    int CioBuffer => Ram[ZIOCB + 4] | Ram[ZIOCB + 5] << 8;

    /// <summary>The HATABS entry for the device the buffer names ("D1:", "E:", "K"), or -1.</summary>
    int FindDevice(out int unit)
    {
        int buf = CioBuffer;
        byte name = PeekBus(buf);
        byte next = PeekBus((buf + 1) & 0xFFFF);
        unit = next is >= (byte)'1' and <= (byte)'9' ? next - '0' : 1;
        for (int i = 33; i >= 0; i -= 3)
            if (Ram[HATABS + i] == name && name != 0) return i;
        return -1;
    }

    void CallHandler(int routine, byte a)
    {
        int addr = RamWordBus(CioTable + routine * 2) + 1;
        Cpu.X = (byte)CioX;
        Cpu.A = a;
        Cpu.Y = 0x92;
        Call(addr, CioResume);
    }

    void PutNext()
    {
        int len = CioLength;
        if (CioCount >= len)
        {
            // a record without its end of line gets one
            if (CioCmd == 9 && (len == 0 || PeekBus((CioBuffer + len - 1) & 0xFFFF) != 0x9B) && !CioTruncated)
            {
                CioTruncated = true;
                CallHandler(Put, 0x9B);
                return;
            }
            CioReturn(CioStatus == 0 ? (byte)1 : CioStatus);
            return;
        }
        byte b = PeekBus((CioBuffer + CioCount) & 0xFFFF);
        CallHandler(Put, b);
    }

    void CioContinue()
    {
        byte st = Cpu.Y;
        byte a = Cpu.A;
        switch (CioStage)
        {
            case 1: // open
                if (st < 0x80)
                {
                    for (int i = 0; i < 12; i++) if (i is not (6 or 7)) Ram[0x340 + CioX + i] = Ram[ZIOCB + i];
                    int put = RamWordBus(CioTable + Put * 2);
                    SetWord(0x346 + CioX, put);
                }
                else { Ram[0x340 + CioX] = 0xFF; SetWord(0x346 + CioX, NotOpen - 1); }
                CioReturn(st);
                return;
            case 2: // close
                Ram[0x340 + CioX] = 0xFF;
                SetWord(0x346 + CioX, NotOpen - 1);
                CioReturn(st);
                return;
            case 3: // get record / characters
            {
                if (st >= 0x80) { CioReturn(st); return; }
                int len = CioLength;
                if (CioCount < len) WriteBus((CioBuffer + CioCount) & 0xFFFF, a);
                CioCount++;
                CioByte = a;
                if (CioCmd == 5 && a == 0x9B)
                {
                    CioReturn(CioCount > len ? (byte)137 : (byte)1);
                    return;
                }
                if (CioCount >= len && CioCmd == 7) { CioReturn(1); return; }
                CallHandler(Get, 0);
                return;
            }
            case 4: // put record / characters
                if (st >= 0x80) { CioReturn(st); return; }
                if (CioTruncated) { CioReturn(1); return; }
                CioStatus = st;
                byte sent = PeekBus((CioBuffer + CioCount) & 0xFFFF);
                CioCount++;
                if (CioCmd == 9 && sent == 0x9B) { CioReturn(st); return; }
                PutNext();
                return;
            case 5: // put one character (length 0)
                CioReturn(st);
                return;
            case 7: // get one character (length 0)
                CioByte = a;
                CioReturn(st);
                return;
            default: // status, special
                CioReturn(st);
                return;
        }
    }

    void CioReturn(byte status)
    {
        int x = CioX;
        DebugLog?.Invoke($"CIO return {status} count={CioCount} ret={Ram[0x100 + ((Cpu.S + 1) & 0xFF)] | Ram[0x100 + ((Cpu.S + 2) & 0xFF)] << 8:X4}");
        if (CioStage != 0)
        {
            Ram[0x343 + x] = status;
            if (CioCmd is 5 or 7 or 9 or 11 && CioLength > 0) SetWord(0x348 + x, Math.Min(CioCount, CioLength));
            for (int i = 10; i < 12; i++) Ram[0x340 + x + i] = Ram[ZIOCB + i];
        }
        CioStage = 0;
        Cpu.X = (byte)x;
        Cpu.Y = status;
        Cpu.A = CioByte;
        SetNz(status);
        Return();
    }

    // ---------------------------------------------------------------- handlers (entered as 6502 calls)

    void HandlerEntry(int pc)
    {
        int device = (pc - EditorBase) >> 3, routine = (pc - EditorBase) & 7;
        Spend(20);
        byte a = Cpu.A;
        int status;
        int got = -1;
        switch (device)
        {
            case 0: // E:
                status = routine switch
                {
                    Open => EditorOpen(),
                    Get => EditorGet(out got),
                    Put => EditorPutChar(a),
                    _ => 1,
                };
                break;
            case 1: // S:
                status = routine switch
                {
                    Open => ScreenOpen(),
                    Get => ScreenGet(out got),
                    Put => ScreenPut(a),
                    Special => ScreenSpecial(),
                    _ => 1,
                };
                break;
            case 2: // K:
                status = routine switch
                {
                    Get => KeyboardGet(out got),
                    Put => 135,
                    _ => 1,
                };
                break;
            case 4: // C:
                status = routine switch
                {
                    Open => _tapeRecords == null ? 138 : (Ram[ZIOCB + 10] & 8) != 0 ? 135 : CasOpen(),
                    Get => CasGet(out got),
                    Put => 135,
                    _ => 1,
                };
                break;
            default: // P: (no printer)
                status = routine == Init ? 1 : 138;
                break;
        }
        if (status == -1)
        {
            // waits for input: the wait loop calls this routine again when a key is there
            WaitKind = 2;
            WaitRetry = pc;
            Jump(WaitLoop);
            return;
        }
        if (got >= 0) Cpu.A = (byte)got;
        Cpu.Y = (byte)status;
        SetNz(Cpu.Y);
        Return();
    }

    bool InputReady() => Ram[CH] != 0xFF;

    // ---------------------------------------------------------------- the keyboard (K:)

    /// <summary>The next key as ATASCII: -1 none yet (wait), -2 Control-3 (end of file); Caps, the Atari key and Help change
    /// modes and are taken without a character.</summary>
    int TakeKey()
    {
        while (true)
        {
            byte code = Ram[CH];
            if (code == 0xFF) return -1;
            Ram[CH] = 0xFF;
            int key = code & 0x3F;
            if (code == 0x9A) return -2;
            if (key == 0x3C)
            {
                Ram[SHFLOK] = (code & 0xC0) switch { 0x40 => 0x40, 0x80 => 0x80, _ => Ram[SHFLOK] == 0 ? (byte)0x40 : (byte)0 };
                continue;
            }
            if (key == 0x27) { Ram[INVFLG] ^= 0x80; continue; }
            int c = Atari8Keyboard.Atascii(code);
            if (c < 0) continue;
            if (c is >= 'a' and <= 'z' && (code & 0xC0) == 0)
            {
                if (Ram[SHFLOK] == 0x40) c -= 0x20;
                else if (Ram[SHFLOK] == 0x80) c = c - 'a' + 1;
            }
            if (Ram[INVFLG] != 0 && c is >= 0x20 and < 0x7D) c |= 0x80;
            Ram[ATRACT] = 0;
            return c;
        }
    }

    int KeyboardGet(out int got)
    {
        got = -1;
        int c = TakeKey();
        if (c == -1) return -1;
        if (c == -2) return 136;
        got = c;
        return 1;
    }

    // ---------------------------------------------------------------- the screen editor (E:)

    /// <summary>The line the editor hands out after Return, and how far it has been read.</summary>
    public readonly byte[] EdLine = new byte[128];
    public int EdLen, EdPos, CursorAddr = -1;
    /// <summary>Which rows of the editor's area start a logical line.</summary>
    public readonly bool[] EdLineStart = new bool[24];
    public byte CursorChar;
    public bool EdSplit;

    void EditorReset()
    {
        EdLen = EdPos = 0;
        CursorAddr = -1;
        Array.Fill(EdLineStart, true);
    }

    int EdBase => EdSplit ? RamWord(TXTMSC) : RamWord(SAVMSC);
    int EdRows => EdSplit ? 4 : 24;
    int RowVar => EdSplit ? TXTROW : ROWCRS;
    int ColVar => EdSplit ? TXTCOL : COLCRS;

    int EditorOpen()
    {
        OpenScreen(0, Ram[ZIOCB + 10], true);
        EditorReset();
        return 1;
    }

    void HideCursor()
    {
        if (CursorAddr >= 0) { WriteBus(CursorAddr, CursorChar); CursorAddr = -1; }
    }

    void ShowCursor()
    {
        HideCursor();
        if (Ram[CRSINH] != 0) return;
        int row = Math.Min(Ram[RowVar], EdRows - 1), col = Math.Min((int)Ram[ColVar], 39);
        int a = (EdBase + row * 40 + col) & 0xFFFF;
        CursorChar = PeekBus(a);
        CursorAddr = a;
        WriteBus(a, (byte)(CursorChar ^ 0x80));
    }

    /// <summary>E: is shown: a full-screen graphics mode without a text window goes back to graphics 0 first.</summary>
    void EnsureText()
    {
        if (Ram[DINDEX] != 0 && !EdSplit) { OpenScreen(0, 0x0C, true); EditorReset(); }
    }

    int EditorPutChar(byte c)
    {
        EnsureText();
        HideCursor();
        Display(c);
        ShowCursor();
        return 1;
    }

    static byte ToInternal(int c)
    {
        int lo = c & 0x7F;
        int r = lo < 0x20 ? lo + 0x40 : lo < 0x60 ? lo - 0x20 : lo;
        return (byte)(r | c & 0x80);
    }

    static byte FromInternal(int c)
    {
        int lo = c & 0x7F;
        int r = lo < 0x40 ? lo + 0x20 : lo < 0x60 ? lo - 0x40 : lo;
        return (byte)(r | c & 0x80);
    }

    void Display(byte c)
    {
        int rowVar = RowVar, colVar = ColVar;
        int row = Ram[rowVar], col = Ram[colVar];
        int left = Ram[LMARGN], right = Math.Max(left, Math.Min(39, (int)Ram[RMARGN]));
        bool literal = Ram[DSPFLG] != 0 || Ram[ESCFLG] != 0;
        Ram[ESCFLG] = 0;
        if (!literal)
            switch (c)
            {
                case 0x9B: NewLine(true); return;
                case 0x7D: ClearText(); return;
                case 0x1B: Ram[ESCFLG] = 0x80; return;
                case 0x1C: Ram[rowVar] = (byte)(row == 0 ? EdRows - 1 : row - 1); return;
                case 0x1D: Ram[rowVar] = (byte)(row + 1 >= EdRows ? 0 : row + 1); return;
                case 0x1E: Ram[colVar] = (byte)(col <= left ? right : col - 1); return;
                case 0x1F: Ram[colVar] = (byte)(col >= right ? left : col + 1); return;
                case 0x7E:
                    if (col > left) { col--; Ram[colVar] = (byte)col; }
                    else if (row > 0 && !EdLineStart[row]) { row--; col = right; Ram[rowVar] = (byte)row; Ram[colVar] = (byte)col; }
                    WriteBus((EdBase + row * 40 + col) & 0xFFFF, 0);
                    return;
                case 0x7F: Ram[colVar] = (byte)Math.Min(right, (col / 8 + 1) * 8); return;
                case 0x9C: DeleteRow(row); Ram[colVar] = (byte)left; return;
                case 0x9D: InsertRow(row); Ram[colVar] = (byte)left; return;
                case 0xFE:
                    for (int x = col; x < right; x++) WriteBus((EdBase + row * 40 + x) & 0xFFFF, PeekBus((EdBase + row * 40 + x + 1) & 0xFFFF));
                    WriteBus((EdBase + row * 40 + right) & 0xFFFF, 0);
                    return;
                case 0xFF:
                    for (int x = right; x > col; x--) WriteBus((EdBase + row * 40 + x) & 0xFFFF, PeekBus((EdBase + row * 40 + x - 1) & 0xFFFF));
                    WriteBus((EdBase + row * 40 + col) & 0xFFFF, 0);
                    return;
                case 0x9E: case 0x9F: case 0xFD: return; // tab stops, bell
            }
        if (row >= EdRows) { row = EdRows - 1; Ram[rowVar] = (byte)row; }
        WriteBus((EdBase + row * 40 + Math.Min(col, 39)) & 0xFFFF, ToInternal(c));
        col++;
        if (col > right) { NewLine(false); return; }
        Ram[colVar] = (byte)col;
    }

    void NewLine(bool endOfLine)
    {
        int rowVar = RowVar, colVar = ColVar;
        int row = Ram[rowVar] + 1;
        if (endOfLine) while (row < EdRows && !EdLineStart[row]) row++;
        if (row >= EdRows) { ScrollUp(); row = EdRows - 1; }
        EdLineStart[row] = endOfLine || EdLineStart[row] && false;
        if (endOfLine) EdLineStart[row] = true;
        Ram[rowVar] = (byte)row;
        Ram[colVar] = Ram[LMARGN];
    }

    void ScrollUp()
    {
        int b = EdBase, rows = EdRows;
        for (int i = 0; i < (rows - 1) * 40; i++) WriteBus((b + i) & 0xFFFF, PeekBus((b + i + 40) & 0xFFFF));
        for (int i = 0; i < 40; i++) WriteBus((b + (rows - 1) * 40 + i) & 0xFFFF, 0);
        for (int r = 0; r < rows - 1; r++) EdLineStart[r] = EdLineStart[r + 1];
        EdLineStart[rows - 1] = true;
    }

    void DeleteRow(int row)
    {
        int b = EdBase, rows = EdRows;
        for (int i = row * 40; i < (rows - 1) * 40; i++) WriteBus((b + i) & 0xFFFF, PeekBus((b + i + 40) & 0xFFFF));
        for (int i = 0; i < 40; i++) WriteBus((b + (rows - 1) * 40 + i) & 0xFFFF, 0);
        for (int r = row; r < rows - 1; r++) EdLineStart[r] = EdLineStart[r + 1];
        EdLineStart[rows - 1] = true;
    }

    void InsertRow(int row)
    {
        int b = EdBase, rows = EdRows;
        for (int i = (rows - 1) * 40 - 1; i >= row * 40; i--) WriteBus((b + i + 40) & 0xFFFF, PeekBus((b + i) & 0xFFFF));
        for (int i = 0; i < 40; i++) WriteBus((b + row * 40 + i) & 0xFFFF, 0);
        for (int r = rows - 1; r > row; r--) EdLineStart[r] = EdLineStart[r - 1];
        EdLineStart[row] = true;
    }

    void ClearText()
    {
        int b = EdBase;
        for (int i = 0; i < EdRows * 40; i++) WriteBus((b + i) & 0xFFFF, 0);
        Array.Fill(EdLineStart, true);
        Ram[RowVar] = 0;
        Ram[ColVar] = Ram[LMARGN];
    }

    int EditorGet(out int got)
    {
        got = -1;
        EnsureText();
        while (EdPos >= EdLen)
        {
            int c = TakeKey();
            if (c == -1) { ShowCursor(); return -1; }
            if (c == -2) return 136;
            HideCursor();
            if (c == 0x9B) { TakeLine(); break; }
            Display((byte)c);
            ShowCursor();
        }
        got = EdLine[EdPos++];
        return 1;
    }

    /// <summary>Return: the logical line under the cursor (its rows from the left margin, trailing spaces dropped) becomes the
    /// record, and the cursor moves past it.</summary>
    void TakeLine()
    {
        int row = Math.Min(Ram[RowVar], EdRows - 1);
        while (row > 0 && !EdLineStart[row]) row--;
        int end = row + 1;
        while (end < EdRows && !EdLineStart[end]) end++;
        int left = Ram[LMARGN], right = Math.Max(left, Math.Min(39, (int)Ram[RMARGN]));
        EdLen = 0;
        for (int r = row; r < end; r++)
            for (int x = left; x <= right && EdLen < 127; x++)
                EdLine[EdLen++] = FromInternal(PeekBus((EdBase + r * 40 + x) & 0xFFFF));
        while (EdLen > 0 && EdLine[EdLen - 1] == 0x20) EdLen--;
        EdLine[EdLen++] = 0x9B;
        EdPos = 0;
        Ram[RowVar] = (byte)(end - 1);
        NewLine(true);
        ShowCursor();
    }

    /// <summary>The start-up screen when nothing runs (no cartridge, disk or program, and no BASIC).</summary>
    void Banner()
    {
        foreach (char ch in "BEAMRACER 8-BIT COMPUTER\u009BNO BASIC ROM SET: OPEN A DISK, CARTRIDGE\u009BOR PROGRAM. THIS IS THE MEMO PAD.\u009B\u009B")
            Display((byte)ch);
        ShowCursor();
    }

    // ---------------------------------------------------------------- the display (S:)

    // (ANTIC mode, rows, rows with the text window, bytes a row, pixels a byte (0 = characters))
    static readonly (int Antic, int Rows, int SplitRows, int Bytes, int Ppb)[] Modes =
    [
        (2, 24, 24, 40, 0), (6, 24, 20, 20, 0), (7, 12, 10, 20, 0), (8, 24, 20, 10, 4), (9, 48, 40, 10, 8), (0xA, 48, 40, 20, 4),
        (0xB, 96, 80, 20, 8), (0xD, 96, 80, 40, 4), (0xF, 192, 160, 40, 8), (0xF, 192, 160, 40, 2), (0xF, 192, 160, 40, 2),
        (0xF, 192, 160, 40, 2), (4, 24, 20, 40, 0), (5, 12, 10, 40, 0), (0xC, 192, 160, 20, 8), (0xE, 192, 160, 40, 4),
    ];

    int ScreenOpen()
    {
        int mode = Ram[ZIOCB + 11] & 0x0F;
        return OpenScreen(mode, Ram[ZIOCB + 10], false) ? 1 : 147;
    }

    /// <summary>Sets up graphics mode <paramref name="mode"/> below RAMTOP: the display list, the screen (cleared unless
    /// ICAX1 bit 5), a four-line text window with ICAX1 bit 4; the OS's default colours. False when memory is short.</summary>
    bool OpenScreen(int mode, int ax1, bool editor)
    {
        var m = Modes[mode];
        bool split = mode != 0 && (ax1 & 0x10) != 0;
        bool clear = (ax1 & 0x20) == 0;
        int top = Ram[RAMTOP] << 8;
        int rows = split ? m.SplitRows : m.Rows;
        int size = rows * m.Bytes;
        int txt = split ? top - 160 : top;
        int start = txt - size;
        // a line must not cross a 4 KB boundary (ANTIC's address counter wraps there): move the screen down so the boundary
        // falls between lines
        int boundary = (txt - 1) & 0xF000;
        if (boundary > start && (boundary - start) % m.Bytes != 0) start -= m.Bytes - (boundary - start) % m.Bytes;
        // the display list below the screen, not crossing a 1 KB boundary
        int dlLen = 3 + 3 + rows + 3 + (split ? 6 : 0) + 3;
        int dl = start - dlLen;
        if ((dl & 0xFC00) != ((dl + dlLen - 1) & 0xFC00)) dl = ((dl + dlLen - 1) & 0xFC00) - dlLen;
        if (dl < RamWord(MEMLO)) return false;
        Ram[SDMCTL] = 0;
        int p = dl;
        void D(int v) => WriteBus(p++ & 0xFFFF, (byte)v);
        D(0x70); D(0x70); D(0x70);
        for (int r = 0; r < rows; r++)
        {
            int a = start + r * m.Bytes;
            if (r == 0 || (a & 0x0FFF) == 0) { D(m.Antic | 0x40); D(a); D(a >> 8); }
            else D(m.Antic);
        }
        if (split)
        {
            D(0x42); D(txt); D(txt >> 8);
            D(2); D(2); D(2);
        }
        D(0x41); D(dl); D(dl >> 8);
        if (clear) for (int a = start; a < top; a++) WriteBus(a & 0xFFFF, 0);
        SetWord(SAVMSC, start);
        SetWord(TXTMSC, txt);
        SetWord(SDLSTL, dl);
        SetWord(MEMTOP, dl - 1);
        Ram[DINDEX] = (byte)mode;
        Ram[BOTSCR] = (byte)(mode == 0 ? 24 : split ? 4 : 0);
        Ram[GPRIOR] = (byte)(mode switch { 9 => 0x40, 10 => 0x80, 11 => 0xC0, _ => 0 });
        byte[] colours = [0x28, 0xCA, 0x94, 0x46, 0x00];
        colours.CopyTo(Ram, PCOLR0 + 4);
        Ram[LMARGN] = 2;
        Ram[RMARGN] = 39;
        Ram[ROWCRS] = 0;
        SetWord(COLCRS, mode == 0 ? 2 : 0);
        Ram[TXTROW] = 0;
        SetWord(TXTCOL, 2);
        EdSplit = split;
        if (mode != 0 || editor) { CursorAddr = -1; Array.Fill(EdLineStart, true); }
        Ram[SDMCTL] = 0x22;
        return true;
    }

    /// <summary>Where the cursor's pixel or character is: the byte, its shift and mask; false outside the screen.</summary>
    bool Locate(int row, int col, out int addr, out int shift, out int mask)
    {
        var m = Modes[Ram[DINDEX] & 0x0F];
        int rows = EdSplit ? m.SplitRows : m.Rows;
        addr = shift = mask = 0;
        int width = m.Ppb == 0 ? m.Bytes : m.Bytes * m.Ppb;
        if (row >= rows || col >= width) return false;
        int b = RamWord(SAVMSC) + row * m.Bytes;
        if (m.Ppb == 0) { addr = b + col; mask = 0xFF; return true; }
        int bits = 8 / m.Ppb;
        addr = b + col / m.Ppb;
        shift = (m.Ppb - 1 - col % m.Ppb) * bits;
        mask = ((1 << bits) - 1) << shift;
        return true;
    }

    int ScreenPut(byte c)
    {
        if (Ram[DINDEX] == 0) return EditorPutChar(c);
        int row = Ram[ROWCRS], col = RamWord(COLCRS);
        if (c == 0x9B && Modes[Ram[DINDEX]].Ppb == 0) { Ram[ROWCRS]++; SetWord(COLCRS, 0); return 1; }
        if (!Locate(row, col, out int a, out int shift, out int mask)) return 141;
        a &= 0xFFFF;
        byte v = Modes[Ram[DINDEX]].Ppb == 0 ? ToInternalColour(c) : (byte)(PeekBus(a) & ~mask | (c << shift) & mask);
        WriteBus(a, v);
        Ram[OLDROW] = (byte)row;
        SetWord(OLDCOL, col);
        SetWord(COLCRS, col + 1);
        return 1;
    }

    /// <summary>Graphics 1 and 2: the character's internal code with the colour in its top bits (ATASCII's bits 5-7 pick it).</summary>
    byte ToInternalColour(byte c) => Ram[DINDEX] is 1 or 2 ? (byte)(ToInternal(c & 0x7F) & 0x3F | c & 0xC0) : ToInternal(c);

    int ScreenGet(out int got)
    {
        got = -1;
        int row = Ram[ROWCRS], col = RamWord(COLCRS);
        if (!Locate(row, col, out int a, out int shift, out int mask)) return 141;
        byte v = PeekBus(a & 0xFFFF);
        got = Modes[Ram[DINDEX]].Ppb == 0 ? FromInternal(v) : (v & mask) >> shift;
        SetWord(COLCRS, col + 1);
        return 1;
    }

    /// <summary>XIO 17 (draw a line from OLDROW / OLDCOL to the cursor in the colour ATACHR) and XIO 18 (fill: drawn as a
    /// line here; the real fill is not built).</summary>
    int ScreenSpecial()
    {
        int cmd = Ram[ZIOCB + 2];
        if (cmd is not (17 or 18)) return 146;
        int x0 = RamWord(OLDCOL), y0 = Ram[OLDROW], x1 = RamWord(COLCRS), y1 = Ram[ROWCRS];
        byte colour = Ram[ATACHR];
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        int guard = 0;
        while (++guard < 2000)
        {
            if (Locate(y0, x0, out int a, out int shift, out int mask))
                WriteBus(a & 0xFFFF, Modes[Ram[DINDEX]].Ppb == 0 ? colour : (byte)(PeekBus(a & 0xFFFF) & ~mask | (colour << shift) & mask));
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
        Ram[OLDROW] = (byte)y1;
        SetWord(OLDCOL, x1);
        return 1;
    }

    // ---------------------------------------------------------------- the cassette (C:, reading)

    public int CasPos = 128, CasCount;
    public bool CasEof;

    int CasOpen()
    {
        CasPos = CasCount = 0;
        CasEof = false;
        return 1;
    }

    int CasGet(out int got)
    {
        got = -1;
        var recs = _tapeRecords!;
        while (CasPos >= CasCount)
        {
            if (CasEof || TapeRecord >= recs.Count) return 136;
            var r = recs[TapeRecord++];
            if (r.Length < 3 + 128) return 136;
            byte control = r[2];
            if (control == 0xFE) { CasEof = true; return 136; }
            CasCount = control == 0xFA ? r[3 + 127] : 128;
            CasPos = 0;
            _casRecord = r;
        }
        got = _casRecord![3 + CasPos++];
        return 1;
    }

    [NesCore.NonState] byte[]? _casRecord;
}
