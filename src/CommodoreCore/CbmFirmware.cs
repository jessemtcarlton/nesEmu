using Mos6502Core;
using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

/// <summary>Which machine the firmware runs on.</summary>
public enum CbmKind { Vic20, C64 }

/// <summary>What BeamRacer's firmware needs from the machine it runs in.</summary>
public interface ICbmFirmwareHost
{
    CbmKind Kind { get; }
    Mos6502 Cpu { get; }
    /// <summary>A CPU-view read with side effects (I/O registers).</summary>
    byte Read(ushort address);
    void Write(ushort address, byte value);
    /// <summary>The RAM under any ROM (LOAD writes there, as the real LOAD does on the C64).</summary>
    byte RamPeek(ushort address);
    void RamPoke(ushort address, byte value);
    InputKeyboard Keyboard { get; }
    /// <summary>The machine is a PAL one (timers, banner).</summary>
    bool Pal { get; }
    /// <summary>VIC-20 memory: the BASIC start, the top of BASIC memory and the screen page (C64: 0801h, A000h, 04h).</summary>
    (ushort BasicStart, ushort BasicEnd, byte ScreenPage) Memory { get; }
    /// <summary>Loads a program file: device 1 = the tape (the next program matching), 8-11 = disk drives. Null and an error
    /// number (4 file not found, 5 device not present) when it cannot.</summary>
    CbmProgram? LoadFile(int device, string name, out int error);
    /// <summary>Saves a program; returns 0 or a KERNAL error number.</summary>
    int SaveFile(int device, string name, ushort start, byte[] data);
    /// <summary>A disk's directory as the drive returns it for "$" (a BASIC program), or null.</summary>
    byte[]? Directory(int device);
    /// <summary>The drive's status line ("00, OK,00,00"), and a command for it (channel 15).</summary>
    string DriveStatus(int device);
    void DriveCommand(int device, string command);
    /// <summary>The machine's I/O chips to their power-on state as the reset routine leaves them (timers for the 60 Hz interrupt,
    /// the video chip's registers, the ports).</summary>
    void InitIo();
    /// <summary>The video chip's registers for the screen at HIBASE (0288h), as the screen editor's start-up sets them (CINT; IOINIT
    /// does them too).</summary>
    void InitVideo();
    /// <summary>The timer of the 60 Hz interrupt, running with its interrupt enabled (IOINIT; on the C64 also CINT at FF81h, which the
    /// original KERNAL, run as a black box, leaves with CIA 1's timer A running, while its E518h entry leaves the timer alone).</summary>
    void StartIrqTimer();
}

/// <summary>
/// BeamRacer's own VIC-20 / C64 firmware (KERNAL and BASIC), written from the documented KERNAL jump table, vectors, zero page
/// and BASIC V2 language (Programmer's Reference Guides, C64-wiki; docs/cleanroom/COMMODORE.md). The routines are C# called
/// from small stubs in the ROM image: when the CPU is about to execute a stub's first byte (the machine asks <see cref="TryTrap"/>
/// before every instruction while the ROM is visible) the routine runs, then sends the CPU to the stub's RTS, or to its wait
/// loop when it must wait for time to pass (a key, a BASIC delay), or elsewhere. The documented entry points that programs call
/// or chain to directly (the jump table at FF81h-FFF3h, the IRQ / NMI / BRK entries and their well-known handler addresses,
/// the RAM vectors at 0314h-0333h) are where programs expect them, and the routines keep their state in the documented
/// zero-page and page-2 locations, so programs that read or hook them work.
/// <para>The disk routines talk to the drives at file level (the machine's virtual drive), not over the serial bus: programs
/// load, save and read files, but disk fast loaders need the user's own KERNAL with the true 1541. The tape LOAD decodes the
/// standard tape blocks from the tape's pulses and leaves the tape after them, so a turbo loader the program starts goes on
/// reading the real signal.</para>
/// </summary>
public sealed partial class CbmFirmware
{
    [NonState] ICbmFirmwareHost _host = null!;
    [NonState] readonly CbmKind _kind;
    [NonState] readonly Dictionary<ushort, Trap> _traps = [];
    [NonState] readonly byte[] _kernal = new byte[0x2000], _basic = new byte[0x2000];
    [NonState] readonly bool[] _isTrap = new bool[0x2000];

    /// <summary>The KERNAL ROM image (E000h-FFFFh).</summary>
    public byte[] Kernal => _kernal;
    /// <summary>The BASIC ROM image (C64 A000h-BFFFh, VIC-20 C000h-DFFFh).</summary>
    public byte[] Basic => _basic;

    enum Trap
    {
        Reset, Nmi, Brk, Cold, Warm, BasicStep, SysReturn,
        Cint, Ioinit, Ramtas, Restor, Vector, Setmsg, Second, Tksa, Memtop, Membot, Scnkey, Settmo, Acptr, Ciout, Untlk, Unlsn,
        Listen, Talk, Readst, Setlfs, Setnam, Open, Close, Chkin, Chkout, Clrchn, Chrin, Chrout, Load, Save, Settim, Rdtim, Stop,
        Getin, Clall, Udtim, Screen, Plot, Iobase, ClearScreen, ResetAfterCartridge, InitEditor, IrqAfterClock, StopKey, InitVic, ColourPointer, SetMemtop,
        BasicVectors, BasicRam, BasicBanner, BasicMainLoop,
    }

    // well-known addresses per machine
    [NonState] readonly ushort _resetAt, _irqEntry, _irqMain, _irqExit, _nmiEntry, _nmiMain, _nmiExit, _brkAt, _basicBase;
    [NonState] ushort _nextStub = 0xE100, _delayLoop;

    public CbmFirmware(CbmKind kind)
    {
        _kind = kind;
        if (kind == CbmKind.C64)
        {
            (_resetAt, _irqEntry, _irqMain, _irqExit, _nmiEntry, _nmiMain, _nmiExit, _brkAt) = (0xFCE2, 0xFF48, 0xEA31, 0xEA81, 0xFE43, 0xFE47, 0xFEBC, 0xFE66);
            _basicBase = 0xA000;
        }
        else
        {
            (_resetAt, _irqEntry, _irqMain, _irqExit, _nmiEntry, _nmiMain, _nmiExit, _brkAt) = (0xFD22, 0xFF72, 0xEABF, 0xEB18, 0xFEA9, 0xFEAD, 0xFF56, 0xFED2);
            _basicBase = 0xC000;
        }
        BuildRom();
    }

    /// <summary>Connects the firmware to its machine.</summary>
    public void Attach(ICbmFirmwareHost host) => _host = host ?? throw new ArgumentNullException(nameof(host));

    // ------------------------------------------------------------------ the ROM image

    void Put(ushort at, params byte[] code)
    {
        foreach (byte b in code) _kernal[at++ - 0xE000] = b;
    }

    // a stub: [trap: NOP] [JMP stub] [RTS] — the routine runs at the NOP; "wait" goes to the JMP, "done" to the RTS
    void Stub(ushort at, Trap t)
    {
        _traps[at] = t;
        _isTrap[at - 0xE000] = true;
        Put(at, 0xEA, 0x4C, (byte)at, (byte)(at >> 8), 0x60);
    }

    ushort NewStub(Trap t)
    {
        ushort at = _nextStub;
        _nextStub += 5;
        Stub(at, t);
        return at;
    }

    [NonState] readonly Dictionary<Trap, ushort> _stubOf = [];

    ushort StubOf(Trap t) => _stubOf.TryGetValue(t, out var a) ? a : _stubOf[t] = NewStub(t);

    void BuildRom()
    {
        Array.Fill(_kernal, (byte)0xEA);
        // the copyright-free signature of the image
        var sig = "BEAMRACER CBM FIRMWARE"u8;
        sig.CopyTo(_kernal.AsSpan(0x0010));
        // delay loop for BASIC statements: DEX / BNE back / JMP (the BASIC step stub)
        _delayLoop = 0xE080;
        ushort step = StubOf(Trap.BasicStep);
        Put(_delayLoop, 0xCA, 0xD0, 0xFD, 0x4C, (byte)step, (byte)(step >> 8));
        StubOf(Trap.SysReturn);

        // reset, IRQ, NMI, BRK at their documented addresses
        Stub(_resetAt, Trap.Reset);
        // the C64's reset routine just after its cartridge check: 16 KB cartridges (Miner 2049er, Lunar Leeper, Sammy Lightfoot)
        // give FCEFh as their own start vector at 8000h, so the KERNAL sets the machine up and then starts them through the
        // BASIC cold start vector at A000h, which is their ROMH. FCEFh jumps to that stub so that FCF2h can hold the reset's JSR to
        // IOINIT: Jumpman Junior finds IOINIT by reading the word at the reset vector + 11h (FCF3h), as on the original
        if (_kind == CbmKind.C64)
        {
            const ushort after = 0xFCF5; // a fixed free place: the other stubs, and the RAM vectors in states, stay where they were
            Stub(after, Trap.ResetAfterCartridge);
            Put(0xFCEF, 0x4C, after & 0xFF, after >> 8, 0x20, 0xA3, 0xFD);
        }
        // IRQ entry: PHA TXA PHA TYA PHA TSX LDA 0104,X AND #10 BEQ +3 JMP (0316) JMP (0314)
        Put(_irqEntry, 0x48, 0x8A, 0x48, 0x98, 0x48, 0xBA, 0xBD, 0x04, 0x01, 0x29, 0x10, 0xF0, 0x03, 0x6C, 0x16, 0x03, 0x6C, 0x14, 0x03);
        // the IRQ routine: JSR UDTIM (the clock) first, the rest 3 bytes on; Kindercomp hooks 0314h to EA34h, skipping the clock
        Put(_irqMain, 0x20, 0xEA, 0xFF);
        Stub((ushort)(_irqMain + 3), Trap.IrqAfterClock);
        Put(_irqExit, 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x40); // PLA TAY PLA TAX PLA RTI
        if (_kind == CbmKind.Vic20) Put((ushort)(_irqExit - 3), 0xAD, 0x24, 0x91); // EB15: LDA 9124 (acknowledges VIA 2's timer) then the exit
        // EA7E: LDA DC0D (acknowledges CIA 1) then the exit; BadLands' and Cyberball's handlers end with JMP EA7E, and an IRQ handler
        // doing that on the original (black box) is not entered again until the next timer underflow
        else Put((ushort)(_irqExit - 3), 0xAD, 0x0D, 0xDC);
        Put(_nmiEntry, 0x78, 0x6C, 0x18, 0x03); // SEI, JMP (0318)
        Put(_nmiMain, 0x48, 0x8A, 0x48, 0x98, 0x48); // PHA TXA PHA TYA PHA, then the routine
        Stub((ushort)(_nmiMain + 5), Trap.Nmi);
        Put(_nmiExit, 0x68, 0xA8, 0x68, 0xAA, 0x68, 0x40);
        Stub(_brkAt, Trap.Brk);

        // the jump table
        (ushort At, Trap T, ushort Vector)[] table =
        [
            (0xFF81, Trap.Cint, 0), (0xFF84, Trap.Ioinit, 0), (0xFF87, Trap.Ramtas, 0), (0xFF8A, Trap.Restor, 0), (0xFF8D, Trap.Vector, 0),
            (0xFF90, Trap.Setmsg, 0), (0xFF93, Trap.Second, 0), (0xFF96, Trap.Tksa, 0), (0xFF99, Trap.Memtop, 0), (0xFF9C, Trap.Membot, 0),
            (0xFF9F, Trap.Scnkey, 0), (0xFFA2, Trap.Settmo, 0), (0xFFA5, Trap.Acptr, 0), (0xFFA8, Trap.Ciout, 0), (0xFFAB, Trap.Untlk, 0),
            (0xFFAE, Trap.Unlsn, 0), (0xFFB1, Trap.Listen, 0), (0xFFB4, Trap.Talk, 0), (0xFFB7, Trap.Readst, 0), (0xFFBA, Trap.Setlfs, 0),
            (0xFFBD, Trap.Setnam, 0), (0xFFC0, Trap.Open, 0x031A), (0xFFC3, Trap.Close, 0x031C), (0xFFC6, Trap.Chkin, 0x031E),
            (0xFFC9, Trap.Chkout, 0x0320), (0xFFCC, Trap.Clrchn, 0x0322), (0xFFCF, Trap.Chrin, 0x0324), (0xFFD2, Trap.Chrout, 0x0326),
            (0xFFDB, Trap.Settim, 0), (0xFFDE, Trap.Rdtim, 0), (0xFFE1, Trap.Stop, 0x0328), (0xFFE4, Trap.Getin, 0x032A),
            (0xFFE7, Trap.Clall, 0x032C), (0xFFEA, Trap.Udtim, 0), (0xFFED, Trap.Screen, 0), (0xFFF0, Trap.Plot, 0), (0xFFF3, Trap.Iobase, 0),
        ];
        foreach (var (at, t, vec) in table)
        {
            // the VIC-20's table starts at FF8Ah: CINT / IOINIT / RAMTAS (FF81h-FF87h) are the C64's additions, and the VIC-20's
            // IRQ entry (FF72h-FF84h) sits where they would be
            if (_kind == CbmKind.Vic20 && at < 0xFF8A) continue;
            ushort s = StubOf(t);
            if (vec != 0) Put(at, 0x6C, (byte)vec, (byte)(vec >> 8)); // JMP (vector): programs hook the vector
            else Put(at, 0x4C, (byte)s, (byte)(s >> 8));
        }
        // the routines behind the table that cartridges call directly in their start-up (the reset sequence the guides and
        // C64-wiki document: RAMTAS, RESTOR, IOINIT, CINT), the screen editor's clear-screen and start-up (E518h) entries, and on the
        // C64 the keyboard scan (EA87h, SCNKEY's routine) and the clock update's STOP key part (F6BCh) that 64 Doctor calls, and the
        // VIC-II set-up alone (E5A0h: the Fun Play / Power Play cartridges call it; the original, run as a black box, sets the video
        // registers there and leaves HIBASE, the CIAs and the screen alone; the VIC-20's is E5C3h, which Tomarc the Barbarian calls),
        // and the colour RAM pointer F3h / F4h set from the screen line pointer D1h / D2h (C64 EA24h, VIC-20 EAB2h: Menagerie; the
        // original, run as a black box, gives D800h / 9400h + the line's offset within its 1 KB), and on the C64 MEMTOP's setting half
        // at FE2Dh (Ninja Remix: X / Y into 0283h / 0284h whatever the carry, as the original does)
        (ushort At, Trap T)[] inner = _kind == CbmKind.C64
            ? [(0xFD50, Trap.Ramtas), (0xFD15, Trap.Restor), (0xFDA3, Trap.Ioinit), (0xFF5B, Trap.Cint), (0xE544, Trap.ClearScreen), (0xE518, Trap.InitEditor),
               (0xEA87, Trap.Scnkey), (0xF6BC, Trap.StopKey), (0xE5A0, Trap.InitVic), (0xEA24, Trap.ColourPointer),
               (0xFE2D, Trap.SetMemtop)]
            : [(0xFD8D, Trap.Ramtas), (0xFD52, Trap.Restor), (0xFDF9, Trap.Ioinit), (0xE518, Trap.Cint), (0xE55F, Trap.ClearScreen),
               (0xE5C3, Trap.InitVic), (0xEAB2, Trap.ColourPointer)];
        foreach (var (at, t) in inner) Stub(at, t);
        // BASIC's cold start in parts, as cartridges that hold a BASIC program call them (C64-wiki's memory map names them):
        // initialize the BASIC vectors, initialize BASIC's RAM, print the start-up message, and the main loop the cold start ends
        // in; States and Capitals Tutorial (C64) calls E453h, E3BFh, E422h, then sets TXTTAB to its program, puts RUN in the
        // keyboard buffer and jumps to E39Dh; Kindercomp (VIC-20) calls E45Bh, E3A4h, E404h, then jumps to C474h in BASIC (traced
        // on the originals as black boxes: the addresses they call, nothing of the ROMs). The VIC-20's C474h jumps to a stub at a
        // fixed free place (E39Dh: new stubs from E100h upward would move the others)
        (ushort At, Trap T)[] basic = _kind == CbmKind.C64
            ? [(0xE453, Trap.BasicVectors), (0xE3BF, Trap.BasicRam), (0xE422, Trap.BasicBanner), (0xE39D, Trap.BasicMainLoop)]
            : [(0xE45B, Trap.BasicVectors), (0xE3A4, Trap.BasicRam), (0xE404, Trap.BasicBanner), (0xE39D, Trap.BasicMainLoop)];
        foreach (var (at, t) in basic) Stub(at, t);
        // LOAD: STX C3 / STY C4 / JMP (0330). SAVE (E008h): the documented contract is A = zero-page address of the start-address pointer
        // (C1h / C2h), X / Y = end address (AEh / AFh); the stub stores X / Y there, reads the start pointer from zero page at A and
        // jumps to the SAVE vector at 0332h. Written from that contract, not from the original's bytes (not compared: no ROM bytes read)
        // STX AE / STY AF / TAX / LDA 00,X / STA C1 / LDA 01,X / STA C2 / JMP (0332)
        Put(0xFFD5, 0x4C, 0x00, 0xE0);
        Put(0xFFD8, 0x4C, 0x08, 0xE0);
        Put(0xE000, 0x86, 0xC3, 0x84, 0xC4, 0x6C, 0x30, 0x03);
        Put(0xE008, 0x86, 0xAE, 0x84, 0xAF, 0xAA, 0xB5, 0x00, 0x85, 0xC1, 0xB5, 0x01, 0x85, 0xC2, 0x6C, 0x32, 0x03);
        StubOf(Trap.Load);
        StubOf(Trap.Save);
        if (_kind == CbmKind.C64)
        {
            KeyTables();
            // RESTOR's table of the RAM vectors 0314h-0333h at its documented place (C64-wiki memory map: FD30h); the Action Replay
            // cartridges copy it to 0314h themselves instead of calling RESTOR
            var v = DefaultVectors();
            for (int i = 0; i < v.Length; i++) Put((ushort)(0xFD30 + i * 2), (byte)v[i], (byte)(v[i] >> 8));
        }
        // hardware vectors
        Put(0xFFFA, (byte)_nmiEntry, (byte)(_nmiEntry >> 8), (byte)_resetAt, (byte)(_resetAt >> 8), (byte)_irqEntry, (byte)(_irqEntry >> 8));
        // BASIC ROM: cold / warm start vectors at its first bytes (programs jump through them)
        ushort cold = StubOf(Trap.Cold), warm = StubOf(Trap.Warm);
        _basic[0] = (byte)cold; _basic[1] = (byte)(cold >> 8); _basic[2] = (byte)warm; _basic[3] = (byte)(warm >> 8);
        if (_kind == CbmKind.Vic20) { _basic[0x0474] = 0x4C; _basic[0x0475] = 0x9D; _basic[0x0476] = 0xE3; } // C474h: JMP E39D, the main loop
        "BEAMRACER BASIC"u8.CopyTo(_basic.AsSpan(0x10));
    }

    /// <summary>The CPU is about to execute <paramref name="pc"/> with the KERNAL ROM visible there: runs the firmware routine
    /// that starts at that address, if any. True when one ran (the machine then checks again instead of stepping the CPU,
    /// as the routine has moved the CPU on).</summary>
    public bool TryTrap(ushort pc)
    {
        if (pc < 0xE000 || !_isTrap[pc - 0xE000]) return false;
        var t = _traps[pc];
        var c = _host.Cpu;
        _stub = pc;
        c.PC = (ushort)(pc + 4); // default: done, the stub's RTS
        Run(t);
        return true;
    }

    [NonState] ushort _stub;

    /// <summary>The routine has to wait: the CPU loops through the stub (3 cycles) and the routine runs again.</summary>
    void Wait() => _host.Cpu.PC = (ushort)(_stub + 1);

    void Jump(ushort to) => _host.Cpu.PC = to;

    void Done(bool carry) { var c = _host.Cpu; c.P = (byte)(carry ? c.P | Mos6502.FlagC : c.P & ~Mos6502.FlagC); }

    void SetNz(byte v) { var c = _host.Cpu; c.P = (byte)((c.P & ~(Mos6502.FlagZ | Mos6502.FlagN)) | (v == 0 ? Mos6502.FlagZ : 0) | (v & 0x80)); }

    byte Peek(int a) => _host.Read((ushort)a);
    void Poke(int a, int v) => _host.Write((ushort)a, (byte)v);
    ushort Word(int a) => (ushort)(Peek(a) | Peek(a + 1) << 8);
    void PokeWord(int a, int v) { Poke(a, v & 0xFF); Poke(a + 1, (v >> 8) & 0xFF); }

    // documented locations (C64 and VIC-20 share them)
    const int Status = 0x90, StopFlag = 0x91, VerifyFlag = 0x93, MsgFlag = 0x9D, Jiffy = 0xA0, FnLen = 0xB7, La = 0xB8, Sa = 0xB9, Fa = 0xBA,
        FnAdr = 0xBB, LoadEnd = 0xAE, StartAdr = 0xC1, LoadAdr = 0xC3, Lstx = 0xC5, Ndx = 0xC6, Rvs = 0xC7, Sfdx = 0xCB, Blnsw = 0xCC,
        Blnct = 0xCD, Gdbln = 0xCE, Blnon = 0xCF, Pnt = 0xD1, Pntr = 0xD3, Qtsw = 0xD4, Tblx = 0xD6, Insrt = 0xD8, Ldtb1 = 0xD9,
        Dfltn = 0x99, Dflto = 0x9A, Ldtnd = 0x98, Lat = 0x0259, Fat = 0x0263, Sat = 0x026D, Keyd = 0x0277, Memstr = 0x0281, Memsiz = 0x0283,
        Color = 0x0286, Gdcol = 0x0287, Hibase = 0x0288, Xmax = 0x0289, Rptflg = 0x028A, Kount = 0x028B, Delay = 0x028C, Shflag = 0x028D,
        Lstshf = 0x028E, Mode = 0x0291, Cinv = 0x0314;

    void Run(Trap t)
    {
        var c = _host.Cpu;
        switch (t)
        {
            case Trap.Reset: ResetRoutine(); break;
            case Trap.ResetAfterCartridge: c.S = 0xFF; ColdReset(); break;
            case Trap.IrqAfterClock: IrqRoutine(); break;
            case Trap.Nmi: NmiRoutine(); break;
            case Trap.Brk: c.S = 0xFF; WarmStart(); break;
            case Trap.Cold: ColdBasic(); break;
            case Trap.BasicVectors: BasicVectors(); break;
            case Trap.BasicRam: BasicRam(); break;
            case Trap.BasicBanner: BasicBanner(); break;
            case Trap.BasicMainLoop: BasicMainLoop(); break;
            case Trap.Warm: WarmStart(); break;
            case Trap.BasicStep: BasicStep(); break;
            case Trap.SysReturn: SysReturned(); break;
            case Trap.Cint: // the guides: CINT sets up the video chip and the screen editor
                _host.InitVideo();
                if (_kind == CbmKind.C64) _host.StartIrqTimer();
                InitScreen();
                break;
            case Trap.InitEditor: _host.InitVideo(); InitScreen(); break;
            case Trap.ClearScreen: ScreenOut(147); break;
            case Trap.Ioinit: _host.InitIo(); break;
            case Trap.Ramtas: Ramtas(); break;
            case Trap.Restor: RestoreVectors(); break;
            case Trap.Vector:
            {
                int at = c.X | c.Y << 8;
                for (int i = 0; i < 32; i++)
                    if ((c.P & Mos6502.FlagC) != 0) Poke(at + i, Peek(Cinv + i)); else Poke(Cinv + i, Peek(at + i));
                break;
            }
            case Trap.Setmsg: Poke(MsgFlag, c.A); break;
            case Trap.Memtop:
                if ((c.P & Mos6502.FlagC) != 0) { c.X = Peek(Memsiz); c.Y = Peek(Memsiz + 1); } else { Poke(Memsiz, c.X); Poke(Memsiz + 1, c.Y); }
                break;
            case Trap.Membot:
                if ((c.P & Mos6502.FlagC) != 0) { c.X = Peek(Memstr); c.Y = Peek(Memstr + 1); } else { Poke(Memstr, c.X); Poke(Memstr + 1, c.Y); }
                break;
            case Trap.Scnkey: ScanKeyboard(); break;
            case Trap.Settmo: break;
            case Trap.Readst: c.A = Peek(Status); SetNz(c.A); break;
            case Trap.Setlfs: Poke(La, c.A); Poke(Fa, c.X); Poke(Sa, c.Y); break;
            case Trap.Setnam: Poke(FnLen, c.A); Poke(FnAdr, c.X); Poke(FnAdr + 1, c.Y); break;
            case Trap.Open: Done(OpenFile() is int e1 && e1 != 0 ? Fail(e1) : false); break;
            case Trap.Close: CloseFile(c.A); Done(false); break;
            case Trap.Chkin: { int e = Chkin(c.X); Done(e != 0 && Fail(e)); break; }
            case Trap.Chkout: { int e = Chkout(c.X); Done(e != 0 && Fail(e)); break; }
            case Trap.Clrchn: Poke(Dfltn, 0); Poke(Dflto, 3); break;
            case Trap.Chrin: Chrin(); break;
            case Trap.Chrout:
            {
                // the screen editor's output ends with CLI on both machines (the originals, run as a black box, return from CHROUT to
                // the screen with I clear for printable and control characters alike); Trashman's title waits on the jiffy clock after
                // printing with interrupts still off from the reset
                bool screen = Peek(Dflto) == 3;
                Chrout(c.A); Done(false);
                if (screen) c.P &= unchecked((byte)~Mos6502.FlagI);
                break;
            }
            case Trap.Load: LoadRoutine(); break;
            case Trap.Save: SaveRoutine(); break;
            case Trap.Settim: Poke(Jiffy, c.Y); Poke(Jiffy + 1, c.X); Poke(Jiffy + 2, c.A); break;
            case Trap.Rdtim: c.Y = Peek(Jiffy); c.X = Peek(Jiffy + 1); c.A = Peek(Jiffy + 2); break;
            case Trap.Stop:
                if (Peek(StopFlag) == 0x7F) { Clrchn(); Poke(Ndx, 0); c.P |= Mos6502.FlagZ; } else c.P &= unchecked((byte)~Mos6502.FlagZ);
                break;
            case Trap.Getin: Getin(); break;
            case Trap.Clall: Poke(Ldtnd, 0); Clrchn(); break;
            case Trap.Udtim: TickClock(); StopKey(); break;
            case Trap.StopKey: StopKey(); break;
            case Trap.InitVic:
                _host.InitVideo();
                // the VIC-20's E5C3h leaves the screen at its fixed default (9002h = 16h, 9005h = C0h with HIBASE 77h, the original run
                // as a black box); CINT moves it to HIBASE afterwards
                if (_kind == CbmKind.Vic20) { Poke(0x9002, Peek(0x9002) & 0x7F); Poke(0x9005, 0xC0); }
                break;
            case Trap.SetMemtop: Poke(Memsiz, c.X); Poke(Memsiz + 1, c.Y); break;
            case Trap.ColourPointer: PokeWord(0xF3, (_kind == CbmKind.C64 ? 0xD800 : 0x9400) | (Word(Pnt) & 0x3FF)); break;
            case Trap.Screen: c.X = (byte)Columns; c.Y = (byte)Rows; break;
            case Trap.Plot:
                if ((c.P & Mos6502.FlagC) != 0) { c.X = Peek(Tblx); c.Y = Peek(Pntr); }
                else { Poke(Tblx, Math.Min((int)c.X, Rows - 1)); Poke(Pntr, Math.Min((int)c.Y, Columns * 2 - 1)); SetLine(); }
                break;
            case Trap.Iobase: if (_kind == CbmKind.C64) { c.X = 0x00; c.Y = 0xDC; } else { c.X = 0x10; c.Y = 0x91; } break;
            // serial bus primitives: the drives are reached at file level, so these only keep the documented status
            case Trap.Listen: case Trap.Talk: _busDevice = c.A & 0x1F; _busOut.Clear(); Poke(Status, 0); Done(false); break;
            case Trap.Second: case Trap.Tksa: _busSecondary = c.A; break;
            case Trap.Ciout: _busOut.Add(c.A); Done(false); break;
            case Trap.Unlsn:
                if ((_busSecondary & 0x0F) == 15 && _busOut.Count > 0) _host.DriveCommand(_busDevice, Petscii.ToText(_busOut.ToArray()));
                _busOut.Clear();
                break;
            case Trap.Acptr: c.A = 13; Poke(Status, 0x40); Done(false); break;
            case Trap.Untlk: break;
        }
    }

    [NonState] readonly List<byte> _busOut = [];
    [NonState] int _busDevice, _busSecondary;

    bool Fail(int error) { _host.Cpu.A = (byte)error; return true; }

    void Clrchn() { Poke(Dfltn, 0); Poke(Dflto, 3); }

    // ------------------------------------------------------------------ reset, IRQ, NMI

    void ResetRoutine()
    {
        var c = _host.Cpu;
        c.S = 0xFF;
        c.P = (byte)((c.P | Mos6502.FlagI) & ~Mos6502.FlagD);
        // a cartridge that starts itself (C64: "CBM80" at 8004h; VIC-20: "A0CBM" at A004h) gets the chips as the reset line left
        // them: the original KERNAL, run as a black box, enters it with the processor port's DDR at 0, CIA 1's timers stopped and
        // its interrupts masked. The cartridge calls IOINIT itself; a timer started here would interrupt it through a 0314h
        // vector nobody has set yet.
        if (_kind == CbmKind.C64 && Peek(0x8004) == 0xC3 && Peek(0x8005) == 0xC2 && Peek(0x8006) == 0xCD && Peek(0x8007) == 0x38 && Peek(0x8008) == 0x30)
        {
            Jump(Word(0x8000));
            return;
        }
        if (_kind == CbmKind.Vic20 && Peek(0xA004) == 0x41 && Peek(0xA005) == 0x30 && Peek(0xA006) == 0xC3 && Peek(0xA007) == 0xC2 && Peek(0xA008) == 0xCD)
        {
            Jump(Word(0xA000));
            return;
        }
        ColdReset();
    }

    // the reset after the cartridge check: I/O, RAM test, vectors, the screen, then BASIC's cold start through its vector
    void ColdReset()
    {
        var c = _host.Cpu;
        _host.InitIo();
        Ramtas();
        RestoreVectors();
        _host.InitVideo(); // again, now that RAMTAS has set HIBASE
        InitScreen();
        c.P &= unchecked((byte)~Mos6502.FlagI);
        Jump(Word(_basicBase)); // BASIC's cold start, through its vector
    }

    void Ramtas()
    {
        for (int a = 0x0002; a < 0x0100; a++) Poke(a, 0);
        for (int a = 0x0200; a < 0x0400; a++) Poke(a, 0);
        var (start, end, screen) = _host.Memory;
        PokeWord(Memstr, (ushort)(start - 1) & 0xFF00);
        PokeWord(Memsiz, end);
        Poke(Hibase, screen);
        PokeWord(0xB2, 0x033C); // the tape buffer
    }

    void RestoreVectors()
    {
        var v = DefaultVectors();
        for (int i = 0; i < v.Length; i++) PokeWord(Cinv + i * 2, v[i]);
    }

    /// <summary>The RAM vectors 0314h-0333h as RESTOR sets them: IRQ, BRK, NMI, the ten I/O routines, USRCMD, LOAD, SAVE.</summary>
    ushort[] DefaultVectors()
    {
        Trap[] io = [Trap.Open, Trap.Close, Trap.Chkin, Trap.Chkout, Trap.Clrchn, Trap.Chrin, Trap.Chrout, Trap.Stop, Trap.Getin, Trap.Clall];
        var v = new ushort[16];
        v[0] = _irqMain; v[1] = _brkAt; v[2] = _nmiMain;
        for (int i = 0; i < io.Length; i++) v[3 + i] = StubOf(io[i]);
        v[13] = _brkAt; // USRCMD
        v[14] = StubOf(Trap.Load);
        v[15] = StubOf(Trap.Save);
        return v;
    }

    /// <summary>The 60 Hz interrupt after the clock update (JSR UDTIM at the routine's start): cursor blink, keyboard; then the
    /// documented exit.</summary>
    void IrqRoutine()
    {
        BlinkCursor();
        ScanKeyboard();
        // acknowledge the timer that raised it
        if (_kind == CbmKind.C64) Peek(0xDC0D); else Peek(0x9124);
        Jump(_irqExit);
    }

    void TickClock()
    {
        int t = Peek(Jiffy) << 16 | Peek(Jiffy + 1) << 8 | Peek(Jiffy + 2);
        if (++t >= 0x4F1A01) t = 0; // 24 hours of sixtieths
        Poke(Jiffy, t >> 16); Poke(Jiffy + 1, t >> 8); Poke(Jiffy + 2, t);
    }

    void NmiRoutine()
    {
        // a cartridge's own NMI (C64 "CBM80": through 8002h)
        if (_kind == CbmKind.C64 && Peek(0x8004) == 0xC3 && Peek(0x8005) == 0xC2 && Peek(0x8006) == 0xCD) { Jump(Word(0x8002)); return; }
        if (_kind == CbmKind.Vic20 && Peek(0xA004) == 0x41 && Peek(0xA005) == 0x30 && Peek(0xA006) == 0xC3) { Jump(Word(0xA002)); return; }
        bool restore = _kind == CbmKind.C64 ? (Peek(0xDD0D) & 0x80) == 0 : (Peek(0x911D) & 0x02) != 0;
        if (_kind == CbmKind.Vic20) Peek(0x9111); // reading port A acknowledges RESTORE (CA1)
        // RUN/STOP + RESTORE: back to BASIC with the I/O and screen set up again
        if (restore && Peek(StopFlag) == 0x7F)
        {
            _host.InitIo();
            RestoreVectors();
            InitScreen();
            _host.Cpu.S = 0xFF;
            WarmStart();
            return;
        }
        Jump(_nmiExit);
    }

    // ------------------------------------------------------------------ KERNAL LOAD / SAVE

    string FileName() => Petscii.ToText(Bytes(Word(FnAdr), Peek(FnLen)));

    byte[] Bytes(int at, int n) { var b = new byte[n]; for (int i = 0; i < n; i++) b[i] = Peek(at + i); return b; }

    void LoadRoutine()
    {
        var c = _host.Cpu;
        Poke(VerifyFlag, c.A);
        Poke(Status, 0);
        int dev = Peek(Fa);
        string name = FileName();
        if (dev is 0 or 3) { c.A = 9; Done(true); return; } // ILLEGAL DEVICE
        if (dev != 1 && name.Length == 0) { c.A = 8; Done(true); return; } // MISSING FILE NAME
        var p = name == "$" && dev >= 8 ? (_host.Directory(dev) is { } d ? CbmProgram.FromPrg("$", d) : null) : _host.LoadFile(dev, name, out _);
        int err = p == null ? (dev >= 8 && _host.Directory(dev) == null ? 5 : 4) : 0;
        if (p == null) { if (dev == 1) Poke(Status, 0x04); c.A = (byte)err; Done(true); return; }
        int at = Peek(Sa) == 0 ? Word(LoadAdr) : p.LoadAddress;
        bool verify = Peek(VerifyFlag) != 0;
        for (int i = 0; i < p.Data.Length && at + i < 0x10000; i++)
        {
            if (verify) { if (_host.RamPeek((ushort)(at + i)) != p.Data[i]) Poke(Status, 0x10); }
            else _host.RamPoke((ushort)(at + i), p.Data[i]);
        }
        int end = Math.Min(0xFFFF, at + p.Data.Length);
        PokeWord(LoadEnd, end);
        c.X = (byte)end; c.Y = (byte)(end >> 8);
        Poke(Status, Peek(Status) | 0x40);
        Done(false);
    }

    void SaveRoutine()
    {
        var c = _host.Cpu;
        int start = Word(StartAdr), end = Word(LoadEnd);
        int dev = Peek(Fa);
        string name = FileName();
        if (dev is 0 or 3) { c.A = 9; Done(true); return; }
        if (dev >= 8 && name.Length == 0) { c.A = 8; Done(true); return; }
        var data = new byte[Math.Max(0, end - start)];
        for (int i = 0; i < data.Length; i++) data[i] = _host.RamPeek((ushort)(start + i));
        int e = _host.SaveFile(dev, name, (ushort)start, data);
        if (e != 0) { c.A = (byte)e; Done(true); return; }
        Done(false);
    }
}
