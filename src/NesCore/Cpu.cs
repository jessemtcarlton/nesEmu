namespace NesCore;

/// <summary>
/// Ricoh 2A03 CPU core (6502 without decimal mode). STUB — to be implemented by the CPU agent.
/// CONTRACT:
///  * All memory access goes through _nes.CpuRead / _nes.CpuWrite; each call is exactly one CPU cycle.
///    Perform every real bus cycle, including dummy reads and RMW double writes, in the right order.
///  * Step() executes one whole instruction (or one interrupt sequence).
///  * PollInterrupts() is called by Nes at the end of EVERY cycle. It samples the NMI edge and IRQ level.
///  * Public register fields are used by the test runner and debugger.
/// </summary>
public sealed class Cpu
{
    readonly Nes _nes;
    public ushort PC;
    public byte A, X, Y, SP, P;
    public bool Jammed;

    public Cpu(Nes nes) { _nes = nes; }

    public void Reset(bool hard)
    {
        // TODO: real reset sequence (7 cycles), I flag set, SP -= 3, load vector $FFFC
        if (hard) { A = X = Y = 0; SP = 0xFD; P = 0x24; }
        PC = (ushort)(_nes.CpuRead(0xFFFC) | (_nes.CpuRead(0xFFFD) << 8));
    }

    public void Step()
    {
        _nes.CpuRead(PC++); // TODO
    }

    public void PollInterrupts() { }
}
