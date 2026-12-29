namespace AtariCore;

/// <summary>
/// ANTIC (C012296), the display processor of the 5200 and the 8-bit computers, from the Altirra Hardware Reference Manual
/// (chapter 4) and De Re Atari: the display list (blank lines, jumps, jump and wait for vertical blank, LMS, the fourteen
/// playfield modes, DLIs), fine horizontal and vertical scrolling, the three playfield widths, character modes with CHBASE /
/// CHACTL (inversion, blanking, reflection, mode 3's descenders), player / missile DMA for the GTIA, the per-line DMA cycles
/// that halt the CPU (missiles at cycle 0, the display list at 1, players at 2-5, LMS / jump addresses at 6-7, refresh from
/// 25 every 4 cycles, playfield and character data at the documented starts and rates, nothing at cycle 106 or later), the
/// VBI at line 248 and DLIs on the last line of a mode line (NMIST / NMIEN / NMIRES), WSYNC and VCOUNT.
/// <para>A line's DMA and playfield are worked out at its cycle 0 (<see cref="BeginLine"/>) into <see cref="Busy"/> and
/// <see cref="Pf"/>; register writes later in the line take effect on the next one (the documented mid-line effects of
/// DMACTL, HSCROL and CHBASE are not modelled).</para>
/// </summary>
public sealed partial class Antic
{
    public const int Cycles = 114, Clocks = 228, FirstLine = 8, VblankLine = 248;

    public byte Dmactl, Chactl, Hscrol, Vscrol, Pmbase, Chbase, Nmien, Nmist = 0x1F;
    public ushort Dlist, MemScan;
    /// <summary>The instruction register, the row counter of the mode line and its last row; the scroll bit of the last mode
    /// line; the display list stopped by JVB until vertical blank; the mode line has its first row now.</summary>
    public byte Ir;
    public int Row, LastRow;
    public bool InModeLine, PrevVscroll, WaitVbl, FirstRow, DliThisLine;
    public readonly byte[] LineBuffer = new byte[48];
    /// <summary>The cycles of the current line ANTIC takes from the CPU.</summary>
    public readonly bool[] Busy = new bool[Cycles];
    /// <summary>The playfield of the current line by colour clock (0-227): 0 background, 1-4 PF0-PF3; on a hi-res line
    /// (<see cref="Hires"/>) 0 outside the playfield and 10h | the two pixel bits inside it.</summary>
    public readonly byte[] Pf = new byte[Clocks];
    public bool Hires;
    /// <summary>The players' and missiles' DMA bytes of this line (players 0-3, then the missiles), valid when fetched.</summary>
    public readonly byte[] PmData = new byte[5];
    public bool PlayerDma, MissileDma;

    [NesCore.NonState] Func<int, byte> _read = _ => 0;
    [NesCore.NonState] readonly byte[] _src = new byte[Clocks * 2];

    public void Attach(Func<int, byte> read) => _read = read;

    public void PowerOn()
    {
        Dmactl = Chactl = Hscrol = Vscrol = Pmbase = Chbase = Nmien = 0;
        Nmist = 0x1F;
        Dlist = MemScan = 0;
        Ir = 0;
        Row = LastRow = 0;
        InModeLine = PrevVscroll = WaitVbl = FirstRow = DliThisLine = false;
        Array.Clear(LineBuffer); Array.Clear(Busy); Array.Clear(Pf); Array.Clear(PmData);
        Hires = PlayerDma = MissileDma = false;
    }

    /// <summary>The reset line (XL/XE Reset, power on): NMIEN and DMACTL cleared.</summary>
    public void Reset()
    {
        Nmien = 0;
        Dmactl = 0;
    }

    public void Write(int reg, byte v)
    {
        switch (reg & 0x0F)
        {
            case 0: Dmactl = (byte)(v & 0x3F); break;
            case 1: Chactl = (byte)(v & 7); break;
            case 2: Dlist = (ushort)((Dlist & 0xFF00) | v); break;
            case 3: Dlist = (ushort)((Dlist & 0x00FF) | v << 8); break;
            case 4: Hscrol = (byte)(v & 0x0F); break;
            case 5: Vscrol = (byte)(v & 0x0F); break;
            case 7: Pmbase = v; break;
            case 9: Chbase = v; break;
            case 0x0E: Nmien = (byte)(v & 0xC0); break;
            case 0x0F: Nmist = 0x1F; break; // NMIRES
            default: break; // WSYNC (0Ah) is the machine's
        }
    }

    public byte Read(int reg, int line, int cycle, int lines) => (reg & 0x0F) switch
    {
        0x0B => (byte)((cycle >= 111 ? (line + 1) % lines : line) >> 1),
        0x0C => 0, // PENH
        0x0D => 0xFF, // PENV
        0x0F => (byte)(Nmist | 0x1F),
        _ => 0xFF,
    };

    static int Height(int mode) => mode switch
    {
        2 => 8, 3 => 10, 4 => 8, 5 => 16, 6 => 8, 7 => 16, 8 => 8, 9 => 4, 0xA => 4, 0xB => 2, 0xC => 1, 0xD => 2, _ => 1,
    };

    /// <summary>Bytes a mode fetches across a normal-width line.</summary>
    static int NormalBytes(int mode) => mode switch { 2 or 3 or 4 or 5 or 0xD or 0xE or 0xF => 40, 6 or 7 or 0xA or 0xB or 0xC => 20, _ => 10 };

    /// <summary>Works out line <paramref name="line"/>'s DMA and playfield: called at its cycle 0. Returns whether a DLI fires
    /// on this line (at cycle 8).</summary>
    public bool BeginLine(int line, bool[] gtiaWantsPm)
    {
        Array.Clear(Busy);
        DliThisLine = false;
        PlayerDma = MissileDma = false;
        Hires = false;
        bool visible = line >= FirstLine && line < VblankLine;
        if (line == FirstLine) { WaitVbl = false; InModeLine = false; }
        if (visible && (Dmactl & 0x0C) != 0)
        {
            // missiles at cycle 0, players at 2-5 (missile DMA is on whenever player DMA is)
            MissileDma = true;
            Busy[0] = true;
            bool one = (Dmactl & 0x10) != 0;
            int baseAddr = one ? (Pmbase & 0xF8) << 8 : (Pmbase & 0xFC) << 8;
            int y = one ? line : line >> 1;
            PmData[4] = _read(baseAddr + (one ? 0x300 : 0x180) + y);
            if ((Dmactl & 0x08) != 0)
            {
                PlayerDma = true;
                for (int p = 0; p < 4; p++)
                {
                    Busy[2 + p] = true;
                    PmData[p] = _read(baseAddr + (one ? 0x400 + p * 0x100 : 0x200 + p * 0x80) + y);
                }
            }
        }
        if (visible)
        {
            if (!InModeLine) StartModeLine();
            DrawModeLine();
            DliThisLine = (Ir & 0x80) != 0 && Row == LastRow;
            // the next row
            if (Row == LastRow) InModeLine = false;
            else { Row = (Row + 1) & 0x0F; FirstRow = false; }
        }
        else Array.Clear(Pf);
        Refresh();
        return DliThisLine;
    }

    void StartModeLine()
    {
        InModeLine = true;
        FirstRow = true;
        if (!WaitVbl && (Dmactl & 0x20) != 0)
        {
            Ir = Fetch();
            Busy[1] = true;
            int m = Ir & 0x0F;
            if (m == 1)
            {
                int lo = Fetch(), hi = Fetch();
                Busy[6] = Busy[7] = true;
                Dlist = (ushort)(lo | hi << 8);
                if ((Ir & 0x40) != 0) WaitVbl = true;
            }
            else if (m != 0 && (Ir & 0x40) != 0)
            {
                int lo = Fetch(), hi = Fetch();
                Busy[6] = Busy[7] = true;
                MemScan = (ushort)(lo | hi << 8);
            }
        }
        else if (WaitVbl) Ir = (byte)(Ir & 0x80 | 0x41);
        int mode = Ir & 0x0F;
        bool vs = mode >= 2 && (Ir & 0x20) != 0;
        int height = mode == 0 ? ((Ir >> 4) & 7) + 1 : mode == 1 ? 1 : Height(mode);
        Row = vs && !PrevVscroll ? Vscrol : 0;
        LastRow = !vs && PrevVscroll ? Vscrol : (height - 1) & 0x0F;
        if (mode == 1 && WaitVbl) LastRow = Row; // JVB: one line at a time until vertical blank
        PrevVscroll = vs;
    }

    byte Fetch()
    {
        byte v = _read(Dlist);
        Dlist = (ushort)((Dlist & 0xFC00) | ((Dlist + 1) & 0x03FF));
        return v;
    }

    void Refresh()
    {
        int pending = 0;
        for (int i = 0, c = 25; i < 9; i++, c += 4)
        {
            if (!Busy[c]) { Busy[c] = true; continue; }
            pending++;
            for (int k = c + 1; k < 106 && pending > 0; k++)
                if (!Busy[k] && (k - 25) % 4 != 0) { Busy[k] = true; pending = 0; }
            pending = 0;
        }
    }

    void DrawModeLine()
    {
        Array.Clear(Pf);
        int mode = Ir & 0x0F;
        if (mode < 2) return;
        int width = Dmactl & 3;
        if (width == 0) return;
        bool hs = (Ir & 0x10) != 0;
        int fetchWidth = hs && width < 3 ? width + 1 : width;
        int nb = NormalBytes(mode);
        int bytes = fetchWidth switch { 1 => nb * 4 / 5, 2 => nb, _ => nb * 6 / 5 };
        int clocksPerByte = 160 / nb;
        bool character = mode <= 7;
        int delay = hs ? Hscrol >> 1 : 0;
        int start = character ? fetchWidth switch { 1 => 26, 2 => 18, _ => 10 } : fetchWidth switch { 1 => 28, 2 => 20, _ => 12 };
        int step = clocksPerByte / 2;
        if (FirstRow)
        {
            for (int i = 0; i < bytes; i++)
            {
                int c = start + delay + i * step;
                LineBuffer[i] = _read((MemScan & 0xF000) | ((MemScan + i) & 0x0FFF));
                if (c < 106) Busy[c] = true;
            }
            MemScan = (ushort)((MemScan & 0xF000) | ((MemScan + bytes) & 0x0FFF));
        }
        Hires = mode is 2 or 3 or 0xF;
        // the data of this row, by colour clock from the fetch start, into _src
        int len = bytes * clocksPerByte;
        if (character) CharacterRow(mode, bytes, start + delay, step);
        else MapRow(mode, bytes);
        // place it: the fetch window starts at colour clock 20h / 30h / 40h, shifted right by HSCROL
        int fetchStart = fetchWidth switch { 1 => 0x40, 2 => 0x30, _ => 0x20 };
        int winStart = width switch { 1 => 0x40, 2 => 0x30, _ => 0x2C }, winEnd = width switch { 1 => 0xC0, 2 => 0xD0, _ => 0xDE };
        int shift = hs ? Hscrol : 0;
        for (int x = winStart; x < winEnd; x++)
        {
            int k = x - fetchStart - shift;
            byte v = k >= 0 && k < len ? _src[k] : (byte)0;
            Pf[x] = Hires ? (byte)(0x10 | v) : v;
        }
    }

    void CharacterRow(int mode, int bytes, int firstCycle, int step)
    {
        int row = Row;
        bool reflect = (Chactl & 4) != 0;
        bool wide = mode is 6 or 7;
        int baseAddr = wide ? (Chbase & 0xFE) << 8 : (Chbase & 0xFC) << 8;
        int clocks = wide ? 8 : 4;
        for (int i = 0; i < bytes; i++)
        {
            int c = firstCycle + i * step + 3;
            if (c < 106) Busy[c] = true;
            byte name = LineBuffer[i];
            int r = row;
            if (mode is 5 or 7) r = row >> 1;
            r &= 0x0F;
            byte data;
            if (mode is 2 or 3)
            {
                int code = name & 0x7F;
                int rr = r >= 10 ? r - 8 : r;
                int idx = rr;
                bool blank = false;
                if (mode == 2 && rr < 8) idx = rr;
                else if (code >= 0x60) { blank = rr < 2; idx = rr >= 8 ? rr - 8 : rr; } // descenders: rows 2-7, then 0-1
                else blank = rr >= 8;
                if (reflect) idx = 7 - idx;
                data = blank ? (byte)0 : _read(baseAddr + code * 8 + idx);
                if ((name & 0x80) != 0)
                {
                    if ((Chactl & 1) != 0) data = 0;
                    if ((Chactl & 2) != 0) data ^= 0xFF;
                }
                // 8 hi-res pixels: 4 colour clocks of two bits
                for (int k = 0; k < 4; k++) _src[i * 4 + k] = (byte)(data >> (6 - 2 * k) & 3);
            }
            else if (mode is 4 or 5)
            {
                int rr = reflect ? 7 - (r & 7) : r & 7;
                data = _read(baseAddr + (name & 0x7F) * 8 + rr);
                for (int k = 0; k < 4; k++)
                {
                    int px = data >> (6 - 2 * k) & 3;
                    _src[i * 4 + k] = (byte)(px == 3 && (name & 0x80) != 0 ? 4 : px);
                }
            }
            else
            {
                int rr = reflect ? 7 - (r & 7) : r & 7;
                data = _read(baseAddr + (name & 0x3F) * 8 + rr);
                byte colour = (byte)((name >> 6) + 1);
                for (int k = 0; k < 8; k++) _src[i * clocks + k] = (data & (0x80 >> k)) != 0 ? colour : (byte)0;
            }
        }
    }

    void MapRow(int mode, int bytes)
    {
        for (int i = 0; i < bytes; i++)
        {
            byte d = LineBuffer[i];
            switch (mode)
            {
                case 8: // 4 pixels of 2 bits, 4 clocks each
                    for (int k = 0; k < 16; k++) _src[i * 16 + k] = (byte)(d >> (6 - 2 * (k >> 2)) & 3);
                    break;
                case 9: // 8 pixels of 1 bit, 2 clocks each
                    for (int k = 0; k < 16; k++) _src[i * 16 + k] = (byte)(d >> (7 - (k >> 1)) & 1);
                    break;
                case 0xA: // 4 pixels of 2 bits, 2 clocks each
                    for (int k = 0; k < 8; k++) _src[i * 8 + k] = (byte)(d >> (6 - 2 * (k >> 1)) & 3);
                    break;
                case 0xB: case 0xC: // 8 pixels of 1 bit, 1 clock each
                    for (int k = 0; k < 8; k++) _src[i * 8 + k] = (byte)(d >> (7 - k) & 1);
                    break;
                case 0xD: case 0xE: // 4 pixels of 2 bits, 1 clock each
                    for (int k = 0; k < 4; k++) _src[i * 4 + k] = (byte)(d >> (6 - 2 * k) & 3);
                    break;
                default: // F: 8 hires pixels, two a colour clock
                    for (int k = 0; k < 4; k++) _src[i * 4 + k] = (byte)(d >> (6 - 2 * k) & 3);
                    break;
            }
        }
    }

    /// <summary>The start of vertical blank (line 248): the VBI's status (the DLI bit cleared) and whether it interrupts.</summary>
    public bool StartVblank()
    {
        Nmist = (byte)((Nmist & 0x20) | 0x40 | 0x1F);
        return (Nmien & 0x40) != 0;
    }

    /// <summary>A DLI's status (the VBI bit cleared) and whether it interrupts.</summary>
    public bool SignalDli()
    {
        Nmist = (byte)((Nmist & 0x20) | 0x80 | 0x1F);
        return (Nmien & 0x80) != 0;
    }
}
