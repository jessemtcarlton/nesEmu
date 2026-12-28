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
/// Each CPU cycle is bracketed by StartCycle / EndCycle, which advance the master clock (and catch the PPU up to it) around
/// the bus access; see docs/cleanroom/SPEC.md for their contract. The APU and mapper are clocked once per cycle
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
    /// <summary>The cartridge's board (null before a cartridge is loaded).</summary>
    public Mapper Mapper => _mapper;
    /// <summary><see cref="Cartridge.Mapper"/> of <see cref="Cart"/>, kept here so the per-cycle paths load it in one step.</summary>
    [NonState] Mapper _mapper = null!;
    /// <summary>HD pack audio replacement registers (null = no pack audio; see HdPacks/HdAudio.cs).</summary>
    [NonState] public HdPacks.HdAudio? HdAudio;

    /// <summary>Total CPU cycles executed since power on.</summary>
    public long CycleCount;
    /// <summary>Master clock (in master-clock ticks) at the current point within the CPU cycle.</summary>
    public long MasterClock;
    long _ppuClock;
    /// <summary>Video/CPU timing standard. NTSC: CPU = 12 master clocks, PPU dot = 4. PAL: CPU = 16, PPU dot = 5 (3.2 dots per CPU cycle).</summary>
    public Region Region = Region.Ntsc;
    /// <summary>Master clocks per PPU dot (NTSC 4, PAL/Dendy 5). Set by <see cref="InitClocks"/>; read by <see cref="RunPpu"/>.</summary>
    int _ppuDiv = 4;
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

    /// <summary>Last $4016 write, applied to the controller ports at the end of the next APU get cycle.</summary>
    byte _out4016;
    bool _strobePending;

    public Nes()
    {
        Cheats.Watch = Watch;
        Cpu = new Cpu(this);
        Zapper = new Zapper(this);
        FourScore = new FourScore(Pads);
        Tape = new FamilyTape(this);
        Ppu = new Ppu(this);
        Apu = new Apu(this);
    }

    public bool IsLoaded => Cart != null;

    /// <summary>Takes the cartridge out, leaving the console as before its first load (<see cref="IsLoaded"/> false): a host does
    /// this when another system's core takes over, so nothing NES-only keeps running on the old game.</summary>
    public void Eject()
    {
        Cart = null;
        _mapper = null!;
        Vs = null;
        HdAudio = null;
    }

    public void LoadCartridge(Cartridge cart)
    {
        Cart = cart;
        _mapper = cart.Mapper;
        Region =ConsoleRevisions.EffectiveRegion(CpuRevision, PpuRevision, cart.Region);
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

    // ---- CPU cycle / master clock split ----
    //
    // A CPU cycle lasts 12 (NTSC), 16 (PAL) or 15 (Dendy) master clocks. The bus access sits inside the cycle (M2 is high
    // for the later part of it, NESdev "CPU pinout"), so the PPU is caught up to the access point before the access and to
    // the end of the cycle after it. Reads and writes are placed at different points (docs/cleanroom/SPEC.md section 1).

    /// <summary>Master clocks from the start of a read cycle to its bus access, and from the access to the end of the cycle.</summary>
    [NonState] int _readHead = 5, _readTail = 7;
    /// <summary>Same split for write cycles.</summary>
    [NonState] int _writeHead = 7, _writeTail = 5;

    static int PpuDivFor(Region r) => r == Region.Ntsc ? 4 : 5;

    /// <summary>Sets the per-region clock dividers (<see cref="_ppuDiv"/> and the CPU cycle split) for <see cref="Region"/>.</summary>
    void InitClocks()
    {
        _ppuDiv = PpuDivFor(Region);
        DeriveCycleSplit();
    }

    /// <summary>The read/write split depends only on <see cref="Region"/>; it is re-derived after every state load.</summary>
    void DeriveCycleSplit()
    {
        switch (Region)
        {
            case Region.Pal: _readHead = 7; _readTail = 9; _writeHead = 9; _writeTail = 7; break;
            case Region.Dendy: _readHead = 6; _readTail = 9; _writeHead = 8; _writeTail = 7; break;
            default: _readHead = 5; _readTail = 7; _writeHead = 7; _writeTail = 5; break;
        }
    }

    /// <summary>True when the clock divider state matches <see cref="Region"/> (save-state validation).</summary>
    bool ClocksAreConsistent() => _ppuDiv == PpuDivFor(Region);

    /// <summary>First part of a CPU cycle, before the bus access.</summary>
    void StartCycle(bool forRead)
    {
        CycleIsWrite = !forRead;
        MasterClock += forRead ? _readHead : _writeHead;
        CycleCount++;
        if (_holdCycles != 0) { HeldCycle(); return; } // "Reduce slowdown" extra time: CPU only (Nes.Slowdown.cs)
        RunPpu();
        UpdateStrobePin();
        Mapper.CpuCycle();
        Apu.Step();
    }

    /// <summary>Second part of a CPU cycle, after the bus access.</summary>
    void EndCycle(bool forRead)
    {
        MasterClock += forRead ? _readTail : _writeTail;
        RunPpu();
        Cpu.PollInterrupts();
    }

    /// <summary>Checked after a save state is applied (states come from files and netplay hosts): clock dividers and the PPU
    /// position must be ones this console can be in. A state with, say, the PPU clock far ahead of the master clock made
    /// RunFrame loop forever.</summary>
    internal bool StateIsConsistent()
    {
        if (!Enum.IsDefined(Region)) return false;
        long lead = _ppuClock - MasterClock;
        return ClocksAreConsistent() && (uint)PpuOffset <= 16 && lead is >= -64 and <= 64
            && Ppu.StateIsConsistent(Region) && Apu.StateIsConsistent() && ExtraTimeStateIsConsistent();
    }

    /// <summary>After a state load: re-derive the non-state parts of the console model when the state's revisions/timing differ.</summary>
    void AfterStateLoad(Region region, CpuRevision cpu, PpuRevision ppu)
    {
        if (region != Region || cpu != CpuRevision || ppu != PpuRevision) ApplyRevisionTraits();
        DeriveCycleSplit();
        Apu.AfterStateLoad();
        _mapper.AfterStateLoad();
    }

    public void PowerOn()
    {
        Tape.BeforePowerOn(); // the deck keeps running across a power cycle; its position counts from the cycle counter
        _glasses.Reset();
        Array.Clear(Ram);
        CycleCount = 0;
        LagCount = 0; LagFrame = false;
        ResetExtraTime();
        MasterClock = 0;
        _ppuClock = 0;
        InitClocks();
        OpenBus = _internalBus = 0;
        _strobePending = false;
        ResetDma();
        Mapper.Reset(true);
        Ppu.Reset(true);
        Apu.Reset(true);
        Cpu.Reset(true);
    }

    /// <summary>Soft reset (reset button).</summary>
    public void Reset()
    {
        ResetDma();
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
        if (done) { LagEndFrame(); GlassesEndFrame(); }
        return done;
    }

    bool RunFrameCore()
    {
        if (Cheats.HasFreeze) Cheats.ApplyFreeze(this);
        if (_dbg != null) return _dbg.RunFrame();
        long frame = Ppu.FrameCount;
        var exec = _hooks?.ExecMask;
        if (ReduceSlowdown != SlowdownReduction.Off) RunToExtraTime(frame, exec); // Nes.Slowdown.cs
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
        ProcessPendingDma(addr, false);
        StartCycle(true);
        byte v = ReadBus(addr);
        EndCycle(true);
        if (DbgWatch) v = OnBusWatch(addr, v, false);
        return v;
    }

    /// <summary>Opcode fetch (first cycle of an instruction): the only read on which a PAL 2A07 starts a DMA.</summary>
    public byte CpuReadOpcode(ushort addr)
    {
        ProcessPendingDma(addr, true);
        StartCycle(true);
        byte v = ReadBus(addr);
        EndCycle(true);
        if (DbgWatch) v = OnBusWatch(addr, v, false);
        return v;
    }

    public void CpuWrite(ushort addr, byte value)
    {
        SoundWriteSink?.ChipWrite(addr, value); // the chip debugger (Nes.ChipTap.cs)
        StartCycle(false);
        WriteBus(addr, value);
        EndCycle(false);
        if (DbgWatch) OnBusWatch(addr, value, true);
    }

    /// <summary>The current CPU cycle is a write (valid in <see cref="Mapper.CpuCycle"/>; J.Y. Company "CPU write" IRQ source).</summary>
    [NonState] public bool CycleIsWrite;

    /// <summary>
    /// The 2A03's OUT0 pin (controller strobe) only follows the $4016 register at the start of an APU "put" cycle (even
    /// <see cref="CycleCount"/>), after the PPU has caught up to it. A 1-cycle $4016 pulse (DEC $4016) that is overwritten
    /// before then never reaches the controllers (AccuracyCoin "Controller Strobing" 3/4). Called from StartCycle.
    /// </summary>
    void UpdateStrobePin()
    {
        if (_strobePending && (CycleCount & 1) == 0) { _strobePending = false; StrobePorts(_out4016); }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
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
    /// <summary>IRQ line without the DMC channel (see <see cref="DmcIrqJustRaised"/>).</summary>
    internal bool IrqLineWithoutDmc => Apu.FrameIrqLine || Mapper.Irq;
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
            if (addr == 0x4014) StartOamDma(value);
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
}
