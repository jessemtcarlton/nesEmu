using NesCore;

namespace CommodoreCore;

// The screen editor (printing, the cursor, logical lines, line input), the keyboard scan and the KERNAL's logical files.
public sealed partial class CbmFirmware
{
    int Columns => _kind == CbmKind.C64 ? 40 : 22;
    int Rows => _kind == CbmKind.C64 ? 25 : 23;
    int MaxLinkRows => _kind == CbmKind.C64 ? 2 : 4;
    int ScreenBase => Peek(Hibase) << 8;
    int ColorBase => _kind == CbmKind.C64 ? 0xD800 : 0x9400 | (ScreenBase & 0x0200);

    // the line being returned by CHRIN (read from the screen when RETURN was pressed)
    readonly byte[] _lineBuf = new byte[96];
    int _lineLen, _linePos = -1; // -1: no line; -2: CHRIN's line input under way
    const int Lxsp = 0xC9;

    static readonly byte[] ColorCodes = [144, 5, 28, 159, 156, 30, 31, 158, 129, 149, 150, 151, 152, 153, 154, 155];

    // ------------------------------------------------------------------ screen layout

    bool LineStart(int row) => (Peek(Ldtb1 + row) & 0x80) != 0;
    void SetLink(int row, bool start) => Poke(Ldtb1 + row, (start ? 0x80 : 0) | ((ScreenBase + row * Columns) >> 8));

    int FirstRow(int row) { while (row > 0 && !LineStart(row)) row--; return row; }
    int LastRow(int row) { while (row + 1 < Rows && !LineStart(row + 1)) row++; return row; }

    int CursorRow => Math.Min(Peek(Tblx), Rows - 1);
    int CursorCol => Peek(Pntr) % Columns;

    void SetCursor(int row, int col)
    {
        Poke(Tblx, row);
        int first = FirstRow(row);
        Poke(Pntr, (row - first) * Columns + col);
        PokeWord(Pnt, ScreenBase + first * Columns);
        PokeWord(0xF3, ColorBase + first * Columns);
    }

    void SetLine() { int row = CursorRow; SetCursor(row, Math.Min(Peek(Pntr), Columns - 1) % Columns + 0); }

    void InitScreen()
    {
        Poke(Xmax, 10);
        Poke(Delay, 16); Poke(Kount, 4);
        Poke(Blnsw, 1); Poke(Blnct, 20); Poke(Blnon, 0);
        // the documented power-on text colour: light blue on the C64, blue on the VIC-20 (the original CINT, run as a black box, leaves
        // 0286h at 0Eh / 06h)
        if (Peek(Color) == 0 && Peek(0x0287) == 0) Poke(Color, _kind == CbmKind.C64 ? 14 : 6);
        Poke(Lstx, 64); Poke(Sfdx, 64);
        Poke(Qtsw, 0); Poke(Insrt, 0); Poke(Rvs, 0);
        Clrchn();
        ClearScreen();
    }

    void ClearScreen()
    {
        int color = Peek(Color);
        for (int r = 0; r < Rows; r++) SetLink(r, true);
        // bottom row first, each row at HIBASE as it is when the row is cleared. A cartridge that calls CINT before RAMTAS has
        // HIBASE = 0 (power-on RAM): the original KERNAL, run as a black box on Galaxian, clears 0280h-03E7h, overwrites HIBASE
        // at 0288h on its way up and puts the rows above at 2000h, so zero page and the stack (CINT's return address) survive.
        for (int r = Rows - 1; r >= 0; r--)
        {
            int s = ScreenBase + r * Columns, c = ColorBase + r * Columns;
            for (int i = 0; i < Columns; i++) { Poke(s + i, 0x20); Poke(c + i, color); }
        }
        Poke(Blnon, 0);
        SetCursor(0, 0);
    }

    void ScrollUp()
    {
        int s = ScreenBase, c = ColorBase, n = Columns * (Rows - 1);
        for (int i = 0; i < n; i++) { Poke(s + i, Peek(s + i + Columns)); Poke(c + i, Peek(c + i + Columns)); }
        int color = Peek(Color);
        for (int i = n; i < n + Columns; i++) { Poke(s + i, 0x20); Poke(c + i, color); }
        for (int r = 0; r < Rows - 1; r++) SetLink(r, LineStart(r + 1));
        SetLink(Rows - 1, true);
    }

    // makes row + 1 a continuation of the logical line ending at row (inserting a blank row, as the editor does)
    int GrowLine(int row)
    {
        if (row == Rows - 1) { ScrollUp(); row--; }
        int s = ScreenBase, c = ColorBase, color = Peek(Color);
        for (int r = Rows - 1; r > row + 1; r--)
        {
            for (int i = 0; i < Columns; i++) { Poke(s + r * Columns + i, Peek(s + (r - 1) * Columns + i)); Poke(c + r * Columns + i, Peek(c + (r - 1) * Columns + i)); }
            SetLink(r, LineStart(r - 1));
        }
        for (int i = 0; i < Columns; i++) { Poke(s + (row + 1) * Columns + i, 0x20); Poke(c + (row + 1) * Columns + i, color); }
        SetLink(row + 1, false);
        return row + 1;
    }

    static byte ScreenCode(byte p) => p switch
    {
        < 0x20 => (byte)(p | 0x80),
        < 0x40 => p,
        < 0x60 => (byte)(p - 0x40),
        < 0x80 => (byte)(p - 0x20),
        < 0xA0 => (byte)((p & 0x7F) | 0x40 | 0x80),
        < 0xC0 => (byte)(p - 0x40),
        < 0xE0 => (byte)(p - 0x80),
        0xFF => 0x5E,
        _ => (byte)(p - 0x80),
    };

    static byte FromScreenCode(byte s)
    {
        s &= 0x7F;
        return s switch { < 0x20 => (byte)(s + 0x40), < 0x40 => s, < 0x60 => (byte)(s + 0x80), _ => (byte)(s + 0x40) };
    }

    void CursorOff()
    {
        if (Peek(Blnon) == 0) return;
        int a = ScreenBase + CursorRow * Columns + CursorCol;
        Poke(a, Peek(Gdbln));
        Poke(ColorBase + CursorRow * Columns + CursorCol, Peek(Gdcol));
        Poke(Blnon, 0);
    }

    void BlinkCursor()
    {
        if (Peek(Blnsw) != 0) return;
        int n = Peek(Blnct) - 1;
        if (n > 0) { Poke(Blnct, n); return; }
        Poke(Blnct, 20);
        int off = CursorRow * Columns + CursorCol, a = ScreenBase + off;
        if (Peek(Blnon) == 0)
        {
            Poke(Gdbln, Peek(a));
            Poke(Gdcol, Peek(ColorBase + off));
            Poke(a, Peek(a) ^ 0x80);
            Poke(ColorBase + off, Peek(Color));
            Poke(Blnon, 1);
        }
        else CursorOff();
    }

    // ------------------------------------------------------------------ printing

    void ScreenOut(byte ch)
    {
        CursorOff();
        int row = CursorRow, col = CursorCol;
        bool quote = Peek(Qtsw) != 0 || Peek(Insrt) != 0;
        if (ch is 13 or 141)
        {
            Poke(Qtsw, 0); Poke(Insrt, 0); Poke(Rvs, 0);
            NewLine(row);
            return;
        }
        if ((ch & 0x7F) < 0x20 && quote && ch != 20 && !(ch == 148 && Peek(Insrt) == 0))
        {
            PutChar(row, col, (byte)(ScreenCode(ch) | 0x80));
            if (Peek(Insrt) > 0) Poke(Insrt, Peek(Insrt) - 1);
            return;
        }
        int ci = Array.IndexOf(ColorCodes, ch);
        if (ci >= 0) { Poke(Color, _kind == CbmKind.C64 ? ci : ci & 7); return; }
        switch (ch)
        {
            case 147: ClearScreen(); return;
            case 19: SetCursor(0, 0); return;
            case 17: if (row == Rows - 1) { ScrollUp(); SetCursor(row, col); } else SetCursor(row + 1, col); return;
            case 145: if (row > 0) SetCursor(row - 1, col); return;
            case 29:
                if (col + 1 < Columns) SetCursor(row, col + 1);
                else if (row + 1 < Rows) SetCursor(row + 1, 0);
                else { ScrollUp(); SetCursor(row, 0); }
                return;
            case 157:
                if (col > 0) SetCursor(row, col - 1); else if (row > 0) SetCursor(row - 1, Columns - 1);
                return;
            case 18: Poke(Rvs, 1); return;
            case 146: Poke(Rvs, 0); return;
            case 14: SetLowerCase(true); return;
            case 142: SetLowerCase(false); return;
            case 8: Poke(Mode, 0x80); return;
            case 9: Poke(Mode, 0); return;
            case 20: DeleteChar(row, col); return;
            case 148: InsertChar(row, col); return;
        }
        if ((ch & 0x7F) < 0x20) return; // other control codes do nothing outside quote mode
        if (ch == '"') Poke(Qtsw, Peek(Qtsw) ^ 1);
        byte code = ScreenCode(ch);
        if (Peek(Rvs) != 0) code |= 0x80;
        PutChar(row, col, code);
        if (Peek(Insrt) > 0) Poke(Insrt, Peek(Insrt) - 1);
    }

    void PutChar(int row, int col, byte code)
    {
        int off = row * Columns + col;
        Poke(ScreenBase + off, code);
        Poke(ColorBase + off, Peek(Color));
        // advance, growing the logical line or moving to a new one at its end
        if (col + 1 < Columns) { SetCursor(row, col + 1); return; }
        int first = FirstRow(row);
        if (row - first + 1 < MaxLinkRows && (row + 1 >= Rows || LineStart(row + 1)))
        {
            int next = GrowLine(row);
            SetCursor(next, 0);
            return;
        }
        if (row + 1 < Rows) SetCursor(row + 1, 0);
        else { ScrollUp(); SetCursor(Rows - 1, 0); }
    }

    void NewLine(int row)
    {
        int last = LastRow(row);
        if (last + 1 < Rows) SetCursor(last + 1, 0);
        else { ScrollUp(); SetCursor(Rows - 1, 0); }
    }

    void DeleteChar(int row, int col)
    {
        int first = FirstRow(row), last = LastRow(row);
        int pos = (row - first) * Columns + col, len = (last - first + 1) * Columns;
        if (pos == 0) return;
        int s = ScreenBase + first * Columns, c = ColorBase + first * Columns;
        for (int i = pos - 1; i < len - 1; i++) { Poke(s + i, Peek(s + i + 1)); Poke(c + i, Peek(c + i + 1)); }
        Poke(s + len - 1, 0x20);
        pos--;
        SetCursor(first + pos / Columns, pos % Columns);
    }

    void InsertChar(int row, int col)
    {
        int first = FirstRow(row), last = LastRow(row);
        int pos = (row - first) * Columns + col, len = (last - first + 1) * Columns;
        int s = ScreenBase + first * Columns, c = ColorBase + first * Columns;
        if (Peek(s + len - 1) != 0x20)
        {
            if (last - first + 1 >= MaxLinkRows) return;
            GrowLine(last);
            first = FirstRow(CursorRow); s = ScreenBase + first * Columns; c = ColorBase + first * Columns;
            len += Columns;
        }
        for (int i = len - 1; i > pos; i--) { Poke(s + i, Peek(s + i - 1)); Poke(c + i, Peek(c + i - 1)); }
        Poke(s + pos, 0x20);
        Poke(Insrt, Peek(Insrt) + 1);
    }

    void SetLowerCase(bool lower)
    {
        if (_kind == CbmKind.C64) Poke(0xD018, (Peek(0xD018) & ~2) | (lower ? 2 : 0));
        else Poke(0x9005, (Peek(0x9005) & ~2) | (lower ? 2 : 0));
    }

    /// <summary>Prints PETSCII text on the screen.</summary>
    void Print(string text) { foreach (char ch in text) ScreenOut(ch == '\n' ? (byte)13 : (byte)char.ToUpperInvariant(ch)); }

    // ------------------------------------------------------------------ keyboard

    /// <summary>The STOP key alone into 91h (7Fh = held, FFh = not), as the clock update does every interrupt.</summary>
    void StopKey()
    {
        var k = _host.Keyboard.Find("RunStop");
        if (k == null) return;
        int d = k.Bit >> 3, s = k.Bit & 7;
        bool held;
        if (_kind == CbmKind.C64) { Poke(0xDC00, ~(1 << d)); held = (Peek(0xDC01) & (1 << s)) == 0; Poke(0xDC00, 0x7F); }
        else { Poke(0x9120, ~(1 << d)); held = (Peek(0x9121) & (1 << s)) == 0; Poke(0x9120, 0xF7); }
        Poke(StopFlag, held ? 0x7F : 0xFF);
    }

    /// <summary>The keyboard scan: the matrix through the machine's ports, the key's PETSCII code into the buffer (0277h), the
    /// shift keys in 028Dh, the STOP key in 91h, the key number in C5h / CBh (64 = none).</summary>
    void ScanKeyboard()
    {
        var kb = _host.Keyboard;
        Span<byte> rows = stackalloc byte[8];
        for (int d = 0; d < 8; d++)
        {
            if (_kind == CbmKind.C64) { Poke(0xDC00, ~(1 << d)); rows[d] = (byte)~Peek(0xDC01); }
            else { Poke(0x9120, ~(1 << d)); rows[d] = (byte)~Peek(0x9121); }
        }
        if (_kind == CbmKind.C64) Poke(0xDC00, 0x7F); else Poke(0x9120, 0xF7);
        int flags = 0, key = 64;
        bool stop = false;
        for (int d = 0; d < 8; d++)
            for (int s = 0; s < 8; s++)
            {
                if ((rows[d] & (1 << s)) == 0) continue;
                var k = kb.ByBit(d * 8 + s);
                if (k == null) continue;
                switch (k.Name)
                {
                    case "LeftShift": case "RightShift": flags |= 1; continue;
                    case "Commodore": flags |= 2; continue;
                    case "Ctrl": flags |= 4; continue;
                    case "RunStop": stop = true; break;
                }
                // C64: the highest key number wins, as with the original KERNAL run as a black box (key combinations; joystick 1
                // up, which closes row 0 in every column, reads as "1", key 56, here but types nothing on the original: open, see
                // docs/cleanroom/COMMODORE.md); the VIC-20 keeps the first key found (unverified)
                if (key == 64 || _kind == CbmKind.C64) key = d * 8 + s;
            }
        // the key number programs read: drive line * 8 + sense line on both machines (the original VIC-20 KERNAL, run as a black box,
        // gives 11h for A: drive line 2, sense line 1)
        int num = key;
        Poke(StopFlag, stop ? 0x7F : 0xFF);
        int last = Peek(Lstx);
        Poke(Lstshf, Peek(Shflag));
        Poke(Shflag, flags);
        Poke(Sfdx, num);
        if ((flags & 3) == 3 && (Peek(Lstshf) & 3) != 3 && Peek(Mode) == 0) // SHIFT + C= switches the character set
        {
            bool lower = _kind == CbmKind.C64 ? (Peek(0xD018) & 2) != 0 : (Peek(0x9005) & 2) != 0;
            SetLowerCase(!lower);
        }
        if (key == 64) { Poke(Lstx, 64); return; }
        int code = Decode(_kind, kb.ByBit(key)!.Name, flags);
        if (num != last)
        {
            Poke(Lstx, num);
            Poke(Delay, 16);
            if (code >= 0) Enqueue((byte)code);
            return;
        }
        // held: repeat cursor keys, space and INST/DEL (028Ah = 80h: every key)
        bool repeats = Peek(Rptflg) == 0x80 || code is 17 or 145 or 29 or 157 or 32 or 20 or 148;
        if (!repeats || code < 0) return;
        int delay = Peek(Delay);
        if (delay > 0) { Poke(Delay, delay - 1); return; }
        int kount = Peek(Kount);
        if (kount > 0) { Poke(Kount, kount - 1); return; }
        Poke(Kount, 4);
        if (Peek(Ndx) == 0) Enqueue((byte)code);
    }

    void Enqueue(byte code)
    {
        int n = Peek(Ndx);
        if (n >= Math.Clamp((int)Peek(Xmax), 1, 10)) return;
        Poke(Keyd + n, code);
        Poke(Ndx, n + 1);
    }

    byte Dequeue()
    {
        int n = Peek(Ndx);
        if (n == 0) return 0;
        byte v = Peek(Keyd);
        for (int i = 0; i < n - 1; i++) Poke(Keyd + i, Peek(Keyd + i + 1));
        Poke(Ndx, n - 1);
        return v;
    }

    /// <summary>The C64's keyboard decode tables at their documented places (C64-wiki memory map: EB81h unshifted, EBC2h shifted,
    /// EC03h Commodore, EC78h control), 64 PETSCII codes by key number and FFh after them, made from the editor's own decoding.
    /// 64 Doctor reads the key under C5h / CBh through EB81h. The modifier keys hold their SHFLAG bit (01h, 02h, 04h) and keys without
    /// a code FFh. cbmtest --roms (KeyTablesOnOriginals) compares the four tables with the originals' bytes, read by the CPU on the
    /// original KERNAL; docs/cleanroom/COMMODORE.md records the result.</summary>
    void KeyTables()
    {
        var kb = CbmKeyboard.C64;
        (ushort At, int Flags)[] tables = [(0xEB81, 0), (0xEBC2, 1), (0xEC03, 2), (0xEC78, 4)];
        foreach (var (at, flags) in tables)
        {
            for (int n = 0; n < 64; n++)
            {
                var k = kb.ByBit(n);
                byte code = k == null ? (byte)0xFF : k.Name switch
                {
                    "LeftShift" or "RightShift" => (byte)1,
                    "Commodore" => (byte)2,
                    "Ctrl" => (byte)4,
                    _ => Decode(CbmKind.C64, k.Name, flags) is var c && c >= 0 ? (byte)c : (byte)0xFF,
                };
                Put((ushort)(at + n), code);
            }
            Put((ushort)(at + 64), 0xFF);
        }
    }

    /// <summary>A key's PETSCII code with SHIFT (1), C= (2) and CTRL (4); -1: the key gives no code. Unshifted and shifted, per the
    /// Programmer's Reference Guides' keyboard charts. With C= or CTRL, the codes the original KERNALs put in the keyboard buffer,
    /// run as black boxes (cbmtest --roms: "the keys with Commodore / Ctrl give the original's codes", each key held with the
    /// modifier while a BASIC loop runs, the buffer at 0277h read): C= gives the graphics on the letter keys' fronts, the C64's
    /// second eight colours on 1-8 (the VIC-20's shifted characters there), and the shifted code or a graphic on the other keys;
    /// CTRL gives the colours and RVS on the digits, the control codes on the C64's letters and on : @ £ ; = up-arrow and left-arrow,
    /// and nothing on the other keys (the VIC-20's letters too, but R, RVS ON). Several modifiers together: CTRL wins; SHIFT and
    /// C= together give the plain codes (the same black box).</summary>
    static int Decode(CbmKind kind, string key, int flags)
    {
        bool shift = (flags & 1) != 0, cbm = (flags & 2) != 0, ctrl = (flags & 4) != 0;
        if (shift && cbm && !ctrl) shift = cbm = false; // SHIFT and C= together (the character set switch) give the plain codes
        bool letter = key.Length == 1 && key[0] is >= 'A' and <= 'Z', digit = key.Length == 1 && key[0] is >= '0' and <= '9';
        if (ctrl)
        {
            if (digit) { int d = key[0] - '0'; return d switch { 0 => 146, 9 => 18, _ => ColorCodes[d - 1] }; }
            if (letter) return kind == CbmKind.C64 ? key[0] - '@' : key == "R" ? 18 : -1;
            return key switch
            {
                "LeftArrow" => 6,
                "Colon" when kind == CbmKind.C64 => 27,
                "At" when kind == CbmKind.C64 => 0,
                "Pound" when kind == CbmKind.C64 => 28,
                "Semicolon" when kind == CbmKind.C64 => 29,
                "UpArrow" when kind == CbmKind.C64 => 30,
                "Equals" when kind == CbmKind.C64 => 31,
                _ => -1,
            };
        }
        if (cbm)
        {
            if (letter) return CbmLetters[key[0] - 'A'];
            if (digit)
            {
                int d = key[0] - '0';
                if (d == 0) return '0';
                if (kind == CbmKind.C64) return d == 9 ? ')' : ColorCodes[d + 7];
                return "!\"#$%&'()"[d - 1];
            }
            return key switch
            {
                "Plus" => 0xA6, "Minus" => 0xDC, "At" => 0xA4, "Pound" => 0xA8, "Asterisk" => 0xDF, "Equals" => '=', "LeftArrow" => 0x5F,
                _ => Decode(kind, key, 1),
            };
        }
        if (letter) return shift ? key[0] + 0x80 : key[0];
        if (digit)
        {
            int d = key[0] - '0';
            if (shift) return d == 0 ? '0' : "!\"#$%&'()"[d - 1];
            return key[0];
        }
        return key switch
        {
            "Return" => shift ? (byte)141 : (byte)13,
            "Space" => shift ? (byte)160 : (byte)32,
            "Del" => shift ? (byte)148 : (byte)20,
            "Home" => shift ? (byte)147 : (byte)19,
            "CursorDown" => shift ? (byte)145 : (byte)17,
            "CursorRight" => shift ? (byte)157 : (byte)29,
            "F1" => shift ? (byte)137 : (byte)133,
            "F3" => shift ? (byte)138 : (byte)134,
            "F5" => shift ? (byte)139 : (byte)135,
            "F7" => shift ? (byte)140 : (byte)136,
            "RunStop" => shift ? (byte)131 : (byte)3,
            "LeftArrow" => (byte)95,
            "Pound" => shift ? (byte)169 : (byte)92,
            "UpArrow" => shift ? (byte)222 : (byte)94,
            "At" => shift ? (byte)186 : (byte)64,
            "Asterisk" => shift ? (byte)192 : (byte)42,
            "Plus" => shift ? (byte)219 : (byte)43,
            "Minus" => shift ? (byte)221 : (byte)45,
            "Colon" => shift ? (byte)91 : (byte)58,
            "Semicolon" => shift ? (byte)93 : (byte)59,
            "Equals" => (byte)61,
            "Comma" => shift ? (byte)60 : (byte)44,
            "Period" => shift ? (byte)62 : (byte)46,
            "Slash" => shift ? (byte)63 : (byte)47,
            _ => -1,
        };
    }

    // C= with A-Z (both originals, black box)
    static readonly byte[] CbmLetters = [0xB0, 0xBF, 0xBC, 0xAC, 0xB1, 0xBB, 0xA5, 0xB4, 0xA2, 0xB5, 0xA1, 0xB6, 0xA7, 0xAA, 0xB9, 0xAF, 0xAB, 0xB2, 0xAE, 0xA3, 0xB8, 0xBE, 0xB3, 0xBD, 0xB7, 0xAD];

    // ------------------------------------------------------------------ line input

    /// <summary>Processes typed keys like the screen editor; true when RETURN ended a line (then in <see cref="_lineBuf"/>). With
    /// <paramref name="fromRow"/>: the line is taken from that row and column on when RETURN is pressed on the logical line holding
    /// it (CHRIN's input starts where the cursor was), else from the line's start.</summary>
    bool EditorPoll(int fromRow = -1, int fromCol = 0)
    {
        Poke(Blnsw, 0);
        while (Peek(Ndx) > 0)
        {
            byte k = Dequeue();
            if (k is 13 or 141)
            {
                CursorOff();
                Poke(Blnsw, 1);
                int row = CursorRow, first = FirstRow(row), last = LastRow(row);
                int s = ScreenBase + first * Columns, len = (last - first + 1) * Columns;
                while (len > 0 && (Peek(s + len - 1) & 0x7F) == 0x20) len--;
                int from = fromRow >= first && fromRow <= last ? Math.Min(len, (fromRow - first) * Columns + fromCol) : 0;
                _lineLen = Math.Min(len - from, _lineBuf.Length);
                for (int i = 0; i < _lineLen; i++) _lineBuf[i] = FromScreenCode(Peek(s + from + i));
                Poke(Qtsw, 0); Poke(Insrt, 0); Poke(Rvs, 0);
                NewLine(row);
                return true;
            }
            ScreenOut(k);
        }
        return false;
    }

    // ------------------------------------------------------------------ CHRIN / GETIN / CHROUT and logical files

    void Chrin()
    {
        var c = _host.Cpu;
        int dev = Peek(Dfltn);
        if (dev == 0)
        {
            if (_linePos < 0)
            {
                // the line input runs with interrupts enabled (cursor blink, keyboard scan): the originals, run as a black box, return
                // from the CHRIN that took a line with I clear even when it was called with I set, and from the ones that hand out the
                // rest of the line with I as it was; VICMon calls CHRIN from its BRK entry
                c.P &= unchecked((byte)~Mos6502Core.Mos6502.FlagI);
                // the input starts where the cursor is (LXSP C9h / CAh: the cursor's row and column at the start of input, as the
                // Programmer's Reference Guides' memory maps name them): the originals, as a black box, hand out "B" and RETURN for a
                // line "AB" whose "A" was printed before the CHRIN
                if (_linePos == -1) { Poke(Lxsp, CursorRow); Poke(Lxsp + 1, CursorCol); _linePos = -2; }
                if (!EditorPoll(Peek(Lxsp), Peek(Lxsp + 1))) { Wait(); return; }
                _linePos = 0;
            }
            if (_linePos < _lineLen) c.A = _lineBuf[_linePos++];
            else
            {
                // the RETURN that ends the line comes back with V set on both originals (black box: P 74h after SEI, JSR FFCF);
                // nothing here shows what sets it, so only this case is matched (unverified for others)
                c.A = 13;
                _linePos = -1;
                c.P |= Mos6502Core.Mos6502.FlagV;
            }
        }
        else if (dev == 3) c.A = 13;
        else c.A = ChannelRead();
        SetNz(c.A);
        Done(false);
    }

    void Getin()
    {
        var c = _host.Cpu;
        if (Peek(Dfltn) == 0) c.A = Dequeue();
        else if (Peek(Dfltn) == 3) c.A = 13;
        else c.A = ChannelRead();
        SetNz(c.A);
        Done(false);
    }

    void Chrout(byte v)
    {
        int dev = Peek(Dflto);
        if (dev == 3) ScreenOut(v);
        else if (dev >= 8) ChannelWrite(v);
    }

    // open files: slots parallel to the KERNAL's tables at 0259h (logical), 0263h (device), 026Dh (secondary)
    const int MaxFiles = 10;
    readonly byte[] _fileMode = new byte[MaxFiles]; // 0 none, 1 read, 2 write, 3 command channel
    readonly byte[] _fileName = new byte[MaxFiles * 20];
    readonly int[] _filePos = new int[MaxFiles];
    [StateSized] byte[] _writeData = [];
    int _writeSlot = -1;
    [NonState] readonly byte[]?[] _readCache = new byte[]?[MaxFiles];

    int SlotOf(int la)
    {
        int n = Peek(Ldtnd);
        for (int i = 0; i < n; i++) if (Peek(Lat + i) == la) return i;
        return -1;
    }

    int OpenFile()
    {
        int la = Peek(La), fa = Peek(Fa), sa = Peek(Sa);
        if (SlotOf(la) >= 0) return 2;
        int n = Peek(Ldtnd);
        if (n >= MaxFiles) return 1;
        Poke(Lat + n, la); Poke(Fat + n, fa); Poke(Sat + n, sa | 0x60);
        Poke(Ldtnd, n + 1);
        Poke(Status, 0);
        string name = FileName();
        _fileMode[n] = 0; _filePos[n] = 0; _readCache[n] = null;
        var nb = Petscii.FromText(name);
        Array.Clear(_fileName, n * 20, 20);
        Array.Copy(nb, 0, _fileName, n * 20, Math.Min(nb.Length, 20));
        if (fa < 8) return 0;
        if (_host.Directory(fa) == null) { Poke(Ldtnd, n); return 5; }
        if (sa == 15) { _fileMode[n] = 3; if (name.Length > 0) _host.DriveCommand(fa, name); return 0; }
        bool write = name.Contains(",W", StringComparison.OrdinalIgnoreCase) || sa == 1;
        if (write) { _fileMode[n] = 2; _writeSlot = n; _writeData = []; return 0; }
        _fileMode[n] = 1;
        return 0;
    }

    static string CleanName(string name)
    {
        int colon = name.IndexOf(':');
        if (colon >= 0 && colon <= 2) name = name[(colon + 1)..];
        int comma = name.IndexOf(',');
        return comma >= 0 ? name[..comma] : name;
    }

    byte[] ReadData(int slot)
    {
        if (_readCache[slot] is { } d) return d;
        int fa = Peek(Fat + slot);
        string name = Petscii.ToText(_fileName.AsSpan(slot * 20, 20));
        if (name.StartsWith('$')) return _readCache[slot] = _host.Directory(fa) ?? [];
        var p = _host.LoadFile(fa, CleanName(name), out _);
        if (p == null) return _readCache[slot] = [];
        var raw = new byte[p.Data.Length + 2];
        raw[0] = (byte)p.LoadAddress; raw[1] = (byte)(p.LoadAddress >> 8);
        p.Data.CopyTo(raw, 2);
        return _readCache[slot] = raw;
    }

    int CurrentSlot(int dev, bool input)
    {
        int la = input ? _inLa : _outLa;
        int s = SlotOf(la);
        return s >= 0 && Peek(Fat + s) == dev ? s : -1;
    }

    int _inLa = -1, _outLa = -1;

    byte ChannelRead()
    {
        int slot = CurrentSlot(Peek(Dfltn), true);
        if (slot < 0) { Poke(Status, 0x42); return 13; }
        if (_fileMode[slot] == 3)
        {
            string st = _host.DriveStatus(Peek(Fat + slot)) + "\r";
            int p = _filePos[slot];
            if (p >= st.Length) { _filePos[slot] = 0; p = 0; }
            _filePos[slot] = p + 1;
            if (p + 1 >= st.Length) { Poke(Status, Peek(Status) | 0x40); _filePos[slot] = 0; }
            return (byte)st[p];
        }
        var d = ReadData(slot);
        int pos = _filePos[slot];
        if (pos >= d.Length) { Poke(Status, Peek(Status) | 0x42); return 13; }
        _filePos[slot] = pos + 1;
        if (pos + 1 >= d.Length) Poke(Status, Peek(Status) | 0x40);
        return d[pos];
    }

    void ChannelWrite(byte v)
    {
        int slot = CurrentSlot(Peek(Dflto), false);
        if (slot < 0) return;
        if (_fileMode[slot] == 3) { _busOut.Add(v); if (v == 13) { _host.DriveCommand(Peek(Fat + slot), Petscii.ToText(_busOut.ToArray())); _busOut.Clear(); } return; }
        if (_fileMode[slot] != 2) return;
        if (_writeData.Length <= _filePos[slot]) Array.Resize(ref _writeData, Math.Max(256, _writeData.Length * 2));
        _writeData[_filePos[slot]++] = v;
    }

    void CloseFile(int la)
    {
        int slot = SlotOf(la);
        if (slot < 0) return;
        int fa = Peek(Fat + slot);
        if (_fileMode[slot] == 2 && slot == _writeSlot && _filePos[slot] >= 2)
        {
            string name = CleanName(Petscii.ToText(_fileName.AsSpan(slot * 20, 20)));
            _host.SaveFile(fa, name, (ushort)(_writeData[0] | _writeData[1] << 8), _writeData.AsSpan(2, _filePos[slot] - 2).ToArray());
            _writeData = [];
            _writeSlot = -1;
        }
        // close the gap in the tables
        int n = Peek(Ldtnd);
        for (int i = slot; i < n - 1; i++)
        {
            Poke(Lat + i, Peek(Lat + i + 1)); Poke(Fat + i, Peek(Fat + i + 1)); Poke(Sat + i, Peek(Sat + i + 1));
            _fileMode[i] = _fileMode[i + 1]; _filePos[i] = _filePos[i + 1]; _readCache[i] = _readCache[i + 1];
            Array.Copy(_fileName, (i + 1) * 20, _fileName, i * 20, 20);
            if (_writeSlot == i + 1) _writeSlot = i;
        }
        _fileMode[n - 1] = 0; _readCache[n - 1] = null;
        Poke(Ldtnd, n - 1);
        if (la == _inLa) { _inLa = -1; Poke(Dfltn, 0); }
        if (la == _outLa) { _outLa = -1; Poke(Dflto, 3); }
    }

    int Chkin(int la)
    {
        int slot = SlotOf(la);
        if (slot < 0) return 3; // FILE NOT OPEN
        int fa = Peek(Fat + slot);
        if (fa is 3 or 4) return 6; // NOT INPUT FILE
        _inLa = la;
        Poke(Dfltn, fa);
        return 0;
    }

    int Chkout(int la)
    {
        int slot = SlotOf(la);
        if (slot < 0) return 3;
        int fa = Peek(Fat + slot);
        if (fa == 0) return 7; // NOT OUTPUT FILE
        _outLa = la;
        Poke(Dflto, fa);
        return 0;
    }
}
