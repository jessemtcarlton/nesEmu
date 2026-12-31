using NesCore;

namespace MsxCore;

/// <summary>
/// BeamRacer's own MSX BIOS (main ROM), MSX2 SUB-ROM and FM unit ROM, written from the documented entry points and work area:
/// the MSX Technical Handbook and MSX2 Technical Handbook's BIOS and work-area listings, the MSX Assembly Page's BIOS, SUB-ROM and
/// system-variable tables (docs/cleanroom/MSX.md). No MSX ROM, and no other replacement BIOS, was looked at.
/// <para>The jump table at 0000h-017Fh is where programs call it (each entry a JP to a stub), the RST entries are where they
/// belong, the system variables and hooks are at their documented addresses in page 3, the character set is at the address
/// CGTABL (0004h) gives, and the interrupt handler at 0038h is Z80 code that calls H.KEYI and H.TIMI as documented. The
/// routines themselves are C#: when the CPU is about to execute a stub (the stub is a RET), the routine runs, then the CPU
/// executes the RET, or goes on where the routine sent it (a wait loop, a called routine in another slot).</para>
/// <para>MSX-BASIC is built in as a C# interpreter of the tokenized program text (MsxBios.Basic*.cs), from the MSX-BASIC
/// reference's statements, functions, token table and number forms: BASIC cartridges (the header's TEXT), the tape's BASIC
/// files and the disk's AUTOEXEC.BAS run on it. There is no direct mode (no Ok prompt to type at): a machine with nothing to
/// run starts a short screen that says so; the tape's first file is started from it (RUN"CAS:" for BASIC, BLOAD"CAS:",R for
/// machine code).</para>
/// </summary>
public sealed partial class MsxBios
{
    [NonState] readonly Msx _m;
    [NonState] public readonly byte[] MainRom = new byte[0x8000];
    [NonState] public readonly byte[] SubRom = new byte[0x4000];
    [NonState] public readonly Action?[] MainTraps = new Action?[0x8000];
    [NonState] public readonly Action?[] SubTraps = new Action?[0x4000];
    [NonState] int _stub = 0x0400;

    // the documented work area (MSX Technical Handbook, MSX2 Technical Handbook appendix 4)
    public const int Rdprim = 0xF380, Wrprim = 0xF385, Clprim = 0xF38C, Linl40 = 0xF3AE, Linl32 = 0xF3AF, Linlen = 0xF3B0, Crtcnt = 0xF3B1,
        Clmlst = 0xF3B2, Txtnam = 0xF3B3, T32nam = 0xF3BD, Grpnam = 0xF3C7, Mltnam = 0xF3D1, Cliksw = 0xF3DB, Csry = 0xF3DC, Csrx = 0xF3DD,
        Cnsdfg = 0xF3DE, Rg0sav = 0xF3DF, Statfl = 0xF3E7, Trgflg = 0xF3E8, Forclr = 0xF3E9, Bakclr = 0xF3EA, Bdrclr = 0xF3EB,
        Atrbyt = 0xF3F2, Scncnt = 0xF3F6, Repcnt = 0xF3F7, Putpnt = 0xF3F8, Getpnt = 0xF3FA, Cs120 = 0xF3FC,
        Ramad0 = 0xF341, Master = 0xF348, Memsiz = 0xF672, Stktop = 0xF674, Txttab = 0xF676, Fnkstr = 0xF87F, Cgpnt = 0xF91F,
        Nambas = 0xF922, Cgpbas = 0xF924, Patbas = 0xF926, Atrbas = 0xF928, Cloc = 0xF92A, Cmask = 0xF92C, Dppage = 0xFAF5, Acpage = 0xFAF6,
        Exbrsa = 0xFAF8, Drvinf = 0xFB21, Logopr = 0xFB02, Oldkey = 0xFBDA, Newkey = 0xFBE5, Keybuf = 0xFBF0, Linwrk = 0xFC18, Patwrk = 0xFC40,
        Bottom = 0xFC48, Himem = 0xFC4A, Intflg = 0xFC9B, Jiffy = 0xFC9E, Intval = 0xFCA0, Intcnt = 0xFCA2, Csrsw = 0xFCA9,
        Capst = 0xFCAB, Kanast = 0xFCAC, Scrmod = 0xFCAF, Oldscr = 0xFCB0, Exptbl = 0xFCC1, Slttbl = 0xFCC5, Sltatr = 0xFCC9, Sltwrk = 0xFD09,
        Gxpos = 0xFCB3, Gypos = 0xFCB5, Grpacx = 0xFCB7, Grpacy = 0xFCB9,
        HKeyi = 0xFD9A, HTimi = 0xFD9F, HChge = 0xFDC2, HStke = 0xFEDA, HPhyd = 0xFFA7, HForm = 0xFFAC, Extbio = 0xFFCA, Disint = 0xFFCF, Enaint = 0xFFD4,
        Rg8sav = 0xFFE7, Rg25sa = 0xFFFA, Romslt = 0xFFF7, KeybufEnd = Keybuf + 40;

    // where things are in the main ROM
    public const int FontAddress = 0x1BBF;
    const int SubVersionId = 0x002D;

    public MsxBios(Msx machine)
    {
        _m = machine;
        BuildMain();
        if (machine.Model == MsxModel.Msx2) BuildSub();
    }

    bool Msx2 => _m.Model == MsxModel.Msx2;

    // ------------------------------------------------------------------ the ROM images

    int Stub(Action routine, Action?[] traps, byte[] rom, int baseAddress = 0)
    {
        int at = _stub++;
        traps[at - baseAddress] = routine;
        rom[at - baseAddress] = 0xC9; // RET
        return at;
    }

    void Entry(int address, Action routine)
    {
        int s = Stub(routine, MainTraps, MainRom);
        MainRom[address] = 0xC3;
        MainRom[address + 1] = (byte)s;
        MainRom[address + 2] = (byte)(s >> 8);
    }

    [NonState] int _waitKey, _idle, _callRet, _bootRet, _stkeRet, _intEnd;

    void BuildMain()
    {
        Array.Fill(MainRom, (byte)0xFF);
        var e = new Z80Emitter(MainRom, 0);
        // 0000h: reset
        e.Org(0x0000).Di();
        // CGTABL, the VDP ports
        MainRom[0x0004] = FontAddress & 0xFF; MainRom[0x0005] = FontAddress >> 8;
        MainRom[0x0006] = 0x98; MainRom[0x0007] = 0x98;
        // the ID bytes: character set and keyboard (0 Japan, 1 international), 50 Hz flag, the MSX version
        bool japan = _m.Region == MsxRegion.Japan;
        MainRom[0x002B] = (byte)((japan ? 0 : 1) | (japan ? 0 : 0x10) | (_m.Vdp.Pal ? 0x80 : 0));
        MainRom[0x002C] = (byte)(japan ? 0 : 1);
        MainRom[SubVersionId] = (byte)(Msx2 ? 1 : 0);
        MainRom[0x002E] = 0;
        (japan ? MsxFont.Japanese : MsxFont.Rom).CopyTo(MainRom, FontAddress);

        // the interrupt handler (real Z80 code: it calls the RAM hooks as documented)
        e.Org(0x0300).Label("keyint");
        foreach (var r in new[] { "HL", "DE", "BC", "AF" }) e.Push(r);
        e.Exx().ExAf();
        foreach (var r in new[] { "HL", "DE", "BC", "AF", "IY", "IX" }) e.Push(r);
        e.Call(HKeyi);
        e.InA(0x99).AndA().JpP("intend");
        e.LdMemA(Statfl);
        e.Call(HTimi);
        int timer = Stub(TimerInterrupt, MainTraps, MainRom);
        e.Call(timer);
        e.Label("intend");
        foreach (var r in new[] { "IX", "IY", "AF", "BC", "DE", "HL" }) e.Pop(r);
        e.ExAf().Exx();
        foreach (var r in new[] { "AF", "BC", "DE", "HL" }) e.Pop(r);
        e.Ei().Ret();
        // a key wait: interrupts on, wait for one, try again (CHGET, the idle screen)
        e.Label("waitkey").Ei().Halt();
        e.Jp(0x009F);
        e.Label("idle").Ei().Halt().Jr("idle");
        e.Label("waitline").Ei().Halt().Jp(0x00AE);
        e.Finish();
        _waitKey = e["waitkey"];
        _idle = e["idle"];
        _waitLine = e["waitline"];
        _intEnd = e["intend"];
        // 0000h DI / JP boot; the RST entries
        int boot = Stub(Boot, MainTraps, MainRom);
        MainRom[0x0001] = 0xC3; MainRom[0x0002] = (byte)boot; MainRom[0x0003] = (byte)(boot >> 8);
        MainRom[0x0038] = 0xC3; MainRom[0x0039] = 0x00; MainRom[0x003A] = 0x03;
        Entry(0x0008, Synchr);
        Entry(0x000C, Rdslt);
        Entry(0x0010, Chrgtr);
        Entry(0x0014, Wrslt);
        Entry(0x0018, Outdo);
        Entry(0x001C, Calslt);
        Entry(0x0020, Dcompr);
        Entry(0x0024, Enaslt);
        Entry(0x0028, Getypr);
        Entry(0x0030, Callf);
        Entry(0x003B, Initio);
        Entry(0x003E, Inifnk);
        Entry(0x0041, Disscr);
        Entry(0x0044, Enascr);
        Entry(0x0047, Wrtvdp);
        Entry(0x004A, Rdvrm);
        Entry(0x004D, Wrtvrm);
        Entry(0x0050, Setrd);
        Entry(0x0053, Setwrt);
        Entry(0x0056, Filvrm);
        Entry(0x0059, Ldirmv);
        Entry(0x005C, Ldirvm);
        Entry(0x005F, Chgmod);
        Entry(0x0062, Chgclr);
        Entry(0x0066, Nmi);
        Entry(0x0069, Clrspr);
        Entry(0x006C, Initxt);
        Entry(0x006F, Init32);
        Entry(0x0072, Inigrp);
        Entry(0x0075, Inimlt);
        Entry(0x0078, Settxt);
        Entry(0x007B, Sett32);
        Entry(0x007E, Setgrp);
        Entry(0x0081, Setmlt);
        Entry(0x0084, Calpat);
        Entry(0x0087, Calatr);
        Entry(0x008A, Gspsiz);
        Entry(0x008D, Grpprt);
        Entry(0x0090, Gicini);
        Entry(0x0093, Wrtpsg);
        Entry(0x0096, Rdpsg);
        Entry(0x0099, Strtms);
        Entry(0x009C, Chsns);
        Entry(0x009F, Chget);
        Entry(0x00A2, Chput);
        Entry(0x00A5, Lptout);
        Entry(0x00A8, Lptstt);
        Entry(0x00AB, Cnvchr);
        Entry(0x00AE, Pinlin);
        Entry(0x00B1, Pinlin);
        Entry(0x00B4, Pinlin);
        Entry(0x00B7, Breakx);
        Entry(0x00BA, Ret);
        Entry(0x00BD, Ret);
        Entry(0x00C0, Beep);
        Entry(0x00C3, Cls);
        Entry(0x00C6, Posit);
        Entry(0x00C9, Ret);
        Entry(0x00CC, Erafnk);
        Entry(0x00CF, Dspfnk);
        Entry(0x00D2, Totext);
        Entry(0x00D5, Gtstck);
        Entry(0x00D8, Gttrig);
        Entry(0x00DB, Gtpad);
        Entry(0x00DE, Gtpdl);
        Entry(0x00E1, Tapion);
        Entry(0x00E4, Tapin);
        Entry(0x00E7, Tapiof);
        Entry(0x00EA, Tapoon);
        Entry(0x00ED, Tapout);
        Entry(0x00F0, Tapoof);
        Entry(0x00F3, Stmotr);
        for (int a = 0x00F6; a <= 0x012F; a += 3) Entry(a, Ret); // the queue and graphics-pointer routines BASIC uses
        Entry(0x0132, Chgcap);
        Entry(0x0135, Chgsnd);
        Entry(0x0138, Rslreg);
        Entry(0x013B, Wslreg);
        Entry(0x013E, Rdvdp);
        Entry(0x0141, Snsmat);
        Entry(0x0144, Phydio);
        Entry(0x0147, Format);
        Entry(0x014A, Ret);
        Entry(0x014D, Ret);
        Entry(0x0150, Ret);
        Entry(0x0153, Ret);
        Entry(0x0156, Kilbuf);
        Entry(0x0159, Calbas);
        if (Msx2)
        {
            Entry(0x015C, Subrom);
            Entry(0x015F, Extrom);
            Entry(0x0162, Chkslz);
            Entry(0x0165, Chknew);
            Entry(0x0168, Ret);
            Entry(0x016B, Ret);
            Entry(0x016E, Nsetrd);
            Entry(0x0171, Nstwrt);
            Entry(0x0174, Nrdvrm);
            Entry(0x0177, Nwrvrm);
        }
        // the return points of inter-slot calls and of the start-up's cartridge calls
        _callRet = Stub(InterSlotReturn, MainTraps, MainRom);
        _bootRet = Stub(BootNext, MainTraps, MainRom);
        BuildBasicLoop();
        _stkeRet = Stub(AfterStke, MainTraps, MainRom); // after the others, so their addresses (in saved states) stay
        if (_stub >= FontAddress) throw new InvalidOperationException("BIOS stubs overlap the font");
    }

    /// <summary>The FM unit's ROM (16 KB at 4000h): the "APRLOPLL" name at 4018h that programs look for to find MSX-MUSIC
    /// (MSX2+ Technical Handbook), the rest empty; it has no BASIC extension.</summary>
    public static byte[] FmRomImage()
    {
        var r = new byte[0x4000];
        Array.Fill(r, (byte)0xFF);
        "APRLOPLL"u8.CopyTo(r.AsSpan(0x18));
        return r;
    }

    // ------------------------------------------------------------------ CPU helpers

    Z80Core.Z80 Cpu => _m.Cpu;
    byte Peek(int a) => _m.Read((ushort)a);
    void Poke(int a, byte v) => _m.Write((ushort)a, v);
    ushort PeekW(int a) => (ushort)(Peek(a) | Peek(a + 1) << 8);
    void PokeW(int a, int v) { Poke(a, (byte)v); Poke(a + 1, (byte)(v >> 8)); }

    void Push(int v)
    {
        Cpu.SP -= 2;
        PokeW(Cpu.SP, v);
    }

    ushort Pop()
    {
        ushort v = PeekW(Cpu.SP);
        Cpu.SP += 2;
        return v;
    }

    /// <summary>Time the routine takes on the real machine, roughly (so delays built from BIOS calls stay delays).</summary>
    void Cost(int cycles) => Cpu.Cycles += cycles;

    const byte FlagC = 0x01, FlagZ = 0x40, FlagS = 0x80;

    void SetCarry(bool c) => Cpu.F = c ? (byte)(Cpu.F | FlagC) : (byte)(Cpu.F & ~FlagC);
    void SetZero(bool z) => Cpu.F = z ? (byte)(Cpu.F | FlagZ) : (byte)(Cpu.F & ~FlagZ);
    bool Carry => (Cpu.F & FlagC) != 0;

    void Ret() { }

    // ------------------------------------------------------------------ start-up

    /// <summary>The start-up's cartridges still to initialise: (slot, page, INIT address).</summary>
    int[] _bootList = [];
    int _bootIndex;
    /// <summary>A cartridge's BASIC program was found (its TEXT entry): there is no BASIC to run it.</summary>
    bool _basicCart;
    /// <summary>That cartridge's slot and its program's address (TEXT).</summary>
    int _basicSlot, _basicText;

    /// <summary>Power on or reset: nothing to remember yet.</summary>
    public void PowerOn()
    {
        _bootList = [];
        _bootIndex = 0;
        _basicCart = false;
        _keyHeld = 0;
        _basicState = BasicOff;
        _textSlot = -1;
    }

    void Boot()
    {
        Cpu.Iff1 = Cpu.Iff2 = false;
        Cpu.IM = 1;
        // the PPI: port A out (slots), B in (keyboard), C out; keyboard row 0, motor off, CAPS lamp off
        _m.Out(0xAB, 0x82);
        _m.Out(0xAA, 0x50);
        // RAM in pages 2 and 3 (and, on the MSX2, the mapper's segments in their power-on order)
        int ram = _m.RamSlot;
        _m.SelectSlot(0, 0);
        _m.SelectSlot(1, 0);
        _m.SelectSlot(2, ram);
        _m.SelectSlot(3, ram);
        // the work area: cleared, hooks to RET
        for (int a = 0xF380; a < 0xFFFF; a++) Poke(a, 0);
        for (int a = HKeyi; a < 0xFFCA; a++) Poke(a, 0xC9);
        for (int a = Extbio; a < Rg8sav; a++) Poke(a, 0xC9);
        for (int p = 0; p < 4; p++)
        {
            Poke(Exptbl + p, (byte)(_m.Expanded[p] ? 0x80 : 0));
            Poke(Slttbl + p, _m.SubSlots[p]);
        }
        for (int p = 0; p < 4; p++) Poke(Ramad0 + p, SlotId(ram));
        if (Msx2)
        {
            Poke(Exbrsa, SlotId(_m.SubRomSlot));
            Poke(Romslt, 0);
        }
        InitWorkArea();
        Cpu.SP = 0xF380;
        // the PSG: tones and noise off, port A input, port B output
        WritePsg(7, 0xB8);
        WritePsg(15, 0x8F);
        InitVdp();
        // the cartridges: an "AB" header at 4000h or 8000h of every slot and subslot, initialised in slot order
        var list = new List<int>();
        for (int p = 0; p < 4; p++)
            for (int s = 0; s < (_m.Expanded[p] ? 4 : 1); s++)
            {
                int slot = p * 4 + s;
                if (slot == 0 || (Msx2 && slot == _m.SubRomSlot)) continue;
                for (int page = 1; page <= 2; page++)
                {
                    int at = page * 0x4000;
                    if (_m.ReadSlot(slot, (ushort)at) != 'A' || _m.ReadSlot(slot, (ushort)(at + 1)) != 'B') continue;
                    int init = _m.ReadSlot(slot, (ushort)(at + 2)) | _m.ReadSlot(slot, (ushort)(at + 3)) << 8;
                    int text = _m.ReadSlot(slot, (ushort)(at + 8)) | _m.ReadSlot(slot, (ushort)(at + 9)) << 8;
                    Poke(Sltatr + slot * 4 + page, (byte)((text != 0 ? 0x80 : 0) | 0x20));
                    // a program in ROM runs once the INIT routines (and H.STKE) have returned, whether or not it has an INIT
                    if (text != 0 && !_basicCart) { _basicCart = true; _basicSlot = slot; _basicText = text; }
                    list.Add(slot); list.Add(page); list.Add(init);
                }
            }
        _bootList = [.. list];
        _bootIndex = 0;
        Cpu.Iff1 = Cpu.Iff2 = true;
        BootNext();
    }

    /// <summary>Calls the next cartridge's INIT with the cartridge in its page; after the last one, the disk boot (H.STKE) or
    /// the screen without BASIC.</summary>
    void BootNext()
    {
        // back to the start-up's own page setup after each cartridge (the BIOS in pages 0 and 1, RAM in page 2)
        _m.SelectSlot(0, 0);
        _m.SelectSlot(1, 0);
        _m.SelectSlot(2, _m.RamSlot);
        while (_bootIndex + 2 < _bootList.Length)
        {
            int slot = _bootList[_bootIndex], page = _bootList[_bootIndex + 1], init = _bootList[_bootIndex + 2];
            _bootIndex += 3;
            if (init == 0) continue;
            // INIT is called the way CALSLT calls: the page holding INIT shows the cartridge's slot (some small cartridges
            // appear in every page and start in page 0, where the header's page would leave the BIOS)
            _m.SelectSlot(page, slot);
            if (init >> 14 != page) _m.SelectSlot(init >> 14, slot);
            SyncSlotTable();
            Cpu.SP = 0xF380;
            Push(_bootRet);
            Cpu.PC = (ushort)init;
            Cpu.A = SlotId(slot);
            return;
        }
        SyncSlotTable();
        Cpu.SP = 0xF376;
        if (Peek(HStke) != 0xC9)
        {
            Push(_stkeRet);
            Cpu.PC = HStke;
            return;
        }
        // a BASIC cartridge: its program runs (the TEXT entry must point into page 2, 8000h-BFFFh)
        if (_basicCart && _basicText is >= 0x8000 and < 0xC000) { StartRomBasic(_basicSlot, _basicText); return; }
        NoBasicScreen();
    }

    /// <summary>H.STKE returned: a cartridge's BASIC program runs now (Harryfox Yki no Maoh's INIT hooks H.STKE and its
    /// program follows); with none, the machine waits with the screen as the hook left it.</summary>
    void AfterStke()
    {
        _m.SelectSlot(2, _m.RamSlot);
        SyncSlotTable();
        if (_basicCart && _basicText is >= 0x8000 and < 0xC000) { StartRomBasic(_basicSlot, _basicText); return; }
        Cpu.PC = (ushort)_idle;
    }

    /// <summary>The slot ID byte of a slot (E000SSPP: bit 7 set for an expanded primary slot).</summary>
    public byte SlotId(int slot)
    {
        int p = slot >> 2, s = slot & 3;
        return _m.Expanded[p] ? (byte)(0x80 | s << 2 | p) : (byte)p;
    }

    /// <summary>The slot (primary * 4 + secondary) a slot ID names; a primary-only ID of an expanded slot takes the subslot page
    /// <paramref name="page"/> selects now.</summary>
    int SlotOf(byte id, int page)
    {
        int p = id & 3;
        if (!_m.Expanded[p]) return p * 4;
        int s = (id & 0x80) != 0 ? (id >> 2) & 3 : (_m.SubSlots[p] >> (page * 2)) & 3;
        return p * 4 + s;
    }

    void SyncSlotTable()
    {
        for (int p = 0; p < 4; p++) if (_m.Expanded[p]) Poke(Slttbl + p, _m.SubSlots[p]);
    }

    void InitWorkArea()
    {
        Poke(Linl40, 37);
        Poke(Linl32, 29);
        Poke(Linlen, 37);
        Poke(Crtcnt, 24);
        Poke(Clmlst, 14);
        // the default table addresses of SCREEN 0-3 (TXTNAM .. MLTPAT)
        int[] tables =
        [
            0x0000, 0x0000, 0x0800, 0x0000, 0x0000,
            0x1800, 0x2000, 0x0000, 0x1B00, 0x3800,
            0x1800, 0x2000, 0x0000, 0x1B00, 0x3800,
            0x0800, 0x0000, 0x0000, 0x1B00, 0x3800,
        ];
        for (int i = 0; i < tables.Length; i++) PokeW(Txtnam + i * 2, tables[i]);
        Poke(Cliksw, 1);
        Poke(Csry, 1); Poke(Csrx, 1);
        Poke(Forclr, 15); Poke(Bakclr, 4); Poke(Bdrclr, 4);
        Poke(Trgflg, 0xFF);
        PokeW(Putpnt, Keybuf); PokeW(Getpnt, Keybuf);
        // CS120 / CS240 and the tape bit lengths (as documented: 1200 baud low, high, header)
        byte[] cs = [0x53, 0x5C, 0x26, 0x2D, 0x0F, 0x25, 0x2D, 0x0E, 0x16, 0x1F];
        for (int i = 0; i < cs.Length; i++) Poke(Cs120 + i, cs[i]);
        Poke(Cgpnt, 0); PokeW(Cgpnt + 1, FontAddress);
        PokeW(Memsiz, 0xF380); PokeW(Stktop, 0xF380); PokeW(Txttab, 0x8001);
        PokeW(Bottom, 0x8000); PokeW(Himem, 0xF380);
        for (int i = 0; i < 11; i++) { Poke(Oldkey + i, 0xFF); Poke(Newkey + i, 0xFF); }
        Poke(Scncnt, 1); Poke(Repcnt, 50);
        // the RAM routines RDPRIM / WRPRIM / CLPRIM (read, write and call in a primary slot), built from their documented
        // behaviour: A = the slot register to use, D = the one to restore (RDPRIM / WRPRIM), the caller's AF on the stack (CLPRIM)
        byte[] prim =
        [
            0xD3, 0xA8, 0x5E, 0x18, 0x03,                   // F380 RDPRIM: OUT (A8h),A; LD E,(HL); JR F388h
            0xD3, 0xA8, 0x73, 0x7A, 0xD3, 0xA8, 0xC9,       // F385 WRPRIM: OUT (A8h),A; LD (HL),E; LD A,D; OUT (A8h),A; RET
            0xD3, 0xA8, 0x08, 0xCD, 0x98, 0xF3, 0x08, 0xF1, // F38C CLPRIM: OUT (A8h),A; EX AF,AF'; CALL F398h; EX AF,AF'; POP AF
            0xD3, 0xA8, 0x08, 0xC9, 0xDD, 0xE9,             //              OUT (A8h),A; EX AF,AF'; RET; F398h: JP (IX)
        ];
        for (int i = 0; i < prim.Length; i++) Poke(Rdprim + i, prim[i]);
        if (Msx2)
        {
            Poke(Dppage, 0); Poke(Acpage, 0);
        }
    }

    // ------------------------------------------------------------------ the inter-slot calls

    /// <summary>CALSLT (001Ch): calls IX in the slot of IY's high byte. Our own routines run directly; elsewhere the page is
    /// switched, the call made with a return to <see cref="InterSlotReturn"/>, which switches it back.</summary>
    void Calslt() => InterSlotCall((byte)(Cpu.IY >> 8), Cpu.IX);

    /// <summary>CALLF (RST 30h): the slot ID and the address follow the RST in the caller's code.</summary>
    void Callf()
    {
        ushort at = Pop();
        byte slot = Peek(at);
        ushort target = PeekW(at + 1);
        Push(at + 3);
        InterSlotCall(slot, target);
    }

    void InterSlotCall(byte slotId, ushort target)
    {
        int page = target >> 14;
        int slot = SlotOf(slotId, page);
        Cpu.Iff1 = Cpu.Iff2 = false;
        // a routine of BeamRacer's BIOS or SUB-ROM: run it as if called (the caller's return address is on the stack)
        if (slot == 0 && page < 2 && MainTraps[target] != null && _m.SlotOfPage(page) == 0)
        {
            Cpu.PC = target;
            return;
        }
        if (Msx2 && slot == _m.SubRomSlot && page == 0 && SubTraps[target] is { } sub)
        {
            sub();
            return; // the stub's RET returns to the caller
        }
        int old = _m.SlotOfPage(page);
        _m.SelectSlot(page, slot);
        SyncSlotTable();
        Push(page << 8 | old);
        Push(_callRet);
        Cpu.PC = target;
    }

    /// <summary>The end of an inter-slot call: the page back to its slot, and the return done here (page 0 may no longer show
    /// this ROM's RET).</summary>
    void InterSlotReturn()
    {
        int w = Pop();
        _m.SelectSlot((w >> 8) & 3, w & 15);
        SyncSlotTable();
        Cpu.PC = Pop();
    }

    /// <summary>RDSLT (000Ch): A = the byte at HL in slot A (interrupts left off, as documented).</summary>
    void Rdslt()
    {
        Cpu.A = _m.ReadSlot(SlotOf(Cpu.A, Cpu.H >> 6), Cpu.HL);
        Cpu.Iff1 = Cpu.Iff2 = false;
        Cost(120);
    }

    /// <summary>WRSLT (0014h): writes E at HL in slot A.</summary>
    void Wrslt()
    {
        _m.WriteSlot(SlotOf(Cpu.A, Cpu.H >> 6), Cpu.HL, Cpu.E);
        Cpu.Iff1 = Cpu.Iff2 = false;
        Cost(120);
    }

    /// <summary>ENASLT (0024h): selects slot A for the page of address H.</summary>
    void Enaslt()
    {
        int page = Cpu.H >> 6;
        _m.SelectSlot(page, SlotOf(Cpu.A, page));
        SyncSlotTable();
        Cpu.Iff1 = Cpu.Iff2 = false;
        Cost(150);
    }

    /// <summary>RSLREG (0138h) / WSLREG (013Bh): the primary slot register.</summary>
    void Rslreg() => Cpu.A = _m.PrimarySlots;
    void Wslreg() => _m.Out(0xA8, Cpu.A);

    /// <summary>CALBAS (0159h): calls BASIC at IX. There is no BASIC: returns.</summary>
    void Calbas() { }

    // ------------------------------------------------------------------ small routines

    /// <summary>SYNCHR (RST 08h): checks that the BASIC text character at HL is the one after the RST; BASIC-only, returns.</summary>
    void Synchr()
    {
        ushort at = Pop();
        // with BASIC running: the character at HL must be the byte after the RST; then CHRGTR
        if (_basicState != BasicOff && Peek(Cpu.HL) != Peek(at)) _callSyntax = true;
        Push(at + 1);
        if (_basicState != BasicOff) Chrgtr();
    }

    /// <summary>CHRGTR (RST 10h): the next BASIC text character; none here (A = 0, Z set).</summary>
    void Chrgtr()
    {
        if (_basicState == BasicOff) { Cpu.A = 0; SetZero(true); return; }
        // the next character of the BASIC text after HL, spaces skipped: Z at the end of a statement, carry for a digit
        do Cpu.HL++; while (Peek(Cpu.HL) == 0x20);
        byte c = Peek(Cpu.HL);
        Cpu.A = c;
        SetZero(c is 0 or (byte)':');
        SetCarry(c is >= (byte)'0' and <= (byte)'9');
    }

    /// <summary>OUTDO (RST 18h): prints A as CHPUT does.</summary>
    void Outdo() => Chput();

    /// <summary>DCOMPR (RST 20h): compares HL with DE (Z equal, C when HL is lower).</summary>
    void Dcompr()
    {
        int hl = Cpu.HL, de = Cpu.DE;
        byte f = Cpu.F;
        f = (byte)(f & ~(FlagC | FlagZ));
        if (hl == de) f |= FlagZ;
        if (hl < de) f |= FlagC;
        Cpu.F = f;
    }

    /// <summary>GETYPR (RST 28h): the type of BASIC's accumulator; integer here.</summary>
    void Getypr() => Cpu.F = (byte)((Cpu.F & ~(FlagC | FlagZ | FlagS)) | FlagS);

    void Nmi() { }

    /// <summary>INITIO (003Bh): the PSG and the PPI to their start-up state.</summary>
    void Initio()
    {
        WritePsg(7, 0xB8);
        WritePsg(15, 0x8F);
        _m.Out(0xAA, (byte)(_m.PortC & 0x0F | 0x50));
    }

    void Inifnk() { for (int i = 0; i < 160; i++) Poke(Fnkstr + i, 0); }

    void Format() => SetCarry(true);

    /// <summary>PHYDIO (0144h): goes to H.PHYD, which the disk ROM sets.</summary>
    void Phydio()
    {
        if (Peek(HPhyd) == 0xC9) { Cpu.A = 2; SetCarry(true); return; }
        Cpu.PC = HPhyd;
    }

    void Lptout() => SetCarry(false);
    void Lptstt() { Cpu.A = 0; SetZero(true); }
    void Cnvchr() => SetCarry(true);

    /// <summary>BREAKX (00B7h): carry when CTRL and STOP are held (read from the matrix directly, as documented).</summary>
    void Breakx()
    {
        bool ctrl = (_m.Keys[6] & 0x02) != 0, stop = (_m.Keys[7] & 0x10) != 0;
        SetCarry(ctrl && stop);
    }

    void Chgcap()
    {
        _m.Out(0xAB, (byte)(Cpu.A == 0 ? 0x0D : 0x0C)); // port C bit 6: 1 = lamp off
    }

    void Chgsnd() => _m.Out(0xAB, (byte)(Cpu.A == 0 ? 0x0A : 0x0B));

    void Stmotr()
    {
        // A = 0 motor on (port C bit 4 low), 1 off, FFh toggles
        int a = Cpu.A;
        bool on = a == 0xFF ? (_m.PortC & 0x10) != 0 : a == 0;
        _m.Out(0xAB, (byte)(on ? 0x08 : 0x09));
        _m.Tape.Motor = on;
    }

    /// <summary>SNSMAT (0141h): row A of the keyboard matrix (0 = pressed). Like the VDP routines (VdpEi), it returns with interrupts
    /// enabled: the documents do not say so; Exoide-Z disables them, reads the keyboard through SNSMAT and then waits for its
    /// interrupt routine's counter (docs/site/errata.md).</summary>
    void Snsmat()
    {
        int row = Cpu.A;
        byte c = _m.PortC;
        _m.Out(0xAA, (byte)((c & 0xF0) | (row & 0x0F)));
        Cpu.A = _m.In(0xA9);
        Cost(60);
        Cpu.Iff1 = Cpu.Iff2 = true;
    }

    void Kilbuf() => PokeW(Getpnt, PeekW(Putpnt));

    // ------------------------------------------------------------------ the PSG and the joysticks

    void WritePsg(int r, byte v) { _m.Out(0xA0, (byte)r); _m.Out(0xA1, v); }
    byte ReadPsg(int r) { _m.Out(0xA0, (byte)r); return _m.In(0xA2); }

    void Wrtpsg() { WritePsg(Cpu.A, Cpu.E); Cost(40); }
    void Rdpsg() { Cpu.A = ReadPsg(Cpu.A); Cost(40); }

    /// <summary>GICINI (0090h): the PSG silent, the music queues empty.</summary>
    void Gicini()
    {
        for (int r = 0; r < 14; r++) WritePsg(r, r == 7 ? (byte)0xB8 : (byte)0);
    }

    void Strtms() { }

    /// <summary>The joystick port <paramref name="port"/> (0 / 1) as the PSG reads it (0 = pressed).</summary>
    byte JoyPort(int port)
    {
        byte r15 = ReadPsg(15);
        WritePsg(15, (byte)(port == 0 ? (r15 & 0xBF) | 0x03 : r15 | 0x40 | 0x0C));
        return ReadPsg(14);
    }

    /// <summary>GTSTCK (00D5h): the direction of stick A (0 = cursor keys, 1 / 2 = joysticks) as 0-8 (1 = up, clockwise).</summary>
    void Gtstck()
    {
        int up, down, left, right;
        if (Cpu.A == 0)
        {
            byte row = (byte)~_m.Keys[8];
            up = row & 0x20; down = row & 0x40; left = row & 0x10; right = row & 0x80;
            _m.NoteInputRead();
        }
        else
        {
            byte j = JoyPort(Cpu.A == 1 ? 0 : 1);
            up = j & 1; down = j & 2; left = j & 4; right = j & 8;
        }
        bool u = up == 0, d = down == 0, l = left == 0, r = right == 0;
        Cpu.A = (u, d, l, r) switch
        {
            (true, false, false, false) => 1, (true, false, false, true) => 2, (false, false, false, true) => 3,
            (false, true, false, true) => 4, (false, true, false, false) => 5, (false, true, true, false) => 6,
            (false, false, true, false) => 7, (true, false, true, false) => 8, _ => 0,
        };
        Cost(200);
    }

    /// <summary>GTTRIG (00D8h): trigger A (0 = space, 1 / 3 = port 1 A / B, 2 / 4 = port 2 A / B): FFh pressed, else 0.</summary>
    void Gttrig()
    {
        bool down;
        int n = Cpu.A;
        if (n == 0) { down = (_m.Keys[8] & 1) != 0; _m.NoteInputRead(); }
        else
        {
            byte j = JoyPort(n is 1 or 3 ? 0 : 1);
            down = (j & (n <= 2 ? 0x10 : 0x20)) == 0;
        }
        Cpu.A = down ? (byte)0xFF : (byte)0;
        SetZero(!down);
        Cost(150);
    }

    /// <summary>GTPAD (00DBh): touch pad, light pen and (MSX2) mouse; no such device here: 0.</summary>
    void Gtpad() { Cpu.A = 0; }
    void Gtpdl() { Cpu.A = 0; }

    // ------------------------------------------------------------------ the interrupt's work

    /// <summary>The timer interrupt's work after H.TIMI (called from the handler with the VDP status in STATFL): the JIFFY
    /// counter, the trigger flags, the keyboard scan into NEWKEY / OLDKEY and the key buffer, CTRL-STOP.</summary>
    void TimerInterrupt()
    {
        PokeW(Jiffy, PeekW(Jiffy) + 1);
        int ic = PeekW(Intcnt);
        if (ic > 0) PokeW(Intcnt, ic - 1);
        // triggers and space (0 = pressed): bit 0 space, bits 4-7 port 1 A / B, port 2 A / B
        byte j1 = JoyPort(0), j2 = JoyPort(1);
        int t = 0xFF;
        if ((_m.Keys[8] & 1) != 0) t &= ~1;
        if ((j1 & 0x10) == 0) t &= ~0x10;
        if ((j1 & 0x20) == 0) t &= ~0x20;
        if ((j2 & 0x10) == 0) t &= ~0x40;
        if ((j2 & 0x20) == 0) t &= ~0x80;
        Poke(Trgflg, (byte)t);
        ScanKeyboard();
        BasicTimer();
        Cost(1500);
    }
}
