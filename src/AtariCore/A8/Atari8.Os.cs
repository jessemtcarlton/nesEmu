using Mos6502Core;
using NesCore;
using static AtariCore.Atari8Os;

namespace AtariCore;

/// <summary>
/// The built-in OS's routines (see <see cref="Atari8Os"/>): start-up (cold and warm), the boot of a cartridge, disk, cassette or
/// binary load file, the interrupt handlers, the vertical blank, SIO (disk and cassette through the media layer) and DSKINV.
/// The documented behaviour followed: De Re Atari (chapters 8 and 10), the OS user's manual's descriptions of the boot
/// process, the boot sector header (flags, sector count, load address, init address) and the device control block; the
/// Altirra Hardware Reference Manual for the hardware the OS drives. Variable names in comments are the documented equates.
/// </summary>
public sealed partial class Atari8
{
    // documented OS variables
    const int CASINI = 0x02, WARMST = 0x08, BOOTQ = 0x09, DOSVEC = 0x0A, DOSINI = 0x0C, POKMSK = 0x10, BRKKEY = 0x11, RTCLOK = 0x12,
        CRITIC = 0x42, ATRACT = 0x4D, DRKMSK = 0x4E, COLRSH = 0x4F, RAMTOP = 0x6A,
        VDSLST = 0x200, VKEYBD = 0x208, VIMIRQ = 0x216, CDTMV1 = 0x218, VVBLKI = 0x222, VVBLKD = 0x224, CDTMA1 = 0x226,
        CDTMF3 = 0x22A, SRTIMR = 0x22B, CDTMF4 = 0x22C, CDTMF5 = 0x22E, SDMCTL = 0x22F, SDLSTL = 0x230, SSKCTL = 0x232, BRKKY = 0x236,
        COLDST = 0x244, GPRIOR = 0x26F, PADDL0 = 0x270, STICK0 = 0x278, PTRIG0 = 0x27C, STRIG0 = 0x284, SHFLOK = 0x2BE,
        PCOLR0 = 0x2C0, KRPDEL = 0x2D9, KEYREP = 0x2DA, RUNAD = 0x2E0, INITAD = 0x2E2, RAMSIZ = 0x2E4, MEMTOP = 0x2E5, MEMLO = 0x2E7,
        DVSTAT = 0x2EA, CHACT = 0x2F3, CHBAS = 0x2F4, CH = 0x2FC, DDEVIC = 0x300, HATABS = 0x31A, BASICF = 0x3F8;

    /// <summary>The boot's progress (a state machine: each step may call 6502 code and come back at <see cref="BootResume"/>).</summary>
    public int BootStage;
    /// <summary>Where the boot is in the binary load file (segment index) and the disk / tape boot (next sector or record).</summary>
    public int XexSegment, BootNext, BootCount, BootAddr;
    public bool OsStarted, ColdBoot;
    /// <summary>Nothing booted: the built-in OS's memo pad runs.</summary>
    public bool InMemoPad;
    /// <summary>What the wait loop waits for (0 nothing, 1 SIO done, 2 a handler that waits for input).</summary>
    public int WaitKind;
    public long WaitUntil;
    public int WaitRetry;
    public byte SioStatus;

    void OsPowerOn()
    {
        BootStage = 0;
        XexSegment = BootNext = BootCount = BootAddr = 0;
        OsStarted = false;
        InMemoPad = false;
        WaitKind = 0;
        CioStage = 0;
        EditorReset();
    }

    bool RomVisible(int pc) => pc >= 0xC000 && OsRomOn && (pc < 0xD000 || pc >= 0xD800);

    bool OsTrap()
    {
        int pc = Cpu.PC;
        if (pc < 0xE480 || pc > WaitLoop || !RomVisible(pc)) return false;
        switch (pc)
        {
            case Cold: StartUp(); return true;
            case Warm: ColdBoot = false; StartOs(false); return true;
            case Cio: CioEnter(); return true;
            case CioResume: CioContinue(); return true;
            case Sio: SioEnter(); return true;
            case DskInv: DiskInterface(); return true;
            case SetVbv: SetVerticalBlankVector(); return true;
            case SysVbv: VerticalBlank(); return true;
            case IrqDispatch: DispatchIrq(); return true;
            case KeyIrq: KeyboardIrq(); return true;
            case BreakIrq: Ram[BRKKEY] = 0; Cpu.A = Pull(); Rti(); return true;
            case BootResume: BootStep(); return true;
            case SysVbvPushed: AfterTimer(); return true;
            case Nop: case ReturnOk: Cpu.Y = 1; Return(); return true;
            case NotOpen: Cpu.Y = 133; SetNz(Cpu.Y); Return(); return true;
            case WaitLoop: return WaitStep();
            default:
                if (pc >= EditorBase && pc < CassetteBase + 8) { HandlerEntry(pc); return true; }
                return false;
        }
    }

    /// <summary>With the user's OS: only SIO is the machine's (the drive and recorder are the media layer's, not a serial
    /// device): a call to SIOV (E459h, a documented entry) is answered here.</summary>
    bool OriginalOsTrap()
    {
        if (Cpu.PC == 0xE459 && OsRomOn) { SioEnter(false); return true; }
        return false;
    }

    // ---------------------------------------------------------------- returns

    /// <summary>RTS as the trap's end.</summary>
    void Return()
    {
        byte lo = Pull(), hi = Pull();
        Jump((ushort)((lo | hi << 8) + 1));
        Spend(6);
    }

    void Rti()
    {
        Cpu.P = (byte)(Pull() | Mos6502.FlagU);
        byte lo = Pull(), hi = Pull();
        Jump((ushort)(lo | hi << 8));
        Spend(6);
    }

    /// <summary>Calls a 6502 routine that returns (RTS) to <paramref name="resume"/>.</summary>
    void Call(int target, int resume)
    {
        Push((byte)((resume - 1) >> 8));
        Push((byte)(resume - 1));
        Jump((ushort)target);
    }

    void Jump(int a) => Cpu.Jump((ushort)a);

    void SetNz(byte v) => Cpu.P = (byte)(Cpu.P & ~(Mos6502.FlagN | Mos6502.FlagZ) | (v & 0x80) | (v == 0 ? Mos6502.FlagZ : 0));

    void Spend(int cycles)
    {
        for (int i = 0; i < cycles; i++) Tick();
    }

    ushort RamWord(int a) => (ushort)(Ram[a] | Ram[a + 1] << 8);
    void SetWord(int a, int v) { Ram[a] = (byte)v; Ram[a + 1] = (byte)(v >> 8); }

    // ---------------------------------------------------------------- start-up

    void StartUp()
    {
        bool warm = OsStarted && Ram[COLDST] == 0;
        ColdBoot = !warm;
        StartOs(!warm);
    }

    /// <summary>Cold start (memory cleared, everything from the beginning) or warm start (the Reset key: the OS's state and
    /// the screen again, the booted program's DOSINI / CASINI and the cartridge called again, then the program restarted).</summary>
    void StartOs(bool cold)
    {
        Cpu.S = 0xFF;
        Cpu.P = Mos6502.FlagU | Mos6502.FlagI;
        // the chips quiet
        for (int r = 0; r < 0x20; r++) if (r != 0x1F) Gtia.Write(r, 0);
        for (int r = 0; r < 0x10; r++) if (r != 0x0A) Antic.Write(r, 0);
        Pokey.Write(0x0F, 0);
        for (int r = 0; r < 0x0F; r++) Pokey.Write(r, 0);
        if (XlLike)
        {
            Pactl = 0x3C; PortBDdr = 0xFF; Pbctl = 0x3C;
            // the OS ROM on, BASIC off unless the user's BASIC is set (and Option is not held), the self-test off
            bool basic = _basic != null && Cart == null && (Gtia.ConsoleKeys & 4) == 0;
            PortBOut = (byte)(0xFD | (basic ? 0 : 2) | 0x80);
            Pbctl = 0x3C; WritePia(3, 0x3C);
        }
        if (cold)
        {
            for (int a = 0x08; a < 0x10000; a++)
            {
                if (a is >= 0xC000) break;
                Ram[a] = 0;
            }
            Array.Clear(ExtRam);
            BootStage = 0;
            XexSegment = 0;
            Ram[BOOTQ] = 0;
            SetWord(DOSVEC, MemoPad);
            SetWord(DOSINI, ReturnOk);
            SetWord(CASINI, ReturnOk);
        }
        else
        {
            for (int a = 0x10; a < 0x80; a++) if (a is not (DOSVEC or DOSVEC + 1 or DOSINI or DOSINI + 1)) Ram[a] = 0;
            for (int a = 0x200; a < 0x480; a++) Ram[a] = 0;
        }
        Ram[WARMST] = (byte)(cold ? 0 : 0xFF);
        Ram[COLDST] = 0xFF; // set until the boot completes
        // memory size: below a cartridge or BASIC, else to C000h
        bool left = Cart is { MapsLeft: true } || BasicOn, right = Cart is { MapsRight: true };
        int top = right ? 0x80 : left ? 0xA0 : 0xC0;
        Ram[RAMTOP] = (byte)top;
        Ram[RAMSIZ] = (byte)top;
        Ram[0x0E] = 0; Ram[0x0F] = 0; // APPMHI
        SetWord(MEMLO, 0x0700);
        if (XlLike) Ram[BASICF] = (byte)(BasicOn ? 0 : 1);
        // vectors
        SetWord(VDSLST, ReturnRti);
        for (int v = 0x202; v <= 0x214; v += 2) SetWord(v, ReturnRti);
        SetWord(0x202, PlaRti); SetWord(0x204, PlaRti); SetWord(0x206, PlaRti); // VPRCED, VINTER, VBREAK
        for (int v = 0x20A; v <= 0x214; v += 2) SetWord(v, PlaRti);
        SetWord(VKEYBD, KeyIrq);
        SetWord(VIMIRQ, IrqDispatch);
        SetWord(VVBLKI, SysVbv);
        SetWord(VVBLKD, XitVbv);
        SetWord(BRKKY, BreakIrq);
        Ram[POKMSK] = 0xC0;
        Ram[BRKKEY] = 0xFF;
        Ram[CH] = 0xFF;
        Ram[SHFLOK] = 0x40;
        Ram[KRPDEL] = 48;
        Ram[KEYREP] = 6;
        Ram[CHBAS] = 0xE0;
        Ram[CHACT] = 0x02;
        Ram[SSKCTL] = 0x03;
        Ram[DRKMSK] = 0xFE;
        Ram[PCOLR0] = 0; Ram[PCOLR0 + 1] = 0; Ram[PCOLR0 + 2] = 0; Ram[PCOLR0 + 3] = 0;
        // the device table: P: C: E: S: K:
        byte[] hat = [(byte)'P', 0x30, 0xE4, (byte)'C', 0x40, 0xE4, (byte)'E', 0x00, 0xE4, (byte)'S', 0x10, 0xE4, (byte)'K', 0x20, 0xE4];
        for (int i = 0; i < 36; i++) Ram[HATABS + i] = i < hat.Length ? hat[i] : (byte)0;
        // the IOCBs closed
        for (int i = 0; i < 8; i++)
        {
            Ram[0x340 + i * 16] = 0xFF;
            SetWord(0x346 + i * 16, NotOpen - 1);
        }
        Pokey.Write(0x0F, 0x03);
        Pokey.Write(0x0E, 0xC0);
        Antic.Write(0x0E, 0x40); // VBI on (DLIs are the program's)
        // E: on IOCB 0 (the screen editor in graphics 0)
        OpenScreen(0, 0x0C, true);
        Ram[0x340] = 6; // ICHID: the offset of E: in HATABS (the third entry)
        SetWord(0x346, EditorBase + Put - 1);
        Ram[0x342] = 3; Ram[0x34A] = 0x0C;
        EditorReset();
        Antic.Write(0x0E, 0x40);
        Cpu.P = Mos6502.FlagU; // interrupts on
        BootStage = cold ? 0 : 10;
        Spend(2000);
        Jump(BootResume);
    }

    /// <summary>RTI with A pulled (the IRQ handlers' end), and plain RTI: two bytes of ROM.</summary>
    const int PlaRti = 0xE4C8, ReturnRti = 0xE4C9;

    // ---------------------------------------------------------------- the boot (a state machine)

    bool CartLeftPresent => Cart is { MapsLeft: true } || BasicOn;
    bool CartPresent => CartLeftPresent && PeekBus(0xBFFC) == 0;


    void BootStep()
    {
        switch (BootStage)
        {
            case 0: // cartridge initialisation
                BootStage = 1;
                if (CartPresent) { Call(RamWordBus(0xBFFE), BootResume); return; }
                goto case 1;
            case 1: // the disk boots when there is no cartridge, or the cartridge asks for it
                BootStage = 3;
                if (_disk != null && (!CartPresent || (PeekBus(0xBFFD) & 1) != 0)) { StartDiskBoot(); return; }
                goto case 3;
            case 2: // the disk's sectors are being read
                DiskBootSector();
                return;
            case 3: // the cassette boots with no cartridge or disk program, when a tape is in
                BootStage = 5;
                if (_tapeRecords is { Count: > 0 } && (Ram[BOOTQ] & 1) == 0 && !CartPresent) { StartTapeBoot(); return; }
                goto case 5;
            case 4: // the boot code returned: carry set = failed
                if ((Cpu.P & Mos6502.FlagC) != 0) { BootStage = 5; goto case 5; }
                if (BootIsTape) { Ram[BOOTQ] |= 2; BootStage = 6; Call(RamWord(CASINI), BootResume); return; }
                Ram[BOOTQ] |= 1;
                BootStage = 6;
                Call(RamWord(DOSINI), BootResume);
                return;
            case 5: // a binary load file
                BootStage = 7;
                if (_program != null) { XexSegment = 0; BootStage = 8; goto case 8; }
                goto case 7;
            case 6:
                BootStage = 5;
                goto case 5;
            case 7: // run
                Ram[COLDST] = 0;
                OsStarted = true;
                if (CartPresent && (PeekBus(0xBFFD) & 4) != 0) { Jump(RamWordBus(0xBFFA)); return; }
                if ((Ram[BOOTQ] & 3) != 0 && RamWord(DOSVEC) != MemoPad) { Jump(RamWord(DOSVEC)); return; }
                Banner();
                InMemoPad = true;
                Jump(MemoPad);
                return;
            case 8: // binary load: the next segment
                XexStep();
                return;
            case 9: // binary load: RUNAD
                Ram[COLDST] = 0;
                OsStarted = true;
                Cpu.S = 0xFF;
                Call(RamWord(RUNAD), MemoPad);
                return;
            case 10: // warm start: the cartridge's init, the booted program's init, then run
                BootStage = 11;
                if (CartPresent) { Call(RamWordBus(0xBFFE), BootResume); return; }
                goto case 11;
            case 11:
                BootStage = 12;
                if ((Ram[BOOTQ] & 1) != 0) { Call(RamWord(DOSINI), BootResume); return; }
                if ((Ram[BOOTQ] & 2) != 0) { Call(RamWord(CASINI), BootResume); return; }
                goto case 12;
            case 12:
                BootStage = 7;
                if (_program != null && RamWord(RUNAD) != 0 && (Ram[BOOTQ] & 3) == 0) { BootStage = 9; goto case 9; }
                goto case 7;
        }
    }

    ushort RamWordBus(int a) => (ushort)(PeekBus(a) | PeekBus(a + 1) << 8);

    [NesCore.NonState] readonly byte[] _sector = new byte[256];
    public bool BootIsTape;

    void StartDiskBoot()
    {
        BootIsTape = false;
        // the boot reads through the disk interface as drive 1: the DCB is left so (boot code calls SIOV with it)
        Ram[DDEVIC] = 0x31;
        Ram[DDEVIC + 1] = 1;
        Ram[DDEVIC + 2] = 0x52;
        Ram[DDEVIC + 3] = 0x40;
        SetWord(DDEVIC + 4, 0);
        Ram[DDEVIC + 6] = 3;
        SetWord(DDEVIC + 8, 128);
        SetWord(DDEVIC + 10, 1);
        var r = _disk!.Read(1, _sector.AsSpan(0, 128), Cpu.Cycles);
        if (!r.Ok) { BootStage = 3; Jump(BootResume); return; }
        BootCount = Math.Max(1, (int)_sector[1]);
        BootAddr = _sector[2] | _sector[3] << 8;
        SetWord(DOSINI, _sector[4] | _sector[5] << 8);
        BootNext = 1;
        BootStage = 2;
        WaitThen(SectorCycles(128), BootResume);
    }

    void DiskBootSector()
    {
        if (BootNext > BootCount)
        {
            BootStage = 4;
            Cpu.P &= unchecked((byte)~Mos6502.FlagC);
            Call(BootAddr + 6, BootResume);
            return;
        }
        var r = _disk!.Read(BootNext, _sector.AsSpan(0, 128), Cpu.Cycles);
        if (!r.Ok) { BootStage = 3; Jump(BootResume); return; }
        for (int i = 0; i < 128; i++) WriteBus((BootAddr + (BootNext - 1) * 128 + i) & 0xFFFF, _sector[i]);
        BootNext++;
        WaitThen(SectorCycles(128), BootResume);
    }

    void StartTapeBoot()
    {
        BootIsTape = true;
        var recs = _tapeRecords!;
        var first = recs[0];
        if (first.Length < 3 + 6) { BootStage = 5; Jump(BootResume); return; }
        BootCount = Math.Max(1, (int)first[4]);
        BootAddr = first[5] | first[6] << 8;
        SetWord(CASINI, first[7] | first[8] << 8);
        for (int n = 0; n < BootCount && n < recs.Count; n++)
            for (int i = 0; i < 128 && 3 + i < recs[n].Length; i++) WriteBus((BootAddr + n * 128 + i) & 0xFFFF, recs[n][3 + i]);
        TapeRecord = BootCount;
        BootStage = 4;
        Cpu.P &= unchecked((byte)~Mos6502.FlagC);
        Call(BootAddr + 6, BootResume);
    }

    /// <summary>The next record the cassette handler reads.</summary>
    public int TapeRecord;

    void XexStep()
    {
        var segs = AtariXex.Segments(_program!);
        if (XexSegment >= segs.Count)
        {
            BootStage = RamWord(RUNAD) != 0 ? 9 : 7;
            if (BootStage == 7 && segs.Count > 0) { SetWord(RUNAD, segs[0].Start); BootStage = 9; }
            Jump(BootResume);
            return;
        }
        var s = segs[XexSegment++];
        if (XexSegment == 1) SetWord(RUNAD, 0);
        SetWord(INITAD, 0);
        for (int a = s.Start; a <= s.End; a++) WriteBus(a & 0xFFFF, _program![s.Offset + a - s.Start]);
        int init = RamWord(INITAD);
        int cycles = SectorCycles(s.End - s.Start + 1);
        if (init != 0) { WaitThenCall(cycles, init); return; }
        WaitThen(cycles, BootResume);
    }

    // ---------------------------------------------------------------- waiting (SIO transfers, input) with the CPU running

    public int WaitResume, WaitCall;

    /// <summary>Lets <paramref name="cycles"/> pass in the wait loop (interrupts run), then continues at <paramref name="resume"/>.</summary>
    void WaitThen(int cycles, int resume)
    {
        WaitKind = 3;
        WaitUntil = Cpu.Cycles + cycles;
        WaitResume = resume;
        WaitCall = 0;
        Jump(WaitLoop);
    }

    void WaitThenCall(int cycles, int call)
    {
        WaitThen(cycles, BootResume);
        WaitCall = call;
    }

    bool WaitStep()
    {
        switch (WaitKind)
        {
            case 1: // SIO
                if (Cpu.Cycles < WaitUntil) return false;
                WaitKind = 0;
                SioFinish();
                return true;
            case 2: // a handler waiting for input: try it again
                if (!InputReady()) return false;
                WaitKind = 0;
                Jump((ushort)WaitRetry);
                return true;
            case 3:
                if (Cpu.Cycles < WaitUntil) return false;
                WaitKind = 0;
                if (WaitCall != 0) { int c = WaitCall; WaitCall = 0; Call(c, WaitResume); }
                else Jump((ushort)WaitResume);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Cycles an SIO transfer of <paramref name="bytes"/> takes at 19,200 baud (10 bits a byte, plus the command frame
    /// and the drive's answer).</summary>
    static int SectorCycles(int bytes) => (bytes + 10) * 932;

    // ---------------------------------------------------------------- SIO

    /// <summary>Sees every SIO command (device, command, aux / sector, status): the investigation tools'; null normally.</summary>
    [NonState] public Action<int, int, int, byte>? SioLog;

    void SioEnter(bool wait = true)
    {
        int dev = Ram[DDEVIC], unit = Ram[DDEVIC + 1], cmd = Ram[DDEVIC + 2], dir = Ram[DDEVIC + 3];
        int buf = RamWord(DDEVIC + 4), len = RamWord(DDEVIC + 8), aux = RamWord(DDEVIC + 10);
        _ = dir;
        byte status = 138; // timeout: no such device
        int cycles = 2000;
        if (dev + unit - 1 == 0x31 && _disk != null) (status, cycles) = DiskCommand(cmd, buf, len, aux); // the drive: DDEVIC + DUNIT - 1
        else if (dev == 0x60 && _tapeRecords != null) (status, cycles) = TapeCommand(cmd, buf, len);
        SioStatus = status;
        SioLog?.Invoke(dev + unit - 1, cmd, aux, status);
        if (!wait) { SioFinish(); return; }
        WaitKind = 1;
        WaitUntil = Cpu.Cycles + cycles;
        Jump(WaitLoop);
    }

    void SioFinish()
    {
        byte st = SioStatus;
        Ram[DDEVIC + 3] = st;
        Cpu.Y = st;
        SetNz(st);
        Cpu.P = (byte)(Cpu.P & ~Mos6502.FlagC | (st >= 0x80 ? Mos6502.FlagC : 0));
        Return();
    }

    (byte, int) DiskCommand(int cmd, int buf, int len, int sector)
    {
        var d = _disk!;
        switch (cmd)
        {
            case 0x52: // read
            {
                int n = Math.Min(d.SizeOf(sector), 256);
                // the command frame and the drive's acknowledgement go first; then the drive finds the sector and sends it (its
                // bytes, a checksum and the completion byte)
                if (d is AtxDisk atx) atx.HeadTrack = HeadTrack;
                var r = d.Read(sector, _sector.AsSpan(0, n), Cpu.Cycles);
                if (d is AtxDisk atx2) HeadTrack = atx2.HeadTrack;
                Ram[DVSTAT + 1] = (byte)~r.Fdc;
                // a plain image does not say where its sectors are: about two sectors a turn, as the 810's interleave gives
                int cycles = d is AtxDisk ? r.Wait + ReturnCycles * n / 128 : 186000 * n / 128;
                if (!r.Ok && r.Fdc == 0x10) return (144, r.Wait + 2000);
                for (int i = 0; i < Math.Min(n, len == 0 ? n : len); i++) WriteBus((buf + i) & 0xFFFF, _sector[i]);
                return (r.Ok ? (byte)1 : (byte)144, cycles);
            }
            case 0x57: case 0x50: // write (with / without verify)
            {
                if (!d.Writable || _media.WriteProtected(SlotDisk)) { Ram[DVSTAT + 1] = 0xBF; return (144, SectorCycles(128)); }
                int n = d.SizeOf(sector);
                for (int i = 0; i < n; i++) _sector[i] = PeekBus((buf + i) & 0xFFFF);
                return (d.Write(sector, _sector.AsSpan(0, n)) ? (byte)1 : (byte)144, SectorCycles(n));
            }
            case 0x53: // status: drive status, controller status (inverted), format timeout, unused
            {
                byte s0 = (byte)(0x10 | (d.SectorSize == 256 ? 0x20 : 0) | (!d.Writable || _media.WriteProtected(SlotDisk) ? 0x08 : 0));
                ReadOnlySpan<byte> st = [s0, 0xFF, 0xE0, 0x00]; // a span: no array per call (consolebench counts allocations)
                for (int i = 0; i < 4; i++) WriteBus((buf + i) & 0xFFFF, st[i]);
                return (1, SectorCycles(4));
            }
            case 0x21: case 0x22: // format: every sector zeroed
            {
                if (!d.Writable || _media.WriteProtected(SlotDisk)) return (144, SectorCycles(128));
                var zero = new byte[d.SectorSize];
                for (int s = 1; s <= d.SectorCount; s++) d.Write(s, zero.AsSpan(0, d.SizeOf(s)));
                for (int i = 0; i < 128; i++) WriteBus((buf + i) & 0xFFFF, 0xFF);
                return (1, 1789773);
            }
            default:
                return (139, SectorCycles(0)); // NAK
        }
    }

    /// <summary>The 810 computing the checksum and sending a 128-byte sector (74.06 ms, Altirra Hardware Reference Manual table
    /// 56).</summary>
    const int ReturnCycles = 132550;
    /// <summary>The track the drive's head is over (track images time their reads by it).</summary>
    public int HeadTrack;

    (byte, int) TapeCommand(int cmd, int buf, int len)
    {
        if (cmd != 0x52) return (139, 2000);
        var recs = _tapeRecords!;
        if (TapeRecord >= recs.Count) return (138, 2000);
        var rec = recs[TapeRecord++];
        int n = Math.Min(len == 0 ? 131 : len, rec.Length);
        for (int i = 0; i < n; i++) WriteBus((buf + i) & 0xFFFF, rec[i]);
        // 600 baud: about 3,000 cycles a bit
        return (1, Math.Min(rec.Length * 30000, 4_000_000));
    }

    /// <summary>DSKINV: the disk device control block's defaults (device 31h, the size by sector number), then SIO.</summary>
    void DiskInterface()
    {
        Ram[DDEVIC] = 0x31;
        if (Ram[DDEVIC + 1] == 0) Ram[DDEVIC + 1] = 1;
        int cmd = Ram[DDEVIC + 2];
        Ram[DDEVIC + 3] = (byte)(cmd is 0x57 or 0x50 or 0x21 ? 0x80 : 0x40);
        Ram[DDEVIC + 6] = 15;
        int sector = RamWord(DDEVIC + 10);
        int size = cmd == 0x53 ? 4 : _disk?.SizeOf(sector) ?? 128;
        SetWord(DDEVIC + 8, size);
        SioEnter();
    }

    // ---------------------------------------------------------------- interrupts and the vertical blank

    void DispatchIrq()
    {
        // entered from JMP (VIMIRQ) with nothing pushed: the dispatcher pushes A and calls the vector; the handlers end PLA RTI
        Push(Cpu.A);
        int pending = ~Pokey.Irqst & Pokey.Irqen & 0xFF;
        ReadOnlySpan<(int bit, int vector)> order =
            [(0x20, 0x20A), (0x10, 0x20C), (0x08, 0x20E), (0x40, VKEYBD), (0x80, BRKKY), (0x01, 0x210), (0x02, 0x212), (0x04, 0x214)];
        Spend(12);
        foreach (var (bit, vector) in order)
        {
            if ((pending & bit) == 0) continue;
            Pokey.Write(0x0E, (byte)(Ram[POKMSK] & ~bit));
            Pokey.Write(0x0E, Ram[POKMSK]);
            Jump(RamWord(vector));
            return;
        }
        // a BRK: the B flag of the pushed status
        if ((PeekBus(0x100 | (byte)(Cpu.S + 2)) & Mos6502.FlagB) != 0) { Jump(RamWord(0x206)); return; }
        Jump(PlaRti);
    }

    void KeyboardIrq()
    {
        byte code = Pokey.Kbcode;
        if (code == 0x9F) Ram[0x2FF] ^= 0xFF; // Control-1: SSFLAG (stop / start the screen)
        else if ((code & 0x3F) == 0x11) Ram[0x2DC] = 0x11; // HELPFG
        else
        {
            Ram[CH] = code;
            Ram[SRTIMR] = Ram[KRPDEL];
        }
        Ram[ATRACT] = 0;
        Spend(30);
        Cpu.A = Pull();
        Rti();
    }

    void SetVerticalBlankVector()
    {
        int which = Cpu.A, v = Cpu.Y | Cpu.X << 8;
        if (which is >= 1 and <= 5) SetWord(CDTMV1 + (which - 1) * 2, v);
        else if (which == 6) SetWord(VVBLKI, v);
        else if (which == 7) SetWord(VVBLKD, v);
        Spend(20);
        Return();
    }

    /// <summary>SYSVBV (entered from the NMI with A, X, Y pushed): stage 1 (the clock, attract mode, timer 1), stage 2 unless
    /// the interrupted code was critical (shadow registers to the chips, controllers to their shadows, timers 2-5, key
    /// repeat), then JMP (VVBLKD).</summary>
    void VerticalBlank()
    {
        if (++Ram[RTCLOK + 2] == 0 && ++Ram[RTCLOK + 1] == 0) Ram[RTCLOK]++;
        if (Ram[RTCLOK + 2] == 0 && Ram[ATRACT] < 0x80) Ram[ATRACT]++;
        if (Ram[ATRACT] >= 0x80) { Ram[DRKMSK] = 0xF6; Ram[COLRSH] = Ram[RTCLOK + 1]; }
        else { Ram[DRKMSK] = 0xFE; Ram[COLRSH] = 0; }
        int timer1 = TickTimer(CDTMV1);
        // the pushed status (S+4: Y, X, A, then P) says whether the interrupted code had I set
        bool critical = Ram[CRITIC] != 0 || (PeekBus(0x100 | (byte)(Cpu.S + 4)) & Mos6502.FlagI) != 0;
        if (!critical)
        {
            Antic.Write(2, Ram[SDLSTL]);
            Antic.Write(3, Ram[SDLSTL + 1]);
            Antic.Write(0, Ram[SDMCTL]);
            Antic.Write(1, Ram[CHACT]);
            Antic.Write(9, Ram[CHBAS]);
            Gtia.Write(0x1B, Ram[GPRIOR]);
            for (int i = 0; i < 9; i++) Gtia.Write(0x12 + i, (byte)((Ram[PCOLR0 + i] ^ Ram[COLRSH]) & Ram[DRKMSK]));
            for (int i = 0; i < 8; i++) Ram[PADDL0 + i] = Pokey.Read(i);
            Pokey.Write(0x0B, 0);
            byte pa = PeekPia(0);
            Ram[STICK0] = (byte)(pa & 0x0F);
            Ram[STICK0 + 1] = (byte)(pa >> 4);
            if (Model == Atari8Model.Atari800)
            {
                byte pb = PeekPia(1);
                Ram[STICK0 + 2] = (byte)(pb & 0x0F);
                Ram[STICK0 + 3] = (byte)(pb >> 4);
            }
            else { Ram[STICK0 + 2] = Ram[STICK0]; Ram[STICK0 + 3] = Ram[STICK0 + 1]; }
            for (int i = 0; i < 4; i++) Ram[STRIG0 + i] = Gtia.Read(0x10 + i);
            for (int i = 0; i < 8; i++) Ram[PTRIG0 + i] = 1;
            Pokey.Write(0x0F, Ram[SSKCTL]);
            if (TickTimer(0x21A) == 2) _vbiCalls |= 2;
            for (int t = 0; t < 3; t++)
            {
                int v = 0x21C + t * 2;
                int flag = t switch { 0 => CDTMF3, 1 => CDTMF4, _ => CDTMF5 };
                if (TickTimer(v) == 2) Ram[flag] = 0;
            }
            // key repeat: while the key is held, the code again every KEYREP frames
            if (Pokey.KeyHeld && Ram[SRTIMR] != 0 && --Ram[SRTIMR] == 0)
            {
                Ram[CH] = Pokey.Kbcode;
                Ram[SRTIMR] = Ram[KEYREP];
            }
            if (!Pokey.KeyHeld) Ram[SRTIMR] = 0;
        }
        Spend(critical ? 60 : 400);
        if (timer1 == 2) _vbiCalls |= 1;
        VbiCritical = critical;
        AfterTimer();
    }

    /// <summary>The timer routines the vertical blank still has to call (bit 0 CDTMA1, bit 1 CDTMA2), and whether it exits
    /// after stage 1 only.</summary>
    public int _vbiCalls;
    public bool VbiCritical;

    /// <summary>Counts a timer down: 0 idle, 1 counting, 2 it reached zero this frame.</summary>
    int TickTimer(int v)
    {
        int t = RamWord(v);
        if (t == 0) return 0;
        t--;
        SetWord(v, t);
        return t == 0 ? 2 : 1;
    }

    /// <summary>Calls the timer routines due (each returns here), then leaves through VVBLKD (XITVBV when critical).</summary>
    void AfterTimer()
    {
        if ((_vbiCalls & 1) != 0) { _vbiCalls &= ~1; Call(RamWord(CDTMA1), SysVbvPushed); return; }
        if ((_vbiCalls & 2) != 0) { _vbiCalls &= ~2; Call(RamWord(CDTMA1 + 2), SysVbvPushed); return; }
        Jump(VbiCritical ? XitVbv : RamWord(VVBLKD));
    }
}
