using NesCore;

namespace Sh2Core;

/// <summary>
/// The Hitachi SH-2 (SH7604): the CPU core with its delayed branches, exceptions and interrupt acceptance, and the on-chip
/// modules a 32X game uses (cache control with the data array usable as RAM, the interrupt controller, the division unit, the
/// two-channel DMA controller, the free-running timer, the watchdog timer, the serial port, the bus state controller's
/// registers). Instruction-stepped: <see cref="Run"/> executes whole instructions (a delayed branch together with its slot)
/// and counts their execution states from the programming manual; devices add their wait states to <see cref="Cycles"/>.
/// A cached interpreter: codes are decoded once into a table and RAM / ROM can be mapped for direct instruction fetch
/// (Sh2.Decode.cs). Used by the 32X (MdCore) and the Saturn (SaturnCore).
/// Sources: Hitachi SH-1/SH-2 programming manual, SH7604 hardware manual (docs/cleanroom/32X.md, docs/cleanroom/SATURN.md).
/// </summary>
/// <remarks>
/// The cache is not modelled as a cache: memory is always coherent (a program that purges sees what it expects; one that
/// relies on stale lines would not), cached accesses cost no wait states while the cache is on, the address array keeps what
/// is written to it and the data array is 4 KB of RAM at C0000000h, which is what programs use it for when the cache is off or
/// in two-way mode.
/// </remarks>
public sealed partial class Sh2
{
    const uint FlagT = 1, FlagS = 2, FlagQ = 0x100, FlagM = 0x200;
    const uint SrMask = 0x3F3;

    [NonState] ISh2Bus _bus;

    /// <summary>General registers R0-R15 (R15 is the stack pointer).</summary>
    public readonly uint[] R = new uint[16];
    /// <summary>Address of the next instruction.</summary>
    public uint PC;
    /// <summary>Status register: M, Q, I3-I0 (interrupt mask), S, T.</summary>
    public uint SR;
    public uint GBR, VBR, MACH, MACL, PR;
    /// <summary>States (clock cycles) run since power on.</summary>
    public long Cycles;
    /// <summary>SLEEP is waiting for an interrupt.</summary>
    public bool Sleeping;
    /// <summary>The level on the external IRL lines (0 = none, 1-15), set by the system with <see cref="SetIrl"/>.</summary>
    public int Irl;
    /// <summary>The last instruction was one after which the CPU accepts no interrupt (LDC, STC, LDS, STS and their memory
    /// forms), so the next one runs first.</summary>
    bool _noInterrupt;

    /// <summary>Raise address errors for misaligned word and long accesses (true on the chip; tests of instruction semantics turn
    /// it off and see the raw addresses).</summary>
    [NonState] public bool StrictAlignment = true;

    /// <summary>Send every address to the bus, cache and on-chip areas included (instruction tests over random addresses).</summary>
    [NonState] public bool FlatAddressSpace;

    /// <summary>Instructions executed since power on (statistics, not state).</summary>
    [NonState] public long Instructions;

    static readonly AddressFault Fault = new();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1064", Justification = "never leaves the CPU: thrown and caught inside Run")]
    sealed class AddressFault : Exception
    {
        public AddressFault() : base("SH-2 address error") { }
    }

    public Sh2(ISh2Bus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        InitOnchip();
    }

    /// <summary>Connects the CPU to another bus (after a state load the console re-attaches its own).</summary>
    public void Attach(ISh2Bus bus) => _bus = bus ?? throw new ArgumentNullException(nameof(bus));

    /// <summary>The chip without power: every register cleared, the clock at 0, the on-chip modules at their initial values;
    /// nothing is fetched (a held CPU; <see cref="Reset"/> starts it). The same from any earlier state, so a power cycle is
    /// reproducible.</summary>
    public void PowerOn()
    {
        Array.Clear(R);
        PC = GBR = VBR = MACH = MACL = PR = 0;
        SR = 0xF0;
        Cycles = 0;
        Sleeping = false;
        Irl = 0;
        _noInterrupt = false;
        _nmiPending = false;
        ResetOnchip();
    }

    /// <summary>Power-on reset: the on-chip modules to their initial values, VBR 0, interrupt mask 15, PC and R15 from vectors 0
    /// and 1.</summary>
    public void Reset()
    {
        ResetOnchip();
        VBR = 0;
        SR = 0xF0;
        Sleeping = false;
        _noInterrupt = false;
        _nmiPending = false;
        PC = Rd32(0);
        R[15] = Rd32(4);
        Cycles += 4;
    }

    /// <summary>Sets the level on the IRL lines (the 32X's interrupt sources); taken at the next instruction boundary when above
    /// the mask.</summary>
    public void SetIrl(int level)
    {
        Irl = level & 15;
    }

    /// <summary>Runs until <see cref="Cycles"/> reaches <paramref name="until"/> (the last instruction may pass it).</summary>
    public void Run(long until)
    {
        // the try is entered once per run, not per instruction; an address error leaves the loop and comes back to it
        while (true)
        {
            try
            {
                RunInstructions(until);
                return;
            }
            catch (AddressFault)
            {
                // the faulting instruction's address is stacked (the PC of a branch for its slot)
                uint pc = _instructionPc;
                PC = pc;
                Cycles += 8;
                ExceptionEntry(9, pc);
            }
        }
    }

    /// <summary>The address of the instruction running (the address error's return address).</summary>
    [NonState] uint _instructionPc;

    void RunInstructions(long until)
    {
        while (Cycles < until)
        {
            if (Cycles >= _nextEvent) RunOnchip();
            if (!_noInterrupt)
            {
                int imask = (int)(SR >> 4) & 15;
                if (Irl > imask || _onchipLevel > imask || _nmiPending)
                {
                    TakeInterrupt();
                    continue;
                }
            }
            _noInterrupt = false;
            if (Sleeping)
            {
                long to = Math.Min(until, _nextEvent);
                if (to > Cycles) Cycles = to;
                continue;
            }
            uint pc = PC;
            _instructionPc = pc;
            Debug?.Exec(pc); // the processor debugger (Sh2.Debug.cs)
            Script?.Exec(pc); // Lua exec hooks (NesCore.Scripting)
            ushort op = Fetch(pc);
            PC = pc + 2;
            Instructions++;
            Execute(op);
        }
    }

    /// <summary>Runs one instruction (or takes one exception); returns the states it took. Tests and debuggers.</summary>
    public int Step()
    {
        long before = Cycles;
        Run(Cycles + 1);
        return (int)(Cycles - before);
    }

    // ---------------------------------------------------------------- exceptions and interrupts

    /// <summary>An edge on the NMI pin waits to be taken (the Saturn's reset button through the SMPC).</summary>
    bool _nmiPending;

    /// <summary>The external vector fetch: called with the IRL level being taken when ICR selects external vectors; returns the
    /// vector number the device supplies, or -1 for the auto-vector. Wired by the console (state lives in the device).</summary>
    [NonState] public Func<int, int>? IrlAcknowledge;

    /// <summary>Raises the non-maskable interrupt: taken at the next instruction boundary whatever the mask (vector 11, the
    /// mask then 15; SH7604 hardware manual, interrupt controller).</summary>
    public void Nmi() => _nmiPending = true;

    void TakeInterrupt()
    {
        int imask = (int)(SR >> 4) & 15;
        int level, vector;
        if (_nmiPending) { _nmiPending = false; level = 15; vector = 11; }
        // the external lines win over an on-chip module of the same level
        else if (Irl > imask && Irl >= _onchipLevel)
        {
            level = Irl;
            vector = 64 + (Irl >> 1);
            // ICR's VECMD: the vector is fetched from the device that raised the level (the Saturn's SCU) instead of the
            // auto-vector
            if ((_icr & 1) != 0 && IrlAcknowledge?.Invoke(level) is int v and >= 0) vector = v;
        }
        else { level = _onchipLevel; vector = _onchipVector; }
        // woken from SLEEP: the return address is the instruction after it
        uint ret = Sleeping ? PC + 2 : PC;
        Sleeping = false;
        Cycles += 13;
        ExceptionEntry(vector, ret);
        SR = (SR & ~0xF0u) | (uint)level << 4;
        InterruptTaken?.Invoke(vector);
    }

    /// <summary>Diagnostics: called with the vector number of every exception (interrupts, TRAPA, illegal instructions, address
    /// errors) as it is taken.</summary>
    [NonState] public Action<int>? ExceptionTaken;

    /// <summary>Diagnostics: called with the vector number when an interrupt is taken.</summary>
    [NonState] public Action<int>? InterruptTaken;

    /// <summary>Stacks SR and <paramref name="returnPc"/> and continues at the vector's address.</summary>
    void ExceptionEntry(int vector, uint returnPc)
    {
        ExceptionTaken?.Invoke(vector);
        try
        {
            R[15] -= 4;
            Wr32(R[15], SR);
            R[15] -= 4;
            Wr32(R[15], returnPc);
            PC = Rd32(VBR + (uint)vector * 4);
        }
        catch (AddressFault)
        {
            // a misaligned stack during exception processing: carry on at the vector (the chip's behaviour is not documented)
            PC = Rd32Raw(VBR + (uint)vector * 4);
        }
    }

    uint Rd32Raw(uint a)
    {
        bool s = StrictAlignment;
        StrictAlignment = false;
        try { return Rd32(a & ~3u); }
        finally { StrictAlignment = s; }
    }

    // ---------------------------------------------------------------- memory

    ushort Fetch(uint a)
    {
        if ((a & 1) != 0 && StrictAlignment) throw Fault;
        if (a < 0x40000000) return FetchMapped(a);
        if (FlatAddressSpace) return _bus.Fetch16(a);
        return Rd16Bus(a);
    }

    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor. Reads and writes are reported at
    /// the processor's own addresses (cache-through, data array and on-chip areas included); instruction fetches are not.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal byte Rd8(uint a) { byte v = Rd8Bus(a); Watch(a, v, false, 1); return Script is { Access: true } s ? (byte)s.Read(a, v, 1) : v; }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal ushort Rd16(uint a) { ushort v = Rd16Bus(a); Watch(a, v, false, 2); return Script is { Access: true } s ? (ushort)s.Read(a, v, 2) : v; }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal uint Rd32(uint a) { uint v = Rd32Bus(a); Watch(a, (int)v, false, 4); return Script is { Access: true } s ? (uint)s.Read(a, (int)v, 4) : v; }

    /// <summary>The chip is wired as a slave (MD5 high): BCR1's MASTER bit reads 1. Set by the console.</summary>
    [NonState] public bool SlaveMode;
    byte Rd8Bus(uint a)
    {
        if (a < 0x40000000 || FlatAddressSpace) return _bus.Read8(a);
        return (a >> 29) switch
        {
            6 => _dataArray[a & 0xFFF],
            7 => a >= 0xFFFFFE00 ? OnchipRead8(a) : (byte)0,
            3 => (byte)(AddressArrayRead(a & ~3u) >> (int)((3 - (a & 3)) * 8)),
            2 => 0,
            _ => _bus.Read8(a),
        };
    }

    ushort Rd16Bus(uint a)
    {
        if ((a & 1) != 0 && StrictAlignment) throw Fault;
        if (a < 0x40000000 || FlatAddressSpace) return _bus.Read16(a);
        switch (a >> 29)
        {
            case 6: { int i = (int)(a & 0xFFE); return (ushort)(_dataArray[i] << 8 | _dataArray[i + 1]); }
            case 7: return a >= 0xFFFFFE00 ? OnchipRead16(a) : (ushort)0;
            case 3: return (ushort)(AddressArrayRead(a & ~3u) >> ((a & 2) != 0 ? 0 : 16));
            case 2: return 0;
            default: return _bus.Read16(a);
        }
    }

    uint Rd32Bus(uint a)
    {
        if ((a & 3) != 0 && StrictAlignment) throw Fault;
        if (a < 0x40000000 || FlatAddressSpace) return _bus.Read32(a);
        switch (a >> 29)
        {
            case 6: { int i = (int)(a & 0xFFC); return (uint)(_dataArray[i] << 24 | _dataArray[i + 1] << 16 | _dataArray[i + 2] << 8 | _dataArray[i + 3]); }
            case 7: return a >= 0xFFFFFE00 ? OnchipRead32(a) : 0;
            case 3: return AddressArrayRead(a);
            case 2: return 0;
            default: return _bus.Read32(a);
        }
    }

    internal void Wr8(uint a, byte v)
    {
        Watch(a, v, true, 1);
        if (Script is { Access: true } s) s.Write(a, v, 1);
        if (a < 0x40000000 || FlatAddressSpace) { _bus.Write8(a, v); return; }
        switch (a >> 29)
        {
            case 6: _dataArray[a & 0xFFF] = v; return;
            case 7: if (a >= 0xFFFFFE00) OnchipWrite8(a, v); return;
            case 2: case 3: return;
            default: _bus.Write8(a, v); return;
        }
    }

    internal void Wr16(uint a, ushort v)
    {
        if ((a & 1) != 0 && StrictAlignment) throw Fault;
        Watch(a, v, true, 2);
        if (Script is { Access: true } s) s.Write(a, v, 2);
        if (a < 0x40000000 || FlatAddressSpace) { _bus.Write16(a, v); return; }
        switch (a >> 29)
        {
            case 6: { int i = (int)(a & 0xFFE); _dataArray[i] = (byte)(v >> 8); _dataArray[i + 1] = (byte)v; return; }
            case 7: if (a >= 0xFFFFFE00) OnchipWrite16(a, v); return;
            case 2: case 3: return;
            default: _bus.Write16(a, v); return;
        }
    }

    internal void Wr32(uint a, uint v)
    {
        if ((a & 3) != 0 && StrictAlignment) throw Fault;
        Watch(a, (int)v, true, 4);
        if (Script is { Access: true } s) s.Write(a, (int)v, 4);
        if (a < 0x40000000 || FlatAddressSpace) { _bus.Write32(a, v); return; }
        switch (a >> 29)
        {
            case 6:
                {
                    int i = (int)(a & 0xFFC);
                    _dataArray[i] = (byte)(v >> 24); _dataArray[i + 1] = (byte)(v >> 16); _dataArray[i + 2] = (byte)(v >> 8); _dataArray[i + 3] = (byte)v;
                    return;
                }
            case 7: if (a >= 0xFFFFFE00) OnchipWrite32(a, v); return;
            case 3: AddressArrayWrite(a, v); return;
            case 2: return; // associative purge: nothing is cached
            default: _bus.Write32(a, v); return;
        }
    }

    // ---------------------------------------------------------------- cache arrays

    /// <summary>The cache's data array: 4 KB, read and written as RAM at C0000000h.</summary>
    readonly byte[] _dataArray = new byte[0x1000];
    /// <summary>The address array as written (64 entries x 4 ways; the way is CCR's W1-W0).</summary>
    readonly uint[] _addressArray = new uint[256];

    uint AddressArrayRead(uint a) => _addressArray[(int)(a >> 4 & 63) | (_ccr >> 6 & 3) << 6];
    void AddressArrayWrite(uint a, uint v) => _addressArray[(int)(a >> 4 & 63) | (_ccr >> 6 & 3) << 6] = v & 0x1FFFFC04;

    /// <summary>The data array as a span (memory viewers, the achievements map does not use it).</summary>
    public Span<byte> DataArray => _dataArray;

    /// <summary>Values a loaded state could carry that the CPU indexes with.</summary>
    public bool IsConsistent() => R.Length == 16 && _dataArray.Length == 0x1000 && _addressArray.Length == 256 && OnchipConsistent();

    /// <summary>Re-derives what is not saved after a state load: the next timer event from the saved timer positions (without
    /// bringing the timers up to date, which would store them differently from the run that saved the state).</summary>
    public void AfterStateLoad()
    {
        _nextEvent = Math.Min(FrtNext(), WdtNext());
        UpdateOnchipIrq();
    }
}
