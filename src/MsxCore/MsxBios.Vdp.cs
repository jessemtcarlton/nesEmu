namespace MsxCore;

// The VDP routines: register writes and their copies in the work area (RG0SAV-RG7SAV, RG8SAV-RG23SA), VRAM access, the screen
// modes (SCREEN 0-3, and 4-8 on the MSX2) with the table addresses of the work area, colours, sprites and the MSX2 palette.
public sealed partial class MsxBios
{
    /// <summary>The MSX2's power-on palette (MSX2 Technical Handbook: the colours of the MSX1 as 3-bit R, G, B).</summary>
    static readonly byte[,] DefaultPalette =
    {
        { 0, 0, 0 }, { 0, 0, 0 }, { 1, 6, 1 }, { 3, 7, 3 }, { 1, 1, 7 }, { 2, 3, 7 }, { 5, 1, 1 }, { 2, 6, 7 },
        { 7, 1, 1 }, { 7, 3, 3 }, { 6, 6, 1 }, { 6, 6, 4 }, { 1, 4, 1 }, { 6, 2, 5 }, { 5, 5, 5 }, { 7, 7, 7 },
    };

    // ------------------------------------------------------------------ the chip's ports

    /// <summary>Writes VDP register <paramref name="r"/> and its copy in the work area.</summary>
    void OutReg(int r, byte v)
    {
        _m.Out(0x99, v);
        _m.Out(0x99, (byte)(0x80 | r));
        if (r < 8) Poke(Rg0sav + r, v);
        else if (Msx2 && r < 24) Poke(Rg8sav + r - 8, v);
        else if (Msx2 && r is >= 25 and < 28) Poke(Rg25sa + r - 25, v);
    }

    byte SavedReg(int r) => r < 8 ? Peek(Rg0sav + r) : Peek(Rg8sav + r - 8);

    /// <summary>Sets the VRAM address for reading or writing (17 bits on the MSX2 through R14, 14 on the MSX1).</summary>
    void VramAddress(int address, bool write)
    {
        if (Msx2) OutReg(14, (byte)((address >> 14) & 7));
        _m.Out(0x99, (byte)address);
        _m.Out(0x99, (byte)(((address >> 8) & 0x3F) | (write ? 0x40 : 0)));
    }

    void VramFill(int address, int count, byte v)
    {
        VramAddress(address, true);
        for (int i = 0; i < count; i++) _m.Out(0x98, v);
    }

    void VramWriteBytes(int address, ReadOnlySpan<byte> data)
    {
        VramAddress(address, true);
        foreach (byte b in data) _m.Out(0x98, b);
    }

    byte VramPeek(int address)
    {
        VramAddress(address, false);
        return _m.In(0x98);
    }

    /// <summary>The VRAM addresses the BIOS routines take: 14 bits on the MSX1, 16 on the MSX2.</summary>
    int VramMask => Msx2 ? 0xFFFF : 0x3FFF;

    /// <summary>The VDP routines guard their two-byte port writes with DI and end with interrupts enabled. The BIOS documents do not
    /// say so; games show it: Bosconian calls ENASLT (which leaves interrupts off), sets its registers with WRTVDP and then waits
    /// in a loop for the interrupt it never enables itself (docs/site/errata.md).</summary>
    void VdpEi() => Cpu.Iff1 = Cpu.Iff2 = true;

    void Disscr() { OutReg(1, (byte)(SavedReg(1) & ~0x40)); VdpEi(); }
    void Enascr() { OutReg(1, (byte)(SavedReg(1) | 0x40)); VdpEi(); }

    /// <summary>WRTVDP (0047h): register C = B.</summary>
    void Wrtvdp()
    {
        OutReg(Cpu.C & (Msx2 ? 0x3F : 0x07), Cpu.B);
        VdpEi();
        Cost(60);
    }

    void Rdvdp() => Cpu.A = _m.In(0x99);

    void Rdvrm() { Cpu.A = VramPeek(Cpu.HL & VramMask); VdpEi(); Cost(60); }
    void Wrtvrm() { VramAddress(Cpu.HL & VramMask, true); _m.Out(0x98, Cpu.A); VdpEi(); Cost(60); }
    /// <summary>SETRD (0050h) / SETWRT (0053h): A is left the second byte written to port 99h (the address's bits 13-8, with
    /// bit 6 set for writing).</summary>
    void Setrd() { VramAddress(Cpu.HL & VramMask, false); Cpu.A = (byte)((Cpu.HL >> 8) & 0x3F); VdpEi(); }
    void Setwrt() { VramAddress(Cpu.HL & VramMask, true); Cpu.A = (byte)((Cpu.HL >> 8) & 0x3F | 0x40); VdpEi(); }

    /// <summary>FILVRM (0056h): BC bytes of A from HL. Leaves BC 0, A and HL as they were. F: the MSX2 BIOS (main ROM with SUB-ROM)
    /// leaves 43h (Z, N and C set; P/V clear); the MSX1 BIOS leaves F as it was (black box, MSX1 BIOS A317E6B4 against the same registers).</summary>
    void Filvrm()
    {
        int n = Cpu.BC;
        VramFill(Cpu.HL & VramMask, n, Cpu.A);
        Cpu.BC = 0;
        if (Msx2) Cpu.F = FillDoneFlagsMsx2;
        VdpEi();
        Cost(40 + n * 24);
    }

    /// <summary>The flags LDIRVM and LDIRMV leave on both models (Z and P/V: the count tested as zero), as the original BIOS leaves
    /// them (black box, the same registers in and out, MSX1 BIOS A317E6B4, MSX2 main + SUB-ROM CE4C43DD and Japanese MSX2 + SUB-ROM
    /// 72E67D23). FILVRM leaves 43h on the MSX2 and F as it was on the MSX1.</summary>
    const byte CopyDoneFlags = 0x44;

    /// <summary>FILVRM's flags on the MSX2 (Z, N and C set; P/V clear); see <see cref="Filvrm"/>.</summary>
    const byte FillDoneFlagsMsx2 = 0x43;

    /// <summary>LDIRMV (0059h): BC bytes from VRAM HL to RAM DE.</summary>
    void Ldirmv()
    {
        int n = Cpu.BC, src = Cpu.HL & VramMask, dst = Cpu.DE;
        VramAddress(src, false);
        for (int i = 0; i < n; i++) Poke((dst + i) & 0xFFFF, _m.In(0x98));
        // HL stays the VRAM address, DE ends past the copy, BC and A 0
        Cpu.DE = (ushort)(dst + n);
        Cpu.BC = 0; Cpu.A = 0; Cpu.F = CopyDoneFlags;
        VdpEi();
        Cost(40 + n * 30);
    }

    /// <summary>LDIRVM (005Ch): BC bytes from RAM HL to VRAM DE. Returns with HL the VRAM address (DE as called), DE past the
    /// copied bytes, BC and A 0: Moai no Hibou adds 800h to the HL it gets back to step to the next third of the screen's tables
    /// (docs/site/errata.md).</summary>
    void Ldirvm()
    {
        int n = Cpu.BC, src = Cpu.HL, dst = Cpu.DE & VramMask;
        VramAddress(dst, true);
        for (int i = 0; i < n; i++) _m.Out(0x98, Peek((src + i) & 0xFFFF));
        Cpu.HL = Cpu.DE;
        Cpu.DE = (ushort)(src + n);
        Cpu.BC = 0; Cpu.A = 0; Cpu.F = CopyDoneFlags;
        VdpEi();
        Cost(40 + n * 30);
    }

    void Nsetrd() => VramAddress(Cpu.HL, false);
    void Nstwrt() => VramAddress(Cpu.HL, true);
    void Nrdvrm() => Cpu.A = VramPeek(Cpu.HL);
    void Nwrvrm() { VramAddress(Cpu.HL, true); _m.Out(0x98, Cpu.A); }

    // ------------------------------------------------------------------ screen modes

    void InitVdp()
    {
        if (Msx2)
        {
            OutReg(8, 0x08);
            OutReg(9, (byte)(_m.Vdp.Pal ? 0x02 : 0x00));
            InitPalette();
        }
        // the start-up's R1 before the first screen: 16K, display and interrupt on (the screen routines keep those bits)
        Poke(Rg0sav + 1, 0xE0);
        Initxt();
    }

    void InitPalette()
    {
        for (int c = 0; c < 16; c++) SetPalette(c, DefaultPalette[c, 0], DefaultPalette[c, 1], DefaultPalette[c, 2]);
    }

    void SetPalette(int c, int r, int g, int b)
    {
        OutReg(16, (byte)c);
        _m.Out(0x9A, (byte)(r << 4 | b));
        _m.Out(0x9A, (byte)g);
    }

    /// <summary>CHGMOD (005Fh): SCREEN A.</summary>
    void Chgmod()
    {
        switch (Cpu.A)
        {
            case 0: Initxt(); break;
            case 1: Init32(); break;
            case 2: Inigrp(); break;
            case 3: Inimlt(); break;
            default: if (Msx2 && Cpu.A <= 8) InitBitmap(Cpu.A); break;
        }
    }

    /// <summary>R1 for a screen mode: the mode bits (M1 = 10h for text, M2 = 08h for multicolour) over the R1 the program last
    /// set (RG1SAV). The 16K, display, interrupt-enable and sprite size bits stay as they were: the original BIOS keeps them (seen
    /// as a black box: SETGRP leaves R1 = 82h at 82h; Jyan Friend turns the VDP interrupt off before SETGRP and sets up its work
    /// area before turning it on again).</summary>
    byte ModeR1(byte mode) => (byte)(SavedReg(1) & 0xE7 | mode);

    /// <summary>R1 for the INIxxx routines and CHGMOD (the display bit aside, which ENASCR sets at the end): as
    /// <see cref="ModeR1"/> on the MSX1; the MSX2's SUB-ROM sets the interrupt enable and clears bit 7, keeping only the sprite
    /// size bits (seen as a black box: INIGRP leaves R1 = 62h after R1 = 82h or E2h).</summary>
    byte InitR1(byte mode) => Msx2 ? (byte)(0x20 | mode | SavedReg(1) & 0x03) : ModeR1(mode);
    byte TextColour => (byte)(Peek(Forclr) << 4 | (Peek(Bakclr) & 0x0F));

    /// <summary>The mode and table registers; <paramref name="init"/> (the INIxxx routines) turns the display off while the tables
    /// are set up (ENASCR turns it on at the end), the SETxxx routines leave it as it was.</summary>
    void BaseRegs(byte r0, byte r1, int name, int colour, int pattern, int sat, int spt, bool init = true)
    {
        OutReg(0, r0);
        OutReg(1, init ? (byte)(r1 & ~0x40) : r1);
        OutReg(2, (byte)(name >> 10));
        OutReg(3, (byte)(colour >> 6));
        OutReg(4, (byte)(pattern >> 11));
        OutReg(5, (byte)(sat >> 7));
        OutReg(6, (byte)(spt >> 11));
        if (Msx2) { OutReg(10, (byte)(colour >> 14)); OutReg(11, (byte)(sat >> 15)); }
        PokeW(Nambas, name); PokeW(Cgpbas, pattern); PokeW(Atrbas, sat); PokeW(Patbas, spt);
    }

    void Msx2Lines(bool tall)
    {
        if (!Msx2) return;
        OutReg(9, (byte)((tall ? 0x80 : 0) | (_m.Vdp.Pal ? 0x02 : 0)));
    }

    /// <summary>INITXT (006Ch): SCREEN 0 (40 columns; the MSX2's 80 columns when LINL40 is over 40).</summary>
    void Initxt()
    {
        int name = PeekW(Txtnam), pattern = PeekW(Txtnam + 4);
        bool wide = Msx2 && Peek(Linl40) > 40;
        if (wide)
        {
            pattern = 0x1000;
            BaseRegs(0x04, InitR1(0x10), name | 0x0C00, 0x0800 | 0x01C0, pattern, 0, 0);
        }
        else BaseRegs(0x00, InitR1(0x10), name, 0, pattern, 0, 0);
        Msx2Lines(false);
        OutReg(7, TextColour);
        VramWriteBytes(pattern, Font);
        VramFill(name, wide ? 80 * 24 : 40 * 24, 0x20);
        if (wide) VramFill(0x0800, 240, 0);
        Poke(Linlen, Peek(Linl40));
        Poke(Scrmod, 0);
        Poke(Csrx, 1); Poke(Csry, 1);
        Enascr();
        Cost(80000);
    }

    /// <summary>INIT32 (006Fh): SCREEN 1.</summary>
    void Init32()
    {
        int name = PeekW(T32nam), colour = PeekW(T32nam + 2), pattern = PeekW(T32nam + 4), sat = PeekW(T32nam + 6), spt = PeekW(T32nam + 8);
        BaseRegs(0x00, InitR1(0), name, colour, pattern, sat, spt);
        Msx2Lines(false);
        OutReg(7, Peek(Bdrclr));
        VramWriteBytes(pattern, Font);
        VramFill(colour, 32, TextColour);
        VramFill(name, 768, 0x20);
        Poke(Linlen, Peek(Linl32));
        Poke(Scrmod, 1);
        Poke(Csrx, 1); Poke(Csry, 1);
        Clrspr();
        Enascr();
        Cost(80000);
    }

    /// <summary>INIGRP (0072h): SCREEN 2 (the MSX2's SCREEN 4 is the same with sprite mode 2).</summary>
    void Inigrp() => InitPatternGraphics(false);

    void InitPatternGraphics(bool screen4)
    {
        int name = PeekW(Grpnam), colour = PeekW(Grpnam + 2), pattern = PeekW(Grpnam + 4), sat = PeekW(Grpnam + 6), spt = PeekW(Grpnam + 8);
        if (screen4) sat = 0x1E00;
        BaseRegs(screen4 ? (byte)0x04 : (byte)0x02, InitR1(0), name, colour | 0x1FC0, pattern | 0x1800, sat | (screen4 ? 0x0380 : 0), spt);
        PokeW(Atrbas, sat);
        Msx2Lines(false);
        OutReg(7, Peek(Bdrclr));
        VramAddress(name, true);
        for (int i = 0; i < 768; i++) _m.Out(0x98, (byte)i);
        VramFill(pattern, 0x1800, 0);
        VramFill(colour, 0x1800, TextColour);
        Poke(Scrmod, (byte)(screen4 ? 4 : 2));
        Clrspr();
        Enascr();
        Cost(150000);
    }

    /// <summary>INIMLT (0075h): SCREEN 3.</summary>
    void Inimlt()
    {
        int name = PeekW(Mltnam), pattern = PeekW(Mltnam + 4), sat = PeekW(Mltnam + 6), spt = PeekW(Mltnam + 8);
        BaseRegs(0x00, InitR1(0x08), name, 0, pattern, sat, spt);
        Msx2Lines(false);
        OutReg(7, Peek(Bdrclr));
        VramAddress(name, true);
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 32; x++) _m.Out(0x98, (byte)((y >> 2) * 32 + x));
        byte b = (byte)(Peek(Bakclr) * 0x11);
        VramFill(pattern, 0x600, b);
        Poke(Scrmod, 3);
        Clrspr();
        Enascr();
        Cost(100000);
    }

    /// <summary>SCREEN 4-8 of the MSX2 (MSX2 Technical Handbook: the table addresses BASIC uses).</summary>
    void InitBitmap(int mode)
    {
        if (mode == 4) { InitPatternGraphics(true); return; }
        bool wide = mode >= 7;
        byte r0 = mode switch { 5 => 0x06, 6 => 0x08, 7 => 0x0A, _ => 0x0E };
        int sat = wide ? 0xFA00 : 0x7600, spt = wide ? 0xF000 : 0x7800;
        OutReg(0, r0);
        OutReg(1, (byte)(InitR1(0) & ~0x40));
        OutReg(2, 0x1F);
        OutReg(5, (byte)((sat >> 7) | 0x07));
        OutReg(11, (byte)(sat >> 15));
        OutReg(6, (byte)(spt >> 11));
        PokeW(Atrbas, sat); PokeW(Patbas, spt); PokeW(Nambas, 0);
        Msx2Lines(true);
        byte bd = Peek(Bdrclr);
        OutReg(7, bd);
        byte b = Peek(Bakclr);
        byte fill = mode switch { 5 or 7 => (byte)((b & 15) * 0x11), 6 => (byte)((b & 3) * 0x55), _ => b };
        VramFill(0, wide ? 0xD400 : 0x6A00, fill);
        Poke(Scrmod, (byte)mode);
        Clrspr();
        Enascr();
        Cost(200000);
    }

    void Settxt() => BaseRegs(0x00, ModeR1(0x10), PeekW(Txtnam), 0, PeekW(Txtnam + 4), 0, 0, false);
    void Sett32() => BaseRegs(0x00, ModeR1(0), PeekW(T32nam), PeekW(T32nam + 2), PeekW(T32nam + 4), PeekW(T32nam + 6), PeekW(T32nam + 8), false);
    void Setgrp() => BaseRegs(0x02, ModeR1(0), PeekW(Grpnam), PeekW(Grpnam + 2) | 0x1FC0, PeekW(Grpnam + 4) | 0x1800, PeekW(Grpnam + 6), PeekW(Grpnam + 8), false);
    void Setmlt() => BaseRegs(0x00, ModeR1(0x08), PeekW(Mltnam), 0, PeekW(Mltnam + 4), PeekW(Mltnam + 6), PeekW(Mltnam + 8), false);

    /// <summary>CHGCLR (0062h): the colours of the work area to the VDP.</summary>
    void Chgclr()
    {
        int mode = Peek(Scrmod);
        if (mode == 0) OutReg(7, TextColour);
        else OutReg(7, mode == 8 ? Peek(Bdrclr) : (byte)(Peek(Bdrclr) & 0x0F));
    }

    // ------------------------------------------------------------------ sprites

    bool SpriteMode2 => Peek(Scrmod) >= 4;
    bool Big => (SavedReg(1) & 0x02) != 0;

    /// <summary>CLRSPR (0069h): the sprites hidden, their patterns cleared, colours to the foreground colour.</summary>
    void Clrspr()
    {
        int sat = PeekW(Atrbas), spt = PeekW(Patbas);
        VramFill(spt, 0x800, 0);
        VramAddress(sat, true);
        for (int i = 0; i < 32; i++)
        {
            _m.Out(0x98, SpriteMode2 ? (byte)217 : (byte)209);
            _m.Out(0x98, 0);
            _m.Out(0x98, (byte)(Big ? i * 4 : i));
            _m.Out(0x98, SpriteMode2 ? (byte)0 : Peek(Forclr));
        }
        if (SpriteMode2) VramFill(sat - 0x200, 0x200, Peek(Forclr));
        Cost(20000);
    }

    /// <summary>CALPAT (0084h): HL = the pattern address of sprite A.</summary>
    void Calpat() => Cpu.HL = (ushort)(PeekW(Patbas) + Cpu.A * (Big ? 32 : 8));
    /// <summary>CALATR (0087h): HL = the attribute address of sprite A.</summary>
    void Calatr() => Cpu.HL = (ushort)(PeekW(Atrbas) + Cpu.A * 4);
    /// <summary>GSPSIZ (008Ah): A = the sprite size (8 or 32 bytes), carry for 16 x 16.</summary>
    void Gspsiz()
    {
        Cpu.A = Big ? (byte)32 : (byte)8;
        SetCarry(Big);
    }

    /// <summary>GRPPRT (008Dh): a character on the graphics screen; not drawn (BASIC's GRP: device).</summary>
    void Grpprt() { }

    byte[] Font => _m.Region == MsxRegion.Japan ? MsxFont.Japanese : MsxFont.Rom;
}
