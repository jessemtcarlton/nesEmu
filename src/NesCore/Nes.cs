namespace NesCore;

/// <summary>Video/CPU timing. Dendy = UMC famiclone timing (PAL-like 312-line frame and 26.6 MHz master clock, ÷15 CPU clock,
/// vblank NMI at line 291, NTSC APU tables).</summary>
public enum Region { Ntsc, Pal, Dendy }

/// <summary>
/// The NES motherboard: owns the chips, the CPU address bus, the master clock and DMA.
///
/// TIMING MODEL (NTSC): master clock = 21.477272 MHz. CPU cycle = 12 master clocks, PPU dot = 4 master clocks.
/// Every call to CpuRead/CpuWrite is exactly ONE CPU cycle. The CPU must perform every bus access a real
/// 6502 performs (including dummy reads/writes) and nothing else; time only advances through those calls.
/// A cycle is split around the bus access (as in Mesen): for a read, the PPU is advanced 5 master clocks before
/// the access and 7 after; for a write 7 before and 5 after. The APU and mapper are clocked once per cycle
/// (at cycle start). At the end of every cycle the CPU samples its interrupt lines (Cpu.PollInterrupts).
/// </summary>
public sealed partial class Nes
{
    public readonly Cpu Cpu;
    public readonly Ppu Ppu;
    public readonly Apu Apu;
    /// <summary>Standard pads 1-4 (3/4 are used by the Four Score / Famicom 4-player adapter). See Nes.Input.cs.</summary>
    public readonly Controller[] Pads = { new Controller(), new Controller(), new Controller(), new Controller() };
    [NonState] public readonly Zapper Zapper;
    public readonly byte[] Ram = new byte[0x800];

    public Cartridge? Cart { get; private set; }
    /// <summary>Vs. System coin/DIP inputs (null for other consoles). Not part of save states.</summary>
    [NonState] public VsSystem? Vs;
    /// <summary>Game Genie / RAM cheats (not part of save states).</summary>
    [NonState] public readonly CheatSet Cheats = new();
    /// <summary>RAM-search address list (frozen values re-written each frame; not part of save states).</summary>
    [NonState] public readonly WatchList Watch = new();
    public Mapper Mapper => Cart!.Mapper;
    /// <summary>HD pack audio replacement registers (null = no pack audio; see HdPacks/HdAudio.cs).</summary>
    [NonState] public HdPacks.HdAudio? HdAudio;

    /// <summary>Total CPU cycles executed since power on.</summary>
    public long CycleCount;
    /// <summary>Master clock (in master-clock ticks) at the current point within the CPU cycle.</summary>
    public long MasterClock;
    long _ppuClock;
    /// <summary>Video/CPU timing standard. NTSC: CPU = 12 master clocks, PPU dot = 4. PAL: CPU = 16, PPU dot = 5 (3.2 dots per CPU cycle).</summary>
    public Region Region = Region.Ntsc;
    int _ppuDiv = 4, _startClk = 6, _endClk = 6;
    /// <summary>PPU/CPU phase alignment in master clocks (subtracted from the PPU target).</summary>
    public int PpuOffset = 1;

    /// <summary>Last value seen on the CPU data bus (open bus).</summary>
    public byte OpenBus;
    /// <summary>
    /// The 2A03's internal data bus. Every CPU read/write updates it, $4015 reads update ONLY it (not the external bus,
    /// OpenBus), and DMC DMA fetches update only the external bus. $4015 bit 5 comes from here
    /// (AccuracyCoin "Internal Data Bus" 2/3).
    /// </summary>
    byte _internalBus;

    // ---- DMA state (Mesen-style unified OAM/DMC DMA unit) ----
    bool _needHalt, _needDummyRead, _spriteDmaTransfer, _dmcDmaRunning, _abortDmcDma;
    byte _spriteDmaPage;
    /// <summary>Last $4016 write, applied to the controller ports at the end of the next APU get cycle.</summary>
    byte _out4016;
    bool _strobePending;

    public Nes()
    {
        Cheats.Watch = Watch;
        Cpu = new Cpu(this);
        Zapper = new Zapper(this);
        FourScore = new FourScore(Pads);
        Ppu = new Ppu(this);
        Apu = new Apu(this);
    }

    public bool IsLoaded => Cart != null;

    public void LoadCartridge(Cartridge cart)
    {
        Cart = cart;
        Region = ConsoleRevisions.EffectiveRegion(CpuRevision, PpuRevision, cart.Region);
        // PlayChoice-10 / Vs. System: RGB PPU with a hardware palette (Auto PPU revision), plus Vs. front-panel inputs
        ApplyRevisionTraits();
        Vs = cart.Console == ConsoleType.VsSystem ? new VsSystem(this) : null;
        foreach (var pad in Pads) pad.SwapStartSelect = Vs != null;
        PowerOn();
    }

    /// <summary>
    /// Chip revisions of the emulated console (see <see cref="ConsoleRevisions"/>). Part of save states (a state restores the
    /// revisions it was made with). Change them with <see cref="SetRevisions"/>; Auto/Auto is the long-standing default.
    /// </summary>
    public CpuRevision CpuRevision;
    public PpuRevision PpuRevision;

    /// <summary>
    /// Selects the chip revisions. With a cartridge loaded the console is power-cycled (a revision can change the video timing),
    /// unless <paramref name="powerCycle"/> is false (the caller then powers on itself, e.g. before a movie).
    /// </summary>
    public void SetRevisions(CpuRevision cpu, PpuRevision ppu, bool powerCycle = true)
    {
        CpuRevision = cpu; PpuRevision = ppu;
        if (Cart == null) return;
        Region = ConsoleRevisions.EffectiveRegion(cpu, ppu, Cart.Region);
        ApplyRevisionTraits();
        if (powerCycle) PowerOn();
    }

    /// <summary>Pushes the PPU revision's switches (and the RGB palette / register swap) into the PPU, and the APU tables.</summary>
    void ApplyRevisionTraits()
    {
        var t = ConsoleRevisions.Ppu(PpuRevision);
        Ppu.SetTraits(t);
        if (t.RgbType == -2) Ppu.SetRgbPpu(Cart!.RgbPaletteTable(), Cart.Ppu2C05Swap);
        else Ppu.SetRgbPpu(t.RgbType >= 0 ? Palettes.BuildForRgbPpu(t.RgbType) : null, t.SwapCtrlMask == true);
        Apu.RefreshTables();
    }

    /// <summary>After a state load: re-derive the non-state parts of the console model when the state's revisions/timing differ.</summary>
    static (int PpuDiv, int StartClk, int EndClk) ClocksFor(Region r) => r switch
    {
        Region.Pal => (5, 8, 8),
        Region.Dendy => (5, 7, 8),
        _ => (4, 6, 6),
    };

    /// <summary>Checked after a save state is applied (states come from files and netplay hosts): clock dividers and the PPU
    /// position must be ones this console can be in. A state with, say, the PPU clock far ahead of the master clock made
    /// RunFrame loop forever.</summary>
    internal bool StateIsConsistent()
    {
        if (!Enum.IsDefined(Region)) return false;
        long lead = _ppuClock - MasterClock;
        return (_ppuDiv, _startClk, _endClk) == ClocksFor(Region) && (uint)PpuOffset <= 16 && lead is >= -64 and <= 64
            && Ppu.StateIsConsistent(Region) && Apu.StateIsConsistent();
    }

    void AfterStateLoad(Region region, CpuRevision cpu, PpuRevision ppu)
    {
        if (region != Region || cpu != CpuRevision || ppu != PpuRevision) ApplyRevisionTraits();
    }

    public void PowerOn()
    {
        Array.Clear(Ram);
        CycleCount = 0;
        LagCount = 0; LagFrame = false;
        MasterClock = 0;
        _ppuClock = 0;
        // master clocks per CPU cycle: NTSC 12 (6+6), PAL 16 (8+8), Dendy 15 (7+8, as in Mesen 2); PPU dot: 4 / 5 / 5
        (_ppuDiv, _startClk, _endClk) = ClocksFor(Region);
        OpenBus = _internalBus = 0;
        _needHalt = _needDummyRead = _spriteDmaTransfer = _dmcDmaRunning = _abortDmcDma = _strobePending = false;
        Mapper.Reset(true);
        Ppu.Reset(true);
        Apu.Reset(true);
        Cpu.Reset(true);
    }

    /// <summary>Soft reset (reset button).</summary>
    public void Reset()
    {
        _needHalt = _needDummyRead = _spriteDmaTransfer = _dmcDmaRunning = _abortDmcDma = false;
        Mapper.Reset(false);
        Ppu.Reset(false);
        Apu.Reset(false);
        Cpu.Reset(false);
    }

    [NonState] Debugger? _dbg;
    /// <summary>True while any enabled watchpoint exists (checked once per bus cycle).</summary>
    /// <summary>True when the bus must report accesses: debugger watchpoints/CDL (<see cref="_dbgWatch"/>) and/or script hooks.</summary>
    [NonState] internal bool DbgWatch;
    [NonState] bool _dbgWatch;
    /// <summary>Script/embedding hooks (Lua). Null = zero cost. Exec hooks are polled per instruction only while <see cref="IBusHooks.ExecMask"/> is non-null.</summary>
    [NonState] IBusHooks? _hooks;
    public IBusHooks? Hooks
    {
        get => _hooks;
        set { _hooks = value; DbgWatch = _dbgWatch || (value?.WantsAccess ?? false); }
    }
    internal void SetDbgWatch(bool on) { _dbgWatch = on; DbgWatch = on || (_hooks?.WantsAccess ?? false); }
    /// <summary>Call after the hook set changed (hooks added/removed).</summary>
    public void HooksChanged() { DbgWatch = _dbgWatch || (_hooks?.WantsAccess ?? false); }
    byte OnBusWatch(ushort addr, byte v, bool write)
    {
        if (_dbgWatch) _dbg!.OnAccess(addr, v, write);
        return _hooks != null ? _hooks.OnAccess(addr, v, write) : v;
    }
    /// <summary>Called when an attached debugger stops (scripts' codeBreak event). The handler may resume the debugger.</summary>
    [NonState] public Action? DebugBreakHook;
    /// <summary>Code/Data logger hook; non-null only while the debugger is logging (PPU pattern fetches report to it).</summary>
    [NonState] internal Cdl? CdlHook;
    /// <summary>Attached debugger or null. Not part of save states.</summary>
    public Debugger? Debugger => _dbg;

    public void AttachDebugger(Debugger d) { _dbg?.OnDetach(); _dbg = d; d.Rebuild(); }
    public void DetachDebugger() { _dbg?.OnDetach(); _dbg = null; }

    /// <summary>
    /// Runs until the PPU signals a completed frame (start of vblank). Returns true when the frame completed, false if
    /// an attached debugger stopped mid-frame (call again after resuming the debugger to continue the same frame).
    /// </summary>
    public bool RunFrame()
    {
        if (Cart == null) return true;
        LagBeginFrame();
        bool done = RunFrameCore();
        if (done) LagEndFrame();
        return done;
    }

    bool RunFrameCore()
    {
        if (Cheats.HasFreeze) Cheats.ApplyFreeze(this);
        if (_dbg != null) return _dbg.RunFrame();
        long frame = Ppu.FrameCount;
        var exec = _hooks?.ExecMask;
        if (exec != null)
        {
            while (Ppu.FrameCount == frame)
            {
                ushort pc = Cpu.PC;
                if (exec[pc]) _hooks!.OnExec(pc);
                Cpu.Step();
            }
            return true;
        }
        while (Ppu.FrameCount == frame)
            Cpu.Step();
        return true;
    }

    // =====================================================================================
    //  CPU bus (each call = one CPU cycle)
    // =====================================================================================

    public byte CpuRead(ushort addr)
    {
        if (_needHalt) ProcessPendingDma(addr, false);
        StartCycle(true);
        byte v = ReadBus(addr);
        EndCycle(true);
        if (DbgWatch) v = OnBusWatch(addr, v, false);
        return v;
    }

    /// <summary>Opcode fetch (first cycle of an instruction): the only read on which a PAL 2A07 starts a DMA.</summary>
    public byte CpuReadOpcode(ushort addr)
    {
        if (_needHalt) ProcessPendingDma(addr, true);
        StartCycle(true);
        byte v = ReadBus(addr);
        EndCycle(true);
        if (DbgWatch) v = OnBusWatch(addr, v, false);
        return v;
    }

    public void CpuWrite(ushort addr, byte value)
    {
        StartCycle(false);
        WriteBus(addr, value);
        EndCycle(false);
        if (DbgWatch) OnBusWatch(addr, value, true);
    }

    /// <summary>The current CPU cycle is a write (valid in <see cref="Mapper.CpuCycle"/>; J.Y. Company "CPU write" IRQ source).</summary>
    [NonState] public bool CycleIsWrite;

    void StartCycle(bool forRead)
    {
        CycleIsWrite = !forRead;
        MasterClock += forRead ? _startClk - 1 : _startClk + 1;
        CycleCount++;
        RunPpu();
        // The 2A03's OUT0 pin (controller strobe) only follows the $4016 register at the start of an APU "put" cycle
        // (even CycleCount, as in ProcessPendingDma / Apu.Step), after the PPU has caught up to it (Mesen 2 ProcessWrites
        // in ProcessCpuClock). A 1-cycle $4016 pulse (DEC $4016) that is overwritten before then never reaches the
        // controllers (AccuracyCoin "Controller Strobing" 3/4).
        if (_strobePending && (CycleCount & 1) == 0) { _strobePending = false; StrobePorts(_out4016); }
        Mapper.CpuCycle();
        Apu.Step();
    }

    void EndCycle(bool forRead)
    {
        MasterClock += forRead ? _endClk + 1 : _endClk - 1;
        RunPpu();
        Cpu.PollInterrupts();
    }

    void RunPpu()
    {
        long target = MasterClock - PpuOffset;
        while (_ppuClock + _ppuDiv <= target)
        {
            Ppu.Step();
            _ppuClock += _ppuDiv;
        }
    }

    /// <summary>Interrupt request line (active high here): APU frame/DMC IRQ or cartridge IRQ.</summary>
    public bool IrqLine => Apu.Irq || Mapper.Irq;
    /// <summary>NMI line from the PPU (CPU edge-detects it).</summary>
    public bool NmiLine => Ppu.NmiLine || ExtNmi;
    /// <summary>Extra NMI source driven by the cartridge side (the NSF player's play interrupt for NSF2 non-returning init).</summary>
    [NonState] public bool ExtNmi;

    byte ReadBus(ushort addr)
    {
        byte v;
        if (addr < 0x2000) v = Ram[addr & 0x7FF];
        else if (addr < 0x4000) v = Ppu.ReadRegister(addr);
        else if (addr < 0x4020)
        {
            switch (addr)
            {
                case 0x4015:
                    // $4015 is internal to the 2A03: it does not update the external data bus (bit 5 is internal-bus open bus)
                    return _internalBus = (byte)((Apu.ReadStatus() & 0xDF) | (_internalBus & 0x20));
                case 0x4016: v = (byte)((OpenBus & 0xE0) | ReadPort(0, false)); if (Vs != null) v = Vs.Read4016(v); break;
                case 0x4017: v = (byte)((OpenBus & 0xE0) | ReadPort(1, false)); if (Vs != null) v = Vs.Read4017(v); break;
                default:
                {
                    int io = addr >= 0x4018 ? Mapper.ReadIo(addr, false) : -1;
                    v = io < 0 ? OpenBus : (byte)io;
                    break;
                }
            }
        }
        else if (HdAudio != null && HdAudio.Read(addr) is int h and >= 0) v = (byte)h;
        else
        {
            int r = Mapper.CpuRead(addr);
            if (addr >= 0x8000 && Cheats.HasRomTable) r = Cheats.ApplyRead(addr, r);
            v = r < 0 ? OpenBus : (byte)r;
        }
        OpenBus = _internalBus = v;
        return v;
    }

    void WriteBus(ushort addr, byte value)
    {
        OpenBus = _internalBus = value;
        if (HdAudio != null && HdAudio.Write(addr, value)) return;
        if (addr < 0x2000) Ram[addr & 0x7FF] = value;
        else if (addr < 0x4000) Ppu.WriteRegister(addr, value);
        else if (addr < 0x4020)
        {
            if (addr == 0x4014)
            {
                _spriteDmaPage = value;
                _spriteDmaTransfer = true;
                _needHalt = true;
            }
            else if (addr == 0x4016)
            {
                _out4016 = value; _strobePending = true; // reaches the ports at the start of the next put cycle (StartCycle)
                Mapper.Write4016(value);
            }
            else if (addr >= 0x4018) Mapper.WriteIo(addr, value);
            else
            {
                Apu.WriteRegister(addr, value); // $4000-$4013, $4015, $4017 (others ignored by APU)
            }
        }
        else Mapper.CpuWrite(addr, value);
    }

    /// <summary>Side-effect-free read for debuggers / memory viewer.</summary>
    public byte Peek(ushort addr)
    {
        if (Cart == null) return 0;
        if (addr < 0x2000) return Ram[addr & 0x7FF];
        if (addr < 0x4000) return Ppu.PeekRegister(addr);
        if (addr < 0x4020)
        {
            if (addr == 0x4015) return Apu.PeekStatus();
            if (addr == 0x4016) return (byte)((OpenBus & 0xE0) | ReadPort(0, true));
            if (addr == 0x4017) return (byte)((OpenBus & 0xE0) | ReadPort(1, true));
            int io = addr >= 0x4018 ? Mapper.ReadIo(addr, true) : -1;
            return io < 0 ? OpenBus : (byte)io;
        }
        int r = Mapper.CpuPeek(addr);
        return r < 0 ? OpenBus : (byte)r;
    }

    /// <summary>Script read WITH the bus side effects of a real read (PPU/APU/controller registers, mapper latches) but without
    /// clocking anything (Mesen's emu.read on "cpu" / nesMemory). Cheats and HD audio are not applied.</summary>
    public byte DebugReadWithSideEffects(ushort addr)
    {
        if (Cart == null) return 0;
        return ReadBus(addr);
    }

    /// <summary>Script write WITH bus side effects (PPU/APU registers, mapper registers), without clocking anything.</summary>
    public void DebugWriteWithSideEffects(ushort addr, byte value)
    {
        if (Cart == null) return;
        WriteBus(addr, value);
    }

    /// <summary>Debugger write without bus side effects where possible (RAM / cartridge only).</summary>
    public void Poke(ushort addr, byte value)
    {
        if (addr < 0x2000) Ram[addr & 0x7FF] = value;
        else if (addr >= 0x6000 && addr < 0x8000) Mapper.CpuWrite(addr, value);
    }

    // =====================================================================================
    //  DMA (OAM $4014 and DMC sample fetch). Halts the CPU on its next read cycle.
    // =====================================================================================

    /// <summary>Called by the APU when the DMC sample buffer is empty and bytes remain.</summary>
    public void StartDmcDma()
    {
        _dmcDmaRunning = true;
        _needDummyRead = true;
        _needHalt = true;
    }

    /// <summary>Called by the APU when DMC is disabled via $4015 while a DMA may be pending.</summary>
    public void StopDmcDma()
    {
        if (_dmcDmaRunning)
        {
            if (_needHalt)
            {
                _dmcDmaRunning = false;
                _needDummyRead = false;
                _needHalt = false;
            }
            else
            {
                _abortDmcDma = true;
            }
        }
    }

    /// <summary>
    /// A DMA unit read (DMC sample byte or OAM DMA source byte). AccuracyCoin "APU Register Activation", "DMC DMA Bus
    /// Conflicts", "Internal Data Bus" (behaviour as modelled by Mesen):
    ///  * normally the external bus is read; nothing drives it at $4000-$401F, so those read as open bus;
    ///  * with the CPU halted on a $4000-$401F read, register $4000 | (addr &amp; $1F) is also selected:
    ///    $4015: the OAM DMA copies the status byte (bit 5 open bus, which also becomes the bus value); for the DMC
    ///    the status read only clears the frame IRQ and the sample byte comes from the external bus;
    ///    $4016/$4017 clock the controller, whose bits 0-4 replace the external byte's (bits 5-7 stay open bus);
    ///    reading the same port register twice in a row does not clock it again (NES behaviour).
    /// </summary>
    byte DmaRead(ushort addr, bool internalRegs, ref ushort prevRead, bool dmc)
    {
        if (!internalRegs)
        {
            prevRead = addr;
            if ((addr & 0xFFE0) == 0x4000) return OpenBus;
            return ReadBus(addr);
        }
        ushort reg = (ushort)(0x4000 | (addr & 0x1F));
        byte v;
        switch (reg)
        {
            case 0x4015:
            {
                byte st = (byte)((Apu.ReadStatus() & 0xDF) | (OpenBus & 0x20));
                v = dmc ? ReadBus(addr) : (OpenBus = st);
                break;
            }
            case 0x4016:
            case 0x4017:
            {
                if (prevRead == reg) { v = OpenBus; break; }
                byte port = ReadPort(reg - 0x4016, false);
                byte ext = addr == reg ? OpenBus : ReadBus(addr);
                v = (byte)((ext & 0xE0) | (port & 0x1F));
                OpenBus = v;
                break;
            }
            default:
                v = (addr & 0xFFE0) == 0x4000 ? OpenBus : ReadBus(addr);
                break;
        }
        prevRead = reg;
        return v;
    }

    void DmaCycleStart()
    {
        if (_abortDmcDma)
        {
            _dmcDmaRunning = false;
            _abortDmcDma = false;
            _needDummyRead = false;
            _needHalt = false;
        }
        else if (_needHalt) _needHalt = false;
        else if (_needDummyRead) _needDummyRead = false;
        StartCycle(true);
    }

    /// <summary>CycleCount when the last DMA finished halting the CPU; the halted read then runs as cycle DmaEndCycle + 1.</summary>
    internal long DmaEndCycle = -1;

    /// <summary>
    /// On PAL (2A07) a pending DMA only halts the CPU when it fetches an opcode (or starts an interrupt sequence),
    /// so the halt/dummy reads never hit $4016/$4017 or $2007 in the middle of an instruction (no DMC bit deletions
    /// on PAL). Same model as Mesen 2.
    /// </summary>
    internal void ProcessPendingDma(ushort readAddress, bool opcodeFetch)
    {
        if (!_needHalt) return;
        if (Region == Region.Pal && !opcodeFetch) return;
        ProcessPendingDmaCore(readAddress);
        DmaEndCycle = CycleCount;
    }

    void ProcessPendingDmaCore(ushort readAddress)
    {
        // If the CPU is halted while its address bus is in $4000-$401F, the 2A03's internal APU/IO registers stay
        // selected (decoded from the low 5 address bits) during every DMA read: see DmaRead.
        bool internalRegs = (readAddress & 0xFFE0) == 0x4000;
        ushort prevRead = readAddress;
        // A DMC fetch that will hit the same port register the CPU is reading keeps /OE active the whole time,
        // so the halt-cycle read does not clock the controller separately.
        bool skipHaltRead = internalRegs && _dmcDmaRunning && (readAddress == 0x4016 || readAddress == 0x4017)
            && ((Apu.DmcReadAddress ^ readAddress) & 0x1F) == 0;

        bool portRead = readAddress == 0x4016 || readAddress == 0x4017;

        // Halt cycle: the CPU's pending read is performed (and ignored). When the DMC DMA was aborted and the CPU
        // is about to read $4016/$4017, the controllers see that read only once (NES/AV Famicom; Mesen 2 does the same).
        _needHalt = false;
        StartCycle(true);
        if (!skipHaltRead && !(_abortDmcDma && portRead)) ReadBus(readAddress);
        EndCycle(true);
        if (_abortDmcDma)
        {
            _dmcDmaRunning = false;
            _abortDmcDma = false;
            if (!_spriteDmaTransfer)
            {
                // DMC DMA cancelled and no OAM DMA about to start: stop processing DMA entirely
                _needDummyRead = false;
                return;
            }
        }

        ushort spriteDmaCounter = 0;
        byte spriteReadAddr = 0;
        byte readValue = 0;
        bool skipDummyReads = portRead;

        while (_dmcDmaRunning || _spriteDmaTransfer)
        {
            bool getCycle = (CycleCount & 1) == 0;
            if (getCycle)
            {
                if (_dmcDmaRunning && !_needHalt && !_needDummyRead)
                {
                    DmaCycleStart();
                    byte ib = _internalBus; // the DMC fetch only drives the external bus
                    readValue = DmaRead(Apu.DmcReadAddress, internalRegs, ref prevRead, true);
                    _internalBus = ib;
                    EndCycle(true);
                    _dmcDmaRunning = false;
                    _abortDmcDma = false;
                    Apu.SetDmcReadBuffer(readValue);
                }
                else if (_spriteDmaTransfer)
                {
                    DmaCycleStart();
                    readValue = DmaRead((ushort)(_spriteDmaPage * 0x100 + spriteReadAddr), internalRegs, ref prevRead, false);
                    EndCycle(true);
                    spriteReadAddr++;
                    spriteDmaCounter++;
                }
                else
                {
                    DmaCycleStart();
                    if (!skipDummyReads) ReadBus(readAddress);
                    EndCycle(true);
                }
            }
            else
            {
                if (_spriteDmaTransfer && (spriteDmaCounter & 1) != 0)
                {
                    DmaCycleStart();
                    WriteBus(0x2004, readValue);
                    EndCycle(true);
                    spriteDmaCounter++;
                    if (spriteDmaCounter == 0x200) _spriteDmaTransfer = false;
                }
                else
                {
                    DmaCycleStart();
                    if (!skipDummyReads) ReadBus(readAddress);
                    EndCycle(true);
                }
            }
        }
    }
}
