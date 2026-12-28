namespace NesCore.ChipStudio;

/// <summary>
/// Where a sound chip reports the register writes a game makes while the chip debugger listens (<c>WriteSink</c> on the chip
/// classes). Called on the emulation thread, once per write, only while a sink is attached; the sink keeps its own time stamps.
/// </summary>
public interface IChipWriteSink
{
    /// <summary>One write: <paramref name="register"/> in the chip's numbering (<see cref="ChipKind"/>), the byte written.</summary>
    void ChipWrite(int register, byte value);
}
