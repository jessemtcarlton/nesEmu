using VbCore;

namespace Feasibility;

/// <summary>Runs a V810 program on our Virtual Boy core's CPU (the whole console's bus, the display not running): the
/// PC-FX's CPU measured with the interpreter we ship.</summary>
public sealed class VbMachine
{
    readonly Vb _vb = new();
    public readonly GuestProgram Program;
    /// <summary>Instructions counted by single-stepping (calibration runs only).</summary>
    public long Stepped;

    public VbMachine(List<AOp> body, int iterations)
    {
        var enc = new V810Encoder();
        Program = enc.Build(body, iterations);
        var rom = V810Encoder.Rom(Program);
        _vb.Load(rom);
        // data area in WRAM, as the other machines have it
        var rng = new Random(1234);
        for (uint o = 0; o < 0x2000; o++) _vb.Poke(enc.DataBase + o, (byte)rng.Next());
    }

    public long Time => _vb.Cpu.Cycles;
    public uint Pc => _vb.Cpu.PC;
    public V810 Cpu => _vb.Cpu;

    public void Run(long until)
    {
        _vb.StopAt = until;
        _vb.Cpu.Run();
    }

    /// <summary>Runs <paramref name="instructions"/> instructions one at a time; returns the cycles they took.</summary>
    public long Step(long instructions)
    {
        long c0 = _vb.Cpu.Cycles;
        for (long i = 0; i < instructions; i++)
        {
            _vb.StopAt = _vb.Cpu.Cycles + 1;
            _vb.Cpu.Run();
        }
        Stepped += instructions;
        return _vb.Cpu.Cycles - c0;
    }
}
