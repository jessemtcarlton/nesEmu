using NesCore;
using NesCore.Systems;

namespace MsxCore;

// The console: the keyboard scan and its buffer (KEYBUF, PUTPNT / GETPNT, NEWKEY / OLDKEY), CHGET / CHSNS / INLIN, and CHPUT's
// text output on SCREEN 0 and 1 with its control codes and escape sequences (MSX Technical Handbook, "screen editor").
public sealed partial class MsxBios
{
    /// <summary>Frames the current key has been held (auto-repeat).</summary>
    int _keyHeld;
    /// <summary>CHPUT's escape sequence in progress: 0 none, 1 after ESC, 2 / 3 ESC Y row / column, 4 skipping one byte.</summary>
    int _esc, _escRow;
    /// <summary>CHPUT's graphics-character prefix (01h) was seen.</summary>
    bool _graphPrefix;
    /// <summary>INLIN's line so far.</summary>
    int _lineLength;

    // ------------------------------------------------------------------ the keyboard

    void ScanKeyboard()
    {
        var kb = MsxKeyboard.For(_m.Region);
        _m.NoteInputRead();
        bool shift = (_m.Keys[6] & 0x01) != 0, ctrl = (_m.Keys[6] & 0x02) != 0;
        bool anyNew = false;
        int newest = -1;
        for (int row = 0; row < MsxKeyboard.Rows; row++)
        {
            byte now = (byte)~_m.Keys[row];
            byte old = Peek(Newkey + row);
            Poke(Oldkey + row, old);
            Poke(Newkey + row, now);
            int pressed = old & ~now & 0xFF;
            for (int b = 0; b < 8; b++)
            {
                if ((pressed & (1 << b)) == 0) continue;
                anyNew = true;
                newest = row * 8 + b;
                KeyDown(kb, row * 8 + b, shift, ctrl);
            }
        }
        // auto-repeat of the last key pressed: after about 0.6 s, every 3 interrupts
        if (anyNew) { _keyHeld = 0; Poke(Repcnt, (byte)newest); }
        else
        {
            int held = Peek(Repcnt);
            if (held < MsxKeyboard.Rows * 8 && (_m.Keys[held >> 3] & (1 << (held & 7))) != 0)
            {
                if (++_keyHeld >= 36 && (_keyHeld - 36) % 3 == 0) KeyDown(kb, held, shift, ctrl);
            }
            else _keyHeld = 0;
        }
    }

    void KeyDown(InputKeyboard kb, int bit, bool shift, bool ctrl)
    {
        switch (bit)
        {
            case MsxKeyboard.Caps:
                Poke(Capst, (byte)(Peek(Capst) == 0 ? 0xFF : 0));
                _m.Out(0xAB, (byte)(Peek(Capst) != 0 ? 0x0C : 0x0D));
                return;
            case MsxKeyboard.Stop:
                Poke(Intflg, (byte)(ctrl ? 3 : 4));
                return;
            case MsxKeyboard.Shift or MsxKeyboard.Ctrl or MsxKeyboard.Graph or MsxKeyboard.Code:
                return;
        }
        int code = bit switch
        {
            7 * 8 + 7 => 0x0D, 7 * 8 + 5 => 0x08, 7 * 8 + 3 => 0x09, 7 * 8 + 2 => 0x1B, 7 * 8 + 6 => 0x18,
            8 * 8 + 0 => 0x20, 8 * 8 + 1 => shift ? 0x0C : 0x0B, 8 * 8 + 2 => 0x12, 8 * 8 + 3 => 0x7F,
            MsxKeyboard.Left => 0x1D, MsxKeyboard.Up => 0x1E, MsxKeyboard.Down => 0x1F, MsxKeyboard.Right => 0x1C,
            _ => -1,
        };
        if (code < 0 && kb.ByBit(bit) is { } key)
        {
            string s = shift && key.ShiftChars.Length > 0 ? key.ShiftChars : key.Chars;
            if (s.Length > 0)
            {
                char c = s[0];
                if (char.IsAsciiLetter(c))
                {
                    bool upper = shift ^ (Peek(Capst) != 0);
                    c = upper ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c);
                    if (ctrl) c = (char)(char.ToUpperInvariant(c) - '@');
                }
                code = c == '¥' ? 0x5C : c < 256 ? c : -1;
            }
            else if (key.Name.StartsWith('F') && key.Name.Length <= 3 && int.TryParse(key.Name.AsSpan(1), out int fk))
            {
                // a function key types its string (FNKSTR, 16 bytes each; F6-F10 with SHIFT)
                int n = fk - 1 + (shift ? 5 : 0);
                for (int i = 0; i < 16; i++)
                {
                    byte ch = Peek(Fnkstr + n * 16 + i);
                    if (ch == 0) break;
                    PutKey(ch);
                }
                return;
            }
        }
        if (code >= 0) PutKey((byte)code);
    }

    void PutKey(byte c)
    {
        int put = PeekW(Putpnt), get = PeekW(Getpnt);
        int next = put + 1 >= KeybufEnd ? Keybuf : put + 1;
        if (next == get) return; // full
        Poke(put, c);
        PokeW(Putpnt, next);
    }

    internal bool KeyWaiting => PeekW(Putpnt) != PeekW(Getpnt);

    internal byte TakeKey()
    {
        int get = PeekW(Getpnt);
        byte c = Peek(get);
        PokeW(Getpnt, get + 1 >= KeybufEnd ? Keybuf : get + 1);
        return c;
    }

    /// <summary>CHSNS (009Ch): Z when no key is waiting.</summary>
    void Chsns()
    {
        bool any = KeyWaiting;
        SetZero(!any);
        if (any) Cpu.A = Peek(PeekW(Getpnt));
    }

    /// <summary>CHGET (009Fh): the next key, waiting for one (interrupts on, as the key scan needs them).</summary>
    void Chget()
    {
        if (!KeyWaiting)
        {
            Cpu.PC = (ushort)_waitKey;
            return;
        }
        Cpu.A = TakeKey();
    }

    /// <summary>PINLIN / INLIN / QINLIN (00AEh-00B4h): a line typed into BUF (F55Eh), ended by RETURN (HL = F55Dh, carry clear)
    /// or STOP (carry set).</summary>
    void Pinlin()
    {
        const int Buf = 0xF55E;
        while (KeyWaiting)
        {
            byte c = TakeKey();
            if (c == 0x0D)
            {
                Poke(Buf + _lineLength, 0);
                _lineLength = 0;
                Cpu.HL = Buf - 1;
                SetCarry(false);
                Cpu.A = 0x0D;
                PutChar(0x0D); PutChar(0x0A);
                return;
            }
            if (c == 0x03) { _lineLength = 0; SetCarry(true); return; }
            if (c == 0x08) { if (_lineLength > 0) { _lineLength--; PutChar(0x08); PutChar(0x20); PutChar(0x08); } continue; }
            if (c < 0x20 || _lineLength >= 255) continue;
            Poke(Buf + _lineLength++, c);
            PutChar(c);
        }
        if (Peek(Intflg) is 3 or 4) { Poke(Intflg, 0); _lineLength = 0; SetCarry(true); return; }
        // wait for more keys and come back here (the interrupt fills the buffer)
        Cpu.PC = (ushort)_waitLine;
    }

    // ------------------------------------------------------------------ the text screen

    bool TextMode => Peek(Scrmod) <= 1;
    int ScreenWidth => Peek(Scrmod) == 1 ? 32 : Msx2 && Peek(Linlen) > 40 ? 80 : 40;
    int NameTable => PeekW(Peek(Scrmod) == 1 ? T32nam : Txtnam);
    int Margin => Math.Max(0, (ScreenWidth - Peek(Linlen)) / 2);
    int LineWidth => Math.Clamp((int)Peek(Linlen), 1, ScreenWidth);
    int Rows => Math.Clamp((int)Peek(Crtcnt), 1, 24);

    int CellAddress(int x, int y) => NameTable + (y - 1) * ScreenWidth + Margin + (x - 1);

    /// <summary>CHPUT (00A2h): prints A on the text screen.</summary>
    void Chput()
    {
        if (!TextMode) return;
        PutChar(Cpu.A);
        Cost(300);
    }

    internal void PutChar(byte c)
    {
        int x = Peek(Csrx), y = Peek(Csry);
        if (_esc != 0) { Escape(c); return; }
        if (_graphPrefix) { _graphPrefix = false; Store(ref x, ref y, (byte)(c - 0x40)); return; }
        switch (c)
        {
            case 0x01: _graphPrefix = true; return;
            case 0x07: return;
            case 0x08: if (x > 1) x--; else if (y > 1) { y--; x = LineWidth; } break;
            case 0x09: do { Store(ref x, ref y, 0x20); x = Peek(Csrx); y = Peek(Csry); } while ((x - 1) % 8 != 0); return;
            case 0x0A: if (++y > Rows) { Scroll(); y = Rows; } break;
            case 0x0B: x = 1; y = 1; break;
            case 0x0C: ClearText(); x = 1; y = 1; break;
            case 0x0D: x = 1; break;
            case 0x1B: _esc = 1; return;
            case 0x1C: if (x < LineWidth) x++; break;
            case 0x1D: if (x > 1) x--; break;
            case 0x1E: if (y > 1) y--; break;
            case 0x1F: if (y < Rows) y++; break;
            default:
                if (c < 0x20) return;
                Store(ref x, ref y, c);
                return;
        }
        Poke(Csrx, (byte)x); Poke(Csry, (byte)y);
    }

    void Store(ref int x, ref int y, byte c)
    {
        VramAddress(CellAddress(x, y), true);
        _m.Out(0x98, c);
        if (++x > LineWidth)
        {
            x = 1;
            if (++y > Rows) { Scroll(); y = Rows; }
        }
        Poke(Csrx, (byte)x); Poke(Csry, (byte)y);
    }

    void Escape(byte c)
    {
        int x = Peek(Csrx), y = Peek(Csry);
        switch (_esc)
        {
            case 1:
                _esc = 0;
                switch ((char)c)
                {
                    case 'Y': _esc = 2; return;
                    case 'x': case 'y': _esc = 4; return;
                    case 'A': if (y > 1) y--; break;
                    case 'B': if (y < Rows) y++; break;
                    case 'C': if (x < LineWidth) x++; break;
                    case 'D': if (x > 1) x--; break;
                    case 'H': x = 1; y = 1; break;
                    case 'E': case 'j': ClearText(); x = 1; y = 1; break;
                    case 'K': for (int i = x; i <= LineWidth; i++) { VramAddress(CellAddress(i, y), true); _m.Out(0x98, 0x20); } break;
                    case 'J':
                        for (int yy = y; yy <= Rows; yy++)
                            for (int i = yy == y ? x : 1; i <= LineWidth; i++) { VramAddress(CellAddress(i, yy), true); _m.Out(0x98, 0x20); }
                        break;
                    case 'l': for (int i = 1; i <= LineWidth; i++) { VramAddress(CellAddress(i, y), true); _m.Out(0x98, 0x20); } break;
                }
                break;
            case 2: _escRow = c - 0x1F; _esc = 3; return;
            case 3:
                _esc = 0;
                y = Math.Clamp(_escRow, 1, Rows);
                x = Math.Clamp(c - 0x1F, 1, LineWidth);
                break;
            default: _esc = 0; return;
        }
        Poke(Csrx, (byte)x); Poke(Csry, (byte)y);
    }

    void ClearText()
    {
        if (!TextMode) return;
        VramFill(NameTable, ScreenWidth * 24, 0x20);
    }

    void Scroll()
    {
        int w = ScreenWidth, n = NameTable;
        var buf = new byte[w * 24];
        VramAddress(n, false);
        for (int i = 0; i < buf.Length; i++) buf[i] = _m.In(0x98);
        VramAddress(n, true);
        for (int i = w; i < w * Rows; i++) _m.Out(0x98, buf[i]);
        for (int i = 0; i < w; i++) _m.Out(0x98, 0x20);
    }

    /// <summary>CLS (00C3h): clears the screen of the current mode (Z must be set, as BASIC calls it; not checked).</summary>
    void Cls()
    {
        int mode = Peek(Scrmod);
        if (mode <= 1) { ClearText(); Poke(Csrx, 1); Poke(Csry, 1); return; }
        if (mode is 2 or 4) { VramFill(PeekW(Grpnam + 2), 0x1800, TextColour); VramFill(PeekW(Grpnam + 4), 0x1800, 0); return; }
        if (mode == 3) { VramFill(PeekW(Mltnam + 4), 0x600, (byte)(Peek(Bakclr) * 0x11)); return; }
        byte b = Peek(Bakclr);
        byte fill = mode switch { 5 or 7 => (byte)((b & 15) * 0x11), 6 => (byte)((b & 3) * 0x55), _ => b };
        VramFill(0, mode >= 7 ? 0xD400 : 0x6A00, fill);
    }

    /// <summary>POSIT (00C6h): the cursor to column H, row L.</summary>
    void Posit() { Poke(Csrx, Cpu.H); Poke(Csry, Cpu.L); }

    void Erafnk() => Poke(Cnsdfg, 0);
    void Dspfnk() => Poke(Cnsdfg, 0xFF);

    /// <summary>TOTEXT (00D2h): back to the text mode of before when the screen is a graphics mode.</summary>
    void Totext()
    {
        if (Peek(Scrmod) <= 1) return;
        if (Peek(Oldscr) == 1) Init32(); else Initxt();
    }

    void Beep() => Cost(30000);

    // ------------------------------------------------------------------ without BASIC

    [NonState] int _waitLine;

    /// <summary>The machine has nothing to run (no cartridge took over, no disk, no tape program): a screen saying so, and the
    /// cassette's first machine-code program started when there is one (what BLOAD"CAS:",R would do).</summary>
    void NoBasicScreen()
    {
        Initxt();
        Print("BeamRacer MSX" + (Msx2 ? "2" : "") + " BIOS\r\n\r\n");
        if (_basicCart) Print("This cartridge is a BASIC program.\r\n");
        if (TryStartTape()) return;
        Print("There is no BASIC interpreter built in.\r\n");
        Print("Insert a cartridge, a disk or a tape\r\nwith a machine-code program.\r\n");
        Cpu.PC = (ushort)_idle;
        Cpu.Iff1 = Cpu.Iff2 = true;
    }

    void Print(string s)
    {
        foreach (char c in s) PutChar((byte)c);
    }
}
