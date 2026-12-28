using NesCore.ChipStudio;

namespace NesCore;

// The chip debugger's tap on the NES: every CPU write is offered to the listener while one is attached (the listener keeps the
// sound registers: the 2A03's and the board's expansion chip's). Nothing is offered when no listener is attached.
public sealed partial class Nes
{
    /// <summary>The chip debugger's listener: told every CPU write (address, value) while attached. Emulation thread; not state.</summary>
    [NonState] public IChipWriteSink? SoundWriteSink;
}
