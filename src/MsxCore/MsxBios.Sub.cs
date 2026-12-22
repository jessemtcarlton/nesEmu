namespace MsxCore;

// The MSX2 SUB-ROM (its documented entries, called through EXTROM / SUBROM / CALSLT with IX = the entry) and the main ROM's MSX2
// entries. The SUB-ROM's routines run in C# like the BIOS's; EXTROM calls them without switching the slot (nothing of them runs
// as Z80 code). The SUB-ROM still is in slot 3-0 with its "CD" mark and entries, for programs that look at it or call it there.
public sealed partial class MsxBios
{
    /// <summary>The palette as last set (the V9938 cannot be read back; GETPLT reads this, as the SUB-ROM reads its VRAM copy).</summary>
    public readonly byte[] Palette = new byte[32];

    void BuildSub()
    {
        Array.Fill(SubRom, (byte)0xFF);
        SubRom[0] = (byte)'C'; SubRom[1] = (byte)'D';
        for (int i = 2; i < 16; i++) SubRom[i] = 0;
        void S(int at, Action a) { SubTraps[at] = a; SubRom[at] = 0xC9; }
        // the BASIC statements' entries (they take BASIC text): nothing to do without BASIC
        foreach (int at in new[] { 0x0069, 0x006D, 0x0071, 0x0075, 0x0079, 0x007D, 0x0081, 0x0151, 0x0155, 0x0159, 0x015D, 0x0161, 0x0165, 0x0169, 0x016D, 0x0171, 0x0175, 0x0179, 0x018D, 0x01B1, 0x0185, 0x0189, 0x0181, 0x0135, 0x0139, 0x01B9, 0x01BD })
            S(at, Ret);
        S(0x0085, Dogrph);
        S(0x0089, Grpprt);
        S(0x008D, Ret);
        S(0x00C9, () => Box(false));
        S(0x00CD, () => Box(true));
        S(0x00D1, Chgmod);
        S(0x00D5, Initxt);
        S(0x00D9, Init32);
        S(0x00DD, Inigrp);
        S(0x00E1, Inimlt);
        S(0x00E5, Settxt);
        S(0x00E9, Sett32);
        S(0x00ED, Setgrp);
        S(0x00F1, Setmlt);
        S(0x00F5, Clrspr);
        S(0x00F9, Calpat);
        S(0x00FD, Calatr);
        S(0x0101, Gspsiz);
        S(0x0105, Getpat);
        S(0x0109, Nwrvrm);
        S(0x010D, Nrdvrm);
        S(0x0111, Chgclr);
        S(0x0115, Cls);
        S(0x0119, ClearTextHome);
        S(0x011D, Dspfnk);
        S(0x0121, Ret);
        S(0x0125, Ret);
        S(0x0129, Putvrm);
        S(0x012D, Wrtvdp);
        S(0x0131, Vdpsta);
        S(0x013D, Setpag);
        S(0x0141, Iniplt);
        S(0x0145, Iniplt);
        S(0x0149, Getplt);
        S(0x014D, Setplt);
        S(0x017D, Beep);
        S(0x0191, Bltvv);
        S(0x0195, Bltvm);
        S(0x0199, Ret);
        foreach (int at in new[] { 0x019D, 0x01A1, 0x01A5, 0x01A9 }) S(at, () => SetCarry(true));
        S(0x01AD, Newpad);
        S(0x01B5, () => { Chgmod(); Iniplt(); });
        S(0x01F5, Redclk);
        S(0x01F9, Wrtclk);
        // an interrupt while the SUB-ROM is in page 0 (a program called it there itself): the main ROM's handler, with page 0
        // switched to the main ROM for it and back afterwards (the return goes through the inter-slot return)
        S(0x0038, SubInterrupt);
    }

    void SubInterrupt()
    {
        int old = _m.SlotOfPage(0);
        _m.SelectSlot(0, 0);
        Push(0 << 8 | old);
        Push(_callRet);
        Cpu.PC = 0x0038;
    }

    // ------------------------------------------------------------------ the main ROM's MSX2 entries

    /// <summary>EXTROM (015Fh): calls the SUB-ROM entry IX.</summary>
    void Extrom()
    {
        if (Cpu.IX < 0x4000 && SubTraps[Cpu.IX] is { } a) a();
        Cost(200);
    }

    /// <summary>SUBROM (015Ch): as EXTROM, with IX pushed by the caller (popped here, as documented).</summary>
    void Subrom()
    {
        Extrom();
        Cpu.IX = Pop();
    }

    void Chkslz() { }

    /// <summary>CHKNEW (0165h): carry for the MSX2 bitmap modes (SCREEN 5-8).</summary>
    void Chknew() => SetCarry(Peek(Scrmod) >= 5);

    // ------------------------------------------------------------------ SUB-ROM routines

    void ClearTextHome() { ClearText(); Poke(Csrx, 1); Poke(Csry, 1); }

    /// <summary>GETPAT (0105h): the font pattern of character A into PATWRK.</summary>
    void Getpat()
    {
        for (int i = 0; i < 8; i++) Poke(Patwrk + i, Font[Cpu.A * 8 + i]);
    }

    /// <summary>PUTVRM (0129h): character A at column L, row H of the text screen.</summary>
    void Putvrm()
    {
        if (!TextMode) return;
        VramAddress(CellAddress(Cpu.L, Cpu.H), true);
        _m.Out(0x98, Cpu.A);
    }

    /// <summary>VDPSTA (0131h): A = status register A.</summary>
    void Vdpsta()
    {
        int r = Cpu.A & 0x0F;
        OutReg(15, (byte)r);
        Cpu.A = _m.In(0x99);
        OutReg(15, 0);
    }

    /// <summary>SETPAG (013Dh): the display page DPPAGE (SCREEN 5-8).</summary>
    void Setpag()
    {
        int page = Peek(Dppage);
        int mode = Peek(Scrmod);
        if (mode < 5) return;
        OutReg(2, (byte)((page << 5) & 0x60 | 0x1F));
    }

    void Iniplt()
    {
        for (int c = 0; c < 16; c++) SetPaletteSaved(c, DefaultPalette[c, 0], DefaultPalette[c, 1], DefaultPalette[c, 2]);
    }

    void SetPaletteSaved(int c, int r, int g, int b)
    {
        Palette[c * 2] = (byte)(r << 4 | b);
        Palette[c * 2 + 1] = (byte)g;
        SetPalette(c, r, g, b);
    }

    /// <summary>GETPLT (0149h): colour A's palette entry: B = 0RRR0BBB, C = 00000GGG.</summary>
    void Getplt()
    {
        int c = Cpu.A & 15;
        Cpu.B = Palette[c * 2];
        Cpu.C = Palette[c * 2 + 1];
    }

    /// <summary>SETPLT (014Dh): colour D to A = 0RRR0BBB, E = 00000GGG.</summary>
    void Setplt()
    {
        int c = Cpu.D & 15;
        SetPaletteSaved(c, (Cpu.A >> 4) & 7, Cpu.E & 7, Cpu.A & 7);
    }

    /// <summary>REDCLK (01F5h): A = clock register C (bits 5-4 block, 3-0 register).</summary>
    void Redclk()
    {
        int c = Cpu.C;
        _m.Out(0xB4, 13);
        byte mode = (byte)(_m.In(0xB5) & 0x0C);
        _m.Out(0xB5, (byte)(mode | (c >> 4) & 3));
        _m.Out(0xB4, (byte)(c & 0x0F));
        Cpu.A = (byte)(_m.In(0xB5) & 0x0F);
    }

    /// <summary>WRTCLK (01F9h): clock register C = A.</summary>
    void Wrtclk()
    {
        int c = Cpu.C;
        _m.Out(0xB4, 13);
        byte mode = (byte)(_m.In(0xB5) & 0x0C);
        _m.Out(0xB5, (byte)(mode | (c >> 4) & 3));
        _m.Out(0xB4, (byte)(c & 0x0F));
        _m.Out(0xB5, (byte)(Cpu.A & 0x0F));
    }

    /// <summary>NEWPAD (01ADh): the mouse on joystick port 1 (A = 12 asks, 13 / 14 give X / Y) or port 2 (16-18), light pen and
    /// track ball 0; the mouse's movement since the last request.</summary>
    void Newpad()
    {
        int f = Cpu.A;
        int port = f >= 16 ? 1 : 0;
        switch (f)
        {
            case 12: case 16:
                _mouseDx = (sbyte)-_m.MouseDx(port, true); _mouseDy = (sbyte)-_m.MouseDy(port);
                Cpu.A = _m.MouseConnected(port) ? (byte)0xFF : (byte)0;
                break;
            case 13: case 17: Cpu.A = (byte)_mouseDx; break;
            case 14: case 18: Cpu.A = (byte)_mouseDy; break;
            default: Cpu.A = 0; break;
        }
    }

    sbyte _mouseDx, _mouseDy;

    // ------------------------------------------------------------------ drawing through the VDP's commands

    void VdpCommand(int sx, int sy, int dx, int dy, int nx, int ny, byte clr, byte arg, byte cmd)
    {
        (_m.Vdp as V9938)?.FinishCommand();
        ReadOnlySpan<int> regs = [sx, sx >> 8, sy, sy >> 8, dx, dx >> 8, dy, dy >> 8, nx, nx >> 8, ny, ny >> 8, clr, arg];
        for (int i = 0; i < regs.Length; i++) OutReg(32 + i, (byte)regs[i]);
        OutReg(46, cmd);
    }

    byte LogOp => (byte)(Peek(Logopr) & 0x0F);
    int PageY => Peek(Acpage) * (Peek(Scrmod) >= 7 ? 256 : 256);

    /// <summary>DOGRPH (0085h): a line from (BC, HL) to (GXPOS, GYPOS) in ATRBYT with LOGOPR (SCREEN 5-8).</summary>
    void Dogrph()
    {
        if (Peek(Scrmod) < 5) return;
        int x0 = Cpu.BC, y0 = Cpu.HL, x1 = PeekW(Gxpos), y1 = PeekW(Gypos);
        Line(x0, y0, x1, y1);
    }

    void Line(int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0), dy = Math.Abs(y1 - y0);
        byte arg = (byte)((x1 < x0 ? 0x04 : 0) | (y1 < y0 ? 0x08 : 0) | (dy > dx ? 0x01 : 0));
        int maj = Math.Max(dx, dy), min = Math.Min(dx, dy);
        VdpCommand(0, 0, x0, y0 + PageY, maj, min, Peek(Atrbyt), arg, (byte)(0x70 | LogOp));
    }

    /// <summary>NVBXLN / NVBXFL (00C9h / 00CDh): a box outline or a filled box from (BC, DE) to (GXPOS, GYPOS).</summary>
    void Box(bool fill)
    {
        if (Peek(Scrmod) < 5) return;
        int x0 = Cpu.BC, y0 = Cpu.DE, x1 = PeekW(Gxpos), y1 = PeekW(Gypos);
        if (!fill)
        {
            Line(x0, y0, x1, y0); Line(x1, y0, x1, y1); Line(x1, y1, x0, y1); Line(x0, y1, x0, y0);
            return;
        }
        int lx = Math.Min(x0, x1), ly = Math.Min(y0, y1);
        VdpCommand(0, 0, lx, ly + PageY, Math.Abs(x1 - x0) + 1, Math.Abs(y1 - y0) + 1, Peek(Atrbyt), 0, (byte)(0x80 | LogOp));
    }

    /// <summary>BLTVV (0191h): a VRAM copy with the parameters at HL (F562h: SX, SY, DX, DY, NX, NY, a spare byte, ARG, L_OP).</summary>
    void Bltvv()
    {
        int p = Cpu.HL;
        VdpCommand(PeekW(p), PeekW(p + 2), PeekW(p + 4), PeekW(p + 6), PeekW(p + 8), PeekW(p + 10), 0, Peek(p + 13), (byte)(0x90 | Peek(p + 14) & 0x0F));
        (_m.Vdp as V9938)?.FinishCommand();
    }

    /// <summary>BLTVM (0195h): RAM to VRAM: SX = the data (NX, NY words, then the dots), DX, DY, ARG and L_OP from the block.</summary>
    void Bltvm()
    {
        int p = Cpu.HL;
        int src = PeekW(p);
        int nx = PeekW(src), ny = PeekW(src + 2);
        int mode = Peek(Scrmod);
        if (mode < 5 || nx == 0 || ny == 0) { SetCarry(true); return; }
        int dpb = mode == 8 ? 1 : mode == 6 ? 4 : 2; // dots per byte
        var v = _m.Vdp as V9938;
        int dx = PeekW(p + 4), dy = PeekW(p + 6);
        byte arg = Peek(p + 13), op = (byte)(Peek(p + 14) & 0x0F);
        int at = src + 4;
        int total = nx * ny;
        byte First(int i)
        {
            byte b = Peek(at + i / dpb);
            int shift = (dpb - 1 - i % dpb) * (8 / dpb);
            return (byte)((b >> shift) & ((1 << (8 / dpb)) - 1));
        }
        VdpCommand(0, 0, dx, dy, nx, ny, First(0), arg, (byte)(0xB0 | op));
        for (int i = 1; i < total; i++)
        {
            v?.FinishTransfer();
            OutReg(44, First(i));
        }
        v?.FinishCommand();
        SetCarry(false);
    }
}
