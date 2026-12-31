using NesCore;

namespace GbaCore;

/// <summary>
/// The ARM7TDMI (ARM Architecture Reference Manual, ARMv4T; ARM7TDMI Technical Reference Manual; GBATEK "ARM CPU Reference"):
/// 16 visible registers with the banked copies of each mode, CPSR / SPSRs, the ARM and THUMB instruction sets (Arm7.Arm.cs,
/// Arm7.Thumb.cs) and exceptions. The three-stage pipeline shows as R15 = the address being fetched (the executing instruction
/// + 8 in ARM, + 4 in THUMB) and two prefetched opcodes; a write to R15 refills it (one N and one S fetch). Every memory access
/// goes to the bus with its width and N / S kind, so the bus adds the wait states; internal cycles are I cycles.
/// </summary>
public sealed partial class Arm7
{
    readonly Gba _sys;
    /// <summary>Test harness bus (single-step tests); null on the console.</summary>
    [NonState] public IArmBus? TestBus;

    /// <summary>R0-R15 of the current mode.</summary>
    public readonly uint[] R = new uint[16];
    /// <summary>R8-R14 of user/system mode (R8-R12 also of IRQ, SVC, ABT and UND) and of FIQ mode.</summary>
    readonly uint[] _usr = new uint[7], _fiq = new uint[7];
    /// <summary>R13 / R14 / SPSR per bank (index 2 IRQ, 3 SVC, 4 ABT, 5 UND; 1 = FIQ's SPSR).</summary>
    readonly uint[] _sp = new uint[6], _lr = new uint[6], _spsr = new uint[6];
    /// <summary>Condition flags and control bits of the CPSR.</summary>
    public bool N, Z, C, V, I, F, T;
    /// <summary>CPSR bits 0-4.</summary>
    public int Mode = 0x1F;
    /// <summary>CPSR bits 8-27 (reserved on ARMv4T, kept as written).</summary>
    uint _cpsrReserved;
    /// <summary>The two prefetched opcodes: the next to execute, and the one after it (fetched from R15 - 4 / R15 - 2).</summary>
    uint _pipe0, _pipe1;
    /// <summary>The next opcode fetch is sequential (false after a data store, where the bus has moved elsewhere).</summary>
    bool _nextSeq = true;
    /// <summary>R15 was written by the instruction now executing (the pipeline was refilled).</summary>
    [NonState] bool _branched;
    /// <summary>Waiting in HALTCNT halt mode until (IE AND IF) != 0.</summary>
    public bool Halted;
    /// <summary>The interrupt line (IME and IE AND IF), kept by <see cref="Gba"/>.</summary>
    public bool IrqLine;

    public Arm7(Gba sys) { _sys = sys; }

    // ---------------------------------------------------------------- modes and the PSR

    public const int ModeUser = 0x10, ModeFiq = 0x11, ModeIrq = 0x12, ModeSvc = 0x13, ModeAbt = 0x17, ModeUnd = 0x1B, ModeSys = 0x1F;

    /// <summary>Register bank of a mode: 0 user/system (and invalid modes), 1 FIQ, 2 IRQ, 3 SVC, 4 ABT, 5 UND.</summary>
    static int Bank(int mode) => mode switch
    {
        ModeFiq => 1,
        ModeIrq => 2,
        ModeSvc => 3,
        ModeAbt => 4,
        ModeUnd => 5,
        _ => 0,
    };

    /// <summary>The mode has an SPSR (not user or system).</summary>
    public bool HasSpsr => Bank(Mode) != 0;

    public uint Cpsr
    {
        get => (N ? 1u << 31 : 0) | (Z ? 1u << 30 : 0) | (C ? 1u << 29 : 0) | (V ? 1u << 28 : 0) | _cpsrReserved
            | (I ? 0x80u : 0) | (F ? 0x40u : 0) | (T ? 0x20u : 0) | (uint)Mode;
        set
        {
            SwitchMode((int)(value & 0x1F) | 0x10); // mode bit 4 is always set (no 26-bit modes)
            N = (value & 1u << 31) != 0; Z = (value & 1u << 30) != 0; C = (value & 1u << 29) != 0; V = (value & 1u << 28) != 0;
            _cpsrReserved = value & 0x0FFFFF00;
            I = (value & 0x80) != 0; F = (value & 0x40) != 0; T = (value & 0x20) != 0;
        }
    }

    public uint Spsr
    {
        get { int b = Bank(Mode); return b == 0 ? Cpsr : _spsr[b]; }
        set { int b = Bank(Mode); if (b != 0) _spsr[b] = value; }
    }

    /// <summary>Changes CPSR bits 0-4, swapping the banked registers.</summary>
    public void SwitchMode(int mode)
    {
        int ob = Bank(Mode), nb = Bank(mode);
        Mode = mode;
        if (ob == nb) return;
        if (ob == 1 || nb == 1)
        {
            var from = ob == 1 ? _fiq : _usr;
            var to = nb == 1 ? _fiq : _usr;
            for (int i = 0; i < 5; i++) { from[i] = R[8 + i]; R[8 + i] = to[i]; }
        }
        if (ob <= 1) { var b = ob == 1 ? _fiq : _usr; b[5] = R[13]; b[6] = R[14]; }
        else { _sp[ob] = R[13]; _lr[ob] = R[14]; }
        if (nb <= 1) { var b = nb == 1 ? _fiq : _usr; R[13] = b[5]; R[14] = b[6]; }
        else { R[13] = _sp[nb]; R[14] = _lr[nb]; }
    }

    /// <summary>A banked register of another mode (bank as <see cref="Bank"/>: R8-R14 for FIQ, R13/R14 for the others), for
    /// the HLE BIOS and the test harness.</summary>
    public uint GetBanked(int mode, int reg)
    {
        int b = Bank(mode);
        if (b == Bank(Mode)) return R[reg];
        if (reg < 8 || reg == 15) return R[reg];
        if (b == 1) return _fiq[reg - 8];
        if (reg < 13) return Bank(Mode) == 1 ? _usr[reg - 8] : R[reg];
        if (b == 0) return _usr[reg - 8];
        return reg == 13 ? _sp[b] : _lr[b];
    }

    public void SetBanked(int mode, int reg, uint v)
    {
        int b = Bank(mode);
        if (b == Bank(Mode) || reg < 8 || reg == 15) { R[reg] = v; return; }
        if (b == 1) { _fiq[reg - 8] = v; return; }
        if (reg < 13) { if (Bank(Mode) == 1) _usr[reg - 8] = v; else R[reg] = v; return; }
        if (b == 0) _usr[reg - 8] = v;
        else if (reg == 13) _sp[b] = v;
        else _lr[b] = v;
    }

    public uint BankedSpsr(int mode) => _spsr[Bank(mode)];
    public void SetBankedSpsr(int mode, uint v) { int b = Bank(mode); if (b != 0) _spsr[b] = v; }

    /// <summary>The address of the instruction that executes next (between instructions).</summary>
    public uint NextPc => R[15] - (T ? 4u : 8u);

    /// <summary>The most recently fetched opcode (what reads of unused memory return; GBATEK "Unpredictable Things").</summary>
    public uint LastFetched => _pipe1;
    /// <summary>The opcode fetched before it.</summary>
    public uint PrevFetched => _pipe0;

    // ---------------------------------------------------------------- reset, pipeline, exceptions

    /// <summary>Power-on reset: supervisor mode, IRQ and FIQ disabled, ARM state, executing from 0.</summary>
    public void Reset()
    {
        Array.Clear(R); Array.Clear(_usr); Array.Clear(_fiq); Array.Clear(_sp); Array.Clear(_lr); Array.Clear(_spsr);
        N = Z = C = V = T = false;
        I = F = true;
        Mode = ModeSvc;
        _cpsrReserved = 0;
        Halted = false;
        IrqLine = false;
        Jump(0);
    }

    /// <summary>Starts executing at <paramref name="address"/> in the current state (the pipeline is refilled: 1N + 1S).</summary>
    public void Jump(uint address)
    {
        // the fetches ignore the low address bits; R15 keeps them (a write of an unaligned value to the PC stays visible)
        _branched = true;
        if (T)
        {
            address &= ~1u;
            _pipe0 = Fetch16(address, false);
            _pipe1 = Fetch16(address + 2, true);
            R[15] = address + 4;
        }
        else
        {
            _pipe0 = Fetch32(address & ~3u, false);
            _pipe1 = Fetch32((address & ~3u) + 4, true);
            R[15] = address + 8;
        }
        _nextSeq = true;
    }

    /// <summary>Restores a pipeline as the single-step tests set it up.</summary>
    public void SetPipeline(uint next, uint after, bool sequential = true) { _pipe0 = next; _pipe1 = after; _nextSeq = sequential; }

    void Exception(int mode, uint vector, uint returnAddress)
    {
        uint old = Cpsr;
        SwitchMode(mode);
        _spsr[Bank(mode)] = old;
        R[14] = returnAddress;
        I = true;
        T = false;
        Jump(vector);
    }

    /// <summary>Takes the IRQ exception between two instructions (LR_irq = next instruction + 4).</summary>
    void Irq()
    {
        uint next = NextPc;
        Exception(ModeIrq, 0x18, next + 4);
        _sys.OnIrqEntered();
    }

    void SoftwareInterrupt()
    {
        uint ret = R[15] - (T ? 2u : 4u);
        Exception(ModeSvc, 0x08, ret);
    }

    void Undefined()
    {
        uint ret = R[15] - (T ? 2u : 4u);
        Exception(ModeUnd, 0x04, ret);
    }

    // ---------------------------------------------------------------- stepping

    /// <summary>Executes one instruction (or takes a pending IRQ).</summary>
    public void Step()
    {
        if (IrqLine && !I && _sys.IrqReady) { Irq(); return; }
        Debug?.Exec(R[15] - (T ? 4u : 8u));
        Script?.Exec(R[15] - (T ? 4u : 8u));
        _branched = false;
        if (T)
        {
            uint op = _pipe0;
            _pipe0 = _pipe1;
            _pipe1 = Fetch16(R[15] & ~1u, _nextSeq);
            _nextSeq = true;
            ExecuteThumb((ushort)op);
            if (!_branched) R[15] += 2;
        }
        else
        {
            uint op = _pipe0;
            _pipe0 = _pipe1;
            _pipe1 = Fetch32(R[15] & ~3u, _nextSeq);
            _nextSeq = true;
            if (!DecodeCache) { if (CondPassed(op >> 28)) ExecuteArm(op); }
            else if (op >> 28 == 0xE || CondPassed(op >> 28)) ExecuteArmDecoded(op); // Arm7.Decoded.cs
            if (!_branched) R[15] += 4;
        }
    }

    bool CondPassed(uint cond) => cond switch
    {
        0xE => true,
        0x0 => Z,
        0x1 => !Z,
        0x2 => C,
        0x3 => !C,
        0x4 => N,
        0x5 => !N,
        0x6 => V,
        0x7 => !V,
        0x8 => C && !Z,
        0x9 => !C || Z,
        0xA => N == V,
        0xB => N != V,
        0xC => !Z && N == V,
        0xD => Z || N != V,
        _ => false, // 0xF: never on ARMv4
    };

    // ---------------------------------------------------------------- bus

    uint Read32(uint a, bool seq) { uint v = TestBus == null ? _sys.Read32(a, seq) : TestBus.Read(a, 4, seq, false); if (Debug is { WatchesAccess: true } d) d.Access(a, (int)v, false, 4); if (Script is { Access: true } s) v = (uint)s.Read(a, (int)v, 4); return v; }
    uint Read16(uint a, bool seq) { uint v = TestBus == null ? _sys.Read16(a, seq) : TestBus.Read(a, 2, seq, false); if (Debug is { WatchesAccess: true } d) d.Access(a, (int)v, false, 2); if (Script is { Access: true } s) v = (uint)s.Read(a, (int)v, 2) & 0xFFFF; return v; }
    uint Read8(uint a, bool seq) { uint v = TestBus == null ? _sys.Read8(a, seq) : TestBus.Read(a, 1, seq, false); if (Debug is { WatchesAccess: true } d) d.Access(a, (int)v, false, 1); if (Script is { Access: true } s) v = (uint)s.Read(a, (int)v, 1) & 0xFF; return v; }
    void Write32(uint a, uint v, bool seq) { if (Debug is { WatchesAccess: true } d) d.Access(a, (int)v, true, 4); if (Script is { Access: true } s) s.Write(a, (int)v, 4); if (TestBus == null) _sys.Write32(a, v, seq); else TestBus.Write(a, 4, v, seq); }
    void Write16(uint a, uint v, bool seq) { if (Debug is { WatchesAccess: true } d) d.Access(a, (int)v, true, 2); if (Script is { Access: true } s) s.Write(a, (int)(v & 0xFFFF), 2); if (TestBus == null) _sys.Write16(a, (ushort)v, seq); else TestBus.Write(a, 2, v & 0xFFFF, seq); }
    void Write8(uint a, uint v, bool seq) { if (Debug is { WatchesAccess: true } d) d.Access(a, (int)v, true, 1); if (Script is { Access: true } s) s.Write(a, (int)(v & 0xFF), 1); if (TestBus == null) _sys.Write8(a, (byte)v, seq); else TestBus.Write(a, 1, v & 0xFF, seq); }
    uint Fetch32(uint a, bool seq) => TestBus == null ? _sys.Fetch32(a, seq) : TestBus.Read(a, 4, seq, true);
    uint Fetch16(uint a, bool seq) => TestBus == null ? _sys.Fetch16(a, seq) : TestBus.Read(a, 2, seq, true);

    void Idle()
    {
        if (TestBus == null) _sys.Idle(1); else TestBus.Idle();
    }

    void Idle(int n)
    {
        if (TestBus == null) _sys.Idle(n);
        else for (int i = 0; i < n; i++) TestBus.Idle();
    }

    /// <summary>A word load as LDR / SWP see it: the aligned word rotated so the addressed byte is the lowest.</summary>
    uint LoadWordRotated(uint a, bool seq)
    {
        uint v = Read32(a, seq);
        int rot = (int)(a & 3) * 8;
        return rot == 0 ? v : v >> rot | v << (32 - rot);
    }

    /// <summary>Internal cycles of a multiply by <paramref name="rs"/>: 1-4 by how many top bytes are all zeros (or all ones
    /// for signed).</summary>
    static int MulCycles(uint rs, bool signed)
    {
        if ((rs & 0xFFFFFF00) == 0 || (signed && (rs & 0xFFFFFF00) == 0xFFFFFF00)) return 1;
        if ((rs & 0xFFFF0000) == 0 || (signed && (rs & 0xFFFF0000) == 0xFFFF0000)) return 2;
        if ((rs & 0xFF000000) == 0 || (signed && (rs & 0xFF000000) == 0xFF000000)) return 3;
        return 4;
    }

    internal bool StateIsConsistent() => (Mode & 0x10) != 0;
}
