using M68kCore;
using Sh2Core;

namespace Feasibility;

/// <summary>How a CPU kernel runs.</summary>
public enum Engine
{
    /// <summary>Decodes every instruction each time it runs.</summary>
    Interpreter,
    /// <summary>Decodes each block once and runs its uops through the executor.</summary>
    DecodeCache,
    /// <summary>Compiles each block to IL (Reflection.Emit) and lets the JIT make machine code.</summary>
    Recompiler,
    /// <summary>One of BeamRacer's real cores (Sh2Core, VbCore's V810, M68kCore).</summary>
    Core,
}

/// <summary>A guest: 8 MB of RAM (mirrored where the CPU family expects it), the program and its data, and an engine.</summary>
public sealed class Machine
{
    public readonly GuestBus Bus;
    public readonly CpuState State = new();
    public readonly GuestProgram Program;
    readonly byte[] _ram = new byte[8 << 20];
    readonly Isa? _isa;
    Interpreter? _interp;
    CachedInterpreter? _cached;
    Recompiler? _recomp;
    public Sh2? Sh2;
    public M68k? M68k;
    public readonly Engine Engine;

    public Machine(Isa isa, ProgramEncoder enc, List<AOp> body, int iterations, Engine engine, int maxBlock = 64)
    {
        ArgumentNullException.ThrowIfNull(isa);
        ArgumentNullException.ThrowIfNull(enc);
        _isa = isa;
        Engine = engine;
        Bus = new GuestBus(isa.BigEndian);
        MapRam();
        Program = enc.Build(body, iterations);
        Load(Program, enc.DataBase);
        State.Pc = Program.Entry;
        InitRegisters(State);
        switch (engine)
        {
            case Engine.Interpreter: _interp = new Interpreter(isa, State, Bus); break;
            case Engine.DecodeCache: _cached = new CachedInterpreter(isa, State, Bus) { MaxBlock = maxBlock }; break;
            case Engine.Recompiler:
                _recomp = new Recompiler(isa, State, Bus) { MaxBlock = maxBlock };
                Bus.MarkCode(Program.CodeBase, Program.Code.Length, true);
                break;
            default: throw new ArgumentException("use the core constructor", nameof(engine));
        }
    }

    /// <summary>A machine run by one of the real cores: "sh2" or "68000".</summary>
    public Machine(string core, ProgramEncoder enc, List<AOp> body, int iterations)
    {
        ArgumentNullException.ThrowIfNull(enc);
        Engine = Engine.Core;
        Bus = new GuestBus(true);
        MapRam();
        Program = enc.Build(body, iterations);
        Load(Program, enc.DataBase);
        // reset vectors: PC and stack pointer
        uint sp = 0x0007F000;
        if (core == "sh2")
        {
            Bus.Write32(0, Program.Entry);
            Bus.Write32(4, sp);
            Sh2 = new Sh2(new Sh2Bus(Bus)) { StrictAlignment = false };
            // the RAM for direct instruction fetch, as the 32X and Saturn cores map theirs (no wait states, as the bus counts them)
            if (Environment.GetEnvironmentVariable("FEAS_SH2_NOMAP") == null) Sh2.MapFetch(0, (uint)_ram.Length, _ram, 0, 0);
            Sh2.PowerOn();
            Sh2.Reset();
        }
        else
        {
            Bus.Write32(0, sp);
            Bus.Write32(4, Program.Entry);
            M68k = new M68k(new M68kBus(Bus));
            M68k.Reset();
        }
        Bus.Waits = 0;
    }

    void MapRam()
    {
        foreach (uint mirror in new uint[] { 0x00000000, 0x20000000, 0x80000000, 0xA0000000 }) Bus.Map(mirror, _ram.Length, _ram);
    }

    void Load(GuestProgram p, uint dataBase)
    {
        p.Code.CopyTo(Bus.Span(p.CodeBase, p.Code.Length));
        // integer area +0..+0x2000 (pseudo-random words), float area +0x2000..+0x4000 (0.5-1.5 in the guest's byte order)
        var rng = new Random(1234);
        for (uint o = 0; o < 0x2000; o += 4) Bus.Write32(dataBase + o, (uint)rng.Next());
        for (uint o = 0x2000; o < 0x4000; o += 4) Bus.Write32(dataBase + o, (uint)BitConverter.SingleToInt32Bits(0.5f + (float)rng.NextDouble()));
        Bus.Waits = 0;
    }

    /// <summary>Registers a program does not set itself: the SH-4's XMTRX, the Gekko's GQRs.</summary>
    static void InitRegisters(CpuState s)
    {
        for (int i = 0; i < 16; i++) s.S[16 + i] = i % 5 == 0 ? 1f : 0.125f * (i % 4);
        // GQR1: load and store type 7 (signed 16-bit) with scale 8
        s.Gqr[1] = 7u << 16 | 8u << 24 | 7u | 8u << 8;
        for (int i = 0; i < 33; i++) s.V[i] = System.Runtime.Intrinsics.Vector128.Create(1f, 0.5f, 0.25f, 2f);
        for (int i = 0; i < 32; i++) s.P[i] = System.Runtime.Intrinsics.Vector128.Create(1.0, 0.5);
    }

    public Isa? Isa => _isa;

    /// <summary>CPU cycles plus wait states so far.</summary>
    public long Time => Engine == Engine.Core ? (Sh2 != null ? Sh2.Cycles : M68k!.Cycles) : State.Cycles + Bus.Waits;

    /// <summary>Instructions executed so far.</summary>
    public long Instructions => Engine == Engine.Core ? (Sh2 != null ? Sh2.Instructions : _m68kInstructions) : State.Instructions;

    long _m68kInstructions;

    /// <summary>The PC (for the halt check).</summary>
    public uint Pc => Engine == Engine.Core ? (Sh2 != null ? Sh2.PC : M68k!.PC) : State.Pc;

    /// <summary>Runs until <see cref="Time"/> reaches <paramref name="until"/> or the program halts.</summary>
    public void Run(long until)
    {
        switch (Engine)
        {
            case Engine.Interpreter: _interp!.RunTo(Program.Halt, until); break;
            case Engine.DecodeCache: _cached!.Run(until, Program.Halt); break;
            case Engine.Recompiler: _recomp!.Run(until, Program.Halt); break;
            default:
                if (Sh2 != null) Sh2.Run(until);
                else
                {
                    var m = M68k!;
                    while (m.Cycles < until) { m.Step(); _m68kInstructions++; }
                }
                break;
        }
    }

    /// <summary>Recompiler statistics (blocks, compile time).</summary>
    public Recompiler? Recompiler => _recomp;

    /// <summary>A hash of the data area (what the program stored).</summary>
    public int DataHash(uint dataBase)
    {
        var h = new HashCode();
        h.AddBytes(Bus.Span(dataBase, 0x4000));
        return h.ToHashCode();
    }

    sealed class Sh2Bus(GuestBus bus) : ISh2Bus
    {
        public ushort Fetch16(uint address) => bus.Fetch16(address);
        public byte Read8(uint address) => bus.Read8(address);
        public ushort Read16(uint address) => bus.Read16(address);
        public uint Read32(uint address) => bus.Read32(address);
        public void Write8(uint address, byte value) => bus.Write8(address, value);
        public void Write16(uint address, ushort value) => bus.Write16(address, value);
        public void Write32(uint address, uint value) => bus.Write32(address, value);
    }

    sealed class M68kBus(GuestBus bus) : IM68kBus
    {
        public byte Read8(uint address) => bus.Read8(address & 0xFFFFFF);
        public ushort Read16(uint address) => bus.Read16(address & 0xFFFFFF);
        public void Write8(uint address, byte value) => bus.Write8(address & 0xFFFFFF, value);
        public void Write16(uint address, ushort value) => bus.Write16(address & 0xFFFFFF, value);
        public int InterruptAck(int level) => -1;
        public void ResetDevices() { }
    }
}
